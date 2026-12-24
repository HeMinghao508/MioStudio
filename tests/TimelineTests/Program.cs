using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.UI;

// Render and exercise real WPF controls without moving the desktop cursor,
// opening an application window or accessing existing projects and preferences.
internal static class Program
{
    [STAThread]
    public static void Main()
    {
        AppContext.SetData("MioStudio.Profile", Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        _ = new Application();
        Kit.Prefs.Theme = "dark";
        Kit.SetTheme();
        if (Environment.GetCommandLineArgs().Contains("--waveform"))
        {
            TimelineWaveforms.Run();
            return;
        }
        var original = new Project
        {
            Source = "synthetic.mp4", Width = 1920, Height = 1080, Fps = 60, SourceDuration = 10,
            Clips = [new(0, 3), new(3, 6), new(6, 10)],
            Zooms = [new(1, 2.5), new(4, 6)],
            Captions = [new(1, 2, "标题"), new(5, 8, "Second")],
            Annotations = [new(.5, 2, "arrow"), new(1, 3, "rect")]
        };
        var current = original;
        HashSet<Item> selection = [];
        Timeline view = new(current, selection);
        int edits = 0, refreshes = 0, passed = 0;
        double time = 0;
        void Seek(double at) { time = at; view.MoveHead(time, false); }
        view.Seek += Seek;
        view.SelectionChanged += () => refreshes++;
        view.Edited += p => { edits++; current = p; view.SetProject(p); };
        void Assert(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            passed++;
            Console.WriteLine("PASS " + name);
        }
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-7;
        RenderTargetBitmap Render(int width = 1200, int height = 245)
        {
            var host = new Border { Width = width, Height = height, Background = Kit.B("Panel"), Child = view };
            host.Measure(new(width, height));
            host.Arrange(new(0, 0, width, height));
            host.UpdateLayout();
            var pixels = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            pixels.Render(host);
            host.Child = null;
            return pixels;
        }
        Point On(Lane lane, int index, double at)
        {
            double x = view.X(at);
            for (int y = 0; y < view.ActualHeight; y++)
            {
                var h = view.Hit(new(x, y));
                if (h.Span.Id == new Item(lane, index) && h.Bounds.Width > 0)
                    return new(x, h.Bounds.Top + h.Bounds.Height / 2);
            }
            throw new Exception($"Missing hit area {lane} {index} at {at}s");
        }
        void Gesture(Point from, double to, ModifierKeys keys = ModifierKeys.None, double? y = null)
        {
            var target = new Point(view.X(to), y ?? from.Y);
            view.PointerDown(from, MouseButton.Left, keys);
            view.PointerMove(target);
            view.PointerUp(target, MouseButton.Left);
            Render();
        }
        void Reset()
        {
            current = original;
            selection.Clear();
            view.SetProject(current);
            view.ClearRange();
            view.Fit();
            Seek(0);
            Render();
        }

        void CheckLiveLayout()
        {
            var previous = On(Lane.Zoom, 0, 1.5);
            view.SetProject(original with { Zooms = [new(3, 5), new(2, 4), new(6, 8)] });
            Assert(view.Hit(previous).Bounds.Width == 0 &&
                view.Hit(new(view.X(2.5), previous.Y)).Span.Id == new Item(Lane.Zoom, 1),
                "Hit testing uses the new sorted clips immediately, before a repaint");
            Assert(view.ZoomSlot(new(view.X(4.5), previous.Y)) == null &&
                view.ZoomSlot(new(view.X(5.5), previous.Y)) is { } slot && Near(slot.End, 6),
                "Every overlapping zoom row limits the next free slot");
            var left = view.Hit(new(view.X(2.5), previous.Y)).Bounds.Left;
            Assert(view.Hit(new(left, previous.Y)).Bounds.Width > 0 &&
                view.Hit(new(left - .01, previous.Y)).Bounds.Width == 0,
                "The visible inset and hit target use the same left edge");
            Reset();
        }

        void CheckLaneHeights()
        {
            current = original with { Audio = [new("synthetic.wav", .5, 0, 3)] };
            view.SetProject(current);
            Render(height: 360);
            Item[] lanes = [new(Lane.Video, 0), new(Lane.Zoom, 0), new(Lane.Caption, 0),
                new(Lane.Mark, 0), new(Lane.Mark, 1), new(Lane.Sound, 0)];
            Rect Bounds(int index) => view.Hit(On(lanes[index].Lane, lanes[index].Index, 1.5)).Bounds;
            var bounds = Enumerable.Range(0, lanes.Length).Select(Bounds).ToArray();
            Assert(bounds[0].Height > bounds[1].Height && bounds[1].Height > bounds[2].Height &&
                bounds.Skip(2).All(b => Near(b.Height, bounds[2].Height)),
                "Thumbnails and zoom keep space above compact caption, annotation and audio tracks");
            for (int i = 0; i < lanes.Length; i++)
            {
                var rect = bounds[i];
                bool Hits(double y)
                {
                    var hit = view.Hit(new(view.X(1.5), y));
                    return hit.Bounds.Width > 0 && hit.Span.Id == lanes[i];
                }
                Assert(Hits(rect.Top + .5) && Hits(rect.Bottom - .5) && !Hits(rect.Top - .5) && !Hits(rect.Bottom + .5) &&
                    (view.ZoomSlot(new(view.X(3), rect.Top + rect.Height / 2)) != null) == (lanes[i].Lane == Lane.Zoom),
                    $"Hit bounds and insertion lane for {lanes[i]}");
            }
            Render(height: 178);
            Assert(Enumerable.Range(0, 3).All(i => Bounds(i) == bounds[i]),
                "Changing workspace height only changes the viewport");
            view.Reveal(lanes[^1]);
            Render(height: 178);
            Assert(Bounds(0) == bounds[0] && Bounds(5).Height == bounds[5].Height,
                "Overflow scrolls to full-size audio with the video still pinned");
            Render(height: 360);
            Point Divider(int i) => new(40, Bounds(i).Bottom + 1);
            void Resize(int i, int change, bool cancel = false)
            {
                var from = Divider(i);
                var to = new Point(from.X, from.Y + change);
                view.PointerMove(from);
                Assert(view.Cursor == Cursors.SizeNS, $"Track divider cursor for {lanes[i]}");
                view.PointerDown(from, MouseButton.Left, ModifierKeys.None);
                view.PointerMove(to);
                if (cancel) view.ClearRange();
                else view.PointerUp(to, MouseButton.Left);
                Render(height: 360);
            }
            void Restore(int i)
            {
                var p = Divider(i);
                view.PointerDown(p, MouseButton.Left, ModifierKeys.None, 2);
                view.PointerUp(p, MouseButton.Left);
                Render(height: 360);
            }
            selection.Add(lanes[2]);
            Resize(4, 18);
            Assert(Bounds(3) == bounds[3] && Bounds(4).Height == bounds[4].Height + 18 &&
                Bounds(5).Top == bounds[5].Top + 18 && Bounds(5).Height == bounds[5].Height,
                "Dragging one annotation row moves the next track without resizing its siblings");
            Resize(4, -12, cancel: true);
            Assert(Bounds(4).Height == bounds[4].Height + 18 && selection.SetEquals([lanes[2]]) &&
                edits == 0 && refreshes == 0 && time == 0, "Canceling a resize restores height without editing, seeking or selecting");
            Kit.Prefs.TrackHeights = ProjectStore.LoadPreferences().TrackHeights;
            view.SetProject(current with { Captions = [] });
            Render(height: 360);
            Assert(Bounds(4).Height == bounds[4].Height + 18 && Bounds(3).Height == bounds[3].Height,
                "Heights reload by lane type and ordinal after removing a different lane");
            view.SetProject(current);
            Render(height: 360);
            Restore(4);
            Resize(1, 16);
            Assert(Bounds(1).Height == bounds[1].Height + 16 &&
                view.ZoomSlot(new(view.X(3), Bounds(1).Bottom - 1)) == (3, 4),
                "Zoom insertion reaches the resized lower edge");
            Restore(1);
            Resize(0, 20);
            view.ShowFrames = false;
            Render(height: 360);
            Assert(Bounds(0).Height < bounds[0].Height, "Compact video has its own height");
            view.ShowFrames = true;
            Render(height: 360);
            Assert(Bounds(0).Height == bounds[0].Height + 20, "Restoring thumbnails restores manual video height");
            Restore(0);
            Resize(5, 94);
            view.ZoomTo(2);
            Render(640, (int)view.MinimumViewHeight);
            view.Reveal(lanes[5]);
            Render(640, (int)view.MinimumViewHeight);
            var visible = new Point(view.X(1.5), view.ActualHeight - 24);
            var audio = view.Hit(visible);
            view.Reveal(lanes[5]);
            Render(640, (int)view.MinimumViewHeight);
            Assert(audio.Span.Id == lanes[5] && audio.Bounds.Height == bounds[5].Height + 94 &&
                view.Hit(visible).Bounds == audio.Bounds && Bounds(0).Height == bounds[0].Height,
                "Revealing an oversized track twice in a zoomed, narrow viewport stays stable");
            var scrollBar = new Point(view.ActualWidth - 6, view.ActualHeight - 13);
            view.PointerDown(scrollBar, MouseButton.Left, ModifierKeys.None);
            view.PointerUp(scrollBar, MouseButton.Left);
            Render(640, (int)view.MinimumViewHeight);
            var grip = new Point(17, view.Hit(visible).Bounds.Bottom + 1);
            view.PointerMove(grip);
            Assert(view.Cursor == Cursors.SizeNS && grip.Y < view.ActualHeight - 12,
                "Scrolling to the final oversized row exposes its divider above the horizontal scrollbar");
            view.PointerDown(grip, MouseButton.Left, ModifierKeys.None, 2);
            view.PointerUp(grip, MouseButton.Left);
            view.Fit();
            Render(height: 360);
            Assert(ProjectStore.LoadPreferences().TrackHeights.Count == 0 &&
                Enumerable.Range(0, lanes.Length).All(i => Bounds(i) == bounds[i]), "Double-click restores defaults and clears saved sizes");
            view.ShowFrames = false;
            Render(720, 112);
            var video = On(Lane.Video, 0, 1.5);
            view.Reveal(lanes[^1]);
            Render(720, 112);
            var sound = On(Lane.Sound, 0, 1.5);
            Assert(view.Hit(video).Span.Id == lanes[0] && view.Hit(video).Bounds.Width > 0 &&
                sound.Y > video.Y && view.ZoomSlot(new(view.X(3), sound.Y)) == null,
                "Scrolling to the last compact lane pins video and removes offscreen zoom hit targets");
            view.Reveal(lanes[1]);
            Render(720, 112);
            Assert(view.ZoomSlot(new(view.X(3), On(Lane.Zoom, 0, 1.5).Y)) == (3, 4),
                "Zoom insertion follows its row after scrolling back");
            view.ShowFrames = true;
            Reset();
        }

        static uint Pixel(RenderTargetBitmap picture, Point point)
        {
            byte[] bgra = new byte[4];
            picture.CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), bgra, 4, 0);
            return BitConverter.ToUInt32(bgra);
        }

