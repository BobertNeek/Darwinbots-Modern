using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Input;

namespace Darwinbots.Desktop.Services;

public enum DisplayModeOption { BorderlessWindowed, Windowed, Fullscreen }
public enum GraphicsPresetOption { Low, Medium, High, Ultra, Custom }
public enum AudioDynamicRangeOption { Standard, WideConcertHall, NightMode }
public enum MusicPlaybackMode { CyclePlaylist, RepeatTrack, Shuffle }
public enum HudPresetOption { FullBioLab, Minimal, ClassicLab }
public enum PerfOverlayModeOption { Off, FpsOnly, Detailed }
public enum OverlayCornerOption { TopLeft, TopRight, BottomLeft, BottomRight }
public enum ColorblindModeOption { Off, Deuteranopia, Protanopia, Tritanopia }
public enum UiFontSizeOption { Normal, Large, ExtraLarge }

public sealed record DisplayPreferences
{
    public DisplayModeOption DisplayMode { get; init; } = DisplayModeOption.BorderlessWindowed;
    public int MonitorIndex { get; init; } = 0;
    public string Resolution { get; init; } = "Native";
    public int GameplayFpsLimit { get; init; } = 0; // 0 = Unlimited / Monitor Refresh
    public int BackgroundFpsLimit { get; init; } = 30;
    public int BrightnessPercent { get; init; } = 100; // 75..125
}

public sealed record GraphicsPreferences
{
    public GraphicsPresetOption Preset { get; init; } = GraphicsPresetOption.High;
    public bool OrganicMicroscopy { get; init; } = true;
    public bool AmbientWaterMotion { get; init; } = true;
    public bool ShowShotImpacts { get; init; } = true;
    public bool ShowVisionCones { get; init; } = true;
    public bool ShowDeathPoffs { get; init; } = true;
    public bool ShowResourceGauges { get; init; } = true;
    public bool ShowVignette { get; init; } = true;

    public static GraphicsPreferences FromPreset(GraphicsPresetOption preset) => preset switch
    {
        GraphicsPresetOption.Low => new()
        {
            Preset = preset, OrganicMicroscopy = false, AmbientWaterMotion = false,
            ShowShotImpacts = false, ShowVisionCones = true, ShowDeathPoffs = false,
            ShowResourceGauges = true, ShowVignette = false,
        },
        GraphicsPresetOption.Medium => new()
        {
            Preset = preset, OrganicMicroscopy = true, AmbientWaterMotion = false,
            ShowShotImpacts = true, ShowVisionCones = true, ShowDeathPoffs = true,
            ShowResourceGauges = true, ShowVignette = false,
        },
        GraphicsPresetOption.Ultra => new()
        {
            Preset = preset, OrganicMicroscopy = true, AmbientWaterMotion = true,
            ShowShotImpacts = true, ShowVisionCones = true, ShowDeathPoffs = true,
            ShowResourceGauges = true, ShowVignette = true,
        },
        _ => new() { Preset = GraphicsPresetOption.High },
    };
}

public sealed record AudioPreferences
{
    public bool MasterMuted { get; init; }
    public float MasterVolume { get; init; } = 0.85f;
    public bool MusicEnabled { get; init; } = true;
    public float MusicVolume { get; init; } = 0.55f;
    public int TrackIndex { get; init; } = 0;
    public MusicPlaybackMode PlaybackMode { get; init; } = MusicPlaybackMode.CyclePlaylist;
    [JsonIgnore]
    public int MovementIndex
    {
        get => TrackIndex;
        init => TrackIndex = value;
    }
    public bool SfxEnabled { get; init; } = true;
    public float SfxVolume { get; init; } = 0.65f;
    public bool AmbientEnabled { get; init; } = true;
    public float AmbientVolume { get; init; } = 0.50f;
    public bool UiSoundsEnabled { get; init; } = true;
    public float UiSoundsVolume { get; init; } = 0.65f;
    public AudioDynamicRangeOption DynamicRange { get; init; } = AudioDynamicRangeOption.Standard;
    public bool MonoAudio { get; init; }
    public bool MuteWhenUnfocused { get; init; } = true;
}

