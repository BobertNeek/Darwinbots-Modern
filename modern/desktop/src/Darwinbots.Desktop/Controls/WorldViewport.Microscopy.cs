using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

/// <summary>
/// Wet-lab microscopy visuals for all pond mechanics:
/// organic vascular ties, typed projectiles &amp; impact splashes, deflated ghost corpses,
/// watercolor habitat biomes, beveled mineral-glass barriers, optical transfer-well teleporters,
/// eyepiece selection reticles, and god-mode dish tool cursors.
/// All common brushes, pens, radial gradients, and geometries are statically cached to stay inside frame budget.
/// </summary>
public sealed partial class WorldViewport
{
    internal const float PortalRadius = 180f;
    internal bool VerticalWall { get; set; }
    private float[]? _portalEntrance;
    internal float[]? PortalEntrance
    {
        get => _portalEntrance;
        set { _portalEntrance = value; InvalidateVisual(); }
    }

    private DishToolMode _activeDishTool = DishToolMode.None;
    private float _dishToolWorldRadius = 420f;
    private Point? _hoverPointer;
    private double? _userZoomOverride;

    private bool UseWetLabVisuals => _darkFieldBackdrop && RenderSkins;
    private bool UseModernFeatures => RenderSkins && (_darkFieldBackdrop || (!OldColors && !_snapshot.NativeCycle.HasValue));

    public DishToolMode ActiveDishTool
    {
        get => _activeDishTool;
        set
        {
            if (_activeDishTool == value) return;
            _activeDishTool = value;
            InvalidateVisual();
        }
    }

    public float DishToolWorldRadius
    {
        get => _dishToolWorldRadius;
        set
        {
            _dishToolWorldRadius = Math.Clamp(value, 80f, 2_000f);
            InvalidateVisual();
        }
    }

    public event Action<DishToolMode, float[]>? DishToolApplied;

    // 16-level cached internal energy glow brushes (zero per-frame allocations)
    private static readonly ImmutableSolidColorBrush[] BiolumCoreBrushes = Enumerable.Range(0, 16)
        .Select(i =>
        {
            var alpha = (byte)(24 + i * 11);
            return new ImmutableSolidColorBrush(Color.FromArgb(alpha, 215, 255, 245));
        }).ToArray();

    private static readonly ImmutableSolidColorBrush[] BiolumHaloBrushes = Enumerable.Range(0, 16)
        .Select(i =>
        {
            var alpha = (byte)(10 + i * 4);
            return new ImmutableSolidColorBrush(Color.FromArgb(alpha, 78, 226, 245));
        }).ToArray();

