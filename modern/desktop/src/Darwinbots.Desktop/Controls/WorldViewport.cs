using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

public enum DishToolMode
{
    None,
    NutrientDropper,
    MutagenBrush,
    QuarantineBarrier,
    Habitat,
    Portal,
}

public sealed partial class WorldViewport : Control
{
    private static readonly Pen SelectionInk = new(Brushes.Black, 2.2);
    private static readonly Pen SelectionHalo = new(Brushes.Ivory, 0.85);
    private static readonly ImmutableSolidColorBrush DarkDetailInk = new(0xff26302c);
    private static readonly ImmutableSolidColorBrush LightDetailInk = new(0xfff4f2e8);
    private static readonly ImmutableSolidColorBrush QuietDarkDetailInk = new(Color.FromUInt32(0xff26302c), 0.36);
    private static readonly ImmutableSolidColorBrush QuietLightDetailInk = new(Color.FromUInt32(0xfff4f2e8), 0.36);
    private static readonly ImmutablePen DarkHeading = new(DarkDetailInk, 1.15);
    private static readonly ImmutablePen LightHeading = new(LightDetailInk, 1.15);
    private static readonly ImmutablePen DarkEdge = new(0xff4c5752, 0.65);
    private static readonly ImmutablePen LightEdge = new(0xffd8d8cf, 0.65);
    private static readonly ImmutablePen DarkSelectedEdge = new(0xff4c5752, 1.1);
    private static readonly ImmutablePen LightSelectedEdge = new(0xffd8d8cf, 1.1);
    private static readonly ImmutablePen DarkFallbackEdge = new(0xff4c5752, 0.8);
    private static readonly ImmutablePen LightFallbackEdge = new(0xffd8d8cf, 0.8);
    private const int RetainedPigments = 128;
    private readonly Dictionary<uint, ImmutableSolidColorBrush> _pigments = [];
    private readonly MicroscopePlate.SurfaceCache _precomposedSurfaces = new();
    private readonly OrganicCellRenderer.OverviewCache _cellBodies = new();
    private readonly AquariumBackdrop _aquarium = new();
    private Bitmap? _backgroundImage;
    // Reused scratch for foreground optical flashes; native impacts always draw even
    // when a crowded field exhausts the decoration budget. Cleared before each frame.
    private readonly List<MicroscopeContact> _frameContacts = [];
    private const int MaxContactGlints = 96;
    private readonly List<SelectionRim> _selectionRims = [];
    private SelectionRim? _focusRim;
    private double _focusBodyRadius;
    private double _objectiveDpi = 1;
    private bool _lowLightPlate;
    private Size _reticleSize;
    private StreamGeometry? _reticleMarks;
    private EngineSnapshot _snapshot = EngineSnapshot.Empty;
    private EngineSnapshot? _lastProfiledSnapshot;
    private IReadOnlyList<OrganismSnapshot> _visibleOrganisms = [];
    private Dictionary<OrganismKey, OrganismSnapshot> _organismsByKey = [];
    private static readonly Pen DarkReticle = new(new SolidColorBrush(Color.FromArgb(68, 154, 199, 202)), 0.8);
    private static readonly Pen VelocityTipShadow = new(new ImmutableSolidColorBrush(0xad10252f), 2.5);
    private static readonly Pen VelocityTipInk = new(new ImmutableSolidColorBrush(0xebc7edeb), 1.35);
    private static readonly Pen LightReticle = new(new SolidColorBrush(Color.FromArgb(58, 67, 103, 100)), 0.8);
    private static readonly Pen ColonySleeve = new(new SolidColorBrush(Color.FromArgb(95, 28, 65, 71)), 2.6);
    private static readonly Pen ColonyCore = new(new SolidColorBrush(Color.FromArgb(165, 160, 200, 169)), 0.85);
    private static readonly Pen ClassicTie = new(new SolidColorBrush(Color.Parse("#718A68")), 0.9);
    private static readonly Pen LightSlideGrid = new(new SolidColorBrush(Color.Parse("#D9D8D0")), 0.6);
    private static readonly IBrush HabitatLight = new ImmutableSolidColorBrush(Color.FromArgb(43, 232, 209, 152));
    private static readonly IBrush SlideMount = new ImmutableSolidColorBrush(Color.FromRgb(20, 32, 39));
    private static readonly Pen DarkArenaLip = new(new ImmutableSolidColorBrush(Color.FromArgb(137, 161, 207, 204)), 1);
    private static readonly Pen PaleArenaLip = new(new ImmutableSolidColorBrush(Color.FromArgb(122, 32, 58, 63)), 1);
    private double _zoom = 1.0;
    private bool _zoomLocked;
    private Vector _pan;
    private Point? _panAnchor;
    private Vector _panAtPress;
    private OrganismKey? _selectedKey;
    private readonly HashSet<OrganismKey> _selectedKeys = [];
    private IReadOnlyList<PhylogenyLink> _phylogenyLinks = [];
    private WorldFeatureSelection? _selectedFeature;
    private NativeTeleporterDrag? _nativeTeleporterDrag;
    private OrganismKey? _followKey;
    private bool _retinalInspectionActive;
    private bool _trackRetinalSelection;
    private OrganismKey? _dragKey;
    private float[]? _dragPosition;
    private Point? _dragOrigin;
    private bool _dragMoved;
    private IPointer? _playerBotPointer;
    private GroupDrag? _groupDrag;

