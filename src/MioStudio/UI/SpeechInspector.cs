using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Transcription;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    StackPanel? captionEditor;
    CancellationTokenSource? modelCheck;

    void ReleaseSpeechSection()
    {
        modelCheck?.Cancel();
        captionEditor = null;
    }

    StackPanel CreateCaptionEditor(StackPanel panel)
    {
        var editor = captionEditor = Stack();
        var options = Stack();
        var progress = new SpeechProgress(() => speechJob?.Cancel());
        var actions = Stack();
        var details = Stack(options, progress.View, actions, Separator());
        details.Visibility = Visibility.Collapsed;
        var caret = Glyph("\uE70D", 11, "Muted");
        var label = L("本地语音识别", "Transcribe locally");
        Button header = null!;
        header = Btn(Pair(Row(Glyph("\uE720", 15).Pad(0, 0, 8, 0), Txt(label, 13, "Text", true)), caret),
            ToggleSection, "Field");
        header.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        header.Height = 33;
        header.Padding = new(11, 4, 11, 4);
        AutomationProperties.SetName(header, label);
        panel.Children.Add(Stack(header, details));
        panel.Children.Add(editor);
        return editor;

        void ToggleSection()
        {
            if (working) return;
            bool expand = details.Visibility != Visibility.Visible;
            caret.Text = expand ? "\uE70E" : "\uE70D";
            AutomationProperties.SetItemStatus(header, expand ? L("已展开", "Expanded") : L("已收起", "Collapsed"));
            details.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            progress.Reset();
            if (!expand)
            {
                modelCheck?.Cancel();
                options.Children.Clear();
                actions.Children.Clear();
                return;
            }
            Pause();
            Refresh();
            Fade(details);
            header.BringIntoView();
        }

        void Select(string? file)
        {
            if (file == null || working) return;
            Prefs.Model = file;
            SavePrefs();
            progress.Reset();
            Refresh();
        }

        async Task Verify(SpeechModel model)
        {
            using var check = modelCheck = new CancellationTokenSource();
            bool valid;
            try { valid = await model.IsInstalledAsync(check.Token); }
            catch (OperationCanceledException) when (check.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.Log(ex);
                valid = false;
            }
            finally { if (modelCheck == check) modelCheck = null; }
            if (!check.IsCancellationRequested && captionEditor == editor && details.Visibility == Visibility.Visible) Refresh(valid);
        }

        async Task Start(SpeechModel? download, string path)
        {
            if (working) return;
            if (download == null && !File.Exists(path)) { Refresh(); return; }
            actions.Visibility = Visibility.Collapsed;
            header.IsEnabled = editor.IsEnabled = options.IsEnabled = false;
            try
            {
                if (download != null)
                {
                    bool ok = await RunSpeechJob(progress, token => download.DownloadAsync(
                        progress.Stage(L($"正在下载 {download.Name}", $"Downloading {download.Name}")), token));
                    if (ok) progress.Finish(L("下载完成，已通过校验。", "Download verified."));
                    Refresh(ok);
                }
                else await TranscribeAsync(path, progress);
            }
            finally
            {
                actions.Visibility = Visibility.Visible;
                header.IsEnabled = editor.IsEnabled = options.IsEnabled = true;
            }
        }

        void Refresh(bool? verified = null)
        {
            modelCheck?.Cancel();
            var model = SpeechModel.FromPath(Prefs.Model);
            string path = model?.FilePath ?? Prefs.Model!;
            bool exists = File.Exists(path);
            bool checking = model != null && exists && verified == null;
            bool ready = exists && (model == null || verified == true);
            options.Children.Clear();
            actions.Children.Clear();
            options.Children.Add(Txt(L("Whisper 模型", "Whisper model"), 12, "Muted", true).Pad(0, 10, 0, 0));

            void Choice(string title, string detail, bool selected, Action choose)
            {
                var mark = Glyph(selected ? "\uE73E" : "\uECCA", 15, selected ? "Bright" : "Muted");
                var row = Btn(Pair(Stack(Txt(title, 13, selected ? "Bright" : "Text", true),
                    Txt(detail, 11, "Muted").Pad(0, 3, 0, 0)), mark.Pad(7, 0, 0, 0)),
                    choose, selected ? "Tint" : "Field");
                row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Padding = new(10, 6, 10, 6);
                AutomationProperties.SetName(row, title);
                options.Children.Add(row.Pad(0, 5, 0, 0));
            }
            foreach (var item in new[] { SpeechModel.Tiny, SpeechModel.Small })
            {
                string status = !File.Exists(item.FilePath) ? L("未下载", "Not downloaded")
                    : item != model ? L("已缓存", "Cached")
                    : checking ? L("校验中…", "Checking…")
                    : ready ? L("已下载", "Installed") : L("校验失败", "Invalid file");
                var hint = item == SpeechModel.Tiny ? L("快速", "Fast") : L("高精度", "Accurate");
                Choice(item.Name, $"{hint}  ·  {item.Size}  ·  {status}", item == model, () => Select(item.FilePath));
            }
            void Browse() => Select(Pick("Whisper GGML|*.bin"));
            Choice(L("本地文件…", "Local file…"), model != null ? L("选择 GGML 模型", "Choose a GGML model")
                : exists ? Path.GetFileName(path) : L("找不到文件", "File missing"), model == null, Browse);
            options.Children.Add(Txt(L("语音语言", "Spoken language"), 12, "Muted", true).Pad(0, 10, 0, 0));
            string[] codes = ["auto", "zh", "en"];
            options.Children.Add(Choices([L("自动", "Auto"), "中文", "English"], Array.IndexOf(codes, Prefs.Language),
                i => { Prefs.Language = codes[i]; SavePrefs(); Refresh(verified); }).Pad(-2, 6, -2, 8));
            options.Children.Add(Note(ready || checking
                ? L("本机识别时间轴混音。生成的字幕会替换原字幕，可撤销。", "Transcribe the timeline mix locally. Replacing captions can be undone.")
                : model == null ? L("请选择可信的 GGML 文件。", "Choose a trusted GGML file.")
                : L("从 Hugging Face 下载模型。识别在本机完成。", "Download from Hugging Face and transcribe locally.")));

            string title = ready || checking ? L("生成字幕", "Generate captions")
                : model == null ? L("重新选择文件", "Locate file")
                : (exists ? L("重新下载 ", "Download again ") : L("下载 ", "Download ")) + model.Name;
            var action = ActionButton(ready || checking ? "\uE768" : model == null ? "\uE8E5" : "\uE896", title, () =>
            {
                if (model == null && !ready) Browse();
                else _ = Start(ready ? null : model, path);
            }, true);
            AutomationProperties.SetName(action, title);
            action.Height = 34;
            action.IsEnabled = !checking;
            actions.Children.Add(action.Pad(0, 6, 0, 0));
            if (checking) _ = Verify(model!);
        }
    }

    async Task TranscribeAsync(string modelPath, SpeechProgress progress)
    {
        var before = P;
        string language = Prefs.Language;
        Caption[] cues = [];
        bool ok = await RunSpeechJob(progress, async token =>
        {
            Directory.CreateDirectory(ProjectStore.Home);
            string wave = Path.Combine(ProjectStore.Home, $"{Guid.NewGuid():N}.wav");
            try
            {
                var mix = progress.Stage(L("准备音频", "Preparing audio"), 0, 15);
                await Exporter.MixWaveAsync(before, wave, token, mix.Report);
                token.ThrowIfCancellationRequested();
                var speech = progress.Stage("", 15, 100, v => L("识别中", "Transcribing") +
                    $"  {Clock(before.Duration * v)} / {Clock(before.Duration)}");
                cues = await Speech.TranscribeAsync(wave, modelPath, language, speech, token);
            }
            finally { File.Delete(wave); }
        });
        if (!ok || history == null || !ReferenceEquals(P, before)) return;
        if (cues.Length == 0)
        {
            progress.Finish(L("未识别到人声，原字幕已保留。", "No speech detected. Captions unchanged."));
            return;
        }
        selection.Clear();
        Commit(before with { Captions = cues });
        Reveal(Lane.Caption, 0);
        progress.Finish(L($"已生成 {cues.Length} 条字幕，可撤销。", $"Generated {cues.Length} captions. You can undo."));
    }
}
