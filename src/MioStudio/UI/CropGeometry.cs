using System.Windows;

namespace MioStudio.UI;

// All points and deltas are in source pixels. Keep subpixel precision until
// the crop is committed, irrespective of the preview size or monitor DPI.
internal static class CropGeometry
{
    internal static Rect Fit(Rect current, Size source, double aspect)
    {
        if (source.Width <= 0 || source.Height <= 0) return Rect.Empty;
        if (current.IsEmpty || current.Width == 0 || current.Height == 0) current = new Rect(source);
        if (!(aspect > 0 && double.IsFinite(aspect))) return current;

        // Match the area, not the largest rectangle inside the previous one.
        // Only shift the center when the new shape reaches a source boundary.
        double height = Math.Sqrt(current.Width * current.Height / aspect);
        var size = BoxGeometry.LockedSize(height, aspect, source, Minimum(source));
        return Place(current.X + (current.Width - size.Width) / 2,
            current.Y + (current.Height - size.Height) / 2, size, source);
    }

    internal static Rect Drag(Rect start, BoxHandle handle, Vector delta, Size source, double aspect)
    {
        if (start.IsEmpty || source.Width <= 0 || source.Height <= 0) return Rect.Empty;
        if (handle == BoxHandle.Move)
            return Place(start.X + delta.X, start.Y + delta.Y, start.Size, source);

        var rect = BoxGeometry.Resize(start, handle, delta, source, aspect, Minimum(source));
        return Place(rect.Left, rect.Top, rect.Size, source);
    }

    static Size Minimum(Size source) => new(Math.Max(8, source.Width * .02), Math.Max(8, source.Height * .02));

    private static Rect Place(double left, double top, Size size, Size source)
    {
        // Crops reopened from normalized floats can be a fraction of a pixel over the edge.
        double w = Math.Min(size.Width, source.Width), h = Math.Min(size.Height, source.Height);
        return new(Math.Clamp(left, 0, source.Width - w), Math.Clamp(top, 0, source.Height - h), w, h);
    }
}
