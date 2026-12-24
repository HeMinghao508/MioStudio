using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckMotionInspectorAsync()
    {
        var original = Project();
        var right = DockPart<ContentControl>(false, "View");
        var clock = Value<Stopwatch>("clock");
        DeveloperSettings Panel() => Tree(right).OfType<DeveloperSettings>().Single();
        Slider Field(string name) => Tree(right).OfType<Slider>()
            .Single(s => s.IsVisible && s.IsEnabled && Name(s) == name);
        bool Available(string label) => Buttons(right).Any(b => Name(b) == label && b.IsVisible && b.IsEnabled);

        void Click(string label)
        {
            window.UpdateLayout();
            var button = Buttons(right).Single(b => Name(b) == label && b.IsVisible && b.IsEnabled);
            button.BringIntoView();
            window.UpdateLayout();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
            if (window.InputHitTest(center) is not DependencyObject hit || (hit != button && !button.IsAncestorOf(hit)))
                throw new InvalidOperationException($"Cannot reach {label} in the settings panel");
            Hit(button);
            window.UpdateLayout();
        }

        void VerifyPage(string name, string[] fields, bool choose = true)
        {
            var instance = Panel();
            var project = Project();
            bool playing = clock.IsRunning;
            if (choose) Click(name);
            var enabled = Tree(instance).OfType<Slider>().Where(s => s.IsVisible && s.IsEnabled).Select(Name);
            var graph = Tree(instance).OfType<MotionCurveView>().Single();
            CheckThat(enabled.SequenceEqual(fields) && graph.IsVisible == (name != "跟随") &&
                instance == Panel() && ReferenceEquals(project, Project()) && clock.IsRunning == playing &&
                OnlyEditorWindow(), $"{name} keeps the live inspector, project snapshot and playback state");
        }

        void Undo()
        {
            Run("Travel", false);
            window.UpdateLayout();
        }

        string[] spring = ["质量", "刚度", "阻尼"];
        string[] zoom = ["进入时长", "退出时长", "变焦曲线"];
        string[] follow = ["跟随速度", "安全区大小", "镜头连接间隔"];
        CheckThat(Tree(Panel()).OfType<TextBlock>().Any(t => t.Text == "开发者设置" && t.IsVisible) &&
            !Buttons(right).Any(b => Name(b) is "开发者设置" or "自定义镜头运动") &&
            Available("快速") && Available("平滑") && Available("灵敏") &&
            !Available("重置镜头参数") && !Available("应用旧参数") && original.Camera.Tuning == null,
            "Motion controls are available without switching on a custom mode");
        VerifyPage("弹簧", spring, choose: false);
        CheckThat(Field("质量").Value == 1 && Field("刚度").Value == 100 && Field("阻尼").Value == 21,
            "The first page shows all three spring defaults");
        if (original.Camera.Motion == MotionMode.Fast)
        {
            Click("应用弹簧");
            CheckThat(Project().Camera.ActiveTuning?.Spring == CameraSpring.Default, "Fast can use a standard spring");
            Undo();
            CheckThat(Available("应用弹簧") && Project().Camera.Tuning == null, "Undo restores the fitted curve");
        }

        if (!original.Camera.Connect)
        {
            VerifyPage("跟随", follow[..2]);
            Click("连接相邻镜头");
            VerifyPage("跟随", follow, choose: false);
            VerifyPage("弹簧", spring);
        }
        var connected = Project();
        Run("Play");
        Field("质量").Value = 1.5;
        CheckThat(Project().Camera.ActiveTuning == new CameraTuning(true) { Spring = new(1.5) } &&
            Available("重置镜头参数"), "Moving a single slider applies it immediately");
        Field("刚度").Value = 150;
        Field("阻尼").Value = 12;
        VerifyPage("变焦", zoom);
        CheckThat(Field("进入时长").Value == 1 && Field("退出时长").Value == 1 && Field("变焦曲线").Value == 0,
            "Spring edits preserve preset timing");
        Field("退出时长").Value = .75;
        Field("进入时长").Value = 1.5;
        Field("变焦曲线").Value = -.25;
        VerifyPage("跟随", follow);
        CheckThat(Math.Abs(Field("安全区大小").Value - connected.Camera.SafeArea) < .00001,
            "The active preset supplies the initial safe area");
        Field("跟随速度").Value = 1.25;
        Field("安全区大小").Value = .65;
        Field("镜头连接间隔").Value = 2;
        var values = new CameraTuning(true, 1.5, .75, 1.25f, .65f, 2, -.25f) { Spring = new(1.5, 150, 12) };
        var edited = connected with { Camera = connected.Camera with { Tuning = values } };
        CheckThat(clock.IsRunning && Project() == edited, "All nine values combine without changing the timeline or pausing");
        Run("Pause");
        Field("镜头连接间隔").BringIntoView();
        await Save("DeveloperSettings", right);

        VerifyPage("弹簧", spring);
        CheckThat(Field("质量").Value == 1.5 && Field("刚度").Value == 150 && Field("阻尼").Value == 12,
            "Spring fields read back the current values after a tab change");
        Click("重置弹簧参数");
        CheckThat(Project().Camera.ActiveTuning == (values with { Spring = null }) && Field("阻尼").Value == 21,
            "Reset spring leaves zoom and tracking untouched");
        Undo();
        CheckThat(Project() == edited && Field("阻尼").Value == 12, "Undo restores the spring and its readout");
        VerifyPage("变焦", zoom);
        CheckThat(Field("变焦曲线").Value == -.25, "The timing group restores its curve setting");
        Click("重置镜头参数");
        CheckThat(Project() == connected && Field("进入时长").Value == 1 && !Available("重置镜头参数"),
            "Reset all removes the overrides in one step");
        Undo();
        CheckThat(Project() == edited && Field("退出时长").Value == .75, "Undo restores all three groups");
        VerifyPage("弹簧", spring);

        var legacy = connected with { Camera = connected.Camera with { Tuning = values with { Enabled = false } } };
        Run("CommitAppearance", legacy, null!);
        window.UpdateLayout();
        CheckThat(Available("应用旧参数") && Field("质量").Value == 1 && Project() == legacy,
            "Reading inactive legacy values leaves them disabled");
        Field("刚度").Value = 180;
        CheckThat(!Available("应用旧参数") &&
            Project().Camera.ActiveTuning == new CameraTuning(true) { Spring = new(Stiffness: 180) },
            "The first edit uses the effective values without reviving unrelated overrides");
        Undo();
        Click("应用旧参数");
        CheckThat(Project() == edited && Field("刚度").Value == 150, "Legacy overrides can be restored explicitly");

        Run("PickItem", Lane.Zoom, 0);
        window.UpdateLayout();
        var expected = connected.Zooms[0].TimingFor(connected.Camera.Motion);
        CheckThat(Math.Abs(Field("进入时长").Value - expected.In * 1.5) < .0001 &&
            Math.Abs(Field("退出时长").Value - expected.Out * .75) < .0001, "Per-shot controls show global timing in seconds");
        Field("进入时长").Value = .4;
        CheckThat(Project().Zooms[0].ExitTransition is double exit && Math.Abs(exit - expected.Out * .75) < .0001,
            "Pinning entry also pins the actual exit duration");
        Click("恢复全局时长");
        CheckThat(Project().Zooms[0] == connected.Zooms[0] && Project().Camera.ActiveTuning == values &&
            Math.Abs(Field("进入时长").Value - expected.In * 1.5) < .0001, "Reattaching a shot preserves global overrides");
        while (Value<History>("history").CanUndo) Undo();
        CheckThat(ReferenceEquals(original, Project()), "Undo recovers the original project after all camera edits");
    }
}
