using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    async Task AddAudio()
    {
        if (Pick("Audio|*.wav;*.mp3;*.flac;*.aac;*.m4a;*.ogg;*.opus;*.mp4") is not { } file) return;
        var project = P;
        try
        {
            var info = await MediaProbe.ReadAsync(file);
            if (!info.HasAudio) throw new InvalidDataException(L("文件没有音轨。", "No audio track."));
            if (history == null || project != P) return;
            double start = Math.Min(time, Math.Max(0, P.Duration - .1));
            Commit(P with { Audio = [.. P.Audio, new(file, start, 0, Math.Min(info.Duration, P.Duration - start), SourceDuration: info.Duration)] });
            PickItem(Lane.Sound, P.Audio.Length - 1);
        }
        catch (Exception ex) { Error(ex); }
    }

    void RecordedVolume(StackPanel c, bool microphone)
    {
        double Volume() => microphone ? P.Microphone!.Volume : P.Volume;
        bool Muted() => microphone ? P.Microphone!.Muted : P.SourceMuted;
        string MuteLabel() => Volume() == 0 || Muted() ? L("恢复", "Unmute") : L("静音", "Mute");
        var label = microphone ? L("麦克风（全片）", "Microphone · all clips") :
            P.SystemAudio ? L("系统声音（全片）", "System audio · all clips") : L("视频原声（全片）", "Source audio · all clips");
        void Change(double volume, bool muted, bool refresh)
        {
            var next = microphone ? P with { Microphone = P.Microphone! with { Volume = volume, Muted = muted } }
                : P with { Volume = volume, SourceMuted = muted };
            Commit(next, refresh ? null : microphone ? "micVol" : "videoVol", refresh);
        }
        var mute = Btn(MuteLabel(), () => Change(Volume() == 0 ? 1 : Volume(), Volume() > 0 && !Muted(), true), "Field");
        mute.Width = Kit.Prefs.English ? 70 : 52;
        var fader = Range(label, 0, microphone ? MicrophoneTrack.MaxVolume : 2, Volume(), x =>
        {
            Change(x, false, false);
            mute.Content = MuteLabel();
        }, Percent, .01, 1);
        c.Children.Add(Pair(fader, mute.Pad(12, 6, 0, 0)));
    }

    void MicrophonePanel(StackPanel c)
    {
        RecordedVolume(c, true);
        VoiceEnhancement Current() => P.Microphone!.Voice;
        void Update(VoiceEnhancement voice, string? group = null) =>
            Commit(P with { Microphone = P.Microphone! with { Voice = voice } }, group, inspect: group == null);
        c.Children.Add(Toggle(L("麦克风人声美化", "Enhance microphone"), Current().Enabled,
            on => Update(Current() with { Enabled = on })).Pad(0, 10, 0, 0));
        if (Current().Enabled)
            c.Children.Add(Range(L("美化强度", "Enhancement strength"), 0, 1, Current().Strength,
                x => Update(Current() with { Strength = (float)x }, "micVoice"), Percent, .01, VoiceEnhancement.DefaultStrength));
    }

    // The module always edits the whole mix, even if a music clip is selected.
    void MixerPanel(StackPanel panel)
    {
        if (P.HasAudio || P.Microphone != null)
        {
            panel.Children.Add(Txt(L("全片音量", "Volume for all clips"), 13, "Text", true));
            if (P.HasAudio) RecordedVolume(panel, false);
            if (P.Microphone != null) MicrophonePanel(panel);
            panel.Children.Add(Separator());
        }
        MusicPanel(panel);
        panel.Children.Add(Separator());
        ActionSoundsPanel(panel);
    }

    void AudioPanel(StackPanel panel)
    {
        int i = Index(Lane.Sound);
        if ((uint)i < (uint)P.Audio.Length)
        {
            var clip = P.Audio[i];
            var mix = Btn(L("全片音频", "All audio"), () => OpenTab(Tab.Mixer), "Field");
            panel.Children.Add(Pair(Txt(Path.GetFileName(clip.Path), 13, "Text", true).Tip(clip.Path),
                mix.Pad(8, 0, 0, 0)));
            panel.Children.Add(Range(L("音轨音量", "Track volume"), 0, 2, clip.Volume, x =>
            {
                if ((uint)i < (uint)P.Audio.Length)
                    Commit(P with { Audio = P.Audio.Replace(i, P.Audio[i] with { Volume = x }) }, "track" + i);
            }, Percent));
            panel.Children.Add(Separator());
        }
        MusicPanel(panel);
    }

    void MusicPanel(StackPanel panel)
    {
        string label = L("导入音频", "Import audio");
        var import = ActionButton("\uE710", label, () => _ = AddAudio());
        AutomationProperties.SetName(import, label);
        panel.Children.Add(Pair(Txt(L("配乐", "Music"), 13, "Text", true), import));
        DuckingPanel(panel);
        int selected = Index(Lane.Sound);
        for (int n = 0; n < P.Audio.Length; n++)
        {
            int index = n;
            var clip = P.Audio[n];
            bool active = selected == index;
            var title = Path.GetFileName(clip.Path);
            var row = Pair(Txt(title, 12, active ? "Bright" : "Text"),
                Txt(Clock(clip.Start, true), 11, active ? "Bright" : "Muted").Pad(7, 0, 0, 0));
            var button = Btn(row, () =>
            {
                if ((uint)index < (uint)P.Audio.Length) Reveal(Lane.Sound, index);
            }, active ? "Tint" : "Field").Tip(clip.Path);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(button, title);
            panel.Children.Add(button.Pad(0, 6, 0, 0));
        }
    }

    void ActionSoundsPanel(StackPanel panel)
    {
        var audio = P.Sounds;
        bool mouse = P.Events(P.Pointer.Clicks, static e => e.Time).Any();
        bool taps = P.Pointer.Taps.Length > 0
            ? P.Events(P.Pointer.Taps, static t => t).Any()
            : P.Events(P.Pointer.Keys, static k => k.Time).Any();
        void Sound(ActionSounds s, string? group = null) => Commit(P with { Sounds = s }, group, group == null);
        panel.Children.Add(Txt(L("操作音效", "Action sounds"), 13, "Text", true).Pad(0, 3, 0, 6));
        void Switch(string name, bool enabled, bool available, Action<bool> change)
        {
            var control = Toggle(name, enabled, change);
            control.IsEnabled = available;
            panel.Children.Add(control);
        }
        Switch(L("鼠标点击", "Mouse clicks"), audio.Mouse, mouse, on => Sound(P.Sounds with { Mouse = on }));
        if (mouse && audio.Mouse)
        {
            panel.Children.Add(Choices([L("经典", "Classic"), L("机械", "Mechanical")], audio.Preset == "mechanical" ? 1 : 0,
                i => Sound(P.Sounds with { Preset = i == 1 ? "mechanical" : "classic" })).Pad(-2, 3, -2, 0));
            panel.Children.Add(Range(L("点击音量", "Click volume"), 0, 1, audio.MouseVolume,
                x => Sound(P.Sounds with { MouseVolume = (float)x }, "mouseVolume"), Percent, .01, 1));
        }
        Switch(L("键盘输入", "Typing"), audio.Keyboard, taps, on => Sound(P.Sounds with { Keyboard = on }));
        if (taps && audio.Keyboard)
            panel.Children.Add(Range(L("键盘音量", "Typing volume"), 0, 1, audio.KeyboardVolume,
                x => Sound(P.Sounds with { KeyboardVolume = (float)x }, "keyVolume"), Percent, .01, .8));
        if (!mouse || !taps)
            panel.Children.Add(Note(L("没有对应操作记录的音效不可用。", "Sounds require recorded actions.")));
        else if (P.Pointer.Taps.Length == 0)
            panel.Children.Add(Note(L("此录制仅有组合键记录，普通输入没有音效。", "Only recorded shortcuts have typing sounds in this recording.")));
    }
}
