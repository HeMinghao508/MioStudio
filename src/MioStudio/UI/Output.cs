using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using MioStudio.Core;
using MioStudio.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void AddCaption()
    {
        var (a, b) = Interval(2.5);
        Commit(P with { Captions = [.. P.Captions, new(a, b, L("编辑字幕文字", "Edit caption text"))] });
        Reveal(Lane.Caption, P.Captions.Length - 1);
    }
    void CaptionPanel(StackPanel c)
    {
        c.Children.Add(Choices([L("添加", "Add"), L("导入", "Import"), L("导出", "Export")], -1, i =>
        {
            if (i == 0) AddCaption();
            if (i == 1 && Pick("Subtitles|*.srt;*.vtt") is { } path)
            {
                var list = Subtitles.Parse(File.ReadAllText(path), P.Duration);
                if (list.Length == 0) { Info(L("无法导入", "Import failed"), L("未找到时长范围内的有效字幕。", "No cues within this project.")); return; }
                Commit(P with { Captions = [.. P.Captions, .. list] });
                Reveal(Lane.Caption, P.Captions.Length - list.Length);
            }
            if (i == 2) SaveSubtitles();
        }).Pad(0, 6, 0, 0));
        int index = Index(Lane.Caption);
        if (index >= 0)
        {
            Caption Current() => P.Captions[index];
            void Change(Caption s, string key) => Commit(P with { Captions = P.Captions.Replace(index, s) }, "caption" + index + key);
            c.Children.Add(Separator());
            c.Children.Add(Txt($"{Clock(Current().Start, true)}    —    {Clock(Current().End, true)}", 13, "Muted", true));
            c.Children.Add(EditText(Current().Text, v => Change(Current() with { Text = v, Beats = null }, "text")));
            c.Children.Add(Choices([L("分割", "Split"), L("合并下一条", "Merge next"), L("删除", "Remove")], -1, n =>
            {
                if (n == 0) Split();
                if (n == 2) Remove();
                if (n != 1) return;
                var next = P.Captions.Where(s => s != Current() && s.Start > Current().Start).MinBy(s => s.Start);
                if (next == null) return;
                var joined = Current() with { End = Math.Max(Current().End, next.End), Text = Current().Text + " " + next.Text, Beats = null };
                var captions = P.Captions.Replace(index, joined).Where(s => !ReferenceEquals(s, next)).ToArray();
                selection.Clear();
                Commit(P with { Captions = captions });
                PickItem(Lane.Caption, Array.IndexOf(captions, joined));
            }));
        }
        c.Children.Add(Separator());
        CaptionAppearance(c);
        if (P.Captions.Length == 0) return;
        c.Children.Add(Separator());
        c.Children.Add(Txt(L($"字幕 · {P.Captions.Length}", $"Captions · {P.Captions.Length}"), 13, "Text", true));
        foreach (var (s, i) in P.Captions.Select((s, i) => (s, i)).OrderBy(a => a.s.Start).Take(100))
        {
            var label = Txt($"{Clock(s.Start)}   {s.Text.Replace('\n', ' ')}", 12, i == index ? "Bright" : "Muted");
            label.MaxWidth = 232;
            var b = Btn(label, () => Reveal(Lane.Caption, i), i == index ? "Tint" : "Transparent");
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            c.Children.Add(b);
        }
        if (P.Captions.Length > 100) c.Children.Add(Note(L("其余字幕可在时间轴上选取。", "Select later cues on the timeline.")));
    }
    void CaptionAppearance(StackPanel c)
    {
        bool slide = P.CaptionStyle.IsSliding;
        CaptionLook Look() => slide ? P.CaptionStyle.Card : P.CaptionStyle;
        void Style(CaptionLook look, string? group = null)
        {
            var style = look as CaptionStyle ?? P.CaptionStyle with { Card = look };
            CommitAppearance(P with { CaptionStyle = style }, group);
        }
        c.Children.Add(Txt(L("全局字幕样式", "Caption style"), 13, "Text", true));
        c.Children.Add(Choices([L("常规", "Classic"), L("滑动", "Slide")], slide ? 1 : 0, n =>
        {
            if (slide != (n == 1)) Style(P.CaptionStyle with { Slide = n == 1 });
        }).Pad(0, 8, 0, 2));
        if (slide)
        {
            c.Children.Add(Toggle(L("逐词滑动", "Slide by word"), P.CaptionStyle.WordSlide,
                on => Style(P.CaptionStyle with { Slide = true, WordSlide = on }))
                .Tip(L("关闭时每条字幕整句滑动", "Off slides the entire caption at once.")));
            c.Children.Add(Txt(L("文字颜色", "Text color"), 12).Pad(0, 5, 0, 0));
        }
        c.Children.Add(Palette(Look().Color, x => Style(Look() with { Color = x })));
        c.Children.Add(Range(L("字号", "Font size"), 20, 100, Look().Size, x => Style(Look() with { Size = (float)x }, "font"), step: 1));
        c.Children.Add(Range(L("位置", "Position"), .05, .95, Look().Y, x => Style(Look() with { Y = (float)x }, "position"), Percent));
        if (slide)
        {
            string label = L("背景色", "Background");
            var title = Txt(label, 12).Tip(L("双击恢复自动配色", "Double-click for automatic contrast"));
            title.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) Style(Look() with { BackgroundColor = null });
            };
            var color = Look().BackgroundColor;
            c.Children.Add(Pair(title, Txt(color == null ? L("自动", "Auto") : "", 12, "Muted")).Pad(0, 9, 0, 0));
            var swatches = Palette(color ?? "", value => Style(Look() with { BackgroundColor = value }));
            foreach (Button swatch in swatches.Children)
                AutomationProperties.SetName(swatch, $"{label} {swatch.Tag}");
            c.Children.Add(swatches);
        }
        c.Children.Add(Range(L("背景不透明度", "Background opacity"), 0, 1, Look().Background,
            x => Style(Look() with { Background = (float)x }, "alpha"), Percent, .01, slide ? 1 : .68));
    }

    void SaveSubtitles()
    {
        if (P.Captions.Length == 0) { Info(L("没有字幕", "No captions"), L("请先添加或生成字幕。", "Add captions first.")); return; }
        var d = new SaveFileDialog { Filter = "SubRip|*.srt|WebVTT|*.vtt", FileName = Path.GetFileNameWithoutExtension(P.Source), DefaultExt = ".srt" };
        if (d.ShowDialog(this) != true) return;
        string ext = Path.GetExtension(d.FileName).ToLowerInvariant();
        if (ext is not (".vtt" or ".srt")) throw new InvalidDataException("Choose .srt or .vtt");
        var content = Subtitles.Format(P.Captions, ext == ".vtt");
        ProjectStore.Atomic(d.FileName, s => s.Write(System.Text.Encoding.UTF8.GetBytes(content)));
    }

    void ExportDialog()
    {
        Pause();
        var content = Stack();
        var dialog = Dialog(L("导出视频", "Export video"), content);
        bool gif = false, burn = true, hardware = true;
        int edge = 1080, fps = P.Fps > 45 ? 60 : 30, quality = 1;
        void Refresh()
        {
            var (w, h) = P.OutputSize(edge);
            content.Children.Clear();
            content.Children.Add(Choices(["MP4", "GIF"], gif ? 1 : 0, i => { gif = i == 1; fps = gif ? 15 : 30; edge = gif ? 480 : 1080; Refresh(); }));
            int[] edges = gif ? [360, 480, 720, 1080] : [720, 1080, 1440, 2160];
            int[] rates = gif ? [10, 12, 15, 20, 24] : [24, 25, 30, 50, 60];
            content.Children.Add(Txt(L("分辨率", "Resolution"), 13, "Muted").Pad(0, 19, 0, 7));
            content.Children.Add(Choices(edges.Select(n => n + "p").ToArray(), Array.IndexOf(edges, edge), i => { edge = edges[i]; Refresh(); }));
            content.Children.Add(Txt(L("帧率", "Frame rate"), 13, "Muted").Pad(0, 13, 0, 7));
            content.Children.Add(Choices(rates.Select(n => n + " fps").ToArray(), Array.IndexOf(rates, fps), i => { fps = rates[i]; Refresh(); }));
            if (!gif)
            {
                content.Children.Add(Txt(L("画质", "Quality"), 13, "Muted").Pad(0, 13, 0, 7));
                content.Children.Add(Choices([L("小体积", "Compact"), L("标准", "Standard"), L("高画质", "High")], quality, i => { quality = i; Refresh(); }));
                content.Children.Add(Toggle(L("优先硬件编码", "Prefer hardware encoding"), hardware, x => hardware = x).Pad(0, 12, 0, 0));
            }
            if (P.Captions.Length > 0) content.Children.Add(Toggle(L("烧录字幕", "Burn captions"), burn, x => burn = x));
            content.Children.Add(Separator());
            var start = ActionButton("\uE898", L("选择位置并导出", "Export to…"), () =>
            {
                var d = new SaveFileDialog { Filter = gif ? "GIF|*.gif" : "MP4|*.mp4", FileName = Path.GetFileNameWithoutExtension(projectPath ?? P.Source) + " - Mio", DefaultExt = gif ? ".gif" : ".mp4" };
                if (d.ShowDialog(dialog) != true) return;
                dialog.Close();
                var p = burn ? P : P with { Captions = [] };
                var ok = RunJob(L("正在导出", "Exporting"), (progress, token) => Exporter.ExportAsync(p, d.FileName, w, h, fps, quality, progress, token, hardware));
                if (ok && Ask(L("导出完成", "Export complete"), d.FileName, L("完成", "Done"), L("打开文件夹", "Show in folder")) == 1)
                    Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + d.FileName + "\"", UseShellExecute = true });
            }, true);
            content.Children.Add(Pair(Txt($"{w} × {h}   ·   {Clock(P.Duration)}", 12, "Muted"), start));
        }
        Refresh();
        dialog.ShowDialog();
    }

    bool RunJob(string label, Func<IProgress<double>, CancellationToken, Task> job)
    {
        if (working) return false;
        working = true;
        using var cancel = new CancellationTokenSource();
        var text = Txt("0%", 14, "Text", true);
        var fill = new Border { Background = B("Accent"), Height = 6, Width = 0, CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Left };
        var bar = new Border { Height = 6, CornerRadius = new(3), Background = B("Field"), Child = fill };
        var abort = Btn(L("取消", "Cancel"), cancel.Cancel, "Field");
        var popup = Dialog(label, Stack(bar.Pad(0, 8, 0, 14), Pair(text, abort)));

        bool done = false;
        popup.Closing += (_, e) => { if (!done) { e.Cancel = true; cancel.Cancel(); } };
        Exception? failure = null;
        popup.ContentRendered += async (_, _) =>
        {
            try
            {
                await job(new Progress<double>(v =>
                {
                    fill.Width = bar.ActualWidth * Math.Clamp(v, 0, 1);
                    text.Text = $"{v:P0}";
                }), cancel.Token);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception ex) { failure = ex; }
            finally { done = true; popup.Close(); }
        };
        try { popup.ShowDialog(); }
        finally { working = false; }
        if (failure != null) Error(failure);
        return failure == null && !cancel.IsCancellationRequested;
    }
}
