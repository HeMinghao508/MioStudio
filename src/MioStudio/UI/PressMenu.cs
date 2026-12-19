using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// The menu lives in the owner's visual tree. A single press is either a drag
// selection or a click to latch the list. No native popup window can dismiss
// itself and replay the same mouse-down into its own trigger.
internal sealed partial class PressMenu : Adorner
{
    internal readonly record struct Item(string Label, Action Action, bool Divider = false, string? Icon = null, Action? Delete = null);
    sealed record Trigger(Func<IEnumerable<Item>>? Options, string? Current,
        Func<Action, FrameworkElement>? PanelFactory = null, FrameworkElement? Beside = null);
    static readonly DependencyProperty TriggerProperty =
        DependencyProperty.RegisterAttached("Trigger", typeof(Trigger), typeof(PressMenu));
    static PressMenu? active;
    readonly FrameworkElement anchor;
    readonly Window owner;
    readonly AdornerLayer layer;
    readonly Rect origin;
    readonly double? sideEdge;
    readonly Item[] items;
    readonly List<Button> buttons = [];
    readonly ScrollViewer? scroll;
    readonly Grid card;
    readonly int selected;
    MouseButton? tracking;
    bool fromTrigger;
    int highlight = -1;
    string search = "";
    long typed;

    internal static IEnumerable<Item> Items(IEnumerable<(string Label, Action Action)> options) =>
        options.Select(x => new Item(x.Label, x.Action));

    public static void Attach(Button anchor, Func<IEnumerable<(string Label, Action Action)>> options, string? current = null) =>
        Attach(anchor, () => Items(options()), current);

    public static void Attach(Button anchor, Func<IEnumerable<Item>> options, string? current = null) =>
        Attach(anchor, new Trigger(options, current));

