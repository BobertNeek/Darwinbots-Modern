using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private const double CompactRuntimeWidth = 860;

    private void ScrollCompactLabTools(object? sender, PointerWheelEventArgs e)
    {
        // On a narrow shelf an ordinary mouse wheel can browse the remaining
        // tools. Preserve native horizontal and modifier-assisted gestures.
        if (ClientSize.Width >= CompactRuntimeWidth || e.KeyModifiers != KeyModifiers.None
            || e.Delta.X != 0 || e.Delta.Y == 0) return;
        var current = LegacyToolbarScroller.Offset;
        var maximum = Math.Max(0, LegacyToolbarScroller.Extent.Width - LegacyToolbarScroller.Viewport.Width);
        var stride = Math.Max(64, Math.Max(ResetButton.Bounds.Width, SunButton.Bounds.Width) + LegacyToolbar.Spacing);
        var next = Math.Clamp(current.X - e.Delta.Y * stride, 0, maximum);
        if (next == current.X) return;
        LegacyToolbarScroller.Offset = new Vector(next, current.Y);
        e.Handled = true;
    }

    private void JumpLabTools_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Control first } ||
            first.TranslatePoint(default, LegacyToolbar) is not { } anchor) return;

        // A jump is navigation, never a click on the underlying action.
        // Focus lets keyboard users continue through the requested group immediately.
        first.Focus();
        var maximum = Math.Max(0, LegacyToolbarScroller.Extent.Width - LegacyToolbarScroller.Viewport.Width);
        LegacyToolbarScroller.Offset = new Vector(Math.Clamp(anchor.X, 0, maximum), 0);
    }
}
