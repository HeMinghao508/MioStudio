using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Capture;
using MioStudio.Core;

// Manufacture private cursor handles without changing the desktop cursor or
// sending mouse/keyboard events. Exercise the same GDI and WIC path as capture.
internal static class CursorTests
{
    public static void Run(string video)
    {
        CheckButtonTiming();
        var archive = new CursorArchive();
        var arrow = LoadCursor(0, 32512);
        var clone = CopyIcon(arrow);
        var custom = NewMono(3, 4);
        var same = NewMono(3, 4);
        var otherHotspot = NewMono(8, 9);
        var color = NewColor();
        try
        {
            Check(arrow != 0 && clone != 0 && custom != 0 && color != 0, "Test cursor creation");
            Check(archive.Observe(arrow, 0) == ("arrow", 0), "Standard arrow");
            Check(archive.Observe(custom, .2) == ("custom", 1), "Monochrome cursor");
            Check(archive.Observe(same, .25) == ("custom", 1), "Same image from two handles");
            Check(archive.Observe(otherHotspot, .3) == ("custom", 2), "Independent hotspot");
            Check(archive.Observe(color, .4) == ("custom", 3), "Color cursor");
            archive.Invalidate();
            Check(archive.Observe(custom, .5) == ("custom", 1), "Deduplication across pauses");
            Check(archive.Observe(0, .6) == ("hidden", -1), "Hidden cursor");
            var assets = archive.ToArray();
            Check(archive.Observe(clone, .7).Shape == "arrow", "System cursor clone");
            Check(assets.Length == 4 && assets[1] is { HotX: 3, HotY: 4 } &&
                assets[2] is { HotX: 8, HotY: 9 } && assets[3] is { HotX: 7, HotY: 11 }, "Cursor hotspots");
            var mono = Decode(assets[1]);
            Check(mono.Contains(0xff000000u) && mono.Contains(0xffffffffu) && mono.Contains(0u),
                "Monochrome black, white and transparent pixels");
            var rgba = Decode(assets[3]);
            Check(rgba.Contains(0xffff0000u) && rgba.Contains(0u), "Color and transparency");
            Check(rgba.Any(x => (x >> 24) is >= 127 and <= 129 && (x & 0xff) >= 253), "Straight alpha");
            VerifyPersistence(video, assets);
            Console.WriteLine($"Verified {assets.Length} independent PNG cursor assets, transparency, hotspots and project compatibility.");
        }
        finally
        {
            if (clone != 0 && clone != arrow) DestroyCursor(clone);
            if (custom != 0) DestroyCursor(custom);
            if (same != 0) DestroyCursor(same);
            if (otherHotspot != 0) DestroyCursor(otherHotspot);
            if (color != 0) DestroyCursor(color);
        }
    }

    private static void CheckButtonTiming()
    {
        var cadence = new PointerSampler.Cadence(0);
        Check(cadence.Sample(0, 0, out _), "Initial position");
        Check(!cadence.Sample(.001, 0, out _), "Unchanged position throttling");
        Check(cadence.Sample(.002, 1, out int press) && press == 1, "Fast press");
        Check(cadence.Sample(.004, 0, out press) && press == 0, "Fast release");
        Check(cadence.Sample(.006, 1, out press) && press == 1, "Second press");
        Check(cadence.Sample(.016, 1, out press) && press == 0, "Held button must not repeat");
        cadence = new PointerSampler.Cadence(1);
        Check(cadence.Sample(.017, 1, out press) && press == 0, "No synthetic click on resume");
        Check(cadence.Sample(.018, 7, out press) && press == 6, "Simultaneous middle and right");
    }

