using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MioStudio.UI;

internal sealed partial class PressMenu
{
    // Panels share the menu's adorner, dismissal and animations. Their controls
    // own mouse capture, scrolling and keyboard input, unlike command rows.
    internal FrameworkElement? Panel { get; }

    internal static void AttachPanel(Button anchor, Func<Action, FrameworkElement> factory, FrameworkElement? beside = null) =>
        Attach(anchor, new Trigger(null, null, factory, beside));

    void AddPanel(FrameworkElement content)
    {
        // The adorner lives outside the scaled workspace. Match the trigger's
        // effective scale in owner coordinates, without applying DPI twice.
        var scale = anchor.ActualWidth > 0 ? origin.Width / anchor.ActualWidth : 1;
        if (scale > 0 && scale != 1) card.LayoutTransform = new ScaleTransform(scale, scale);
        card.Children.Add(content);
        // Cycle Tab locally but keep the window's focus scope. Otherwise
        // ButtonBase restores editor focus on mouse release before Click.
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(card, KeyboardNavigationMode.Cycle);
        content.PreviewKeyDown += PanelKeyDown;
        owner.GotKeyboardFocus += PanelFocusChanged;
    }

    void FocusPanel()
    {
        if (Panel == null || IsKeyboardFocusWithin) return;
        if (!Panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
        {
            Panel.Focusable = true;
            Panel.Focus();
        }
    }

    void PanelKeyDown(object sender, KeyEventArgs e)
    {
        // Content registers first and can consume Escape to cancel an inline edit.
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    void PanelFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!IsKeyboardFocusWithin && e.NewFocus != owner) Close();
    }

    void DetachPanel()
    {
        if (Panel == null) return;
        owner.GotKeyboardFocus -= PanelFocusChanged;
        Panel.PreviewKeyDown -= PanelKeyDown;
        if (IsKeyboardFocusWithin && owner.IsActive && anchor.IsLoaded) anchor.Focus();
    }
}
