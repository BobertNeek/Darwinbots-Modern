using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class CultureWorkbenchRenderedTests
{
    [Theory]
    [InlineData(1080, 720, DesktopUiTheme.Dark)]
    [InlineData(1280, 820, DesktopUiTheme.Light)]
    public async Task ConfigureAndLaunchWithoutHorizontalPanOrHuntingForTheAction(int width, int height, DesktopUiTheme theme)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var previous = DesktopUiPreferences.Theme;
            DesktopUiPreferences.ApplyTheme(theme);
            var window = new SetupWindow(new AuditStorageService()) { WindowState = WindowState.Normal, Width = width, Height = height };
            var launches = new List<WorldSetupOptions>();
            window.WorldCreated += launches.Add;
            try
            {
                window.Show();
                window.UpdateLayout();
                var roster = window.FindControl<ScrollViewer>("SpeciesRosterScroll")!;
                var first = window.Species[0];
                var expander = Assert.Single(window.GetVisualDescendants().OfType<Expander>(), control => control.DataContext == first);
                var remove = Assert.Single(window.GetVisualDescendants().OfType<Button>(), control => control.Tag == first && Equals(control.Content, "×"));
                AssertOnScreen(expander, window);
                AssertOnScreen(remove, window);
                Assert.InRange(roster.Extent.Width, 0, roster.Viewport.Width + 1);
                var create = window.FindControl<Button>("CreateWorldButton")!;
                var action = CenterIn(create, window);
                var settingsPanel = window.FindControl<Border>("WorldSettingsPanel")!;
                var settings = Assert.Single(settingsPanel.GetVisualDescendants().OfType<ScrollViewer>(),
                    node => ReferenceEquals(node.Parent, settingsPanel));
                var expected = Color.Parse(theme == DesktopUiTheme.Dark ? "#0A272A" : "#FBF9F2");
                Assert.Equal(expected, Assert.IsAssignableFrom<ISolidColorBrush>(settingsPanel.Background).Color);
                var selected = window.FindControl<RadioButton>("EvolutionMode")!;
                Assert.True(selected.IsChecked);
                var plate = Assert.Single(selected.GetVisualDescendants().OfType<Border>(), node => node.Name == "Plate");
                Assert.Equal(Color.Parse(theme == DesktopUiTheme.Dark ? "#364D4A" : "#E2EEDE"),
                    Assert.IsAssignableFrom<ISolidColorBrush>(plate.Background).Color);
                var firstRun = window.FindControl<Border>("OnboardingPanel")!;
                if (firstRun.IsVisible) ClickVisible(window, window.FindControl<Button>("OnboardingGotItButton")!);
                window.UpdateLayout();

                if (Environment.GetEnvironmentVariable("DARWINBOTS_MENU_EVIDENCE") is { Length: > 0 } dir)
                {
                    Directory.CreateDirectory(dir);
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(dir, $"culture-workbench-{width}-{theme.ToString().ToLowerInvariant()}.png"), new PngBitmapEncoderOptions());
                }
                settings.ScrollToEnd();
                expander.IsExpanded = true;
                roster.ScrollToEnd();
                window.UpdateLayout();
                Assert.True(settings.Offset.Y > 0);
                Assert.True(roster.Offset.Y > 0);
                Assert.Equal(action, CenterIn(create, window));
                ClickVisible(window, create);
                var request = Assert.Single(launches);
                Assert.Equal(first.Name, request.Species[0].Name);

            }
            finally { if (window.IsVisible) window.Close(); DesktopUiPreferences.ApplyTheme(previous); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task InvalidLaunchExplainsItselfAndLetsTheUserCorrectTheRoster()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = new SetupWindow(new AuditStorageService()) { WindowState = WindowState.Normal, Width = 1080, Height = 720 };
            var launches = new List<WorldSetupOptions>();
            window.WorldCreated += launches.Add;
            try
            {
                window.Show();
                window.UpdateLayout();
                if (window.FindControl<Border>("OnboardingPanel")!.IsVisible)
                    ClickVisible(window, window.FindControl<Button>("OnboardingGotItButton")!);
                window.Species.Clear();
                var create = window.FindControl<Button>("CreateWorldButton")!;
                ClickVisible(window, create);
                Assert.Empty(launches);
                var feedback = window.FindControl<TextBlock>("SetupStatus")!;
                Assert.Equal("Add at least one species.", feedback.Text);
                AssertOnScreen(feedback, window);

                ClickVisible(window, window.FindControl<RadioButton>("ZerobotMode")!);
                ClickVisible(window, create);
                Assert.Equal(StartingMode.Zerobots, Assert.Single(launches).StartingMode);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EditingALiveRosterOffersApplyNotAnAccidentalNewWorld()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var options = new WorldSetupOptions
            {
                Species = [new SpeciesImport("Control", "start\nstop", false, 0xff006633, 2, 1000, 0, false, 0f)],
            };
            var window = new SetupWindow(new AuditStorageService(), speciesEditor: options)
                { WindowState = WindowState.Normal, Width = 1080, Height = 720 };
            try
            {
                window.Show();
                window.UpdateLayout();
                Assert.False(window.FindControl<Button>("CreateWorldButton")!.IsEffectivelyVisible);
                window.Species[0].InitialCount = 7;
                var apply = window.FindControl<Button>("SpeciesApplyButton")!;
                Assert.True(apply.Focus());
                window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                Dispatcher.UIThread.RunJobs();
                Assert.False(window.IsVisible);
                Assert.False(window.StartNewRequested);
                Assert.Equal(7, Assert.Single(window.EditedOptions!.Species).InitialCount);
            }
            finally { if (window.IsVisible) window.Close(); }
        }, CancellationToken.None);
    }

    private static Point CenterIn(Control control, Window window)
    {
        AssertOnScreen(control, window);
        return control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
    }

    private static void AssertOnScreen(Control control, Window window)
    {
        Assert.True(control.IsEffectivelyVisible);
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
        var edge = control.TranslatePoint(default, window)!.Value;
        Assert.InRange(edge.X, 0, window.Bounds.Width - control.Bounds.Width + 1);
        Assert.InRange(edge.Y, 0, window.Bounds.Height - control.Bounds.Height + 1);
    }

    private static void ClickVisible(Window window, Control target)
    {
        // A headless layout pass alone doesn't refresh the compositor's hit tree.
        // Don't BringIntoView: the point of this journey is that the action already is visible.
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var point = CenterIn(target, window);
        var hit = window.InputHitTest(point) as Visual;
        Assert.True(hit == target || hit?.GetVisualAncestors().Contains(target) == true,
            $"Input at {point} did not hit {target.Name}; it hit {hit?.GetType().Name}.");

        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
