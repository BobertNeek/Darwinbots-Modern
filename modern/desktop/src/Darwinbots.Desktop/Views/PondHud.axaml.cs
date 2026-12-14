using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class PondHud : UserControl
{
    private static readonly Geometry PlayIcon = Geometry.Parse("M3,1 L18,10 L3,19 Z");
    private static readonly Geometry PauseIcon = Geometry.Parse("M2,1 H8 V19 H2 Z M12,1 H18 V19 H12 Z");
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(3.6) };
    private bool _minimal;
    private bool _toolsRevealed;
    private bool _running;
    private readonly PondClock _clock = new();
    private EngineSnapshot? _snapshot;
    internal event Action<bool>? VisibilityChangedByPlayer;
    private bool _campaign;
    private bool _guideEnabled;
    private bool _inspect;
    private bool _hidden;
    private bool _toolShelf;
    private bool _telemetry;
    private bool _narrow;
    private OrganismKey? _dismissed;
    private readonly RetinalConeDiagram _retina = new();
    private readonly Button[] _eyes = new Button[9];
    private RetinalInspectionSample? _eyeSample;
    private int _inspectedEye = -1;
    internal event Action<bool>? VisionChanged;

    public PondHud()
    {
        InitializeComponent();
        _noticeTimer.Tick += (_, _) => ClearNotice();
        DetachedFromVisualTree += (_, _) => _noticeTimer.Stop();
        SizeChanged += (_, e) =>
        {
            _narrow = e.NewSize.Width < 1110;
            Guide.Width = _narrow ? 225 : 280;
            LayoutPanels();
        };
        SightDiagram.Child = _retina;
        for (var i = 0; i < _eyes.Length; i++)
        {
            var index = i;
            var button = _eyes[i] = new Button
            {
                Name = $"EyeSignal{i + 1}", FontSize = 12, Padding = new Thickness(2, 3), MinHeight = 24,
                Margin = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            button.Click += (_, _) =>
            {
                _inspectedEye = _inspectedEye == index ? -1 : index;
                DrawVision();
            };
            EyeSignals.Children.Add(button);
        }
        Eyes.Click += (_, _) => SetSight(!Sight.IsVisible);
        CloseInspector.Click += (_, _) => CloseCell();
        CloseLens.Click += (_, _) => CloseCell();
        CloseLab.Click += (_, _) => ShowLab(false);
        RevealTools.Click += (_, _) =>
        {
            _toolsRevealed = !_toolsRevealed;
            ShowLab(false);
        };
        RestoreHud.Click += (_, _) => ToggleControls();
    }

    internal void ClearNotice()
    {
        _noticeTimer.Stop();
        Toast.IsVisible = false;
        Notice.Text = string.Empty;
    }

    internal void Notify(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Notice.Text = text;
        Toast.IsVisible = true;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    internal void SetLayout(InterfacePreferences preferences)
    {
        var minimal = preferences.HudPreset == HudPresetOption.Minimal;
        if (minimal != _minimal || preferences.ShowToolsDrawer != _toolShelf) _toolsRevealed = false;
        _minimal = minimal;
        _toolShelf = preferences.ShowToolsDrawer;
        _telemetry = preferences.ShowTelemetryPill;
        ControlsLayer.Opacity = Math.Clamp(preferences.HudOpacityPercent / 100.0, .4, 1);
        Perf.IsVisible = preferences.PerfOverlay != PerfOverlayModeOption.Off;
        Perf.HorizontalAlignment = preferences.PerfOverlayCorner is OverlayCornerOption.TopLeft or OverlayCornerOption.BottomLeft
            ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        Perf.VerticalAlignment = preferences.PerfOverlayCorner is OverlayCornerOption.TopLeft or OverlayCornerOption.TopRight
            ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        LayoutPanels();
        PresentTelemetry();
    }

    internal void ToggleControls()
    {
        _hidden = !_hidden;
        ControlsLayer.IsVisible = !_hidden;
        RestoreHud.IsVisible = _hidden;
        VisibilityChangedByPlayer?.Invoke(!_hidden);
    }

    internal void ShowLab(bool show)
    {
        LabPanel.IsVisible = show;
        Lab.Classes.Set("active", show);
        LayoutPanels();
    }

    internal void CloseCell()
    {
        _dismissed = _current;
        _inspect = false;
        LayoutPanels();
    }

    internal void ShowGuidePanel(bool enabled)
    {
        if (enabled && _hidden) ToggleControls();
        if (_guideEnabled == enabled) return;
        _guideEnabled = enabled;
        LayoutPanels();
    }

    internal void ShowTool(DishToolMode mode, string hint)
    {
        Inspect.Classes.Set("active", mode == DishToolMode.None);
        Feed.Classes.Set("active", mode == DishToolMode.NutrientDropper);
        Mutate.Classes.Set("active", mode == DishToolMode.MutagenBrush);
        Barrier.Classes.Set("active", mode == DishToolMode.QuarantineBarrier);
        Habitat.Classes.Set("active", mode == DishToolMode.Habitat);
        ToolHint.Text = hint;
        Habitats.IsVisible = mode == DishToolMode.Habitat;
        VerticalWall.IsVisible = mode == DishToolMode.QuarantineBarrier;
        RadiusRow.IsVisible = mode is DishToolMode.MutagenBrush or DishToolMode.Habitat;
        UndoPlacement.IsVisible = mode is DishToolMode.Habitat or DishToolMode.QuarantineBarrier;
        ToolOptions.IsVisible = mode != DishToolMode.None;
        ShowLab(false);
    }

    private void LayoutPanels()
    {
        var placing = ToolOptions.IsVisible;
        var lab = LabPanel.IsVisible;
        CameraGroup.IsVisible = (!_minimal || _toolsRevealed) && !(_narrow && _campaign);
        RevealTools.IsVisible = !_toolShelf || _minimal;
        RevealTools.Content = _toolsRevealed ? "Hide pond tools" : "Show pond tools";
        Inspector.IsVisible = _inspect && !lab && !placing && !_campaign;
        if (!Inspector.IsVisible) SetSight(false);
        MissionLens.IsVisible = _inspect && _campaign;
        Shelf.IsVisible = !_campaign && (placing || _toolsRevealed || _toolShelf && !_minimal);
        Guide.IsVisible = _guideEnabled && !_campaign && !(_narrow && placing);
        BioLabTelemetryText.IsVisible = TelemetryDivider.IsVisible = _telemetry && Bounds.Width >= 810;
        Toast.MaxWidth = Math.Clamp(Bounds.Width - 580, 140, 360);
        Toast.Margin = new Thickness(0, _narrow ? 50 : 0, 0, 0);
        var right = Perf.HorizontalAlignment == HorizontalAlignment.Right;
        var top = Perf.VerticalAlignment == VerticalAlignment.Top;
        var avoidRight = right && (lab || Inspector.IsVisible || _campaign && !top);
        var avoidLeft = !right && (Guide.IsVisible || MissionLens.IsVisible) && !top;
        Perf.Margin = new Thickness(avoidLeft ? Guide.Width + 12 : 0, top && !right && CameraGroup.IsVisible ? 52 : 0,
            avoidRight ? 290 : 0, 0);
    }

    internal void ShowTransport(bool running, bool ready, bool busy)
    {
        if (running != _running)
        {
            _running = running;
            _clock.Reset(_snapshot?.Tick ?? 0);
            PresentTelemetry();
        }
        PlayPause.IsEnabled = ready && !busy;
        Step.IsEnabled = ready && !busy;
        PlaySymbol.Data = running ? PauseIcon : PlayIcon;
        var action = running ? "Pause" : "Play";
        if (PlayLabel.Text != action)
        {
            PlayLabel.Text = action;
            AutomationProperties.SetName(PlayPause, action);
        }
    }

    internal void Present(EngineSnapshot snapshot, string speed, bool switching)
    {
        var mission = snapshot.CampaignProgress is not null;
        if (mission != _campaign)
        {
            _campaign = mission;
            BioLabGpuTurboPondButton.IsVisible = Lab.IsVisible = !mission;
            BioLabFastModeToggle.IsVisible = !mission;
            LabPanel.IsVisible = false;
            LayoutPanels();
        }
        var active = snapshot.GpuTurboActive;
        var gpuLabel = switching ? "Switching…" : active ? "GPU Turbo on" : "GPU Turbo";
        if (!Equals(BioLabGpuTurboPondButton.Content, gpuLabel))
        {
            BioLabGpuTurboPondButton.Content = gpuLabel;
            BioLabGpuTurboPondButton.Classes.Set("active", active);
        }
        BioLabGpuTurboPondButton.IsEnabled = !switching && !mission;
        BioLabSpeedButton.IsEnabled = !active && !switching;
        var speedText = active ? "Max" : speed;
        if (!Equals(BioLabSpeedButton.Content, speedText)) BioLabSpeedButton.Content = speedText;
        if (_snapshot?.GpuTurboActive != snapshot.GpuTurboActive) _clock.Reset(snapshot.Tick);
        _snapshot = snapshot;
        if (_running) _clock.Sample(snapshot.Tick);
        PresentTelemetry();
    }

    private void PresentTelemetry()
    {
        if (_snapshot is not { } snapshot) return;
        var rate = !_running ? "Paused" : _clock.Rate is { } tps ? $"{tps:N0} TPS" : "Running";
        var unit = snapshot.Population == 1 ? "cell" : "cells";
        BioLabTelemetryText.Text = _narrow
            ? $"{snapshot.Population:N0} {unit}  ·  {rate}"
            : $"Cycle {snapshot.Tick:N0}   ·   {snapshot.Population:N0} {unit}   ·   {rate}";
        if (Perf.IsVisible)
            PerfText.Text = GamePreferences.Interface.PerfOverlay == PerfOverlayModeOption.Detailed
                ? $"{rate} · {snapshot.Shots.Count:N0} shots · {snapshot.Ties.Count:N0} ties" : rate;
    }

    private void SetSight(bool enabled)
    {
        if (Sight.IsVisible == enabled) return;
        _inspectedEye = -1;
        Sight.IsVisible = enabled;
        Vitals.IsVisible = !enabled;
        Eyes.Content = enabled ? "Vitals" : "Vision";
        Eyes.Classes.Set("active", enabled);
        if (enabled) DrawVision();
        VisionChanged?.Invoke(enabled);
    }

    private void DrawVision()
    {
        var vision = _eyeSample?.VisibleVision;
        SightDiagram.IsVisible = EyeSignals.IsVisible = vision is not null;
        if (vision is null)
        {
            _retina.SetVision(null, -1);
            VisionDetail.Text = _eyeSample?.Actor switch
            {
                { NativeCanSee: false } => "This cell is blind.",
                { NativeCanExecuteDna: false } => "This cell’s DNA is inactive. Eye signals have stopped.",
                _ => "No eye reading yet. Advance one cycle to sample the pond.",
            };
            return;
        }
        var selected = _inspectedEye >= 0 ? _inspectedEye : vision.FocusEye;
        _retina.SetVision(vision, selected);
        for (var i = 0; i < _eyes.Length; ++i)
        {
            var value = vision.Eyes[i].Value;
            var label = $"{i + 1}  ·  {value}";
            if (!Equals(_eyes[i].Content, label))
            {
                _eyes[i].Content = label;
                AutomationProperties.SetName(_eyes[i], $"Eye {i + 1}, signal {value}");
            }
            _eyes[i].Classes.Set("active", selected == i);
        }
        var eye = vision.Eyes[selected];
        var reading = eye.Value > 0 ? $"Signal {eye.Value}. Stronger means closer." : "No target in this eye.";
        VisionDetail.Text = $"Eye {selected + 1}  ·  Focus {vision.FocusEye + 1}  ·  Range {eye.Range:N0}\n{reading}";
    }

    private OrganismKey? _current;

    internal void PresentCell(EngineSnapshot snapshot, OrganismSnapshot? cell, bool selected = false)
    {
        OrganismKey? key = cell is { Exists: true, IsCorpse: false, IsHidden: false } ? new(cell.Slot, cell.Generation) : null;
        if (_current != key || selected)
        {
            _inspectedEye = -1;
            _current = key;
            _dismissed = null;
            if (selected) ShowLab(false);
        }
        var inspect = key is not null && _dismissed != key && GamePreferences.Interface.ShowInspectorDrawer;
        if (_inspect != inspect)
        {
            _inspect = inspect;
            LayoutPanels();
        }
        if (cell is null) return;
        if (MissionLens.IsVisible)
        {
            MissionActor.Text = (cell.FounderName ?? "Cell").Replace(".txt", "", StringComparison.OrdinalIgnoreCase);
            MissionVital.Text = $"{cell.Energy:N0} energy  ·  {cell.Body:N0} body";
            MissionEnergy.Value = Math.Clamp(cell.Energy, 0, MissionEnergy.Maximum);
        }
        if (!Inspector.IsVisible) return;
        CellId.Text = $"CELL {cell.Slot + 1}    /    AGE {cell.Age:N0}";
        CellName.Text = cell.Species < snapshot.Species.Count ? snapshot.Species[(int)cell.Species].Name : $"Species {cell.Species + 1}";
        CellLife.Text = snapshot.GpuTurboActive
            ? $"Family {cell.Phenotype.LineageId:N0}  ·  {cell.TotalMutations:N0} mutations"
            : $"Generation {cell.LineageGeneration ?? cell.Generation:N0}  ·  {cell.Offspring:N0} offspring";
        Body.Value = Math.Clamp(cell.Body, 0, Body.Maximum);
        Energy.Value = Math.Clamp(cell.Energy, 0, Energy.Maximum);
        EnergyText.Text = cell.Energy.ToString("N0");
        BodyText.Text = cell.Body.ToString("N0");
        var traits = new List<string>(6);
        if (cell.Chloroplasts > 0) traits.Add($"{cell.Chloroplasts:N0} chloroplasts");
        if (cell.Flagella.Count > 0) traits.Add($"{cell.Flagella.Count} tails");
        if (cell.Shell > 0) traits.Add($"{cell.Shell:N0} shell");
        if (cell.Slime > 0) traits.Add($"{cell.Slime:N0} slime");
        if (cell.Venom > 0) traits.Add($"{cell.Venom:N0} venom");
        if (cell.Poison > 0) traits.Add($"{cell.Poison:N0} poison");
        if (cell.Waste + cell.PermanentWaste > 0) traits.Add($"{cell.Waste + cell.PermanentWaste:N0} waste");
        CellTraits.Text = string.Join("  ·  ", traits);
        CellTraits.IsVisible = traits.Count > 0;
        CellGenes.IsVisible = !snapshot.GpuTurboActive;
        CellGenes.Text = $"{cell.GeneCount} genes  ·  {cell.TotalMutations:N0} mutations";
        _eyeSample = !snapshot.GpuTurboActive && snapshot.NativeCycle is { } cycle ? new(snapshot.Tick, cycle, cell) : null;
        if (snapshot.GpuTurboActive) SetSight(false);
        if (Sight.IsVisible) DrawVision();
        // Activation index zero is reserved by the native interpreter.
        if (_eyeSample?.CurrentGenes is { Activations: var genes })
        {
            var active = genes.Skip(1).Select((on, i) => on ? $"G{i + 1}" : null).OfType<string>().Take(8);
            var labels = string.Join(", ", active);
            if (labels.Length != 0) CellGenes.Text += "\nActive now  " + labels;
        }
        CellAlert.Text = cell.Paralyzed > 0 ? "Paralyzed" : cell.Poisoned > 0 ? "Poisoned"
            : cell.Waste + cell.PermanentWaste >= 400 ? "High waste can damage memory." : "";
        CellAlert.IsVisible = CellAlert.Text.Length > 0;
        Eyes.IsEnabled = !snapshot.GpuTurboActive;
        if (snapshot.GpuTurboActive != (ToolTip.GetTip(Eyes) is not null))
        {
            ToolTip.SetTip(Eyes, snapshot.GpuTurboActive ? "Turn GPU Turbo off to inspect vision." : null);
            ToolTip.SetTip(FindChild, snapshot.GpuTurboActive ? "Offspring links are unavailable during GPU Turbo." : null);
        }
        FindChild.IsEnabled = !snapshot.GpuTurboActive && cell.Offspring > 0 && PhylogenyModel.LatestLivingChild(snapshot, cell) is not null;
    }
}
