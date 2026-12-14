using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core.LegacyMenus;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Views;
using Avalonia.Automation;
using Avalonia.Interactivity;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LabCommandFinderTests
{
    [Fact]
    public async Task ShortcutOpensRealIndexAndEnterRunsOnlyTheSelectedCommand()
    {
        await DesktopTestApplication.Session.Dispatch(async () =>
        {
            var commands = new List<LegacyCommandId>();
            var menu = new LegacyMenuBar();
            menu.CommandInvoked += (_, e) => commands.Add(e.Command);
            menu.RefreshStates(id => id == LegacyCommandId.RobotKill
                ? new LegacyCommandState(false, false, "Select a robot first.") : LegacyCommandState.Available);
            var owner = new Window { Width = 720, Height = 240, Content = new StackPanel { Children = { menu } } };
            try
            {
                owner.Show();
                owner.UpdateLayout();
                Assert.False(menu.FindControl<TextBlock>("FinderCaption")!.IsVisible);
                Assert.True(menu.FindControl<Button>("FindCommand")!.IsVisible);
                var finder = Open(owner);
                var query = finder.FindControl<TextBox>("Query")!;
                var results = finder.FindControl<ListBox>("Results")!;
                var open = finder.FindControl<Button>("OpenCommand")!;
                SetQuery("E-Grid");
                Assert.Empty(results.Items);
                SetQuery("kill robot");
                Assert.Contains("Select a robot first.", Assert.IsType<LabCommandEntry>(results.SelectedItem).Detail);
                Assert.False(open.IsEnabled);
                Press(finder, Key.Enter, PhysicalKey.Enter);
                Assert.True(finder.IsVisible);
                SetQuery("objects shapes new");
                var pick = Assert.Single(results.Items.Cast<LabCommandEntry>());
                Assert.Equal(LegacyCommandId.ObjectsNewShape, pick.Id);
                Assert.Equal("Objects  ›  Shapes", pick.Path);
                SetQuery("f3");
                Assert.Equal(2, results.ItemCount);
                Press(finder, Key.Down, PhysicalKey.ArrowDown);
                Assert.Equal(LegacyCommandId.FileSaveWithoutMutations, Assert.IsType<LabCommandEntry>(results.SelectedItem).Id);
                foreach (var spelling in new[] { "spiral", "sprial" })
                {
                    SetQuery(spelling);
                    Assert.Equal("Spiral", Assert.Single(results.Items.Cast<LabCommandEntry>()).Title);
                }
                SetQuery("maze");
                Capture(finder, "lab-command-index.png");
                SetQuery("objects shapes new");
                Press(finder, Key.Enter, PhysicalKey.Enter);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.Equal([LegacyCommandId.ObjectsNewShape], commands);
                finder = Open(owner);
                Press(finder, Key.Escape, PhysicalKey.Escape);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Assert.Empty(owner.OwnedWindows);
                Assert.Single(commands);

                void SetQuery(string value)
                {
                    query.Text = value;
                    Dispatcher.UIThread.RunJobs();
                }
            }
            finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(DesktopUiTheme.Light, "#FBF9F2", "#69716D")]
    [InlineData(DesktopUiTheme.Dark, "#102D30", "#B4D0C6")]
    public async Task FinderUsesTheActiveSurfaceAndInkPalette(DesktopUiTheme theme, string surface, string ink)
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var previous = DesktopUiPreferences.Theme;
            DesktopUiPreferences.ApplyTheme(theme);
            var window = new LabCommandFinder([
                new(LegacyCommandId.FileLoadSimulation, "Load Simulation", "File", "F2", true, false, null),
                new(LegacyCommandId.RobotKill, "Kill Robot", "Robot", "Ctrl+K", false, false, "Select a robot first."),
            ]);
            try
            {
                window.Show();
                Assert.Equal(Color.Parse(surface), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
                Assert.Equal(Color.Parse(ink), Assert.IsAssignableFrom<ISolidColorBrush>(window.FindControl<TextBlock>("ResultsLabel")!.Foreground).Color);
                Capture(window, $"lab-command-{theme.ToString().ToLowerInvariant()}.png");
            }
            finally { window.Close(); DesktopUiPreferences.ApplyTheme(previous); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task StartupCultureCardsKeepDefaultAndLaunchTheChosenCultureFromKeyboard()
    {
        await DesktopTestApplication.Session.Dispatch(() =>
        {
            var window = new SetupWindow(new AuditStorageService())
            {
                WindowState = WindowState.Normal, Width = 1280, Height = 820,
            };
            WorldSetupOptions? launched = null;
            window.WorldCreated += setup => launched = setup;
            try
            {
                window.Show();
                if (window.FindControl<Border>("OnboardingPanel")!.IsVisible)
                    window.FindControl<Button>("OnboardingGotItButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var starters = window.FindControl<RadioButton>("EvolutionMode")!;
                var mixed = window.FindControl<RadioButton>("ZerobotVegetableMode")!;
                Assert.True(starters.IsChecked);
                Assert.Equal("Zerobots + vegetables", AutomationProperties.GetName(mixed));
                Assert.True(mixed.Focus());
                Press(window, Key.Space, PhysicalKey.Space);
                Assert.True(mixed.IsChecked);
                Assert.False(starters.IsChecked);
                Capture(window, "lab-world-setup.png");
                window.FindControl<Button>("CreateWorldButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(StartingMode.ZerobotsAndVegetables, launched?.StartingMode);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static LabCommandFinder Open(Window owner)
    {
        var mods = RawInputModifiers.Control | RawInputModifiers.Shift;
        owner.KeyPress(Key.P, mods, PhysicalKey.P, null);
        owner.KeyRelease(Key.P, mods, PhysicalKey.P, null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(owner.OwnedWindows.OfType<LabCommandFinder>());
        Assert.True(dialog.FindControl<TextBox>("Query")!.IsFocused);
        return dialog;
    }

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        if (window.IsVisible) window.KeyRelease(key, RawInputModifiers.None, physical, null);
    }

    private static void Capture(Window window, string name)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        if (Environment.GetEnvironmentVariable("DARWINBOTS_MENU_EVIDENCE") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            frame.Save(Path.Combine(dir, name));
        }
    }
}
