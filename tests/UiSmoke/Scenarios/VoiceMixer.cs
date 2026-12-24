using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using MioStudio.Media;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckVoiceMixerAsync()
    {
        var bar = Value<Border>("meter");
        var reading = Value<TextBlock>("meterLabel");
        var monitor = Value<Slider>("volumeTrack");
        CheckThat(bar.Width == 0 && reading.Text == "−25 dBFS", "Idle meter starts at -25 dBFS");
        Run("UpdateMeter", MathF.Pow(10, -26 / 20f));
        CheckThat(bar.Width == 0 && reading.Text == "−25 dBFS", "Quiet samples stay at the floor");
        Run("UpdateMeter", MathF.Pow(10, -12.5f / 20));
        CheckThat(Math.Abs(bar.Width - 32.5) < .001 && reading.Text == "−12.5 dBFS", "Half scale at -12.5 dBFS");
        Run("UpdateMeter", .5f);
        CheckThat(reading.Text == "−6 dBFS", "Half amplitude near -6 dBFS");
        Run("UpdateMeter", 1.2f);
        CheckThat(bar.Width == 65 && reading.Text == "0 dBFS", "Meter stays at full scale for overloads");
        monitor.Value = 0;
        CheckThat(bar.Width == 0 && reading.Text == "−25 dBFS", "Monitor mute resets the meter immediately");
        monitor.Value = 1;
        var screen = Path.Combine(ProjectStore.Home, "split.mp4");
        var micFile = Path.ChangeExtension(screen, ".mic.flac");
        Directory.CreateDirectory(ProjectStore.Home);
        File.Copy(Project().Source, screen);
        using (var make = new MediaProcess(["-f", "lavfi", "-i", "sine=frequency=880:duration=11:sample_rate=48000",
                   "-af", "volume=if(lt(t\\,4)\\,0\\,0.8):eval=frame", "-c:a", "flac", micFile], default))
            make.Finish(default);
        await window.OpenAsync(screen, PointerTrack.Empty, null, micFile);
        var beforeVoice = Project();
        var firstSave = ProjectStore.Load(Path.ChangeExtension(screen, ".miostudio"));
        CheckThat(firstSave is
            {
                Scene: { Wallpaper: "Midnight", PhysicalShadow: true, Border: false, ShadowLength: 35,
                    Padding: 0, BorderOpacity: 1 },
                Camera: { Motion: MotionMode.Responsive, Blur: 3, Tuning.Tracking: .5f },
                Cursor: { Size: 2, Smooth: .37f, Sway: 1, Blur: .3f, PressDurationMs: 335 },
                Shortcuts: { Animation: "dissolve", Size: .9f, Hold: .8f },
                Sounds: { Mouse: true, MouseVolume: .5f, Keyboard: false },
                CaptionStyle.Card.Size: 56, Microphone.Voice.Enabled: false
            } && firstSave.Scene == beforeVoice.Scene && !Value<History>("history").CanUndo,
            "A new profile starts recordings with No padding before the first save");
        var audioStrip = Value<Timeline>("timeline");
        var panel = Value<ContentControl>("inspector");
        Slider? SliderFor(string label) => Tree(panel).OfType<Slider>().SingleOrDefault(s => Name(s) == label);
        bool Enhancement() => Buttons(panel).Any(b => Name(b) == "麦克风人声美化");
        void ResetFader(string label)
        {
            var caption = Tree(panel).OfType<TextBlock>().Single(t => t.Text == label);
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
            typeof(MouseButtonEventArgs).GetProperty(nameof(press.ClickCount))!.SetValue(press, 2);
            caption.RaiseEvent(press);
        }
        CheckThat(beforeVoice is { HasAudio: true, SystemAudio: true, Microphone: not null } &&
            ProjectStore.Load(Path.ChangeExtension(screen, ".miostudio")).Microphone!.Path == micFile,
            "New capture stores a separate microphone alongside embedded system audio");
        for (int k = 0; k < 100 && (audioStrip.Peaks.Length == 0 || audioStrip.MicrophonePeaks.Length == 0); k++) await Task.Delay(50);
        CheckThat(audioStrip.Peaks.Length == 2400 && audioStrip.MicrophonePeaks.Length == 2400 &&
            audioStrip.MicrophonePeaks.Take(800).All(x => x == 0) && audioStrip.MicrophonePeaks.Skip(1000).Max() > .01 &&
            !audioStrip.Peaks.SequenceEqual(audioStrip.MicrophonePeaks), "Independent waveforms load on opening");
        Hit(Buttons(Rail()).Single(b => Name(b) == "音频"));
        CheckThat(CurrentTab() == "Mixer" && Enhancement() &&
            SliderFor("系统声音（全片）")?.Maximum == 2 && SliderFor("麦克风（全片）")?.Maximum == 4 &&
            !Buttons(panel).Single(b => Name(b) == "鼠标点击").IsEnabled &&
            !Buttons(panel).Single(b => Name(b) == "键盘输入").IsEnabled,
            "Audio module has both recorded channels and disables sounds without recorded actions");
        CheckThat(!Buttons(panel).Single(b => Name(b) == "配乐自动避让人声").IsEnabled &&
            beforeVoice.Ducking == null, "No ducking without imported music or an explicit user choice");
        Run("PickItem", Lane.Video, 0);
        CheckThat(Enhancement() && SliderFor("麦克风（全片）") != null && beforeVoice.Rows().Length == 2,
            "Both recorded channels belong to the video row");
        SliderFor("系统声音（全片）")!.Value = .32;
        Hit(Buttons(panel).First(b => Equals(b.Content, "静音")));
        CheckThat(Project().SourceGain == 0 && Project().Microphone!.Gain == 1, "Mute only loopback");
        Hit(Buttons(panel).Single(b => Equals(b.Content, "恢复")));
        CheckThat(Project().SourceGain == .32, "Unmute at the previous system level");
        await Save("SystemAudio", panel);
        Run("PickItem", Lane.Video, 0);
        window.UpdateLayout();
        var micFader = SliderFor("麦克风（全片）")!;
        double width = micFader.ActualWidth;
        CheckThat(Enhancement() && SliderFor("美化强度") == null && width > 0, "Microphone defaults to unprocessed");
        CheckThat(micFader is { Minimum: 0, Maximum: 4, TickFrequency: .01 } &&
            SliderFor("系统声音（全片）")!.Maximum == 2, "400% range is exclusive to the microphone");
        audioStrip.AudioExpanded = true;
        micFader.Value = .25;
        await Save("MicGain25", audioStrip);
        micFader.Value = 4;
        CheckThat(Project().Microphone!.Gain == 4 && Project().SourceGain == .32, "400% gain leaves system audio alone");
        await Save("MicGain400", audioStrip);
        audioStrip.AudioExpanded = false;
        var micInput = Tree(micFader.Parent).OfType<TextBox>().Single();
        micInput.Visibility = Visibility.Visible;
        micInput.Text = "325%";
        micInput.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, micInput, micFader)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        CheckThat(Project().Microphone!.Gain == 3.25, "Typed 325% maps to 3.25x");
        ResetFader("麦克风（全片）");
        CheckThat(Project().Microphone!.Gain == 1, "Double-click restores 100% microphone gain");
        micFader.Value = 1.35;
        Toggle("麦克风人声美化");
        var strength = SliderFor("美化强度")!;
        CheckThat(strength is { Minimum: 0, Maximum: 1, TickFrequency: .01 } &&
            strength.Value == VoiceEnhancement.DefaultStrength, "Microphone strength defaults to 70%");
        strength.Value = .31;
        strength.Value = .46;
        await Save("Microphone", panel);
        await Save("RecordingFolded", audioStrip);
        audioStrip.AudioExpanded = true;
        await Save("SplitRecording", audioStrip);
        CheckThat(audioStrip.AudioExpanded && beforeVoice.Rows().Length == Project().Rows().Length, "Expanding sound keeps the same timeline rows");
        CheckThat(Project().Microphone == new MicrophoneTrack(micFile, 1.35) { Voice = new(true, .46f) } &&
            Project().Volume == .32 && width == SliderFor("麦克风（全片）")!.ActualWidth, "Gain and enhancement stay independent");
        Run("Travel", false);
        CheckThat(Project().Microphone!.Voice == new VoiceEnhancement(true), "Undo a slider drag in one step");
        Run("Travel", true);
        Run("PickItem", Lane.Video, 0);
        Toggle("麦克风人声美化");
        CheckThat(SliderFor("美化强度") == null && !Project().Microphone!.Voice.Enabled, "Bypass hides strength");
        Toggle("麦克风人声美化");
        CheckThat(SliderFor("美化强度")!.Value == .46f, "Bypass remembers strength");
        ResetFader("美化强度");
        CheckThat(Project().Microphone!.Voice == new VoiceEnhancement(true), "Double-click resets strength");
        Hit(Buttons(panel).Last(b => Equals(b.Content, "静音")));
        CheckThat(Project().Microphone!.Gain == 0 && Project().SourceGain == .32, "Mute only microphone");
        Hit(Buttons(panel).Single(b => Equals(b.Content, "恢复")));
        CheckThat(Project().Microphone!.Gain == 1.35, "Unmute at the previous microphone level");
        audioStrip.MoveHead(2, false);
        audioStrip.MarkIn();
        audioStrip.MoveHead(5, false);
        audioStrip.MarkOut();
        audioStrip.RemoveSelection();
        CheckThat(Project().Clips is [{ Out: 2 }, { In: 5 }] && Project().Microphone!.Gain == 1.35 &&
            Project().SourceGain == .32, "Ripple deletion keeps both recorded channels on one shared clip list");
        await Save("LinkedCut", audioStrip);
        Run("Travel", false);
        CheckThat(audioStrip.AudioExpanded && Project().Clips.Length == 1, "Undo does not collapse the channels");
        Run("PickItem", Lane.Video, 0);
        CheckThat(Enhancement() && SliderFor("系统声音（全片）")!.Value == .32 &&
            SliderFor("视频原声（全片）") == null, "Split recording has one system fader on the video");
        Run("Commit", Project() with { Audio = [new(screen, 0, 0, 1)] }, null!, false);
        Run("PickItem", Lane.Sound, 0);
        CheckThat(CurrentTab() == "Audio" && !Enhancement() && SliderFor("音轨音量")?.Maximum == 2,
            "Imported music keeps a 200% range with no voice processing");
        var regions = new VoiceRegion[] { new(.26, .87) };
        Run("Commit", Project() with { Ducking = new(false, true, regions) }, null!, true);
        Toggle("配乐自动避让人声");
        CheckThat(Project().Ducking is { Enabled: true, Microphone: true } && SliderFor("压低幅度")?.Value == 12,
            "Re-enable cached narration without downloading a model");
        SliderFor("压低幅度")!.Value = 18;
        CheckThat(Project().Ducking!.ReductionDb == 18 && Project().Audio[0].Volume == 1 &&
            Project().Ducking!.Regions == regions, "Ducking never replaces a music fader or analysis");
        Toggle("配乐自动避让人声");
        CheckThat(Project().Ducking is { Enabled: false, ReductionDb: 18 } && SliderFor("压低幅度") == null,
            "Bypass preserves the reduction setting");
        Hit(Buttons(panel).Single(b => Equals(b.Content, "全片音频")));
        CheckThat(CurrentTab() == "Mixer" && Enhancement() && SliderFor("音轨音量") == null &&
            Value<HashSet<Item>>("selection").SetEquals([new(Lane.Sound, 0)]),
            "Returning to the full mix preserves the music selection");
        Hit(Buttons(panel).Single(b => Name(b) == Path.GetFileName(screen)));
        CheckThat(CurrentTab() == "Audio" && SliderFor("音轨音量") != null && !Enhancement(),
            "The music list reopens properties for a selected clip");
        Run("Commit", Project() with { SystemAudio = false, Microphone = null }, null!, false);
        Run("PickItem", Lane.Video, 0);
        CheckThat(!Enhancement() && SliderFor("视频原声（全片）")?.Maximum == 2, "Mixed legacy audio keeps its 200% range");
        while (Value<History>("history").CanUndo) Run("Travel", false);
        CheckThat(Project() == beforeVoice, "All mixer changes undo cleanly");
    }
}