        void CheckRecording()
        {
            var capture = original with
            {
                HasAudio = true, SystemAudio = true, Microphone = new("voice.flac"),
                Clips = [new(6, 10, 2), new(1, 3, .5), new(6, 10)],
                Audio = [new("independent.wav", .5, 0, 3)]
            };
            current = capture;
            view.Peaks = new float[1000];
            view.MicrophonePeaks = new float[1000];
            Array.Fill(view.Peaks, .2f, 700, 100);
            Array.Fill(view.MicrophonePeaks, .2f, 150, 100);
            view.SetProject(current);
            view.PointerMove(new(-1, -1));
            Render(height: 360);

            ImageDrawing[] Waves() => TimelineWaveforms.WaveDrawings(VisualTreeHelper.GetDrawing(view))
                .OrderBy(w => w.Rect.Left).ThenBy(w => w.Rect.Top).ToArray();
            static bool Pulse(ImageDrawing wave, double fraction)
            {
                var image = (BitmapSource)wave.ImageSource;
                var pixels = new int[5];
                int x = (int)(image.PixelWidth * fraction);
                image.CopyPixels(new Int32Rect(x - 2, image.PixelHeight * 3 / 8, 5, 1), pixels, 20, 0);
                return pixels.Any(value => value != 0);
            }
            Point Band(ImageDrawing wave, double at) => new(view.X(at), wave.Rect.Top + wave.Rect.Height / 2);
            double ZoomTop() => view.Hit(On(Lane.Zoom, 0, 1.5)).Bounds.Top;
            void Toggle(double x)
            {
                var point = new Point(x, 62);
                view.PointerDown(point, MouseButton.Left, ModifierKeys.None);
                view.PointerUp(point, MouseButton.Left);
            }
            void CheckGain(ImageDrawing[] waves)
            {
                var mode = view.AudioExpanded ? "expanded" : "folded";
                var cached = waves.Select(w => w.ImageSource).ToArray();
                (int System, int Mic) Levels(double system, double mic, bool muteSystem = false, bool muteMic = false)
                {
                    view.SetProject(capture with
                    {
                        Volume = system, SourceMuted = muteSystem,
                        Microphone = capture.Microphone with { Volume = mic, Muted = muteMic }
                    });
                    var frame = Render(height: 360);
                    if (!cached.SequenceEqual(Waves().Select(w => w.ImageSource)))
                        throw new InvalidOperationException($"Gain rebuilt a {mode} waveform");
                    return (TimelineWaveforms.PeakHeight(frame, waves[0].Rect, view.X(.75), view.X(1.5)),
                            TimelineWaveforms.PeakHeight(frame, waves[3].Rect, view.X(4), view.X(2.5)));
                }
                var normal = Levels(1, 1);
                var softSystem = Levels(.25, 1);
                var loudSystem = Levels(2, 1);
                var softMic = Levels(1, .25);
                var loudMic = Levels(1, MicrophoneTrack.MaxVolume);
                Assert(softSystem.System > 0 && softSystem.System < normal.System && normal.System < loudSystem.System &&
                    softSystem.Mic == normal.Mic && loudSystem.Mic == normal.Mic,
                    $"System gain scales the {mode} waveform alone at 25/100/200% ({softSystem}, {normal}, {loudSystem})");
                Assert(softMic.Mic > 0 && softMic.Mic < normal.Mic && normal.Mic < loudMic.Mic &&
                    softMic.System == normal.System && loudMic.System == normal.System,
                    $"Mic gain scales the {mode} waveform alone at 25/100/400% ({softMic}, {normal}, {loudMic})");
                Assert(Levels(1, 1, muteSystem: true) == (0, normal.Mic) &&
                    Levels(1, 1, muteMic: true) == (normal.System, 0) && Levels(0, 0) == (0, 0) &&
                    Levels(1, 1) == normal, $"Muting and unmuting preserves the other {mode} channel and cached images");
            }

            var compact = Waves();
            var video = new Item(Lane.Video, 0);
            var originalHeight = view.MinimumViewHeight;
            var zoomTop = ZoomTop();
            int initialEdits = edits;
            Assert(!view.AudioExpanded && compact.Length == current.Clips.Length * 2 &&
                compact.Chunk(2).All(pair => pair[0].Rect == pair[1].Rect) &&
                current.Rows().Select(row => row.Lane).SequenceEqual(original.Rows().Select(row => row.Lane).Append(Lane.Sound)),
                "Recordings start folded inside the video row, with only imported music on a separate audio row");
            Assert(Pulse(compact[0], .375) && !Pulse(compact[0], .75) && Pulse(compact[3], .5) && Pulse(compact[4], .375),
                "The folded waveform includes both system and microphone peaks at their edited positions");
            CheckGain(compact);
            view.PointerDown(new(view.X(.75), 8), MouseButton.Left, ModifierKeys.None);
            view.PointerMove(new(view.X(2), 8));
            view.PointerUp(new(view.X(2), 8), MouseButton.Left);
            Render(height: 360);
            Assert(Near(time, 2) && compact.Select(w => w.ImageSource).SequenceEqual(Waves().Select(w => w.ImageSource)),
                "Scrubbing without scrolling preserves waveform bitmaps");
            Seek(0);
            Toggle(71);
            Assert(view.Hit(new(view.X(1.5), zoomTop + 5)) is { Bounds.Width: > 0, Span.Id.Lane: Lane.Video },
                "Newly expanded bands accept video clicks without waiting for a repaint");
            Render(height: 360);
            var expanded = Waves();
            Assert(view.AudioExpanded && edits == initialEdits && selection.Count == 0 && time == 0 &&
                Near(view.MinimumViewHeight, originalHeight + 52) && Near(ZoomTop(), zoomTop + 52),
                "Opening both recorded channels adds two 26 px bands without editing, selecting or seeking");
            Assert(expanded.Length == 6 && expanded.All(w => w.ImageSource.IsFrozen) &&
                expanded[0].Rect.Bottom <= expanded[1].Rect.Top && expanded[1].Rect.Bottom < ZoomTop() &&
                expanded.Select((w, i) => view.Hit(new(w.Rect.Left + w.Rect.Width / 2, w.Rect.Top + w.Rect.Height / 2)).Span.Id ==
                    new Item(Lane.Video, i / 2)).All(ok => ok),
                "Each expanded band hits its own video clip along the entire timeline");
            Assert(Pulse(expanded[0], .375) && !Pulse(expanded[1], .375) && !Pulse(expanded[2], .5) &&
                Pulse(expanded[3], .5) && Pulse(expanded[4], .375) && !Pulse(expanded[5], .375),
                "System and microphone waveforms follow cuts, duplication, reordering and speed independently");
            CheckGain(expanded);

            Gesture(Band(expanded[0], 1.5), 1.5);
            Assert(selection.SetEquals([video]), "Clicking the system band selects its video clip");
            Render(650, 245);
            Toggle(16);
            Render(650, 245);
            Assert(!view.AudioExpanded && Near(view.MinimumViewHeight, originalHeight) && Near(time, 1.5) &&
                edits == initialEdits && selection.SetEquals([video]), "Narrow header folds audio without changing selection or playhead");
            Render(height: 360);
            Gesture(Band(Waves()[3], 4), 4);
            Assert(selection.SetEquals([new(Lane.Video, 1)]), "The merged waveform still selects its owning clip");
            view.AudioExpanded = true;
            Render(height: 360);
            Gesture(Band(Waves()[3], 4), 4);
            view.SplitAtHead();
            Render(height: 360);
            var split = Waves();
            Assert(current.Clips.Length == 4 && selection.SetEquals([new(Lane.Video, 2)]) &&
                Near(current.Clips[1].Out, 2) && Near(current.Clips[2].In, 2) && split.Length == 8 &&
                !Pulse(split[3], .25) && Pulse(split[3], .75) && Pulse(split[5], .25) && !Pulse(split[5], .75),
                "Splitting from the microphone divides the clip and both waveforms at the same source sample");
            view.RemoveSelection();
            Render(height: 360);
            var kept = Waves();
            Assert(current.Clips.Length == 3 && Near(current.Duration, 8) && Near(current.Clips[2].In, 6) &&
                kept.Length == 6 && Pulse(kept[3], .75) && Pulse(kept[4], .375),
                "Ripple deletion removes the video and its recorded audio together");
            view.Snap = false;
            Gesture(Band(kept[0], 1.97), 1.47);
            view.Snap = true;
            var trimmed = Waves();
            Assert(Near(current.Clips[0].Out, 9) && Near(current.Duration, 7.5) &&
                Near(trimmed[0].Rect.Right, trimmed[1].Rect.Right) && Pulse(trimmed[0], .6) && !Pulse(trimmed[0], .27),
                "Dragging the system waveform edge trims the video and both channels together");
            Gesture(Band(trimmed[3], 2.5), 7);
            var moved = Waves();
            Assert(Near(current.Clips[^1].In, 1) && Pulse(moved[5], .75) && !Pulse(moved[4], .75) &&
                current.Microphone == capture.Microphone && current.Audio.SequenceEqual(capture.Audio),
                "Dragging a microphone band reorders its video clip and preserves independent music");

            foreach (var single in new[] { capture with { Microphone = null },
                capture with { HasAudio = false, SystemAudio = false }, capture with { Microphone = null, SystemAudio = false } })
            {
                view.SetProject(single);
                view.AudioExpanded = true;
                Render(height: 360);
                var waves = Waves();
                Assert(waves.Length == single.Clips.Length && Near(ZoomTop(), zoomTop + 26) &&
                    Pulse(waves[0], .375) == single.HasAudio && Pulse(waves[1], .5) == (single.Microphone != null),
                    $"One embedded band for {(single.SystemAudio ? "system only" : single.HasAudio ? "legacy mix" : "microphone only")}");
            }
            view.AudioExpanded = false;
            view.SetProject(original);
            Render(height: 360);
            Assert(Waves().Length == 0 && Near(ZoomTop(), zoomTop), "A silent project reserves no space for old waveforms");
            view.Peaks = view.MicrophonePeaks = [];
            view.PointerMove(new(-1, -1));
            Reset();
        }

