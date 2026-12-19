using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.UI;

// Run at the repository root when the supplied artwork changes. Share the
// window's continuous-corner geometry across all Windows icon sizes.
static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var source = new BitmapImage(new Uri(Path.GetFullPath(args.Length == 1 ? args[0] : "assets/Mioo.png")));
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
        byte[] Frame(int size)
        {
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.PushClip(Surface.Contour(new Rect(-.5, -.5, size + 1, size + 1), size * .235));
                dc.DrawImage(source, new Rect(0, 0, size, size));
                dc.Pop();
            }
            var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            using var stream = new MemoryStream();
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            png.Save(stream);
            return stream.ToArray();
        }
        var frames = sizes.Select(Frame).ToArray();
        using var writer = new BinaryWriter(File.Create("src/MioStudio/MioStudio.ico"));
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < frames.Length; i++)
        {
            writer.Write((byte)sizes[i]); // 256 is encoded as zero.
            writer.Write((byte)sizes[i]);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(frames[i].Length);
            writer.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var frame in frames) writer.Write(frame);
    }
}
