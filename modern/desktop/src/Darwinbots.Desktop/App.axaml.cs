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
            desktop.MainWindow = CreateStartupWindow(desktop.Args ?? [], AvaloniaDesktopStorageService.Instance,
                window => desktop.MainWindow = window);
        base.OnFrameworkInitializationCompleted();
    }

    private static SafeModeBackupWindow? CreateSafeModeBackupWindow(string[]? arguments, IDesktopStorageService storage) =>
        arguments is [SafeModeBackupProcess.StartupSwitch]
            ? new SafeModeBackupWindow(storage) { WindowStartupLocation = WindowStartupLocation.CenterScreen }
            : null;

    private static Window CreateStartupWindow(string[] arguments, IDesktopStorageService storage, Action<Window> setMainWindow)
    {
        if (CreateSafeModeBackupWindow(arguments, storage) is { } viewer) return viewer;

        MainWindow OpenWorld(WorldSetupOptions options, bool? keepGraphsUpdatingOnClose = null, bool? newSeedOnLoad = null, bool? nativeOldColors = null) =>
            new(arguments, options, NativeEngineClientFactory.Instance, storage, null, keepGraphsUpdatingOnClose, newSeedOnLoad, nativeOldColors);
        if (arguments.Length == 0 && storage.FindRestartContinuation() is { } continuation)
        {
            var globals = SetupWindow.ReadProfileSettings(storage, out _);
            return RecoverIfLoadFails(OpenWorld(new WorldSetupOptions
            {
                LoadSavePath = continuation,
                ResumeRestartMode = true,
                GlobalSettings = globals,
            }), "Restart mode could not be resumed.");
        }

        var (requestedSave, error) = ReadStartupSaveArgument(arguments);
        if (requestedSave is not null)
        {
            var globals = SetupWindow.ReadProfileSettings(storage, out _);
            if (FindStartupSave(requestedSave, globals.Main.MainDirectory) is { } path)
                return RecoverIfLoadFails(OpenWorld(new WorldSetupOptions
                {
                    LoadSavePath = path, GlobalSettings = globals,
                    Vegetation = Db2VegetationOptions.Default with
                    {
                        StartChloroplasts = globals.Main.StartChloroplasts ?? Db2VegetationOptions.Default.StartChloroplasts,
                    },
                }), OpenFailure(path));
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
        RequestedThemeVariant = DesktopUiPreferences.Theme switch
        {
            DesktopUiTheme.Dark => ThemeVariant.Dark,
            DesktopUiTheme.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default,
        };

        var dark = DesktopUiPreferences.Theme == DesktopUiTheme.Dark;
        SetBrush("WindowBrush", dark ? "#1B2020" : "#F3F0E8");
        SetBrush("HeaderBrush", dark ? "#252C2B" : "#FBF9F2");
        SetBrush("ToolbarBrush", dark ? "#303735" : "#E9E7DE");
        SetBrush("PanelBrush", dark ? "#252C2B" : "#FBF9F2");
        SetBrush("BorderBrush", dark ? "#56605B" : "#C8C5BB");
        SetBrush("TextBrush", dark ? "#F0F3EE" : "#202725");
        SetBrush("MutedBrush", dark ? "#B0B9B2" : "#69716D");
        SetBrush("FieldBrush", dark ? "#151A1A" : "#F9F8F2");
    }

    private void SetBrush(string key, string color) =>
        Resources[key] = new SolidColorBrush(Color.Parse(color));
}
