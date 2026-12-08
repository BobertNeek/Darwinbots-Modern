using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

/// <summary>
/// Phase 4.1 (Dark-Field Microscopy Visuals), Phase 4.3 (Auto-Director Camera framing),
/// Phase 5 (Biome Zone Rendering), and Phase 3.2 (God-Mode Dish Tool Cursor Overlay).
/// All brushes, pens, and shot silhouettes are statically cached to stay inside frame budget.
/// </summary>
public sealed partial class WorldViewport
{
    private DishToolMode _activeDishTool = DishToolMode.None;
    private float _dishToolWorldRadius = 420f;
    private Point? _hoverPointer;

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

    // 16-level cached bioluminescent core glow brushes (zero per-frame allocations)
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

    // Cached armor & slime pens
    private static readonly ImmutablePen ShellPlateThin = new(0xd9cbd5e1, 1.5, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ShellPlateThick = new(0xeee2e8f0, 2.4, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush SlimeGelFill = new(0x224ade80);
    private static readonly ImmutablePen SlimeRingThin = new(0x774ade80, 1.2);
    private static readonly ImmutablePen SlimeRingThick = new(0xbb4ade80, 2.2);

    // Cached shot brushes & vector silhouettes
    private static readonly ImmutableSolidColorBrush ShotEnergyFill = new(0xfff59e0b); // -1 amber
    private static readonly ImmutableSolidColorBrush ShotBodyFill = new(0xfff43f5e);   // -6 crimson
    private static readonly ImmutablePen ShotVenomPen = new(0xff22d3ee, 1.6, lineCap: PenLineCap.Round); // -3 cyan
    private static readonly ImmutableSolidColorBrush ShotWasteFill = new(0xcc9333ea);  // -4 purple
    private static readonly ImmutableSolidColorBrush ShotPoisonFill = new(0xff4ade80); // -5 green
    private static readonly ImmutableSolidColorBrush ShotPoisonCore = new(0xff0b1510);
    private static readonly ImmutablePen ShotVirusHelixA = new(0xffe879f9, 1.35, lineCap: PenLineCap.Round); // -7 magenta
    private static readonly ImmutablePen ShotVirusHelixB = new(0xff38bdf8, 1.15, lineCap: PenLineCap.Round);

    private static readonly StreamGeometry EnergyTeardropGeometry = CreateEnergyTeardrop();
    private static readonly StreamGeometry BodyLanceGeometry = CreateBodyLance();
    private static readonly StreamGeometry VenomFangGeometry = CreateVenomFang();
    private static readonly StreamGeometry PoisonDiamondGeometry = CreatePoisonDiamond();

    // Cached vascular tie pens & energy transfer pulse bead
    private static readonly ImmutablePen SoftTendonPen = new(0x9964a6a1, 1.5, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen HardTendonSheath = new(0xcc2c6e68, 3.2, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen HardTendonCore = new(0xee8ef2d8, 1.1, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush TiePulseBead = new(0xff34d399);
    private static readonly ImmutableSolidColorBrush TiePulseHalo = new(0x5534d399);

    // Cached biome brushes & pens
    private static readonly ImmutableSolidColorBrush LightBiomeFill = new(0x24facc15);
    private static readonly Pen LightBiomeRing = new(new SolidColorBrush(Color.FromUInt32(0x88fde047)), 1.4, DashStyle.Dash);
    private static readonly ImmutableSolidColorBrush ThermalBiomeFill = new(0x28f97316);
    private static readonly Pen ThermalBiomeRing = new(new SolidColorBrush(Color.FromUInt32(0x99fb923c)), 1.6);
    private static readonly ImmutableSolidColorBrush CurrentBiomeFill = new(0x2038bdf8);
    private static readonly Pen CurrentBiomeRing = new(new SolidColorBrush(Color.FromUInt32(0x7738bdf8)), 1.3, DashStyle.Dash);
    private static readonly ImmutablePen CurrentArrowPen = new(0x997dd3fc, 1.4, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush ViscosityBiomeFill = new(0x2c854d0e);
    private static readonly Pen ViscosityBiomeRing = new(new SolidColorBrush(Color.FromUInt32(0x88a16207)), 1.4);
    private static readonly ImmutableSolidColorBrush ToxinBiomeFill = new(0x2ea855f7);
    private static readonly Pen ToxinBiomeRing = new(new SolidColorBrush(Color.FromUInt32(0x99c084fc)), 1.6, DashStyle.Dash);
    private static readonly ImmutableSolidColorBrush BiomeLabelBrush = new(0xcce2e8f0);

    // Dish tool cursor pens
    private static readonly Pen MutagenCursorPen = new(new SolidColorBrush(Color.FromUInt32(0xdddf66ff)), 2.0, DashStyle.Dash);
    private static readonly ImmutableSolidColorBrush MutagenCursorFill = new(0x24c084fc);
    private static readonly Pen NutrientCursorPen = new(new SolidColorBrush(Color.FromUInt32(0xdd4ade80)), 2.0);
    private static readonly ImmutableSolidColorBrush NutrientCursorFill = new(0x224ade80);
    private static readonly Pen BarrierCursorPen = new(new SolidColorBrush(Color.FromUInt32(0xdd38bdf8)), 2.0);
    private static readonly ImmutableSolidColorBrush BarrierCursorFill = new(0x2238bdf8);

    public void ApplyDirectorTarget(DirectorTarget target)
    {
        if (Bounds.Width <= 1 || Bounds.Height <= 1) return;
        _followKey = null;
        _zoom = Math.Clamp(target.TargetZoom, 0.5, 6.0);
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

        // 1. Pulsing bioluminescent internal energy glow
        var energyNorm = Math.Clamp(organism.Energy / 6_000.0, 0.0, 1.0);
        var bin = Math.Clamp((int)(energyNorm * 15.0), 0, 15);
        var pulse = 1.0 + 0.05 * Math.Sin((_snapshot.Tick + organism.Slot * 7) * 0.16);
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

        // 2. Outer translucent .slime gel membrane ring
        if (organism.Slime > 0)
        {
            var slimeNorm = Math.Clamp(organism.Slime / 1_000.0, 0.0, 1.0);
            var slimeRadius = radius * (1.10 + 0.10 * slimeNorm);
            context.DrawEllipse(
                SlimeGelFill,
                slimeNorm > 0.45 ? SlimeRingThick : SlimeRingThin,
                center, slimeRadius, slimeRadius);
        }

        // 3. Outer chitinous .shell armor segments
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
        if (shot.Kind is not (-1 or -3 or -4 or -5 or -6 or -7)) return false;
        if (!IsOnScreen(pos, 18)) return true;

        var vx = shot.Velocity is { Length: 2 } ? shot.Velocity[0] * scaleX : 1.0;
        var vy = shot.Velocity is { Length: 2 } ? shot.Velocity[1] * scaleY : 0.0;
        var angle = (Math.Abs(vx) > 1e-4 || Math.Abs(vy) > 1e-4) ? Math.Atan2(vy, vx) : 0.0;
        var scale = Math.Clamp(0.85 + _zoom * 0.22, 0.85, 2.2);

        var (sin, cos) = Math.SinCos(angle);
        var matrix = new Matrix(cos * scale, sin * scale, -sin * scale, cos * scale, pos.X, pos.Y);
        using var _ = context.PushTransform(matrix);

        switch (shot.Kind)
        {
            case -1: // Amber energy teardrop
                context.DrawGeometry(ShotEnergyFill, null, EnergyTeardropGeometry);
                return true;
            case -6: // Crimson body spike lance
                context.DrawGeometry(ShotBodyFill, null, BodyLanceGeometry);
                return true;
            case -3: // Cyan forked venom dart
                context.DrawGeometry(null, ShotVenomPen, VenomFangGeometry);
                return true;
            case -4: // Purple 3-lobe waste cloud
                context.DrawEllipse(ShotWasteFill, null, new Point(-1.5, -0.8), 2.4, 2.2);
                context.DrawEllipse(ShotWasteFill, null, new Point(1.6, 0.2), 2.2, 2.0);
                context.DrawEllipse(ShotWasteFill, null, new Point(0.0, 1.5), 1.9, 1.8);
                return true;
            case -5: // Green toxic poison diamond
                context.DrawGeometry(ShotPoisonFill, null, PoisonDiamondGeometry);
                context.DrawEllipse(ShotPoisonCore, null, new Point(0, 0), 1.1, 1.1);
                return true;
            case -7: // Helical virus packet
                DrawVirusHelix(context);
                return true;
            default:
                return false;
        }
    }

    private static void DrawVirusHelix(DrawingContext context)
    {
        // Two crossing helical strands + 3 transverse base-pair rungs
        context.DrawLine(ShotVirusHelixA, new Point(-5.5, -2.2), new Point(-1.5, 2.2));
        context.DrawLine(ShotVirusHelixA, new Point(-1.5, 2.2), new Point(2.5, -2.2));
        context.DrawLine(ShotVirusHelixA, new Point(2.5, -2.2), new Point(5.5, 2.0));

        context.DrawLine(ShotVirusHelixB, new Point(-5.5, 2.2), new Point(-1.5, -2.2));
        context.DrawLine(ShotVirusHelixB, new Point(-1.5, -2.2), new Point(2.5, 2.2));
        context.DrawLine(ShotVirusHelixB, new Point(2.5, 2.2), new Point(5.5, -2.0));

        context.DrawLine(ShotVirusHelixB, new Point(-3.5, -1.6), new Point(-3.5, 1.6));
        context.DrawLine(ShotVirusHelixA, new Point(0.5, -1.6), new Point(0.5, 1.6));
        context.DrawLine(ShotVirusHelixB, new Point(4.0, -1.5), new Point(4.0, 1.5));
    }

    private void DrawOrganicTies(DrawingContext context, double scaleX, double scaleY)
    {
        var modernLook = RenderSkins && !OldColors;
        foreach (var tie in _snapshot.Ties)
        {
            if (!_organismsByKey.TryGetValue(tie.First, out var first)
                || !_organismsByKey.TryGetValue(tie.Second, out var second))
                continue;

            var start = new Point(first.Position[0] * scaleX + _pan.X, first.Position[1] * scaleY + _pan.Y);
            var end = new Point(second.Position[0] * scaleX + _pan.X, second.Position[1] * scaleY + _pan.Y);

            if (!modernLook)
            {
                context.DrawLine(ClassicTie, start, end);
                continue;
            }

            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var span = Math.Sqrt(dx * dx + dy * dy);
            if (span < 1.0) continue;

            // Gentle organic curvature along perpendicular midpoint
            var nx = -dy / span;
            var ny = dx / span;
            var bend = Math.Min(6.0, span * 0.08) * (((tie.First.Slot ^ tie.Second.Slot) & 1) == 0 ? 1.0 : -1.0);
            var ctrl = new Point((start.X + end.X) * 0.5 + nx * bend, (start.Y + end.Y) * 0.5 + ny * bend);

            var curve = new StreamGeometry();
            using (var g = curve.Open())
            {
                g.BeginFigure(start, false);
                g.QuadraticBezierTo(ctrl, end);
                g.EndFigure(false);
            }

            if (tie.Hardened)
            {
                context.DrawGeometry(null, HardTendonSheath, curve);
                context.DrawGeometry(null, HardTendonCore, curve);
            }
            else
            {
                context.DrawGeometry(null, SoftTendonPen, curve);
            }

            // Visible pulsing energy bead whenever energy transfers across the vascular tie
            if (Math.Abs(tie.EnergyFlow) > 0.01f)
            {
                var rawT = ((_snapshot.Tick + tie.First.Slot * 3) % 14) / 14.0;
                var t = tie.EnergyFlow > 0 ? rawT : 1.0 - rawT;
                var inv = 1.0 - t;
                var px = inv * inv * start.X + 2.0 * inv * t * ctrl.X + t * t * end.X;
                var py = inv * inv * start.Y + 2.0 * inv * t * ctrl.Y + t * t * end.Y;
                var beadCenter = new Point(px, py);
                context.DrawEllipse(TiePulseHalo, null, beadCenter, 4.4, 4.4);
                context.DrawEllipse(TiePulseBead, null, beadCenter, 2.2, 2.2);
            }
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
            if (!IsOnScreen(center, Math.Max(rx, ry) + 12)) continue;

            var (fill, ring) = zone.Kind switch
            {
                "thermal_vent" => (ThermalBiomeFill, ThermalBiomeRing),
                "fluid_current" => (CurrentBiomeFill, CurrentBiomeRing),
                "viscosity_zone" => (ViscosityBiomeFill, ViscosityBiomeRing),
                "toxin_pocket" => (ToxinBiomeFill, ToxinBiomeRing),
                _ => (LightBiomeFill, LightBiomeRing),
            };

            context.DrawEllipse(fill, ring, center, rx, ry);

            if (zone.Kind == "thermal_vent")
            {
                var pulseR = 0.25 + 0.06 * Math.Sin(_snapshot.Tick * 0.14);
                context.DrawEllipse(ThermalBiomeFill, ThermalBiomeRing, center, rx * pulseR, ry * pulseR);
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
                    var phase = ((_snapshot.Tick % 24) / 24.0 - 0.5) * 0.35;
                    for (var row = -1; row <= 1; row++)
                    {
                        var bx = center.X + px * (ry * 0.35 * row) + ux * (rx * phase);
                        var by = center.Y + py * (ry * 0.35 * row) + uy * (ry * phase);
                        var len = Math.Clamp(Math.Min(rx, ry) * 0.26, 10.0, 28.0);
                        var tail = new Point(bx - ux * len * 0.5, by - uy * len * 0.5);
                        var tip = new Point(bx + ux * len * 0.5, by + uy * len * 0.5);
                        var headL = new Point(tip.X - (ux * 5 + px * 4), tip.Y - (uy * 5 + py * 4));
                        var headR = new Point(tip.X - (ux * 5 - px * 4), tip.Y - (uy * 5 - py * 4));
                        context.DrawLine(CurrentArrowPen, tail, tip);
                        context.DrawLine(CurrentArrowPen, tip, headL);
                        context.DrawLine(CurrentArrowPen, tip, headR);
                    }
                }
            }

            if (rx >= 36 && !string.IsNullOrWhiteSpace(zone.Label))
            {
                var text = new FormattedText(
                    zone.Label,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(DesktopFonts.Heading, FontStyle.Normal, FontWeight.SemiBold),
                    10,
                    BiomeLabelBrush);
                context.DrawText(text, new Point(center.X - text.Width * 0.5, center.Y - ry + 6));
            }
        }
    }

    private void DrawDishToolCursor(DrawingContext context, double scaleX, double scaleY)
    {
        if (_activeDishTool == DishToolMode.None || _hoverPointer is not { } cursor) return;
        var rx = Math.Max(14.0, _dishToolWorldRadius * scaleX);
        var ry = Math.Max(14.0, _dishToolWorldRadius * scaleY);
        switch (_activeDishTool)
        {
            case DishToolMode.MutagenBrush:
                context.DrawEllipse(MutagenCursorFill, MutagenCursorPen, cursor, rx, ry);
                break;
            case DishToolMode.NutrientDropper:
                context.DrawEllipse(NutrientCursorFill, NutrientCursorPen, cursor, Math.Min(rx, 36), Math.Min(ry, 36));
                break;
            case DishToolMode.QuarantineBarrier:
                var rect = new Rect(cursor.X - 38, cursor.Y - 10, 76, 20);
                context.DrawRectangle(BarrierCursorFill, BarrierCursorPen, rect);
                break;
        }
    }

    private static StreamGeometry CreateEnergyTeardrop()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(4.2, 0), true);
        c.QuadraticBezierTo(new Point(1.2, 2.3), new Point(-4.2, 0));
        c.QuadraticBezierTo(new Point(1.2, -2.3), new Point(4.2, 0));
        c.EndFigure(true);
        return g;
    }

    private static StreamGeometry CreateBodyLance()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(5.2, 0), true);
        c.LineTo(new Point(-4.2, 2.6));
        c.LineTo(new Point(-2.2, 0));
        c.LineTo(new Point(-4.2, -2.6));
        c.EndFigure(true);
        return g;
    }

    private static StreamGeometry CreateVenomFang()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(-4.2, -2.6), false);
        c.LineTo(new Point(4.4, -0.8));
        c.BeginFigure(new Point(-4.2, 2.6), false);
        c.LineTo(new Point(4.4, 0.8));
        c.EndFigure(false);
        return g;
    }

    private static StreamGeometry CreatePoisonDiamond()
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(new Point(3.8, 0), true);
        c.LineTo(new Point(0, 3.8));
        c.LineTo(new Point(-3.8, 0));
        c.LineTo(new Point(0, -3.8));
        c.EndFigure(true);
        return g;
    }
}
