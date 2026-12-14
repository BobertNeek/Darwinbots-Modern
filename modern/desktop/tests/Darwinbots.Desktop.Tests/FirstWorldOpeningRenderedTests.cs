using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.ViewModels;
using Darwinbots.Desktop.Views;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class FirstWorldOpeningRenderedTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstWorldIsReachableFromTheInitialScreenWithoutDismissingAnything(bool keyboard)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-opening-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AvaloniaDesktopStorageService(profile.FullName);
                Assert.True(storage.IsFirstRun);
                var theme = DesktopUiPreferences.Theme;
                DesktopUiPreferences.ApplyTheme(keyboard ? DesktopUiTheme.Dark : DesktopUiTheme.Light);
                Window? main = null;
                var setup = StartPlayer(storage, next => main = next);
                var modality = keyboard ? "keyboard-dark" : "pointer-light";
                try
                {
                    ShowCompact(setup);
                    Capture(setup, $"first-start-{modality}.png");
                    var action = setup.DiveButton;
                    AssertHit(setup, action);
                    Assert.Equal("Dive in", AutomationProperties.GetName(action));
                    if (keyboard)
                    {
                        Assert.Same(action, setup.FocusManager?.GetFocusedElement());
                        Press(setup, Key.Enter, PhysicalKey.Enter);
                    }
                    else Click(setup, action);
                    var world = Assert.IsType<MainWindow>(main);
                    SetCompactSize(world);
                    var model = Assert.IsType<MainWindowViewModel>(world.DataContext);
                    await Until(() => world.Hud.PlayLabel.Text == "Pause" && model.Tick > 0);
                    Assert.True(model.Population > 0);
                    Assert.NotNull(model.NativeCycle);
                    Assert.NotNull(storage.FindLastStart());
                    Assert.True(world.Hud.Guide.IsEffectivelyVisible);
                    Assert.False(world.HistoricMenuBar.IsEffectivelyVisible);
                    var initialTick = model.Tick;
                    await Until(() => model.Tick > initialTick);
                    var tickBeforePause = model.Tick;
                    var tickInFlight = typeof(MainWindow).GetField("_tickInFlight", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var timer = Assert.IsType<DispatcherTimer>(typeof(MainWindow)
                        .GetField("_runTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(world));
                    var session = Assert.IsType<SimulationSession>(typeof(MainWindow)
                        .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(world));
                    bool BatchInFlight() => Assert.IsType<bool>(tickInFlight.GetValue(world));
                    var pauseEvents = new List<(string Status, ulong Tick, bool BatchInFlight)>();
                    model.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(MainWindowViewModel.Status))
                            pauseEvents.Add((model.Status, model.Tick, BatchInFlight()));
                    };

                    Click(world, world.Hud.PlayPause);
                    Assert.False(timer.IsEnabled);
                    if (BatchInFlight())
                        Assert.Equal("PAUSING…", model.Status);
                    Assert.Contains(model.Status, new[] { "PAUSING…", "PAUSED" });
                    await Until(() => model.Status == "PAUSED" && !BatchInFlight()
                        && model.Tick == session.LatestSnapshot.Tick);
                    Assert.False(timer.IsEnabled);
                    var settled = Assert.Single(pauseEvents.Where(e => e.Status == "PAUSED"));
                    Assert.False(settled.BatchInFlight);
                    Assert.Equal(model.Tick, settled.Tick);
                    if (pauseEvents.Any(e => e.Status == "PAUSING…" && e.BatchInFlight))
                        Assert.True(settled.Tick > tickBeforePause, "The admitted playback batch must publish its final frame before PAUSED.");
                    Capture(world, $"first-world-{modality}.png");

                    Assert.True(storage.IsFirstRun);
                    var relaunch = StartPlayer(storage, _ => { });
                    try
                    {
                        ShowCompact(relaunch);
                        Click(relaunch, relaunch.CustomButton);
                        var custom = Assert.Single(relaunch.OwnedWindows.OfType<SetupWindow>());
                        Assert.False(Named<Border>(custom, "OnboardingPanel").IsEffectivelyVisible);
                        Assert.Equal("Launch pond", Named<Button>(custom, "CreateWorldButton").Content);
                        Click(custom, Named<RadioButton>(custom, "CompactWorld"));
                        Assert.True(Named<TextBox>(custom, "Seed").IsEffectivelyVisible);
                        Capture(custom, $"returned-world-settings-{modality}.png");
                        custom.Close();
                    }
                    finally { relaunch.Close(); }
                }
                finally
                {
                    if (setup.IsVisible) setup.Close();
                    CloseGame(main);
                    DesktopUiPreferences.ApplyTheme(theme);
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public async Task ColdSetupTipMatchesItsActualKeyboardRoutes(double scale)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-cold-tip-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AvaloniaDesktopStorageService(profile.FullName);
                var theme = DesktopUiPreferences.Theme;
                DesktopUiPreferences.ApplyTheme(scale == 1 ? DesktopUiTheme.Light : DesktopUiTheme.Dark);
                Window? main = null;
                var setup = Assert.IsType<SetupWindow>(Start(storage, next => main = next));
                try
                {
                    ShowCompact(setup);
                    setup.SetRenderScaling(scale);
                    Present(setup);
                    Assert.True(storage.IsFirstRun);
                    Assert.Null(storage.FindLastStart());
                    var tip = Named<Border>(setup, "OnboardingPanel");
                    Assert.True(tip.IsEffectivelyVisible);
                    var hint = Assert.Single(tip.GetVisualDescendants().OfType<TextBlock>(), text =>
                        text.Text?.StartsWith("Make a world:", StringComparison.Ordinal) == true);
                    Assert.Contains("green globe or Ctrl+Enter", hint.Text, StringComparison.Ordinal);
                    Assert.Contains("Tab: labels.", hint.Text, StringComparison.Ordinal);
                    Assert.Contains("Alt+S: label settings.", hint.Text, StringComparison.Ordinal);
                    var roster = Named<ScrollViewer>(setup, "SpeciesRosterScroll");
                    var position = hint.TranslatePoint(default, roster)!.Value;
                    Assert.True(hint.IsEffectivelyVisible && position.X >= 0 && position.Y >= 0
                        && position.X + hint.Bounds.Width <= roster.Bounds.Width
                        && position.Y + hint.Bounds.Height <= roster.Bounds.Height);
                    Assert.InRange(hint.TextLayout.TextLines.Count, 1, 2);
                    Assert.True(hint.TextLayout.Height <= hint.Bounds.Height + 1);
                    using (var frame = Assert.IsAssignableFrom<Bitmap>(setup.CaptureRenderedFrame()))
                        Assert.Equal(new PixelSize((int)(720 * scale), (int)(520 * scale)), frame.PixelSize);
                    var hide = Named<Button>(setup, "OnboardingGotItButton");
                    Assert.Equal("Hide first-world tip", AutomationProperties.GetName(hide));
                    AssertHit(setup, hide);
                    var create = Named<Button>(setup, "CreateWorldButton");
                    Assert.Equal("Make a world", AutomationProperties.GetName(create));
                    Capture(setup, $"cold-setup-shortcuts-{(int)(100 * scale)}.png");

                    // Real Tab input returns to the icon and reveals its visible caption.
                    if (ReferenceEquals(setup.FocusManager?.GetFocusedElement(), create))
                        Press(setup, Key.Tab, PhysicalKey.Tab);
                    TabTo(setup, create);
                    await Until(() => ToolTip.GetIsOpen(create)
                        && ToolTip.GetTip(create) is ToolTip hintPopup
                        && hintPopup.IsAttachedToVisualTree()
                        && hintPopup.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                            text.IsEffectivelyVisible && text.Text == "Make a world"));

                    Press(setup, Key.S, PhysicalKey.S, RawInputModifiers.Alt);
                    var labels = await Until<Window>(() => setup.OwnedWindows.SingleOrDefault(window =>
                        window.IsVisible && window.Title == "Interface settings"));
                    labels.SetRenderScaling(scale);
                    Present(labels);
                    var preference = Assert.Single(labels.GetVisualDescendants().OfType<CheckBox>(), button =>
                        button.Name == "AlwaysShowButtonLabels");
                    Assert.True(preference.IsEffectivelyVisible);
                    Assert.Equal("Always show button labels", AutomationProperties.GetName(preference));
                    Assert.False(preference.IsChecked == true);
                    Press(labels, Key.Escape, PhysicalKey.Escape);
                    await Until(() => !labels.IsVisible && setup.IsVisible);
                    Assert.False(File.Exists(Path.Combine(profile.FullName, "ui-button-labels.txt")));
                    Assert.Null(main);
                    Assert.True(tip.IsEffectivelyVisible);
                    // From a focused text box, ordinary Enter cannot activate Create.
                    // Exercise the proven Setup-wide route, not the focused button.
                    var name = roster.GetVisualDescendants().OfType<TextBox>().First(input =>
                        input.IsEffectivelyVisible && AutomationProperties.GetName(input) == "Species name");
                    TabTo(setup, name);
                    Press(setup, Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
                    var world = await Until<MainWindow>(() => main as MainWindow);
                    await Until(() => Ready(world, "WORLD READY", 43));
                    Assert.NotNull(storage.FindLastStart());
                    Assert.True(storage.IsFirstRun); // No mandatory or accidental tip dismissal.
                }
                finally
                {
                    foreach (var child in setup.OwnedWindows.ToArray()) child.Close();
                    if (setup.IsVisible) setup.Close();
                    CloseGame(main);
                    DesktopUiPreferences.ApplyTheme(theme);
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static void TabTo(Window window, Control target)
    {
        for (var step = 0; step < 100 && !ReferenceEquals(target, window.FocusManager?.GetFocusedElement()); step++)
            Press(window, Key.Tab, PhysicalKey.Tab);
        Assert.Same(target, window.FocusManager?.GetFocusedElement());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFirstScreenKeepsTheRealOpenAndAutosaveRecoveryRoutes(bool recover)
    {
        var profile = Directory.CreateTempSubdirectory("darwinbots-opening-files-");
        try
        {
            await DesktopTestApplication.Session.Dispatch(async () =>
            {
                var storage = new AvaloniaDesktopStorageService(profile.FullName);
                using var engine = new NativeEngineClient(new WorldSetupOptions { Backend = "Cpu", Seed = 63 });
                engine.ImportDna("start stop", [350, 540]);
                engine.Tick(3);
                var openedCycle = engine.Snapshot().NativeCycle;
                Assert.NotNull(openedCycle);
                var original = engine.Save();
                var path = Path.Combine(profile.FullName, "A saved world.db3s");
                await File.WriteAllBytesAsync(path, original);
                await storage.SaveAutosaveAsync(original);
                var retained = Assert.IsType<string>(storage.FindLatestAutosave());
                Window? main = null;
                var setup = Assert.IsType<SetupWindow>(Start(storage, next => main = next));
                try
                {
                    ShowCompact(setup);
                    var file = Named<MenuItem>(setup, "FileMenu");
                    AssertHit(setup, file);
                    if (recover)
                    {
                        Click(setup, file);
                        await Until(() => file.IsSubMenuOpen);
                        var restore = Named<MenuItem>(setup, "RecoverMenuItem");
                        Assert.True(restore.IsEffectivelyVisible && restore.IsEnabled);
                        Assert.True(restore.Focus());
                        Press(setup, Key.Enter, PhysicalKey.Enter);
                    }
                    else
                    {
                        PickFile(setup, path);
                        Press(setup, Key.O, PhysicalKey.O, RawInputModifiers.Control);
                    }
                    var world = await Until<MainWindow>(() => main as MainWindow);
                    await Until(() => Ready(world, recover ? "AUTOSAVE RECOVERED" : "LOADED", 1));
                    SetCompactSize(world);
                    Assert.Equal(original, await File.ReadAllBytesAsync(path));
                    Assert.Equal(original, await File.ReadAllBytesAsync(retained));
                    Capture(world, recover ? "first-world-recovered.png" : "first-world-opened.png");

                    if (!recover)
                    {
                        var model = Assert.IsType<MainWindowViewModel>(world.DataContext);
                        Assert.Equal(openedCycle, model.NativeCycle);
                        RenderedSliderInput.ShowLabDetails(world);
                        Click(world, Named<Button>(world, "StepButton"));
                        await Until(() => model.NativeCycle == openedCycle + 1);
                        Assert.Equal(1, model.Population);
                        Assert.Equal(original, await File.ReadAllBytesAsync(path));
                    }
                }
                finally
                {
                    if (setup.IsVisible) setup.Close();
                    CloseGame(main);
                }
            }, CancellationToken.None);
        }
        finally { profile.Delete(recursive: true); }
    }

    private static PondHomeWindow StartPlayer(AvaloniaDesktopStorageService storage, Action<Window> setMain) =>
        Assert.IsType<PondHomeWindow>(typeof(App).GetMethod("CreatePlayerWindow", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [Array.Empty<string>(), storage, setMain]));

    private static Window Start(AvaloniaDesktopStorageService storage, Action<Window> setMain) =>
        Assert.IsAssignableFrom<Window>(typeof(App).GetMethod("CreateStartupWindow", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [Array.Empty<string>(), storage, setMain]));

    private static void CloseGame(Window? main)
    {
        if (main is not MainWindow world) return;
        typeof(MainWindow).GetField("_skipLastExitCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(world, true);
        world.Close();
    }

    private static void PickFile(Window window, string path)
    {
        var files = new[] { StorageProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "get_Path" => new Uri(path),
            "get_Name" => Path.GetFileName(path),
            nameof(IStorageFile.OpenReadAsync) => Task.FromResult<Stream>(File.OpenRead(path)),
            _ => throw new NotSupportedException(method.Name),
        }) };
        var provider = StorageProxy.Create<IStorageProvider>((method, _) => method.Name switch
        {
            nameof(IStorageProvider.OpenFilePickerAsync) => Task.FromResult<IReadOnlyList<IStorageFile>>(files),
            _ => throw new NotSupportedException(method.Name),
        });
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, provider);
    }

    private static T Named<T>(Window window, string name) where T : Control => Assert.IsType<T>(window.FindControl<T>(name));

    private static bool Ready(MainWindow world, string status, int population) =>
        world.DataContext is MainWindowViewModel model && model.Status.StartsWith(status, StringComparison.Ordinal)
        && model.Population == population && model.NativeCycle is not null && Named<Button>(world, "RunButton").IsEnabled;

    private static void ShowCompact(Window window)
    {
        SetCompactSize(window);
        window.Show();
        Present(window);
    }

    private static void SetCompactSize(Window window)
    {
        window.WindowState = WindowState.Normal;
        window.Width = 720;
        window.Height = 520;
        Present(window);
    }

    private static void Present(Window window)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static Point AssertHit(Window window, Control target)
    {
        Present(window);
        Assert.True(target.IsEffectivelyVisible);
        var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(center));
        Assert.True(ReferenceEquals(target, hit) || target.IsVisualAncestorOf(hit), $"{target.Name} is obscured by {hit} at {center}.");
        return center;
    }

    private static void Click(Window window, Control target)
    {
        var position = AssertHit(window, target);
        window.MouseDown(position, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(position, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers keys = RawInputModifiers.None)
    {
        window.KeyPress(key, keys, physical, null);
        if (window.IsVisible) window.KeyRelease(key, keys, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("DARWINBOTS_GUI_AUDIT_DIR") is not { Length: > 0 } path) return;
        Directory.CreateDirectory(path);
        Present(window);
        using var frame = Assert.IsAssignableFrom<Bitmap>(window.CaptureRenderedFrame());
        frame.Save(Path.Combine(path, name), new PngBitmapEncoderOptions());
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!predicate()) await Task.Delay(8, timeout.Token);
    }

    private static async Task<T> Until<T>(Func<T?> read) where T : class
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (true)
        {
            if (read() is { } result) return result;
            await Task.Delay(8, timeout.Token);
        }
    }
}
