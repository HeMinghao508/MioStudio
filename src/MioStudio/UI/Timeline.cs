using System.Windows;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Media;

namespace MioStudio.UI;

internal sealed partial class Timeline : FrameworkElement, IDisposable
{
    readonly HashSet<Item> selected;
    Project project;
    double playTime;
    public BitmapSource[] Frames { get; set; } = [];
    public event Action<double>? Seek;
    public event Action? SelectionChanged;
    public event Action<Project>? Edited;
    public event Action<double, double>? ZoomRequested;
    public event Action? Started;
    public event Action? ViewChanged;
    public event Action? VideoHeightChanged;

    public Timeline(Project p, HashSet<Item> selection)
    {
        project = p;
        musicEnvelope = MusicEnvelope.Create(p);
        duration = p.Duration;
        rows = p.Rows();
        MeasureRows();
        selected = selection;
        ClipToBounds = true;
        Focusable = true;
        SizeChanged += ResizeViewport;
        Loaded += StartAudioPeaks;
        Unloaded += (_, _) => { CancelGesture(); StopAudioPeaks(); };
        autoPan.Tick += AutoPan;
    }

    void StartAudioPeaks(object sender, RoutedEventArgs e) => _ = LoadAudioPeaks();
    void ResizeViewport(object sender, SizeChangedEventArgs e) => ZoomTo(zoom);

    // A retired editor shares its selection with the next one. End capture
    // now so a later Unloaded cannot restore the old selection or seek.
    public void Dispose()
    {
        if (retired) return;
        retired = true;
        Loaded -= StartAudioPeaks;
        SizeChanged -= ResizeViewport;
        if (mode != Mode.None) FinishGesture();
        autoPan.Stop();
        autoPan.Tick -= AutoPan;
        StopAudioPeaks();
        if (readers == 0) peakWorker.Dispose();
        Seek = null;
        SelectionChanged = Started = ViewChanged = VideoHeightChanged = null;
        Edited = null;
        ZoomRequested = null;
        clipboard = null;
        review = null;
        Frames = [];
        Peaks = MicrophonePeaks = [];
        Refresh();
    }

    static bool AudioLayoutChanged(AudioClip[] old, AudioClip[] next)
    {
        if (old == next) return false;
        if (old.Length != next.Length) return true;
        // Gain changes only rescale the existing waveform in its band.
        for (int i = 0; i < old.Length; i++)
        {
            var a = old[i];
            var b = next[i];
            if (a.Path != b.Path || a.Start != b.Start || a.In != b.In || a.Out != b.Out || a.Speed != b.Speed)
                return true;
        }
        return false;
    }

    public void SetProject(Project p)
    {
        if (mode == Mode.ResizeRow) CancelGesture();
        else if (mode != Mode.None) FinishGesture();
        bool audioChanged = AudioLayoutChanged(project.Audio, p.Audio);
        int previousHeight = PrimaryHeight;
        var tracksChanged = p.Clips != project.Clips || p.Zooms != project.Zooms || p.Captions != project.Captions ||
                            p.Annotations != project.Annotations || audioChanged ||
                            p.HasAudio != project.HasAudio || p.SystemAudio != project.SystemAudio ||
                            p.Microphone?.Path != project.Microphone?.Path;
        bool levelsChanged = p.SourceGain != project.SourceGain || p.Microphone?.Gain != project.Microphone?.Gain;
        bool musicChanged = p.Audio != project.Audio;
        bool envelopeChanged = p.Ducking != project.Ducking || p.Clips != project.Clips ||
            (p.Audio.Length == 0) != (project.Audio.Length == 0) ||
            p.Ducking?.Audible(p) != project.Ducking?.Audible(project);
        if (envelopeChanged) musicEnvelope = MusicEnvelope.Create(p);
        project = p;
        if (!tracksChanged)
        {
            if (envelopeChanged || !selected.SetEquals(paintedSelection)) Refresh();
            else if (levelsChanged || musicChanged)
            {
                ApplyWaveGains();
                if (levelsChanged) recordingLevels = null;
                InvalidateVisual();
            }
            return;
        }
        rows = p.Rows();
        MeasureRows();
        if (PrimaryHeight != previousHeight) VideoHeightChanged?.Invoke();
        if (Math.Abs(duration - p.Duration) > 1e-8) markIn = markOut = null;
        duration = p.Duration;
        if (audioChanged && IsLoaded) _ = LoadAudioPeaks();
        ZoomTo(zoom);
    }

    public void MoveHead(double t, bool follow)
    {
        playTime = t;
        if (follow && (X(t) > Right || X(t) < Gutter))
        {
            offset = Limit(t - .12 * Visible);
            Refresh();
        }
        else InvalidateVisual();
    }

    void RefreshSelection()
    {
        // Scrubbing, dragging a range and clicking an already selected clip
        // change only the overlays. Reuse the strip and its waveform bitmaps.
        if (selected.SetEquals(paintedSelection)) InvalidateVisual();
        else Refresh();
    }

    public void Refresh()
    {
        scroll = Math.Clamp(scroll, 0, Overflow);
        cache = recordingLevels = null;
        waveScales.Clear();
        InvalidateVisual();
    }
}
