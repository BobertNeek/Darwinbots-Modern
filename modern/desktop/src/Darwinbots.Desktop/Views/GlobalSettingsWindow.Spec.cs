using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private GameSettingsDocument _initialGameDoc = GamePreferences.Snapshot;
    private GameSettingsDocument _workingGameDoc = GamePreferences.Snapshot;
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
        ConfigPathHint.Text = GamePreferences.ConfigFilePath;

        PopulateMonitorDropdown();
        DisplayResolutionBox.ItemsSource = ResolutionChoices;
        ScoreMovementSelector.ItemsSource = BioLabAudioEngine.MovementTitles;

        LoadGameDocIntoControls(_workingGameDoc);
        WireSpecControlEvents();
        WireDescriptionHoverHandlers();
        Closing += GlobalSettingsWindow_Closing;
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
        BioLabHudDefault.IsChecked = doc.Graphics.BioLabHudByDefault;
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
        ScoreMovementSelector.SelectedIndex = Math.Clamp(doc.Audio.MovementIndex, 0, Math.Max(0, BioLabAudioEngine.MovementTitles.Count - 1));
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
        HudPresetBox.SelectedIndex = (int)doc.Interface.HudPreset;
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
            SetDirty(true);
            if (livePreview)
                GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        }

        // Display (heavy display changes require Apply + 15s confirm; FPS/brightness live)
        DisplayModeBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Display = d.Display with { DisplayMode = (DisplayModeOption)Math.Max(0, DisplayModeBox.SelectedIndex) } }, livePreview: false);
        DisplayMonitorBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Display = d.Display with { MonitorIndex = Math.Max(0, DisplayMonitorBox.SelectedIndex) } }, livePreview: false);
        DisplayResolutionBox.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Display = d.Display with { Resolution = ResolutionChoices[Math.Clamp(DisplayResolutionBox.SelectedIndex, 0, ResolutionChoices.Length - 1)] } }, livePreview: false);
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
            if (chosen == GraphicsPresetOption.Custom) return;
            _syncingPreset = true;
            var preset = GraphicsPreferences.FromPreset(chosen) with { BioLabHudByDefault = BioLabHudDefault.IsChecked == true };
            _workingGameDoc = _workingGameDoc with { Graphics = preset };
            LoadGameDocIntoControls(_workingGameDoc);
            _syncingPreset = false;
            SetDirty(true);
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
                    BioLabHudByDefault = BioLabHudDefault.IsChecked == true,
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
        BioLabHudDefault.IsCheckedChanged += (_, _) => PushGfxSubToggle();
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
        ScoreMovementSelector.SelectionChanged += (_, _) => MarkDirtyAndPreview(d => d with { Audio = d.Audio with { MovementIndex = Math.Max(0, ScoreMovementSelector.SelectedIndex) } });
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

    private void WireDescriptionHoverHandlers()
    {
        foreach (var control in this.GetVisualDescendants().OfType<Control>())
        {
            if (control.Tag is not string meta || !meta.Contains('|')) continue;
            var parts = meta.Split('|');
            if (parts.Length < 2) continue;
            var title = parts[0];
            var body = parts[1];
            var badge = parts.Length >= 3 ? parts[2] : "Applies Live";
            void Show()
            {
                DescTitle.Text = title;
                DescBody.Text = body;
                DescImpactBadge.Text = badge;
            }
            control.PointerEntered += (_, _) => Show();
            control.GotFocus += (_, _) => Show();
        }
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
            SetDirty(true);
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
                Tabs.SelectedIndex = (Tabs.SelectedIndex - 1 + Tabs.ItemCount) % Tabs.ItemCount;
                e.Handled = true;
            }
            else if (e.Key == Key.E)
            {
                Tabs.SelectedIndex = (Tabs.SelectedIndex + 1) % Tabs.ItemCount;
                e.Handled = true;
            }
        }
    }

    private async void Apply_Click(object? sender, RoutedEventArgs e)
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
                return;
            }
        }

        Settings = ReadSettings();
        GamePreferences.ApplyDocument(_workingGameDoc, persist: true);
        _initialGameDoc = _workingGameDoc;
        SetDirty(false);
        Accepted = true;
        _bypassCloseGuard = true;
        Close();
    }

    private async void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardIfDirtyAsync()) return;
        GamePreferences.ApplyDocument(_initialGameDoc, persist: false);
        _bypassCloseGuard = true;
        Close();
    }

    private async void GlobalSettingsWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_bypassCloseGuard || !_hasUnsavedGameChanges) return;
        e.Cancel = true;
        if (await ConfirmDiscardIfDirtyAsync())
        {
            GamePreferences.ApplyDocument(_initialGameDoc, persist: false);
            _bypassCloseGuard = true;
            Close();
        }
    }

    private async Task<bool> ConfirmDiscardIfDirtyAsync()
    {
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
        {
            Settings = ReadSettings();
            GamePreferences.ApplyDocument(_workingGameDoc, persist: true);
            _initialGameDoc = _workingGameDoc;
            SetDirty(false);
            Accepted = true;
            return true;
        }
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
            if (screens is { Count: > 0 } && display.MonitorIndex >= 0 && display.MonitorIndex < screens.Count)
            {
                var mon = screens[display.MonitorIndex];
                if (target.WindowState == WindowState.Normal)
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
                    break;
            }
        }
        catch { }
    }

    private async void ResetTab_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmResetAsync("Reset this tab's settings to default values?")) return;
        var def = new GameSettingsDocument();
        _workingGameDoc = Tabs.SelectedIndex switch
        {
            0 => _workingGameDoc with { Display = def.Display, Graphics = def.Graphics },
            4 => _workingGameDoc with { Audio = def.Audio, Accessibility = _workingGameDoc.Accessibility with { MonoAudio = def.Audio.MonoAudio } },
            5 => _workingGameDoc with { Mouse = def.Mouse, KeyBindings = def.KeyBindings },
            6 => _workingGameDoc with { Interface = def.Interface },
            7 => _workingGameDoc with { Accessibility = def.Accessibility, Audio = _workingGameDoc.Audio with { MonoAudio = def.Accessibility.MonoAudio } },
            _ => _workingGameDoc,
        };
        LoadGameDocIntoControls(_workingGameDoc);
        GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        SetDirty(true);
    }

    private async void ResetAll_Click(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmResetAsync("Reset ALL game settings (display, graphics, audio, keybindings, HUD, and accessibility) to defaults?")) return;
        _workingGameDoc = new GameSettingsDocument();
        LoadGameDocIntoControls(_workingGameDoc);
        GamePreferences.ApplyDocument(_workingGameDoc, persist: false);
        SetDirty(true);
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
        SetDirty(true);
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