        void CheckClipInfo()
        {
            // Any frame in the two label rows is independent of pointer hover and selection.
            view.PointerMove(new(-1, -1));
            int[] ZoomPixels(double end, float scale, bool auto)
            {
                view.SetProject(original with { Zooms = [new(1, end, scale, Follow: auto)] });
                var picture = Render();
                var rect = view.Hit(On(Lane.Zoom, 0, 1.2)).Bounds;
                var inside = new Int32Rect((int)rect.X + 9, (int)rect.Y + 2, (int)rect.Width - 18, (int)rect.Height - 4);
                var data = new int[inside.Width * inside.Height];
                picture.CopyPixels(inside, data, inside.Width * 4, 0);
                return data;
            }
            Assert(!ZoomPixels(2.5, 2, true).SequenceEqual(ZoomPixels(2.5, 2, false)),
                "Full-width camera labels distinguish automatic and manual modes");
            var narrow = ZoomPixels(1.45, 2, true);
            Assert(narrow.SequenceEqual(ZoomPixels(1.45, 2, false)) && !narrow.SequenceEqual(ZoomPixels(1.45, 3, true)),
                "A narrow camera block shows magnification without a clipped mode label");

            view.SetProject(original with { HasAudio = true });
            var frame = BitmapSource.Create(16, 9, 96, 96, PixelFormats.Bgr32, null,
                Enumerable.Repeat(0x3380BD, 16 * 9).ToArray(), 16 * 4);
            frame.Freeze();
            view.Frames = [frame];
            view.Peaks = [1];
            view.Magnify(16, 1.75);
            var zoomed = Render();
            var drawings = TimelineWaveforms.WaveDrawings(VisualTreeHelper.GetDrawing(view)).ToArray();
            var strip = drawings.Where(i => i.ImageSource == frame).ToArray();
            var band = drawings.Single(i => i.ImageSource != frame);
            Assert(strip.Length is > 1 and < 24 && strip.All(i => i.Rect.Bottom < band.Rect.Top),
                "Only visible thumbnails are painted and none overlap the folded waveform");
            var y = On(Lane.Zoom, 0, 1.75).Y;
            var edge = new Point(92, y);
            view.PointerMove(edge);
            var hovered = Render();
            Assert(view.Cursor == Cursors.Hand && Pixel(hovered, edge) != Pixel(zoomed, edge),
                "A clipped edge of a zoomed-in layer hovers as a body instead of a false trim handle");
            view.PointerMove(new(-1, -1));
            view.Frames = [];
            view.Peaks = [];
            Reset();
        }

