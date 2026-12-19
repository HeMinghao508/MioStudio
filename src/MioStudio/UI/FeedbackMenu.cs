using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal static class FeedbackMenu
{
    const string Email = "minghaohe508@gmail.com";
    const string XProfile = "https://x.com/minghaohebqlp?s=11";
    const string DouyinProfile = "https://v.douyin.com/FQ9on0Wy7uQ/";

    internal const string Icon = "\uE8F2";
    internal static string Label => L("反馈与关于", "Feedback & about");

    internal static void Attach(Button button, FrameworkElement? beside = null)
    {
        AutomationProperties.SetName(button, Label);
        PressMenu.AttachPanel(button, close => Panel(close, Launch, Clipboard.SetText), beside);
    }

    internal static Button Trigger()
    {
        var button = Btn(Row(Glyph(Icon, 14, "Muted").Pad(0, 0, 6, 0), Txt(Label, 12)), () => { });
        Attach(button);
        return button;
    }

    static void Launch(string link) =>
        Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();

    internal static FrameworkElement Panel(Action close, Action<string> launch, Action<string> copy)
    {
        var version = typeof(FeedbackMenu).Assembly.GetName().Version!.ToString(3);
        var header = Pair(Row(Wordmark(30, 16), Txt("v" + version, 12, "Muted").Pad(8, 1, 0, 0)),
            Tool("\uE8BB", L("关闭反馈", "Close feedback"), close, width: 28));
        var author = Txt(L("关于作者 · He Mio", "About the author · He Mio"), 13, "Text", true);
        var statement = Note(L("我做了 MioStudio，希望让录屏和剪辑更简单。感谢你使用它，欢迎把遇到的问题和改进建议告诉我。",
            "I built MioStudio to make screen recording and editing easier. Thanks for using it. I'd love to hear what could work better for you."));
        var feedback = L("意见反馈", "Feedback");
        var mail = "mailto:" + Email + "?subject=" + Uri.EscapeDataString($"MioStudio {version} {feedback}");
        var status = Txt(L("点击邮箱写邮件，或访问我的 X 和抖音主页。", "Send me an email or visit my X or Douyin profile."), 12, "Muted");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        void TryAction(Action action, string success, string failure)
        {
            try
            {
                action();
                status.Foreground = B("Muted");
                status.Text = success;
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
            {
                status.Foreground = B("Red");
                status.Text = failure;
            }
        }

        Grid Contact(FrameworkElement icon, string color, string title, string address, string link, string hint)
        {
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var tile = Box(icon, color, 8, false);
            tile.Width = tile.Height = 32;
            var details = Stack(Txt(title, 13, "Text", true), Txt(address, 12, "Muted").Pad(0, 1, 0, 0));
            var content = Pair(Row(tile.Pad(0, 0, 10, 0), details), Glyph("\uE8A7", 13, "Muted"));
            var open = Btn(content, () => TryAction(() => launch(link),
                L("如未跳转，可用右侧按钮复制联系方式。", "If nothing opens, use the copy button on the right."),
                L("无法打开，请复制邮箱地址或账号。", "Unable to open. Please copy the email or username.")), "Field").Tip(hint);
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            open.Padding = new(10, 8, 12, 8);
            AutomationProperties.SetName(open, address);
            var copyButton = Tool("\uE8C8", L("复制 ", "Copy ") + address, () => TryAction(() => copy(address),
                L("已复制 ", "Copied ") + address,
                L("复制失败，请稍后重试。", "Copy failed. Please try again.")));
            return Pair(open, copyButton.Pad(5, 0, 0, 0)).Pad(0, 6, 0, 0);
        }

        var panel = Stack(header, author.Pad(0, 16, 0, 0), statement.Pad(0, 4, 0, 0), Separator(),
            Txt(feedback, 13, "Text", true), status.Pad(0, 3, 0, 4),
            Contact(Glyph("\uE715", 18, "White"), "Accent", L("电子邮件", "Email"), Email, mail,
                L("用默认邮件应用撰写反馈", "Compose feedback in your email app")),
            Contact(XIcon(), "#101010", "X", "@MinghaoHebqlp", XProfile,
                L("打开 X 主页", "Open X profile")),
            Contact(DouyinIcon(), "#101010", L("抖音（中国版）", "Douyin (China)"), "Ming_hao_He", DouyinProfile,
                L("打开抖音主页", "Open Douyin profile")));
        panel.Width = 328;
        return panel.Inset(16);
    }

    static FrameworkElement DouyinIcon()
    {
        var note = Geometry.Parse("M9,0 H13 C13,3 15,5 18,5 V9 Q15,9 13,7 V14 A6.5,6.5 0 1 1 7,7.5 V11.5 A2.5,2.5 0 1 0 9,14 Z");
        var layers = new Grid { Width = 16, Height = 18 };
        foreach (var (color, offset) in new[] { ("#25F4EE", -1), ("#FE2C55", 1), ("White", 0) })
            layers.Children.Add(new System.Windows.Shapes.Path
            {
                Data = note, Stretch = Stretch.Uniform, Fill = B(color), RenderTransform = new TranslateTransform(offset, offset)
            });
        return layers;
    }

    static FrameworkElement XIcon() => new System.Windows.Shapes.Path
    {
        Width = 16, Height = 16, Stretch = Stretch.Uniform, Fill = Brushes.White,
        Data = Geometry.Parse("M0,0 H5.2 L9.1,5.3 L13.6,0 H15.4 L9.9,6.4 L16,15 H10.8 L6.6,9.2 L1.6,15 H0 L5.8,8 L0,0 Z M2.5,1.3 L11.5,13.7 H13.5 L4.5,1.3 Z")
    };
}
