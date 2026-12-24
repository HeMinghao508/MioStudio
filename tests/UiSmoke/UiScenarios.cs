using System.Reflection;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios(StudioWindow window, string folder)
{
    public async Task ExecuteAsync(string[] args, RecordingHome? home)
    {
        if (home != null)
        {
            await home.Verify(window, Save, CheckThat);
            return;
        }
        await Save("Home");
        if (args.Contains("--feedback")) await CheckFeedbackAsync(editor: false);
        if (args.Contains("--webcam-media")) await CheckWebcamPreflightAsync();

        await window.OpenAsync(TourFixture.FileName);
        window.WindowState = WindowState.Normal;
        window.Width = 1470;
        window.Height = 936;

        // Ordered by the original command priority, regardless of argument order.
        if (args.Contains("--speech")) await CheckSpeechModelsAsync(args);
        else if (args.Contains("--feedback")) await CheckFeedbackAsync(editor: true);
        else if (args.Contains("--zoom-demo")) await ExportZoomDemoAsync();
        else if (args.Contains("--recording-start")) await CheckRecordingStartAsync();
        else if (args.Contains("--modules")) await CheckModulesAsync();
        else if (args.Contains("--key-display")) await CheckKeyDisplayAsync(args.Contains("--sample"));
        else if (args.Contains("--sliders")) await CheckSlidersAsync();
        else if (args.Contains("--speech-cut")) await CheckSpeechCutAsync(args);
        else if (args.Contains("--presets")) await CheckPresetsAsync();
        else if (args.Contains("--webcam-media")) await CheckWebcamMediaAsync();
        else if (args.Contains("--voice")) await CheckVoiceMixerAsync();
        else if (args.Contains("--cards")) await CheckCaptionCardsAsync(args.Contains("--sample"));
        else if (args.Contains("--marks")) await CheckMarkStylesAsync();
        else if (args.Contains("--edits"))
        {
            await CheckShortcutsAndPreviewMenuAsync();
            await CheckLayersAndCropAsync();
        }
        else if (args.Contains("--lighting")) await CheckLightingAndInspectorAsync();
        else await CheckEditorTourAsync(args.Contains("--avoidance"), args.Contains("--export"));
    }

    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

    void Run(string method, params object[] values) =>
        typeof(StudioWindow).GetMethod(method, Flags)!.Invoke(window, values);

    T Value<T>(string field) => typeof(StudioWindow).GetField(field, Flags) is { } f
        ? (T)f.GetValue(window)! : (T)typeof(StudioWindow).GetProperty(field, Flags)!.GetValue(window)!;
    Project Project() => Value<History>("history").Current;

    static void CheckThat(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var node in Tree(child)) yield return node;
    }

    static string Name(DependencyObject item) => System.Windows.Automation.AutomationProperties.GetName(item);
    static IEnumerable<Button> Buttons(DependencyObject root) => Tree(root).OfType<Button>();
    static void Hit(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Press(FrameworkElement owner, Key key) =>
        owner.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(owner),
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    Window Dialog(string method, params object?[] values)
    {
        var popup = (Window)typeof(StudioWindow).GetMethod(method, Flags)!.Invoke(window, values)!;
        popup.ShowActivated = false;
        popup.Opacity = 0;
        popup.Show();
        popup.UpdateLayout();
        return popup;
    }

    FrameworkElement? CurrentMenuPanel()
    {
        var root = (FrameworkElement)window.Content;
        return AdornerLayer.GetAdornerLayer(root)?.GetAdorners(root)?.OfType<PressMenu>()
            .SingleOrDefault(menu => menu.IsHitTestVisible)?.Panel;
    }

    FrameworkElement PresetPanel()
    {
        window.UpdateLayout();
        var windows = Application.Current.Windows.Count;
        var trigger = Buttons(Value<Grid>("toolbar")).Single(b => Name(b) is "预设" or "Presets");
        trigger.Focus();
        Hit(trigger);
        window.UpdateLayout();
        if (CurrentMenuPanel() is not { IsVisible: true } panel || Application.Current.Windows.Count != windows)
            throw new Exception("Expected the preset panel inside the editor without a second window");
        return panel;
    }

    static Button PresetControl(FrameworkElement panel, string label) =>
        Buttons(panel).Single(b => Equals(b.Content, label) || Name(b) == label);

    static void ClickPanelButton(FrameworkElement panel, Button button)
    {
        panel.UpdateLayout();
        button.BringIntoView();
        panel.UpdateLayout();
        var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), panel);
        if (!button.IsVisible || !button.IsEnabled || panel.InputHitTest(center) is not DependencyObject target ||
            !(target == button || button.IsAncestorOf(target)))
            throw new Exception($"Unreachable panel control {button.Content as string ?? Name(button)} at {center}");
        // WPF ButtonBase releases capture before raising Click. In a nested
        // focus scope this can restore toolbar focus and dismiss the panel.
        if (!button.Focus() || !button.CaptureMouse())
            throw new Exception($"Cannot focus and capture {Name(button)}");
        button.ReleaseMouseCapture();
        if (!panel.IsHitTestVisible || !button.IsKeyboardFocused)
            throw new Exception($"Panel dismissed before Click on {button.Content as string ?? Name(button)}");
        Hit(button);
    }

    void ApplyPreset(string title)
    {
        var panel = PresetPanel();
        ClickPanelButton(panel, Buttons(panel).Single(b => Name(b) == title));
        if (CurrentMenuPanel() != null) throw new Exception("Applying a preset did not close the list");
    }

    string CurrentTab() => Value<object>("tab").ToString()!;
    void Tab(string key) =>
        Run("OpenTab", Enum.Parse(typeof(StudioWindow).GetNestedType("Tab", BindingFlags.NonPublic)!, key));

    void Toggle(string name) => Hit(Buttons(Value<ContentControl>("inspector")).Single(b => Name(b) == name));

    async Task WaitForPreview()
    {
        var screen = Value<Image>("screen");
        var deadline = Environment.TickCount64 + 10_000;
        while (screen.Source == null || screen.ActualWidth == 0 || screen.ActualHeight == 0)
        {
            if (Environment.TickCount64 >= deadline)
                throw new TimeoutException("No preview frame for the editor layout check");
            await Task.Delay(20);
        }
    }

    Task Save(string name, FrameworkElement? element = null) => CaptureAsync(name, element, 240);

    async Task CaptureAsync(string name, FrameworkElement? element, int settleMs)
    {
        if (settleMs > 0) await Task.Delay(settleMs);
        var owner = element as Window ?? window;
        if (element is Window) element = null;
        owner.UpdateLayout();
        // RenderTargetBitmap blocks the dispatcher that must unlock WriteableBitmap.
        // Wait asynchronously and render on the same dispatcher turn as the idle check.
        var deadline = Environment.TickCount64 + 10_000;
        while (owner == window && Value<Preview?>("preview") is { IsRendering: true })
        {
            if (Environment.TickCount64 >= deadline)
                throw new TimeoutException($"Preview did not settle before capturing {name}");
            await Task.Delay(10);
        }
        var view=(FrameworkElement)owner.Content;
        int w=(int)view.ActualWidth, h=(int)view.ActualHeight;
        RenderTargetBitmap bmp=new(w,h,96,96,PixelFormats.Pbgra32);
        bmp.Render(view);
        if (AdornerLayer.GetAdornerLayer(view)?.GetAdorners(view) is { } menus)
            foreach (var menu in menus.OfType<PressMenu>().Where(m => m.IsHitTestVisible)) bmp.Render(menu);
        var encoder=new PngBitmapEncoder();
        BitmapSource picture = bmp;
        if (element != null)
        {
            var area = element.TransformToVisual(view).TransformBounds(new Rect(element.RenderSize));
            area.Intersect(new Rect(0, 0, w, h));
            picture = new CroppedBitmap(bmp, new Int32Rect((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height));
        }
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var output=File.Create(Path.Combine(folder,name+".png"));
        encoder.Save(output);
        Console.WriteLine($"{name} {picture.PixelWidth}x{picture.PixelHeight}");
    }
}
