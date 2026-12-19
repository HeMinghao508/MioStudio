using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckCursorAndInputAsync(string post)
    {
        Run("Seek",0d,true);
        Run("OpenTab",Enum.Parse(typeof(StudioWindow).GetNestedType("Tab",BindingFlags.NonPublic)!, "Cursor"));
        CheckThat(Project().Pointer.Clicks.Length>0,"trajectory loaded");
        CheckThat(Project().Pointer.Assets.Length==3, "three independent pointer sprites");
        var originalState = Project();
        CheckThat(originalState.Cursor.FilterChanges, "Filter is enabled on legacy projects");
        Toggle("过滤光标闪烁");
        CheckThat(!Project().Cursor.FilterChanges && Project().Cursor.UseReal == originalState.Cursor.UseReal,
            "Cursor filtering is independent of the real cursor setting");
        Run("Travel",false);
        var gain = Value<Slider>("volumeTrack");
        gain.Value=.35;
        CheckThat(ReferenceEquals(originalState,Project()) && Value<TextBlock>("volumeLabel").Text.Contains("35"),"monitor volume leaves mix and history untouched");
        gain.Value=1;
        Run("SetPane",true);
        await Task.Delay(354);
        CheckPaneCollapsed();
        Run("SetPane",false);
        await Task.Delay(350);
        CheckThat(Value<ContentControl>("inspector").ActualWidth > 310 && Value<ContentControl>("inspector").IsVisible,
            "inspector returns to width");
        Tab("Settings");
        var motionBody = Tree(Value<ContentControl>("inspector")).OfType<ScrollViewer>().First();
        var presets = Buttons(motionBody).Select(Name).Take(3);
        CheckThat(presets.SequenceEqual(["快速", "平滑", "灵敏"]) && Project().Camera.Motion==MotionMode.Fast,
            "Settings puts Fast first in the motion presets and the tour showcases it");
        foreach (var (name,mode) in new[] {("平滑",MotionMode.Smooth), ("灵敏",MotionMode.Responsive), ("快速",MotionMode.Fast)})
        {
            Toggle(name);
            var expected = originalState.WithMotion(mode);
            CheckThat(Project().Cursor==expected.Cursor && Project().Camera==expected.Camera &&
                ProjectStore.LoadPreferences().Motion==mode, "Shared motion preset "+mode);
        }
        Run("Seek",5.3,true);
        await Save("CameraMotion", Value<ContentControl>("inspector"));
        await Save("Settings");
        Run("Play");
        Toggle("平滑");
        CheckThat(Value<System.Diagnostics.Stopwatch>("clock").IsRunning,"Live settings keep the transport playing");
        Run("Pause"); Run("Travel",false);
        for(int n=0;n<3;n++) Run("Travel",false);
        Tab("Cursor");
        Toggle("点击效果");
        Toggle("移动效果");
        await Task.Delay(300);
        await Save("Motion");
        Toggle("点击效果");
        Toggle("移动效果");
        var presetPanel = PresetPanel();
        ClickPanelButton(presetPanel, PresetControl(presetPanel, "保存"));
        var look=ProjectStore.LoadPreferences().Styles["All1"];
        CheckThat(look.Cursor?.Library.Length==0 && !look.Cursor.ShowKeys && look.Scene?.ImagePath==null,"preset omits captured data and external media");
        Toggle("主样式使用录制原图");
        Tab("Mixer");
        Toggle("鼠标点击");
        Toggle("键盘输入");
        CheckThat(!Project().Sounds.Mouse && !Project().Sounds.Keyboard, "Action toggles mute independently of the original");
        for (int i=0;i<2;i++) Run("Travel",false);
        await Save("ActionSounds");
        Tab("Input");
        var stamp = Project().Pointer.Keys.First().Time;
        Run("Seek",stamp+.26,true);
        await Save("Island");
        var outline=Project().Shortcuts;
        CheckThat(outline.IslandStroke && outline.IslandColor=="#39393C", "Default dark gray outline on older projects");
        CheckThat(Project() is { Sounds.Mouse:true, Sounds.Keyboard:true, Shortcuts.Animation:"island" }, "Action sounds and island panel");
        Toggle("岛屿描边");
        CheckThat(!Project().Shortcuts.IslandStroke, "Toggle island outline");
        Toggle("淡入淡出");
        CheckThat(Project().Shortcuts.Animation=="fade", "Simple shortcut fade");
        Run("Travel",false); Run("Travel",false);
        var drift = Buttons(Value<ContentControl>("inspector")).Single(b => b.Content is TextBlock t && t.Text=="消散");
        drift.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Save("ShortcutDrift");
        CheckThat(Project().Shortcuts.Animation=="dissolve", "Select shortcut animation");
        Run("Travel",false);
        Toggle("显示快捷键");
        Run("OpenTab",Enum.Parse(typeof(StudioWindow).GetNestedType("Tab",BindingFlags.NonPublic)!, "Cursor"));
        Toggle("真实光标");
        CheckThat(Project().Cursor is { UseReal:false, OriginalPrimary:true, ShowKeys:false, Style:"black" }, "editor toggles preserve chosen primary");
        Directory.CreateDirectory(ProjectStore.Home);
        ProjectStore.Save(post,Project());
        var restored=ProjectStore.Load(post);
        CheckThat(!restored.Cursor.ShowKeys && !restored.Cursor.UseReal && restored.Pointer.Assets.Length==3 && restored.Pointer.Keys.Length>0,"post settings preserve captured images and shortcuts");
        for(int i=0;i<3;i++) Run("Travel",false);
        CheckThat(Project().Cursor is { UseReal:true, OriginalPrimary:false, ShowKeys:true },"undo three post edits");
        foreach (var (name,key) in new[]{ ("macOS","macos"),("反色 Tahoe","tahoe-inverted"),("圆点","dot"),("Figma","figma"),("Tahoe","tahoe") })
        {
            Toggle(name);
            CheckThat(Project().Cursor.Style==key && !Project().Cursor.OriginalPrimary,"select "+key);
        }
        await Save("CursorSets");
        Toggle("光标阴影");
        ProjectStore.Save(post,Project());
        CheckThat(ProjectStore.Load(post).Cursor is { Style:"tahoe",Shadow:false },"persist family and shadow");
        for(int i=0;i<6;i++) Run("Travel",false);
        CheckThat(Project().Cursor is {Style:"black",Shadow:true},"undo to legacy theme");
    }
}
