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
        ApplyUiPreferences();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = CreateStartupWindowCore(desktop.Args ?? [], AvaloniaDesktopStorageService.Instance,
                window => desktop.MainWindow = window, openInBioLabHud: true);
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

        SetBrush("WindowBrush", dark ? "#070B12" : "#F3F0E8");
        SetBrush("HeaderBrush", dark ? "#0C1320" : "#FBF9F2");
        SetBrush("ToolbarBrush", dark ? "#132033" : "#E9E7DE");
        SetBrush("PanelBrush", dark ? "#0F1828" : "#FBF9F2");
        SetBrush("BorderBrush", dark ? "#22364F" : "#C8C5BB");
        SetBrush("TextBrush", dark ? "#EAF4FF" : "#202725");
        SetBrush("MutedBrush", dark ? "#90AAC6" : "#69716D");
        SetBrush("FieldBrush", dark ? "#080F1B" : "#F9F8F2");

        // Bioluminescent Bio-Lab accents & custom Fluent slider overrides (no generic Windows blue)
        SetBrush("AccentCyanBrush", dark ? "#22D3EE" : "#0F766E");
        SetBrush("AccentEmeraldBrush", dark ? "#10B981" : "#15803D");
        SetBrush("AccentAmberBrush", dark ? "#F59E0B" : "#B45309");
        SetBrush("AccentSubtleBrush", dark ? "#14263B" : "#E4EFE9");
        SetBrush("HoverBorderBrush", dark ? "#38BDF8" : "#2A7A68");
        SetBrush("DangerHoverFillBrush", dark ? "#4A1727" : "#FDE8EC");
        SetBrush("DangerHoverBorderBrush", dark ? "#F43F5E" : "#E11D48");

        SetBrush("SliderTrackFill", dark ? "#1D2F47" : "#D2CFC4");
        SetBrush("SliderTrackFillPointerOver", dark ? "#253D5C" : "#C2BFB2");
        SetBrush("SliderTrackFillPressed", dark ? "#1A2A40" : "#B8B5A7");
        SetBrush("SliderTrackValueFill", dark ? "#22D3EE" : "#0F766E");
        SetBrush("SliderTrackValueFillPointerOver", dark ? "#38BDF8" : "#14B8A6");
        SetBrush("SliderTrackValueFillPressed", dark ? "#06B6D4" : "#0D9488");
        SetBrush("SliderThumbBackground", dark ? "#E6FBFF" : "#0F766E");
        SetBrush("SliderThumbBackgroundPointerOver", dark ? "#FFFFFF" : "#14B8A6");
        SetBrush("SliderThumbBackgroundPressed", dark ? "#67E8F9" : "#115E59");
        Resources["SystemAccentColor"] = Color.Parse(dark ? "#22D3EE" : "#0F766E");
    }

    private void SetBrush(string key, string color) =>
        Resources[key] = new SolidColorBrush(Color.Parse(color));
}
