using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;

namespace MioStudio.Capture;

// User32 owns the cursor handle. GetIconInfo returns copies of the bitmaps
// which we must release, even when the underlying cursor disappears mid-read.
internal sealed record CursorPixels(int Width, int Height, int HotX, int HotY, byte[] Bgra)
{
    public CursorAsset Encode()
    {
        var image = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, Bgra, Width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new(Width, Height, HotX, HotY, stream.ToArray());
    }

    public static CursorPixels? Read(nint cursor)
    {
        if (cursor == 0 || !GetIconInfo(cursor, out var icon)) return null;
        try
        {
            bool mono = icon.Color == 0;
            if (GetObject(mono ? icon.Mask : icon.Color, Marshal.SizeOf<Bitmap>(), out var bitmap) == 0)
                return null;
            int w = bitmap.Width, h = mono ? bitmap.Height / 2 : bitmap.Height;
            if (w is <= 0 or > ProjectStore.MaxCursorEdge || h is <= 0 or > ProjectStore.MaxCursorEdge ||
                (uint)icon.HotX >= w || (uint)icon.HotY >= h) return null;
            var pixels = Render(cursor, w, h);
            return pixels == null ? null : new(w, h, icon.HotX, icon.HotY, pixels);
        }
        finally
        {
            if (icon.Color != 0) DeleteObject(icon.Color);
            if (icon.Mask != 0) DeleteObject(icon.Mask);
        }
    }

    // Render over two known backgrounds in one private DIB. This lets Windows
    // interpret color-key, monochrome AND/XOR and alpha cursors itself. No
    // desktop pixels or windows outside the chosen recording are read.
    private static byte[]? Render(nint cursor, int width, int height)
    {
        var info = new BitmapHeader
        {
            Size = Marshal.SizeOf<BitmapHeader>(),
            Width = width,
            Height = -2 * height,
            Planes = 1,
            BitsPerPixel = 32
        };
        var dc = CreateCompatibleDC(0);
        if (dc == 0) return null;
        nint dib = 0, previous = 0;
        try
        {
            dib = CreateDIBSection(dc, ref info, 0, out var buffer, 0, 0);
            if (dib == 0 || buffer == 0) return null;
            previous = SelectObject(dc, dib);
            const uint Black = 0x00000042, White = 0x00FF0062, Normal = 3;
            if (previous == 0 || !PatBlt(dc, 0, 0, width, height, Black) ||
                !PatBlt(dc, 0, height, width, height, White) ||
                !DrawIconEx(dc, 0, 0, cursor, width, height, 0, 0, Normal) ||
                !DrawIconEx(dc, 0, height, cursor, width, height, 0, 0, Normal) ||
                !GdiFlush()) return null;

            int size = width * height * 4;
            var pixels = new byte[size];
            var white = new byte[size];
            Marshal.Copy(buffer, pixels, 0, size);
            Marshal.Copy(buffer + size, white, 0, size);
            for (int i = 0; i < size; i += 4)
            {
                // White - black = 255 * (1 - alpha). The black render is
                // premultiplied. Convert it to straight BGRA exactly once.
                // Invert-only XOR pixels have negative deltas. A static PNG
                // cannot invert its backdrop, so retain their bright rendition.
                int difference = white[i] - pixels[i] + white[i + 1] - pixels[i + 1] + white[i + 2] - pixels[i + 2];
                int alpha = 255 - Math.Max(0, (difference + 1) / 3);
                pixels[i + 3] = (byte)alpha;
                if (alpha == 255) continue;
                for (int k = i; k < i + 3; k++)
                    pixels[k] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, (pixels[k] * 255 + alpha / 2) / alpha);
            }
            return pixels;
        }
        finally
        {
            if (previous != 0) SelectObject(dc, previous);
            if (dib != 0) DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Icon { public int IsIcon, HotX, HotY; public nint Mask, Color; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type, Width, Height, Stride;
        public ushort Planes, BitsPerPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitsPerPixel;
        public int Compression, ImageBytes, DpiX, DpiY, Colors, ImportantColors;
    }

    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out Icon info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint frame, nint brush, uint flags);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint bitmap, int size, out Bitmap data);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern bool PatBlt(nint dc, int x, int y, int width, int height, uint operation);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
