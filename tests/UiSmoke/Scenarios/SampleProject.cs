using MioStudio.Core;
using MioStudio.Media;

sealed partial class UiScenarios
{
    internal static async Task CheckSampleProjectAsync()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Tour");
        var path = Path.Combine(folder, "示例工程.miostudio");
        CheckThat(Directory.GetFiles(folder, "*.miostudio", SearchOption.AllDirectories) is [var only] &&
            only == path && File.Exists(Path.Combine(folder, "cover.jpg")),
            "The distribution contains a single bundled sample and its cover");
        var project = ProjectStore.Load(path);
        CheckThat(project is { Clips.Length: 4, Zooms.Length: 3, Annotations.Length: 5, Captions.Length: 1 },
            "Sample loads four clips, three zooms, five annotations and a caption");
        CheckThat(project.Source == Path.ChangeExtension(path, ".mp4") &&
            project.PointerPath == Path.ChangeExtension(path, ".miopointer") &&
            project.Pointer.Samples.Length > 0 &&
            project.Webcam is { Visible: true, Replacement: { IsImage: true } image } &&
            image.Path == Path.Combine(folder, "camera.png"),
            "Sample resolves the local video, pointer track and visible camera image");

        var source = await MediaProbe.ReadAsync(project.Source);
        CheckThat(source.Width == project.Width && source.Height == project.Height &&
            source.Duration >= project.Clips.Max(c => c.Out) - .05,
            "Source video covers the full sample edit");
        Directory.CreateDirectory(ProjectStore.Home);
        var output = Path.Combine(ProjectStore.Home, "Sample.mp4");
        var (width, height) = project.OutputSize(480);
        const int fps = 30;
        await Exporter.ExportAsync(project, output, width, height, fps, 1,
            new Progress<double>(), default, hardware: false);
        var result = await MediaProbe.ReadAsync(output);
        CheckThat(result.Width == width && result.Height == height && result.Fps == fps &&
            Math.Abs(result.Duration - project.Duration) < .05,
            $"Sample export matches the edited duration ({result.Duration:F2}s, {width}×{height}, {fps} fps)");
    }
}
