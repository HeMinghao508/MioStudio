namespace MioStudio.Core;

// Count actual decoded bytes, not the compressed size or gzip's wrapping 32-bit
// size field. Allow twice the cursor archive budget for base64 and metadata,
// plus 512 bytes for each possible 2 ms input poll (position and button edges).
// Sparse recordings therefore do not need a fixed global duration cutoff.
internal sealed class PointerDataStream(Stream source, double sourceSeconds) : Stream
{
    private const int BytesPerSecond = 500 * 512;
    private long remaining = (long)Math.Min(long.MaxValue / 2d,
        ProjectStore.MaxTrackBytes * 2d + Math.Ceiling(sourceSeconds) * BytesPerSecond);

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        // At the limit distinguish a clean EOF from extra data.
        int read = source.Read(buffer[..(int)Math.Min(buffer.Length, remaining + 1)]);
        if (read > remaining) throw new InvalidDataException("Pointer data exceeds the recording's input budget.");
        remaining -= read;
        return read;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
