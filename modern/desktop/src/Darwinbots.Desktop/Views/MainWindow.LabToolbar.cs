using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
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
