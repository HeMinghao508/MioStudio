using MioStudio.Media;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task ExportCursorAvoidanceAsync(Project edited)
    {
        // The tour cursor enters the colour swatches, then moves down to the rotation slider.
        var tour = ProjectStore.Load(TourFixture.FileName);
        var demo = tour with
        {
            Webcam = edited.Webcam! with { Fixed = new(1,.50f,.34f), Size = null, Margin = 60,
                Mirror = false, PhysicalShadow = true, LightAngle = 347, Shadow = .55f },
            Clips = [new(0,5.85)], Zooms = [], Captions = []
        };
        var output = Path.Combine(folder, "WebcamAvoidance.mp4");
        await Exporter.ExportAsync(demo,output,1280,800,60,2,new Progress<double>(),default);
        var probe = await MediaProbe.ReadAsync(output);
        CheckThat(probe.Fps == 60 && Math.Abs(probe.Duration - demo.Duration) < .05,
            "Cursor avoidance with a saved webcam track exports at 60 fps");
    }

    static async Task ExportExamplesAsync(Project original, WebcamTrack reopened)
    {
        var version = typeof(StudioWindow).Assembly.GetName().Version!.ToString(3);
        var insetPath=Path.GetFullPath($"artifacts/MioStudio-{version}-Webcam.mp4");
        var demo = ProjectStore.Load(TourFixture.FileName) with
        {
            Webcam=reopened, Clips=[new(0,5.55)],
            Zooms=[new(.45,5.25,1.56f,.52f,.51f,false,.93f,.78)],
            Annotations=[],Captions=[]
        };
        await Exporter.ExportAsync(demo,insetPath,1280,800,60,2,new Progress<double>(),default);
        var stats=await MediaProbe.ReadAsync(insetPath);
        CheckThat(stats.Fps==60 && Math.Abs(stats.Duration-5.55)<.06,"animated webcam export");
        var tour = Path.GetFullPath($"artifacts/MioStudio-{version}-Tour.mp4");
        await Exporter.ExportAsync(original,tour,1920,1200,60,2,new Progress<double>(),default);
        var info = await MediaProbe.ReadAsync(tour);
        CheckThat(info.HasAudio && info.Fps==60 && Math.Abs(info.Duration-11)<.05,"demo export");
        // Exercise the actual encoder with a jump cut inside a moving light.
        var effects = ProjectStore.Load(TourFixture.FileName) with
        {
            Cursor = original.Cursor with { Style="tahoe", Shadow=true },
            Clips = [new(0,1.8),new(2.55,11)],
            Scene = original.Scene with { PhysicalShadow=true, Softness=.85f, LightAngle=325, Shadow=.88f, Border=true, BorderColor="#4983BC" },
            Zooms = [new(1.45,4.9,1.58f,.76f,.57f,false), new(6.13,8.35,1.65f,.86f,.58f)],
            Captions = [
                new(.14,1.42,"标注发光与阴影"),
                new(1.51,3.05,"剪切点的光标衔接"),
                new(3.12,4.89,"聚光灯平滑跟随"),
                new(6.13,8.35,"自动运镜与安全区"),
                new(9,10.15,"物理阴影与画面描边")
            ],
            Annotations = [
                new Annotation(.14,1.56,"arrow", X:.54f,Y:.36f,Width:.16f,Height:.09f,Size:9) { ReverseY=true, Glow=.88f, Shadow=.7f },
                new Annotation(1.48,4.96,"spotlight",Width:.185f) { Spot=new(Feather:.36f) },
                new Annotation(6.22,7.58,"rect",X:.871f,Y:.585f,Width:.128f,Height:.073f,Size:4,Color:"#4689FF") {Glow=.68f,Shadow=.5f}
            ]
        };
        string sample = Path.GetFullPath($"artifacts/MioStudio-{version}-Effects.mp4");
        string projectPath = Path.ChangeExtension(sample,".miostudio");
        ProjectStore.Save(projectPath, effects);
        await Exporter.ExportAsync(ProjectStore.Load(projectPath),sample,1536,960,60,2,new Progress<double>(),default);
        var probe = await MediaProbe.ReadAsync(sample);
        CheckThat(probe.HasAudio && probe.Fps==60 && Math.Abs(probe.Duration-effects.Duration)<.05,"effects export from reopened project");
    }
}
