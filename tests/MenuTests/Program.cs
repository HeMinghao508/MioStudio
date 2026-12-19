using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.UI;

// A transparent non-activating WPF host. Exercise the real adorner, routed
// events and hit tests, without synthesising any system mouse or key input.
internal static class Program
{
    [STAThread]
    static int Main()
    {
        AppContext.SetData("MioStudio.Profile", Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        var app = new Application();
        app.Resources = new ResourceDictionary { Source = new Uri("/MioStudio;component/UI/Theme.xaml", UriKind.Relative) };
        Kit.Prefs.Theme = "dark";
        Kit.SetTheme();
        var root = new Canvas { Background = Kit.B("Panel") };
        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Opacity = 0,
            ShowActivated = false, ShowInTaskbar = false, Width = 460, Height = 340, Content = root
        };
        window.PreviewKeyDown += (_, e) => PressMenu.HandleKey(e);
        window.Loaded += async (_, _) =>
        {
            try { await Test(root); app.Shutdown(0); }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        };
        return app.Run(window);
    }

    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T hit) yield return hit;
            foreach (var sub in Descendants<T>(child)) yield return sub;
        }
    }

    static async Task Test(Canvas root)
    {
        int passed = 0, builds = 0;
        var results = new List<int>();
        var layer = AdornerLayer.GetAdornerLayer(root)!;
        void SaveView(string name)
        {
            if (!Environment.GetCommandLineArgs().Contains("--screens")) return;
            Directory.CreateDirectory("artifacts/qa");
            var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            image.Render(layer);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create($"artifacts/qa/{name}.png");
            png.Save(output);
        }
        var trigger = Kit.MenuButton("16:9", () =>
        {
            builds++;
            return [("原始", () => results.Add(1)), ("16:9", () => results.Add(2)), ("4:3", () => results.Add(3))];
        });
        var tools = Kit.MenuButton("添加图层", () => [("Alpha\tA", () => results.Add(4)), ("Beta", () => results.Add(5))]);
        var preset = Kit.Tool("\uE710", "Preset", () => { });
        PressMenu.AttachContext(preset, () => [("Use", () => results.Add(6))]);
        void Put(Button button, int x, int y)
        {
            Canvas.SetLeft(button, x);
            Canvas.SetTop(button, y);
            root.Children.Add(button);
        }
        Put(trigger, 20, 20);
        Put(tools, 340, 298);
        Put(preset, 220, 20);
        root.UpdateLayout();
        PressMenu? Open() => layer.GetAdorners(root)?.OfType<PressMenu>().SingleOrDefault(m => m.IsHitTestVisible);
        void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            passed++;
            Console.WriteLine("PASS " + name);
        }
        static Point Center(FrameworkElement target, PressMenu menu) =>
            target.TranslatePoint(new(target.ActualWidth / 2, target.ActualHeight / 2), menu);
        static Point At(PressMenu menu, int index) =>
            Center(Descendants<Button>(menu).Single(b => Equals(b.Tag, index)), menu);
        KeyEventArgs KeyDown(Button b, Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(root)!, 0, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            b.RaiseEvent(args);
            return args;
        }
        MouseButtonEventArgs Press(Button b)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            b.RaiseEvent(args);
            return args;
        }

        var menu = PressMenu.Toggle(trigger)!;
        Check(Open() == menu && At(menu, 0).Y > 48, "Opens below the button");
        menu.ReleaseAt(Center(trigger, menu), true);
        Check(Open() == menu && results.Count == 0, "Click latches without picking a row");
        Check(Press(trigger).Handled && Open() == null && builds == 1, "A second press closes once, no replay into trigger");
        for (int i = 0; i < 8; i++)
        {
            menu = PressMenu.Toggle(trigger)!;
            menu.ReleaseAt(Center(trigger, menu), true);
            Press(trigger);
        }
        Check(builds == 9 && Open() == null, "Rapid toggles never stack or rebuild on dismissal");

        menu = PressMenu.Toggle(trigger)!;
        KeyDown(trigger, Key.Down);
        var rows = Descendants<Button>(menu).Where(b => b.Tag is int).ToArray();
        Check(rows.All(row => row.Template == root.FindResource("MenuRow")) &&
              rows.Count(row => ((Surface)row.Content).Fill == Kit.B("Accent")) == 1,
              "Single accent surface on first highlight, no intermediate hover layer");
        await Task.Delay(350);
        SaveView("MenuDark");
        var point = At(menu, 2);
        menu.ReleaseAt(point, true);
        menu.ReleaseAt(point, true);
        Check(Open() == null && results.SequenceEqual([3]), "Hold, drag to third item and release exactly once");
        menu = PressMenu.Toggle(trigger)!;
        menu.ReleaseAt(Center(trigger, menu), true);
        menu.ReleaseAt(At(menu, 0), false);
        Check(Open() == null && results.SequenceEqual([3, 1]), "Click then choose with a second press");
        menu = PressMenu.Toggle(trigger)!;
        menu.ReleaseAt(new(-12, -3), true);
        Check(Open() == null && results.Count == 2, "Release outside cancels");
        trigger.LayoutTransform = new ScaleTransform(1.35, 1.35);
        root.UpdateLayout();
        menu = PressMenu.Toggle(trigger)!;
        var bottom = trigger.TranslatePoint(new(0, trigger.ActualHeight), menu);
        Check(At(menu, 0).Y > bottom.Y + 16, "Pointer target under 135% editor scaling");
        menu.ReleaseAt(Center(Descendants<TextBlock>(menu).First(t => t.Text == "原始"), menu), true);
        Check(Open() == null && results.Last() == 1, "Release directly over menu label");
        PressMenu.Toggle(trigger);
        Check(!Press(preset).Handled && Open() == null, "Unrelated controls receive outside presses");
        PressMenu.Toggle(trigger);
        menu = PressMenu.Toggle(tools)!;
        var second = At(menu, 1);
        Check(Open() == menu && second.Y < 298 && second.X < root.ActualWidth, "Changing triggers replaces and flips near viewport edge");
        menu.ReleaseAt(second, true);
        Check(results.Last() == 5, "Immediate drag while the list is animating");
        trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(KeyDown(trigger, Key.Enter).Handled && results.Last() == 2 && Open() == null, "Keyboard opens on the current selection");
        PressMenu.SetCurrent(trigger, "4:3");
        trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(KeyDown(trigger, Key.Enter).Handled && results.Last() == 3 && Open() == null, "Current label reflects a setting change");
        PressMenu.Toggle(trigger);
        KeyDown(trigger, Key.End);
        KeyDown(trigger, Key.Down);
        KeyDown(trigger, Key.Space);
        Check(results.Last() == 1 && Open() == null, "End, wrap and Space");
        PressMenu.Toggle(tools);
        KeyDown(tools, Key.B);
        KeyDown(tools, Key.Enter);
        Check(results.Last() == 5, "Type to find a command");
        PressMenu.Toggle(trigger);
        Check(KeyDown(trigger, Key.Escape).Handled && Open() == null, "Escape consumed before editor shortcuts");
        Check(KeyDown(preset, Key.Apps).Handled && Open() != null, "Context key opens preset menu");
        KeyDown(preset, Key.Enter);
        Check(Open() == null && results.Last() == 6, "Context command and focus routing");

        var manage = Kit.MenuButton("Presets", () => new PressMenu.Item[]
        {
            new("Save", () => results.Add(7)),
            new("Demo", () => results.Add(8), Delete: () => results.Add(9))
        });
        Put(manage, 160, 90);
        root.UpdateLayout();
        menu = PressMenu.Toggle(manage)!;
        var count = results.Count;
        KeyDown(manage, Key.Home);
        KeyDown(manage, Key.Delete);
        Check(Open() == menu && results.Count == count, "Del ignores menu commands without a delete action");
        KeyDown(manage, Key.Down);
        KeyDown(manage, Key.Delete);
        Check(Open() == null && results.Skip(count).SequenceEqual([9]), "Del only requests deletion of the highlighted preset");
        menu = PressMenu.Toggle(manage)!;
        var trash = Descendants<TextBlock>(menu).Single(t => t.Text == "\uE74D");
        var trashPoint = Center(trash, menu);
        menu.ReleaseAt(trashPoint, false);
        menu.ReleaseAt(trashPoint, false);
        Check(Open() == null && results.Skip(count).SequenceEqual([9, 9]), "Trash hit requests deletion once without applying");
        menu = PressMenu.Toggle(manage)!;
        menu.ReleaseAt(Center(Descendants<TextBlock>(menu).Single(t => t.Text == "Demo"), menu), true);
        Check(results.Skip(count).SequenceEqual([9, 9, 8]), "Dragging onto a preset name still applies it");

        Kit.Prefs.Theme = "light";
        Kit.SetTheme();
        root.Children.Clear();
        root.Background = Kit.B("Panel");
        var longList = Kit.MenuButton("Many", () => Enumerable.Range(10, 45).Select(n => ($"Item {n}", (Action)(() => results.Add(n)))));
        Put(longList, 335, 20);
        root.UpdateLayout();
        menu = PressMenu.Toggle(longList)!;
        KeyDown(longList, Key.End);
        root.UpdateLayout();
        await Task.Delay(170);
        SaveView("MenuLight");
        Check(At(menu, 44).Y < root.ActualHeight && At(menu, 0).Y < 0, "Long list scrolls into view in light mode");
        menu.ReleaseAt(At(menu, 44), false);
        Check(results.Last() == 54 && Open() == null, "Scrolled release resolves the visible row");
        PressMenu.Toggle(longList);
        root.Children.Remove(longList);
        await Task.Delay(180);
        Check(Open() == null && layer.GetAdorners(root)?.OfType<PressMenu>().Any() != true, "Unloading a trigger releases the adorner");
        Console.WriteLine($"MioStudio menus: {passed} passed");
    }
}
