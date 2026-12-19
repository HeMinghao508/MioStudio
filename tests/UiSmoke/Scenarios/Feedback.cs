using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MioStudio.Core;
using MioStudio.UI;
using static MioStudio.UI.Kit;

sealed partial class UiScenarios
{
    static string FeedbackLabel => L("反馈与关于", "Feedback & about");

    async Task CheckFeedbackAsync(bool editor)
    {
        var root = (FrameworkElement)window.Content;
        Button Trigger() => Buttons(root).Single(b => b.IsVisible && Name(b) == FeedbackLabel);
        FrameworkElement Open(Button button)
        {
            button.Focus();
            Hit(button);
            window.UpdateLayout();
            return CurrentMenuPanel() ?? throw new Exception("Missing feedback panel");
        }
        static bool Says(FrameworkElement panel, string text) =>
            Tree(panel).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(text));
        Rect Bounds(FrameworkElement item) => item.TransformToVisual(root).TransformBounds(new Rect(item.RenderSize));
        bool Reachable(Button button)
        {
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
            return button.IsVisible && button.IsEnabled && new Rect(root.RenderSize).Contains(Bounds(button)) &&
                window.InputHitTest(center) is DependencyObject hit && (button == hit || button.IsAncestorOf(hit));
        }
        async Task CheckLive(string screenshot)
        {
            var trigger = Trigger();
            var tab = editor ? CurrentTab() : null;
            var views = editor ? new[] { DockPart<ContentControl>(true, "View"), DockPart<ContentControl>(false, "View") } : [];
            var before = views.Select(v => (v.IsVisible, v.Content)).ToArray();
            var live = Open(trigger);
            await Save(screenshot);
            CheckThat(OnlyEditorWindow() && Says(live, "He Mio") && Says(live, "minghaohe508@gmail.com") &&
                Says(live, "@MinghaoHebqlp") && Says(live, "Ming_hao_He") && Buttons(live).Count() == 7 &&
                Buttons(live).Append(trigger).All(Reachable), $"{screenshot} keeps the author, contacts and trigger accessible");
            if (editor)
                CheckThat(Rail().IsAncestorOf(trigger) && Bounds(live).Right <= Bounds(Rail()).Left &&
                    CurrentTab() == tab && views.Select(v => (v.IsVisible, v.Content)).SequenceEqual(before),
                    $"{screenshot} opens beside the right rail without changing either inspector");
            else
                CheckThat(Value<StackPanel>("homeTools").IsAncestorOf(trigger), "Home keeps feedback on its title bar");
            Press(live, Key.Escape);
            CheckThat(CurrentMenuPanel() == null, "Escape closes feedback");
        }

