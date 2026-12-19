using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using MioStudio.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// No media objects or capture devices are created until the pinned files are ready.
internal sealed class ComponentSetup : Window
{
    readonly TextBlock status = Note("");
    readonly ProgressBar bar = new() { Height = 6, Maximum = 1, Foreground = B("Accent"), Background = B("Track"), BorderThickness = new(0) };
    readonly Button retry, cancel;
    CancellationTokenSource? current;

    internal static async Task<bool> PrepareAsync()
    {
        if (await Task.Run(() => RuntimeComponents.IsReady(RuntimeLocation.Root)))
        {
            RuntimeLocation.Activate();
            return true;
        }
        return new ComponentSetup().ShowDialog() == true;
    }

    ComponentSetup()
    {
        Title = "MioStudio";
        Background = B("Panel");
        Width = 456;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new(26, 22, 26, 22) };
        panel.Children.Add(Txt(L("准备录制和剪辑组件", "Preparing recording and editing tools"), 19, "Text", true));
        panel.Children.Add(Note(L(
            "首次使用时，将从 Gyan 下载 FFmpeg，从 Microsoft 下载 Visual C++ 运行库，共约 123 MB。校验完成后即可离线使用。",
            "MioStudio downloads FFmpeg from Gyan and the Visual C++ runtime from Microsoft (about 123 MB). Once verified, these tools work offline.")).Pad(0, 10, 0, 20));
        panel.Children.Add(bar);
        panel.Children.Add(status.Pad(0, 8, 0, 20));
        retry = Btn(L("重试", "Retry"), Start, "Accent", "Bright").Pad(10, 0, 0, 0);
        retry.MinWidth = 82;
        retry.Visibility = Visibility.Collapsed;
        cancel = Btn(L("取消", "Cancel"), Close, "Field");
        cancel.MinWidth = 82;
        var actions = Row(cancel, retry);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(actions);
        Content = panel;
        Loaded += (_, _) => Start();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (current != null)
        {
            e.Cancel = true;
            cancel.IsEnabled = false;
            status.Text = L("正在取消…", "Cancelling…");
            current.Cancel();
        }
        base.OnClosing(e);
    }

    async void Start()
    {
        if (current != null) return;
        using var attempt = new CancellationTokenSource();
        current = attempt;
        retry.Visibility = Visibility.Collapsed;
        bar.Value = 0;
        bar.IsIndeterminate = true;
        status.Text = L("正在检查本地组件…", "Checking local files…");
        var progress = new Progress<(string Name, long Bytes, long? Total)>(p =>
        {
            if (current != attempt || attempt.IsCancellationRequested) return;
            bar.IsIndeterminate = p.Total is not > 0;
            if (p.Total is > 0) bar.Value = Math.Clamp((double)p.Bytes / p.Total.Value, 0, 1);
            string amount = p.Total is > 0 ? $"{p.Bytes / 1e6:0.0} / {p.Total.Value / 1e6:0.0} MB" : $"{p.Bytes / 1e6:0.0} MB";
            status.Text = p.Bytes > 0 && p.Bytes == p.Total
                ? L($"正在校验 {p.Name}…", $"Verifying {p.Name}…")
                : $"{p.Name}   ·   {amount}";
        });
        bool ready = false;
        try
        {
            await RuntimeComponents.EnsureAsync(RuntimeLocation.Root, progress, attempt.Token);
            attempt.Token.ThrowIfCancellationRequested();
            RuntimeLocation.Activate();
            ready = true;
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested) { }
        catch (Exception ex)
        {
            App.Log(ex);
            status.Text = L("组件准备失败。请检查网络、可用空间和目录写入权限，然后重试。",
                "Setup failed. Check your connection, free space and folder permissions, then retry.");
            status.ToolTip = ex.GetBaseException().Message;
            bar.IsIndeterminate = false;
            retry.Visibility = Visibility.Visible;
        }
        finally { current = null; }
        if (ready || attempt.IsCancellationRequested) DialogResult = ready;
    }
}
