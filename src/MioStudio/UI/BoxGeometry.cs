using System.Windows;
using System.Windows.Input;

namespace MioStudio.UI;

internal enum BoxHandle { None, Move, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Start, End }

internal static class BoxGeometry
{
    // Hit testing uses display coordinates. The resize itself stays in the
    // caller's space, independent of preview resolution and camera scale.
    internal static BoxHandle Hit(Rect r, Point p)
    {
        if (!Rect.Inflate(r, 9, 9).Contains(p)) return BoxHandle.None;
        // Reserve the middle for moving even when two grip hit areas would overlap.
        double x = Math.Min(9, r.Width / 4), y = Math.Min(9, r.Height / 4);
        bool left = p.X <= r.Left + x, right = p.X >= r.Right - x;
        if (p.Y <= r.Top + y) return left ? BoxHandle.TopLeft : right ? BoxHandle.TopRight : BoxHandle.Top;
        if (p.Y >= r.Bottom - y) return left ? BoxHandle.BottomLeft : right ? BoxHandle.BottomRight : BoxHandle.Bottom;
        return left ? BoxHandle.Left : right ? BoxHandle.Right : BoxHandle.Move;
    }

    internal static Cursor CursorFor(BoxHandle handle) => handle switch
    {
        BoxHandle.TopLeft or BoxHandle.BottomRight => Cursors.SizeNWSE,
        BoxHandle.TopRight or BoxHandle.BottomLeft => Cursors.SizeNESW,
        BoxHandle.Left or BoxHandle.Right => Cursors.SizeWE,
        BoxHandle.Top or BoxHandle.Bottom => Cursors.SizeNS,
        BoxHandle.Move => Cursors.SizeAll,
        BoxHandle.Start or BoxHandle.End => Cursors.Cross,
        _ => Cursors.Arrow
    };

    internal static Rect Resize(Rect start, BoxHandle handle, Vector delta, Size source, double aspect, Size minimum)
    {
        var (x, y) = handle switch
        {
            BoxHandle.TopLeft => (-1, -1),
            BoxHandle.Top => (0, -1),
            BoxHandle.TopRight => (1, -1),
            BoxHandle.Right => (1, 0),
            BoxHandle.BottomRight => (1, 1),
            BoxHandle.Bottom => (0, 1),
            BoxHandle.BottomLeft => (-1, 1),
            BoxHandle.Left => (-1, 0),
            _ => (0, 0)
        };
        if (x == 0 && y == 0) return start;

        // The opposite corner stays fixed. On a side drag the other axis
        // expands equally on either side of the opposite edge's midpoint.
        double ax = (1 - x) * .5, ay = (1 - y) * .5;
        var anchor = new Point(start.X + ax * start.Width, start.Y + ay * start.Height);
        var room = new Size(Room(anchor.X, x, source.Width), Room(anchor.Y, y, source.Height));
        // A mark can have its fixed edge beyond the canvas. Keep its center
        // reachable without pulling that edge back into view on the first drag.
        if (x == 0) room.Width = Math.Max(room.Width, start.Width);
        if (y == 0) room.Height = Math.Max(room.Height, start.Height);
        minimum.Width = Math.Max(minimum.Width, 2 * Math.Max(-anchor.X, anchor.X - source.Width));
        minimum.Height = Math.Max(minimum.Height, 2 * Math.Max(-anchor.Y, anchor.Y - source.Height));
        double w = start.Width + x * delta.X, h = start.Height + y * delta.Y;
        Size size;
        if (aspect > 0 && double.IsFinite(aspect))
        {
            // Orthogonally project a corner drag onto the aspect diagonal.
            // For a side drag only movement perpendicular to the edge counts.
            double desired = x == 0 ? h : y == 0 ? w / aspect : (w * aspect + h) / (aspect * aspect + 1);
            size = LockedSize(desired, aspect, room, minimum);
        }
        else
        {
            size = new(x == 0 ? start.Width : Math.Clamp(w, Math.Min(minimum.Width, room.Width), room.Width),
                y == 0 ? start.Height : Math.Clamp(h, Math.Min(minimum.Height, room.Height), room.Height));
        }
        return new Rect(anchor.X - ax * size.Width, anchor.Y - ay * size.Height, size.Width, size.Height);
    }

    private static double Room(double anchor, int direction, double edge) => direction switch
    {
        -1 => Math.Clamp(anchor, 0, edge),
        1 => Math.Clamp(edge - anchor, 0, edge),
        _ => 2 * Math.Max(0, Math.Min(anchor, edge - anchor))
    };

    internal static Size LockedSize(double desiredHeight, double aspect, Size room, Size minimum)
    {
        double min = Math.Max(minimum.Width / aspect, minimum.Height);
        double max = Math.Min(room.Width / aspect, room.Height);
        // Even a very small source must retain the exact requested ratio.
        double h = Math.Clamp(desiredHeight, Math.Min(min, max), max);
        return new(Math.Min(h * aspect, room.Width), h);
    }
}
