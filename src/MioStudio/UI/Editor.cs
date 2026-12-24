using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    enum Tab { Scene, Cursor, Input, Zoom, Mark, Captions, Audio, Clip, Webcam, Settings, SpeechCut, Mixer }
    Tab tab, toolTab;
    double time, playStart;
    readonly Stopwatch clock = new();
    readonly HashSet<Item> selection = [];
    PeriodicTimer? transport;
    long lastMeter;
    const double MeterWidth = 65, MeterFloor = -25;
    Timeline timeline = null!;
    TextBlock position = null!, length = null!, meterLabel = null!, notice = null!;
    Button play = null!, undo = null!, redo = null!;
    Border meter = null!;
    ModuleRail rail = null!, quickRail = null!;
    Grid toolbar = null!;
    Image screen = null!;
    Preview? preview;
    CancellationTokenSource? thumbnailJob;
    Item? Selected => selection.Count == 0 ? null : selection.Last();
    int Index(Lane lane) => Selected is Item id && id.Lane == lane ? id.Index : -1;

    static async Task LoadOverview(Project project, Timeline strip, CancellationToken token)
    {
        async Task LoadWave(string path, bool microphone)
        {
            try
            {
                var peaks = await MediaProbe.WaveformAsync(path, 2400, 0, project.SourceDuration, token);
                if (token.IsCancellationRequested) return;
                if (microphone) strip.MicrophonePeaks = peaks;
                else strip.Peaks = peaks;
                strip.Refresh();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!token.IsCancellationRequested) App.Log(ex); }
        }
        try
        {
            var frames = await MediaProbe.ThumbnailsAsync(project.Source, Math.Clamp((int)(project.Duration * 2), 8, 32), token);
            if (token.IsCancellationRequested) return;
            strip.Frames = frames;
            strip.Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) App.Log(ex); }
        if (token.IsCancellationRequested) return;
        await Task.WhenAll(project.HasAudio ? LoadWave(project.Source, false) : Task.CompletedTask,
            project.Microphone is { } mic ? LoadWave(mic.Path, true) : Task.CompletedTask);
    }
    void ReleaseEditor()
    {
        Pause();
        speechReview = null;
        drawTool = null;
        drawing = null;
        draft = null;
        framing = null;
        webcamDraft = null;
        shown = (-1, -1);
        thumbnailJob?.Cancel();
        thumbnailJob?.Dispose();
        thumbnailJob = null;
        preview?.Dispose();
        preview = null;
        autosave.Stop();
        ReleaseWorkspace();
    }
    void ResetPreview()
    {
        Pause();
        preview?.Dispose();
        notice.Text = "";
        int resolution = Prefs.PreviewDivisor > 0 ? Math.Max(P.Width, P.Height) / Prefs.PreviewDivisor : Prefs.PreviewWidth;
        preview = new(screen, Math.Clamp(resolution, 160, 4096)) { MonitorGain = (float)volumeTrack.Value };
        preview.Failed += error => { Pause(); notice.Text = error; };
        preview.AudioError += error => { meterLabel.ToolTip = error; meterLabel.Foreground = B("Red"); };
        Present();
    }
    void Play()
    {
        if (clock.IsRunning) { Pause(); return; }
        if (time >= P.Duration - .005) Seek(0);
        StartPlayback(time);
    }
    void StartPlayback(double at)
    {
        playStart = at;
        preview?.Play(at);
        play.Content = Glyph("\uE769", 15, "Base");
        clock.Restart();
        Present();
        overlay?.InvalidateVisual();
        transport = new PeriodicTimer(TimeSpan.FromSeconds(1d / Prefs.PreviewRate));
        _ = DrivePlayback(transport);
    }
    void Pause()
    {
        if (!clock.IsRunning) return;
        clock.Stop();
        if (audition != null)
        {
            audition = null;
            time = auditionOrigin;
            timeline.MoveHead(time, true);
            position.Text = Clock(time, true);
            auditionStopped?.Invoke();
            auditionStopped = null;
        }
        overlay?.InvalidateVisual();
        transport?.Dispose();
        transport = null;
        preview?.Pause();
        play.Content = Glyph("\uE768", 15, "Base");
        UpdateMeter(0);
        if (history != null) RenderStage();
    }
    async Task DrivePlayback(PeriodicTimer timer)
    {
        try
        {
            // A periodic timer coalesces missed ticks. Dispatcher work must not
            // extend the next frame's deadline or enqueue obsolete requests.
            while (await timer.WaitForNextTickAsync() && timer == transport) Tick();
        }
        catch (Exception ex)
        {
            if (timer == transport) { Pause(); Error(ex); }
        }
    }
    void Tick()
    {
        if (preview?.AudioTime is { } audioTime)
        {
            playStart = Math.Max(audition != null ? auditionTime : time, audioTime);
            clock.Restart();
        }
        double nextTime = playStart + clock.Elapsed.TotalSeconds;
        if (audition != null)
        {
            auditionTime = Math.Min(audition.End, nextTime);
            time = Math.Min(P.Duration, audition.OriginalTime(auditionTime));
        }
        else time = Math.Min(P.Duration, nextTime);
        if (Environment.TickCount64 - lastMeter > 65)
        {
            lastMeter = Environment.TickCount64;
            UpdateMeter(preview?.Peak ?? 0);
        }
        Present();
        if (audition != null ? auditionTime >= audition.End : time >= P.Duration) Pause();
    }
    static double MeterFraction(double db) => (db - MeterFloor) / -MeterFloor;
    void UpdateMeter(float peak)
    {
        // Silence and sub-floor samples share the same empty reading.
        double db = peak > 0 ? Math.Clamp(20 * Math.Log10(peak), MeterFloor, 0) : MeterFloor;
        meter.Width = MeterWidth * MeterFraction(db);
        meterLabel.Text = Math.Round(db, 1).ToString("0.#;−0.#;0", System.Globalization.CultureInfo.CurrentCulture) + " dBFS";
    }
    void Present(bool follow = false)
    {
        position.Text = Clock(time, true);
        length.Text = Clock(P.Duration, true);
        timeline.MoveHead(time, follow || clock.IsRunning);
        RenderStage();
    }
    void RenderStage()
    {
        if (audition != null)
        {
            preview?.Request(audition.Model, auditionTime);
            return;
        }
        var model = PreviewModel();
        StageCursor();
        if (!clock.IsRunning && !Prefs.PausedBlur)
            model = model with { Cursor = model.Cursor with { Blur = 0 }, Camera = model.Camera with { Blur = 0 },
                Webcam = model.Webcam is { } cam ? cam with { Blur = 0 } : null,
                Shortcuts = model.Shortcuts with { SuppressMotionBlur = true } };
        preview?.Request(model, StageTime);
        if (!clock.IsRunning) overlay?.InvalidateVisual();
    }
    void Seek(double t, bool follow = false) { Pause(); time = Math.Clamp(t, 0, P.Duration); Present(follow); }
    void Step(int n) => Seek(time + n / Math.Max(1, P.Fps), true);

    void SelectTrack()
    {
        if (Selected is not Item id) { Inspect(); return; }
        tab = id.Lane switch
        {
            Lane.Video => Tab.Clip,
            Lane.Zoom => Tab.Zoom,
            Lane.Sound => Tab.Audio,
            Lane.Caption => Tab.Captions,
            _ => Tab.Mark
        };
        ShowInspector();
    }
    void Commit(Project next, string? group = null, bool inspect = false)
    {
        Pause();
        bool aspectChanged = next.Scene.Aspect != P.Scene.Aspect;
        history!.Commit(next, group);
        if (aspectChanged) Toolbar();
        Changed(inspect);
    }
    // Appearance edits do not alter clip timing or the playing audio stream.
    void CommitAppearance(Project next, string? group = null)
    {
        if (audition != null) Pause();
        history!.Commit(next, group);
        Changed(group == null, live: true);
    }
    void Changed(bool inspect, bool live = false)
    {
        undo.IsEnabled = history!.CanUndo;
        redo.IsEnabled = history.CanRedo;
        if (speechReview != null && !speechReview.Matches(P))
        {
            ClearSpeechReview();
            inspect = true;
        }
        timeline.SetProject(P);
        refreshZoomHint?.Invoke();
        if (live) Present(); else Seek(time);
        if (inspect) Inspect();
        UpdateTitle();
        autosave.Stop();
        if (Dirty) autosave.Start();
        else ForgetRecovery();
    }
    void Travel(bool forward)
    {
        Pause();
        if (forward) history!.Redo(); else history!.Undo();
        selection.Clear();
        Toolbar();
        timeline.Refresh();
        Changed(true);
    }
    void PickItem(Lane lane, int index)
    {
        selection.Clear();
        selection.Add(new(lane, index));
        timeline.Refresh();
        timeline.Reveal(new(lane, index));
        SelectTrack();
    }
    void Split() => timeline.SplitAtHead();
    void Duplicate() => timeline.DuplicateSelection();
    void Remove() => timeline.RemoveSelection();

    void Shortcuts(object sender, KeyEventArgs e)
    {
        if (PressMenu.HandleKey(e)) return;
        if (working || Keyboard.FocusedElement is TextBox { IsVisible: true }) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.FocusedElement is MarkStyleButton && key is Key.Space or Key.Enter) return;
        if (Keyboard.FocusedElement is AngleDial && key is Key.Left or Key.Right or Key.Up or Key.Down) return;
        if (key is Key.LeftShift or Key.RightShift) { ConstrainDrawing(true); return; }
        bool gesture = drawing != null || framing != null || webcamDraft != null;
        if (key == Key.Escape && audition != null) { Pause(); e.Handled = true; return; }
        if (key == Key.Escape && (drawTool != null || gesture))
        {
            CancelCanvas();
            e.Handled = true;
            return;
        }
        if (gesture) { e.Handled = true; return; }
        var focusedRail = rail?.IsKeyboardFocusWithin == true ? rail : quickRail;
        if (focusedRail?.IsKeyboardFocusWithin == true && Keyboard.Modifiers == ModifierKeys.None && focusedRail.Navigate(key))
        {
            e.Handled = true;
            return;
        }
        var command = EditorKeys.Resolve(EditorKeys.Gesture(key, Keyboard.Modifiers));
        if (command == null || history == null && command != EditKey.Open) return;
        e.Handled = true;
        if (e.IsRepeat && command is not (EditKey.Back or EditKey.Forward or EditKey.ZoomIn or EditKey.ZoomOut)) return;
        RunEdit(command.Value);
    }

    void RunEdit(EditKey command)
    {
        switch (command)
        {
            case EditKey.Open: OpenDialog(); break;
            case EditKey.Save: Save(); break;
            case EditKey.SaveAs: Save(true); break;
            case EditKey.Undo: Travel(false); break;
            case EditKey.Redo: Travel(true); break;
            case EditKey.Split: Split(); break;
            case EditKey.Duplicate: Duplicate(); break;
            case EditKey.Copy: timeline.CopySelection(); break;
            case EditKey.Paste: timeline.PasteAtHead(); break;
            case EditKey.SelectAll: timeline.SelectAll(); break;
            case EditKey.TrimLeft: timeline.TrimToHead(true); break;
            case EditKey.TrimRight: timeline.TrimToHead(false); break;
            case EditKey.MarkIn: timeline.MarkIn(); break;
            case EditKey.MarkOut: timeline.MarkOut(); break;
            case EditKey.Previous: timeline.JumpBoundary(-1); break;
            case EditKey.Next: timeline.JumpBoundary(1); break;
            case EditKey.Clear: timeline.ClearRange(); break;
            case EditKey.Zoom: AddZoom(); break;
            case EditKey.Caption: AddCaption(); break;
            case EditKey.Fit: timeline.Fit(); break;
            case EditKey.ZoomIn: timeline.Magnify(1.5); break;
            case EditKey.ZoomOut: timeline.Magnify(2d / 3); break;
            case EditKey.Export: ExportDialog(); break;
            case EditKey.Play: Play(); break;
            case EditKey.Delete: Remove(); break;
            case EditKey.Back: Step(-1); break;
            case EditKey.Forward: Step(1); break;
            case EditKey.First: Seek(0, true); break;
            case EditKey.Last: Seek(P.Duration, true); break;
            default: AddMark(MarkCommands.First(pair => pair.Value == command).Key); break;
        }
    }
}
