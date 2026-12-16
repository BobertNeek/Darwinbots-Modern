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
    // The event publishers have process lifetime. A new host must not retain the
    // previous application and its windows, or apply every preference once per host.
    static App()
    {
        static void ApplyCurrentPreferences() => (Current as App)?.ApplyUiPreferences();
        DesktopUiPreferences.Changed += ApplyCurrentPreferences;
        GamePreferences.Changed += ApplyCurrentPreferences;
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            WindowChromeHelper.ApplyDarkTitleBar(window);
            ApplyAccessibilityFontSizeToWindow(window);
        });
        ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>((_, e) =>
        {
            if (!GamePreferences.Interface.ShowContextualTips)
                e.Cancel = true;
        });
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Resources["ContentControlThemeFontFamily"] = DesktopFonts.Body;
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
                    if (win is MainWindow mainWin && !mainWin.IsBioLabHudActive)
                        mainWin.EnterPond(window => desktop.MainWindow = window);
                    if (win is MainWindow or PondHomeWindow)
                        GlobalSettingsWindow.ApplyDisplayToWindow(win, GamePreferences.Display);
                    win.Activated += (_, _) => BioLabAudioEngine.Shared.SetApplicationFocused(true);
                    win.Deactivated += (_, _) =>
                    {
                        if (desktop.Windows.All(w => !w.IsActive))
                            BioLabAudioEngine.Shared.SetApplicationFocused(false);
                    };
                });
            }
            desktop.MainWindow = CreatePlayerWindow(args, AvaloniaDesktopStorageService.Instance,
                window => desktop.MainWindow = window);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static SafeModeBackupWindow? CreateSafeModeBackupWindow(string[]? arguments, IDesktopStorageService storage) =>
        arguments is [SafeModeBackupProcess.StartupSwitch]
            ? new SafeModeBackupWindow(storage) { WindowStartupLocation = WindowStartupLocation.CenterScreen }
            : null;

    private static Window CreatePlayerWindow(string[] arguments, IDesktopStorageService storage, Action<Window> present)
    {
        if (arguments.Length == 0) return new PondHomeWindow(storage, present);
        if (arguments is ["--resident-lab"] or ["--resident-lab-physics"] or [SafeModeBackupProcess.StartupSwitch])
            return CreateStartupWindow(arguments, storage, present);

        var (requested, error) = ReadStartupSaveArgument(arguments);
        if (error is not null) return new PondHomeWindow(storage, present, error);
        var gpu = arguments is ["--gpu-turbo-pond"];
        var importing = arguments.Contains("--bot", StringComparer.OrdinalIgnoreCase);
        if (!gpu && !importing && requested is null) return new PondHomeWindow(storage, present);

        try
        {
            var settings = SetupWindow.ReadProfileSettings(storage, out _);
            var setup = OpeningPond.Create(settings);
            if (requested is not null)
            {
                var path = FindStartupSave(requested, settings.Main.MainDirectory);
                if (path is null) return new PondHomeWindow(storage, present, $"Pond not found. {Path.GetFileName(requested)}");
                setup = new WorldSetupOptions { LoadSavePath = path, GlobalSettings = settings };
            }
            var game = new MainWindow(arguments, setup, NativeEngineClientFactory.Instance, storage);
            game.EnterPond(present, run: gpu, gpu: gpu);
            return game;
        }
        catch (Exception exception)
        {
            return new PondHomeWindow(storage, present, $"Couldn’t open the pond. {exception.Message}");
        }
    }

    // Explicit files, bot imports and recovery requests bypass the home screen.
    private static Window CreateStartupWindow(string[] arguments, IDesktopStorageService storage, Action<Window> setMainWindow)
    {
        if (arguments is ["--resident-lab"]) return new ResidentLabWindow();
        if (arguments is ["--resident-lab-physics"]) return new ResidentLabWindow(ResidentLabProfile.PlantPhysicsTrial);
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

    private static double ComputeEffectiveUiFontSize()
    {
        var baseFont = GamePreferences.Accessibility.FontSize switch
        {
            UiFontSizeOption.Large => 15.5,
            UiFontSizeOption.ExtraLarge => 18.0,
            _ => 13.0,
        };
        var scale = Math.Clamp(GamePreferences.Interface.UiScalePercent / 100.0, 0.85, 1.25);
        return Math.Round(baseFont * scale, 1);
    }

    private static void ApplyAccessibilityFontSizeToWindow(Window window)
    {
        window.FontSize = ComputeEffectiveUiFontSize();
    }

    private void ApplyUiPreferences()
    {
        var dark = DesktopUiPreferences.Theme != DesktopUiTheme.Light;
        var acc = GamePreferences.Accessibility;
        var hc = acc.HighContrastMode;

        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        if (dark && hc)
        {
            // High-Contrast dark lab palette: stark separation, bright borders, pure white primary text
            SetBrush("WindowBrush", "#12161A");
            SetBrush("HeaderBrush", "#181E24");
            SetBrush("ToolbarBrush", "#242E37");
            SetBrush("PanelBrush", "#1B2229");
            SetBrush("BorderBrush", "#9EB4C4");
            SetBrush("TextBrush", "#FFFFFF");
            SetBrush("MutedBrush", "#DCE8F0");
            SetBrush("FieldBrush", "#0D1115");
        }
        else if (!dark && hc)
        {
            SetBrush("WindowBrush", "#FFFFFF");
            SetBrush("HeaderBrush", "#F4F6F8");
            SetBrush("ToolbarBrush", "#E4E8EC");
            SetBrush("PanelBrush", "#FFFFFF");
            SetBrush("BorderBrush", "#1C242B");
            SetBrush("TextBrush", "#000000");
            SetBrush("MutedBrush", "#242D35");
            SetBrush("FieldBrush", "#FFFFFF");
        }
        else
        {
            SetBrush("WindowBrush", dark ? "#081E21" : "#F3F0E8");
            SetBrush("HeaderBrush", dark ? "#0A272A" : "#FBF9F2");
            SetBrush("ToolbarBrush", dark ? "#103235" : "#E9E7DE");
            SetBrush("PanelBrush", dark ? "#102D30" : "#FBF9F2");
            SetBrush("BorderBrush", dark ? "#385F59" : "#C8C5BB");
            SetBrush("TextBrush", dark ? "#F5F6EC" : "#202725");
            SetBrush("MutedBrush", dark ? "#B4D0C6" : "#69716D");
            SetBrush("FieldBrush", dark ? "#06191C" : "#F9F8F2");
        }

        // Colorblind-safe & standard botanical/mineral laboratory accents
        var (cyan, emerald, amber, subtle, hover, dangerFill, dangerBorder) = acc.ColorblindMode switch
        {
            ColorblindModeOption.Deuteranopia or ColorblindModeOption.Protanopia => (
                dark ? "#56B4E9" : "#0072B2", // Sky / Vivid Blue (primary accent)
                dark ? "#4EA1D3" : "#0072B2", // Blue-safe positive/confirm
                dark ? "#E69F00" : "#B87800", // Okabe-Ito Golden Amber
                dark ? "#2E4759" : "#DCEBF5",
                dark ? "#7EC8F2" : "#0072B2",
                dark ? "#633519" : "#FCE9DB",
                dark ? "#E6732E" : "#C84B00"),
            ColorblindModeOption.Tritanopia => (
                dark ? "#45C4BE" : "#188A85", // Teal Cyan
                dark ? "#E36666" : "#C43B3B", // Coral Red
                dark ? "#E58CB8" : "#B2487B", // Rose Magenta
                dark ? "#2F4C4D" : "#DCF0EF",
                dark ? "#6ED6D1" : "#188A85",
                dark ? "#612A3E" : "#FAE2EA",
                dark ? "#E85D82" : "#B82954"),
            _ => (
                dark ? (hc ? "#88E8D7" : "#6DC2B3") : "#2E7D6F",
                dark ? (hc ? "#66D99F" : "#4CA378") : "#2A7A53",
                dark ? (hc ? "#FFB85C" : "#DFA053") : "#B47028",
                dark ? (hc ? "#2D4C4E" : "#3E5252") : "#E4EFE9",
                dark ? (hc ? "#A6F2E4" : "#82BFB5") : "#498777",
                dark ? "#5C323B" : "#FDE8EC",
                dark ? "#D67382" : "#D1435B"),
        };

        SetBrush("AccentCyanBrush", cyan);
        SetBrush("AccentEmeraldBrush", emerald);
        SetBrush("AccentAmberBrush", amber);
        SetBrush("AccentSubtleBrush", subtle);
        SetBrush("HoverBorderBrush", hover);
        SetBrush("DangerHoverFillBrush", dangerFill);
        SetBrush("DangerHoverBorderBrush", dangerBorder);

        SetBrush("SliderTrackFill", dark ? (hc ? "#5B6D7C" : "#30504B") : "#D2CFC4");
        SetBrush("SliderTrackFillPointerOver", dark ? "#697E8F" : "#C2BFB2");
        SetBrush("SliderTrackFillPressed", dark ? "#43505A" : "#B8B5A7");
        SetBrush("SliderTrackValueFill", cyan);
        SetBrush("SliderTrackValueFillPointerOver", hover);
        SetBrush("SliderTrackValueFillPressed", emerald);
        SetBrush("SliderThumbBackground", dark ? "#FFFFFF" : "#2F7567");
        SetBrush("SliderThumbBackgroundPointerOver", "#FFFFFF");
        SetBrush("SliderThumbBackgroundPressed", subtle);
        var accent = Color.Parse(cyan);
        if (!Resources.TryGetValue("SystemAccentColor", out var applied) || !Equals(applied, accent))
            Resources["SystemAccentColor"] = accent;

        // Live UI text size + UI scale across every open window
        var effectiveFont = ComputeEffectiveUiFontSize();
        if (!Resources.TryGetValue("ControlContentThemeFontSize", out var font) || !Equals(font, effectiveFont))
            Resources["ControlContentThemeFontSize"] = effectiveFont;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var win in desktop.Windows)
                if (win.FontSize != effectiveFont) win.FontSize = effectiveFont;
        }
    }

    private void SetBrush(string key, string color)
    {
        var next = Color.Parse(color);
        if (Resources.TryGetValue(key, out var current) && current is ISolidColorBrush brush && brush.Color == next)
            return;
        Resources[key] = new SolidColorBrush(next);
    }
}
