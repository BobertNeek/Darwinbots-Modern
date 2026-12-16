using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

/// <summary>
/// Spec-compliant PC Game Settings behaviors for GlobalSettingsWindow:
/// live audio/HUD/accessibility preview, Display 15s revert confirmation,
/// dirty-state unsaved changes guard, Reset Tab / Reset All modals,
/// Primary &amp; Secondary keybinding listener with conflict swap, Q/E tab navigation,
/// and right-hand dynamic descriptions panel.
/// </summary>
public sealed partial class GlobalSettingsWindow
{
    private bool _playerSettings;

    internal GlobalSettingsWindow ForPond(Size available)
    {
        _playerSettings = true;
        AdvancedMutationTab.IsVisible = LeagueTab.IsVisible = EvolutionTab.IsVisible = false;
        CompatibilitySettings.IsVisible = EngineSettings.IsVisible = false;
        MinWidth = 700;
        MinHeight = 440;
        Width = Math.Clamp(available.Width - 20, MinWidth, Width);
        Height = Math.Clamp(available.Height - 36, MinHeight, Height);
        SizeChanged += (_, e) => UpdatePondLayout(e.NewSize.Width);
        UpdatePondLayout(Width);
        return this;
    }

    private void UpdatePondLayout(double width)
    {
        var details = width >= 990;
        SettingDetails.IsVisible = SettingsFooter.IsVisible = details;
        SettingsBody.ColumnDefinitions[1].Width = new GridLength(details ? 264 : 0);
        SettingsBody.ColumnSpacing = details ? 14 : 0;
        SettingsHint.Text = details ? "Q and E switch tabs. Hover over a setting to see what it changes."
            : "Q and E switch tabs. Save to keep your changes.";
    }

    private void ChangeTab(int direction)
    {
        for (var step = 1; step <= Tabs.ItemCount; ++step)
        {
            var index = (Tabs.SelectedIndex + Tabs.ItemCount + step * direction) % Tabs.ItemCount;
            if (Tabs.Items[index] is not TabItem { IsVisible: true, IsEnabled: true }) continue;
            Tabs.SelectedIndex = index;
            break;
        }
    }

    private GameSettingsDocument _initialGameDoc = GamePreferences.Snapshot;
    private GameSettingsDocument _workingGameDoc = GamePreferences.Snapshot;
    private string _initialGameDocJson = string.Empty;
    private string _initialLegacySettingsJson = string.Empty;
    private bool _hasUnsavedGameChanges;
    private bool _bypassCloseGuard;
    private (string Id, bool Secondary)? _capturingBinding;
    private bool _specUiReady;
    private bool _syncingPreset;

    private static readonly string[] ResolutionChoices =
        ["Native", "1280x720", "1600x900", "1920x1080", "2560x1080", "2560x1440", "3440x1440", "3840x2160"];
    private static readonly int[] GameplayFpsValues = [0, 30, 60, 120, 144];
    private static readonly int[] BackgroundFpsValues = [15, 30, 60, 0];
    private static readonly int[] AutoSaveMinuteValues = [0, 5, 10, 15, 30];

    private void InitializeSpecSettingsUi()
    {
        _initialGameDoc = GamePreferences.Snapshot;
        _workingGameDoc = _initialGameDoc;

        PopulateMonitorDropdown();
        DisplayResolutionBox.ItemsSource = ResolutionChoices;
        ScoreMovementSelector.ItemsSource = BioLabAudioEngine.TrackTitles;

        LoadGameDocIntoControls(_workingGameDoc);
        WireSpecControlEvents();
        WireLegacyDirtyTracking();
        WireDescriptionHoverHandlers();
        CaptureInitialBaselines();
        RefreshDirtyState();
        Closing += GlobalSettingsWindow_Closing;

        void OnTrackChanged(int idx, string _) => Dispatcher.UIThread.Post(() =>
        {
            if (!_specUiReady || idx < 0 || idx >= BioLabAudioEngine.TrackTitles.Count) return;
            if (ScoreMovementSelector.SelectedIndex != idx)
            {
                _specUiReady = false;
                ScoreMovementSelector.SelectedIndex = idx;
                _workingGameDoc = _workingGameDoc with { Audio = _workingGameDoc.Audio with { TrackIndex = idx } };
                _specUiReady = true;
            }
        });
        BioLabAudioEngine.Shared.TrackChanged += OnTrackChanged;
        Closed += (_, _) => BioLabAudioEngine.Shared.TrackChanged -= OnTrackChanged;
    }

    private void PopulateMonitorDropdown()
    {
        var items = new List<string>();
        try
        {
            var screens = Screens?.All;
            if (screens is { Count: > 0 })
            {
                for (var i = 0; i < screens.Count; i++)
                {
                    var s = screens[i];
                    var primary = s.IsPrimary ? " · Primary" : "";
                    items.Add($"Monitor {i + 1} ({s.Bounds.Width}×{s.Bounds.Height}{primary})");
                }
            }
        }
        catch { }
        if (items.Count == 0) items.Add("Monitor 1 (Primary Display)");
        DisplayMonitorBox.ItemsSource = items;
    }