    // Cached armor & slime pens (used on legacy non-OrganicCellRenderer path)
    private static readonly ImmutablePen ShellPlateThin = new(0xd9cbd5e1, 1.5, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ShellPlateThick = new(0xeee2e8f0, 2.4, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush SlimeGelFill = new(0x224ade80);
    private static readonly ImmutablePen SlimeRingThin = new(0x774ade80, 1.2);
    private static readonly ImmutablePen SlimeRingThick = new(0xbb4ade80, 2.2);

    // ── Shot visual palette (calm wet-lab optical stains, no harsh neon) ──────────
    private static readonly ImmutableSolidColorBrush ShotEnergyHalo = new(0x3ce5a74f);     // -1 warm amber halo
    private static readonly ImmutableSolidColorBrush ShotEnergyFill = new(0xffe6a953);     // -1 warm amber siphon orb
    private static readonly ImmutableSolidColorBrush ShotEnergyCore = new(0xfffff2d6);     // -1 luminous center
    private static readonly ImmutablePen ShotEnergyWake = new(0x66e6a953, 1.6, lineCap: PenLineCap.Round);

    private static readonly ImmutableSolidColorBrush ShotGiftHalo = new(0x3a6cc9a4);       // -2 fresh mint energy gift
    private static readonly ImmutableSolidColorBrush ShotGiftFill = new(0xff7bd6ae);
    private static readonly ImmutableSolidColorBrush ShotGiftCore = new(0xffe8fff4);
    private static readonly ImmutablePen ShotGiftWake = new(0x5a7bd6ae, 1.5, lineCap: PenLineCap.Round);

    private static readonly ImmutableSolidColorBrush ShotBodyHalo = new(0x3ad96a6a);       // -6 crimson-coral body lance
    private static readonly ImmutableSolidColorBrush ShotBodyFill = new(0xffe06b6f);
    private static readonly ImmutablePen ShotBodyRim = new(0xccffd8d8, 0.75, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ShotBodyWake = new(0x66e06b6f, 1.8, lineCap: PenLineCap.Round);

    private static readonly ImmutableSolidColorBrush ShotVenomHalo = new(0x3858b9c7);      // -3 teal-cyan venom dart
    private static readonly ImmutablePen ShotVenomPen = new(0xff6bc8d6, 1.5, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush ShotVenomTip = new(0xffd7f9ff);
    private static readonly ImmutablePen ShotVenomWake = new(0x526bc8d6, 1.3, lineCap: PenLineCap.Round);

    private static readonly ImmutableSolidColorBrush ShotWasteHalo = new(0x289c7bb8);      // -4 soft plum waste puff
    private static readonly ImmutableSolidColorBrush ShotWasteFill = new(0xa89f7bb8);
    private static readonly ImmutableSolidColorBrush ShotWasteCore = new(0x72c5abd8);

    private static readonly ImmutableSolidColorBrush ShotPoisonHalo = new(0x3489c765);     // -5 olive-lime poison burr
    private static readonly ImmutableSolidColorBrush ShotPoisonFill = new(0xff96cf6c);
    private static readonly ImmutableSolidColorBrush ShotPoisonCore = new(0xff233422);
    private static readonly ImmutablePen ShotPoisonSpike = new(0xccbef095, 0.9, lineCap: PenLineCap.Round);

    private static readonly ImmutableSolidColorBrush ShotVirusCapsidFill = new(0x24d18ec4);// -7 viral capsid envelope
    private static readonly ImmutablePen ShotVirusCapsidRim = new(0x88dca6d4, 0.9);
    private static readonly ImmutablePen ShotVirusHelixA = new(0xffde93d2, 1.35, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ShotVirusHelixB = new(0xff82c7d9, 1.15, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ShotVirusRung = new(0xcceef7fb, 0.85, lineCap: PenLineCap.Round);

    private static readonly ImmutableSolidColorBrush ShotInfoHalo = new(0x2682bfd1);       // >0 info/memory pulse
    private static readonly ImmutablePen ShotInfoRing = new(0xbb9cd4e3, 1.25);
    private static readonly ImmutableSolidColorBrush ShotInfoCore = new(0xe0e8f7fc);

    private static readonly StreamGeometry EnergyTeardropGeometry = CreateEnergyTeardrop();
    private static readonly StreamGeometry BodyLanceGeometry = CreateBodyLance();
    private static readonly StreamGeometry VenomFangGeometry = CreateVenomFang();
    private static readonly StreamGeometry PoisonDiamondGeometry = CreatePoisonDiamond();

    // ── Vascular organic tie brushes & pens ───────────────────────────────────────
    private static readonly ImmutablePen BirthCordOuter = new(0x48a8c7be, 3.0, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen BirthCordInner = new(0x98d4e8e1, 1.1, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen SoftTendonOuter = new(0x50467a75, 3.4, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen SoftTendonBody = new(0xaa74b1a9, 1.7, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen SoftTendonLumen = new(0x70cfeae3, 0.75, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen HardTendonShadow = new(0x661b3336, 5.2, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen HardTendonSheath = new(0xd83b756e, 3.4, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen HardTendonCore = new(0xeeace2d4, 1.2, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen HardTendonBand = new(0x66d7f2ea, 1.0, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush TieSocketSoft = new(0x8874b1a9);
    private static readonly ImmutableSolidColorBrush TieSocketHard = new(0xbb46827b);
    private static readonly ImmutableSolidColorBrush TieSocketCore = new(0xb8c8ebe2);
    private static readonly ImmutableSolidColorBrush TieFlowShareHalo = new(0x4a69cfab);
    private static readonly ImmutableSolidColorBrush TieFlowShareBead = new(0xff84e3c1);
    private static readonly ImmutableSolidColorBrush TieFlowDrainHalo = new(0x4ce6a953);
    private static readonly ImmutableSolidColorBrush TieFlowDrainBead = new(0xfff0c175);
    private static readonly ImmutableSolidColorBrush TieFlowSpec = new(0xeeffffff);

    // ── Deflated ghost corpse brushes & pens ──────────────────────────────────────
    private static readonly ImmutableSolidColorBrush CorpseOuterHaze = new(0x208c9996);
    private static readonly ImmutableSolidColorBrush CorpseCytoplasm = new(0x469aa5a0);
    private static readonly ImmutablePen CorpseMembrane = new(0x98b5beb9, 1.1, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen CorpseInnerCrease = new(0x666c7773, 0.85, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush CorpseDebris = new(0x787d8784);

    // ── Wet-lab radial biome habitat brushes & pens ───────────────────────────────
    private static readonly RadialGradientBrush LightBiomeGrad = CreateBiomeGradient(
        Color.FromArgb(62, 238, 212, 134), Color.FromArgb(26, 224, 198, 122), Color.FromArgb(0, 224, 198, 122));
    private static readonly ImmutablePen LightBiomeEdge = new(0x52e6cf8a, 1.2);
    private static readonly ImmutablePen LightBiomeCaustic = new(0x40f7e7b4, 1.0, lineCap: PenLineCap.Round);

    private static readonly RadialGradientBrush ThermalBiomeGrad = CreateBiomeGradient(
        Color.FromArgb(72, 219, 126, 78), Color.FromArgb(28, 196, 106, 66), Color.FromArgb(0, 196, 106, 66));
    private static readonly ImmutablePen ThermalBiomeEdge = new(0x5cd88e64, 1.3);
    private static readonly ImmutablePen ThermalBiomeRing = new(0x48e8a67c, 1.1);

    private static readonly RadialGradientBrush CurrentBiomeGrad = CreateBiomeGradient(
        Color.FromArgb(56, 102, 174, 204), Color.FromArgb(24, 92, 158, 188), Color.FromArgb(0, 92, 158, 188));
    private static readonly ImmutablePen CurrentBiomeEdge = new(0x4c8cc4dc, 1.15);
    private static readonly ImmutablePen CurrentStreamPen = new(0x7a9ad4ea, 1.35, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen CurrentStreamFaint = new(0x449ad4ea, 0.95, lineCap: PenLineCap.Round);

    private static readonly RadialGradientBrush ViscosityBiomeGrad = CreateBiomeGradient(
        Color.FromArgb(70, 154, 118, 72), Color.FromArgb(30, 128, 98, 60), Color.FromArgb(0, 128, 98, 60));
    private static readonly ImmutablePen ViscosityBiomeEdge = new(0x58b89566, 1.2);
    private static readonly ImmutableSolidColorBrush ViscositySpeck = new(0x58caa87c);

    private static readonly RadialGradientBrush ToxinBiomeGrad = CreateBiomeGradient(
        Color.FromArgb(68, 166, 116, 192), Color.FromArgb(26, 142, 98, 168), Color.FromArgb(0, 142, 98, 168));
    private static readonly ImmutablePen ToxinBiomeEdge = new(0x5cb992ce, 1.25);
    private static readonly ImmutablePen ToxinBubblePen = new(0x52cdaee0, 0.95);

    private static readonly ImmutableSolidColorBrush BiomePillBg = new(0x9e253139);
    private static readonly ImmutablePen BiomePillBorder = new(0x64677c88, 0.85);
    private static readonly ImmutableSolidColorBrush BiomeLabelBrush = new(0xdde4edf0);

    // ── Mineral-glass barriers & specimen-transfer vortex teleporters ─────────────
    private static readonly ImmutableSolidColorBrush BarrierShadowBrush = new(0x360d151a);
    private static readonly ImmutablePen BarrierBevelHighlight = new(0x66d4e4ea, 1.0, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen BarrierInnerHairline = new(0x4488a2ae, 0.85);
    private static readonly ImmutablePen BarrierSelectedPen = new(0xe07ecfc1, 2.0);
    private static readonly ImmutablePen BarrierGlassHatch = new(0x28cfe2ea, 0.85, lineCap: PenLineCap.Round);

    private static readonly RadialGradientBrush TeleporterWellGrad = CreateBiomeGradient(
        Color.FromArgb(92, 96, 180, 198), Color.FromArgb(38, 70, 142, 162), Color.FromArgb(6, 56, 118, 138));
    private static readonly RadialGradientBrush FileTeleporterWellGrad = CreateBiomeGradient(
        Color.FromArgb(92, 102, 174, 130), Color.FromArgb(38, 74, 138, 98), Color.FromArgb(6, 58, 112, 78));
    private static readonly ImmutablePen TeleporterRimPen = new(0xba82cedd, 1.6);
    private static readonly ImmutablePen TeleporterInnerArc = new(0x88b8e7f0, 1.15, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen FileTeleporterRimPen = new(0xba86c99e, 1.6);
    private static readonly ImmutablePen FileTeleporterInnerArc = new(0x88bce5c8, 1.15, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen TeleporterSelectedPen = new(0xe6dfa255, 2.2);
    private static readonly Pen TeleporterLinkArcPen = new(new SolidColorBrush(Color.FromUInt32(0x5882cedd)), 1.1, DashStyle.Dash);

    // ── Eyepiece selection reticle (wet-lab mode) ─────────────────────────────────
    private static readonly ImmutablePen WetLabSelectionHalo = new(0x55FFBA50, 5.5);
    private static readonly ImmutablePen WetLabSelectionRing = new(0xFFFFD385, 1.65);
    private static readonly ImmutablePen WetLabSelectionTick = new(0xFFFFCD75, 2.0, lineCap: PenLineCap.Round);

    // ── Dish tool cursor pens (calm wet-lab palette) ──────────────────────────────
    private static readonly Pen MutagenCursorPen = new(new SolidColorBrush(Color.FromUInt32(0xccb892d4)), 1.8, DashStyle.Dash);
    private static readonly ImmutableSolidColorBrush MutagenCursorFill = new(0x20b892d4);
    private static readonly Pen NutrientCursorPen = new(new SolidColorBrush(Color.FromUInt32(0xcc77c79b)), 1.8);
    private static readonly ImmutableSolidColorBrush NutrientCursorFill = new(0x2077c79b);
    private static readonly Pen BarrierCursorPen = new(new SolidColorBrush(Color.FromUInt32(0xcc82bfd4)), 1.8);
    private static readonly ImmutableSolidColorBrush BarrierCursorFill = new(0x2082bfd4);

    public void ApplyDirectorTarget(DirectorTarget target)
    {
        if (Bounds.Width <= 1 || Bounds.Height <= 1) return;
        if (IsFollowing) StopFollowing();
        _zoom = Math.Clamp(_userZoomOverride ?? target.TargetZoom, 0.35, 6.0);
        _pan = ClampPan(new Vector(
            Bounds.Width / 2.0 - target.WorldX * ScaleX * _zoom,
            Bounds.Height / 2.0 - target.WorldY * ScaleY * _zoom));
        InvalidateVisual();
    }

    public bool TryHandleDishToolClick(PointerPressedEventArgs e)
    {
        if (_activeDishTool == DishToolMode.None) return false;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return false;
        var worldPos = WorldPoint(point.Position);
        DishToolApplied?.Invoke(_activeDishTool, worldPos);
        e.Handled = true;
        return true;
    }

    public void UpdateDishToolHover(Point? pointer)
    {
        if (_activeDishTool == DishToolMode.None && _hoverPointer is null) return;
        _hoverPointer = pointer;
        InvalidateVisual();
    }

    private void DrawMicroscopyOverlays(
        DrawingContext context,
        OrganismSnapshot organism,
        Point center,
        double radius,
        int aim)
    {
        if (radius < 4.0) return;

        var energyNorm = Math.Clamp(organism.Energy / 6_000.0, 0.0, 1.0);
        var bin = Math.Clamp((int)(energyNorm * 15.0), 0, 15);
        var pulse = _disableCellPulse ? 1.0 : 1.0 + 0.05 * Math.Sin((_snapshot.Tick + organism.Slot * 7) * 0.16);
        var aimRad = -aim / 200.0;

        if (energyNorm > 0.08)
        {
            var haloR = radius * 0.72 * pulse;
            context.DrawEllipse(BiolumHaloBrushes[bin], null, center, haloR, haloR);
            var coreR = radius * (0.18 + 0.20 * energyNorm) * pulse;
            var coreCenter = new Point(
                center.X + Math.Cos(aimRad) * radius * 0.14,
                center.Y + Math.Sin(aimRad) * radius * 0.14);
            context.DrawEllipse(BiolumCoreBrushes[bin], null, coreCenter, coreR, coreR);
        }

        if (organism.Slime > 0)
        {
            var slimeNorm = Math.Clamp(organism.Slime / 1_000.0, 0.0, 1.0);
            var slimeRadius = radius * (1.10 + 0.10 * slimeNorm);
            context.DrawEllipse(
                SlimeGelFill,
                slimeNorm > 0.45 ? SlimeRingThick : SlimeRingThin,
                center, slimeRadius, slimeRadius);
        }

        if (organism.Shell > 0)
        {
            var shellNorm = Math.Clamp(organism.Shell / 1_000.0, 0.0, 1.0);
            var segments = 3 + (int)Math.Round(shellNorm * 5.0);
            var armorRadius = radius * 1.02;
            var pen = shellNorm > 0.5 ? ShellPlateThick : ShellPlateThin;
            var sector = Math.Tau / segments;
            var arcSpan = sector * 0.66;
            for (var i = 0; i < segments; i++)
            {
                var a0 = aimRad + i * sector;
                var am = a0 + arcSpan * 0.5;
                var a1 = a0 + arcSpan;
                var p0 = new Point(center.X + Math.Cos(a0) * armorRadius, center.Y + Math.Sin(a0) * armorRadius);
                var pm = new Point(center.X + Math.Cos(am) * (armorRadius + 0.8), center.Y + Math.Sin(am) * (armorRadius + 0.8));
                var p1 = new Point(center.X + Math.Cos(a1) * armorRadius, center.Y + Math.Sin(a1) * armorRadius);
                context.DrawLine(pen, p0, pm);
                context.DrawLine(pen, pm, p1);
            }
        }
    }

    private bool TryDrawMicroscopyShot(DrawingContext context, ShotSnapshot shot, Point pos, double scaleX, double scaleY)
    {
        var wetLab = UseWetLabVisuals;
        if (!wetLab && shot.Kind is not (-1 or -3 or -4 or -5 or -6 or -7)) return false;
        if (wetLab && shot.Kind < -7 && shot.Kind != -100) return false;
        if (!IsOnScreen(pos, 26)) return true;

        var startPt = new Point(shot.Start[0] * scaleX + _pan.X, shot.Start[1] * scaleY + _pan.Y);
        var vx = shot.Velocity is { Length: 2 } ? shot.Velocity[0] * scaleX : pos.X - startPt.X;
        var vy = shot.Velocity is { Length: 2 } ? shot.Velocity[1] * scaleY : pos.Y - startPt.Y;
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var angle = speed > 1e-4 ? Math.Atan2(vy, vx) : Math.Atan2(pos.Y - startPt.Y, pos.X - startPt.X);
        var scale = Math.Clamp(0.95 + _zoom * 0.25, 0.95, 2.35);

        // Tapered motion wake behind moving projectiles
        if (wetLab && speed > 0.25 && shot.Kind is -1 or -2 or -3 or -6)
        {
            var wakeLen = Math.Clamp(speed * 0.9, 6.0 * scale, 20.0 * scale);
            var ux = Math.Cos(angle);
            var uy = Math.Sin(angle);
            var wakeTail = new Point(pos.X - ux * wakeLen, pos.Y - uy * wakeLen);
            var wakePen = shot.Kind switch
            {
                -2 => ShotGiftWake,
                -3 => ShotVenomWake,
                -6 => ShotBodyWake,
                _ => ShotEnergyWake,
            };
            context.DrawLine(wakePen, wakeTail, pos);
        }

        // Death poff / particle burst shot (-100) in wet-lab mode: delicate cytoplasmic droplet
        if (wetLab && shot.Kind == -100)
        {
            var dropColor = shot.Color is { } c && c != 0 ? Color.FromUInt32(c) : Color.FromRgb(182, 206, 202);
            var r = Math.Clamp(2.2 * scale, 1.8, 4.5);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(46, dropColor.R, dropColor.G, dropColor.B)), null, pos, r * 1.9, r * 1.9);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(185, dropColor.R, dropColor.G, dropColor.B)), null, pos, r, r);
            return true;
        }

        var (sin, cos) = Math.SinCos(angle);
        var matrix = new Matrix(cos * scale, sin * scale, -sin * scale, cos * scale, pos.X, pos.Y);
        using var _ = context.PushTransform(matrix);

        switch (shot.Kind)
        {
            case -1: // Warm amber energy feeding siphon orb
                context.DrawEllipse(ShotEnergyHalo, null, new Point(0.4, 0), 6.2, 4.4);
                context.DrawGeometry(ShotEnergyFill, null, EnergyTeardropGeometry);
                context.DrawEllipse(ShotEnergyCore, null, new Point(1.6, 0), 1.45, 1.15);
                return true;

            case -2: // Fresh mint energy gift droplet
                context.DrawEllipse(ShotGiftHalo, null, new Point(0.2, 0), 5.6, 4.2);
                context.DrawGeometry(ShotGiftFill, null, EnergyTeardropGeometry);
                context.DrawEllipse(ShotGiftCore, null, new Point(1.4, 0), 1.35, 1.05);
                return true;

            case -6: // Crimson-coral barbed body lance
                context.DrawEllipse(ShotBodyHalo, null, new Point(0.5, 0), 6.8, 4.4);
                context.DrawGeometry(ShotBodyFill, ShotBodyRim, BodyLanceGeometry);
                return true;

            case -3: // Teal-cyan forked venom dart
                context.DrawEllipse(ShotVenomHalo, null, new Point(1.0, 0), 6.0, 4.2);
                context.DrawGeometry(null, ShotVenomPen, VenomFangGeometry);
                context.DrawEllipse(ShotVenomTip, null, new Point(4.2, -0.75), 1.0, 1.0);
                context.DrawEllipse(ShotVenomTip, null, new Point(4.2, 0.75), 1.0, 1.0);
                return true;

            case -4: // Multi-lobe translucent plum waste cloud
                context.DrawEllipse(ShotWasteHalo, null, new Point(0, 0), 6.2, 5.4);
                context.DrawEllipse(ShotWasteFill, null, new Point(-1.8, -1.0), 2.6, 2.3);
                context.DrawEllipse(ShotWasteFill, null, new Point(1.8, -0.3), 2.4, 2.1);
                context.DrawEllipse(ShotWasteFill, null, new Point(0.1, 1.6), 2.2, 1.9);
                context.DrawEllipse(ShotWasteCore, null, new Point(-0.3, -0.2), 1.5, 1.4);
                return true;

            case -5: // Spiky olive-lime poison burr spore
                context.DrawEllipse(ShotPoisonHalo, null, new Point(0, 0), 5.8, 5.8);
                for (var s = 0; s < 6; s++)
                {
                    var a = s * (Math.Tau / 6.0);
                    context.DrawLine(ShotPoisonSpike,
                        new Point(Math.Cos(a) * 2.4, Math.Sin(a) * 2.4),
                        new Point(Math.Cos(a) * 5.2, Math.Sin(a) * 5.2));
                }
                context.DrawGeometry(ShotPoisonFill, null, PoisonDiamondGeometry);
                context.DrawEllipse(ShotPoisonCore, null, new Point(0, 0), 1.25, 1.25);
                return true;

            case -7: // Encapsulated helical RNA virus packet
                context.DrawEllipse(ShotVirusCapsidFill, ShotVirusCapsidRim, new Point(0, 0), 7.2, 4.2);
                DrawVirusHelix(context);
                return true;

            default:
                if (wetLab && shot.Kind > 0)
                {
                    // Info / memory signal shot: translucent cyan concentric signal pulse
                    context.DrawEllipse(ShotInfoHalo, ShotInfoRing, new Point(0, 0), 4.2, 4.2);
                    context.DrawEllipse(ShotInfoCore, null, new Point(0, 0), 1.5, 1.5);
                    return true;
                }
                return false;
        }
    }

    private void DrawWetLabShotImpact(DrawingContext context, ShotSnapshot shot, Point center, double scaleX, double scaleY)
    {
        if (!IsOnScreen(center, 28)) return;
        var baseR = Math.Clamp(22.0 * Math.Min(scaleX, scaleY), 4.5, 13.0);
        var tint = shot.Kind switch
        {
            -1 => Color.FromRgb(236, 174, 88),   // Energy siphon amber
            -2 => Color.FromRgb(123, 214, 174),  // Energy gift mint
            -3 => Color.FromRgb(107, 200, 214),  // Venom cyan
            -4 => Color.FromRgb(168, 132, 196),  // Waste plum
            -5 => Color.FromRgb(150, 207, 108),  // Poison lime
            -6 => Color.FromRgb(228, 110, 114),  // Body lance coral
            -7 => Color.FromRgb(222, 147, 210),  // Virus lavender
            _ => Color.FromRgb(156, 212, 227),   // Info pulse sky
        };

        // Soft expanding optical splash ring + bright impact bead + 5 tiny radial micro-droplets
        var outerGlow = new SolidColorBrush(Color.FromArgb(44, tint.R, tint.G, tint.B));
        var ripplePen = new Pen(new SolidColorBrush(Color.FromArgb(180, tint.R, tint.G, tint.B)), 1.35);
        var coreBrush = new SolidColorBrush(Color.FromArgb(220, (byte)Math.Min(255, tint.R + 36), (byte)Math.Min(255, tint.G + 36), (byte)Math.Min(255, tint.B + 36)));
        var dropletBrush = new SolidColorBrush(Color.FromArgb(175, tint.R, tint.G, tint.B));

        context.DrawEllipse(outerGlow, null, center, baseR * 1.45, baseR * 1.45);
        context.DrawEllipse(null, ripplePen, center, baseR * 1.05, baseR * 1.05);
        context.DrawEllipse(coreBrush, null, center, baseR * 0.36, baseR * 0.36);

        var seedAngle = ((shot.Owner.Slot * 17 + (int)_snapshot.Tick) % 36) * (Math.Tau / 36.0);
        for (var i = 0; i < 5; i++)
        {
            var a = seedAngle + i * (Math.Tau / 5.0);
            var dist = baseR * (1.28 + (i % 2) * 0.24);
            var dropPt = new Point(center.X + Math.Cos(a) * dist, center.Y + Math.Sin(a) * dist);
            var dropR = Math.Clamp(baseR * 0.14, 0.9, 2.0);
            context.DrawEllipse(dropletBrush, null, dropPt, dropR, dropR);
        }
    }

    private static void DrawVirusHelix(DrawingContext context)
    {
        // Two crossing helical strands + 3 transverse base-pair rungs
        context.DrawLine(ShotVirusRung, new Point(-3.4, -1.7), new Point(-3.4, 1.7));
        context.DrawLine(ShotVirusRung, new Point(0.4, -1.7), new Point(0.4, 1.7));
        context.DrawLine(ShotVirusRung, new Point(3.9, -1.6), new Point(3.9, 1.6));

        context.DrawLine(ShotVirusHelixA, new Point(-5.4, -2.1), new Point(-1.5, 2.1));
        context.DrawLine(ShotVirusHelixA, new Point(-1.5, 2.1), new Point(2.4, -2.1));
        context.DrawLine(ShotVirusHelixA, new Point(2.4, -2.1), new Point(5.4, 1.9));

        context.DrawLine(ShotVirusHelixB, new Point(-5.4, 2.1), new Point(-1.5, -2.1));
        context.DrawLine(ShotVirusHelixB, new Point(-1.5, -2.1), new Point(2.4, 2.1));
        context.DrawLine(ShotVirusHelixB, new Point(2.4, 2.1), new Point(5.4, -1.9));
    }

    private void DrawOrganicTies(DrawingContext context, double scaleX, double scaleY)
    {
        var modernLook = UseModernFeatures;
        var radiusScale = Math.Min(scaleX, scaleY);
        Dictionary<OrganismKey, double>? radiusByKey = null;
        if (modernLook && _snapshot.RenderInstances.Count > 0)
        {
            radiusByKey = new Dictionary<OrganismKey, double>(_snapshot.RenderInstances.Count);
            foreach (var inst in _snapshot.RenderInstances)
            {
                var proj = inst.Radius * radiusScale;
                radiusByKey[KeyOf(inst)] = RenderedRadius(proj, _darkFieldBackdrop || proj >= 6);
            }
        }

        foreach (var tie in _snapshot.Ties)
        {
            if (!_organismsByKey.TryGetValue(tie.First, out var first)
                || !_organismsByKey.TryGetValue(tie.Second, out var second))
                continue;

            var c0 = new Point(first.Position[0] * scaleX + _pan.X, first.Position[1] * scaleY + _pan.Y);
            var c1 = new Point(second.Position[0] * scaleX + _pan.X, second.Position[1] * scaleY + _pan.Y);

            if (!modernLook)
            {
                context.DrawLine(ClassicTie, c0, c1);
                continue;
            }

            var dx = c1.X - c0.X;
            var dy = c1.Y - c0.Y;
            var centerSpan = Math.Sqrt(dx * dx + dy * dy);
            if (centerSpan < 1.0) continue;

            var ux = dx / centerSpan;
            var uy = dy / centerSpan;

            // Trim endpoints cleanly to each cell's membrane rim (leave slight overlap so socket fuses seamlessly)
            var r0 = radiusByKey is not null && radiusByKey.TryGetValue(tie.First, out var rad0) ? rad0 * 0.88 : 0.0;
            var r1 = radiusByKey is not null && radiusByKey.TryGetValue(tie.Second, out var rad1) ? rad1 * 0.88 : 0.0;
            var start = centerSpan > r0 + r1 + 3.0
                ? new Point(c0.X + ux * r0, c0.Y + uy * r0)
                : c0;
            var end = centerSpan > r0 + r1 + 3.0
                ? new Point(c1.X - ux * r1, c1.Y - uy * r1)
                : c1;

            var sdx = end.X - start.X;
            var sdy = end.Y - start.Y;
            var span = Math.Sqrt(sdx * sdx + sdy * sdy);
            if (span < 1.0) continue;

            // Organic slack/tension bend: slack ties gently curve, taut ties pull straighter
            var restScreen = Math.Max(4.0, tie.RestLength * radiusScale);
            var stretchRatio = Math.Clamp(centerSpan / restScreen, 0.5, 2.0);
            var slackFactor = Math.Clamp(1.35 - stretchRatio * 0.55, 0.25, 1.1);
            var nx = -sdy / span;
            var ny = sdx / span;
            var sign = ((tie.First.Slot ^ tie.Second.Slot) & 1) == 0 ? 1.0 : -1.0;
            var sway = Math.Sin((_snapshot.Tick + tie.First.Slot * 5) * 0.06) * 0.9;
            var bend = Math.Min(9.0, span * 0.11 * slackFactor) * sign + sway;
            var ctrl = new Point((start.X + end.X) * 0.5 + nx * bend, (start.Y + end.Y) * 0.5 + ny * bend);

            var curve = new StreamGeometry();
            using (var g = curve.Open())
            {
                g.BeginFigure(start, false);
                g.QuadraticBezierTo(ctrl, end);
                g.EndFigure(false);
            }

            var isYoungBirthCord = !tie.Hardened && tie.Last > 0 && tie.Last < 8;
            if (tie.Hardened)
            {
                // Hardened vascular ligament: shadow backing, calcified sheath, bright lumen, and subtle ridge bands
                context.DrawGeometry(null, HardTendonShadow, curve);
                context.DrawGeometry(null, HardTendonSheath, curve);
                context.DrawGeometry(null, HardTendonCore, curve);

                if (span >= 18.0)
                {
                    var bands = Math.Clamp((int)(span / 12.0), 2, 7);
                    for (var b = 1; b < bands; b++)
                    {
                        var bt = b / (double)bands;
                        var bPt = EvalQuadratic(start, ctrl, end, bt);
                        var tangent = EvalQuadraticTangent(start, ctrl, end, bt);
                        var tLen = Math.Sqrt(tangent.X * tangent.X + tangent.Y * tangent.Y);
                        if (tLen < 1e-3) continue;
                        var bnx = -tangent.Y / tLen * 2.2;
                        var bny = tangent.X / tLen * 2.2;
                        context.DrawLine(HardTendonBand, new Point(bPt.X - bnx, bPt.Y - bny), new Point(bPt.X + bnx, bPt.Y + bny));
                    }
                }
            }
            else if (isYoungBirthCord)
            {
                context.DrawGeometry(null, BirthCordOuter, curve);
                context.DrawGeometry(null, BirthCordInner, curve);
            }
            else
            {
                // Soft living cytoplasmic bridge
                context.DrawGeometry(null, SoftTendonOuter, curve);
                context.DrawGeometry(null, SoftTendonBody, curve);
                context.DrawGeometry(null, SoftTendonLumen, curve);
            }

            // Flared membrane attachment sockets where the tie fuses into each cell wall
            if (span >= 8.0)
            {
                var socketBrush = tie.Hardened ? TieSocketHard : TieSocketSoft;
                var socketR = tie.Hardened ? 2.7 : 2.1;
                context.DrawEllipse(socketBrush, null, start, socketR, socketR);
                context.DrawEllipse(TieSocketCore, null, start, socketR * 0.45, socketR * 0.45);
                context.DrawEllipse(socketBrush, null, end, socketR, socketR);
                context.DrawEllipse(TieSocketCore, null, end, socketR * 0.45, socketR * 0.45);
            }

            // Pulsing nutrient vesicles flowing along the vascular tie (amber = feeding drain, mint = sharing)
            if (Math.Abs(tie.EnergyFlow) > 0.01f)
            {
                var isDrain = Math.Abs(tie.EnergyFlow) > 6.0f && tie.EnergyFlow < 0f;
                var haloBrush = isDrain ? TieFlowDrainHalo : TieFlowShareHalo;
                var beadBrush = isDrain ? TieFlowDrainBead : TieFlowShareBead;
                var beadCount = span >= 34.0 ? 2 : 1;
                for (var i = 0; i < beadCount; i++)
                {
                    var phase = ((_snapshot.Tick + tie.First.Slot * 3u + (ulong)(i * 8)) % 16) / 16.0;
                    var t = tie.EnergyFlow > 0 ? phase : 1.0 - phase;
                    var beadCenter = EvalQuadratic(start, ctrl, end, t);
                    context.DrawEllipse(haloBrush, null, beadCenter, 4.8, 4.8);
                    context.DrawEllipse(beadBrush, null, beadCenter, 2.3, 2.3);
                    context.DrawEllipse(TieFlowSpec, null, new Point(beadCenter.X - 0.6, beadCenter.Y - 0.6), 0.75, 0.75);
                }
            }
        }
    }

    private void DrawWetLabCorpse(DrawingContext context, CorpseSnapshot corpse, Point center, double radius)
    {
        if (!IsOnScreen(center, radius + 6)) return;
        // Pale deflated ghost membrane with subtle lysis indentation and faded inner detritus
        context.DrawEllipse(CorpseOuterHaze, null, center, radius * 1.24, radius * 1.14);

        var seed = corpse.UniqueId != 0 ? corpse.UniqueId : (ulong)(corpse.Species * 37 + corpse.Age);
        var angle = (seed % 360) * (Math.PI / 180.0);
        const int segments = 14;
        var membrane = new StreamGeometry();
        using (var g = membrane.Open())
        {
            for (var i = 0; i <= segments; i++)
            {
                var a = angle + i * (Math.Tau / segments);
                // Crenated deflated silhouette (slight inward pinch on one side)
                var wobble = 0.88 + 0.14 * Math.Cos(a * 3.0 + (seed % 7)) - 0.12 * Math.Exp(-Math.Pow(Math.Sin(a * 0.5), 2) * 5.0);
                var pt = new Point(center.X + Math.Cos(a) * radius * wobble, center.Y + Math.Sin(a) * radius * wobble * 0.92);
                if (i == 0) g.BeginFigure(pt, true);
                else g.LineTo(pt);
            }
            g.EndFigure(true);
        }
        context.DrawGeometry(CorpseCytoplasm, CorpseMembrane, membrane);

        if (radius >= 4.0)
        {
            // Faded internal crease + 2-3 cytoplasmic debris granules
            var c1 = new Point(center.X - radius * 0.34, center.Y - radius * 0.14);
            var c2 = new Point(center.X + radius * 0.28, center.Y + radius * 0.22);
            context.DrawLine(CorpseInnerCrease, c1, c2);
            context.DrawEllipse(CorpseDebris, null, new Point(center.X - radius * 0.22, center.Y + radius * 0.18), radius * 0.16, radius * 0.14);
            context.DrawEllipse(CorpseDebris, null, new Point(center.X + radius * 0.24, center.Y - radius * 0.20), radius * 0.13, radius * 0.13);
        }
    }

    private void DrawWetLabObstacle(DrawingContext context, ObstacleSnapshot obstacle, Rect rect, bool selected)
    {
        if (!IsOnScreen(rect.Center, Math.Max(rect.Width, rect.Height) * 0.6 + 10)) return;
        var corner = Math.Clamp(Math.Min(rect.Width, rect.Height) * 0.18, 3.0, 12.0);
        var rounded = new RoundedRect(rect, corner);
        var baseColor = Color.FromUInt32(obstacle.Color);
        var isTransparentGlass = string.Equals(obstacle.VisionPolicy, "transparent", StringComparison.OrdinalIgnoreCase);

        // Soft cast shadow under the lab chamber wall
        var shadowRect = new RoundedRect(new Rect(rect.X + 2.5, rect.Y + 3.0, rect.Width, rect.Height), corner);
        context.DrawRectangle(BarrierShadowBrush, null, shadowRect);

        if (_snapshot.CampaignProgress?.Fen is { StationX: > 0 } fen
            && obstacle.Minimum[0] < fen.StationX && obstacle.Maximum[0] > fen.StationX)
        {
            DrawFenStation(context, rounded, fen, selected);
            return;
        }

        // Frosted mineral-glass gradient body
        var alpha = isTransparentGlass
            ? (byte)Math.Clamp(obstacle.Opacity * 95f, 38f, 110f)
            : (byte)Math.Clamp(obstacle.Opacity * 195f, 90f, 215f);
        var topTone = Color.FromArgb(alpha,
            (byte)Math.Clamp((baseColor.R * 0.45) + 74, 62, 178),
            (byte)Math.Clamp((baseColor.G * 0.45) + 84, 72, 188),
            (byte)Math.Clamp((baseColor.B * 0.45) + 92, 80, 196));
        var botTone = Color.FromArgb(alpha,
            (byte)Math.Clamp((baseColor.R * 0.32) + 38, 34, 126),
            (byte)Math.Clamp((baseColor.G * 0.32) + 46, 42, 136),
            (byte)Math.Clamp((baseColor.B * 0.32) + 52, 48, 144));
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.2, 1, RelativeUnit.Relative),
            GradientStops = [new GradientStop(topTone, 0), new GradientStop(botTone, 1)],
        };

        IPen rimPen = selected
            ? BarrierSelectedPen
            : new Pen(new SolidColorBrush(Color.FromArgb(165, 162, 188, 198)), 1.25);
        context.DrawRectangle(fill, rimPen, rounded);

        // Top bevel specular highlight + subtle inner refraction frame
        if (rect.Width > 10 && rect.Height > 10)
        {
            var inset = rect.Deflate(2.2);
            context.DrawRectangle(null, BarrierInnerHairline, new RoundedRect(inset, Math.Max(1.5, corner - 2.0)));
            context.DrawLine(BarrierBevelHighlight,
                new Point(rect.Left + corner, rect.Top + 1.4),
                new Point(rect.Right - corner, rect.Top + 1.4));

            // Subtle glass diagonal sheen streaks across wide barriers
            var step = Math.Clamp(Math.Min(rect.Width, rect.Height) * 0.65, 16.0, 34.0);
            for (var x = rect.Left + 8; x < rect.Right - 8; x += step)
            {
                var x2 = Math.Min(rect.Right - 4, x + Math.Min(rect.Height - 6, 18.0));
                var y2 = Math.Min(rect.Bottom - 4, rect.Top + 4 + (x2 - x));
                if (x2 > x + 3 && y2 > rect.Top + 6)
                    context.DrawLine(BarrierGlassHatch, new Point(x, rect.Top + 4), new Point(x2, y2));
            }
        }
    }

    private void DrawWetLabTeleporter(
        DrawingContext context,
        Point center,
        double radius,
        bool isFileTeleporter,
        bool highlighted,
        bool inbound,
        bool outbound,
        Point? destination)
    {
        if (!IsOnScreen(center, radius + 14) && (destination is not { } exit || !IsOnScreen(exit, 12))) return;

        // Subtle curved trajectory link for intra-sim teleporters with fixed destination
        if (destination is { } dest && !isFileTeleporter)
        {
            var mid = new Point((center.X + dest.X) * 0.5, (center.Y + dest.Y) * 0.5 - 18.0);
            var link = new StreamGeometry();
            using (var g = link.Open())
            {
                g.BeginFigure(center, false);
                g.QuadraticBezierTo(mid, dest);
                g.EndFigure(false);
            }
            context.DrawGeometry(null, TeleporterLinkArcPen, link);
            DrawPortalExit(context, mid, dest);
        }

        var wellGrad = isFileTeleporter ? FileTeleporterWellGrad : TeleporterWellGrad;
        var rimPen = highlighted ? TeleporterSelectedPen : (isFileTeleporter ? FileTeleporterRimPen : TeleporterRimPen);
        var arcPen = isFileTeleporter ? FileTeleporterInnerArc : TeleporterInnerArc;

        context.DrawEllipse(wellGrad, rimPen, center, radius, radius);
        context.DrawEllipse(null, arcPen, center, radius * 0.68, radius * 0.68);

        // Slowly rotating smooth optical meniscus arcs (inward or outward spin)
        var spinDir = outbound && !inbound ? -1.0 : 1.0;
        var phase = _snapshot.Tick * 0.045 * spinDir;
        var arcR = radius * 0.44;
        for (var i = 0; i < 3; i++)
        {
            var a0 = phase + i * (Math.Tau / 3.0);
            var a1 = a0 + 0.85;
            var am = (a0 + a1) * 0.5;
            var p0 = new Point(center.X + Math.Cos(a0) * arcR, center.Y + Math.Sin(a0) * arcR);
            var ctrl = new Point(center.X + Math.Cos(am) * (arcR * 1.15), center.Y + Math.Sin(am) * (arcR * 1.15));
            var p1 = new Point(center.X + Math.Cos(a1) * arcR, center.Y + Math.Sin(a1) * arcR);
            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(p0, false);
                g.QuadraticBezierTo(ctrl, p1);
                g.EndFigure(false);
            }
            context.DrawGeometry(null, arcPen, arc);
        }

        // Center optical aperture dot
        var apertureR = Math.Clamp(radius * 0.14, 1.8, 4.2);
        context.DrawEllipse(isFileTeleporter ? TieFlowShareBead : ShotVenomTip, null, center, apertureR, apertureR);
    }

    private static void DrawWetLabSelectionRim(DrawingContext context, SelectionRim rim)
    {
        var r = rim.Radius + 4.0;
        context.DrawEllipse(null, WetLabSelectionHalo, rim.Center, r + 1.0, r + 1.0);
        context.DrawEllipse(null, WetLabSelectionRing, rim.Center, r, r);

        // Four delicate eyepiece vernier compass ticks around the selected specimen
        var tickInner = r + 1.5;
        var tickOuter = r + Math.Clamp(r * 0.22, 4.0, 7.5);
        for (var i = 0; i < 4; i++)
        {
            var a = i * (Math.PI * 0.5);
            var ca = Math.Cos(a);
            var sa = Math.Sin(a);
            context.DrawLine(WetLabSelectionTick,
                new Point(rim.Center.X + ca * tickInner, rim.Center.Y + sa * tickInner),
                new Point(rim.Center.X + ca * tickOuter, rim.Center.Y + sa * tickOuter));
        }
    }

    private static readonly ImmutableSolidColorBrush Mote = new(Color.FromArgb(57, 162, 233, 214));
    private static readonly ImmutableSolidColorBrush MoteGlow = new(Color.FromArgb(10, 130, 211, 189));

    private static void DrawDriftingMotes(DrawingContext context, Rect field, ulong tick)
    {
        // Stable positions at a given tick mean that pausing also stills the water.
        using var clip = context.PushClip(field);
        for (var i = 0; i < 66; i++)
        {
            var t = tick * (0.00011 + i % 5 * 0.000017);
            var x = (0.61803398875 * i + 0.37 + t * 0.34) % 1;
            var y = 1 - (0.75487766625 * i + 0.53 + t) % 1;
            var point = new Point(field.X + field.Width * x, field.Y + field.Height * y);
            var r = 0.55 + 0.23 * (i % 4);
            if (i % 3 == 0) context.DrawEllipse(MoteGlow, null, point, r * 3, r * 3);
            context.DrawEllipse(Mote, null, point, r, r);
        }
    }

    private void DrawScentPuffs(DrawingContext context)
    {
        if (_snapshot.Scents.Count == 0) return;
        var scaleX = ScaleX * _zoom;
        var scaleY = ScaleY * _zoom;
        var baseRadius = Math.Clamp(Math.Min(scaleX, scaleY) * 65.0, 9.0, 44.0);

        foreach (var puff in _snapshot.Scents)
        {
            var pt = new Point(puff.Position[0] * scaleX + _pan.X, puff.Position[1] * scaleY + _pan.Y);
            if (!IsOnScreen(pt, baseRadius + 4)) continue;
            var alpha = (byte)Math.Clamp(puff.Strength * 52.0, 6.0, 56.0);
            var tint = puff.Kind switch
            {
                2 => Color.FromArgb(alpha, 228, 124, 114), // Danger scent (soft coral)
                3 => Color.FromArgb(alpha, 134, 212, 186), // Home scent (soft sage)
                _ => Color.FromArgb(alpha, 232, 198, 114), // Food scent (warm gold)
            };
            var r = baseRadius * (0.65 + (1.0 - puff.Strength) * 0.65);
            context.DrawEllipse(new SolidColorBrush(tint), null, pt, r, r);
        }
    }

    private void DrawBiomeZones(DrawingContext context)
    {
        if (_snapshot.Biomes.Count == 0) return;
        var scaleX = ScaleX * _zoom;
        var scaleY = ScaleY * _zoom;

        foreach (var zone in _snapshot.Biomes)
        {
            var center = new Point(zone.Center[0] * scaleX + _pan.X, zone.Center[1] * scaleY + _pan.Y);
            var rx = zone.Radius * scaleX;
            var ry = zone.Radius * scaleY;
            if (!IsOnScreen(center, Math.Max(rx, ry) + 16)) continue;

            var (fill, edge) = zone.Kind switch
            {
                "thermal_vent" => (ThermalBiomeGrad, ThermalBiomeEdge),
                "fluid_current" => (CurrentBiomeGrad, CurrentBiomeEdge),
                "viscosity_zone" => (ViscosityBiomeGrad, ViscosityBiomeEdge),
                "toxin_pocket" => (ToxinBiomeGrad, ToxinBiomeEdge),
                _ => (LightBiomeGrad, LightBiomeEdge),
            };

            context.DrawEllipse(fill, edge, center, rx, ry);

            if (zone.Kind == "light_zone" || (zone.Kind is not ("thermal_vent" or "fluid_current" or "viscosity_zone" or "toxin_pocket")))
            {
                // Smooth curved sunlit caustic shimmer arcs inside illuminated pool
                var causticPhase = _snapshot.Tick * 0.018;
                for (var c = 0; c < 3; c++)
                {
                    var a0 = causticPhase + c * (Math.Tau / 3.0);
                    var a1 = a0 + 0.78;
                    var am = (a0 + a1) * 0.5;
                    var rFactor = 0.42 + c * 0.14;
                    var p0 = new Point(center.X + Math.Cos(a0) * rx * rFactor, center.Y + Math.Sin(a0) * ry * rFactor);
                    var ctrl = new Point(center.X + Math.Cos(am) * rx * (rFactor + 0.10), center.Y + Math.Sin(am) * ry * (rFactor + 0.10));
                    var p1 = new Point(center.X + Math.Cos(a1) * rx * rFactor, center.Y + Math.Sin(a1) * ry * rFactor);
                    var caustic = new StreamGeometry();
                    using (var g = caustic.Open())
                    {
                        g.BeginFigure(p0, false);
                        g.QuadraticBezierTo(ctrl, p1);
                        g.EndFigure(false);
                    }
                    context.DrawGeometry(null, LightBiomeCaustic, caustic);
                }
            }
            else if (zone.Kind == "thermal_vent")
            {
                // Breathing geothermal convection ripples
                var pulseA = _disableCellPulse ? 0.24 : 0.24 + 0.05 * Math.Sin(_snapshot.Tick * 0.11);
                var pulseB = _disableCellPulse ? 0.52 : 0.52 + 0.04 * Math.Cos(_snapshot.Tick * 0.09);
                context.DrawEllipse(ThermalBiomeGrad, ThermalBiomeRing, center, rx * pulseA, ry * pulseA);
                context.DrawEllipse(null, ThermalBiomeRing, center, rx * pulseB, ry * pulseB);
            }
            else if (zone.Kind == "fluid_current" && zone.Force is { Length: 2 } force)
            {
                var mag = Math.Sqrt(force[0] * force[0] + force[1] * force[1]);
                if (mag > 1e-4)
                {
                    var ux = force[0] / mag;
                    var uy = force[1] / mag;
                    var px = -uy;
                    var py = ux;
                    var phase = ((_snapshot.Tick % 36) / 36.0 - 0.5) * 0.42;
                    for (var row = -2; row <= 2; row++)
                    {
                        var rowNorm = row * 0.28;
                        var halfChord = Math.Sqrt(Math.Max(0.15, 1.0 - rowNorm * rowNorm));
                        var bx = center.X + px * (ry * rowNorm) + ux * (rx * phase * halfChord);
                        var by = center.Y + py * (ry * rowNorm) + uy * (ry * phase * halfChord);
                        var len = Math.Clamp(Math.Min(rx, ry) * 0.34 * halfChord, 12.0, 34.0);
                        var tail = new Point(bx - ux * len * 0.55, by - uy * len * 0.55);
                        var mid = new Point(bx + px * Math.Sin((_snapshot.Tick * 0.07) + row) * 2.5,
                            by + py * Math.Sin((_snapshot.Tick * 0.07) + row) * 2.5);
                        var tip = new Point(bx + ux * len * 0.45, by + uy * len * 0.45);
                        var pen = Math.Abs(row) == 2 ? CurrentStreamFaint : CurrentStreamPen;
                        context.DrawLine(pen, tail, mid);
                        context.DrawLine(pen, mid, tip);
                        var headL = new Point(tip.X - (ux * 4.5 + px * 3.2), tip.Y - (uy * 4.5 + py * 3.2));
                        var headR = new Point(tip.X - (ux * 4.5 - px * 3.2), tip.Y - (uy * 4.5 - py * 3.2));
                        context.DrawLine(pen, tip, headL);
                        context.DrawLine(pen, tip, headR);
                    }
                }
            }
            else if (zone.Kind == "viscosity_zone")
            {
                // Suspended organic silt specks drifting very slowly inside mud bed
                for (var s = 0; s < 9; s++)
                {
                    var a = s * 2.39996 + zone.Id * 0.7;
                    var d = 0.22 + (s % 4) * 0.18;
                    var sx = center.X + Math.Cos(a) * rx * d;
                    var sy = center.Y + Math.Sin(a) * ry * d;
                    var sr = 1.4 + (s % 3) * 0.55;
                    context.DrawEllipse(ViscositySpeck, null, new Point(sx, sy), sr, sr * 0.78);
                }
            }
            else if (zone.Kind == "toxin_pocket")
            {
                // Gentle rising/pulsing toxin micro-bubbles
                for (var b = 0; b < 5; b++)
                {
                    var a = b * 1.256 + zone.Id;
                    var drift = ((_snapshot.Tick + (ulong)(b * 11)) % 40) / 40.0;
                    var d = 0.22 + (b % 3) * 0.22;
                    var bx = center.X + Math.Cos(a) * rx * d;
                    var by = center.Y + Math.Sin(a) * ry * d - drift * 6.0;
                    var br = 2.0 + (1.0 - Math.Abs(drift - 0.5) * 2.0) * 2.4;
                    context.DrawEllipse(null, ToxinBubblePen, new Point(bx, by), br, br);
                }
            }

            if (rx >= 42 && !string.IsNullOrWhiteSpace(zone.Label))
            {
                var text = new FormattedText(
                    zone.Label,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(DesktopFonts.Heading, FontStyle.Normal, FontWeight.SemiBold),
                    10,
                    BiomeLabelBrush);
                var pillRect = new Rect(
                    center.X - text.Width * 0.5 - 7,
                    center.Y - ry + 6,
                    text.Width + 14,
                    text.Height + 4);
                context.DrawRectangle(BiomePillBg, BiomePillBorder, new RoundedRect(pillRect, 7));
                context.DrawText(text, new Point(pillRect.X + 7, pillRect.Y + 2));
            }
        }
    }

    // This is feedback for an accepted edit. Use elapsed time so a paused pond
    // can acknowledge a click without ticking or invalidating the viewport forever.
    private readonly record struct ToolRipple(Point World, double Radius, Pen Pen, long Start);
    private readonly List<ToolRipple> _ripples = new(6);
    private bool _rippleFramePending;
    private const double RippleSeconds = .62;
    private static readonly Pen HabitatRipple = new(new ImmutableSolidColorBrush(Color.FromUInt32(0xfff4c87b)), 1.6);

    internal void ConfirmTool(DishToolMode tool, float[] position, double radius)
    {
        if (!AmbientWaterMotion || DisableCellPulse || !ShowShotImpacts || FlickerMode) return;
        var pen = tool switch
        {
            DishToolMode.MutagenBrush => MutagenCursorPen,
            DishToolMode.NutrientDropper => NutrientCursorPen,
            DishToolMode.QuarantineBarrier => BarrierCursorPen,
            _ => HabitatRipple,
        };
        if (_ripples.Count == 6) _ripples.RemoveAt(0);
        _ripples.Add(new(new Point(position[0], position[1]), radius, pen, Stopwatch.GetTimestamp()));
        InvalidateVisual();
    }

    private void DrawToolRipples(DrawingContext context, double scaleX, double scaleY)
    {
        if (_ripples.Count == 0) return;
        for (var i = _ripples.Count - 1; i >= 0; --i)
        {
            var ripple = _ripples[i];
            var time = Stopwatch.GetElapsedTime(ripple.Start).TotalSeconds / RippleSeconds;
            if (time >= 1 || !AmbientWaterMotion || DisableCellPulse || !ShowShotImpacts)
            {
                _ripples.RemoveAt(i);
                continue;
            }
            var center = new Point(ripple.World.X * scaleX + _pan.X, ripple.World.Y * scaleY + _pan.Y);
            var reach = 1 - (1 - time) * (1 - time);
            var rx = 10 + reach * Math.Clamp(ripple.Radius * scaleX, 22, 140);
            var ry = 10 + reach * Math.Clamp(ripple.Radius * scaleY, 22, 140);
            using var fade = context.PushOpacity(1 - time * time);
            context.DrawEllipse(null, ripple.Pen, center, rx, ry);
            for (var n = 0; n < 8; ++n)
            {
                var angle = n * Math.PI / 4 + .3 * reach;
                var offset = new Vector(Math.Cos(angle) * rx, Math.Sin(angle) * ry) * (n % 2 == 0 ? .77 : 1.09);
                var r = 2.2 - time * 1.7;
                context.DrawEllipse(ripple.Pen.Brush, null, center + offset, r, r);
            }
        }
        if (_ripples.Count == 0 || _rippleFramePending || TopLevel.GetTopLevel(this) is not { } root) return;
        _rippleFramePending = true;
        root.RequestAnimationFrame(_ =>
        {
            _rippleFramePending = false;
            if (_ripples.Count > 0) InvalidateVisual();
        });
    }

    private static void DrawPortalExit(DrawingContext context, Point from, Point to)
    {
        var axis = (Vector)(to - from);
        if (axis.Length < 1) return;
        axis /= axis.Length;
        var normal = new Vector(-axis.Y, axis.X);
        context.DrawEllipse(MissionInk, TeleporterInnerArc, to, 10, 10);
        var front = to + axis * 4;
        context.DrawLine(NutrientCursorPen, front, to - axis * 3 + normal * 5);
        context.DrawLine(NutrientCursorPen, front, to - axis * 3 - normal * 5);
    }

    private void DrawDishToolCursor(DrawingContext context, double scaleX, double scaleY)
    {
        if (_activeDishTool == DishToolMode.Portal)
        {
            if (PortalEntrance is { } inlet)
            {
                var from = new Point(inlet[0] * scaleX + _pan.X, inlet[1] * scaleY + _pan.Y);
                context.DrawEllipse(BarrierCursorFill, BarrierCursorPen, from, PortalRadius * scaleX, PortalRadius * scaleY);
                if (_hoverPointer is { } to)
                {
                    context.DrawLine(TeleporterLinkArcPen, from, to);
                    DrawPortalExit(context, from, to);
                }
            }
            else if (_hoverPointer is { } point)
                context.DrawEllipse(BarrierCursorFill, BarrierCursorPen, point, PortalRadius * scaleX, PortalRadius * scaleY);
            return;
        }
        if (_activeDishTool == DishToolMode.None || _hoverPointer is not { } cursor) return;
        var rx = Math.Max(14.0, _dishToolWorldRadius * scaleX);
        var ry = Math.Max(14.0, _dishToolWorldRadius * scaleY);
        switch (_activeDishTool)
        {
            case DishToolMode.MutagenBrush:
                context.DrawEllipse(MutagenCursorFill, MutagenCursorPen, cursor, rx, ry);
                context.DrawEllipse(null, MutagenCursorPen, cursor, rx * 0.45, ry * 0.45);
                break;
            case DishToolMode.NutrientDropper:
                context.DrawEllipse(NutrientCursorFill, NutrientCursorPen, cursor, Math.Min(rx, 36), Math.Min(ry, 36));
                break;
            case DishToolMode.QuarantineBarrier:
                var halfX = (VerticalWall ? 70 : 260) * scaleX;
                var halfY = (VerticalWall ? 260 : 70) * scaleY;
                var rect = new Rect(cursor.X - halfX, cursor.Y - halfY, 2 * halfX, 2 * halfY);
                context.DrawRectangle(BarrierCursorFill, BarrierCursorPen, new RoundedRect(rect, 5));
                break;
            case DishToolMode.Habitat:
                context.DrawEllipse(NutrientCursorFill, NutrientCursorPen, cursor, rx, ry);
                context.DrawLine(NutrientCursorPen, cursor - new Vector(6, 0), cursor + new Vector(6, 0));
                context.DrawLine(NutrientCursorPen, cursor - new Vector(0, 6), cursor + new Vector(0, 6));
                break;
        }
    }

    private static Point EvalQuadratic(Point p0, Point p1, Point p2, double t)
    {
        var inv = 1.0 - t;
        return new Point(
            inv * inv * p0.X + 2.0 * inv * t * p1.X + t * t * p2.X,
            inv * inv * p0.Y + 2.0 * inv * t * p1.Y + t * t * p2.Y);
    }

    private static Vector EvalQuadraticTangent(Point p0, Point p1, Point p2, double t) =>
        new(
            2.0 * (1.0 - t) * (p1.X - p0.X) + 2.0 * t * (p2.X - p1.X),
            2.0 * (1.0 - t) * (p1.Y - p0.Y) + 2.0 * t * (p2.Y - p1.Y));

    private static RadialGradientBrush CreateBiomeGradient(Color center, Color mid, Color edge) =>
        new()
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.46, 0.44, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(center, 0.0),
                new GradientStop(mid, 0.68),
                new GradientStop(edge, 1.0),
            ],
        };

    private static StreamGeometry CreateEnergyTeardrop()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(4.6, 0), true);
        c.QuadraticBezierTo(new Point(1.4, 2.5), new Point(-4.6, 0));
        c.QuadraticBezierTo(new Point(1.4, -2.5), new Point(4.6, 0));
        c.EndFigure(true);
        return g;
    }

    private static StreamGeometry CreateBodyLance()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(5.6, 0), true);
        c.LineTo(new Point(-3.8, 2.7));
        c.LineTo(new Point(-1.8, 0));
        c.LineTo(new Point(-3.8, -2.7));
        c.EndFigure(true);
        return g;
    }

    private static StreamGeometry CreateVenomFang()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(-4.4, -2.4), false);
        c.QuadraticBezierTo(new Point(0.4, -2.0), new Point(4.2, -0.75));
        c.BeginFigure(new Point(-4.4, 2.4), false);
        c.QuadraticBezierTo(new Point(0.4, 2.0), new Point(4.2, 0.75));
        c.EndFigure(false);
        return g;
    }

    private Color TransformAccessibilityColor(Color c)
    {
        if (_colorblindMode == Services.ColorblindModeOption.Off)
            return c;

        // Daltonization-inspired hue separation for colorblind visibility
        var r = c.R / 255.0;
        var g = c.G / 255.0;
        var b = c.B / 255.0;

        (double nr, double ng, double nb) = _colorblindMode switch
        {
            Services.ColorblindModeOption.Deuteranopia => (
                Math.Clamp(r * 0.92 + g * 0.20, 0, 1),
                Math.Clamp(r * 0.18 + g * 0.62 + b * 0.24, 0, 1),
                Math.Clamp(g * 0.45 + b * 0.90, 0, 1)),
            Services.ColorblindModeOption.Protanopia => (
                Math.Clamp(r * 0.45 + g * 0.55, 0, 1),
                Math.Clamp(r * 0.22 + g * 0.78, 0, 1),
                Math.Clamp(r * 0.40 + b * 0.92, 0, 1)),
            Services.ColorblindModeOption.Tritanopia => (
                Math.Clamp(r * 0.95 + b * 0.18, 0, 1),
                Math.Clamp(g * 0.85 + b * 0.28, 0, 1),
                Math.Clamp(g * 0.42 + b * 0.58, 0, 1)),
            _ => (r, g, b),
        };

        return Color.FromArgb(c.A, (byte)(nr * 255), (byte)(ng * 255), (byte)(nb * 255));
    }

    private static StreamGeometry CreatePoisonDiamond()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(3.6, 0), true);
        c.LineTo(new Point(0, 3.6));
        c.LineTo(new Point(-3.6, 0));
        c.LineTo(new Point(0, -3.6));
        c.EndFigure(true);
        return g;
    }
}
