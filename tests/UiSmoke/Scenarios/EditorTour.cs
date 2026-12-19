using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    // This walkthrough keeps one editor instance so undo, playback and reopen share real state.
    async Task CheckEditorTourAsync(bool avoidance, bool export)
    {
        var post = Path.Combine(ProjectStore.Home, "Post.miostudio");
        await CheckTimelineAsync();
        await CheckCursorAndInputAsync(post);
        await CheckZoomAndFramingAsync();
        CheckVideoSplit();
        await CheckAnnotationToolsAsync();
        await CheckSceneAndCaptionsAsync(post);
        await CheckPlaybackAndThemeAsync();
        await CheckWebcamProjectAsync(avoidance, export);

        ReturnToHome();
        window.UpdateLayout();
        await Task.Delay(160);
        CheckThat(window.Title=="MioStudio","close editor and restore recording window");
    }

    void ReturnToHome()
    {
        var previous = Value<Image>("screen");
        Run("Home");
        CheckThat(Value<Image?>("screen") == null && Value<object?>("timeline") == null &&
            Value<Grid?>("workspace") == null, "Home releases the editor controls");
        CheckThat(previous.Source == null, "Home detaches the old preview image");
    }

    async Task CheckTimelineAsync()
    {
        var strip=Value<object>("timeline");
        bool Ready(string name)=> ((Array)strip.GetType().GetProperty(name)!.GetValue(strip)!).Length>0;
        for (int i=0;i<150 && (!Ready("Frames") || !Ready("Peaks"));i++) await Task.Delay(100);
        CheckThat(Ready("Frames") && Ready("Peaks"),"thumbnails and waveform");
        await Save("Editor");
        CheckThat(Value<Image>("screen").Source!=null,"preview frame");
        var editorActions = Buttons(Value<Grid>("workspace")).Select(b => Name(b)).ToHashSet();
        CheckThat(!editorActions.Contains("音频与配乐") && !editorActions.Contains("选择") &&
            editorActions.Contains("添加图层") && editorActions.Any(name => name.StartsWith("添加箭头")),
            "Preview hides the audio shortcut and selector while retaining Add layer and the drawing tools");
        CheckModuleOrder();
        object? TimelineCall(string method, params object[] values) =>
            strip.GetType().GetMethod(method,Flags)!.Invoke(strip,values);
        var insertX=(double)TimelineCall("X",6.5)!;
        var lineY=Enumerable.Range(0,(int)((FrameworkElement)strip).ActualHeight)
            .Where(y=>TimelineCall("ZoomSlot",new Point(insertX,y))!=null).ToArray();
        var insert = new Point(insertX,lineY[lineY.Length/2]);
        TimelineCall("PointerMove",insert);
        await Save("ZoomHover");
        Run("SetPane",true);
        TimelineCall("PointerDown",insert,System.Windows.Input.MouseButton.Left,System.Windows.Input.ModifierKeys.None,1);
        TimelineCall("PointerUp",insert,System.Windows.Input.MouseButton.Left);
        CheckThat(Project().Zooms is [_,_,{ Start:6.5,End:7.05,Follow:false,X:.5f,Y:.5f }] &&
            Value<double>("time")==6.5,"zoom track inserts centered shot through inspector at hover time");
        CheckThat(CurrentTab()=="Zoom" && !Value<bool>("paneHidden"),"Selecting a zoom expands the properties pane");
        var shortLens = Project().Zooms[2];
        var timing = (shortLens with { End = shortLens.Start + 10 }).TimingFor(Project().Camera.Motion);
        Slider Duration(string label) => Tree(Value<ContentControl>("inspector")).OfType<Slider>().Single(s =>
            Name(s) == label);
        var enter = Duration("进入时长");
        var exit = Duration("退出时长");
        CheckThat(enter.Value == timing.In && exit.Value == timing.Out &&
            enter.Maximum >= 5 && exit.Maximum >= 5, "A 0.55s zoom keeps the same motion timing as a 10s zoom");
        enter.Value = 1.75;
        CheckThat(exit.Value == timing.Out && exit.Maximum >= 5, "Changing entry leaves the exit range intact");
        exit.Value = 1.25;
        CheckThat(enter.Value == 1.75 && enter.Maximum >= 5 &&
            Project().Zooms[2] == (shortLens with { Transition = 1.75f, ExitTransition = 1.25 }),
            "Both transitions can exceed the layer without moving its edges");
        Run("Travel",false);
        CheckThat(Project().Zooms[2].TimingFor(Project().Camera.Motion) == (1.75, timing.Out),
            "Undo the exit timing without changing entry");
        Run("Travel",false);
        CheckThat(Project().Zooms[2] == shortLens, "Undo the entry timing to restore the preset");
        Run("Travel",false);
        CheckThat(CurrentTab()=="Cursor","Undo returns to the previous tool after clearing selection");
        TimelineCall("PointerMove",new Point(-1,-1));
    }

    void CheckVideoSplit()
    {
        Run("Seek",1.5,true);
        Run("Split");
        CheckThat(Project().Clips.Length==2,"video split");
        Run("Travel",false);
        CheckThat(Project().Clips.Length==1,"undo");
    }

    async Task CheckSceneAndCaptionsAsync(string post)
    {
        var sceneTab = Enum.Parse(typeof(StudioWindow).GetNestedType("Tab",BindingFlags.NonPublic)!, "Scene");
        Run("Reveal",Lane.Video,0);
        CheckThat(CurrentTab()=="Clip","Video selection opens clip controls");
        Run("OpenTab",sceneTab);
        var previousScene = Project().Scene;
        CheckThat(previousScene.Background == "wallpaper", "Tour opens with the default image");
        Toggle("渐变");
        Toggle("图片");
        var deepSea = Buttons(Value<ContentControl>("inspector")).Single(b=>Name(b)=="深海");
        CheckThat(deepSea.Content is Surface && deepSea.ToolTip == null && Project().Scene.Background == "wallpaper",
            "Image tab presents thumbnail-only built-in choices");
        Toggle("月沙");
        CheckThat(Project().Scene is { Background:"wallpaper", Wallpaper:"NightDunes", ImagePath:null },
            "The wallpaper gallery stores an embedded identifier");
        ProjectStore.Save(post,Project());
        CheckThat(ProjectStore.Load(post).Scene==Project().Scene,"Wallpaper survives a project round trip");
        await Save("Wallpapers");
        Run("Travel",false);
        Run("Travel",false);
        Run("Travel",false);
        CheckThat(Project().Scene==previousScene,"Undo restores the original background");
        var physical=Buttons(Value<ContentControl>("inspector")).Single(b => b.Content is TextBlock {Text:"物理阴影"});
        physical.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Toggle("描边");
        CheckThat(Project().Scene is { PhysicalShadow:true, Border:true, BorderColor:"#67676B" }, "switch physical shadow and canvas border");
        Run("Seek",.05,true);
        await Save("Lighting");
        Run("Travel",false);
        Run("Travel",false);
        Run("Reveal",Lane.Caption,1);
        await Save("Captions");
    }

    async Task CheckPlaybackAndThemeAsync()
    {
        Run("Seek",0d,true);
        await Task.Delay(400);
        int rendered=0;
        var viewFrame=Value<Image>("screen").Source;
        viewFrame.Changed+=(_,_)=>rendered++;
        Run("Play");
        await Task.Delay(920);
        Run("Pause");
        Console.WriteLine($"Preview writes in 920 ms: {rendered}");
        CheckThat(Value<double>("time") is >.35 and <1.5,"playback clock");
        window.Width=860;
        window.Height=574;
        await Save("Small");
        var prefs=Kit.Prefs;
        prefs.Theme="light"; prefs.English=true;
        Kit.SetTheme();
        Run("DrawShell"); Run("Editor");
        await Task.Delay(330);
        await Save("Light");
        Run("Reveal",Lane.Zoom,0);
        await Save("SmallZoom");
        var longest = (TextBlock)ZoomButton("1.25×").Content;
        var measure = new TextBlock {Text=longest.Text,FontFamily=longest.FontFamily,FontSize=longest.FontSize};
        measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        CheckThat(longest.ActualWidth+.5>=measure.DesiredSize.Width, "Compact magnification labels fit");
        window.Width=1320; window.Height=870;
        Run("Reveal",Lane.Caption,1);
        await Task.Delay(300);
        await Save("LightCaptions");
    }
}
