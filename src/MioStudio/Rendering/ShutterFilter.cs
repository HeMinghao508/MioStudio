using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace MioStudio.Rendering;

// Two opposite affine samples from the same raster. Keep six fractional
// bits until both samples are mixed (2 * 255 * 64 fits in a signed short).
// Premultiplied coverage follows exactly the same path as BGR.
internal sealed class ShutterFilter
{
    private readonly record struct Axis(float Scale, float Offset)
    {
        public float At(int x) => x * Scale + Offset;
    }
    private readonly record struct Tap(Axis X, Axis Y);

    // Invert the projected rectangle at pixel centers, not at pixel corners.
    private static Tap Map(SKRect bounds, int width, int height)
    {
        float sx = width / bounds.Width, sy = height / bounds.Height;
        return new(new(sx, (.5f - bounds.Left) * sx - .5f),
            new(sy, (.5f - bounds.Top) * sy - .5f));
    }

    private readonly record struct Sample(int Offset, int Weight)
    {
        public static Sample At(Axis a, int i, int size, int precision)
        {
            // Reflect a clipped tap. Extending the same edge texel for the
            // entire shutter would drag a bright border across the image.
            float p = Math.Abs(a.At(i));
            if (p > size - 1) p = Math.Max(0, 2 * (size - 1) - p);
            int k = Math.Min((int)p, size - 2);
            return new(k, (int)((p - k) * precision + .5f));
        }
    }

    // Keep the floating-point projection on the CPU. Different shader compilers
    // may fuse multiply-adds, shifting a tap across a rounding boundary.
    internal static void Coordinates(Span<uint> table, int width, int height, SKRect past, SKRect future)
    {
        var a = Map(past, width, height);
        var b = Map(future, width, height);
        static uint Pack(Sample s) => (uint)(s.Offset | (s.Weight << 16));
        static void Fill(Span<uint> row, Axis left, Axis right, int count, int precision)
        {
            for (int i = 0; i < count; i++)
            {
                row[2 * i] = Pack(Sample.At(left, i, count, precision));
                row[2 * i + 1] = Pack(Sample.At(right, i, count, precision));
            }
        }
        Fill(table, a.X, b.X, width, 64);
        Fill(table[(2 * Math.Max(width, height))..], a.Y, b.Y, height, 32767);
    }

    // For each pair of destination pixels load one 16-byte source span.
    // Interleave neighbors by channel so one multiply-add performs both
    // horizontal interpolations. The map is identical for every scanline.
    private readonly record struct Pair(int Start, Vector128<byte> Index, Vector128<sbyte> Weights)
    {
        public static Pair At(Axis a, int x, int width)
        {
            Sample p = Sample.At(a, x, width, 64), q = Sample.At(a, x + 1, width, 64);
            int start = Math.Min(Math.Min(p.Offset, q.Offset), width - 4);
            static ulong IndexOf(int offset) => 0x0703060205010400UL + 0x0404040404040404UL * (ulong)offset;
            static ulong Weight(int w) => 0x0001000100010001UL * (ulong)((w << 8) + 64 - w);
            return new(start * 4, Vector128.Create(IndexOf(p.Offset - start), IndexOf(q.Offset - start)).AsByte(),
                Vector128.Create(Weight(p.Weight), Weight(q.Weight)).AsSByte());
        }
    }