    private sealed record GroupDrag(IPointer Pointer, OrganismKey Anchor, OrganismKey Grabbed,
        RobotDragPlacement[] Offsets);
    private bool _renderWaste = true;
    private bool _showSelectionDiagnostics = true;
    private bool _showSelectedVision = true;
    private bool _wrapX = true;
    private bool _wrapY = true;
    private bool _showMovementVectors = true;
    private bool _showShotImpacts = true;
    private bool _showResourceGauges = true;
    private bool _highlightTeleporters = true;
    private bool _energyGridEnabled;
    private EnergyGridSize _energyGridSize = EnergyGridSize.Large;
    private bool _flickerMode;
    private bool _renderSkins = true;
    private bool _ambientWaterMotion = true;
    private bool _fixedRatio;
    private bool _oldColors;
    private bool _darkFieldBackdrop;
    private static readonly Lazy<Bitmap> PondWater = new(() =>
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Darwinbots.Desktop/Assets/Microscopy/pond-water.png"));
        return new Bitmap(stream);
    });
    private bool _showDeathPoffs = true;
    private bool _showVignette = true;
    private bool _disableCellPulse;
    private bool _highContrastMode;
    private double _dishBrightness = 1.0;
    private Services.ColorblindModeOption _colorblindMode = Services.ColorblindModeOption.Off;
    private static readonly SolidColorBrush DarkFieldFlatFill = new(Color.Parse("#062326"));
    private static readonly SolidColorBrush HighContrastFlatFill = new(Color.Parse("#11171C"));
    private static readonly RadialGradientBrush HighContrastLensGlow = new()
    {
        Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#182128"), 0.0),
            new GradientStop(Color.Parse("#11181E"), 0.65),
            new GradientStop(Color.Parse("#0A0F13"), 1.0),
        ],
    };
    private bool _flickerFrame;
    private RgbMemoryMonitorSettings? _rgbMemoryMonitor;

    public event Action<uint>? OrganismSelected;
    public event Action<OrganismKey>? OrganismKeySelected;
    public event Action<OrganismKey, Point>? OrganismContextRequested;
    public event Action<OrganismKey>? OrganismDoubleClicked;
    public event Action<float[]>? WorldClicked;
    public event Action? EmptyWorldDoubleClicked;
    public event Action<WorldFeatureSelection>? WorldFeatureSelected;
    public event Action? NativeTeleporterDoubleClicked;
    public event Action<WorldFeatureSelection, float[]>? NativeTeleporterDragMoved;
    public event Action<bool>? FollowingChanged;
    public Func<bool>? CanDragNativeTeleporter { get; set; }
    public event Action<uint, float[]>? OrganismDragCompleted;
    public event Action<OrganismKey, float[]>? OrganismKeyDragCompleted;
    public event Action<OrganismKey>? PlayerBotHighlightRequested;
    public event Action<HighlightedRobotDrag>? HighlightedRobotDragMoved;
    public Func<IReadOnlyCollection<OrganismKey>>? HighlightedRobotKeys { get; set; }
    public event Action<float[]?>? PlayerBotPointerChanged;
    internal event Action<EngineSnapshot, double>? FrameDrawMeasured;
    public Func<bool>? IsPlayerBotEnabled { get; set; }
    public Func<bool>? CanAimPlayerBot { get; set; }

    public bool RenderWaste { get => _renderWaste; set { _renderWaste = value; InvalidateVisual(); } }
    public bool FixedRatio { get => _fixedRatio; set { _fixedRatio = value; InvalidateVisual(); } }
    internal bool? NativeOldColors { get; set; }
    public bool OldColors
    {
        get => _snapshot.NativeCycle.HasValue ? NativeOldColors ?? _oldColors : _oldColors;
        set { _oldColors = value; InvalidateVisual(); }
    }
    public bool DarkFieldBackdrop
    {
        get => _darkFieldBackdrop;
        set
        {
            if (_darkFieldBackdrop == value) return;
            _darkFieldBackdrop = value;
            InvalidateVisual();
        }
    }
    private double ScaleX => FixedRatio ? Math.Min(RawScaleX, RawScaleY) : RawScaleX;
    private double ScaleY => FixedRatio ? Math.Min(RawScaleX, RawScaleY) : RawScaleY;
    private double RawScaleX => Bounds.Width / Math.Max(1.0, _snapshot.WorldSize[0]);
    private double RawScaleY => Bounds.Height / Math.Max(1.0, _snapshot.WorldSize[1]);
    // Shell-level presentation gate, not an override of the user's Lab settings.
    internal bool ShowSelectionDiagnostics
    {
        get => _showSelectionDiagnostics;
        set
        {
            if (_showSelectionDiagnostics == value) return;
            _showSelectionDiagnostics = value;
            InvalidateVisual();
        }
    }
    public bool ShowSelectedVision { get => _showSelectedVision; set { _showSelectedVision = value; InvalidateVisual(); } }
    public bool ToroidalWorld
    {
        get => _wrapX && _wrapY;
        set { _wrapX = value; _wrapY = value; InvalidateVisual(); }
    }
    public bool WrapX { get => _wrapX; set { _wrapX = value; InvalidateVisual(); } }
    public bool WrapY { get => _wrapY; set { _wrapY = value; InvalidateVisual(); } }
    public bool ShowMovementVectors { get => _showMovementVectors; set { _showMovementVectors = value; InvalidateVisual(); } }
    public bool ShowShotImpacts { get => _showShotImpacts; set { _showShotImpacts = value; InvalidateVisual(); } }
    public bool ShowResourceGauges { get => _showResourceGauges; set { _showResourceGauges = value; InvalidateVisual(); } }
    // The inspection tool reads this only while open. Use the selected identity
    // and retained presentation frame, never a second engine poll or a guess.
    internal RetinalInspectionSample? ReadRetinalInspection() =>
        _snapshot.NativeCycle is { } cycle && _selectedKey is { } key
        && _organismsByKey.TryGetValue(key, out var actor)
        && actor is { Exists: true, IsHidden: false, IsCorpse: false }
            ? new(_snapshot.Tick, cycle, actor) : null;

    internal void SetRetinalInspection(bool active, bool trackSelection)
    {
        _retinalInspectionActive = active;
        _trackRetinalSelection = active && trackSelection;
        if (_trackRetinalSelection && ReadRetinalInspection() is { } inspection)
            CenterOn(inspection.Actor);
        InvalidateVisual();
    }

    public bool HasBackgroundImage => _backgroundImage is not null;
    public WorldOverlayProjection OverlayProjection => WorldOverlayProjection.Create(
        _selectedKey is { } selected && _organismsByKey.TryGetValue(selected, out var organism)
            ? organism : null,
        _showMovementVectors,
        _showShotImpacts,
        _showResourceGauges,
        HasBackgroundImage);
    public bool HighlightTeleporters { get => _highlightTeleporters; set { _highlightTeleporters = value; InvalidateVisual(); } }
    public bool EnergyGridEnabled { get => _energyGridEnabled; set { _energyGridEnabled = value; InvalidateVisual(); } }
    public EnergyGridSize EnergyGridSize { get => _energyGridSize; set { _energyGridSize = value; InvalidateVisual(); } }
    public bool FlickerMode { get => _flickerMode; set { _flickerMode = value; InvalidateVisual(); } }
    public bool RenderSkins { get => _renderSkins; set { _renderSkins = value; InvalidateVisual(); } }
    public bool AmbientWaterMotion { get => _ambientWaterMotion; set { _ambientWaterMotion = value; InvalidateVisual(); } }
    public bool ShowDeathPoffs { get => _showDeathPoffs; set { _showDeathPoffs = value; InvalidateVisual(); } }
    public bool ShowVignette { get => _showVignette; set { _showVignette = value; InvalidateVisual(); } }
    public bool DisableCellPulse { get => _disableCellPulse; set { _disableCellPulse = value; InvalidateVisual(); } }
    public bool HighContrastMode { get => _highContrastMode; set { _highContrastMode = value; InvalidateVisual(); } }
    public double DishBrightness { get => _dishBrightness; set { _dishBrightness = Math.Clamp(value, 0.70, 1.35); InvalidateVisual(); } }
    public Services.ColorblindModeOption ColorblindMode { get => _colorblindMode; set { _colorblindMode = value; InvalidateVisual(); } }
    public double RenderScale => Math.Max(0.1, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0);
    public double InputHitRadius => 14.0 / RenderScale;
    public double Zoom => _zoom;
    public Vector Pan => _pan;
    public bool IsFollowing => _trackRetinalSelection
        ? ReadRetinalInspection() is not null : _followKey is not null;
    public bool ZoomLocked
    {
        get => _zoomLocked;
        set
        {
            _zoomLocked = value;
            if (value) _pan = ClampPan(_pan);
            InvalidateVisual();
        }
    }

    public void ZoomIn() => SetZoomAt(_zoom * 1.2, new Point(Bounds.Width / 2, Bounds.Height / 2));

    public void ZoomOut() => SetZoomAt(_zoom / 1.2, new Point(Bounds.Width / 2, Bounds.Height / 2));

    public void FitWorld()
    {
        var wasFollowing = IsFollowing;
        _zoom = 1;
        _pan = default;
        _followKey = null;
        _trackRetinalSelection = false;
        _userZoomOverride = null;
        if (wasFollowing) FollowingChanged?.Invoke(false);
        InvalidateVisual();
    }

    public void StopFollowing()
    {
        var wasFollowing = IsFollowing;
        _followKey = null;
        _trackRetinalSelection = false;
        if (wasFollowing) FollowingChanged?.Invoke(false);
        InvalidateVisual();
    }

    public void SetRgbMemoryMonitor(RgbMemoryMonitorSettings? settings)
    {
        settings?.Validate();
        _rgbMemoryMonitor = settings;
        InvalidateVisual();
    }

    public void SelectSlot(uint? slot)
    {
        SelectKey(slot is { } value
            ? _snapshot.Organisms.FirstOrDefault(organism => organism.Slot == value) is { } organism
                ? new OrganismKey(organism.Slot, organism.Generation)
                : null
            : null);
    }

    public void SelectKey(OrganismKey? key)
    {
        _selectedKeys.Clear();
        SetRobotFocus(key);
    }

    internal void SetRobotFocus(OrganismKey? key)
    {
        _selectedKey = key is { } value && Contains(_snapshot, value) ? key : null;
        if (_trackRetinalSelection && ReadRetinalInspection() is { } inspection)
            CenterOn(inspection.Actor);
        InvalidateVisual();
    }

    private bool IsSelected(OrganismKey key) => _selectedKey == key || _selectedKeys.Contains(key);

    internal void ShowPhylogeny(IReadOnlyList<PhylogenyLink> links)
    {
        _phylogenyLinks = links;
        InvalidateVisual();
    }

    public void SelectSlots(IEnumerable<uint> slots, uint primary)
    {
        var keys = slots.Select(slot => _snapshot.Organisms.FirstOrDefault(value => value.Slot == slot))
            .OfType<OrganismSnapshot>()
            .Select(value => new OrganismKey(value.Slot, value.Generation));
        var primaryKey = _snapshot.Organisms.FirstOrDefault(value => value.Slot == primary) is { } organism
            ? new OrganismKey(organism.Slot, organism.Generation)
            : new OrganismKey(primary, 0);
        SelectKeys(keys, primaryKey);
    }

    public void SelectKeys(IEnumerable<OrganismKey> keys, OrganismKey? primary)
    {
        _selectedKeys.Clear();
        foreach (var key in keys) _selectedKeys.Add(key);
        SetRobotFocus(primary);
    }

    public void SelectFeature(WorldFeatureSelection? feature)
    {
        if (_nativeTeleporterDrag is { } drag && !ReferenceEquals(drag.Selection, feature))
            CancelNativeTeleporterDrag();
        _selectedFeature = feature;
        InvalidateVisual();
    }

    public void SetSnapshot(EngineSnapshot snapshot)
    {
        if (snapshot.Tick != _snapshot.Tick) _phylogenyLinks = [];
        _snapshot = snapshot;
        _organismsByKey = snapshot.Organisms.ToDictionary(robot => KeyOf(robot));
        _visibleOrganisms = snapshot.Organisms.Any(robot => robot.IsHidden)
            ? snapshot.Organisms.Where(robot => !robot.IsHidden).ToArray() : snapshot.Organisms;
        if (_selectedKey is { } selected && !Contains(snapshot, selected))
            _selectedKey = null;
        _selectedKeys.RemoveWhere(key => !Contains(snapshot, key));
        if (_followKey is { } remembered && !_organismsByKey.ContainsKey(remembered))
        {
            _followKey = null;
            FollowingChanged?.Invoke(false);
        }
        if (_trackRetinalSelection)
        {
            if (ReadRetinalInspection() is { } inspection) CenterOn(inspection.Actor);
        }
        else if (_followKey is { } followed && _organismsByKey.TryGetValue(followed, out var organism))
            CenterOn(organism);
        _pan = ClampPan(_pan);
        InvalidateVisual();
    }

    public void FollowSlot(uint? slot)
    {
        var prev = IsFollowing;
        _followKey = slot is { } value
            ? _snapshot.Organisms.FirstOrDefault(organism => organism.Slot == value) is { } organism
                ? KeyOf(organism)
                : null
            : null;
        if (_followKey is null) _trackRetinalSelection = false;
        if (prev != IsFollowing) FollowingChanged?.Invoke(IsFollowing);
        InvalidateVisual();
    }

    public void FollowKey(OrganismKey? key)
    {
        var prev = IsFollowing;
        _followKey = key;
        if (key is null) _trackRetinalSelection = false;
        if (key is { } followed && _snapshot.Organisms.FirstOrDefault(value => KeyOf(value) == followed) is { } organism)
            CenterOn(organism);
        if (prev != IsFollowing) FollowingChanged?.Invoke(IsFollowing);
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_followKey is { } key && _organismsByKey.TryGetValue(key, out var cell)) CenterOn(cell);
    }

    private void CenterOn(OrganismSnapshot organism)
    {
        _pan = ClampPan(new Vector(
            Bounds.Width / 2 - organism.Position[0] * ScaleX * _zoom,
            Bounds.Height / 2 - organism.Position[1] * ScaleY * _zoom));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _precomposedSurfaces.Clear();
        _cellBodies.Clear();
        _aquarium.Clear();
        _ripples.Clear();
        _rippleFramePending = false;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var snapshot = _snapshot;
        if (FrameDrawMeasured is not { } measured || ReferenceEquals(_lastProfiledSnapshot, snapshot))
        {
            DrawFrame(context);
            return;
        }

        var start = Stopwatch.GetTimestamp();
        DrawFrame(context);
        _lastProfiledSnapshot = snapshot;
        measured(snapshot, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private void DrawFrame(DrawingContext context)
    {
        var overlay = OverlayProjection;
        var defaultArenaArgb = _darkFieldBackdrop ? 0xff25333bu : 0xfff9f8f2u;
        var arenaArgb = _darkFieldBackdrop
            ? 0xff25333bu
            : OldColors ? 0xff000040u : _snapshot.NativeCycle.HasValue
                ? _snapshot.NativeScenePalette?.ArenaArgb ?? defaultArenaArgb
                : defaultArenaArgb;
        var underwater = !_darkFieldBackdrop && _snapshot.NativeCycle.HasValue && _snapshot.NativeScenePalette is not null
            && !OldColors && RenderSkins && !(overlay.HasBackgroundImage && _backgroundImage is not null);
        if (underwater)
        {
            _aquarium.EnsurePalette(arenaArgb);
            arenaArgb = _aquarium.Midwater.ToUInt32();
        }
        _missionCaptions.Clear();
        DrawArenaBackdrop(context, overlay, arenaArgb, underwater);
        if (FlickerMode && (_flickerFrame = !_flickerFrame)) return;
        DrawEnergyGrid(context);
        DrawToroidalEdges(context);
        _frameContacts.Clear();
        _objectiveDpi = RenderScale;
        // With a pasted backdrop the arena colour does not describe the pixels
        // behind a specimen. Keep the standard material rather than guessing.
        _lowLightPlate = !(overlay.HasBackgroundImage && _backgroundImage is not null)
            && MicroscopePlate.IsLowLight(underwater ? _aquarium.Deepwater : Color.FromUInt32(arenaArgb));
        _precomposedSurfaces.BeginFrame(_lowLightPlate);
        _cellBodies.BeginFrame(_objectiveDpi);
        DrawBiomeZones(context);
        DrawScentPuffs(context);
        DrawWorldFeatures(context, overlay);
        if (_darkFieldBackdrop && _snapshot.CampaignProgress is { } stage) DrawMissionBands(context, stage);
        if (_snapshot.Organisms.Count == 0)
        {
            var message = new FormattedText(
                _darkFieldBackdrop
                    ? (_snapshot.Tick == 0 ? "Preparing the pond…" : "The pond is empty. Build a cell to start a new family.")
                    : "IMPORT A LEGACY BOT TO BEGIN",
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(DesktopFonts.Heading),
                16,
                new SolidColorBrush(Color.Parse(_darkFieldBackdrop ? "#DAF5D5" : "#69716D")));
            context.DrawText(message, new Point((Bounds.Width - message.Width) / 2, (Bounds.Height - message.Height) / 2));
            return;
        }

        var scaleX = ScaleX;
        var scaleY = ScaleY;
        _focusBodyRadius = 0;
        _selectionRims.Clear();
        _focusRim = null;
        List<MonitorFrame>? monitorFrames = _rgbMemoryMonitor is null ? null : [];
        if (_snapshot.RenderInstances.Count > 0)
            DrawOrganisms(context, scaleX, scaleY, monitorFrames);
        else
            DrawFallbackOrganisms(context, scaleX, scaleY, monitorFrames);

        if (UseWetLabVisuals)
            DrawShots(context, overlay, scaleX * _zoom, scaleY * _zoom);

        if (_darkFieldBackdrop && _snapshot.CampaignProgress is { } mission) DrawMissionCells(context, mission);

        // Hold focus above overlapping bodies, but below functional inspection overlays.
        foreach (var rim in _selectionRims) DrawSelectionRim(context, rim);
        if (_focusRim is { } focus) DrawSelectionRim(context, focus);
        foreach (var contact in _frameContacts) contact.Draw(context);
        if (_retinalInspectionActive || ShowSelectionDiagnostics || (_darkFieldBackdrop && _zoom >= 1.6))
            DrawSelectedVision(context, scaleX, scaleY);
        if (ShowSelectionDiagnostics) DrawMovementVectors(context, scaleX, scaleY, overlay);
        if (ShowSelectionDiagnostics || (_darkFieldBackdrop && _zoom >= 1.6))
            DrawResourceGauges(context, scaleX, scaleY, overlay);
        if (_rgbMemoryMonitor is { } monitor && monitorFrames is { Count: > 0 })
            DrawMonitorFrames(context, monitor, monitorFrames);
        DrawPhylogeny(context, scaleX * _zoom, scaleY * _zoom);
        if (MarkedFamily is { } species) DrawFamilyMarks(context, species, scaleX, scaleY);
        DrawToolRipples(context, scaleX * _zoom, scaleY * _zoom);
        DrawDishToolCursor(context, scaleX * _zoom, scaleY * _zoom);
    }

    private void DrawPhylogeny(DrawingContext context, double scaleX, double scaleY)
    {
        if (_phylogenyLinks.Count == 0) return;
        var parentPen = UseWetLabVisuals
            ? new Pen(new SolidColorBrush(Color.FromArgb(145, 134, 198, 186)), 1.2)
            : new Pen(Brushes.Gray, 1);
        var childPen = UseWetLabVisuals
            ? new Pen(new SolidColorBrush(Color.FromArgb(190, 224, 240, 236)), 1.2)
            : new Pen(Brushes.White, 1);
        foreach (var link in _phylogenyLinks)
        {
            if (!_organismsByKey.TryGetValue(link.Parent, out var parent)
                || !_organismsByKey.TryGetValue(link.Child, out var child)) continue;
            var from = new Point(parent.Position[0] * scaleX + _pan.X, parent.Position[1] * scaleY + _pan.Y);
            var to = new Point(child.Position[0] * scaleX + _pan.X, child.Position[1] * scaleY + _pan.Y);
            var middle = new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2);
            var reverse = _snapshot.NativeCycle.HasValue
                ? unchecked((int)parent.UniqueId) > unchecked((int)child.UniqueId)
                : parent.UniqueId > child.UniqueId;
            context.DrawLine(reverse ? childPen : parentPen, from, middle);
            context.DrawLine(reverse ? parentPen : childPen, middle, to);
        }
    }

    private void DrawOrganisms(DrawingContext context, double scaleX, double scaleY, List<MonitorFrame>? monitorFrames)
    {
        var scale = Math.Min(scaleX, scaleY) * _zoom;
        var stride = _snapshot.RenderInstances.Count > 100_000 && _zoom < 1 ? 8
            : _snapshot.RenderInstances.Count > 50_000 && _zoom < 2 ? 4
            : _snapshot.RenderInstances.Count > 20_000 && _zoom < 1 ? 2 : 1;
        var focusDrawn = false;
        for (var index = 0; index < _snapshot.RenderInstances.Count; index += stride)
        {
            var instance = _snapshot.RenderInstances[index];
            var details = instance.Radius * scale >= 3.25
                && !(_snapshot.RenderInstances.Count > 20_000 && _zoom < 1)
                && stride == 1;
            DrawOrganism(context, instance, scaleX, scaleY, details, monitorFrames);
            focusDrawn |= _selectedKey == KeyOf(instance);
        }

        if (!focusDrawn && _selectedKey is { } selected
            && _snapshot.RenderInstances.FirstOrDefault(candidate => KeyOf(candidate) == selected) is { } selectedInstance)
        {
            DrawOrganism(context, selectedInstance, scaleX, scaleY, details: true, monitorFrames);
        }
    }

    private void DrawOrganism(
        DrawingContext context,
        RenderInstanceSnapshot instance,
        double scaleX,
        double scaleY,
        bool details,
        List<MonitorFrame>? monitorFrames)
    {
        var position = _dragKey == KeyOf(instance) && _dragPosition is not null ? _dragPosition : instance.Position;
        var center = ScreenPoint(position, scaleX, scaleY);
        var projectedRadius = instance.Radius * Math.Min(scaleX, scaleY) * _zoom;
        var selected = IsSelected(KeyOf(instance));
        var color = TransformAccessibilityColor(Color.FromUInt32(instance.Color));
        var slide = details && UseMicroscope(instance, projectedRadius, selected);
        var radius = RenderedRadius(projectedRadius, slide);
        var ring = selected ? OrganismVisualGeometry.SelectionRingRadius((float)radius) : radius;
        // Include the optical shell, selection and heading, not just the center.
        if (!IsOnScreen(center, Math.Max(ring + 3, radius + 7))) return;
        var organism = _organismsByKey.GetValueOrDefault(KeyOf(instance));
        if (organism?.IsHidden == true) return;
        if (monitorFrames is not null && organism is not null && IsOnScreen(center, radius))
            monitorFrames.Add(new MonitorFrame(organism, center, radius));
        if (_selectedKey == KeyOf(instance) && (slide || (_darkFieldBackdrop && RenderSkins))) _focusBodyRadius = radius;
        var pigment = OrganismPigment(instance.Color, color);
        var pale = HasPalePigment(color);
        var spent = organism?.IsCorpse == true && RenderSkins && (!OldColors || _darkFieldBackdrop);
        var realisticCell = _darkFieldBackdrop && RenderSkins;
        if (realisticCell)
        {
            var isVeg = instance.Vegetable || organism?.Vegetable == true;
            var energyNorm = organism is not null ? Math.Clamp(organism.Energy / 6_000.0, 0.0, 1.0) : 0.6;
            var shellNorm = organism is not null ? Math.Clamp(organism.Shell / 1_000.0, 0.0, 1.0) : 0.0;
            var slimeNorm = organism is not null ? Math.Clamp(organism.Slime / 1_000.0, 0.0, 1.0) : 0.0;
            var wasteNorm = organism is not null ? Math.Clamp((organism.Waste + organism.PermanentWaste) / 500.0, 0.0, 1.0) : 0.0;
            var speedNorm = organism is { Velocity.Length: 2 }
                ? Math.Clamp(Math.Sqrt(organism.Velocity[0] * organism.Velocity[0] + organism.Velocity[1] * organism.Velocity[1]) / 24.0, 0.0, 1.0)
                : 0.2;
            var seed = (uint)(instance.LineageId != 0 ? instance.LineageId : (organism?.Species ?? instance.Slot));
            OrganicCellRenderer.DrawCell(
                context,
                center,
                radius,
                -instance.Aim / 200.0,
                color,
                isVeg,
                spent,
                _disableCellPulse ? 0UL : _snapshot.Tick,
                seed ^ (instance.Slot * 31u),
                energyNorm,
                shellNorm,
                slimeNorm,
                wasteNorm,
                speedNorm,
                drawOrganelles: details,
                flagella: organism?.Flagella,
                powers: organism?.Powers,
                cache: !selected && _snapshot.RenderInstances.Count >= 128 ? _cellBodies : null);
            if (_highContrastMode && !spent)
                context.DrawEllipse(null, new Pen(Brushes.White, Math.Clamp(radius * 0.10, 1.4, 2.4)), center, radius + 1.0, radius + 1.0);
            if (organism?.Powers?.HarpoonTarget is { Length: 2 } harpoonPt)
                OrganicCellRenderer.DrawHarpoonFlash(context, center, ScreenPoint(harpoonPt, scaleX, scaleY));
            if (organism?.Powers?.GeneShareTarget is { Length: 2 } sharePt)
                OrganicCellRenderer.DrawGeneShareBridge(context, center, ScreenPoint(sharePt, scaleX, scaleY), _snapshot.Tick);
            if (selected) QueueSelectionRim(KeyOf(instance), center, ring);
            return;
        }
        if (slide)
        {
            var form = SpecimenForm(instance, organism);
            // When zoomed out the silhouette reads; subpixel surface detail does not.
            MicroscopePlate.Draw(context, center, radius, -instance.Aim / 200.0, form, pigment, _objectiveDpi, spent,
                selected ? null : _precomposedSurfaces, _lowLightPlate);
        }
        else
        {
            var edge = pale ? (selected ? DarkSelectedEdge : DarkEdge) : (selected ? LightSelectedEdge : LightEdge);
            if (details && !spent && RenderSkins && !OldColors && _snapshot.NativeCycle.HasValue
                && instance.Vegetable && organism is { Vegetable: true }
                && (instance.Color >> 24) == 255
                && projectedRadius >= SmallPlantSilhouette.MinimumRadius && projectedRadius < SmallPlantSilhouette.MaximumRadius)
                SmallPlantSilhouette.Draw(context, center, radius, pigment, edge);
            else
                context.DrawEllipse(pigment, edge, center, radius, radius);
            if (spent) MicroscopePlate.MarkCollapsedDot(context, center, radius);
        }

        if (selected)
        {
            if (ForegroundSelection) QueueSelectionRim(KeyOf(instance), center, ring);
            else context.DrawEllipse(null, SelectionInk, center, ring, ring);
        }
        if (!details)
        {
            return;
        }

        if (RenderSkins) DrawSkin(context, instance, center, radius, pale, spent || (slide && !selected));
        if (organism is not null && RenderSkins && !OldColors && !spent)
            DrawMicroscopyOverlays(context, organism, center, radius, instance.Aim);
        DrawHeading(context, instance, center, radius, pale);
    }

    private bool ForegroundSelection => RenderSkins && (!OldColors || _darkFieldBackdrop);

    private readonly record struct SelectionRim(Point Center, double Radius);

    private void QueueSelectionRim(OrganismKey owner, Point center, double radius)
    {
        var rim = new SelectionRim(center, radius);
        if (owner == _selectedKey) _focusRim = rim;
        else _selectionRims.Add(rim);
    }

    private void DrawSelectionRim(DrawingContext context, SelectionRim rim)
    {
        if (UseWetLabVisuals)
        {
            DrawWetLabSelectionRim(context, rim);
            return;
        }
        context.DrawEllipse(null, SelectionHalo, rim.Center, rim.Radius + 1.4, rim.Radius + 1.4);
        context.DrawEllipse(null, SelectionInk, rim.Center, rim.Radius, rim.Radius);
    }

    private bool UseMicroscope(RenderInstanceSnapshot instance, double projectedRadius, bool selected) =>
        RenderSkins && (_darkFieldBackdrop || !OldColors) && (instance.Color >> 24) == 255 && projectedRadius >= 6 &&
        (selected || _snapshot.RenderInstances.Count <= 20_000 || _zoom >= 2);

    private double RenderedRadius(double projectedRadius, bool microscope) =>
        // Keep the overview cap. A zooming optical objective continuously reveals the full plate.
        Math.Clamp(projectedRadius, 1.5, microscope ? Math.Clamp(28 * _zoom, 28, 120) : 28);

    private static int SpecimenForm(RenderInstanceSnapshot instance, OrganismSnapshot? organism) =>
        MicroscopePlate.Form(instance.Vegetable || organism?.Vegetable == true, instance.LineageId, organism?.Species ?? 0);

    private static void DrawSkin(
        DrawingContext context,
        RenderInstanceSnapshot instance,
        Point center,
        double radius,
        bool pale,
        bool subdued)
    {
        var points = OrganismVisualGeometry.SkinPoints(instance.Skin, (float)radius, instance.Aim);
        if (points.Length < 2)
        {
            return;
        }
        var ink = pale ? (subdued ? QuietDarkDetailInk : DarkDetailInk) : (subdued ? QuietLightDetailInk : LightDetailInk);
        var pen = new ImmutablePen(ink, Math.Clamp(radius * 0.09, 0.65, 1.35));
        for (var index = 1; index < points.Length; index++)
        {
            context.DrawLine(
                pen,
                new Point(center.X + points[index - 1].X, center.Y - points[index - 1].Y),
                new Point(center.X + points[index].X, center.Y - points[index].Y));
        }
    }

    private static void DrawHeading(
        DrawingContext context,
        RenderInstanceSnapshot instance,
        Point center,
        double radius,
        bool pale)
    {
        var inner = OrganismVisualGeometry.HeadingPoint((float)(radius * 0.78), instance.Aim);
        var outer = OrganismVisualGeometry.HeadingPoint((float)(radius + Math.Clamp(radius * 0.28, 2.0, 4.0)), instance.Aim);
        context.DrawLine(
            pale ? DarkHeading : LightHeading,
            new Point(center.X + inner.X, center.Y - inner.Y),
            new Point(center.X + outer.X, center.Y - outer.Y));
    }

    private void DrawSelectedVision(DrawingContext context, double scaleX, double scaleY)
    {
        if (!ShowSelectedVision) return;
        if (_retinalInspectionActive)
        {
            if (ReadRetinalInspection() is { } sample && sample.VisibleVision is { } vision)
                DrawRetinalEyes(context, vision, ScreenPoint(sample.Actor.Position, scaleX, scaleY), scaleX * _zoom, scaleY * _zoom);
            return;
        }
        if (_selectedKey is not { } selected
            || _snapshot.Organisms.FirstOrDefault(organism => KeyOf(organism) == selected) is not { } organism)
        {
            return;
        }
        var center = ScreenPoint(organism.Position, scaleX, scaleY);
        var radiusScale = Math.Min(scaleX, scaleY) * _zoom;
        var organismRadius = _snapshot.RenderInstances
            .FirstOrDefault(instance => KeyOf(instance) == selected)?.Radius ?? 8f;
        var sectors = OrganismVisualGeometry.EyeSectors(organism.Vision, organism.Aim, organismRadius);
        for (var index = 0; index < sectors.Length; index++)
        {
            var sector = sectors[index];
            var eye = organism.Vision.Eyes is { Length: > 0 } eyes && index < eyes.Length
                ? eyes[index]
                : null;
            var range = eye is { Value: > 0 }
                ? 1.0 / Math.Sqrt(eye.Value) * (sector.Range + organismRadius) + organismRadius
                : sector.Range;
            var screenRange = Math.Clamp(
                range * radiusScale,
                18.0,
                Math.Max(18.0, Math.Min(Bounds.Width, Bounds.Height) * 0.46));
            DrawVisionSector(context, center, screenRange, sector);
        }
    }

    private static readonly ImmutableSolidColorBrush LiveEyeTint = new(0x334AB0CA);
    private static readonly Pen IdleEyeEdge = new(new SolidColorBrush(Color.FromUInt32(0xff8ac4d2)), 1, DashStyle.Dash);
    private static readonly ImmutablePen DetectedEyeEdge = new(0xff8ac4d2, 1.25);
    private static readonly ImmutablePen FocusEyeEdge = new(0xffffd592, 2);
    private static readonly Pen FocusEyeRay = new(new SolidColorBrush(Color.FromUInt32(0xffffd592)), 1.5, DashStyle.Dash);

    private static void DrawRetinalEyes(DrawingContext context, VisionSnapshot vision, Point origin,
        double scaleX, double scaleY)
    {
        for (var i = 0; i < vision.Eyes.Length; i++)
            if (i != vision.FocusEye) DrawEye(vision.Eyes[i], false);

        var focus = vision.Eyes[vision.FocusEye];
        DrawEye(focus, true);
        if (focus.Range > 0)
            context.DrawLine(FocusEyeRay, origin, Project(focus.Range, focus.CenterRadians));

        void DrawEye(EyeSnapshot eye, bool focused)
        {
            if (eye.Range <= 0 || eye.HalfWidthRadians <= 0) return;
            var start = eye.CenterRadians - eye.HalfWidthRadians;
            var sweep = 2.0 * eye.HalfWidthRadians;
            var steps = Math.Max(3, (int)Math.Ceiling(sweep / (Math.PI / 16)));
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(origin, true);
                for (var step = 0; step <= steps; step++)
                    path.LineTo(Project(eye.Range, start + sweep * step / steps));
                path.EndFigure(true);
            }
            var detected = eye.Value > 0;
            IPen edge = focused ? FocusEyeEdge : detected ? DetectedEyeEdge : IdleEyeEdge;
            context.DrawGeometry(detected ? LiveEyeTint : null, edge, geometry);
        }

        Point Project(double range, double bearing) =>
            new(origin.X + range * Math.Cos(bearing) * scaleX, origin.Y - range * Math.Sin(bearing) * scaleY);
    }

    private void DrawVisionSector(
        DrawingContext context,
        Point center,
        double range,
        EyeSectorGeometry sector)
    {
        const int curveSteps = 10;
        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(center, true);
            for (var step = 0; step <= curveSteps; step++)
            {
                var angle = sector.StartRadians + sector.SweepRadians * step / curveSteps;
                geometryContext.LineTo(new Point(
                    center.X + Math.Cos(angle) * range,
                    center.Y - Math.Sin(angle) * range));
            }
            geometryContext.EndFigure(true);
        }
        if (UseWetLabVisuals)
        {
            var fill = new SolidColorBrush(Color.Parse(sector.Focused ? "#22DFA255" : "#146DC2B3"));
            var edge = new Pen(new SolidColorBrush(Color.Parse(sector.Focused ? "#8EDFA255" : "#4E84C9BC")), sector.Focused ? 1.0 : 0.65);
            context.DrawGeometry(fill, edge, geometry);
            if (sector.Focused && range > 28)
            {
                // Subtle mid-range eyepiece calibration arc inside the focus eye
                var midRange = range * 0.55;
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    for (var step = 0; step <= curveSteps; step++)
                    {
                        var angle = sector.StartRadians + sector.SweepRadians * step / curveSteps;
                        var pt = new Point(center.X + Math.Cos(angle) * midRange, center.Y - Math.Sin(angle) * midRange);
                        if (step == 0) g.BeginFigure(pt, false);
                        else g.LineTo(pt);
                    }
                    g.EndFigure(false);
                }
                context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(88, 223, 162, 85)), 0.75), arc);
            }
            return;
        }
        var legacyFill = new SolidColorBrush(Color.Parse(sector.Focused ? "#28E26722" : "#1E239AC0"));
        var legacyEdge = new Pen(new SolidColorBrush(Color.Parse(sector.Focused ? "#A8E26722" : "#7A239AC0")), 0.65);
        context.DrawGeometry(legacyFill, legacyEdge, geometry);
    }

    private void DrawFallbackOrganisms(DrawingContext context, double scaleX, double scaleY, List<MonitorFrame>? monitorFrames)
    {
        foreach (var organism in _visibleOrganisms)
        {
            if (organism.IsHidden) continue;
            var center = ScreenPoint(organism.Position, scaleX, scaleY);
            var key = KeyOf(organism);
            var selected = IsSelected(key);
            var ring = selected && ForegroundSelection;
            if (!IsOnScreen(center, ring ? 8 : 6)) continue;
            const double radius = 3.2;
            if (monitorFrames is not null && IsOnScreen(center, radius))
                monitorFrames.Add(new MonitorFrame(organism, center, radius));
            var color = Color.FromUInt32(organism.Phenotype.Color);
            var classicSelected = selected && !ring;
            context.DrawEllipse(
                OrganismPigment(organism.Phenotype.Color, color),
                classicSelected ? (IPen)SelectionInk : (HasPalePigment(color) ? DarkFallbackEdge : LightFallbackEdge),
                center,
                radius,
                radius);
            if (organism.IsCorpse && RenderSkins && !OldColors)
                MicroscopePlate.MarkCollapsedDot(context, center, radius);
            if (ring) QueueSelectionRim(key, center, OrganismVisualGeometry.SelectionRingRadius((float)radius));
        }
    }

    private readonly record struct MonitorFrame(OrganismSnapshot Robot, Point Center, double Radius);

    private void DrawMonitorFrames(DrawingContext context, RgbMemoryMonitorSettings settings, List<MonitorFrame> frames)
    {
        // DrawMonitor uses a transparent, one-pixel square after the robot artwork.
        using var renderOptions = context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased });
        var stroke = 1 / RenderScale;
        foreach (var frame in frames)
        {
            var halfExtent = frame.Radius * 1.1;
            var rectangle = new Rect(frame.Center.X - halfExtent, frame.Center.Y - halfExtent, 2 * halfExtent, 2 * halfExtent);
            var color = Color.FromUInt32(RgbMemoryMonitor.ColorFor(frame.Robot, settings).ToArgb());
            context.DrawRectangle(null, new Pen(new SolidColorBrush(color), stroke), rectangle);
        }
    }

    private Point ScreenPoint(float[] position, double scaleX, double scaleY) => new(
        position[0] * scaleX * _zoom + _pan.X,
        position[1] * scaleY * _zoom + _pan.Y);

    private ImmutableSolidColorBrush OrganismPigment(uint argb, Color color)
    {
        if (_pigments.TryGetValue(argb, out var cached)) return cached;
        // A tiny palette covers ordinary species. Unique colours still render as
        // before without allowing a mutating population to grow this cache forever.
        var generated = new ImmutableSolidColorBrush(color);
        if (_pigments.Count < RetainedPigments) _pigments.Add(argb, generated);
        return generated;
    }

    private static bool HasPalePigment(Color color) =>
        (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0 > 0.58;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (TryHandleDishToolClick(e)) return;
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsMiddleButtonPressed)
        {
            _panAnchor = point.Position;
            _panAtPress = _pan;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        var selected = FindNearest(point.Position);
        // In a scored trial pointer input can inspect and follow, never move a contestant.
        if (_snapshot.CampaignProgress is not null)
        {
            if (selected is { } key)
            {
                SelectKey(key);
                OrganismKeySelected?.Invoke(key);
                if (e.ClickCount >= 2) FollowKey(key);
            }
            else if (point.Properties.IsLeftButtonPressed)
            {
                _panAnchor = point.Position;
                _panAtPress = _pan;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }
        if (point.Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.Shift
            && selected is { } highlight && highlight != _selectedKey && IsPlayerBotEnabled?.Invoke() == true)
        {
            PlayerBotHighlightRequested?.Invoke(highlight);
            e.Handled = true;
            return;
        }
        if (point.Properties.IsRightButtonPressed)
        {
            if (selected is { } contextKey)
            {
                SelectKey(contextKey);
                OrganismSelected?.Invoke(contextKey.Slot);
                OrganismKeySelected?.Invoke(contextKey);
                OrganismContextRequested?.Invoke(contextKey, point.Position);
                e.Handled = true;
            }
            return;
        }
        if (selected is null)
        {
            var mayDragTeleporter = point.Properties.IsLeftButtonPressed
                && e.KeyModifiers == KeyModifiers.None && CanDragNativeTeleporter?.Invoke() == true;
            var nativeTeleporter = mayDragTeleporter ? FindNativeTeleporter(point.Position) : null;
            var feature = nativeTeleporter ?? FindFeature(point.Position, skipNativeTeleporters: mayDragTeleporter);
            if (feature is not null)
            {
                SelectFeature(feature);
                WorldFeatureSelected?.Invoke(feature);
                if (nativeTeleporter is not null)
                {
                    if (e.ClickCount == 2)
                        NativeTeleporterDoubleClicked?.Invoke();
                    else
                    {
                        _nativeTeleporterDrag = new(e.Pointer, nativeTeleporter, point.Position);
                        e.Pointer.Capture(this);
                    }
                }
                e.Handled = true;
                return;
            }
            if (point.Properties.IsLeftButtonPressed && CanAimPlayerBot?.Invoke() == true)
            {
                _playerBotPointer = e.Pointer;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
            if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
            var scaleX = ScaleX;
            var scaleY = ScaleY;
            WorldClicked?.Invoke([
                (float)Math.Clamp((point.Position.X - _pan.X) / (scaleX * _zoom), 0, _snapshot.WorldSize[0]),
                (float)Math.Clamp((point.Position.Y - _pan.Y) / (scaleY * _zoom), 0, _snapshot.WorldSize[1]),
            ]);
            if (e.ClickCount >= 2) EmptyWorldDoubleClicked?.Invoke();
            if (_darkFieldBackdrop)
            {
                _panAnchor = point.Position;
                _panAtPress = _pan;
                e.Pointer.Capture(this);
                e.Handled = true;
            }
            return;
        }
        // A group uses the focus and marks from before the hit changes selection.
        var groupDrag = point.Properties.IsLeftButtonPressed && e.ClickCount == 1
            ? CaptureGroupDrag(e.Pointer, selected.Value) : null;
        SelectKey(selected);
        OrganismSelected?.Invoke(selected.Value.Slot);
        OrganismKeySelected?.Invoke(selected.Value);
        if (e.ClickCount >= 2)
        {
            OrganismDoubleClicked?.Invoke(selected.Value);
            e.Handled = true;
            return;
        }
        if (groupDrag is not null)
        {
            _groupDrag = groupDrag;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        _dragKey = selected;
        _dragPosition = WorldPoint(point.Position);
        _dragOrigin = point.Position;
        _dragMoved = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        UpdateDishToolHover(e.GetPosition(this));
        if (_nativeTeleporterDrag is { } teleporter && ReferenceEquals(teleporter.Pointer, e.Pointer))
        {
            var dragPoint = e.GetCurrentPoint(this);
            if (dragPoint.Properties.IsLeftButtonPressed && !dragPoint.Properties.IsRightButtonPressed
                && !dragPoint.Properties.IsMiddleButtonPressed && dragPoint.Position != teleporter.LastPoint)
            {
                _nativeTeleporterDrag = teleporter with { LastPoint = dragPoint.Position };
                NativeTeleporterDragMoved?.Invoke(teleporter.Selection, WorldPoint(dragPoint.Position, clamp: false));
            }
            e.Handled = true;
            return;
        }
        if (ReferenceEquals(_playerBotPointer, e.Pointer))
        {
            var current = e.GetCurrentPoint(this);
            if (current.Properties.IsLeftButtonPressed && CanAimPlayerBot?.Invoke() == true)
                PlayerBotPointerChanged?.Invoke(WorldPoint(current.Position, clamp: false));
            else
            {
                ClearPlayerBotPointer();
                e.Pointer.Capture(null);
            }
            e.Handled = true;
            return;
        }
        if (_groupDrag is { } group && ReferenceEquals(group.Pointer, e.Pointer))
        {
            var current = e.GetCurrentPoint(this);
            if (current.Properties.IsLeftButtonPressed && !current.Properties.IsRightButtonPressed
                && !current.Properties.IsMiddleButtonPressed)
            {
                var position = WorldPoint(current.Position, clamp: false);
                var placements = group.Offsets.Select(offset => new RobotDragPlacement(
                    offset.Key, position[0] + offset.X, position[1] + offset.Y)).ToArray();
                HighlightedRobotDragMoved?.Invoke(new HighlightedRobotDrag(group.Anchor, group.Grabbed, placements));
            }
            e.Handled = true;
            return;
        }
        if (_dragKey is not null)
        {
            var pointer = e.GetPosition(this);
            if (_dragOrigin is { } origin && DesktopControlRules.IsDragGesture(pointer.X - origin.X, pointer.Y - origin.Y))
                _dragMoved = true;
            if (!_dragMoved) return;
            _dragPosition = WorldPoint(pointer);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_panAnchor is not { } anchor) return;
        if (IsFollowing) StopFollowing();
        var point = e.GetPosition(this);
        var mouse = Services.GamePreferences.Mouse;
        var panDelta = (point - anchor) * mouse.PanSensitivity * (mouse.InvertPanDrag ? -1.0 : 1.0);
        _pan = ClampPan(_panAtPress + panDelta);
        InvalidateVisual();
    }
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        UpdateDishToolHover(null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_nativeTeleporterDrag is { } teleporter && ReferenceEquals(teleporter.Pointer, e.Pointer))
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) CancelNativeTeleporterDrag();
            e.Handled = true;
            return;
        }
        if (ReferenceEquals(_playerBotPointer, e.Pointer))
        {
            ClearPlayerBotPointer();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (_groupDrag is { } group && ReferenceEquals(group.Pointer, e.Pointer))
        {
            CancelHighlightedDrag();
            e.Handled = true;
            return;
        }
        _panAnchor = null;
        if (_dragMoved && _dragKey is { } key && _dragPosition is { } position)
        {
            OrganismKeyDragCompleted?.Invoke(key, position);
        }
        _dragKey = null;
        _dragPosition = null;
        _dragOrigin = null;
        _dragMoved = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_nativeTeleporterDrag is { } teleporter && ReferenceEquals(teleporter.Pointer, e.Pointer))
            _nativeTeleporterDrag = null;
        if (ReferenceEquals(_playerBotPointer, e.Pointer))
            ClearPlayerBotPointer();
        if (_groupDrag is { } group && ReferenceEquals(group.Pointer, e.Pointer))
            _groupDrag = null;
    }

    public void CancelHighlightedDrag()
    {
        var group = _groupDrag;
        _groupDrag = null;
        group?.Pointer.Capture(null);
    }

    private GroupDrag? CaptureGroupDrag(IPointer pointer, OrganismKey grabbed)
    {
        if (_selectedKey is not { } anchor || HighlightedRobotKeys?.Invoke() is not { } marks
            || !marks.Contains(anchor) || !_organismsByKey.TryGetValue(anchor, out var origin)
            || origin.IsHidden)
            return null;

        var offsets = new List<RobotDragPlacement>();
        foreach (var key in marks.OrderBy(key => key.Slot))
        {
            if (!_organismsByKey.TryGetValue(key, out var member) || member.IsHidden) continue;
            offsets.Add(new RobotDragPlacement(key,
                -(origin.Position[0] - member.Position[0]), -(origin.Position[1] - member.Position[1])));
            if (offsets.Count == 50) break;
        }
        // The legacy highlighted placement overwrites the initial snap when the grabbed robot is marked.
        if (offsets.All(offset => offset.Key != grabbed))
            offsets.Add(new RobotDragPlacement(grabbed, 0, 0));
        return new GroupDrag(pointer, anchor, grabbed, offsets.ToArray());
    }

    public void CancelNativeTeleporterDrag()
    {
        var teleporter = _nativeTeleporterDrag;
        _nativeTeleporterDrag = null;
        teleporter?.Pointer.Capture(null);
    }

    private void ClearPlayerBotPointer()
    {
        _playerBotPointer = null;
        PlayerBotPointerChanged?.Invoke(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var cursor = e.GetPosition(this);
        var mouse = Services.GamePreferences.Mouse;
        var step = 1.0 + 0.20 * mouse.ZoomSensitivity;
        var zoomIn = mouse.InvertZoomScroll ? e.Delta.Y < 0 : e.Delta.Y > 0;
        SetZoomAt(_zoom * (zoomIn ? step : 1.0 / step), cursor);
        _userZoomOverride = _zoom;
        e.Handled = true;
    }

    private void SetZoomAt(double zoom, Point anchor)
    {
        var oldZoom = _zoom;
        _zoom = Math.Clamp(zoom, 0.35, 12.0);
        if (_trackRetinalSelection && ReadRetinalInspection() is { } retinal)
        {
            CenterOn(retinal.Actor);
        }
        else if (_followKey is { } followed && _organismsByKey.TryGetValue(followed, out var followedBot))
        {
            CenterOn(followedBot);
        }
        else
        {
            var ratio = _zoom / oldZoom;
            _pan = ClampPan(new Vector(
                anchor.X - (anchor.X - _pan.X) * ratio,
                anchor.Y - (anchor.Y - _pan.Y) * ratio));
        }
        InvalidateVisual();
    }

    private Vector ClampPan(Vector pan)
    {
        if (!_zoomLocked) return pan;
        var worldWidth = Bounds.Width * _zoom;
        var worldHeight = Bounds.Height * _zoom;
        var minX = Math.Min(0, Bounds.Width - worldWidth);
        var maxX = Math.Max(0, Bounds.Width - worldWidth);
        var minY = Math.Min(0, Bounds.Height - worldHeight);
        var maxY = Math.Max(0, Bounds.Height - worldHeight);
        return new Vector(
            Math.Clamp(pan.X, minX, maxX),
            Math.Clamp(pan.Y, minY, maxY));
    }

    private OrganismKey? FindNearest(Point pointer)
    {
        var scaleX = ScaleX;
        var scaleY = ScaleY;
        OrganismKey? best = null;
        var bestDistance = InputHitRadius * InputHitRadius;
        foreach (var organism in _visibleOrganisms)
        {
            if (organism.IsHidden) continue;
            var x = organism.Position[0] * scaleX * _zoom + _pan.X;
            var y = organism.Position[1] * scaleY * _zoom + _pan.Y;
            var distance = (pointer.X - x) * (pointer.X - x) + (pointer.Y - y) * (pointer.Y - y);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = KeyOf(organism);
        }
        if (best is not null || _zoom <= 1 || !RenderSkins || OldColors) return best;
        // The legacy center target remains first. In inspection view the visible cell body
        // itself is also selectable; transparent corners and the filament are not hit targets.
        var scale = Math.Min(scaleX, scaleY) * _zoom;
        bestDistance = double.PositiveInfinity;
        foreach (var instance in _snapshot.RenderInstances)
        {
            var projected = instance.Radius * scale;
            var key = KeyOf(instance);
            if (projected <= 28 || !UseMicroscope(instance, projected, IsSelected(key))) continue;
            if (!_organismsByKey.TryGetValue(key, out var organism) || organism.IsHidden) continue;
            var center = ScreenPoint(instance.Position, scaleX, scaleY);
            var delta = pointer - center;
            var radius = RenderedRadius(projected, microscope: true);
            var distance = delta.X * delta.X + delta.Y * delta.Y;
            if (distance >= bestDistance || distance > radius * radius) continue;
            if (!MicroscopePlate.Contains(delta, radius, -instance.Aim / 200.0, SpecimenForm(instance, organism))) continue;
            best = key;
            bestDistance = distance;
        }
        return best;
    }

    private float[] WorldPoint(Point point, bool clamp = true)
    {
        var x = (point.X - _pan.X) / (ScaleX * _zoom);
        var y = (point.Y - _pan.Y) / (ScaleY * _zoom);
        if (!clamp)
            return [(float)x, (float)y];
        return [
            (float)Math.Clamp(x, 0, _snapshot.WorldSize[0]),
            (float)Math.Clamp(y, 0, _snapshot.WorldSize[1]),
        ];
    }

    private sealed record NativeTeleporterDrag(IPointer Pointer, WorldFeatureSelection Selection, Point LastPoint);

    private static OrganismKey KeyOf(OrganismSnapshot organism) =>
        new(organism.Slot, organism.Generation);

    private static OrganismKey KeyOf(RenderInstanceSnapshot instance) =>
        new(instance.Slot, instance.Generation);

    private static bool Contains(EngineSnapshot snapshot, OrganismKey key) =>
        snapshot.Organisms.Any(organism => KeyOf(organism) == key);

    private void DrawToroidalEdges(DrawingContext context)
    {
        var pen = UseWetLabVisuals
            ? new Pen(new SolidColorBrush(Color.FromArgb(64, 109, 194, 179)), 1.25)
            : new Pen(new SolidColorBrush(Color.Parse("#239AC0"), 0.35), 2);
        if (WrapX)
        {
            context.DrawLine(pen, new Point(1, 0), new Point(1, Bounds.Height));
            context.DrawLine(pen, new Point(Bounds.Width - 1, 0), new Point(Bounds.Width - 1, Bounds.Height));
        }
        if (WrapY)
        {
            context.DrawLine(pen, new Point(0, 1), new Point(Bounds.Width, 1));
            context.DrawLine(pen, new Point(0, Bounds.Height - 1), new Point(Bounds.Width, Bounds.Height - 1));
        }
    }

    private WorldFeatureSelection? FindNativeTeleporter(Point point)
    {
        var position = WorldPoint(point, clamp: false);
        foreach (var teleporter in _snapshot.Teleporters)
        {
            if (teleporter.Internet || teleporter.NativeTopLeft is not { } topLeft
                || teleporter.Width is not { } width || teleporter.Height is not { } height) continue;
            if (position[0] >= topLeft[0] && position[0] <= topLeft[0] + width
                && position[1] >= topLeft[1] && position[1] <= topLeft[1] + height)
                return new WorldFeatureSelection(WorldFeatureKind.Teleporter, teleporter.Id);
        }
        return null;
    }

    private WorldFeatureSelection? FindFeature(Point pointer, bool skipNativeTeleporters)
    {
        var scaleX = ScaleX * _zoom;
        var scaleY = ScaleY * _zoom;
        foreach (var obstacle in _snapshot.Obstacles.AsEnumerable().Reverse())
        {
            var bounds = new Rect(
                obstacle.Minimum[0] * scaleX + _pan.X,
                obstacle.Minimum[1] * scaleY + _pan.Y,
                (obstacle.Maximum[0] - obstacle.Minimum[0]) * scaleX,
                (obstacle.Maximum[1] - obstacle.Minimum[1]) * scaleY);
            if (bounds.Contains(pointer)) return new WorldFeatureSelection(WorldFeatureKind.Obstacle, obstacle.Id);
        }
        foreach (var teleporter in _snapshot.Teleporters.AsEnumerable().Reverse())
        {
            if (skipNativeTeleporters && teleporter.NativeTopLeft is not null && !teleporter.Internet) continue;
            var x = teleporter.Center[0] * scaleX + _pan.X;
            var y = teleporter.Center[1] * scaleY + _pan.Y;
            var radius = Math.Max(6, teleporter.Radius * Math.Min(scaleX, scaleY));
            if ((pointer.X - x) * (pointer.X - x) + (pointer.Y - y) * (pointer.Y - y) <= radius * radius)
                return new WorldFeatureSelection(WorldFeatureKind.Teleporter, teleporter.Id);
        }
        foreach (var teleporter in _snapshot.FileTeleporters.AsEnumerable().Reverse())
        {
            var x = teleporter.Center[0] * scaleX + _pan.X;
            var y = teleporter.Center[1] * scaleY + _pan.Y;
            var radius = Math.Max(6, teleporter.Radius * Math.Min(scaleX, scaleY));
            if ((pointer.X - x) * (pointer.X - x) + (pointer.Y - y) * (pointer.Y - y) <= radius * radius)
                return new WorldFeatureSelection(WorldFeatureKind.Teleporter, teleporter.Id);
        }
        return null;
    }

    private void DrawArenaBackdrop(DrawingContext context, WorldOverlayProjection overlay, uint arenaArgb, bool underwater)
    {
        var color = Color.FromUInt32(arenaArgb);

        var background = overlay.HasBackgroundImage ? _backgroundImage : null;
        if (_snapshot.NativeCycle.HasValue && !OldColors && RenderSkins && background is null && (!WrapX || !WrapY))
        {
            // Project the same finite axes as the cells, not the screen edge.
            // A wrapped direction has no physical side to frame here.
            var chamber = new Rect(
                WrapX ? Bounds.Left : _pan.X, WrapY ? Bounds.Top : _pan.Y,
                WrapX ? Bounds.Width : _snapshot.WorldSize[0] * ScaleX * _zoom,
                WrapY ? Bounds.Height : _snapshot.WorldSize[1] * ScaleY * _zoom);
            var visible = Bounds.Intersect(chamber);
            if (visible.Width < Bounds.Width - .5 || visible.Height < Bounds.Height - .5)
            {
                if (visible.Width <= 0 || visible.Height <= 0)
                {
                    context.FillRectangle(SlideMount, Bounds);
                    return;
                }

                // Paint the complementary strips after the etched reticle. Avoid
                // clipping the drawing layer or clearing the whole surface twice.
                // A one-pixel underlap gives fractional edges a solid backing.
                var backing = new Rect(visible.Left - 1, visible.Top - 1, visible.Width + 2, visible.Height + 2);
                PaintArena(backing.Intersect(Bounds));
                DrawNativeDirectLight(context);
                DrawGrid(context, arenaArgb);
                FillSlideMount(context, visible);

                var lip = 2 * color.R + 7 * color.G + color.B < 1100 ? DarkArenaLip : PaleArenaLip;
                if (!WrapX && chamber.Left > Bounds.Left)
                    context.DrawLine(lip, new Point(visible.Left + .5, visible.Top), new Point(visible.Left + .5, visible.Bottom));
                if (!WrapX && chamber.Right < Bounds.Right)
                    context.DrawLine(lip, new Point(visible.Right - .5, visible.Top), new Point(visible.Right - .5, visible.Bottom));
                if (!WrapY && chamber.Top > Bounds.Top)
                    context.DrawLine(lip, new Point(visible.Left, visible.Top + .5), new Point(visible.Right, visible.Top + .5));
                if (!WrapY && chamber.Bottom < Bounds.Bottom)
                    context.DrawLine(lip, new Point(visible.Left, visible.Bottom - .5), new Point(visible.Right, visible.Bottom - .5));
                return;
            }
        }

        PaintArena(Bounds);
        if (background is not null) context.DrawImage(background, Bounds);
        else DrawNativeDirectLight(context);
        DrawGrid(context, arenaArgb);

        void PaintArena(Rect destination)
        {
            if (_darkFieldBackdrop && !underwater)
            {
                if (_highContrastMode)
                    context.FillRectangle(_showVignette ? HighContrastLensGlow : HighContrastFlatFill, destination);
                else if (_showVignette)
                    context.DrawImage(PondWater.Value, destination);
                else
                    context.FillRectangle(DarkFieldFlatFill, destination);
                ApplyDishBrightnessWash(context, destination);
                if (AmbientWaterMotion && !FlickerMode && !_highContrastMode)
                    DrawDriftingMotes(context, destination, _snapshot.Tick);
                return;
            }
            var baseInk = underwater ? _aquarium.Slate! : new SolidColorBrush(color);
            context.FillRectangle(baseInk, destination);
            ApplyDishBrightnessWash(context, destination);
            if (underwater && AmbientWaterMotion && !FlickerMode)
                _aquarium.DrawGlimmers(context, destination, _snapshot.Tick);
        }

        void ApplyDishBrightnessWash(DrawingContext ctx, Rect rect)
        {
            var delta = _dishBrightness - 1.0;
            if (Math.Abs(delta) < 0.01) return;
            var alpha = (byte)Math.Clamp(Math.Abs(delta) * 185.0, 0, 120);
            var wash = delta > 0
                ? new SolidColorBrush(Color.FromArgb(alpha, 238, 246, 250))
                : new SolidColorBrush(Color.FromArgb(alpha, 5, 9, 12));
            ctx.FillRectangle(wash, rect);
        }
    }

    private void DrawNativeDirectLight(DrawingContext context)
    {
        if ((!_darkFieldBackdrop && (OldColors || !RenderSkins)) || _snapshot.NativeSunOn != true
            || _snapshot.NativeLightField is not { } field || !_snapshot.NativeCycle.HasValue)
            return;

        // No boundary to reveal under the ordinary full-field sun. The overlay
        // indicates direct illumination, not depth, plant yield or a physical wall.
        var primary = field.Primary;
        if (primary.Left <= 0 && primary.Right >= _snapshot.WorldSize[0]) return;

        var top = WrapY ? Bounds.Top : Math.Max(Bounds.Top, _pan.Y);
        var bottom = WrapY ? Bounds.Bottom
            : Math.Min(Bounds.Bottom, _pan.Y + _snapshot.WorldSize[1] * ScaleY * _zoom);
        if (bottom <= top) return;

        var scaleX = ScaleX * _zoom;
        DrawDirectLightSpan(context, primary, top, bottom, scaleX);
        if (field.Overflow is { } overflow)
            DrawDirectLightSpan(context, overflow, top, bottom, scaleX);
    }

    private void DrawDirectLightSpan(DrawingContext context, NativeLightSpan span, double top, double bottom, double scaleX)
    {
        var left = Math.Max(Bounds.Left, span.Left * scaleX + _pan.X);
        var right = Math.Min(Bounds.Right, span.Right * scaleX + _pan.X);
        if (right <= left) return;
        var band = new Rect(left, top, right - left, bottom - top);
        if (!_darkFieldBackdrop)
        {
            context.FillRectangle(HabitatLight, band);
            return;
        }
        DrawSunlight(context, band);
        context.DrawLine(LampEdge, band.TopLeft, band.BottomLeft);
        context.DrawLine(LampEdge, band.TopRight, band.BottomRight);
        if (band.Width >= 110 && _snapshot.CampaignProgress is not null)
            MissionCaption(context, "Light", MissionGold, new Point(band.Center.X, top + band.Height * .18));
    }

    private void FillSlideMount(DrawingContext context, Rect chamber)
    {
        if (chamber.Top > Bounds.Top)
            context.FillRectangle(SlideMount, new Rect(Bounds.Left, Bounds.Top, Bounds.Width, chamber.Top - Bounds.Top));
        if (chamber.Bottom < Bounds.Bottom)
            context.FillRectangle(SlideMount, new Rect(Bounds.Left, chamber.Bottom, Bounds.Width, Bounds.Bottom - chamber.Bottom));
        if (chamber.Left > Bounds.Left)
            context.FillRectangle(SlideMount, new Rect(Bounds.Left, chamber.Top, chamber.Left - Bounds.Left, chamber.Height));
        if (chamber.Right < Bounds.Right)
            context.FillRectangle(SlideMount, new Rect(chamber.Right, chamber.Top, Bounds.Right - chamber.Right, chamber.Height));
    }

    private void DrawGrid(DrawingContext context, uint arenaArgb)
    {
        const double spacing = 48;
        var bg = Color.FromUInt32(arenaArgb);
        if (_darkFieldBackdrop) return;
        if (!OldColors && RenderSkins)
        {
            // Etched fiducials belong to the eyepiece, not the simulated world. Keep the
            // slide pigment intact between marks and never invent debris or organisms.
            var reticle = (2 * bg.R + 7 * bg.G + bg.B) < 1100 ? DarkReticle : LightReticle;
            if (_reticleMarks is null || _reticleSize != Bounds.Size)
            {
                _reticleSize = Bounds.Size;
                _reticleMarks = MicroscopePlate.EtchReticle(_reticleSize, spacing);
            }
            context.DrawGeometry(null, reticle, _reticleMarks);
            return;
        }
        for (double x = spacing; x < Bounds.Width; x += spacing)
            context.DrawLine(LightSlideGrid, new Point(x, 0), new Point(x, Bounds.Height));
        for (double y = spacing; y < Bounds.Height; y += spacing)
            context.DrawLine(LightSlideGrid, new Point(0, y), new Point(Bounds.Width, y));
    }

    private void DrawWorldFeatures(DrawingContext context, WorldOverlayProjection overlay)
    {
        var scaleX = ScaleX * _zoom;
        var scaleY = ScaleY * _zoom;
        var visibleWorldWidth = Math.Max(1.0, _snapshot.WorldSize[0] / _zoom);
        var nativeDrawWidth = Math.Clamp(Math.Floor(50.0 / (visibleWorldWidth / 120.0) + 1.0), 1.0, 2.0);
        if (_snapshot.Ties.Count > 0)
        {
            DrawOrganicTies(context, scaleX, scaleY);
        }
        if (!UseWetLabVisuals)
        {
            DrawShots(context, overlay, scaleX, scaleY);
        }
        foreach (var obstacle in _snapshot.Obstacles)
        {
            var rectangle = new Rect(
                obstacle.Minimum[0] * scaleX + _pan.X,
                obstacle.Minimum[1] * scaleY + _pan.Y,
                (obstacle.Maximum[0] - obstacle.Minimum[0]) * scaleX,
                (obstacle.Maximum[1] - obstacle.Minimum[1]) * scaleY);
            var selected = _selectedFeature is { Kind: WorldFeatureKind.Obstacle } feature && feature.Id == obstacle.Id;
            if (UseWetLabVisuals)
            {
                DrawWetLabObstacle(context, obstacle, rectangle, selected);
                continue;
            }
            var color = Color.FromUInt32(obstacle.Color);
            if (color.A == byte.MaxValue && obstacle.Opacity is 0f or 1f)
            {
                // VB6 DrawObstacles uses each shape's color and the previous DrawShots pen width.
                var brush = new SolidColorBrush(color);
                var stroke = nativeDrawWidth / RenderScale;
                context.DrawRectangle(obstacle.Opacity == 0f ? null : brush, new Pen(brush, stroke), rectangle);
                if (selected)
                    context.DrawRectangle(null, new Pen(Brushes.White, stroke),
                        rectangle.Inflate(new Thickness(2 * scaleX, 2 * scaleY)));
                continue;
            }
            context.FillRectangle(new SolidColorBrush(color, Math.Clamp(obstacle.Opacity, 0f, 1f)), rectangle);
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse(selected ? "#202725" : "#69716D")), selected ? 2.4 : 1.2), rectangle);
        }
        foreach (var teleporter in _snapshot.Teleporters)
        {
            var center = new Point(teleporter.Center[0] * scaleX + _pan.X, teleporter.Center[1] * scaleY + _pan.Y);
            var radius = Math.Max(4.0, teleporter.Radius * Math.Min(scaleX, scaleY));
            var selected = _selectedFeature is { Kind: WorldFeatureKind.Teleporter } feature && feature.Id == teleporter.Id;
            var highlighted = selected || HighlightTeleporters;
            if (UseWetLabVisuals)
            {
                Point? dest = !teleporter.RandomDestination && teleporter.Destination is { Length: 2 } d
                    && string.Equals(teleporter.Mode, "intrasim", StringComparison.OrdinalIgnoreCase)
                    ? new Point(d[0] * scaleX + _pan.X, d[1] * scaleY + _pan.Y)
                    : null;
                DrawWetLabTeleporter(context, center, Math.Max(radius, 8.0), isFileTeleporter: false, highlighted,
                    teleporter.Inbound, teleporter.Outbound, dest);
                continue;
            }
            context.DrawEllipse(
                new SolidColorBrush(Color.Parse(HighlightTeleporters ? "#55239AC0" : "#35239AC0")),
                new Pen(new SolidColorBrush(Color.Parse(highlighted ? "#E26722" : "#239AC0")), highlighted ? 3 : 2),
                center,
                radius,
                radius);
        }
        foreach (var teleporter in _snapshot.FileTeleporters)
        {
            var center = new Point(teleporter.Center[0] * scaleX + _pan.X, teleporter.Center[1] * scaleY + _pan.Y);
            var radius = Math.Max(4.0, teleporter.Radius * Math.Min(scaleX, scaleY));
            var selected = _selectedFeature is { Kind: WorldFeatureKind.Teleporter } feature && feature.Id == teleporter.Id;
            var highlighted = selected || HighlightTeleporters;
            if (UseWetLabVisuals)
            {
                DrawWetLabTeleporter(context, center, Math.Max(radius, 8.0), isFileTeleporter: true, highlighted,
                    inbound: !string.IsNullOrWhiteSpace(teleporter.InboundPath),
                    outbound: !string.IsNullOrWhiteSpace(teleporter.OutboundPath),
                    destination: null);
                continue;
            }
            context.DrawEllipse(
                new SolidColorBrush(Color.Parse("#553E7B36")),
                new Pen(new SolidColorBrush(Color.Parse(highlighted ? "#E26722" : "#3E7B36")), highlighted ? 3 : 2),
                center,
                radius,
                radius);
        }
        if (!ShowDeathPoffs || _snapshot.Corpses.Count == 0) return;
        var arenaBodies = _snapshot.Organisms
            .Select(robot => (robot.UniqueId, robot.Position[0], robot.Position[1])).ToHashSet();
        foreach (var corpse in _snapshot.Corpses)
        {
            // Arena corpses already have a full robot body and tie rendering.
            if (corpse.UniqueId != 0 && arenaBodies.Contains(
                (corpse.UniqueId, corpse.Position[0], corpse.Position[1]))) continue;
            var center = new Point(corpse.Position[0] * scaleX + _pan.X, corpse.Position[1] * scaleY + _pan.Y);
            var worldRadius = Math.Clamp(Math.Sqrt(Math.Max(1, corpse.Body)) * 0.45, 2.0, 24.0);
            if (UseWetLabVisuals)
            {
                var ghostR = Math.Clamp(worldRadius * Math.Min(scaleX, scaleY) * 1.4, 4.0, 18.0);
                DrawWetLabCorpse(context, corpse, center, ghostR);
                continue;
            }
            var radius = Math.Clamp(worldRadius * Math.Min(scaleX, scaleY), 1.5, 9.0);
            context.DrawEllipse(
                new SolidColorBrush(Color.Parse("#858982")),
                new Pen(new SolidColorBrush(Color.Parse("#555A55")), 0.8),
                center,
                radius,
                radius);
        }
    }

    private void DrawShots(DrawingContext context, WorldOverlayProjection overlay, double scaleX, double scaleY)
    {
        if (_snapshot.Shots.Count == 0) return;
        var visibleWorldWidth = Math.Max(1.0, _snapshot.WorldSize[0] / _zoom);
        var nativeDrawWidth = Math.Clamp(Math.Floor(50.0 / (visibleWorldWidth / 120.0) + 1.0), 1.0, 2.0);
        var wetLab = UseWetLabVisuals;

        foreach (var shot in _snapshot.Shots)
        {
            if (!RenderWaste && shot.Kind == -4) continue;
            var drawFlash = shot.ImpactFlash && overlay.ShowShotImpacts;
            // DrawShots tests flash before exist/stored; a dead or stored packet
            // may still display its one-cycle impact at the previous position.
            if (!drawFlash && (!shot.Alive || shot.Stored)) continue;

            var end = new Point(shot.End[0] * scaleX + _pan.X, shot.End[1] * scaleY + _pan.Y);
            if (wetLab)
            {
                if (drawFlash)
                {
                    var start = new Point(shot.Start[0] * scaleX + _pan.X, shot.Start[1] * scaleY + _pan.Y);
                    DrawWetLabShotImpact(context, shot, start, scaleX, scaleY);
                    continue;
                }
                if (TryDrawMicroscopyShot(context, shot, end, scaleX, scaleY))
                {
                    continue;
                }
            }

            var color = drawFlash ? shot.Kind switch
            {
                -1 => Color.Parse("#FF0000"),
                -2 => Color.Parse("#FFFFFF"),
                -3 => Color.Parse("#0000FF"),
                -4 => Color.Parse("#00FF00"),
                -5 => Color.Parse("#FFFF00"),
                -6 => Color.Parse("#FF00FF"),
                -7 => Color.Parse("#00FFFF"),
                _ => Color.Parse("#000000"),
            } : shot.Color is { } savedColor
                ? Color.FromUInt32(savedColor == 0 ? 0xff000000u : savedColor)
                : shot.Kind switch
            {
                -1 => Color.Parse("#FFFFFF"),
                -2 => Color.Parse("#45A23D"),
                -3 => Color.Parse("#239AC0"),
                -4 => Color.Parse("#8A6748"),
                -5 => Color.Parse("#D9AA24"),
                _ => ShotOwnerColor(shot.Owner),
            };
            // Distinguish an airborne courier from an ordinary point shot at play
            // scale. The saved-color endpoint and typed impacts remain authoritative.
            if (!drawFlash && shot.Kind == -7 && RenderSkins && !OldColors && _zoom >= 1
                && IsOnScreen(end, _zoom >= 2 ? 19 : 4))
            {
                if (_zoom >= 2)
                {
                    var shellRadius = Math.Clamp(2.5 * _zoom, 5, 18);
                    MicroscopePlate.Draw(context, end, shellRadius, 0, MicroscopePlate.Virus,
                        new SolidColorBrush(color), _objectiveDpi);
                }
                else if (!shot.ImpactFlash)
                {
                    var halfWidth = nativeDrawWidth / 2;
                    var center = shot.Color.HasValue
                        ? new Point(Math.Floor(end.X) + halfWidth, Math.Floor(end.Y) + halfWidth)
                        : end;
                    MicroscopePlate.DrawCompactCourier(context, center);
                }
            }
            if (!drawFlash && RenderSkins && !OldColors && !_snapshot.NativeCycle.HasValue
                && TryDrawMicroscopyShot(context, shot, end, scaleX, scaleY))
            {
                continue;
            }
            if (!drawFlash && shot.Color is not null)
            {
                // Native saved-color shots use source PSet, with DrawWidth capped at two pixels.
                // Creation policy never hides a particle already present in the world.
                context.FillRectangle(new SolidColorBrush(color),
                    new Rect(Math.Floor(end.X), Math.Floor(end.Y), nativeDrawWidth, nativeDrawWidth));
                continue;
            }
            var pigment = new SolidColorBrush(color);
            var pen = new Pen(pigment, drawFlash ? 1.2 : 1.0);
            if (drawFlash)
            {
                var start = new Point(shot.Start[0] * scaleX + _pan.X, shot.Start[1] * scaleY + _pan.Y);
                var radius = Math.Clamp(20.0 * Math.Min(scaleX, scaleY), 2.0, 8.0);
                // Source FillStyle0/FillColor produces a solid typed-color flash.
                context.DrawEllipse(pigment, pen, start, radius, radius);
                if (RenderSkins && !OldColors && _snapshot.Organisms.Count != 0 &&
                    _frameContacts.Count < MaxContactGlints && IsOnScreen(start, 26))
                    _frameContacts.Add(MicroscopeContact.At(start, shot.Velocity, scaleX, scaleY, radius, _zoom,
                        pigment, openSpark: _snapshot.NativeCycle.HasValue && shot.Kind == -2 && _zoom >= 1 && _zoom < 2));
            }
            else
            {
                context.DrawLine(
                    pen,
                    new Point(shot.Start[0] * scaleX + _pan.X, shot.Start[1] * scaleY + _pan.Y),
                    end);
            }
        }
    }

    private Color ShotOwnerColor(OrganismKey owner)
    {
        var organism = _snapshot.Organisms.FirstOrDefault(value => KeyOf(value) == owner);
        if (_snapshot.RenderInstances.FirstOrDefault(value => KeyOf(value) == owner) is { } instance)
            return Color.FromUInt32(instance.Color);
        if (organism is not null)
            return Color.FromUInt32(organism.Phenotype.Color);
        return Color.Parse("#D8483E");
    }

    public void SetBackgroundImage(Bitmap? image)
    {
        _backgroundImage?.Dispose();
        _backgroundImage = image;
        InvalidateVisual();
    }

    private void DrawMovementVectors(
        DrawingContext context,
        double scaleX,
        double scaleY,
        WorldOverlayProjection overlay)
    {
        if (!overlay.ShowMovementVectors || _selectedKey is not { } selected
            || !_organismsByKey.TryGetValue(selected, out var organism) || organism.IsHidden) return;
        var pen = UseWetLabVisuals
            ? new Pen(new SolidColorBrush(Color.FromArgb(180, 148, 212, 204)), 1.25, lineCap: PenLineCap.Round)
            : new Pen(new SolidColorBrush(Color.Parse("#A5239AC0")), 0.9);
        var start = ScreenPoint(organism.Position, scaleX, scaleY);
        var end = new Point(
            start.X + organism.Velocity[0] * scaleX * _zoom * 12,
            start.Y + organism.Velocity[1] * scaleY * _zoom * 12);
        context.DrawLine(pen, start, end);
        if (!ForegroundSelection) return;

        // An arrowhead marks the existing measured velocity in the direction of
        // travel, not the cell's own heading. A short or stationary vector stays
        // quiet. When the line extends far, keep the tip near the selected cell.
        var flow = new Vector(end.X - start.X, end.Y - start.Y);
        var length = flow.Length;
        var clearance = Math.Max(16, _focusBodyRadius + 8);
        if (!double.IsFinite(length) || length < clearance) return;
        var forward = flow / length;
        var lateral = new Vector(-forward.Y, forward.X);
        var tip = start + forward * Math.Min(length, clearance + 10);
        var root = tip - forward * 5.4;
        var left = root + lateral * 3.0;
        var right = root - lateral * 3.0;
        context.DrawLine(VelocityTipShadow, left, tip);
        context.DrawLine(VelocityTipShadow, right, tip);
        context.DrawLine(VelocityTipInk, left, tip);
        context.DrawLine(VelocityTipInk, right, tip);
    }

    private void DrawResourceGauges(
        DrawingContext context,
        double scaleX,
        double scaleY,
        WorldOverlayProjection overlay)
    {
        if (!overlay.ShowResourceGauges || overlay.Gauges.Count == 0
            || !_organismsByKey.TryGetValue(overlay.Gauges[0].Organism, out var organism)) return;
        var center = ScreenPoint(organism.Position, scaleX, scaleY);
        if (!IsOnScreen(center, 160)) return;
        var wetLab = UseWetLabVisuals;
        var width = wetLab ? 34.0 : 26.0;
        var pitch = wetLab ? 7.0 : 6.0;
        var barH = wetLab ? 4.0 : 3.5;
        var stackHeight = pitch * overlay.Gauges.Count + (wetLab ? 8 : 5);
        var top = center.Y - Math.Max(17.0, _focusBodyRadius + stackHeight + 4.0);
        // In narrow windows the camera strip can cover an entire gauge stack.
        var below = center.Y + Math.Max(10, _focusBodyRadius) + 6;
        if (top < 4 || (top < 52 && below + stackHeight <= Bounds.Height - 4)) top = below;
        top = Math.Clamp(top, 4, Math.Max(4, Bounds.Height - stackHeight - 4));
        var origin = new Point(center.X - width / 2, top);
        FormattedText[]? wetLabTexts = null;
        if (wetLab)
        {
            wetLabTexts = new FormattedText[overlay.Gauges.Count];
            var maxLabelWidth = 0.0;
            var labelBrush = new SolidColorBrush(Color.FromArgb(232, 226, 236, 240));
            var typeface = new Typeface(DesktopFonts.Heading, FontStyle.Normal, FontWeight.SemiBold);
            for (var i = 0; i < overlay.Gauges.Count; i++)
            {
                var ft = new FormattedText(overlay.Gauges[i].Text, System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, 7.5, labelBrush);
                wetLabTexts[i] = ft;
                if (ft.Width > maxLabelWidth) maxLabelWidth = ft.Width;
            }
            var cardW = width + 4 + maxLabelWidth + 12;
            origin = new Point(Math.Clamp(center.X - cardW * 0.5 + 6, 8, Math.Max(8, Bounds.Width - cardW + 4)), top);
            var card = new Rect(origin.X - 6, origin.Y - 4, cardW, overlay.Gauges.Count * pitch + 7);
            context.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(188, 33, 44, 51)),
                new Pen(new SolidColorBrush(Color.FromArgb(118, 108, 134, 146)), 0.85),
                new RoundedRect(card, 5));
        }
        for (var gaugeIndex = 0; gaugeIndex < overlay.Gauges.Count; gaugeIndex++)
        {
            var gauge = overlay.Gauges[gaugeIndex];
            var rowOrigin = new Point(origin.X, origin.Y + gaugeIndex * pitch);
            if (wetLab && wetLabTexts is not null)
            {
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb(120, 74, 92, 102)),
                    null,
                    new RoundedRect(new Rect(rowOrigin, new Size(width, barH)), 2));
                var fillW = Math.Max(1.5, width * Math.Clamp(gauge.Ratio, 0.0, 1.0));
                context.DrawRectangle(
                    new SolidColorBrush(Color.Parse(gauge.Color)),
                    null,
                    new RoundedRect(new Rect(rowOrigin, new Size(fillW, barH)), 2));
                context.DrawText(wetLabTexts[gaugeIndex], new Point(origin.X + width + 5, rowOrigin.Y - 2.3));
            }
            else
            {
                context.FillRectangle(
                    new SolidColorBrush(Color.Parse("#A0D0CEC5")),
                    new Rect(rowOrigin, new Size(width, barH)));
                context.FillRectangle(
                    new SolidColorBrush(Color.Parse(gauge.Color)),
                    new Rect(rowOrigin, new Size(width * gauge.Ratio, barH)));
                var text = new FormattedText(
                    gauge.Text,
                    System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(DesktopFonts.Heading),
                    7,
                    new SolidColorBrush(Color.Parse(gauge.Color)));
                context.DrawText(text, new Point(origin.X + width + 4, rowOrigin.Y - 2));
            }
        }
    }

    private bool IsOnScreen(Point center, double extent) =>
        center.X + extent >= 0 && center.Y + extent >= 0
        && center.X - extent <= Bounds.Width && center.Y - extent <= Bounds.Height;

    private void DrawEnergyGrid(DrawingContext context)
    {
        if (!EnergyGridEnabled || _snapshot.Organisms.Count == 0) return;
        var cellSize = _energyGridSize switch
        {
            EnergyGridSize.Large => 128.0,
            EnergyGridSize.Medium => 80.0,
            _ => 48.0,
        };
        var scaleX = ScaleX;
        var scaleY = ScaleY;
        var cells = new Dictionary<(int X, int Y), (int Count, double Energy)>();
        foreach (var organism in _snapshot.Organisms)
        {
            if (organism.IsHidden) continue;
            var point = ScreenPoint(organism.Position, scaleX, scaleY);
            var key = ((int)Math.Floor(point.X / cellSize), (int)Math.Floor(point.Y / cellSize));
            cells.TryGetValue(key, out var value);
            cells[key] = (value.Count + 1, value.Energy + organism.Energy);
        }
        var maximum = Math.Max(1.0, cells.Values.Max(value => value.Energy));
        var wetLab = UseWetLabVisuals;
        var gridBorder = wetLab ? new Pen(new SolidColorBrush(Color.FromArgb(46, 132, 186, 168)), 0.75) : null;
        foreach (var (cell, value) in cells)
        {
            var intensity = (byte)Math.Clamp(24 + value.Energy / maximum * (wetLab ? 74 : 92), 20, wetLab ? 96 : 116);
            var rect = new Rect(cell.X * cellSize, cell.Y * cellSize, cellSize, cellSize);
            if (wetLab)
            {
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb(intensity, 84, 158, 136)),
                    gridBorder,
                    new RoundedRect(rect.Deflate(1.5), 4));
            }
            else
            {
                context.FillRectangle(
                    new SolidColorBrush(Color.FromArgb(intensity, 63, 145, 56)),
                    rect);
            }
        }
    }

}

public enum EnergyGridSize { Large, Medium, Small }
public enum WorldFeatureKind { Obstacle, Teleporter }
public sealed record WorldFeatureSelection(WorldFeatureKind Kind, uint Id);
