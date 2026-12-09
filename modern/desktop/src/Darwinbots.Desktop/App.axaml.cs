using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;
using Darwinbots.Desktop.Views;

namespace Darwinbots.Desktop;

public sealed partial class App : Application
{
    public App() => DesktopUiPreferences.Changed += ApplyUiPreferences;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Resources["ContentControlThemeFontFamily"] = DesktopFonts.Body;
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => WindowChromeHelper.ApplyDarkTitleBar(window));
        ApplyUiPreferences();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            if (!args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase)))
            {
                BioLabAudioEngine.Shared.ApplyPreferences(GamePreferences.Audio);
                BioLabAudioEngine.Shared.Start();
                desktop.Exit += (_, _) => BioLabAudioEngine.Shared.Dispose();
                Window.WindowOpenedEvent.AddClassHandler<Window>((win, _) =>
                {
                    win.Activated += (_, _) => BioLabAudioEngine.Shared.SetApplicationFocused(true);
                    win.Deactivated += (_, _) =>
                    {
                        if (desktop.Windows.All(w => !w.IsActive))
                            BioLabAudioEngine.Shared.SetApplicationFocused(false);
                    };
                });
            }
            desktop.MainWindow = CreateStartupWindowCore(args, AvaloniaDesktopStorageService.Instance,
                window => desktop.MainWindow = window, openInBioLabHud: GamePreferences.Graphics.BioLabHudByDefault);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static SafeModeBackupWindow? CreateSafeModeBackupWindow(string[]? arguments, IDesktopStorageService storage) =>
        arguments is [SafeModeBackupProcess.StartupSwitch]
            ? new SafeModeBackupWindow(storage) { WindowStartupLocation = WindowStartupLocation.CenterScreen }
            : null;

    // Preserved 3-parameter signature used by automated startup tests.
    private static Window CreateStartupWindow(string[] arguments, IDesktopStorageService storage, Action<Window> setMainWindow) =>
        CreateStartupWindowCore(arguments, storage, setMainWindow, openInBioLabHud: false);

    private static Window CreateStartupWindowCore(string[] arguments, IDesktopStorageService storage, Action<Window> setMainWindow, bool openInBioLabHud)
    {
        if (CreateSafeModeBackupWindow(arguments, storage) is { } viewer) return viewer;

        MainWindow OpenWorld(WorldSetupOptions options, bool? keepGraphsUpdatingOnClose = null, bool? newSeedOnLoad = null, bool? nativeOldColors = null) =>
            new(arguments, options, NativeEngineClientFactory.Instance, storage, null, keepGraphsUpdatingOnClose, newSeedOnLoad, nativeOldColors);
        if (arguments.Length == 0 && storage.FindRestartContinuation() is { } continuation)
        {
            var globals = SetupWindow.ReadProfileSettings(storage, out _);
            var resumed = RecoverIfLoadFails(OpenWorld(new WorldSetupOptions
            {
                LoadSavePath = continuation,
                ResumeRestartMode = true,
                GlobalSettings = globals,
            }), "Restart mode could not be resumed.");
            if (openInBioLabHud) resumed.SetBioLabHudMode(true);
            return resumed;
        }

        var (requestedSave, error) = ReadStartupSaveArgument(arguments);
        if (requestedSave is not null)
        {
            var globals = SetupWindow.ReadProfileSettings(storage, out _);
            if (FindStartupSave(requestedSave, globals.Main.MainDirectory) is { } path)
            {
                var opened = RecoverIfLoadFails(OpenWorld(new WorldSetupOptions
                {
                    LoadSavePath = path, GlobalSettings = globals,
                    Vegetation = Db2VegetationOptions.Default with
                    {
                        StartChloroplasts = globals.Main.StartChloroplasts ?? Db2VegetationOptions.Default.StartChloroplasts,
                    },
                }), OpenFailure(path));
                if (openInBioLabHud) opened.SetBioLabHudMode(true);
                return opened;
            }
            error = $"Simulation file not found: {requestedSave}";
        }

        return OpenSetup(error);

        static string OpenFailure(string path) => $"Could not open '{Path.GetFileName(path)}'.";

        MainWindow RecoverIfLoadFails(MainWindow simulation, string failure)
        {
            simulation.StartupRestoreFailed += error =>
            {
                var fallback = OpenSetup($"{failure} {error}");
                setMainWindow(fallback);
                fallback.Show();
                simulation.Close();
            };
            return simulation;
        }

        SetupWindow OpenSetup(string? startupError)
        {
            // Capture this before Setup dismisses the first-run welcome. Old
            // profiles/recipes are never an occasion to change the default look.
            var firstCleanLaunch = arguments.Length == 0 && startupError is null && IsCleanFirstProfile(storage);
            var setup = new SetupWindow(storage, allowLastExitResume: arguments.Length == 0,
                loadLastExitSettings: arguments.Length == 0, stageNativeAppearance: SetupWindow.CreateNativeAppearanceProvider());
            if (startupError is not null) setup.ShowStartupLoadError(startupError);
            setup.WorldCreated += options =>
            {
                var simulation = OpenWorld(options, setup.InitialKeepGraphsUpdatingOnClose, setup.InitialNewSeedOnLoad, setup.InitialOldColors);
                if (firstCleanLaunch && !setup.UsesExternalSetup && options.LoadSavePath is null
                    && options.GlobalSettings.Main.OldColors is null)
                    simulation.PreviewFreshWorldLook();
                if (options.LoadSavePath is { } path)
                    RecoverIfLoadFails(simulation, path == storage.FindLastExitSimulation()
                        ? "Last saved world could not be resumed."
                        : OpenFailure(path));
                if (openInBioLabHud)
                    simulation.SetBioLabHudMode(true);
                setMainWindow(simulation);
                simulation.Show();
                setup.Close();
            };
            return setup;
        }
    }

    private static bool IsCleanFirstProfile(IDesktopStorageService storage)
    {
        try
        {
            return storage.IsFirstRun && !storage.HasLastExitSettings && storage.FindLastExitSimulation() is null
                && storage.FindLastStart() is null && storage.FindLatestAutosave() is null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Don't let the optional first look make startup depend on profile permissions.
            return false;
        }
    }

    private static (string? RequestedPath, string? Error) ReadStartupSaveArgument(string[] arguments)
    {
        string? requested = null;
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (argument.Equals("--bot", StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Length
                && !string.IsNullOrWhiteSpace(arguments[index + 1]))
            {
                index++;
                continue;
            }

            var extension = Path.GetExtension(argument);
            if (argument.StartsWith('-') || (!extension.Equals(".sim", StringComparison.OrdinalIgnoreCase)
                && !extension.Equals(".db3s", StringComparison.OrdinalIgnoreCase)))
                continue;

            if (requested is not null) return (null, "Pass one simulation file to open.");
            requested = argument;
        }
        return (requested, null);
    }

    private static string? FindStartupSave(string requested, string legacyDirectory)
    {
        if (File.Exists(requested)) return Path.GetFullPath(requested);

        if (requested.IndexOfAny(['/', '\\', ':']) < 0 && !string.IsNullOrWhiteSpace(legacyDirectory))
        {
            // Legacy installations use both spellings. Preserve the original preference if both exist.
            foreach (var folder in new[] { "Saves", "saves" })
            {
                var legacySave = Path.Combine(legacyDirectory, folder, requested);
                if (File.Exists(legacySave)) return Path.GetFullPath(legacySave);
            }
        }
        return null;
    }

    private void ApplyUiPreferences()
    {
        var dark = DesktopUiPreferences.Theme != DesktopUiTheme.Light;
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        SetBrush("WindowBrush", dark ? "#2C343A" : "#F3F0E8");
        SetBrush("HeaderBrush", dark ? "#343D44" : "#FBF9F2");
        SetBrush("ToolbarBrush", dark ? "#434E57" : "#E9E7DE");
        SetBrush("PanelBrush", dark ? "#3A444C" : "#FBF9F2");
        SetBrush("BorderBrush", dark ? "#566570" : "#C8C5BB");
        SetBrush("TextBrush", dark ? "#F1F5F7" : "#202725");
        SetBrush("MutedBrush", dark ? "#BCC8D0" : "#69716D");
        SetBrush("FieldBrush", dark ? "#262E34" : "#F9F8F2");

        // Calm botanical & mineral laboratory accents (mid-tone, non-neon)
        SetBrush("AccentCyanBrush", dark ? "#6DC2B3" : "#2E7D6F");
        SetBrush("AccentEmeraldBrush", dark ? "#4CA378" : "#2A7A53");
        SetBrush("AccentAmberBrush", dark ? "#DFA053" : "#B47028");
        SetBrush("AccentSubtleBrush", dark ? "#3E5252" : "#E4EFE9");
        SetBrush("HoverBorderBrush", dark ? "#82BFB5" : "#498777");
        SetBrush("DangerHoverFillBrush", dark ? "#5C323B" : "#FDE8EC");
        SetBrush("DangerHoverBorderBrush", dark ? "#D67382" : "#D1435B");

        SetBrush("SliderTrackFill", dark ? "#4A5863" : "#D2CFC4");
        SetBrush("SliderTrackFillPointerOver", dark ? "#576875" : "#C2BFB2");
        SetBrush("SliderTrackFillPressed", dark ? "#43505A" : "#B8B5A7");
        SetBrush("SliderTrackValueFill", dark ? "#6DC2B3" : "#3A8879");
        SetBrush("SliderTrackValueFillPointerOver", dark ? "#84D1C3" : "#499B8B");
        SetBrush("SliderTrackValueFillPressed", dark ? "#59AD9E" : "#2F7567");
        SetBrush("SliderThumbBackground", dark ? "#EAF0F2" : "#2F7567");
        SetBrush("SliderThumbBackgroundPointerOver", dark ? "#FFFFFF" : "#3A8879");
        SetBrush("SliderThumbBackgroundPressed", dark ? "#CBE6E0" : "#245E52");
        Resources["SystemAccentColor"] = Color.Parse(dark ? "#6DC2B3" : "#3A8879");
    }

    private void SetBrush(string key, string color) =>
        Resources[key] = new SolidColorBrush(Color.Parse(color));
}