public sealed record MouseControlPreferences
{
    public double PanSensitivity { get; init; } = 1.0;
    public double ZoomSensitivity { get; init; } = 1.0;
    public bool InvertZoomScroll { get; init; }
    public bool InvertPanDrag { get; init; }
}

public sealed record InterfacePreferences
{
    public HudPresetOption HudPreset { get; init; } = HudPresetOption.FullBioLab;
    public int HudOpacityPercent { get; init; } = 95;
    public int UiScalePercent { get; init; } = 100;
    public bool ShowTelemetryPill { get; init; } = true;
    public bool ShowToolsDrawer { get; init; } = true;
    public bool ShowInspectorDrawer { get; init; } = true;
    public bool ShowContextualTips { get; init; } = true;
    public PerfOverlayModeOption PerfOverlay { get; init; } = PerfOverlayModeOption.Off;
    public OverlayCornerOption PerfOverlayCorner { get; init; } = OverlayCornerOption.TopRight;
    public int AutoSaveMinutes { get; init; } = 10; // 0 = Off
}

public sealed record AccessibilityPreferences
{
    public ColorblindModeOption ColorblindMode { get; init; } = ColorblindModeOption.Off;
    public bool HighContrastMode { get; init; }
    public UiFontSizeOption FontSize { get; init; } = UiFontSizeOption.Normal;
    public bool DisableImpactFlashes { get; init; }
    public bool DisableCellPulse { get; init; }
    public bool DisableFluidShimmer { get; init; }
    public bool MonoAudio { get; init; }
}

public sealed record KeyBindingEntry(
    string Id,
    string Category,
    string Action,
    Key Key,
    KeyModifiers Modifiers = KeyModifiers.None,
    Key SecondaryKey = Key.None,
    KeyModifiers SecondaryModifiers = KeyModifiers.None)
{
    [JsonIgnore]
    public string PrimaryGesture => FormatGesture(Key, Modifiers);

    [JsonIgnore]
    public string SecondaryGesture => FormatGesture(SecondaryKey, SecondaryModifiers);

    [JsonIgnore]
    public string DisplayGesture => PrimaryGesture;

    public static string FormatGesture(Key key, KeyModifiers mods)
    {
        if (key == Key.None) return "Unbound";
        var keyName = key switch
        {
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.OemPeriod => ".",
            Key.Add => "Num +",
            Key.Subtract => "Num -",
            Key.D1 => "1",
            Key.D2 => "2",
            Key.D3 => "3",
            Key.D4 => "4",
            Key.D0 => "0",
            _ => key.ToString(),
        };
        return mods == KeyModifiers.None ? keyName : $"{mods} + {keyName}";
    }
}

public sealed record GameSettingsDocument
{
    public int SchemaVersion { get; init; } = 1;
    public DisplayPreferences Display { get; init; } = new();
    public GraphicsPreferences Graphics { get; init; } = new();
    public AudioPreferences Audio { get; init; } = new();
    public MouseControlPreferences Mouse { get; init; } = new();
    public InterfacePreferences Interface { get; init; } = new();
    public AccessibilityPreferences Accessibility { get; init; } = new();
    public List<KeyBindingEntry> KeyBindings { get; init; } = GamePreferences.CreateDefaultBindings();
}