    private void LoadGameDocIntoControls(GameSettingsDocument doc)
    {
        _specUiReady = false;

        // Display
        DisplayModeBox.SelectedIndex = (int)doc.Display.DisplayMode;
        var monCount = (DisplayMonitorBox.ItemsSource as ICollection<string>)?.Count ?? 1;
        DisplayMonitorBox.SelectedIndex = Math.Clamp(doc.Display.MonitorIndex, 0, Math.Max(0, monCount - 1));
        var resIdx = Array.IndexOf(ResolutionChoices, doc.Display.Resolution);
        DisplayResolutionBox.SelectedIndex = resIdx >= 0 ? resIdx : 0;
        var fpsIdx = Array.IndexOf(GameplayFpsValues, doc.Display.GameplayFpsLimit);
        GameplayFpsBox.SelectedIndex = fpsIdx >= 0 ? fpsIdx : 0;
        var bgIdx = Array.IndexOf(BackgroundFpsValues, doc.Display.BackgroundFpsLimit);
        BackgroundFpsBox.SelectedIndex = bgIdx >= 0 ? bgIdx : 1;
        BrightnessSlider.Value = doc.Display.BrightnessPercent;
        BrightnessLabel.Text = $"{doc.Display.BrightnessPercent}%";

        // Graphics
        GraphicsPresetBox.SelectedIndex = (int)doc.Graphics.Preset;
        OrganicMicroscopy.IsChecked = doc.Graphics.OrganicMicroscopy;
        AmbientWaterMotion.IsChecked = doc.Graphics.AmbientWaterMotion;
        ShowShotImpactsPref.IsChecked = doc.Graphics.ShowShotImpacts;
        ShowVisionConesPref.IsChecked = doc.Graphics.ShowVisionCones;
        ShowDeathPoffsPref.IsChecked = doc.Graphics.ShowDeathPoffs;
        ShowResourceGaugesPref.IsChecked = doc.Graphics.ShowResourceGauges;
        ShowVignettePref.IsChecked = doc.Graphics.ShowVignette;

        // Audio
        MasterMuteToggle.IsChecked = doc.Audio.MasterMuted;
        MasterVolumeSlider.Value = Math.Round(doc.Audio.MasterVolume * 100);
        MasterVolumeLabel.Text = $"{Math.Round(doc.Audio.MasterVolume * 100):0}%";
        DynamicRangeBox.SelectedIndex = (int)doc.Audio.DynamicRange;
        AudioMonoToggle.IsChecked = doc.Audio.MonoAudio;
        MuteUnfocusedToggle.IsChecked = doc.Audio.MuteWhenUnfocused;
        ClassicalScoreEnabled.IsChecked = doc.Audio.MusicEnabled;
        MusicVolumeSlider.Value = Math.Round(doc.Audio.MusicVolume * 100);
        MusicVolumeLabel.Text = $"{Math.Round(doc.Audio.MusicVolume * 100):0}%";
        ScoreMovementSelector.SelectedIndex = Math.Clamp(doc.Audio.TrackIndex, 0, Math.Max(0, BioLabAudioEngine.TrackTitles.Count - 1));
        MusicPlaybackModeBox.SelectedIndex = (int)doc.Audio.PlaybackMode;
        SoundEffectsEnabled.IsChecked = doc.Audio.SfxEnabled;
        SfxVolumeSlider.Value = Math.Round(doc.Audio.SfxVolume * 100);
        SfxVolumeLabel.Text = $"{Math.Round(doc.Audio.SfxVolume * 100):0}%";
        AmbientEnabledToggle.IsChecked = doc.Audio.AmbientEnabled;
        AmbientVolumeSlider.Value = Math.Round(doc.Audio.AmbientVolume * 100);
        AmbientVolumeLabel.Text = $"{Math.Round(doc.Audio.AmbientVolume * 100):0}%";
        UiSoundsEnabledToggle.IsChecked = doc.Audio.UiSoundsEnabled;
        UiSoundsVolumeSlider.Value = Math.Round(doc.Audio.UiSoundsVolume * 100);
        UiSoundsVolumeLabel.Text = $"{Math.Round(doc.Audio.UiSoundsVolume * 100):0}%";

        // Mouse Controls
        PanSensitivitySlider.Value = Math.Round(doc.Mouse.PanSensitivity * 100);
        PanSensitivityLabel.Text = $"{doc.Mouse.PanSensitivity:0.0}x";
        ZoomSensitivitySlider.Value = Math.Round(doc.Mouse.ZoomSensitivity * 100);
        ZoomSensitivityLabel.Text = $"{doc.Mouse.ZoomSensitivity:0.0}x";
        InvertZoomToggle.IsChecked = doc.Mouse.InvertZoomScroll;
        InvertPanToggle.IsChecked = doc.Mouse.InvertPanDrag;

        // Interface (HUD)
        HudPresetBox.SelectedIndex = doc.Interface.HudPreset == HudPresetOption.Minimal ? 1 : 0;
        HudOpacitySlider.Value = doc.Interface.HudOpacityPercent;
        HudOpacityLabel.Text = $"{doc.Interface.HudOpacityPercent}%";
        UiScaleSlider.Value = doc.Interface.UiScalePercent;
        UiScaleLabel.Text = $"{doc.Interface.UiScalePercent}%";
        ShowTelemetryPillToggle.IsChecked = doc.Interface.ShowTelemetryPill;
        ShowToolsDrawerToggle.IsChecked = doc.Interface.ShowToolsDrawer;
        ShowInspectorDrawerToggle.IsChecked = doc.Interface.ShowInspectorDrawer;
        ShowContextualTipsToggle.IsChecked = doc.Interface.ShowContextualTips;
        PerfOverlayBox.SelectedIndex = (int)doc.Interface.PerfOverlay;
        PerfOverlayCornerBox.SelectedIndex = (int)doc.Interface.PerfOverlayCorner;
        var autoIdx = Array.IndexOf(AutoSaveMinuteValues, doc.Interface.AutoSaveMinutes);
        AutoSaveBox.SelectedIndex = autoIdx >= 0 ? autoIdx : 2;

        // Accessibility
        ColorblindModeBox.SelectedIndex = (int)doc.Accessibility.ColorblindMode;
        HighContrastToggle.IsChecked = doc.Accessibility.HighContrastMode;
        FontSizeBox.SelectedIndex = (int)doc.Accessibility.FontSize;
        DisableImpactFlashesToggle.IsChecked = doc.Accessibility.DisableImpactFlashes;
        DisableCellPulseToggle.IsChecked = doc.Accessibility.DisableCellPulse;
        DisableFluidShimmerToggle.IsChecked = doc.Accessibility.DisableFluidShimmer;
        AccessibilityMonoToggle.IsChecked = doc.Accessibility.MonoAudio;

        _specUiReady = true;
        RebuildKeyBindingsUi();
    }

