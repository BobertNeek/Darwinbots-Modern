using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Controls;
using Xunit;

namespace Darwinbots.Desktop.Tests;

internal static class RenderedSliderInput
{
    public static Button Readout(SettingSlider slider) =>
        Assert.Single(slider.GetVisualDescendants().OfType<Button>(),
            button => button.Name == "SettingReadout" && button.IsEffectivelyVisible);

    public static TextBox OpenExact(Window window, SettingSlider slider)
    {
        Reveal(window, slider);
        Assert.True(slider.Focus());
        Press(window, Key.Enter, PhysicalKey.Enter);
        var entry = Assert.Single(slider.GetVisualDescendants().OfType<TextBox>(), x => x.IsEffectivelyVisible);
        Assert.Same(entry, window.FocusManager.GetFocusedElement());
        return entry;
    }

    public static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        if (window.IsVisible) window.KeyRelease(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    // A pressed Fluent button animates its visual scale about the center. For
    // assertions about layout, transform the child bounds via its parent instead.
    public static Point LayoutOrigin(Window window, Control control) =>
        control.GetVisualParent()!.TranslatePoint(control.Bounds.TopLeft, window)!.Value;

    public static void Reveal(Window window, Control control)
    {
        window.UpdateLayout();
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.True(control.IsEffectivelyVisible);
    }

    public static void ShowLabDetails(Window window)
    {
        if (window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("LabDetailsToggle") is
            { IsEffectivelyVisible: true, IsChecked: not true } toggle)
            Click(window, toggle);
    }

    public static void Click(Window window, Control target)
    {
        Reveal(window, target);
        var position = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(position));
        Assert.True(ReferenceEquals(target, hit) || target.IsVisualAncestorOf(hit),
            $"{target.Name} isn't the pointer target: {hit} at {position}.");
        window.MouseDown(position, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(position, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