        void CheckPalette()
        {
            current = original with
            {
                HasAudio = true, SystemAudio = true, Microphone = new("voice.flac"),
                Zooms = [new(.45, 3.25, 2), new(4, 6.5, 2.25f, Follow: false), new(7.2, 9.65)],
                Captions = [new(.5, 3.2, "选中视频片段"), new(3.4, 6.3, "调整麦克风音量"), new(6.5, 9.5, "预览并导出")],
                Annotations = [new(.8, 3.1, "arrow"), new(1.6, 4.5, "rect"), new(5, 8.6, "ellipse")],
                Audio = [new("轻快节奏.wav", .25, 0, 9.4)]
            };
            view.SetProject(current);
            view.AudioExpanded = true;
            view.PointerMove(new(-1, -1));
            var idle = Render(height: 320);
            // Sample the visible shading, but check the source colors before
            // WPF blends translucent, antialiased edges with the background.
            static IEnumerable<GeometryDrawing> Shapes(Drawing drawing)
            {
                if (drawing is GeometryDrawing shape) yield return shape;
                if (drawing is DrawingGroup group)
                    foreach (var child in group.Children)
                        foreach (var item in Shapes(child)) yield return item;
            }
            static bool SoftEdge(LinearGradientBrush edge, string top, string? bottom)
            {
                var stops = edge.GradientStops.OrderBy(s => s.Offset).ToArray();
                if (stops.Length < 2 || stops.Any(s => s.Color.A * edge.Opacity is <= 0 or >= 255)) return false;
                static bool Rgb(Color c, string hex) => Color.FromRgb(c.R, c.G, c.B) == Kit.B(hex).Color;
                return bottom == null
                    ? stops[0].Color.A > stops[^1].Color.A && stops.All(s => Rgb(s.Color, top))
                    : Rgb(stops[0].Color, top) && Rgb(stops[^1].Color, bottom);
            }
            var shapes = Shapes(VisualTreeHelper.GetDrawing(view)).ToArray();
            void Check(string name, Point point, string fill, string stroke, string? lowerFill = null, string? lowerStroke = null)
            {
                var hit = view.Hit(point);
                var layers = shapes.Where(d => d.Bounds.Contains(point)).ToArray();
                bool Body(LinearGradientBrush brush)
                {
                    bool At(double offset, string hex) => brush.GradientStops.Any(s => Near(s.Offset, offset) && s.Color == Kit.B(hex).Color);
                    return lowerFill == null ? At(.5, fill) : At(0, fill) && At(1, lowerFill);
                }
                int Light(double dy)
                {
                    var rgb = Pixel(idle, new(point.X, point.Y + dy));
                    return (byte)(rgb >> 16) + (byte)(rgb >> 8) + (byte)rgb;
                }
                Assert(Light(-7) > Light(7) && layers.Any(d => d.Brush is LinearGradientBrush brush && Body(brush)),
                    $"{Kit.Prefs.Theme} {name} gradient with a brighter top and matching palette");
                Assert(layers.Any(d => d.Pen?.Brush is LinearGradientBrush edge && SoftEdge(edge, stroke, lowerStroke)),
                    $"{Kit.Prefs.Theme} {name} translucent rim matches the palette");
                uint Rim(RenderTargetBitmap picture) => Pixel(picture, new(point.X, Math.Ceiling(hit.Bounds.Top)));
                uint normal = Rim(idle);
                view.PointerMove(new(point.X + 4, point.Y));
                uint hover = Rim(Render(height: 320));
                selection.Add(hit.Span.Id);
                view.Refresh();
                uint selected = Rim(Render(height: 320));
                Assert(hover != normal && selected != hover && selected != normal,
                    $"{Kit.Prefs.Theme} {name} idle, hovered and selected outlines differ");
                selection.Clear();
                view.PointerMove(new(-1, -1));
                view.Refresh();
            }
            var video = view.Hit(On(Lane.Video, 0, 2.7)).Bounds;
            Check("video", new(view.X(2.7), video.Top + 24), "#253B59", "#60A5FA");
            Check("system", new(view.X(2.7), video.Bottom - 39), "#164B61", "#38BDF8");
            Check("microphone", new(view.X(2.7), video.Bottom - 13), "#403568", "#A78BFA");
            Check("zoom", On(Lane.Zoom, 0, 2.7), "#603FF9", "#A793FF", "#492DE4", "#7453FF");
            Check("caption", On(Lane.Caption, 0, 2.7), "#3774BC", "#C0DDFE", "#2A62AE", "#608BD4");
            Check("annotation", On(Lane.Mark, 0, 2.7), "#C24470", "#FFBBD7", "#AB3061", "#CE527C");
            Check("overlapping annotation", On(Lane.Mark, 1, 3.7), "#C24470", "#FFBBD7", "#AB3061", "#CE527C");
            Check("music", On(Lane.Sound, 0, 2.7), "#27897B", "#73DBC6", "#1B665B", "#339988");

            var center = On(Lane.Zoom, 0, 1.85);
            var block = view.Hit(center).Bounds;
            var tab = new Point(block.Left + 5, center.Y);
            view.PointerMove(new(block.Left + 2, center.Y));
            Assert(view.Cursor == Cursors.SizeWE && Pixel(Render(height: 320), tab) != Pixel(idle, tab),
                $"{Kit.Prefs.Theme} hovering a trim tab lights the edge and shows the trim cursor");
            view.PointerMove(new(block.Left + 9, center.Y));
            Assert(view.Cursor == Cursors.Hand, "The clip body is draggable immediately inside the tab");
            view.PointerMove(new(-1, -1));
            if (Environment.GetCommandLineArgs().Contains("--palette"))
            {
                static float[] Peaks(double phase) => Enumerable.Range(0, 1800).Select(i =>
                    (float)(Math.Pow(.5 + .5 * Math.Cos(i * .027 + phase), 2) * Math.Abs(Math.Sin(i * .73 + phase)) * .64)).ToArray();
                view.Peaks = Peaks(0);
                view.MicrophonePeaks = Peaks(2);
                var version = typeof(Timeline).Assembly.GetName().Version!.ToString(3);
                var folder = Directory.CreateDirectory(Path.Combine("artifacts", "qa", version));
                void Save(string name, int width, int height)
                {
                    view.Refresh();
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(Render(width, height)));
                    using var file = File.Create(Path.Combine(folder.FullName, name + (Kit.Dark ? "" : "Light") + ".png"));
                    encoder.Save(file);
                }
                view.MoveHead(3.75, false);
                selection.Add(new(Lane.Zoom, 1));
                Save("TimelinePalette", 1200, 320);
                view.AudioExpanded = false;
                view.Frames = MioStudio.Media.MediaProbe.ThumbnailsAsync(
                    Path.Combine(AppContext.BaseDirectory, "Tour", "示例工程.mp4"), 20).GetAwaiter().GetResult();
                Save("TimelineFilm", 1200, 264);
                view.Frames = [];
                view.ShowFrames = false;
                Save("TimelineCompact", 540, 232);
                view.ShowFrames = true;
                selection.Clear();
                view.Peaks = view.MicrophonePeaks = [];
            }
            view.AudioExpanded = false;
            Reset();
        }

        var shortcut = EditorKeys.Gesture(Key.K, ModifierKeys.Control | ModifierKeys.Shift);
        Kit.Prefs.EditorShortcuts = new() { ["Split"] = shortcut, ["Copy"] = "" };
        Assert(shortcut == "Ctrl+Shift+K" && EditorKeys.Resolve(shortcut) == EditKey.Split &&
            EditorKeys.Resolve("Ctrl+B") == null && EditorKeys.Resolve("Ctrl+C") == null &&
            EditorKeys.Hint(EditKey.Split, "分割", "\t") == "分割\tCtrl+Shift+K", "Menu hints follow assigned and unbound editing keys");
        Assert(EditorKeys.Resolve("Ctrl+Shift+Z") == EditKey.Redo && EditorKeys.Resolve("Shift+=") == EditKey.ZoomIn &&
            EditorKeys.Gesture(Key.F4, ModifierKeys.Alt) == "", "Redo and zoom aliases, reserved system gesture");
        Kit.Prefs.EditorShortcuts.Clear();
        Assert(EditorKeys.Resolve("Ctrl+B") == EditKey.Split, "Default shortcuts restored");
        CheckLaneHeights();
        CheckClipInfo();
        CheckPalette();
        CheckLiveLayout();
        Render();
        Assert(On(Lane.Mark, 0, 1.5).Y < On(Lane.Mark, 1, 1.5).Y, "Overlapping annotations have distinct hit targets");
        double anchor = view.X(4.7);
        view.Magnify(2, 4.7);
        Assert(Near(view.X(4.7), anchor), "Zoom keeps the sample beneath the pointer");
        view.Fit();
        Gesture(new(view.X(2.011), 8), 2.011);
        Assert(Near(time, 121d / 60), "Ruler seeks to the closest frame");
        Gesture(On(Lane.Zoom, 0, 1.5), 1.5);
        int beforeReopen = refreshes;
        Gesture(On(Lane.Zoom, 0, 1.5), 1.5);
        Assert(refreshes == beforeReopen + 1 && selection.SetEquals([new Item(Lane.Zoom, 0)]),
            "Repeated click through the playhead reopens zoom properties");
        Gesture(On(Lane.Caption, 0, 1.6), 1.6, ModifierKeys.Control);
        Assert(selection.Count == 2, "Ctrl-click adds a different lane");
        int count = refreshes;
        Gesture(On(Lane.Zoom, 0, 1.7), 2.2);
        Assert(edits == 1 && refreshes == count + 1 && Near(current.Zooms[0].Start, 1.5)
            && Near(current.Captions[0].Start, 1.5), "Grouped drag commits once and refreshes the panel once");
        view.CopySelection();
        Seek(7);
        view.PasteAtHead();
        Assert(Near(current.Captions[^1].Start, 7) && Near(current.Zooms[^1].Start, 7), "Paste group at playhead");
        Seek(7.5);
        view.SplitAtHead();
        Assert(selection.Count == 2 && selection.All(id => Near(current.Spans().Single(s => s.Id == id).Start, 7.5)),
            "Split selects the new right-side pieces");

        Reset();
        Gesture(On(Lane.Zoom, 0, 2.48), 3.96);
        Assert(Near(current.Zooms[0].End, 4), "Resize snaps to nearby cue edges");
        Reset();
        view.Snap = false;
        Gesture(On(Lane.Zoom, 0, 2.48), 3.96);
        Assert(!Near(current.Zooms[0].End, 4), "Snap toggle bypasses edge attraction");
        view.Snap = true;
        Reset();
        Gesture(On(Lane.Video, 0, 1), 9);
        Assert(current.Clips[^1] == original.Clips[0] && selection.SetEquals([new(Lane.Video, 2)]),
            "Video reorder retains moved item selection");
        Reset();
        Gesture(new(view.X(1), 10), 4, ModifierKeys.Shift);
        view.RemoveSelection();
        Assert(Near(current.Duration, 7) && Near(current.SourceTime(1), 4), "Shift range and ripple delete");
        Reset();
        Gesture(new(view.X(1), 10), 4, ModifierKeys.Shift);
        var edge = new Point(40, view.Hit(On(Lane.Zoom, 0, 1.5)).Bounds.Bottom + 1);
        view.PointerDown(edge, MouseButton.Left, ModifierKeys.None);
        view.PointerMove(edge + new Vector(0, 15));
        view.ClearRange();
        view.RemoveSelection();
        Assert(Near(current.Duration, 7) && Near(current.SourceTime(1), 4), "Canceling a track resize preserves the edit range");
        Reset();
        Seek(2);
        view.MarkIn();
        Seek(3);
        view.MarkOut();
        view.ClearRange();
        view.RemoveSelection();
        Assert(current == original, "Escape clears the range");
        Seek(4);
        view.TrimToHead(true);
        Assert(Near(current.Clips[1].In, 4) && Near(time, 3), "Q trims start and returns to the cut");
        Seek(4);
        view.TrimToHead(false);
        Assert(Near(current.Clips[1].Out, 5), "W trims end");
        view.JumpBoundary(-1);
        Assert(Near(time, 3), "Jump to previous edit");
        Reset();
        var from = On(Lane.Zoom, 0, 1.4);
        view.PointerDown(from, MouseButton.Left, ModifierKeys.None);
        view.PointerMove(new(view.X(4), from.Y));
        view.ClearRange();
        Assert(current == original && selection.Count == 0, "Cancel active move without committing");
        Gesture(new(view.X(.4), from.Y), 2.7, y: On(Lane.Caption, 0, 1.4).Y);
        Assert(selection.SetEquals([new(Lane.Caption, 0), new(Lane.Zoom, 0)]), "Marquee selects across linked track types");
        Reset();
        (double Start, double End)? request = null;
        view.ZoomRequested += (s, e) => request = (s, e);
        var gap = new Point(view.X(3), from.Y);
        view.PointerMove(gap);
        Render();
        Assert(view.ZoomSlot(gap) == (3, 4) && view.ZoomSlot(from)==null, "Zoom hover stops at next cue and excludes occupied spans");
        Gesture(gap,3);
        Assert(request == (3, 4), "Click in gap places zoom at pointer");
        request=null;
        Gesture(gap,3.5);
        Assert(request==null, "Drag on free zoom space keeps box selection");
        current = current with { Zooms=[] };
        view.SetProject(current);
        Render();
        Seek(3);
        Gesture(gap,3);
        Assert(request == (3,5.5), "Empty zoom track accepts insert on playhead");
        Reset();
        var initial = current.Zooms[0];
        var body = On(Lane.Zoom, 0, 1.75);
        var zoomBounds = view.Hit(body).Bounds;
        // Ignore the selection rim and trim grips. The label and interior
        // should stay unchanged when selecting a zoom.
        int[] Interior(RenderTargetBitmap image)
        {
            var area = new Int32Rect((int)zoomBounds.Left + 9, (int)zoomBounds.Top + 5,
                (int)zoomBounds.Width - 18, (int)zoomBounds.Height - 10);
            var pixels = new int[area.Width * area.Height];
            image.CopyPixels(area, pixels, area.Width * 4, 0);
            return pixels;
        }
        view.PointerMove(new(-1, -1));
        var idle = Render();
        Gesture(body, 1.75);
        Seek(0);
        view.PointerMove(new(-1, -1));
        var active = Render();
        var rim = new Point(body.X, Math.Ceiling(zoomBounds.Top));
        Assert(Pixel(active, rim) != Pixel(idle, rim) && Interior(active).SequenceEqual(Interior(idle)),
            "Selecting a zoom adds its rim and trim grips without overlaying a curve or changing the label");
        int initialEdits = edits;
        Gesture(body, 2.05);
        var moved = current.Zooms[0];
        Assert(edits == initialEdits + 1 && Near(moved.Start, initial.Start + .3) && Near(moved.End, initial.End + .3) &&
            moved.Transition == initial.Transition && moved.ExitTransition == initial.ExitTransition,
            "Dragging the selected zoom body moves the clip without editing its ramp durations");
        Gesture(On(Lane.Zoom, 0, 1.32), 1.52);
        Assert(Near(current.Zooms[0].Start, 1.5) && Near(current.Zooms[0].End, moved.End),
            "Left grip trims the selected zoom without moving its end");
        Gesture(On(Lane.Zoom, 0, 2.78), 2.58);
        Assert(Near(current.Zooms[0].Start, 1.5) && Near(current.Zooms[0].End, 2.6),
            "Right grip trims the selected zoom without moving its start");
        Reset();
        CheckRecording();
        Kit.Prefs.Theme = "light";
        Kit.Prefs.English = true;
        Kit.SetTheme();
        CheckClipInfo();
        CheckPalette();
        view.ShowFrames = false;
        Render(720, 100);
        view.Reveal(new(Lane.Mark, 1));
        Render(720, 100);
        Assert(On(Lane.Mark, 1, 1.5).Y > On(Lane.Video, 0, 1.5).Y, "Compact window reveals bottom row with video pinned");
        view.PointerDown(new(view.X(.5), 8), MouseButton.Left, ModifierKeys.None);
        view.PointerMove(new(view.X(1), 8));
        view.Peaks = view.MicrophonePeaks = [1];
        view.Dispose();
        view.Dispose();
        Assert(view.LoadAudioPeaks().IsCompletedSuccessfully, "A retired timeline starts no new audio reads");
        selection.Clear();
        selection.Add(new(Lane.Mark, 0));
        view.PointerUp(new(view.X(2), 8), MouseButton.Left);
        Assert(Near(time, 1) && selection.SetEquals([new Item(Lane.Mark, 0)]) &&
            view.Peaks.Length == 0 && view.MicrophonePeaks.Length == 0,
            "Repeated editor teardown retires active gestures and releases recording data");
        Console.WriteLine($"MioStudio timeline: {passed} passed");
    }
}