        var original = editor ? Project() : null;
        if (editor)
        {
            await WaitForPreview();
            Tab("Scene");
            await Save("FeedbackRail");
            CheckThat(Says(Trigger(), "反馈"), "The right rail shows a short feedback label");
            await CheckLive("FeedbackRailOpen");
            var feedback = Trigger();
            var settings = Buttons(Rail()).Single(b => Name(b) == "设置");
            feedback.Focus();
            Press(feedback, Key.Up);
            CheckThat(CurrentMenuPanel() == null && settings.IsKeyboardFocused,
                "Up from Feedback moves to Settings without opening a menu");
            Press(settings, Key.Down);
            CheckThat(feedback.IsKeyboardFocused && CurrentMenuPanel() == null, "Down from Settings focuses Feedback");
            Press(feedback, Key.Enter);
            var panel = CurrentMenuPanel() ?? throw new Exception("Enter did not open feedback");
            Press(panel, Key.Escape);
            CheckThat(CurrentMenuPanel() == null, "Feedback can be opened and closed with the keyboard");
            int initialScale = Prefs.InterfaceScale;
            foreach (int scale in Preferences.InterfaceScales.Where(s => s != initialScale))
            {
                Prefs.InterfaceScale = scale;
                Run("ScaleWorkspace");
                window.UpdateLayout();
                await CheckLive($"FeedbackScale{scale}");
            }
            Prefs.InterfaceScale = initialScale;
            Run("ScaleWorkspace");
            Run("SetPane", true);
            await Task.Delay(300);
            await CheckLive("FeedbackCollapsed");
            Tab("Scene");
            Tab("Captions");
            window.Width = 840;
            window.Height = 560;
            await Task.Delay(300);
            var tracks = Value<Grid>("workspace").RowDefinitions[4];
            tracks.Height = new GridLength(tracks.MaxHeight);
            window.UpdateLayout();
            CheckThat(DockPart<ContentControl>(true, "View").IsVisible && DockPart<ContentControl>(false, "View").IsVisible &&
                Buttons(Rail()).Select(b => Bounds(b).Left).Distinct().Count() == 2,
                "Small feedback check uses both inspectors and a two-column rail");
            await CheckLive("FeedbackCompact");
            window.Width = 1470;
            window.Height = 936;
            Prefs.Theme = "light";
            Prefs.English = true;
            SetTheme();
            Run("DrawShell");
            Run("Editor");
            await WaitForPreview();
        }
        else
        {
            window.Width = 840;
            window.Height = 480;
        }
        window.UpdateLayout();
        await CheckLive(editor ? "FeedbackEditor" : "FeedbackHome");
        var tab = editor ? CurrentTab() : null;
        var trigger = Trigger();

        var version = typeof(StudioWindow).Assembly.GetName().Version!.ToString(3);
        const string email = "minghaohe508@gmail.com";
        var subject = Uri.EscapeDataString($"MioStudio {version} " + L("意见反馈", "Feedback"));
        (string account, string link)[] contacts =
        [
            (email, $"mailto:{email}?subject={subject}"),
            ("@MinghaoHebqlp", "https://x.com/minghaohebqlp?s=11"),
            ("Ming_hao_He", "https://v.douyin.com/FQ9on0Wy7uQ/")
        ];
        // Never dispatch a system URI or modify the desktop clipboard in this test.
        List<string> launched = [], copied = [];
        bool fail = false;
        FrameworkElement? simulated = null;
        PressMenu.AttachPanel(trigger, close => simulated = FeedbackMenu.Panel(close,
            url => { if (fail) throw new Win32Exception(1155); launched.Add(url); },
            text => { if (fail) throw new ExternalException(); copied.Add(text); }), editor ? Rail() : null);
        void Click(string name)
        {
            var panel = CurrentMenuPanel() ?? Open(trigger);
            if (panel != simulated) throw new Exception("Refusing to operate live feedback handlers");
            ClickPanelButton(panel, Buttons(panel).Single(b => Name(b) == name));
        }
        var copy = L("复制 ", "Copy ");
        foreach (var (account, _) in contacts)
        {
            Click(account);
            Click(copy + account);
        }
        CheckThat(launched.SequenceEqual(contacts.Select(c => c.link)) && copied.SequenceEqual(contacts.Select(c => c.account)),
            "Email uses a localized versioned subject and X and Douyin use the supplied links with exact account copies");
        fail = true;
        Click(email);
        CheckThat(CurrentMenuPanel() is { } failed && Says(failed, L("请复制", "copy")),
            "Missing email handler leaves a visible copy fallback");
        Click(copy + email);
        CheckThat(CurrentMenuPanel() is { } busy && Says(busy, L("复制失败", "Copy failed")) && OnlyEditorWindow(),
            "Clipboard failure stays inline");
        Click(L("关闭反馈", "Close feedback"));
        CheckThat(CurrentMenuPanel() == null && (!editor || (ReferenceEquals(original, Project()) &&
            CurrentTab() == tab && !Value<History>("history").CanUndo && !Value<bool>("Dirty"))),
            "Closing feedback leaves the project, active tool and history unchanged");
    }
}