    private void WireSpecControlEvents()
    {
        void MarkDirtyAndPreview(Func<GameSettingsDocument, GameSettingsDocument> updater, bool livePreview = true)
        {
            if (!_specUiReady) return;
            _workingGameDoc = updater(_workingGameDoc);
            RefreshDirtyState();
            if (livePreview)
                GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        }

        // Display (preview IMMEDIATELY on live Owner window, revert on Discard, and 15s confirm on Save)
        void PreviewDisplayChange(Func<DisplayPreferences, DisplayPreferences> updater)
        {
            MarkDirtyAndPreview(d => d with { Display = updater(d.Display) }, livePreview: true);
            if (Owner is Window ownerWindow && IsVisible && !IsHeadless())
                ApplyDisplayToWindow(ownerWindow, _workingGameDoc.Display);
        }
        DisplayModeBox.SelectionChanged += (_, _) => PreviewDisplayChange(disp => disp with { DisplayMode = (DisplayModeOption)Math.Max(0, DisplayModeBox.SelectedIndex) });
        DisplayMonitorBox.SelectionChanged += (_, _) => PreviewDisplayChange(disp => disp with { MonitorIndex = Math.Max(0, DisplayMonitorBox.SelectedIndex) });
        DisplayResolutionBox.SelectionChanged += (_, _) => PreviewDisplayChange(disp => disp with { Resolution = ResolutionChoices[Math.Clamp(DisplayResolutionBox.SelectedIndex, 0, ResolutionChoices.Length - 1)] });
        GameplayFpsBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Display = d.Display with { GameplayFpsLimit = GameplayFpsValues[Math.Clamp(GameplayFpsBox.SelectedIndex, 0, GameplayFpsValues.Length - 1)] } });
        BackgroundFpsBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Display = d.Display with { BackgroundFpsLimit = BackgroundFpsValues[Math.Clamp(BackgroundFpsBox.SelectedIndex, 0, BackgroundFpsValues.Length - 1)] } });
        BrightnessSlider.ValueChanged += (_, _) =>
        {
            var v = (int)Math.Round(BrightnessSlider.Value);
            BrightnessLabel.Text = $"{v}%";
            MarkDirtyAndPreview(d => d with { Display = d.Display with { BrightnessPercent = v } });
        };

        // Graphics Preset + sub-toggles
        GraphicsPresetBox.SelectionChanged += (_, _) =>
        {
            if (!_specUiReady || _syncingPreset) return;
            var chosen = (GraphicsPresetOption)Math.Max(0, GraphicsPresetBox.SelectedIndex);
            if (chosen == GraphicsPresetOption.Custom)
            {
                _workingGameDoc = _workingGameDoc with { Graphics = _workingGameDoc.Graphics with { Preset = GraphicsPresetOption.Custom } };
                RefreshDirtyState();
                GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
                return;
            }
            _syncingPreset = true;
            var preset = GraphicsPreferences.FromPreset(chosen);
            _workingGameDoc = _workingGameDoc with { Graphics = preset };
            LoadGameDocIntoControls(_workingGameDoc);
            _syncingPreset = false;
            RefreshDirtyState();
            GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        };
        void PushGfxSubToggle()
        {
            if (!_specUiReady || _syncingPreset) return;
            _syncingPreset = true;
            GraphicsPresetBox.SelectedIndex = (int)GraphicsPresetOption.Custom;
            _syncingPreset = false;
            MarkDirtyAndPreview(d => d with
            {
                Graphics = new GraphicsPreferences
                {
                    Preset = GraphicsPresetOption.Custom,
                    OrganicMicroscopy = OrganicMicroscopy.IsChecked == true,
                    AmbientWaterMotion = AmbientWaterMotion.IsChecked == true,
                    ShowShotImpacts = ShowShotImpactsPref.IsChecked == true,
                    ShowVisionCones = ShowVisionConesPref.IsChecked == true,
                    ShowDeathPoffs = ShowDeathPoffsPref.IsChecked == true,
                    ShowResourceGauges = ShowResourceGaugesPref.IsChecked == true,
                    ShowVignette = ShowVignettePref.IsChecked == true,
                },
            });
        }
        OrganicMicroscopy.IsCheckedChanged += (_, _) => PushGfxSubToggle();
        AmbientWaterMotion.IsCheckedChanged += (_, _) => PushGfxSubToggle();
        ShowShotImpactsPref.IsCheckedChanged += (_, _) => PushGfxSubToggle();
        ShowVisionConesPref.IsCheckedChanged += (_, _) => PushGfxSubToggle();
        ShowDeathPoffsPref.IsCheckedChanged += (_, _) => PushGfxSubToggle();
        ShowResourceGaugesPref.IsCheckedChanged += (_, _) => PushGfxSubToggle();
        ShowVignettePref.IsCheckedChanged += (_, _) => PushGfxSubToggle();

        // Audio (all live preview)
        MasterMuteToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MasterMuted = MasterMuteToggle.IsChecked == true } });
        MasterVolumeSlider.ValueChanged += (_, _) => { MasterVolumeLabel.Text = $"{MasterVolumeSlider.Value:0}%"; MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MasterVolume = (float)(MasterVolumeSlider.Value / 100.0) } }); };
        DynamicRangeBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { DynamicRange = (AudioDynamicRangeOption)Math.Max(0, DynamicRangeBox.SelectedIndex) } });
        AudioMonoToggle.IsCheckedChanged += (_, _) =>
        {
            var mono = AudioMonoToggle.IsChecked == true;
            if (_specUiReady && AccessibilityMonoToggle.IsChecked != mono) AccessibilityMonoToggle.IsChecked = mono;
            MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MonoAudio = mono }, Accessibility = d.Accessibility with { MonoAudio = mono } });
        };
        MuteUnfocusedToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MuteWhenUnfocused = MuteUnfocusedToggle.IsChecked == true } });
        ClassicalScoreEnabled.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MusicEnabled = ClassicalScoreEnabled.IsChecked == true } });
        MusicVolumeSlider.ValueChanged += (_, _) => { MusicVolumeLabel.Text = $"{MusicVolumeSlider.Value:0}%"; MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MusicVolume = (float)(MusicVolumeSlider.Value / 100.0) } }); };
        ScoreMovementSelector.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { TrackIndex = Math.Max(0, ScoreMovementSelector.SelectedIndex) } });
        MusicPlaybackModeBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { PlaybackMode = (MusicPlaybackMode)Math.Max(0, MusicPlaybackModeBox.SelectedIndex) } });
        SoundEffectsEnabled.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { SfxEnabled = SoundEffectsEnabled.IsChecked == true } });
        SfxVolumeSlider.ValueChanged += (_, _) => { SfxVolumeLabel.Text = $"{SfxVolumeSlider.Value:0}%"; MarkDirtyAndPreview(d => d with { Audio = d.Audio with { SfxVolume = (float)(SfxVolumeSlider.Value / 100.0) } }); };
        AmbientEnabledToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { AmbientEnabled = AmbientEnabledToggle.IsChecked == true } });
        AmbientVolumeSlider.ValueChanged += (_, _) => { AmbientVolumeLabel.Text = $"{AmbientVolumeSlider.Value:0}%"; MarkDirtyAndPreview(d => d with { Audio = d.Audio with { AmbientVolume = (float)(AmbientVolumeSlider.Value / 100.0) } }); };
        UiSoundsEnabledToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { UiSoundsEnabled = UiSoundsEnabledToggle.IsChecked == true } });
        UiSoundsVolumeSlider.ValueChanged += (_, _) => { UiSoundsVolumeLabel.Text = $"{UiSoundsVolumeSlider.Value:0}%"; MarkDirtyAndPreview(d => d with { Audio = d.Audio with { UiSoundsVolume = (float)(UiSoundsVolumeSlider.Value / 100.0) } }); };

        // Mouse
        PanSensitivitySlider.ValueChanged += (_, _) => { var v = PanSensitivitySlider.Value / 100.0; PanSensitivityLabel.Text = $"{v:0.0}x"; MarkDirtyAndPreview(d => d with { Mouse = d.Mouse with { PanSensitivity = v } }); };
        ZoomSensitivitySlider.ValueChanged += (_, _) => { var v = ZoomSensitivitySlider.Value / 100.0; ZoomSensitivityLabel.Text = $"{v:0.0}x"; MarkDirtyAndPreview(d => d with { Mouse = d.Mouse with { ZoomSensitivity = v } }); };
        InvertZoomToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Mouse = d.Mouse with { InvertZoomScroll = InvertZoomToggle.IsChecked == true } });
        InvertPanToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Mouse = d.Mouse with { InvertPanDrag = InvertPanToggle.IsChecked == true } });

        // Interface (HUD)
        HudPresetBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { HudPreset = (HudPresetOption)Math.Max(0, HudPresetBox.SelectedIndex) } });
        HudOpacitySlider.ValueChanged += (_, _) => { var v = (int)Math.Round(HudOpacitySlider.Value); HudOpacityLabel.Text = $"{v}%"; MarkDirtyAndPreview(d => d with { Interface = d.Interface with { HudOpacityPercent = v } }); };
        UiScaleSlider.ValueChanged += (_, _) => { var v = (int)Math.Round(UiScaleSlider.Value); UiScaleLabel.Text = $"{v}%"; MarkDirtyAndPreview(d => d with { Interface = d.Interface with { UiScalePercent = v } }); };
        ShowTelemetryPillToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { ShowTelemetryPill = ShowTelemetryPillToggle.IsChecked == true } });
        ShowToolsDrawerToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { ShowToolsDrawer = ShowToolsDrawerToggle.IsChecked == true } });
        ShowInspectorDrawerToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { ShowInspectorDrawer = ShowInspectorDrawerToggle.IsChecked == true } });
        ShowContextualTipsToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { ShowContextualTips = ShowContextualTipsToggle.IsChecked == true } });
        PerfOverlayBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { PerfOverlay = (PerfOverlayModeOption)Math.Max(0, PerfOverlayBox.SelectedIndex) } });
        PerfOverlayCornerBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { PerfOverlayCorner = (OverlayCornerOption)Math.Max(0, PerfOverlayCornerBox.SelectedIndex) } });
        AutoSaveBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Interface = d.Interface with { AutoSaveMinutes = AutoSaveMinuteValues[Math.Clamp(AutoSaveBox.SelectedIndex, 0, AutoSaveMinuteValues.Length - 1)] } });

        // Accessibility
        ColorblindModeBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { ColorblindMode = (ColorblindModeOption)Math.Max(0, ColorblindModeBox.SelectedIndex) } });
        HighContrastToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { HighContrastMode = HighContrastToggle.IsChecked == true } });
        FontSizeBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { FontSize = (UiFontSizeOption)Math.Max(0, FontSizeBox.SelectedIndex) } });
        DisableImpactFlashesToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { DisableImpactFlashes = DisableImpactFlashesToggle.IsChecked == true } });
        DisableCellPulseToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { DisableCellPulse = DisableCellPulseToggle.IsChecked == true } });
        DisableFluidShimmerToggle.IsCheckedChanged += (_, _) => MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { DisableFluidShimmer = DisableFluidShimmerToggle.IsChecked == true } });
        AccessibilityMonoToggle.IsCheckedChanged += (_, _) =>
        {
            var mono = AccessibilityMonoToggle.IsChecked == true;
            if (_specUiReady && AudioMonoToggle.IsChecked != mono) AudioMonoToggle.IsChecked = mono;
            MarkDirtyAndPreview(d => d with { Accessibility = d.Accessibility with { MonoAudio = mono }, Audio = d.Audio with { MonoAudio = mono } });
        };
    }

    private readonly Dictionary<Control, (string Title, string Body, string Badge)> _settingHelpByControl = new();
    private string? _lastDisplayedHelpTitle;

    private static readonly Dictionary<string, (string Title, string Body, string Badge)> SettingHelpByName = new(StringComparer.Ordinal)
    {
        // Tab 0: Display & Graphics — legacy & compatibility rows
        ["SuppressBuoyancy"] = ("Suppress Buoyancy Warning", "Hides the popup warning when buoyancy physics are enabled in worlds without gravity.", "Applies on Save"),
        ["VideoOff"] = ("Start With Graphics Off", "Launches new simulations paused from rendering so headless evolution runs at maximum cycle speed.", "Applies on Launch"),
        ["HideTray"] = ("Hide System Tray Icon", "Keeps Darwinbots Modern out of the Windows notification tray.", "Applies on Save"),
        ["GraphUpdates"] = ("Graph Refresh Interval", "Number of simulation cycles between live telemetry and population graph redraws. Higher values save CPU.", "Applies on Save"),
        ["KeepGraphsUpdatingOnClose"] = ("Keep Updating Graphs", "Automatically keeps background population graphs collecting data when you close their popup windows.", "Next Launch"),
        ["BodyCutoff"] = ("Body Cutoff", "Minimum body mass required before specialized reproduction or aging rules treat a cell as mature.", "Applies on Save"),
        ["GreedyEnforcement"] = ("Enforce Greedy Behavior Rules", "Restricts bots that try to bypass standard energy conservation rules in strict compatibility mode.", "Applies on Save"),
        ["NewSeed"] = ("Generate New Seed on Start", "Picks a fresh random world seed each time you launch a new pond so every run evolves differently.", "Applies on Launch"),
        ["NewSeedOnLoad"] = ("New Seed on Load Simulation", "Re-randomizes the RNG seed when loading an existing simulation file so events branch uniquely.", "Next Launch"),
        ["SafeMode"] = ("Safe-Mode Startup", "Starts Darwinbots Modern with conservative defaults and skips optional startup hooks.", "Next Launch"),
        ["FindBestWeight"] = ("Find Best Weighting", "Controls how 'Find Best' ranks lineages: 0 favors highest population, 100 balances both, 200 favors total energy.", "Applies on Save"),
        ["StartChloroplasts"] = ("Starting Chloroplasts", "Default chloroplast count given to newly spawned plant/autotroph organisms on the next launch.", "Next Launch"),
        ["MainDirectory"] = ("Main Working Directory", "Optional base folder used when browsing for bot DNA files, simulations, and league entrants.", "Applies on Save"),

        // Tab 1: Advanced Mutation
        ["Point2Enabled"] = ("Point2 Mutation", "Enables refined point mutations that alter single DNA values or instructions during reproduction.", "Applies on Save"),
        ["CopyError2Enabled"] = ("CopyError2 Mutation", "Enables enhanced copy-error mutations that duplicate, skip, or corrupt bases while copying DNA.", "Applies on Save"),
        ["AmplificationEnabled"] = ("Gene Amplification", "Allows whole DNA blocks or genes to duplicate during reproduction, fueling new traits.", "Applies on Save"),
        ["TranslocationEnabled"] = ("Translocation", "Allows segments of DNA to relocate to another position inside the genome during mutation.", "Applies on Save"),
        ["Delta2Enabled"] = ("Delta2 Self-Evolving Rates", "Lets each organism's own mutation rates slowly drift and evolve across generations.", "Applies on Save"),
        ["Delta2Interval"] = ("Delta2 Interval", "Cycle interval between Delta2 mutation-rate drift checks.", "Applies on Save"),
        ["NativeRateExponential"] = ("Rate Exponential Divisor", "Controls how steeply exponential mutation rate steps scale under native Delta2.", "Applies on Save"),
        ["NativeRateLinear"] = ("Rate Linear Range", "Linear step range added when native Delta2 adjusts a bot's mutation rate.", "Applies on Save"),
        ["NativeDistributionExponential"] = ("Distribution Exponential Divisor", "Controls exponential scaling of mutation distribution variance under native Delta2.", "Applies on Save"),
        ["NativeDistributionLinear"] = ("Distribution Linear Range", "Linear step range for adjusting mutation distribution spread.", "Applies on Save"),
        ["NativeRateChance"] = ("Rate Change Chance (%)", "Percentage chance that a Delta2 step alters the mutation rate itself.", "Applies on Save"),
        ["NativeDistributionChance"] = ("Distribution Change Chance (%)", "Percentage chance that a Delta2 step shifts the mutation type distribution.", "Applies on Save"),
        ["NativePreferenceStep"] = ("Type/Value Drift (%)", "Step size for shifting preference between mutating DNA instruction types vs. numeric values.", "Applies on Save"),
        ["NativeMaximumRate"] = ("Slowest Rate per DNA Base", "Upper cap on '1-in-N' base mutation interval so evolved rates never freeze completely.", "Applies on Save"),
        ["NormalizationEnabled"] = ("Normalize by DNA Length", "Scales mutation probability inversely with genome length so long DNA doesn't over-mutate.", "Applies on Save"),
        ["NormalizationDnaLength"] = ("Default Rate per DNA Base", "Reference DNA length used when normalizing mutation rates across species.", "Applies on Save"),
        ["OscillationMode"] = ("Oscillation Mode", "Cycles global mutation pressure smoothly (Sine) or abruptly (Square) between high and low phases.", "Applies on Save"),
        ["OscillationPeriod"] = ("High-Rate Cycles", "How many cycles the pond stays in the high-mutation phase during mutation oscillation.", "Applies on Save"),
        ["OscillationAmplitude"] = ("Low-Rate Cycles", "How many cycles the pond stays in the low-mutation stabilization phase.", "Applies on Save"),
        ["EpigeneticReset"] = ("Epigenetic Overload Reset", "Clears inherited epigenetic memory values if repeated amplification pushes them past the overload threshold.", "Applies on Save"),
        ["EpigeneticAmplification"] = ("Mutation Dose Exponent", "Exponent shaping how strongly cumulative mutation dose intensifies epigenetic drift.", "Applies on Save"),
        ["EpigeneticOverloadThreshold"] = ("Overload Threshold", "Maximum epigenetic accumulation allowed before triggering a memory reset.", "Applies on Save"),
        ["SaveAsTemporaryGene"] = ("Export Memory as Temporary Gene", "Writes inherited epigenetic memory slots into exported genomes as a temporary startup gene.", "Applies on Save"),
        ["CustomSimulationCostsButton"] = ("Custom Simulation Costs", "Opens the full standalone simulation energy-cost editor for fine-tuning metabolism.", "Dialog"),
        ["GlobalCostMultiplier"] = ("Global Cost Multiplier", "Master multiplier applied to every DNA, movement, combat, and upkeep energy cost in the pond.", "Applies on Save"),
        ["DnaNumber"] = ("DNA Number Cost", "Energy charged each cycle a cell pushes a literal number onto its RPN DNA stack.", "Applies on Save"),
        ["DnaDereference"] = ("DNA Dereference Cost", "Energy charged per memory-read (*sysvar) executed during DNA evaluation.", "Applies on Save"),
        ["DnaBasic"] = ("DNA Basic Math Cost", "Energy charged for basic arithmetic operators (add, sub, mult, div).", "Applies on Save"),
        ["DnaAdvanced"] = ("DNA Advanced Math Cost", "Energy charged for advanced operators (trig, sqrt, pyth, dist, angle).", "Applies on Save"),
        ["DnaBitwise"] = ("DNA Bitwise Cost", "Energy charged for bitwise operators (and, or, xor, bit shifts).", "Applies on Save"),
        ["DnaCondition"] = ("DNA Condition Cost", "Energy charged for comparison checks (<, >, =, !=) inside gene conditions.", "Applies on Save"),
        ["DnaLogic"] = ("DNA Logic Cost", "Energy charged for boolean logic combinators (and, or, not).", "Applies on Save"),
        ["DnaStore"] = ("DNA Store Cost", "Energy charged each time a gene writes a value to a sysvar or memory location.", "Applies on Save"),
        ["DnaFlow"] = ("DNA Flow Control Cost", "Energy charged for cond / start / else / stop gene flow commands.", "Applies on Save"),
        ["DnaUpkeep"] = ("DNA Upkeep Cost", "Per-cycle maintenance energy charged based on total genome length, rewarding lean DNA.", "Applies on Save"),
        ["DnaCopy"] = ("DNA Copy Cost", "Energy spent per base pair copied when a cell reproduces.", "Applies on Save"),
        ["MovementCost"] = ("Movement Cost", "Energy cost per unit of thruster acceleration (.up / .dn / .sx / .dx).", "Applies on Save"),
        ["RotationCost"] = ("Rotation Cost", "Energy cost for turning body orientation (.aimsx / .aimdx).", "Applies on Save"),
        ["TieFormationCost"] = ("Tie Formation Cost", "Energy spent firing and anchoring a new physical tie to another cell.", "Applies on Save"),
        ["ShotFormationCost"] = ("Shot Formation Cost", "Base energy cost charged whenever a cell fires any projectile shot.", "Applies on Save"),
        ["VenomCost"] = ("Venom Cost", "Energy spent synthesizing venom reserves used to scramble enemy memory.", "Applies on Save"),
        ["PoisonCost"] = ("Poison Cost", "Energy spent synthesizing defensive poison reserves against energy feeders.", "Applies on Save"),
        ["SlimeCost"] = ("Slime Cost", "Energy spent secreting protective anti-tie / anti-virus slime gel.", "Applies on Save"),
        ["ShellCost"] = ("Shell Cost", "Energy spent growing chitin armor plates that deflect feeding shots.", "Applies on Save"),
        ["BodyUpkeep"] = ("Body Upkeep Cost", "Per-cycle metabolic cost proportional to cell body size.", "Applies on Save"),
        ["ChloroplastConstructionCost"] = ("Chloroplast Construction Cost", "Energy cost to build new chloroplasts for photosynthesis.", "Applies on Save"),
        ["VirusCost"] = ("Virus Cost", "Energy cost to package and fire a viral gene shot.", "Applies on Save"),
        ["AgeBase"] = ("Age Base Cost", "Baseline metabolic energy penalty applied once a cell passes Age Start.", "Applies on Save"),
        ["AgeStart"] = ("Age Start Cycle", "Cell age (in cycles) at which senescence aging costs begin.", "Applies on Save"),
        ["AgeLinearEnabled"] = ("Linear Age Cost", "Enables aging cost that climbs steadily every cycle past Age Start.", "Applies on Save"),
        ["AgeLinear"] = ("Age Linear Rate", "Extra energy drained per cycle of age once linear aging is enabled.", "Applies on Save"),
        ["AgeLogarithmic"] = ("Age Logarithmic Cost", "Soft logarithmic aging cost that ramps gradually for very old organisms.", "Applies on Save"),
        ["DynamicMultiplier"] = ("Dynamic Cost Multiplier", "Starting multiplier for auto-balancing energy costs based on live population.", "Applies on Save"),
        ["DynamicAllRobots"] = ("Apply Dynamic Cost to All", "Includes plants/vegetables as well as animals when scaling dynamic costs.", "Applies on Save"),
        ["DynamicTargetPopulation"] = ("Dynamic Target Population", "Ideal pond population size that dynamic costs try to maintain automatically.", "Applies on Save"),
        ["DynamicUpperRangePercent"] = ("Above Target (%)", "Population buffer above target before dynamic costs begin rising.", "Applies on Save"),
        ["DynamicLowerRangePercent"] = ("Below Target (%)", "Population buffer below target before dynamic costs begin relaxing.", "Applies on Save"),
        ["DynamicSensitivity"] = ("Dynamic Sensitivity", "How quickly dynamic costs react when population drifts away from target.", "Applies on Save"),
        ["DynamicAllowNegative"] = ("Allow Negative Dynamic Costs", "Permits dynamic costs to turn into energy rebates during severe population crashes.", "Applies on Save"),
        ["DynamicLowerZeroThreshold"] = ("Lower Zero Threshold", "Population floor below which dynamic costs drop straight to zero to prevent extinction.", "Applies on Save"),
        ["DynamicLowerReinstateThreshold"] = ("Lower Reinstate Threshold", "Population recovery point at which dynamic costs switch back on.", "Applies on Save"),

        // Tab 2: League
        ["DisqualificationRule"] = ("Disqualification Rule", "Selects F2 (standard combat) or F3 (strict classic) legality checks during league matches and contests.", "Applies on Save"),
        ["RecognitionFudging"] = ("F1 Recognition Fudging", "Masks rival species signatures (Eyes Only or All Methods) to keep classic F1 league duels fair.", "Applies on Save"),
        ["LeagueOfflineOwned"] = ("Offline League Controls", "Confirms league brackets, ladders, and deterministic replays run locally offline.", "Read-Only"),

        // Tab 3: Evolution
        ["EnableStagedEvolution"] = ("Staged Evolution", "Runs automated multi-stage survival and Zerobot evolution challenges that gradually raise selection pressure.", "Applies on Save"),
        ["EvolutionMode"] = ("Evolution Mode", "Chooses the staged evolution challenge format (such as SimpleSurvival or Zerobot progression).", "Applies on Save"),
        ["SourceBot"] = ("Source Bot", "Optional founder DNA filename used as the starting organism when a staged evolution run initializes.", "Applies on Save"),
        ["StageLength"] = ("Reduction Unit (LFOR)", "Controls how much resource availability or competition tightens each time the population clears a stage.", "Applies on Save"),
        ["CycleLength"] = ("Baseline Hide Interval", "Minimum number of simulation cycles between staged evolution baseline evaluations and hide checks.", "Applies on Save"),
        ["AutoGraphs"] = ("Create Graphs Automatically", "Opens live population and energy trend charts automatically when an evolution run starts.", "Applies on Save"),
        ["NormalizeDnaSize"] = ("Normalize DNA Size", "Keeps mutation rates normalized as evolving Zerobot or survival genomes grow or shrink.", "Applies on Save"),
        ["ZerobotInitialDnaLength"] = ("Zerobot Initial DNA Length", "Starting number of blank base pairs generated for each newly seeded Zerobot founder.", "Applies on Save"),

        // Tab 4: Audio test buttons
        ["TestBirthSfxButton"] = ("Test Birth Chime", "Plays the soft aquatic birth harmonic through the Pond SFX bus so you can dial in volume.", "Live Preview"),
        ["TestTieSfxButton"] = ("Test Tie Pluck", "Plays the organic vascular tie-latch pluck sound through the Pond SFX bus.", "Live Preview"),
        ["TestMutationSfxButton"] = ("Test Mutation Sparkle", "Plays the crystalline mutation arpeggio through the Pond SFX bus.", "Live Preview"),
        ["TestUiSfxButton"] = ("Test UI Click", "Plays the wet-lab glass UI click through the UI Sounds bus.", "Live Preview"),

        // Tab 5: Controls
        ["ResetBindingsButton"] = ("Reset Keybindings", "Restores all Primary and Secondary keyboard shortcuts to their factory defaults.", "Applies Live"),

        // Tab 6: Interface (HUD) checkboxes
        ["ShowTelemetryPillToggle"] = ("Population and speed", "Shows live population and cycles per second. Wide windows also show the cycle number.", "Applies Live"),
        ["ShowToolsDrawerToggle"] = ("Pond tool shelf", "Show the tools under the pond. You can also bring them back from the Lab.", "Applies Live"),
        ["ShowInspectorDrawerToggle"] = ("Cell inspector", "Click a cell to see its energy, active genes, family and gene card.", "Applies Live"),
        ["ShowContextualTipsToggle"] = ("Contextual Tooltips & Tips", "Displays helpful plain-English hints when hovering controls, tools, and DNA blocks.", "Applies Live"),

        // Footer buttons
        ["ResetTabButton"] = ("Reset Current Tab", "Resets only the settings on the currently open tab back to their defaults (asks for confirmation).", "Confirmation"),
        ["ResetAllButton"] = ("Reset All Settings", "Resets every Game Settings tab — Display, Graphics, Audio, Controls, HUD, and Accessibility — to defaults.", "Confirmation"),
        ["CancelButton"] = ("Cancel", "Discards unsaved previews and restores your previous settings before closing.", "Reverts Preview"),
        ["ApplyButton"] = ("Save Settings", "Keeps your choices for every pond. If you change the display, confirm it within 15 seconds.", "Persists to Disk"),
    };

    private static readonly (string Title, string Body, string Badge)[] TabOverviewHelp =
    [
        ("Display & Graphics", "Configure display mode, monitor, resolution, FPS caps, dish brightness, microscopy fidelity, and simulation display rules. Hover any row to inspect it.", "Display · GPU"),
        ("Advanced Mutation & Costs", "Fine-tune Point2/CopyError2/Delta2 mutation mechanics, oscillation phases, epigenetic memory, and Rust simulation energy costs. Hover any row to inspect it.", "Simulation Rules"),
        ("League & Contest Rules", "Configure F1/F2/F3 disqualification rules and species recognition fudging for deterministic arena battles. Hover any row to inspect it.", "League Contract"),
        ("Staged Evolution & Zerobots", "Configure staged survival progression, LFOR reduction steps, baseline intervals, and initial Zerobot DNA length. Hover any row to inspect it.", "Evolution Lab"),
        ("Audio Mix & Classical Score", "Balance Master, Chamber Music, Pond SFX, Ambient Hush, and UI Sounds independently with live preview and dynamic range modes.", "Applies Live"),
        ("Controls & Keybindings", "Tune camera pan/zoom feel and customize Primary & Secondary keyboard shortcuts with automatic duplicate conflict swapping.", "Applies Live"),
        ("Interface (HUD) & Telemetry", "Adjust the size and opacity of the controls, choose which tools to show and set the autosave interval.", "Applies Live"),
        ("Accessibility & Comfort", "Enable colorblind-safe palettes, high-contrast outlines, larger UI text, photosensitivity/reduced-motion filters, and mono audio.", "Applies Live"),
    ];

    private void ShowSettingHelp(string title, string body, string badge)
    {
        if (string.Equals(_lastDisplayedHelpTitle, title, StringComparison.Ordinal))
            return;
        _lastDisplayedHelpTitle = title;
        DescTitle.Text = title;
        DescBody.Text = body;
        DescImpactBadge.Text = badge;
    }

    private static bool TryParseHelpTag(object? tag, out (string Title, string Body, string Badge) meta)
    {
        if (tag is string s && s.Contains('|'))
        {
            var parts = s.Split('|');
            if (parts.Length >= 2)
            {
                meta = (parts[0], parts[1], parts.Length >= 3 ? parts[2] : "Applies Live");
                return true;
            }
        }
        meta = default;
        return false;
    }

    private void WireDescriptionHoverHandlers()
    {
        _settingHelpByControl.Clear();

        void RegisterControlAndRow(Control control, (string Title, string Body, string Badge) meta)
        {
            _settingHelpByControl[control] = meta;

            // Also map the enclosing single-setting row Grid (if any) and give it a transparent
            // hit-test background so hovering the label or blank middle gap updates Setting Details.
            if (control.Parent is Grid rowGrid && rowGrid.ColumnDefinitions.Count >= 2 && rowGrid.RowDefinitions.Count <= 1)
            {
                rowGrid.Background ??= Brushes.Transparent;
                _settingHelpByControl.TryAdd(rowGrid, meta);
            }
        }

        // Walk the full LOGICAL tree (includes all 8 tabs even before they are visited!)
        foreach (var control in this.GetLogicalDescendants().OfType<Control>())
        {
            if (TryParseHelpTag(control.Tag, out var tagMeta))
            {
                RegisterControlAndRow(control, tagMeta);
            }
            else if (!string.IsNullOrEmpty(control.Name) && SettingHelpByName.TryGetValue(control.Name, out var dictMeta))
            {
                RegisterControlAndRow(control, dictMeta);
            }
        }

        // Bubbling PointerMoved + GotFocus on the window guarantees hover & focus work across
        // every tab, including lazily realized TabItems, SettingSlider inner controls, and dynamic keybind rows.
        void InspectSource(object? source)
        {
            if (source is not Visual visual) return;
            for (Visual? cur = visual; cur is not null; cur = cur.GetVisualParent())
            {
                if (cur is Control c)
                {
                    if (_settingHelpByControl.TryGetValue(c, out var meta))
                    {
                        ShowSettingHelp(meta.Title, meta.Body, meta.Badge);
                        return;
                    }
                    if (TryParseHelpTag(c.Tag, out var tagMeta))
                    {
                        ShowSettingHelp(tagMeta.Title, tagMeta.Body, tagMeta.Badge);
                        return;
                    }
                }
            }
        }

        AddHandler(InputElement.PointerMovedEvent, (_, e) => InspectSource(e.Source), RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(InputElement.GotFocusEvent, (_, e) => InspectSource(e.Source), RoutingStrategies.Bubble, handledEventsToo: true);

        Tabs.SelectionChanged += (_, _) =>
        {
            var idx = Tabs.SelectedIndex;
            if (idx >= 0 && idx < TabOverviewHelp.Length)
            {
                var overview = TabOverviewHelp[idx];
                ShowSettingHelp(overview.Title, overview.Body, overview.Badge);
            }
        };
    }

    private void SetDirty(bool dirty)
    {
        _hasUnsavedGameChanges = dirty;
        UnsavedBadge.IsVisible = dirty;
    }

    private void RebuildKeyBindingsUi()
    {
        KeyBindingsRows.Children.Clear();
        string? lastCategory = null;
        foreach (var entry in _workingGameDoc.KeyBindings)
        {
            if (entry.Category != lastCategory)
            {
                lastCategory = entry.Category;
                KeyBindingsRows.Children.Add(new TextBlock
                {
                    Text = entry.Category.ToUpperInvariant(),
                    FontSize = 10.5,
                    FontWeight = FontWeight.SemiBold,
                    LetterSpacing = 1.2,
                    Foreground = new SolidColorBrush(Color.Parse("#86C7BA")),
                    Margin = new Thickness(0, lastCategory == "Playback" ? 0 : 8, 0, 2),
                });
            }

            Button MakeBindBtn(bool secondary, string text)
            {
                var isCap = _capturingBinding is { } cap && cap.Id == entry.Id && cap.Secondary == secondary;
                var btn = new Button
                {
                    Content = isCap ? "Press key…" : text,
                    MinWidth = 104,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    FontFamily = DesktopFonts.Inspector,
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 11,
                    Background = new SolidColorBrush(Color.Parse(isCap ? "#365753" : "#2B343B")),
                    BorderBrush = new SolidColorBrush(Color.Parse(isCap ? "#7ED0C1" : "#51616D")),
                    Foreground = new SolidColorBrush(Color.Parse(text == "Unbound" && !isCap ? "#889BA5" : "#EDF3F6")),
                };
                var id = entry.Id;
                btn.Click += (_, _) =>
                {
                    _capturingBinding = (id, secondary);
                    KeyBindingPrompt.Text = $"Listening for {(secondary ? "Secondary" : "Primary")} key for '{entry.Action}'… Esc cancels, Del clears.";
                    RebuildKeyBindingsUi();
                };
                return btn;
            }

            var primaryBtn = MakeBindBtn(false, entry.PrimaryGesture);
            var secondaryBtn = MakeBindBtn(true, entry.SecondaryGesture);
            Grid.SetColumn(primaryBtn, 1);
            Grid.SetColumn(secondaryBtn, 2);

            var row = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#2B333A")),
                BorderBrush = new SolidColorBrush(Color.Parse("#44525C")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 5),
                Tag = $"Keybind: {entry.Action}|Category: {entry.Category}. Primary: {entry.PrimaryGesture} · Secondary: {entry.SecondaryGesture}. Click either slot to rebind, press Escape to cancel, or Delete / Backspace to clear.|Applies Live · Auto-Swap",
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
                    ColumnSpacing = 6,
                    Children =
                    {
                        new TextBlock { Text = entry.Action, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 },
                        primaryBtn,
                        secondaryBtn,
                    },
                },
            };
            KeyBindingsRows.Children.Add(row);
        }
    }

    private void GlobalSettingsWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_capturingBinding is { } cap)
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
                return;

            if (e.Key == Key.Escape)
            {
                _capturingBinding = null;
                KeyBindingPrompt.Text = "Rebind cancelled.";
                RebuildKeyBindingsUi();
                e.Handled = true;
                return;
            }

            var newKey = e.Key is Key.Delete or Key.Back ? Key.None : e.Key;
            var mods = newKey == Key.None ? KeyModifiers.None : e.KeyModifiers;
            var swapped = GamePreferences.SetBinding(cap.Id, cap.Secondary, newKey, mods, persist: false);
            _workingGameDoc = GamePreferences.Snapshot;
            RefreshDirtyState();
            BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.7f);
            _capturingBinding = null;
            KeyBindingPrompt.Text = newKey == Key.None
                ? "Binding cleared."
                : swapped is not null
                    ? $"Updated binding (resolved conflict with '{swapped}')."
                    : "Key binding updated.";
            RebuildKeyBindingsUi();
            e.Handled = true;
            return;
        }

        // Q / E keyboard tab navigation (outside text inputs)
        if (FocusManager?.GetFocusedElement() is not TextBox && e.KeyModifiers == KeyModifiers.None)
        {
            if (e.Key == Key.Q)
            {
                ChangeTab(-1);
                e.Handled = true;
            }
            else if (e.Key == Key.E)
            {
                ChangeTab(1);
                e.Handled = true;
            }
        }
    }

    private void CaptureInitialBaselines()
    {
        _initialGameDocJson = GamePreferences.SerializeToJson(_initialGameDoc);
        _initialLegacySettingsJson = System.Text.Json.JsonSerializer.Serialize(ReadSettings());
    }

    private void RefreshDirtyState()
    {
        var dirty = !string.Equals(GamePreferences.SerializeToJson(_workingGameDoc), _initialGameDocJson, StringComparison.Ordinal)
            || !string.Equals(System.Text.Json.JsonSerializer.Serialize(ReadSettings()), _initialLegacySettingsJson, StringComparison.Ordinal);
        SetDirty(dirty);
    }

    private async Task<bool> TryCommitAndSaveAsync()
    {
        var displayChanged = _workingGameDoc.Display.DisplayMode != _initialGameDoc.Display.DisplayMode
            || _workingGameDoc.Display.MonitorIndex != _initialGameDoc.Display.MonitorIndex
            || _workingGameDoc.Display.Resolution != _initialGameDoc.Display.Resolution;

        if (displayChanged && Owner is Window ownerWindow && IsVisible && !IsHeadless())
        {
            var prevDisplay = _initialGameDoc.Display;
            ApplyDisplayToWindow(ownerWindow, _workingGameDoc.Display);
            var kept = await ShowDisplayRevertCountdownAsync();
            if (!kept)
            {
                _workingGameDoc = _workingGameDoc with { Display = prevDisplay };
                ApplyDisplayToWindow(ownerWindow, prevDisplay);
                LoadGameDocIntoControls(_workingGameDoc);
                GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
                RefreshDirtyState();
                return false;
            }
        }

        if (!GamePreferences.TryApplyDocument(_workingGameDoc, persist: true, out var saveError))
        {
            var msg = $"Could not save game-settings.json: {saveError}";
            ShowSettingHelp("Save Failed", msg, "Save Error");
            if (!IsHeadless())
                await ShowSaveErrorDialogAsync(msg);
            return false;
        }

        Settings = _playerSettings ? _originalSettings : ReadSettings();
        _initialGameDoc = _workingGameDoc;
        CaptureInitialBaselines();
        RefreshDirtyState();
        Accepted = true;
        return true;
    }

    private async Task ShowSaveErrorDialogAsync(string message)
    {
        var dialog = new Window
        {
            Title = "Could Not Save Settings",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#2C343A")),
        };
        var ok = new Button { Content = "OK", IsDefault = true };
        ok.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = "Failed to save settings to disk.", FontSize = 15, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#F09DA7")) },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok } },
            },
        };
        await dialog.ShowDialog(this);
    }

    private async void Apply_Click(object? sender, RoutedEventArgs e)
    {
        if (!await TryCommitAndSaveAsync()) return;
        _bypassCloseGuard = true;
        Close();
    }

    private void WireLegacyDirtyTracking()
    {
        // Exclude controls on MainTab already managed by _workingGameDoc events so we don't double-wire.
        var specControls = new HashSet<Control>
        {
            DisplayModeBox, DisplayMonitorBox, DisplayResolutionBox, GameplayFpsBox, BackgroundFpsBox,
            BrightnessSlider, GraphicsPresetBox, OrganicMicroscopy, AmbientWaterMotion,
            ShowShotImpactsPref, ShowVisionConesPref, ShowDeathPoffsPref, ShowResourceGaugesPref, ShowVignettePref,
        };
        foreach (var tab in new[] { MainTab, AdvancedMutationTab, LeagueTab, EvolutionTab })
        {
            foreach (var ctrl in tab.GetLogicalDescendants().OfType<Control>())
            {
                if (specControls.Contains(ctrl)) continue;
                if (ctrl is Controls.SettingSlider slider)
                    slider.ValueChanged += (_, _) => { if (_specUiReady) RefreshDirtyState(); };
                else if (ctrl is TextBox tb)
                    tb.TextChanged += (_, _) => { if (_specUiReady) RefreshDirtyState(); };
                else if (ctrl is CheckBox cb)
                    cb.IsCheckedChanged += (_, _) => { if (_specUiReady) RefreshDirtyState(); };
                else if (ctrl is ComboBox combo)
                    combo.SelectionChanged += (_, _) => { if (_specUiReady) RefreshDirtyState(); };
            }
        }
    }

    private void RevertLivePreviews()
    {
        Settings = _originalSettings;
        GamePreferences.ApplyDocument(_initialGameDoc, persist: false);
        if (Owner is Window ownerWindow && IsVisible && !IsHeadless())
            ApplyDisplayToWindow(ownerWindow, _initialGameDoc.Display);
    }

    private void NextTrack_Click(object? sender, RoutedEventArgs e)
    {
        var next = BioLabAudioEngine.Shared.NextTrack();
        _specUiReady = false;
        ScoreMovementSelector.SelectedIndex = Math.Clamp(next, 0, Math.Max(0, BioLabAudioEngine.TrackTitles.Count - 1));
        _specUiReady = true;
        _workingGameDoc = _workingGameDoc with { Audio = _workingGameDoc.Audio with { TrackIndex = next } };
        RefreshDirtyState();
        GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
    }

    private async void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardIfDirtyAsync()) return;
        if (!Accepted) RevertLivePreviews();
        _bypassCloseGuard = true;
        Close();
    }

    private async void GlobalSettingsWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_bypassCloseGuard) return;
        RefreshDirtyState();
        if (!_hasUnsavedGameChanges) return;
        e.Cancel = true;
        if (await ConfirmDiscardIfDirtyAsync())
        {
            if (!Accepted) RevertLivePreviews();
            _bypassCloseGuard = true;
            Close();
        }
    }

    private async Task<bool> ConfirmDiscardIfDirtyAsync()
    {
        RefreshDirtyState();
        if (!_hasUnsavedGameChanges || IsHeadless()) return true;

        var dialog = new Window
        {
            Title = "Unsaved Changes",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#2C343A")),
        };
        var choice = "cancel";
        var cancelBtn = new Button { Content = "Keep Editing", IsCancel = true };
        var discardBtn = new Button { Content = "Discard Changes" };
        var saveBtn = new Button
        {
            Content = "Save & Apply",
            IsDefault = true,
            Background = new SolidColorBrush(Color.Parse("#46966F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#69BA92")),
            Foreground = new SolidColorBrush(Color.Parse("#F5FAF7")),
            FontWeight = FontWeight.SemiBold,
        };
        cancelBtn.Click += (_, _) => { choice = "cancel"; dialog.Close(); };
        discardBtn.Click += (_, _) => { choice = "discard"; dialog.Close(); };
        saveBtn.Click += (_, _) => { choice = "save"; dialog.Close(); };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = "You have unsaved settings changes.", FontSize = 15, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Save your changes before closing, or discard them and revert live previews?", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#BDCAD2")) },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancelBtn, discardBtn, saveBtn } },
            },
        };
        await dialog.ShowDialog(this);
        if (choice == "save")
            return await TryCommitAndSaveAsync();
        return choice == "discard";
    }

    private async Task<bool> ShowDisplayRevertCountdownAsync()
    {
        var remaining = 15;
        var kept = false;
        var countdownText = new TextBlock
        {
            Text = $"Keep these display changes? Automatically reverting in {remaining}s…",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#D0DCE2")),
        };
        var dialog = new Window
        {
            Title = "Keep Display Settings?",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#2C343A")),
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            remaining--;
            if (remaining <= 0)
            {
                timer.Stop();
                dialog.Close();
            }
            else
            {
                countdownText.Text = $"Keep these display changes? Automatically reverting in {remaining}s…";
            }
        };
        var revertBtn = new Button { Content = "Revert Now", IsCancel = true };
        var keepBtn = new Button
        {
            Content = "Keep Changes",
            IsDefault = true,
            Background = new SolidColorBrush(Color.Parse("#46966F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#69BA92")),
            Foreground = new SolidColorBrush(Color.Parse("#F5FAF7")),
            FontWeight = FontWeight.SemiBold,
        };
        revertBtn.Click += (_, _) => { kept = false; timer.Stop(); dialog.Close(); };
        keepBtn.Click += (_, _) => { kept = true; timer.Stop(); dialog.Close(); };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = "Confirm Display Changes", FontSize = 16, FontWeight = FontWeight.Bold },
                countdownText,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { revertBtn, keepBtn } },
            },
        };
        timer.Start();
        await dialog.ShowDialog(this);
        timer.Stop();
        return kept;
    }

    public static void ApplyDisplayToWindow(Window target, DisplayPreferences display)
    {
        try
        {
            var screens = target.Screens?.All;
            Avalonia.Platform.Screen? mon = null;
            if (screens is { Count: > 0 } && display.MonitorIndex >= 0 && display.MonitorIndex < screens.Count)
                mon = screens[display.MonitorIndex];

            if (mon is not null)
            {
                if (target.WindowState != WindowState.Normal)
                    target.WindowState = WindowState.Normal;
                target.Position = new PixelPoint(mon.WorkingArea.X + 40, mon.WorkingArea.Y + 40);
            }

            switch (display.DisplayMode)
            {
                case DisplayModeOption.Fullscreen:
                    target.WindowState = WindowState.FullScreen;
                    break;
                case DisplayModeOption.BorderlessWindowed:
                    target.WindowState = WindowState.Maximized;
                    break;
                case DisplayModeOption.Windowed:
                    target.WindowState = WindowState.Normal;
                    if (display.Resolution != "Native" && display.Resolution.Split('x') is [var wStr, var hStr]
                        && int.TryParse(wStr, out var w) && int.TryParse(hStr, out var h))
                    {
                        target.Width = Math.Clamp(w, 800, 3840);
                        target.Height = Math.Clamp(h, 600, 2160);
                    }
                    else if (mon is not null)
                    {
                        var scale = Math.Max(1.0, mon.Scaling);
                        target.Width = Math.Clamp(Math.Round(mon.WorkingArea.Width / scale * 0.85), 960, 1600);
                        target.Height = Math.Clamp(Math.Round(mon.WorkingArea.Height / scale * 0.85), 680, 1000);
                    }
                    else
                    {
                        target.Width = 1280;
                        target.Height = 820;
                    }
                    break;
            }
        }
        catch { }
    }

    private async void ResetTab_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmResetAsync("Reset this tab's settings to default values?")) return;
        var def = new GameSettingsDocument();
        var legacyDef = new GlobalSettings();
        _specUiReady = false;
        switch (Tabs.SelectedIndex)
        {
            case 0:
                _workingGameDoc = _workingGameDoc with { Display = def.Display, Graphics = def.Graphics };
                if (!_playerSettings) PopulateMain(legacyDef.Main);
                if (Owner is Window ownerWindow && IsVisible && !IsHeadless())
                    ApplyDisplayToWindow(ownerWindow, _workingGameDoc.Display);
                break;
            case 1:
                PopulateAdvancedMutation(legacyDef.AdvancedMutation);
                PopulateCosts(legacyDef.Costs);
                break;
            case 2:
                PopulateLeague(legacyDef.League);
                break;
            case 3:
                PopulateEvolution(legacyDef.Evolution);
                break;
            case 4:
                _workingGameDoc = _workingGameDoc with { Audio = def.Audio, Accessibility = _workingGameDoc.Accessibility with { MonoAudio = def.Audio.MonoAudio } };
                break;
            case 5:
                _workingGameDoc = _workingGameDoc with { Mouse = def.Mouse, KeyBindings = def.KeyBindings };
                break;
            case 6:
                _workingGameDoc = _workingGameDoc with { Interface = def.Interface };
                break;
            case 7:
                _workingGameDoc = _workingGameDoc with { Accessibility = def.Accessibility, Audio = _workingGameDoc.Audio with { MonoAudio = def.Accessibility.MonoAudio } };
                break;
        }
        LoadGameDocIntoControls(_workingGameDoc);
        GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        RefreshDirtyState();
    }

    private async void ResetAll_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmResetAsync("Reset ALL game settings (display, graphics, audio, keybindings, HUD, and accessibility) to defaults?")) return;
        _workingGameDoc = new GameSettingsDocument();
        _specUiReady = false;
        if (!_playerSettings) Populate(new GlobalSettings());
        LoadGameDocIntoControls(_workingGameDoc);
        GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        if (Owner is Window ownerWindow && IsVisible && !IsHeadless())
            ApplyDisplayToWindow(ownerWindow, _workingGameDoc.Display);
        RefreshDirtyState();
    }

    private async Task<bool> ConfirmResetAsync(string message)
    {
        if (IsHeadless()) return true;
        var confirmed = false;
        var dialog = new Window
        {
            Title = "Reset Settings",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#2C343A")),
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var ok = new Button
        {
            Content = "Reset",
            IsDefault = true,
            Background = new SolidColorBrush(Color.Parse("#A44A44")),
            Foreground = Brushes.White,
            FontWeight = FontWeight.SemiBold,
        };
        cancel.Click += (_, _) => dialog.Close();
        ok.Click += (_, _) => { confirmed = true; dialog.Close(); };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, ok } },
            },
        };
        await dialog.ShowDialog(this);
        return confirmed;
    }

    private void ResetBindings_Click(object? sender, RoutedEventArgs e)
    {
        _capturingBinding = null;
        _workingGameDoc = _workingGameDoc with { KeyBindings = GamePreferences.CreateDefaultBindings() };
        GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        RefreshDirtyState();
        BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 0.7f);
        KeyBindingPrompt.Text = "Key bindings restored to defaults.";
        RebuildKeyBindingsUi();
    }

    private void TestBirthSfx_Click(object? sender, RoutedEventArgs e) => BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Birth, volume: 1.0f);
    private void TestTieSfx_Click(object? sender, RoutedEventArgs e) => BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.TieCreated, volume: 1.0f);
    private void TestMutationSfx_Click(object? sender, RoutedEventArgs e) => BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Mutation, volume: 1.0f);
    private void TestUiSfx_Click(object? sender, RoutedEventArgs e) => BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.CellSelect, volume: 1.0f);

    private static bool IsHeadless() => AppDomain.CurrentDomain.GetAssemblies()
        .Any(a => a.GetName().Name?.StartsWith("Avalonia.Headless", StringComparison.OrdinalIgnoreCase) == true);
}
