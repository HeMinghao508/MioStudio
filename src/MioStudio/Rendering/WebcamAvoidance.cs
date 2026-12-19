using MioStudio.Core;

namespace MioStudio.Rendering;

// Evaluate on the edited timeline. A seek, a dropped preview frame and an
// out-of-order export request must all give the same dissolve.
internal sealed partial class WebcamPainter
{
    private const double Lead = .18, Hold = .16, Return = .30;
    private const int SamplesPerSecond = 90;

    internal float Opacity(Project project, WebcamTrack track, Camera camera,
        EditedPointer pointer, double time, int width, int height)
    {
        if (!track.AvoidCursor || !project.Cursor.Visible || project.Pointer.Samples.Length == 0) return 1;
        PrepareContour(track.Roundness);

        // Each point inside the inset contributes a soft fade, a short hold
        // and a slower recovery. Overlapping visits share the same envelope.
        int first = Math.Max(0, (int)Math.Ceiling((time - Hold - Return) * SamplesPerSecond));
        int last = (int)Math.Floor((time + Lead) * SamplesPerSecond);
        float coverage = 0;
        for (int i = last; i >= first; --i)
        {
            double at = (double)i / SamplesPerSecond;
            double age = time - at;
            float weight = age < 0 ? PointerMotion.Ease(1 + age / Lead) :
                1 - PointerMotion.Ease((age - Hold) / Return);
            if (weight <= coverage) continue;
            if (pointer.VisiblePosition(project, at, out var source) is not { } point) continue;
            var pose = camera.Evaluate(at);
            if (!pose.Crop.Contains(point)) continue;
            var screen = pose.ToScreen(pose.Frame.Map(pose.Crop, point));
            if (screen.X is < 0 or > 1 || screen.Y is < 0 or > 1) continue;

            // Test the normal, zoom-adjusted footprint, never the animated one.
            var placement = track.At(source);
            var box = new WebcamLayout(width, height, placement, camera.WebcamProgress(at), track).Box(placement);
            // Use the same contour as the video mask. Fade solely by time so
            // parking at the edge cannot leave a permanently blurred inset.
            float x = screen.X * width, y = screen.Y * height;
            if (!box.Contains(x, y) ||
                !contour.Contains((x - box.Left) * Tile / box.Width, (y - box.Top) * Tile / box.Height)) continue;
            coverage = weight;
            if (coverage >= 1) return 0;
        }
        return 1 - coverage;
    }

}
