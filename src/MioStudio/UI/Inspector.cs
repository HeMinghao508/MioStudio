using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    static string Label(Tab t) => t switch
    {
        Tab.Scene => L("画布与背景", "Canvas"),
        Tab.Cursor => L("光标", "Cursor"),
        Tab.Input => L("快捷键显示", "Shortcut display"),
        Tab.Zoom => L("镜头", "Zoom"),
        Tab.Mark => L("标注", "Annotations"),
        Tab.Captions => L("字幕", "Captions"),
        Tab.Mixer => L("音频", "Audio"),
        Tab.Audio => L("配乐片段", "Music clip"),
        Tab.Webcam => L("摄像头", "Webcam"),
        Tab.Settings => L("设置", "Settings"),
        Tab.SpeechCut => L("智能口播剪辑", "Smart speech cut"),
        _ => L("视频片段", "Video clip")
    };
    static string Percent(double x) => $"{x:P0}";
    static string Times(double x) => $"{x:0.##}×";

    void OpenTab(Tab id)
    {
        tab = id;
        ShowInspector();
    }

    void ShowInspector()
    {
        if (paneHidden) SetPane(false); else Inspect();
    }

    void Inspect()
    {
        if (tab is Tab.Clip or Tab.Zoom or Tab.Audio && Selected == null) tab = toolTab;
        if (!IsLeft(tab) && tab is not (Tab.Clip or Tab.Zoom or Tab.Audio)) toolTab = tab;
        if (!paneHidden) Dock(tab).Page = tab;
        if (leftDock.Page != Tab.Captions) ReleaseSpeechSection();
        if (leftDock.Page != Tab.SpeechCut) ClearSpeechReview();
        // A clip-specific editor must not keep stale indexes when a different
        // lane becomes selected while the other side stays open.
        if (rightDock.Page switch
        {
            Tab.Clip => Index(Lane.Video) < 0,
            Tab.Zoom => Index(Lane.Zoom) < 0,
            Tab.Audio => Index(Lane.Sound) < 0,
            _ => false
        }) rightDock.Page = toolTab;
        SyncStage();
        overlay?.InvalidateVisual();
        SetPanelExtent(true);
        FillDock(leftDock);
        FillDock(rightDock);
    }

    void FillDock(ToolDock dock)
    {
        if (dock.Page is not { } page) return;
        if (page == Tab.SpeechCut && dock.Rendered == page && speechReview != null) return;
        // Keep the model list and progress mounted while the selected caption changes.
        if (page == Tab.Captions && dock.Rendered == page && captionEditor is { } editor)
        {
            editor.Children.Clear();
            CaptionPanel(editor);
            return;
        }
        var panel = GridOf([0], 44, 0);
        var header = Txt(Label(page), 15, "Text", true).Pad(17, 0, 0, 0);
        panel.Children.Add(Pair(header, Tool(IsLeft(page) ? "\uE8BB" : "\uE89F", L("收起面板", "Collapse panel"), () => HideDock(dock)).Pad(0, 0, 7, 0)));
        panel.Children.Add(new Border { Height = 1, Background = B("Line"), VerticalAlignment = VerticalAlignment.Bottom });
        var controls = Stack().Pad(15, 10, 15, 16);
        switch (page)
        {
            case Tab.Scene: ScenePanel(controls); break;
            case Tab.Cursor: CursorPanel(controls); break;
            case Tab.Input: InputPanel(controls); break;
            case Tab.Zoom: ZoomPanel(controls); break;
            case Tab.Mark: MarksPanel(controls); break;
            case Tab.Captions: CaptionPanel(CreateCaptionEditor(controls)); break;
            case Tab.Audio: AudioPanel(controls); break;
            case Tab.Webcam: WebcamPanel(controls); break;
            case Tab.Settings: SettingsPanel(controls); break;
            case Tab.Mixer: MixerPanel(controls); break;
            case Tab.Clip: VideoPanel(controls); break;
            case Tab.SpeechCut: SpeechCutPanel(controls); break;
        }
        var scroll = Scroll(controls);
        scroll.SetResourceReference(Control.TemplateProperty, "InspectorScroll");
        panel.Children.Add(scroll.At(0, 1));
        if (page == dock.Rendered && dock.View.Content is Grid old && old.Children.OfType<ScrollViewer>().FirstOrDefault() is { } prev) scroll.ScrollToVerticalOffset(prev.VerticalOffset);
        bool tabChanged = dock.Rendered != page;
        dock.Rendered = page;
        dock.View.Content = panel;
        if (tabChanged) Fade(controls);
    }

    static void AnnotationColor(StackPanel panel, string initial, Action<string> change)
    {
        string name = L("标注颜色", "Annotation color");
        var row = GridOf([0]).Pad(0, 6, 0, 0);
        row.Children.Add(Txt(name, 12));
        panel.Children.Add(row);
        var field = ColorField.Attach(panel, row, initial, Annotation.DefaultColor,
            name, L("选择标注颜色", "Pick annotation color"), change);
        var colors = Palette(field.Text, color => field.Text = color);
        field.TextChanged += (_, _) =>
        {
            if (FrameBorder.ParseColor(field.Text) is { } color) HighlightPalette(colors, color);
        };
        panel.Children.Add(colors);
    }

    static TextBox EditText(string value, Action<string> edit)
    {
        var field = new TextBox { Text = value, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 63, MaxHeight = 152, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        field.TextChanged += (_, _) => edit(field.Text);
        field.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Keyboard.ClearFocus(); e.Handled = true; } };
        return field.Pad(0, 10, 0, 4);
    }

    bool revealLighting;
    void ScenePanel(StackPanel c)
    {
        var scene = P.Scene;
        void Update(SceneStyle s, string? name = null) => Commit(P with { Scene = s }, name, name == null);
        // Built-in and external files share one tab. Keep both storage keys for old projects.
        string[] types = ["wallpaper", "gradient", "solid", "blur"];
        string active = scene.Background == "image" ? "wallpaper" : scene.Background;
        c.Children.Add(Pair(Txt(L("背景", "Background"), 13, "Text", true), Btn(L("重置", "Reset"), () => Commit(new StylePreset(Scene: new()).Apply(P), inspect: true))));
        c.Children.Add(Choices([L("图片", "Image"), L("渐变", "Blend"), L("纯色", "Solid"), L("虚化", "Blur")], Array.IndexOf(types, active), i =>
        {
            if (types[i] != active) Update(P.Scene with { Background = types[i], ImagePath = null });
        }).Pad(0, 4, 0, 8));
        if (active == "wallpaper")
            c.Children.Add(WallpaperPicker(scene, value => CommitAppearance(P with { Scene = value })));
        else if (scene.Background == "gradient")
        {
            (string A, string B)[] pairs = [("#6047DF","#FD9887"),("#1B3266","#5ABFFF"),("#112D2A","#91D7B4"),("#224599","#F593D1"),
                ("#F27166","#FFCF75"),("#432172","#908CFF"),("#181818","#606065"),("#C2CEE2","#F4E7E1"),
                ("#226E77","#B8E1EC"),("#782341","#FA9587"),("#F8C4CD","#AEACFF"),("#483E37","#B59975")];
            var cards = new UniformGrid { Columns = 4 };
            foreach (var (a, b) in pairs)
            {
                var swatch = new Surface { Fill = new LinearGradientBrush(B(a).Color, B(b).Color, 50), Radius = 8, Height = 37, Stroke = scene.Color == a ? B("Text") : null };
                var button = Btn(swatch, () => Update(P.Scene with { Color = a, Color2 = b }));
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Padding = new(0);
                cards.Children.Add(button.Inset(3));
            }
            c.Children.Add(cards);
        }
        else if (scene.Background == "solid") c.Children.Add(Palette(scene.Color, x => Update(P.Scene with { Color = x })));
        c.Children.Add(Separator());
        c.Children.Add(Txt(L("构图", "Layout"), 13, "Text", true));
        c.Children.Add(Range(L("留白", "Padding"), 0, .28, scene.Padding, x => Commit(P.WithPadding((float)x), "padding"), Percent));
        c.Children.Add(Range(L("圆角", "Corners"), 0, 108, scene.Radius, x => Update(P.Scene with { Radius = (float)x }, "radius"), x => $"{x:0} px", 1));
        BorderColorField.Add(c, () => P.Scene.Outline, (outline, group) =>
            CommitAppearance(P with { Scene = P.Scene with { Outline = outline } }, group));
        c.Children.Add(Separator());
        c.Children.Add(Choices([L("普通阴影", "Shadow"), L("物理阴影", "Physical shadow")], scene.PhysicalShadow ? 1 : 0, n =>
        {
            bool physical = n == 1;
            if (physical == P.Scene.PhysicalShadow) return;
            revealLighting = physical;
            Update(P.Scene with { PhysicalShadow = physical });
        }).Pad(-2, 0, -2, 3));
        void Light(SceneStyle style, string group) => CommitAppearance(P with { Scene = style }, group);
        var lighting = Stack(Range(L("阴影强度", "Intensity"), 0, 1, scene.Shadow,
            x => Light(P.Scene with { Shadow = (float)x }, "shadow"), Percent));
        if (scene.PhysicalShadow)
        {
            lighting.Children.Add(Range(L("投影长度", "Length"), 0, SceneStyle.MaxShadowLength, scene.ShadowLength,
                x => Light(P.Scene with { ShadowLength = (float)x }, "shadowLength"), x => $"{x:0} px", 1, SceneStyle.DefaultShadowLength));
            lighting.Children.Add(Range(L("柔度", "Softness"), .1, 2, scene.Softness,
                x => Light(P.Scene with { Softness = (float)x }, "softness"), Percent));
            var row = GridOf([-1, 14, 0]);
            row.Children.Add(ValueControl.LightAngle(scene.LightAngle,
                x => Light(P.Scene with { LightAngle = (float)x }, "angle"), SceneStyle.DefaultLightAngle));
            row.Children.Add(lighting.At(2));
            c.Children.Add(row.Pad(0, 2, 0, 6));
            if (revealLighting)
            {
                revealLighting = false;
                row.Loaded += (_, _) => row.BringIntoView();
            }
        }
        else c.Children.Add(lighting);
    }

    void Reveal(Lane lane, int i)
    {
        PickItem(lane, i);
        var s = P.Spans().First(s => s.Id == Selected);
        Seek(s.Start + Math.Min((s.End - s.Start) / 2, .55), true);
    }
    (double Start, double End) Interval(double seconds)
    {
        var start = Math.Min(time, Math.Max(0, P.Duration - .3));
        return (start, Math.Min(P.Duration, start + seconds));
    }
    void VideoPanel(StackPanel c)
    {
        int i = Index(Lane.Video);
        if (i < 0) return;
        var v = P.Clips[i];
        c.Children.Add(Txt(Path.GetFileName(P.Source), 14, "Text", true).Tip(P.Source));
        c.Children.Add(Note($"{Clock(v.In, true)}  —  {Clock(v.Out, true)}").Pad(0, 5, 0, 0));
        c.Children.Add(SpeechCutButton(false).Pad(0, 10, 0, 0));
        c.Children.Add(Separator());
        c.Children.Add(Txt(L("播放速度", "Speed"), 13, "Text", true));
        double[] rates = [VideoClip.MinSpeed, .5, .75, 1, 1.25, 1.5, 2, 3,
            4, 5, 6, 8, 10, 12, 15, VideoClip.MaxSpeed];
        c.Children.Add(Choices(rates.Select(Times).ToArray(), Array.IndexOf(rates, v.Speed), n =>
        {
            double at = P.StartOf(i);
            double fraction = Math.Clamp((time - at) / v.Duration, 0, 1);
            Commit(Editing.Speed(P, i, rates[n]), null, true);
            Seek(at + fraction * P.Clips[i].Duration, true);
        }, 4).Pad(0, 10, 0, 8));
        c.Children.Add(Separator());
        if (P.HasAudio)
        {
            RecordedVolume(c, false);
            c.Children.Add(Separator());
        }
        if (P.Microphone != null)
        {
            MicrophonePanel(c);
            c.Children.Add(Separator());
        }
        c.Children.Add(ActionButton("\uE8C6", L("在播放头处分割", "Split at playhead"), Split));
        c.Children.Add(Note(L("拖动视频片段的两端进行裁剪。删除片段后，后面的内容会自动衔接。", "Drag a clip edge to trim. Removing a clip closes the gap.")).Pad(0, 12, 0, 0));
    }

    void MarksPanel(StackPanel c)
    {
        int i = Index(Lane.Mark);
        if (i < 0 || i >= P.Annotations.Length)
        {
            if (drawTool == null)
            {
                c.Children.Add(Choices(MarkTools.Select(MarkName).ToArray(), -1, n => AddMark(MarkTools[n]), 3));
                c.Children.Add(Separator());
                c.Children.Add(Note(L("点击聚光灯或玻璃放大直接添加，其他工具在预览中绘制。", "Click Spotlight or Glass Loupe to insert. Draw other marks in the preview.")));
            }
            else
            {
                c.Children.Add(Pair(Txt(MarkName(drawTool), 13, "Text", true), Btn(L("取消", "Cancel"), CancelCanvas, "Field")));
                c.Children.Add(Note(L("单击放置，拖动绘制，按 Esc 取消。", "Click to place or drag to draw. Esc cancels.")));
                if (IsFrameTool(drawTool)) c.Children.Add(Note(L("按住 Shift 绘制正方形或正圆。", "Hold Shift for a square or circle.")));
            }
            return;
        }
        Annotation M() => P.Annotations[i];
        void Update(Annotation a, string? key = null)
        {
            if (key != "text") RememberDrawing(a, key is "w" or "h");
            Commit(P with { Annotations = P.Annotations.Replace(i, a) }, key == null ? null : "mark" + i + key, key == null);
        }
        if (StyledMark() >= 0) c.Children.Add(AnnotationSlots());
        if (M().Kind == "loupe")
        {
            LoupePanel(c, M, Update);
            return;
        }
        bool text = M().Kind == "text";
        bool spot = M().Kind == "spotlight";
        c.Children.Add(Note(spot ? L("拖动光圈或控制点可固定位置。", "Drag the light or a handle to pin it.") :
            M().Kind is "line" or "arrow" ? L("拖动端点调整方向和长度。", "Drag either end to change direction and length.") :
            L("拖动四角或边缘调整大小，按住 Shift 保持比例。", "Drag a corner or edge to resize. Hold Shift for proportions.")));
        if (text)
        {
            var field = EditText(M().Text, x => Update(M() with { Text = x }, "text"));
            c.Children.Add(field);
            if (focusText)
            {
                focusText = false;
                field.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
            }
        }
        if (spot)
        {
            var light = M().Light;
            string[] shapes = ["circle", "ellipse", "rect"];
            c.Children.Add(Choices([L("圆形", "Circle"), L("椭圆", "Oval"), L("圆角矩形", "Box")],
                Array.IndexOf(shapes, light.Shape), n => Update(M() with { Spot = M().Light with { Shape = shapes[n] } })).Pad(-2, 6, -2, 3));
            if (P.Pointer.Samples.Length > 0)
            {
                c.Children.Add(Toggle(L("跟随光标", "Follow cursor"), light.Follow, on =>
                {
                    var a = StageMark(M());
                    Update(a with { Spot = a.Light with { Follow = on } });
                }));
                if (light.Follow)
                    c.Children.Add(Range(L("跟随速度", "Response"), .35, 2, light.Speed,
                        x => Update(M() with { Spot = M().Light with { Speed = (float)x } }, "response"), Times, .05));
            }
            c.Children.Add(Range(L("暗部强度", "Dimming"), 0, 1, light.Darkness,
                x => Update(M() with { Spot = M().Light with { Darkness = (float)x } }, "dim"), Percent));
            c.Children.Add(Range(L("羽化", "Feather"), 0, .85, light.Feather,
                x => Update(M() with { Spot = M().Light with { Feather = (float)x } }, "feather"), Percent));
        }
        else if (M().Kind != "blur") AnnotationColor(c, M().Color, x => Update(M() with { Color = x }, "color"));
        if (Annotation.SupportsStyle(M().Kind))
        {
            c.Children.Add(Range(text ? L("字号", "Font size") : L("线宽", "Stroke"), text ? 18 : 1, text ? 160 : 26, M().Size, x => Update(M() with { Size = (float)x }, "size"), step: 1,
                reset: text ? Annotation.DefaultFontSize : Annotation.DefaultStroke));
            if (Annotation.IsBox(M().Kind))
                c.Children.Add(Toggle(L("圆角", "Rounded corners"), M().Rounded, on => Update(M() with { Rounded = on }, "rounded")));
            c.Children.Add(Range(L("发光", "Glow"), 0, 1, M().Glow, x => Update(M() with { Glow = (float)x }, "glow"),
                Percent, .01, Annotation.DefaultGlow));
            c.Children.Add(Range(L("阴影", "Shadow"), 0, 1, M().Shadow, x => Update(M() with { Shadow = (float)x }, "shadow"),
                Percent, .01, Annotation.DefaultShadow));
            c.Children.Add(Range(L("阴影柔和度", "Shadow softness"), 0, Annotation.MaxShadowSoftness, M().ShadowSoftness,
                x => Update(M() with { ShadowSoftness = (float)x }, "shadowSoftness"), x => $"{x:0.#} px", .5, Annotation.DefaultShadowSoftness));
            c.Children.Add(Range(L("阴影距离", "Shadow distance"), 0, Annotation.MaxShadowDistance, M().ShadowDistance,
                x => Update(M() with { ShadowDistance = (float)x }, "shadowDistance"), x => $"{x:0.#} px", .5, Annotation.DefaultShadowDistance));
        }
        if (spot || M().Kind is "blur" or "magnify")
        {
            bool circle = spot && M().Light.Shape == "circle";
            c.Children.Add(Range(circle ? L("直径", "Diameter") : L("宽度", "Width"), .01, 1, M().Width, x => Update(M() with { Width = (float)x }, "w"), Percent));
            if (!circle) c.Children.Add(Range(L("高度", "Height"), .01, 1, M().Height, x => Update(M() with { Height = (float)x }, "h"), Percent));
        }
        if (M().Kind is not ("blur" or "magnify")) c.Children.Add(Toggle(L("入场与退场动画", "Animate"), M().Animate, x => Update(M() with { Animate = x }, "animation")));
    }
}