/// <summary>
/// Central versioned PC game settings store (JSON persisted outside save files,
/// with safe-mode fallback on corrupt/missing config and instant live notifications).
/// </summary>
public static class GamePreferences
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private static GameSettingsDocument _current = LoadFromDiskOrDefault();

    public static GameSettingsDocument Snapshot => _current;
    public static DisplayPreferences Display => _current.Display;
    public static GraphicsPreferences Graphics => _current.Graphics;
    public static AudioPreferences Audio => _current.Audio;
    public static MouseControlPreferences Mouse => _current.Mouse;
    public static InterfacePreferences Interface => _current.Interface;
    public static AccessibilityPreferences Accessibility => _current.Accessibility;
    public static IReadOnlyList<KeyBindingEntry> KeyBindings => _current.KeyBindings;

    public static string ConfigFilePath => Path.Combine(AvaloniaDesktopStorageService.DefaultProfileDirectory(), "game-settings.json");

    public static event Action? Changed;

    internal static Func<GameSettingsDocument, string?>? SaveWriterOverride { get; set; }

    public static void ApplyDocument(GameSettingsDocument doc, bool persist = true) =>
        TryApplyDocument(doc, persist, out _);

    public static bool TryApplyDocument(GameSettingsDocument doc, bool persist, out string? saveError)
    {
        var syncedAudio = doc.Audio with { MonoAudio = doc.Audio.MonoAudio };
        var syncedAcc = doc.Accessibility with { MonoAudio = syncedAudio.MonoAudio };
        _current = doc with
        {
            SchemaVersion = 1,
            Audio = syncedAudio,
            Accessibility = syncedAcc,
            KeyBindings = doc.KeyBindings.Count > 0 ? [.. doc.KeyBindings] : CreateDefaultBindings(),
        };
        BioLabAudioEngine.Shared.ApplyPreferences(_current.Audio);
        var saved = true;
        saveError = null;
        if (persist)
            saved = TrySaveToDisk(_current, out saveError);
        Changed?.Invoke();
        return saved;
    }

    public static void UpdateGraphics(GraphicsPreferences next, bool persist = true) =>
        ApplyDocument(_current with { Graphics = next }, persist);

    public static void UpdateDisplay(DisplayPreferences next, bool persist = true) =>
        ApplyDocument(_current with { Display = next }, persist);

    public static void UpdateAudio(AudioPreferences next, bool persist = true) =>
        ApplyDocument(_current with { Audio = next, Accessibility = _current.Accessibility with { MonoAudio = next.MonoAudio } }, persist);

    public static void UpdateMouse(MouseControlPreferences next, bool persist = true) =>
        ApplyDocument(_current with { Mouse = next }, persist);

    public static void UpdateInterface(InterfacePreferences next, bool persist = true) =>
        ApplyDocument(_current with { Interface = next }, persist);

    public static void UpdateAccessibility(AccessibilityPreferences next, bool persist = true) =>
        ApplyDocument(_current with { Accessibility = next, Audio = _current.Audio with { MonoAudio = next.MonoAudio } }, persist);

    public static string? SetBinding(string id, bool secondary, Key key, KeyModifiers modifiers = KeyModifiers.None, bool persist = true)
    {
        var list = _current.KeyBindings.ToList();
        var idx = list.FindIndex(b => b.Id == id);
        if (idx < 0) return null;

        var prevKey = secondary ? list[idx].SecondaryKey : list[idx].Key;
        var prevMods = secondary ? list[idx].SecondaryModifiers : list[idx].Modifiers;

        // Avoid the same action holding identical Primary and Secondary bindings.
        if (key != Key.None)
        {
            if (secondary && list[idx].Key == key && list[idx].Modifiers == modifiers)
            {
                list[idx] = list[idx] with { Key = Key.None, Modifiers = KeyModifiers.None };
            }
            else if (!secondary && list[idx].SecondaryKey == key && list[idx].SecondaryModifiers == modifiers)
            {
                list[idx] = list[idx] with { SecondaryKey = Key.None, SecondaryModifiers = KeyModifiers.None };
            }
        }

        string? swappedAction = null;
        if (key != Key.None)
        {
            // Detect & swap duplicate bindings cleanly across both Primary and Secondary slots
            for (var i = 0; i < list.Count; i++)
            {
                if (i == idx) continue;
                var other = list[i];
                if (other.Key == key && other.Modifiers == modifiers)
                {
                    swappedAction = other.Action;
                    var replaceWithSameAsOtherSecondary = prevKey != Key.None
                        && prevKey == other.SecondaryKey
                        && prevMods == other.SecondaryModifiers;
                    list[i] = other with
                    {
                        Key = replaceWithSameAsOtherSecondary ? Key.None : prevKey,
                        Modifiers = replaceWithSameAsOtherSecondary ? KeyModifiers.None : prevMods,
                    };
                }
                else if (other.SecondaryKey == key && other.SecondaryModifiers == modifiers)
                {
                    swappedAction = other.Action;
                    var replaceWithSameAsOtherPrimary = prevKey != Key.None
                        && prevKey == other.Key
                        && prevMods == other.Modifiers;
                    list[i] = other with
                    {
                        SecondaryKey = replaceWithSameAsOtherPrimary ? Key.None : prevKey,
                        SecondaryModifiers = replaceWithSameAsOtherPrimary ? KeyModifiers.None : prevMods,
                    };
                }
            }
        }

        list[idx] = secondary
            ? list[idx] with { SecondaryKey = key, SecondaryModifiers = key == Key.None ? KeyModifiers.None : modifiers }
            : list[idx] with { Key = key, Modifiers = key == Key.None ? KeyModifiers.None : modifiers };

        ApplyDocument(_current with { KeyBindings = list }, persist);
        return swappedAction;
    }

    public static void SetBinding(string id, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        SetBinding(id, secondary: false, key, modifiers);

    public static void ResetBindingsToDefault(bool persist = true) =>
        ApplyDocument(_current with { KeyBindings = CreateDefaultBindings() }, persist);

    public static void ResetAllToDefaults(bool persist = true) =>
        ApplyDocument(new GameSettingsDocument(), persist);

    public static bool Matches(string id, KeyEventArgs e)
    {
        var list = _current.KeyBindings;
        for (var i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.Id != id) continue;
            if (b.Key != Key.None && e.Key == b.Key && e.KeyModifiers == b.Modifiers) return true;
            if (b.SecondaryKey != Key.None && e.Key == b.SecondaryKey && e.KeyModifiers == b.SecondaryModifiers) return true;
            return false;
        }
        return false;
    }

    public static GameSettingsDocument ParseJsonOrDefault(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new GameSettingsDocument();
        try
        {
            var parsed = JsonSerializer.Deserialize<GameSettingsDocument>(json, JsonOptions);
            if (parsed is null || parsed.SchemaVersion <= 0) return new GameSettingsDocument();
            // Ensure any newly introduced keybindings exist
            var defaults = CreateDefaultBindings();
            var merged = new List<KeyBindingEntry>();
            foreach (var def in defaults)
            {
                var found = parsed.KeyBindings?.FirstOrDefault(b => b.Id == def.Id);
                merged.Add(found is null ? def : found with { Category = def.Category, Action = def.Action });
            }
            return parsed with
            {
                SchemaVersion = 1,
                Display = parsed.Display with
                {
                    MonitorIndex = Math.Max(0, parsed.Display.MonitorIndex),
                    BrightnessPercent = Math.Clamp(parsed.Display.BrightnessPercent, 75, 125),
                    GameplayFpsLimit = Math.Clamp(parsed.Display.GameplayFpsLimit, 0, 300),
                    BackgroundFpsLimit = Math.Clamp(parsed.Display.BackgroundFpsLimit, 0, 300),
                },
                Audio = parsed.Audio with
                {
                    MasterVolume = Math.Clamp(parsed.Audio.MasterVolume, 0f, 1f),
                    MusicVolume = Math.Clamp(parsed.Audio.MusicVolume, 0f, 1f),
                    SfxVolume = Math.Clamp(parsed.Audio.SfxVolume, 0f, 1f),
                    AmbientVolume = Math.Clamp(parsed.Audio.AmbientVolume, 0f, 1f),
                    UiSoundsVolume = Math.Clamp(parsed.Audio.UiSoundsVolume, 0f, 1f),
                },
                Mouse = parsed.Mouse with
                {
                    PanSensitivity = Math.Clamp(parsed.Mouse.PanSensitivity, 0.2, 2.5),
                    ZoomSensitivity = Math.Clamp(parsed.Mouse.ZoomSensitivity, 0.2, 2.5),
                },
                Interface = parsed.Interface with
                {
                    // A former layout name can still be present in an existing preferences file.
                    HudPreset = parsed.Interface.HudPreset == HudPresetOption.Minimal ? HudPresetOption.Minimal : HudPresetOption.FullBioLab,
                    HudOpacityPercent = Math.Clamp(parsed.Interface.HudOpacityPercent, 40, 100),
                    UiScalePercent = Math.Clamp(parsed.Interface.UiScalePercent, 85, 125),
                },
                KeyBindings = merged,
            };
        }
        catch
        {
            return new GameSettingsDocument();
        }
    }

    public static string SerializeToJson(GameSettingsDocument doc) =>
        JsonSerializer.Serialize(doc, JsonOptions);

    private static GameSettingsDocument LoadFromDiskOrDefault()
    {
        try
        {
            if (IsTestHost()) return new GameSettingsDocument();
            if (!File.Exists(ConfigFilePath)) return new GameSettingsDocument();
            return ParseJsonOrDefault(File.ReadAllText(ConfigFilePath));
        }
        catch
        {
            return new GameSettingsDocument();
        }
    }

    private static bool TrySaveToDisk(GameSettingsDocument doc, out string? error)
    {
        try
        {
            if (SaveWriterOverride is not null)
            {
                error = SaveWriterOverride(doc);
                return error is null;
            }
            if (IsTestHost())
            {
                error = null;
                return true;
            }
            var dir = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ConfigFilePath, SerializeToJson(doc));
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool IsTestHost()
    {
        var name = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        return name.Contains("testhost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("vstest", StringComparison.OrdinalIgnoreCase);
    }

    public static List<KeyBindingEntry> CreateDefaultBindings() =>
    [
        new("game_menu", "Interface", "Open / Close Game Menu", Key.Escape),
        new("play_pause", "Playback", "Play / Pause Simulation", Key.Space, KeyModifiers.None, Key.P),
        new("step_tick", "Playback", "Step Single Cycle", Key.S, KeyModifiers.None, Key.OemPeriod),
        new("fast_mode", "Playback", "Toggle Fast Mode", Key.T),
        new("follow_toggle", "Camera", "Follow / Stop Following Cell", Key.F),
        new("stop_follow", "Camera", "Stop Following / Clear Tool", Key.X),
        new("fit_world", "Camera", "Fit Entire Pond", Key.D0, KeyModifiers.None, Key.Home),
        new("zoom_in", "Camera", "Zoom In", Key.OemPlus, KeyModifiers.None, Key.Add),
        new("zoom_out", "Camera", "Zoom Out", Key.OemMinus, KeyModifiers.None, Key.Subtract),
        new("auto_director", "Camera", "Toggle Auto-Cam", Key.A),
        new("toggle_hud", "Interface", "Hide / Show pond controls", Key.H),
        new("open_settings", "Interface", "Open Game Settings", Key.F4, KeyModifiers.None, Key.G, KeyModifiers.Control | KeyModifiers.Shift),
        new("mute_audio", "Audio", "Mute / Unmute All Audio", Key.M),
        new("field_guide", "Interface", "Open field guide", Key.F1),
        new("tool_select", "Pond tools", "Inspect and pan", Key.D1),
        new("tool_nutrients", "Pond tools", "Feed", Key.D2),
        new("tool_mutagen", "Pond tools", "Mutate", Key.D3),
        new("tool_barrier", "Pond tools", "Barrier", Key.D4),
        new("tool_habitat", "Pond tools", "Habitat and portals", Key.D5),
        new("open_workshop", "Pond tools", "Build a founder", Key.W, KeyModifiers.Control, Key.D6),
    ];
}
