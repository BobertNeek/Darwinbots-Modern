using Avalonia.Interactivity;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    internal void PreviewFreshWorldLook()
    {
        FreshLookPlate.IsVisible = true;
        FreshLookToggle.IsChecked = true;
        ApplyFreshWorldLook();
    }

    private void FreshLook_Click(object? sender, RoutedEventArgs e) => ApplyFreshWorldLook();

    private void ApplyFreshWorldLook()
    {
        if (!FreshLookPlate.IsVisible) return;
        var classic = FreshLookToggle.IsChecked != true;
        // Only the renderer is previewed. Keep _nativeOldColors, the founder
        // appearance staging, and the world's settings/save recipe untouched.
        Viewport.NativeOldColors = classic;
        Viewport.OldColors = classic;
        FreshLookToggle.Content = classic ? "Look: Classic" : "Look: Remaster";
    }

    private void ClearFreshWorldLook()
    {
        if (!FreshLookPlate.IsVisible) return;
        Viewport.NativeOldColors = _nativeOldColors;
        Viewport.OldColors = _globalSettings.Main.OldColors == true;
        if (FreshLookToggle.IsFocused) Viewport.Focus();
        FreshLookPlate.IsVisible = false;
    }
}
