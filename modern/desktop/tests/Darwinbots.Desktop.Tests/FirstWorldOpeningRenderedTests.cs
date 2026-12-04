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
                var setup = Assert.IsType<SetupWindow>(Start(storage, next => main = next));
                var modality = keyboard ? "keyboard-dark" : "pointer-light";
                try
                {
                    ShowCompact(setup);
                    Capture(setup, $"first-start-{modality}.png");
                    var starter = Named<RadioButton>(setup, "StarterMode");
                    var action = Named<Button>(setup, "CreateWorldButton");
                    AssertHit(setup, starter);
                    Assert.True(starter.IsChecked);
                    Assert.Equal("Make a world", action.Content);
                    Assert.Equal("Make a world", AutomationProperties.GetName(action));
                    if (keyboard)
                    {
                        Assert.Same(action, setup.FocusManager?.GetFocusedElement());
                        Press(setup, Key.Enter, PhysicalKey.Enter);
                    }
                    else
                    {
                        // Directly reach the same card and button without dismissing help or scrolling.
                        Click(setup, starter);
                        Click(setup, action);
                    }
                    var world = Assert.IsType<MainWindow>(main);
                    await Until(() => Ready(world, "WORLD READY", 400));
                    SetCompactSize(world);
                    Assert.NotNull(storage.FindLastStart());
                    var model = Assert.IsType<MainWindowViewModel>(world.DataContext);
                    var initialTick = model.Tick;
                    Click(world, Named<Button>(world, "RunButton"));
                    await Until(() => model.Tick > initialTick);
                    Click(world, Named<Button>(world, "PauseButton"));
                    Assert.Equal("PAUSED", model.Status);
                    Capture(world, $"first-world-{modality}.png");

                    // Use the successful native startup receipt, not a mandatory 'Got it' file.
                    Assert.True(storage.IsFirstRun);
                    var relaunch = Assert.IsType<SetupWindow>(Start(storage, _ => { }));
                    try
                    {
                        ShowCompact(relaunch);
                        Assert.False(Named<Border>(relaunch, "OnboardingPanel").IsEffectivelyVisible);
                        Assert.Equal("Create world", Named<Button>(relaunch, "CreateWorldButton").Content);
                        Click(relaunch, Named<RadioButton>(relaunch, "CompactWorld"));
                        Assert.True(Named<TextBox>(relaunch, "Seed").IsEffectivelyVisible);
                        Capture(relaunch, $"returned-world-settings-{modality}.png");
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