    private readonly record struct Four(int First, int Second, Vector256<byte> Index, Vector256<sbyte> Weights)
    {
        public static Four At(Axis a, int x, int width)
        {
            Pair p = Pair.At(a, x, width), q = Pair.At(a, x + 2, width);
            return new(p.Start, q.Start, Vector256.Create(p.Index, q.Index), Vector256.Create(p.Weights, q.Weights));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector256<short> Row(ref byte src)
        {
            var pixels = Vector256.Create(Vector128.LoadUnsafe(ref src, (nuint)First),
                Vector128.LoadUnsafe(ref src, (nuint)Second));
            if (Avx2.IsSupported) return Avx2.MultiplyAddAdjacent(Avx2.Shuffle(pixels, Index), Weights);
            return Vector256.Create(
                Ssse3.MultiplyAddAdjacent(Ssse3.Shuffle(pixels.GetLower(), Index.GetLower()), Weights.GetLower()),
                Ssse3.MultiplyAddAdjacent(Ssse3.Shuffle(pixels.GetUpper(), Index.GetUpper()), Weights.GetUpper()));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector256<short> Read(ref byte upper, ref byte lower, Vector256<short> v)
        {
            var a = Row(ref upper);
            var delta = Row(ref lower) - a;
            if (Avx2.IsSupported) return a + Avx2.MultiplyHighRoundScale(delta, v);
            return a + Vector256.Create(
                Ssse3.MultiplyHighRoundScale(delta.GetLower(), v.GetLower()),
                Ssse3.MultiplyHighRoundScale(delta.GetUpper(), v.GetUpper()));
        }
    }

    private Four[] _a = [], _b = [];
    private readonly RowWorkers _rows = new();

    public void Apply(SKBitmap source, SKBitmap target, SKRect past, SKRect future)
    {
        int width = source.Width, height = source.Height;
        if (width < 2 || height < 2 || width != target.Width || height != target.Height ||
            source.BytesPerPixel != 4 || target.BytesPerPixel != 4)
            throw new ArgumentException("Shutter buffers must be matching 32-bit rasters.");
        var a = Map(past, width, height);
        var b = Map(future, width, height);
        // Two adjacent samples must span at most four source pixels. The
        // exposure cap keeps the scale close to one, even during rapid zoom.
        bool simd = Ssse3.IsSupported && a.X.Scale <= 2 && b.X.Scale <= 2;
        int blocks = simd ? width / 4 : 0;
        if (blocks > _a.Length) { _a = new Four[blocks]; _b = new Four[blocks]; }
        for (int i = 0; i < blocks; i++)
        {
            _a[i] = Four.At(a.X, i * 4, width);
            _b[i] = Four.At(b.X, i * 4, width);
        }
        int count = Math.Clamp(height / 48, 1, Math.Max(1, Math.Min(Environment.ProcessorCount / 2, 12)));
        ThreadPool.GetAvailableThreads(out int available, out _);
        if (available < count) count = 1;
        int stride = source.RowBytes, destinationStride = target.RowBytes;
        var left = _a;
        var right = _b;
        _rows.Run(count, part =>
        {
            var input = source.GetPixelSpan();
            var output = target.GetPixelSpan();
            int finish = height * (part + 1) / count;
            for (int y = height * part / count; y < finish; y++)
            {
                var row = output.Slice(y * destinationStride, width * 4);
                var p = Sample.At(a.Y, y, height, 32767);
                var q = Sample.At(b.Y, y, height, 32767);
                if (blocks != 0)
                {
                    var va = Vector256.Create((short)p.Weight);
                    var vb = Vector256.Create((short)q.Weight);
                    ref byte p0 = ref input[p.Offset * stride];
                    ref byte p1 = ref input[(p.Offset + 1) * stride];
                    ref byte q0 = ref input[q.Offset * stride];
                    ref byte q1 = ref input[(q.Offset + 1) * stride];
                    bool horizontal = p.Weight == 0 && q.Weight == 0;
                    for (int i = 0; i < blocks; i++)
                    {
                        ref readonly var l = ref left[i];
                        ref readonly var r = ref right[i];
                        var sum = horizontal ? l.Row(ref p0) + r.Row(ref q0) :
                            l.Read(ref p0, ref p1, va) + r.Read(ref q0, ref q1, vb);
                        // Ties to even keep repeated half-intensity taps from brightening thin strokes.
                        var ties = (sum >>> 7) & Vector256.Create((short)1);
                        var rounded = (sum + Vector256.Create((short)63) + ties) >>> 7;
                        Sse2.PackUnsignedSaturate(rounded.GetLower(), rounded.GetUpper()).StoreUnsafe(ref row[i * 16]);
                    }
                }
                for (int x = blocks * 4; x < width; x++)
                {
                    var u = Sample.At(a.X, x, width, 64);
                    var v = Sample.At(b.X, x, width, 64);
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = Read(input, stride, u, p, c) + Read(input, stride, v, q, c);
                        row[x * 4 + c] = (byte)((sum + 63 + ((sum >> 7) & 1)) >> 7);
                    }
                }
            }
        });
        target.NotifyPixelsChanged();
    }

    // Identical fixed point arithmetic for short rows and older CPUs.
    private static int Read(ReadOnlySpan<byte> bytes, int stride, Sample x, Sample y, int channel)
    {
        int index = y.Offset * stride + x.Offset * 4 + channel;
        int a = bytes[index] * (64 - x.Weight) + bytes[index + 4] * x.Weight;
        int b = bytes[index + stride] * (64 - x.Weight) + bytes[index + stride + 4] * x.Weight;
        return a + (((b - a) * y.Weight + 16384) >> 15);
    }
}