    private static void VerifyPersistence(string video, CursorAsset[] assets)
    {
        string pointer = Path.ChangeExtension(video, ".miopointer");
        string file = Path.ChangeExtension(video, ".miostudio");
        var hash = Convert.ToHexString(SHA256.HashData(assets[0].Png));
        var project = new Project
        {
            Source = video, Width = 440, Height = 260, SourceDuration = 2, Fps = 60,
            Clips = [new(0, 2)], PointerPath = pointer,
            Shortcuts = new("island", "top", 1.2f, 1.5f), Sounds = new(true, true, "mechanical", .7f, .4f),
            Zooms = [new(0, 2, Transition: .25f, ExitTransition: .7)],
            Cursor = new() { Library = [new(hash, assets[1])] }
        };
        var track = new PointerTrack([new(0, .5f, .5f, "custom", Asset: 1)], [], []) { Assets = assets, Taps = [.3, .68] };
        try
        {
            ProjectStore.Save(file, project);
            ProjectStore.SavePointer(pointer, track);
            var loaded = ProjectStore.Load(file);
            Check(loaded.Sounds == project.Sounds && loaded.Shortcuts == project.Shortcuts && loaded.Zooms[0] == project.Zooms[0] &&
                loaded.Pointer.Taps.SequenceEqual(track.Taps), "Action project round trip");
            Check(loaded.Pointer.Samples[0].Asset == 1 && loaded.Pointer.Assets[1].Png.SequenceEqual(assets[1].Png) &&
                loaded.Cursor.Library[0].Fingerprint == hash, "Asset round-trip");
            foreach (var invalid in new[]
            {
                assets[0] with { HotX = -1 }, assets[0] with { Width = 513 },
                assets[0] with { Height = assets[0].Height + 1 }, assets[0] with { Png = assets[0].Png[..^1] },
                assets[0] with { Png = new byte[128] }
            })
            {
                ProjectStore.SavePointer(pointer, track with { Assets = [invalid, assets[1]] });
                Reject(file);
            }
            foreach (KeyEvent[] invalid in new KeyEvent[][] {
                [new(.5, "F1"), new(.1, "F2")], [new(.1, new string('A', 257))], [null!] })
            {
                ProjectStore.SavePointer(pointer, track with { DisplayKeys = invalid });
                Reject(file);
            }
            ProjectStore.SavePointer(pointer, track with { Assets = [assets[0]] });
            Reject(file);
            ProjectStore.SavePointer(pointer, track);
            ProjectStore.Save(file, project with { Cursor = new() { Library = [new("invalid", assets[0])] } });
            Reject(file);
            ProjectStore.Save(file, project with { Camera = null! });
            Reject(file);

            ProjectStore.Save(file, project);
            using (var gzip = new GZipStream(File.Create(pointer), CompressionLevel.Fastest))
                JsonSerializer.Serialize(gzip, new { Samples = new[] { new { Time = 0, X = .5, Y = .4, Shape = "arrow" } },
                    Clicks = Array.Empty<ClickEvent>(), Keys = Array.Empty<KeyEvent>() });
            var old = ProjectStore.Load(file).Pointer;
            Check(old.Assets.Length == 0 && old.Samples[0].Asset == -1, "Legacy cursor without asset fields");
        }
        finally
        {
            File.Delete(file);
            File.Delete(pointer);
        }
    }

    private static void Reject(string project)
    {
        try { ProjectStore.Load(project); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid cursor data was accepted.");
    }

    private static uint[] Decode(CursorAsset asset)
    {
        using var stream = new MemoryStream(asset.Png);
        var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var bitmap = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        var pixels = new uint[asset.Width * asset.Height];
        bitmap.CopyPixels(pixels, asset.Width * 4, 0);
        return pixels;
    }

    private static nint NewMono(int x, int y)
    {
        var mask = Enumerable.Repeat((byte)255, 32 * 4).ToArray();
        var xor = new byte[mask.Length];
        mask[0] = 0x3f;
        xor[0] = 0x60;
        return CreateCursor(0, x, y, 32, 32, mask, xor);
    }

    private static nint NewColor()
    {
        var pixels = new uint[32 * 32];
        pixels[0] = 0xffff0000;
        pixels[1] = 0x800000ff;
        var icon = new Icon
        {
            X = 7, Y = 11,
            Color = CreateBitmap(32, 32, 1, 32, pixels),
            Mask = CreateBitmap(32, 32, 1, 1, new uint[32])
        };
        try { return CreateIconIndirect(ref icon); }
        finally
        {
            DeleteObject(icon.Mask);
            DeleteObject(icon.Color);
        }
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Icon { public int IsIcon, X, Y; public nint Mask, Color; }

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")] private static extern nint LoadCursor(nint instance, nint id);
    [DllImport("user32.dll")] private static extern nint CopyIcon(nint handle);
    [DllImport("user32.dll")] private static extern nint CreateCursor(nint app, int x, int y, int w, int h, byte[] mask, byte[] xor);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref Icon icon);
    [DllImport("user32.dll")] private static extern bool DestroyCursor(nint cursor);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int w, int h, uint planes, uint bits, uint[] pixels);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
}