    static void Attach(Button anchor, Trigger trigger)
    {
        if (anchor.GetValue(TriggerProperty) == null)
        {
            anchor.PreviewMouseDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Left) return;
                e.Handled = true;
                Toggle(anchor)?.BeginDrag(MouseButton.Left, true);
            };
            // Keyboard / automation invocation. Pointer presses are consumed in preview.
            anchor.Click += (_, _) => Toggle(anchor)?.Navigate(Key.Down);
        }
        anchor.SetValue(TriggerProperty, trigger);
    }

    public static void SetCurrent(Button button, string? label)
    {
        if (button.GetValue(TriggerProperty) is Trigger trigger)
        {
            button.SetValue(TriggerProperty, trigger with { Current = label });
            if (label != null) AutomationProperties.SetName(button, label);
        }
    }

    internal static PressMenu? Toggle(Button button)
    {
        if (active?.anchor == button) { active.Close(); return null; }
        if (button.GetValue(TriggerProperty) is not Trigger source || !button.IsEnabled) return null;
        return Open(button, source.Options?.Invoke().ToArray() ?? [], source.Current, null, source.PanelFactory);
    }

    public static void AttachContext(Button anchor, Func<IEnumerable<(string Label, Action Action)>> options) =>
        AttachContext(anchor, () => Items(options()).ToArray());

    public static void AttachContext(FrameworkElement anchor, Func<Item[]> entries)
    {
        anchor.PreviewMouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            var items = entries();
            if (items.Length == 0) return;
            anchor.Focus();
            Context(anchor, e.GetPosition(anchor), items);
        };
        anchor.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Apps && !(key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            Point? center = anchor is Button ? null : new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2);
            Open(anchor, entries(), null, center)?.Navigate(Key.Down);
        };
    }

    public static void Context(FrameworkElement anchor, Point point, Item[] items) =>
        Open(anchor, items, null, point)?.BeginDrag(MouseButton.Right, true);

    static PressMenu? Open(FrameworkElement anchor, Item[] items, string? current, Point? at,
        Func<Action, FrameworkElement>? panelFactory = null)
    {
        active?.Close();
        if ((items.Length == 0 && panelFactory == null) || Window.GetWindow(anchor) is not { Content: FrameworkElement root } owner ||
            AdornerLayer.GetAdornerLayer(root) is not { } layer) return null;
        // Retire a fading menu before a rapid re-open or switch to a neighbour.
        if (layer.GetAdorners(root) is { } previous)
            foreach (var old in previous.OfType<PressMenu>()) old.Remove();
        var origin = at is Point mouse ? new Rect(anchor.TranslatePoint(mouse, root), new Size())
            : anchor.TransformToAncestor(root).TransformBounds(new Rect(anchor.RenderSize));
        var menu = new PressMenu(anchor, owner, root, layer, origin, items, current, panelFactory);
        active = menu;
        layer.Add(menu);
        layer.UpdateLayout();
        menu.Animate(true);
        menu.FocusPanel();
        return menu;
    }

    PressMenu(FrameworkElement anchor, Window owner, FrameworkElement root, AdornerLayer layer,
        Rect origin, Item[] items, string? current, Func<Action, FrameworkElement>? panelFactory) : base(root)
    {
        this.anchor = anchor;
        this.owner = owner;
        this.layer = layer;
        this.origin = origin;
        this.items = items;
        selected = Array.FindIndex(items, x => x.Label == current);
        WindowChrome.SetIsHitTestVisibleInChrome(this, true);
        card = new Grid();
        var back = new Surface
        {
            Radius = 15,
            Fill = B("Menu"),
            Stroke = B("MenuLine"),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 5, Direction = 270, Opacity = Dark ? .50 : .18 }
        };
        card.Children.Add(back);
        if (panelFactory != null)
        {
            if (anchor.GetValue(TriggerProperty) is Trigger { Beside: { } rail })
                sideEdge = rail.TranslatePoint(new Point(), root).X;
            Panel = panelFactory(Close);
            AddPanel(Panel);
        }
        else
        {
            card.MinWidth = Math.Max(128, origin.Width);
            card.MaxWidth = 380;
            var rows = Stack();
            for (int i = 0; i < items.Length; i++) AddRow(rows, i);
            scroll = Scroll(rows);
            card.Children.Add(scroll.Inset(5));
        }
        AddVisualChild(card);
        owner.PreviewMouseDown += Outside;
        owner.Deactivated += Dismiss;
        owner.SizeChanged += Dismiss;
        anchor.Unloaded += Dismiss;
    }

    void AddRow(StackPanel rows, int i)
    {
        var item = items[i];
        if (item.Divider) rows.Children.Add(Separator().Pad(7, 4, 7, 4));
        var label = item.Label.Split('\t', 2);
        var line = GridOf([item.Icon != null ? 25 : selected >= 0 ? 21 : -1, 0, -1]);
        if (i == selected) line.Children.Add(Glyph("\uE73E", 13, "Text"));
        else if (item.Icon is { } code)
        {
            var icon = ToolIcon(code);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            line.Children.Add(icon);
        }
        line.Children.Add(Txt(label[0]).At(1));
        if (item.Delete != null)
        {
            var trash = Glyph("\uE74D", 13, "Muted").Tip(L("删除 · Del", "Delete · Del"));
            trash.Background = Brushes.Transparent;
            trash.Padding = new(8, 7, 8, 7);
            trash.Tag = item.Delete;
            line.Children.Add(trash.Pad(8, 0, 0, 0).At(2));
        }
        else if (label.Length > 1) line.Children.Add(Txt(label[1], 11, "Muted").Pad(14, 0, 0, 0).At(2));
        var pill = Box(line.Pad(9, 0, item.Delete == null ? 9 : 1, 0), "Transparent", 7, false);
        pill.Height = 28;
        var button = Btn(pill, () => Select(i));
        button.Template = (ControlTemplate)FindResource("MenuRow");
        button.Padding = new(0);
        button.Focusable = false;
        button.Cursor = Cursors.Arrow;
        button.Tag = i;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(button, label[0]);
        buttons.Add(button);
        rows.Children.Add(button);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? card : throw new ArgumentOutOfRangeException(nameof(index));
    protected override Size MeasureOverride(Size available)
    {
        var size = AdornedElement.RenderSize;
        var space = sideEdge.HasValue ? size.Height - 16 : Math.Max(origin.Top, size.Height - origin.Bottom) - 13;
        var height = Panel == null ? Math.Clamp(space, 38, 384) : Math.Max(0, space);
        card.Measure(new Size(Math.Max(0, size.Width - 16), height));
        return size;
    }
    protected override Size ArrangeOverride(Size size)
    {
        var s = card.DesiredSize;
        if (sideEdge is double edge)
        {
            // Stay clear of both columns of the rail, even with a tall timeline.
            var left = Math.Max(8, edge - s.Width - 8);
            var top = Math.Clamp(origin.Bottom - s.Height, 8, Math.Max(8, size.Height - s.Height - 8));
            card.Arrange(new Rect(left, top, s.Width, s.Height));
            card.RenderTransformOrigin = new(1, Math.Clamp((origin.Top + origin.Height / 2 - top) / Math.Max(1, s.Height), 0, 1));
            return size;
        }
        bool above = origin.Bottom + s.Height + 13 > size.Height && (Panel == null || origin.Top > size.Height - origin.Bottom);
        var x = Math.Clamp(Panel == null ? origin.Left : origin.Right - s.Width, 8, Math.Max(8, size.Width - s.Width - 8));
        card.Arrange(new Rect(x, above ? origin.Top - 5 - s.Height : origin.Bottom + 5, s.Width, s.Height));
        card.RenderTransformOrigin = new(Math.Clamp((origin.Left + origin.Width / 2 - x) / Math.Max(1, s.Width), 0, 1), above ? 1 : 0);
        return size;
    }

    void Animate(bool opening)
    {
        if (!SystemParameters.ClientAreaAnimation) { if (!opening) Remove(); return; }
        var duration = TimeSpan.FromMilliseconds(opening ? 150 : 100);
        var curve = opening ? new KeySpline(.2, .75, .25, 1) : new KeySpline(.25, .1, .25, 1);
        DoubleAnimationUsingKeyFrames To(double from, double to) => new()
        {
            KeyFrames = { new DiscreteDoubleKeyFrame(from, TimeSpan.Zero), new SplineDoubleKeyFrame(to, duration, curve) }
        };
        var fade = To(opening ? 0 : card.Opacity, opening ? 1 : 0);
        if (!opening) fade.Completed += (_, _) => Remove();
        var grow = new ScaleTransform();
        var move = new TranslateTransform();
        card.RenderTransform = new TransformGroup { Children = { grow, move } };
        var scale = opening ? To(.98, 1) : To(1, .985);
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
        if (opening && sideEdge.HasValue) move.BeginAnimation(TranslateTransform.XProperty, To(4, 0));
        else if (opening) move.BeginAnimation(TranslateTransform.YProperty, To(card.RenderTransformOrigin.Y == 0 ? -4 : 4, 0));
        card.BeginAnimation(OpacityProperty, fade);
    }

    void Remove()
    {
        if (VisualTreeHelper.GetParent(this) != null) layer.Remove(this);
    }

    void Outside(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject hit)
        {
            var visual = hit as Visual ?? (hit as FrameworkContentElement)?.Parent as Visual;
            if (visual != null && (visual == this || IsAncestorOf(visual))) return;
            if (anchor is Button or Image && visual != null && (visual == anchor || anchor.IsAncestorOf(visual))) e.Handled = true;
        }
        Close();
    }
    void Dismiss(object? sender, EventArgs e) => Close();
    void Close()
    {
        if (active != this) return;
        active = null;
        owner.PreviewMouseDown -= Outside;
        owner.Deactivated -= Dismiss;
        owner.SizeChanged -= Dismiss;
        anchor.Unloaded -= Dismiss;
        EndDrag();
        DetachPanel();
        IsHitTestVisible = false;
        if (!anchor.IsLoaded || !owner.IsVisible) Remove();
        else Animate(false);
    }

    void SetHighlight(int index)
    {
        if (highlight == index) return;
        Paint(highlight, false);
        highlight = index;
        Paint(highlight, true);
        void Paint(int i, bool on)
        {
            if (i < 0) return;
            var pill = (Surface)buttons[i].Content;
            pill.Fill = on ? B("Accent") : Brushes.Transparent;
            foreach (UIElement element in ((Grid)pill.Child).Children)
            {
                var color = on ? Brushes.White : B(Grid.GetColumn(element) == 2 ? "Muted" : "Text");
                if (element is TextBlock label) label.Foreground = color;
                else if (element is System.Windows.Shapes.Path icon) icon.Stroke = color;
            }
        }
    }

    void Select(int index, bool delete = false)
    {
        if (active != this) return;
        var action = delete ? items[index].Delete : items[index].Action;
        if (action == null) return;
        Close();
        action();
    }

    int ItemAt(Point p) => ItemAt(p, out _);
    int ItemAt(Point p, out bool delete)
    {
        delete = false;
        if (scroll == null || scroll.InputHitTest(TranslatePoint(p, scroll)) is not Visual target) return -1;
        for (DependencyObject? v = target; v != null && v != scroll; v = VisualTreeHelper.GetParent(v))
        {
            if (v is TextBlock { Tag: Action }) delete = true;
            if (v is Button { Tag: int index }) return index;
        }
        return -1;
    }
    void BeginDrag(MouseButton button, bool trigger)
    {
        if (Panel != null) return;
        tracking = button;
        fromTrigger = trigger;
        if (!CaptureMouse()) tracking = null;
    }
    void EndDrag()
    {
        tracking = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (e.OriginalSource == this && tracking.HasValue) Close();
    }
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || ItemAt(e.GetPosition(this)) < 0) return;
        e.Handled = true;
        BeginDrag(MouseButton.Left, false);
    }
    protected override void OnMouseMove(MouseEventArgs e) => SetHighlight(ItemAt(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => SetHighlight(-1);
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (scroll == null) return;
        // Captured drags and ordinary hovering share the same wheel distance.
        // Re-evaluate the hot row even if the pointer never moved.
        double step = SystemParameters.WheelScrollLines < 0 ? scroll.ViewportHeight : SystemParameters.WheelScrollLines * buttons[0].ActualHeight;
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset - step * e.Delta / Mouse.MouseWheelDeltaForOneLine);
        scroll.UpdateLayout();
        SetHighlight(ItemAt(e.GetPosition(this)));
        e.Handled = true;
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != tracking) return;
        e.Handled = true;
        EndDrag();
        ReleaseAt(e.GetPosition(this), fromTrigger);
    }
    internal void ReleaseAt(Point p, bool trigger)
    {
        if (active != this || Panel != null) return;
        int index = ItemAt(p, out bool delete);
        if (index >= 0) Select(index, delete);
        else if (!trigger || !Rect.Inflate(origin, 5, 5).Contains(p)) Close();
    }

    public static bool HandleKey(KeyEventArgs e)
    {
        // The editor must skip its own shortcuts, but the routed key still needs
        // to reach the panel's text fields, buttons and keyboard navigation.
        if (active?.Panel != null) return true;
        if (active != null)
        {
            if (e.Key == Key.Tab) { active.Close(); return true; }
            if (e.Key == Key.System) { active.Close(); return false; }
            if (!e.IsRepeat || e.Key is Key.Down or Key.Up) active.Navigate(e.Key);
        }
        else if (Keyboard.FocusedElement is Button b && b.GetValue(TriggerProperty) is Trigger trigger &&
            e.Key is Key.Enter or Key.Space or Key.Down or Key.Up && Keyboard.Modifiers == ModifierKeys.None)
        {
            // Arrow keys move between rail buttons. Enter and Space open the panel.
            if (trigger.Beside != null && e.Key is Key.Up or Key.Down) return false;
            if (!e.IsRepeat) Toggle(b)?.Navigate(e.Key == Key.Up ? Key.Up : Key.Down);
        }
        else return false;
        e.Handled = true;
        return true;
    }

    internal void Navigate(Key key)
    {
        if (active != this) return;
        if (Panel != null)
        {
            if (key == Key.Escape) Close();
            return;
        }
        int n = items.Length;
        int index = highlight;
        switch (key)
        {
            case Key.Escape: Close(); return;
            case Key.Delete: if (index >= 0) Select(index, delete: true); return;
            case Key.Enter or Key.Space: if (index >= 0) Select(index); return;
            case Key.Down or Key.Up:
                if (index < 0) index = selected >= 0 ? selected : key == Key.Down ? 0 : n - 1;
                else index = (index + (key == Key.Down ? 1 : n - 1)) % n;
                break;
            case Key.Home: index = 0; break;
            case Key.End: index = n - 1; break;
            case >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9:
                long now = Environment.TickCount64;
                var ch = key >= Key.A ? (char)('A' + (key - Key.A)) : (char)('0' + (key - Key.D0));
                search = now - typed > 900 || (search.Length == 1 && search[0] == ch) ? ch.ToString() : search + ch;
                typed = now;
                for (int i = 0; i < n; i++)
                {
                    int candidate = (highlight + i + (search.Length == 1 ? 1 : 0) + n) % n;
                    if (!items[candidate].Label.StartsWith(search, StringComparison.CurrentCultureIgnoreCase)) continue;
                    index = candidate;
                    break;
                }
                break;
            default: return;
        }
        SetHighlight(index);
        if (index >= 0) buttons[index].BringIntoView();
    }
}
