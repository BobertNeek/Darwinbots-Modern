using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

/// <summary>
/// Renders organisms as authentic, translucent microscopic cells (phase-contrast / DIC look):
/// flexible organic lipid bilayer membrane, translucent cytoplasm depth, nucleus &amp; nucleolus,
/// chloroplasts for autotrophs, nutrient vacuoles driven by energy, undulating flagellum/cilia,
/// anterior photoreceptor eyespot, mucilage slime capsule, and calcified shell plates.
/// </summary>
internal static class OrganicCellRenderer
{
    private static readonly ImmutableSolidColorBrush PhaseHaloLight = new(Color.FromArgb(26, 214, 232, 236));
    private static readonly ImmutableSolidColorBrush SpecularMeniscus = new(Color.FromArgb(62, 244, 250, 252));
    private static readonly ImmutableSolidColorBrush SpecularPinpoint = new(Color.FromArgb(95, 255, 255, 255));
    private static readonly ImmutableSolidColorBrush VacuoleFill = new(Color.FromArgb(105, 240, 234, 206));
    private static readonly ImmutablePen VacuoleRim = new(Color.FromArgb(90, 248, 244, 224).ToUInt32(), 0.75);
    private static readonly ImmutableSolidColorBrush EnergyDropletFill = new(Color.FromArgb(145, 238, 200, 122));
    private static readonly ImmutableSolidColorBrush EyespotStigma = new(Color.FromArgb(205, 214, 118, 62));
    private static readonly ImmutableSolidColorBrush EyespotCore = new(Color.FromArgb(180, 250, 212, 152));
    private static readonly ImmutableSolidColorBrush WasteGranuleFill = new(Color.FromArgb(165, 118, 86, 132));

    private static readonly ImmutableSolidColorBrush ChloroplastOuter = new(Color.FromArgb(188, 66, 146, 88));
    private static readonly ImmutableSolidColorBrush ChloroplastInner = new(Color.FromArgb(175, 128, 198, 126));
    private static readonly ImmutablePen ChloroplastRim = new(Color.FromArgb(150, 38, 92, 54).ToUInt32(), 0.8);
    private static readonly ImmutableSolidColorBrush PlantSapVacuole = new(Color.FromArgb(56, 224, 246, 230));
    private static readonly ImmutablePen PlantCellWallOuter = new(Color.FromArgb(175, 174, 214, 184).ToUInt32(), 1.6);

    private static readonly ImmutableSolidColorBrush MucilageFill = new(Color.FromArgb(34, 152, 216, 182));
    private static readonly ImmutablePen MucilageRim = new(Color.FromArgb(98, 168, 224, 192).ToUInt32(), 1.3);
    private static readonly ImmutablePen ChitinPlatePen = new(Color.FromArgb(215, 222, 216, 200).ToUInt32(), 2.1, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ChitinPlateHighlight = new(Color.FromArgb(150, 248, 245, 236).ToUInt32(), 0.85, lineCap: PenLineCap.Round);

    public static void DrawCell(
        DrawingContext context,
        Point center,
        double radius,
        double headingRad,
        Color pigment,
        bool isVegetable,
        bool isCorpse,
        ulong tick,
        uint seed,
        double energyNorm,
        double shellNorm,
        double slimeNorm,
        double wasteNorm,
        double speedNorm,
        bool drawOrganelles = true,
        IReadOnlyList<FlagellumSnapshot>? flagella = null)
    {
        if (radius < 1.5) return;

        // Soften overly harsh/saturated pure RGB colors into believable biological stains
        var bioColor = isCorpse ? Desaturate(pigment, 0.72) : SoftenBiologicalPigment(pigment, isVegetable);
        var phase = (seed % 97) * 0.19;
        var breathe = isCorpse ? 0.0 : Math.Sin(tick * 0.085 + phase);

        // 1. Optional mucilage (.slime) capsule around membrane
        if (!isCorpse && slimeNorm > 0.01 && radius >= 5.0)
        {
            var slimeR = radius * (1.14 + 0.10 * slimeNorm);
            var slimeGeo = BuildOrganicContour(center, slimeR, headingRad, seed + 17, isVegetable, tick * 0.05, 0.045, 1.0);
            context.DrawGeometry(MucilageFill, MucilageRim, slimeGeo);
        }

        // 2. Gentle phase-contrast optical halo
        if (radius >= 4.5)
        {
            var haloR = radius * 1.11;
            context.DrawEllipse(PhaseHaloLight, null, center, haloR, haloR);
        }

        // 3. Gene-placed flagella (or subtle default posterior tail for classic motile cells)
        if (!isCorpse && radius >= 5.5)
        {
            if (flagella is { Count: > 0 })
            {
                for (var fi = 0; fi < flagella.Count; fi++)
                {
                    var f = flagella[fi];
                    // MountAngleRad is relative to cell nose (`0` = nose, `PI` = rear).
                    // Invert sign because screen Y goes downward relative to DB2 angle convention.
                    var worldMountAngle = headingRad - f.MountAngleRad;
                    DrawMountedFlagellum(
                        context,
                        center,
                        radius,
                        worldMountAngle,
                        f.LengthScale,
                        tick,
                        seed + (uint)(fi * 17),
                        Math.Max(speedNorm, 0.35),
                        bioColor,
                        drawBasalBody: true);
                }
            }
            else if (!isVegetable && radius >= 6.5)
            {
                DrawMountedFlagellum(
                    context,
                    center,
                    radius,
                    headingRad + Math.PI,
                    lengthScale: 0.85,
                    tick,
                    seed,
                    speedNorm,
                    bioColor,
                    drawBasalBody: false);
            }
        }

        // 4. Organic flexible plasma membrane contour
        // Motile cells are slightly elongated along their heading; algae are gently turgid & fuller
        var elongation = isVegetable ? 1.03 : 1.12;
        var wobbleAmp = isCorpse ? 0.065 : isVegetable ? 0.028 : 0.042;
        var contour = BuildOrganicContour(center, radius, headingRad, seed, isVegetable, tick * 0.075, wobbleAmp, elongation);

        // Translucent 3D cytoplasmic radial gradient (lighter translucent endoplasm center, richer ectoplasm cortex)
        var centerColor = Color.FromArgb(
            (byte)(isCorpse ? 115 : isVegetable ? 148 : 142),
            BlendByte(bioColor.R, 232, 0.44),
            BlendByte(bioColor.G, 240, 0.44),
            BlendByte(bioColor.B, 238, 0.44));
        var midColor = Color.FromArgb(
            (byte)(isCorpse ? 140 : 185),
            bioColor.R, bioColor.G, bioColor.B);
        var cortexColor = Color.FromArgb(
            (byte)(isCorpse ? 165 : 224),
            ScaleByte(bioColor.R, 0.72),
            ScaleByte(bioColor.G, 0.72),
            ScaleByte(bioColor.B, 0.72));

        var cytoplasmBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.42, 0.40, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.36, 0.34, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.68, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.68, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(centerColor, 0.0),
                new GradientStop(midColor, 0.62),
                new GradientStop(cortexColor, 1.0),
            ],
        };

        var outerMembranePen = new Pen(
            new SolidColorBrush(Color.FromArgb(
                (byte)(isCorpse ? 150 : 225),
                ScaleByte(bioColor.R, 0.42),
                ScaleByte(bioColor.G, 0.42),
                ScaleByte(bioColor.B, 0.42))),
            Math.Clamp(radius * 0.085, 0.9, 2.2));

        context.DrawGeometry(cytoplasmBrush, outerMembranePen, contour);

        // Inner translucent lipid bilayer rim (classic wet-lab optical double wall)
        if (radius >= 5.5)
        {
            var innerContour = BuildOrganicContour(center, radius * 0.89, headingRad, seed, isVegetable, tick * 0.075, wobbleAmp * 0.85, elongation);
            var innerRimPen = new Pen(
                new SolidColorBrush(Color.FromArgb(
                    (byte)(isCorpse ? 65 : 122),
                    BlendByte(bioColor.R, 246, 0.68),
                    BlendByte(bioColor.G, 250, 0.68),
                    BlendByte(bioColor.B, 248, 0.68))),
                Math.Clamp(radius * 0.055, 0.7, 1.4));
            context.DrawGeometry(null, isVegetable ? PlantCellWallOuter : innerRimPen, innerContour);
        }

        // 5. Internal biological organelles
        if (drawOrganelles && radius >= 6.0)
        {
            var (sinH, cosH) = Math.SinCos(headingRad);

            if (isVegetable)
            {
                DrawPlantOrganelles(context, center, radius, headingRad, seed, isCorpse, energyNorm);
            }
            else
            {
                DrawAnimalOrganelles(context, center, radius, headingRad, sinH, cosH, seed, isCorpse, breathe, energyNorm, wasteNorm, bioColor);
            }

            // Subtle wet convex specular meniscus on upper-left quadrant
            if (!isCorpse && radius >= 8.0)
            {
                var specCenter = new Point(center.X - radius * 0.30, center.Y - radius * 0.30);
                context.DrawEllipse(SpecularMeniscus, null, specCenter, radius * 0.25, radius * 0.14);
                context.DrawEllipse(SpecularPinpoint, null, new Point(center.X - radius * 0.36, center.Y - radius * 0.35), radius * 0.08, radius * 0.06);
            }
        }

        // 6. Calcified / chitinous .shell armor plates hugging the outer membrane
        if (!isCorpse && shellNorm > 0.01 && radius >= 5.5)
        {
            DrawShellPlates(context, center, radius * 1.03, headingRad, shellNorm);
        }
    }

    private static void DrawAnimalOrganelles(
        DrawingContext context,
        Point center,
        double radius,
        double headingRad,
        double sinH,
        double cosH,
        uint seed,
        bool isCorpse,
        double breathe,
        double energyNorm,
        double wasteNorm,
        Color bioColor)
    {
        // Posterior nucleus + dense nucleolus
        var nucOffset = -radius * 0.16;
        var nucCenter = new Point(center.X + cosH * nucOffset, center.Y + sinH * nucOffset);
        var nucRx = radius * (0.29 + 0.015 * breathe);
        var nucRy = radius * (0.24 - 0.01 * breathe);

        var nucFill = new SolidColorBrush(Color.FromArgb(
            (byte)(isCorpse ? 95 : 152),
            ScaleByte(bioColor.R, 0.50),
            ScaleByte(bioColor.G, 0.48),
            ScaleByte(bioColor.B, 0.56)));
        var nucMembrane = new Pen(
            new SolidColorBrush(Color.FromArgb(
                (byte)(isCorpse ? 70 : 145),
                BlendByte(bioColor.R, 230, 0.35),
                BlendByte(bioColor.G, 236, 0.35),
                BlendByte(bioColor.B, 238, 0.35))),
            Math.Clamp(radius * 0.045, 0.65, 1.2));

        using (context.PushTransform(Matrix.CreateRotation(headingRad) * Matrix.CreateTranslation(nucCenter.X, nucCenter.Y)))
        {
            context.DrawEllipse(nucFill, nucMembrane, new Point(0, 0), nucRx, nucRy);
            // Nucleolus core
            var nucleolusFill = new SolidColorBrush(Color.FromArgb(
                (byte)(isCorpse ? 85 : 185),
                ScaleByte(bioColor.R, 0.32),
                ScaleByte(bioColor.G, 0.30),
                ScaleByte(bioColor.B, 0.38)));
            context.DrawEllipse(nucleolusFill, null, new Point(nucRx * 0.16, -nucRy * 0.10), nucRx * 0.36, nucRy * 0.36);
        }

        // Translucent vacuoles & lipid energy droplets
        var vacuoleCount = radius >= 14 ? 4 : 2;
        for (var i = 0; i < vacuoleCount; i++)
        {
            var angle = headingRad + 1.1 + i * 1.48 + ((seed + (uint)i * 13) % 7) * 0.15;
            var dist = radius * (0.36 + (i % 2) * 0.14);
            var vp = new Point(center.X + Math.Cos(angle) * dist, center.Y + Math.Sin(angle) * dist);
            var vr = radius * (0.085 + 0.045 * energyNorm) * (i == 0 ? 1.15 : 0.85);
            context.DrawEllipse(i % 2 == 0 && energyNorm > 0.25 ? EnergyDropletFill : VacuoleFill, VacuoleRim, vp, vr, vr);
        }

        // Waste granules when waste builds up
        if (wasteNorm > 0.12 && radius >= 8.0)
        {
            var dots = Math.Clamp((int)(wasteNorm * 6), 1, 5);
            for (var i = 0; i < dots; i++)
            {
                var a = headingRad + 2.4 + i * 1.12;
                var d = radius * (0.28 + (i % 3) * 0.13);
                var wp = new Point(center.X + Math.Cos(a) * d, center.Y + Math.Sin(a) * d);
                context.DrawEllipse(WasteGranuleFill, null, wp, radius * 0.065, radius * 0.065);
            }
        }

        // Anterior photoreceptor eyespot (natural orientation cue replacing rigid black heading tick)
        if (!isCorpse && radius >= 7.5)
        {
            var eyeDist = radius * 0.64;
            var perpX = -sinH;
            var perpY = cosH;
            var eyePt = new Point(
                center.X + cosH * eyeDist + perpX * radius * 0.10,
                center.Y + sinH * eyeDist + perpY * radius * 0.10);
            var eyeR = Math.Clamp(radius * 0.105, 1.3, 3.6);
            context.DrawEllipse(EyespotStigma, null, eyePt, eyeR, eyeR * 0.82);
            context.DrawEllipse(EyespotCore, null, new Point(eyePt.X + cosH * eyeR * 0.2, eyePt.Y + sinH * eyeR * 0.2), eyeR * 0.42, eyeR * 0.42);
        }
    }

    private static void DrawPlantOrganelles(
        DrawingContext context,
        Point center,
        double radius,
        double headingRad,
        uint seed,
        bool isCorpse,
        double energyNorm)
    {
        // Pale central aqueous vacuole typical of plant/algal cells
        context.DrawEllipse(PlantSapVacuole, null, center, radius * 0.42, radius * 0.38);

        if (isCorpse) return;

        // Distinct oval chloroplast plastids nestled around the cytoplasm cortex
        var plastidCount = radius >= 13 ? 5 : 3;
        var orbitR = radius * 0.48;
        var plastidRx = radius * (0.22 + 0.04 * energyNorm);
        var plastidRy = radius * (0.13 + 0.02 * energyNorm);

        for (var i = 0; i < plastidCount; i++)
        {
            var theta = headingRad + (seed % 11) * 0.27 + i * (Math.Tau / plastidCount);
            var px = center.X + Math.Cos(theta) * orbitR;
            var py = center.Y + Math.Sin(theta) * orbitR;
            using (context.PushTransform(Matrix.CreateRotation(theta + Math.PI * 0.5) * Matrix.CreateTranslation(px, py)))
            {
                context.DrawEllipse(ChloroplastOuter, ChloroplastRim, new Point(0, 0), plastidRx, plastidRy);
                context.DrawEllipse(ChloroplastInner, null, new Point(-plastidRx * 0.12, -plastidRy * 0.12), plastidRx * 0.52, plastidRy * 0.46);
            }
        }
    }

    private static void DrawMountedFlagellum(
        DrawingContext context,
        Point center,
        double radius,
        double mountAngleRad,
        double lengthScale,
        ulong tick,
        uint seed,
        double speedNorm,
        Color bioColor,
        bool drawBasalBody)
    {
        // Anchor on the cell membrane at `mountAngleRad` and stream outward along that axis
        var (sinM, cosM) = Math.SinCos(mountAngleRad);
        var outX = cosM;
        var outY = sinM;
        var perpX = -sinM;
        var perpY = cosM;

        var start = new Point(center.X + outX * radius * 0.95, center.Y + outY * radius * 0.95);
        var tailLen = radius * (0.92 + 0.42 * speedNorm) * lengthScale;
        var wavePhase = tick * (0.24 + 0.28 * speedNorm) + (seed % 31) * 0.41;
        var amp = radius * (0.14 + 0.11 * speedNorm);

        var c1 = new Point(
            start.X + outX * tailLen * 0.34 + perpX * Math.Sin(wavePhase) * amp,
            start.Y + outY * tailLen * 0.34 + perpY * Math.Sin(wavePhase) * amp);
        var c2 = new Point(
            start.X + outX * tailLen * 0.70 + perpX * Math.Sin(wavePhase + 2.1) * amp * 1.18,
            start.Y + outY * tailLen * 0.70 + perpY * Math.Sin(wavePhase + 2.1) * amp * 1.18);
        var end = new Point(
            start.X + outX * tailLen + perpX * Math.Sin(wavePhase + 3.9) * amp * 0.80,
            start.Y + outY * tailLen + perpY * Math.Sin(wavePhase + 3.9) * amp * 0.80);

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(start, false);
            g.CubicBezierTo(c1, c2, end);
            g.EndFigure(false);
        }

        var flagellumPen = new Pen(
            new SolidColorBrush(Color.FromArgb(
                (byte)(drawBasalBody ? 168 : 115),
                BlendByte(bioColor.R, 236, 0.58),
                BlendByte(bioColor.G, 244, 0.58),
                BlendByte(bioColor.B, 242, 0.58))),
            Math.Clamp(radius * (drawBasalBody ? 0.08 : 0.062), 0.85, 2.1),
            lineCap: PenLineCap.Round);
        context.DrawGeometry(null, flagellumPen, geo);

        if (drawBasalBody && radius >= 6.5)
        {
            // Small protein rotor / basal body anchor where the flagellum roots into the membrane
            var rotorBrush = new SolidColorBrush(Color.FromArgb(205, 224, 236, 234));
            var rotorR = Math.Clamp(radius * 0.09, 1.2, 2.8);
            context.DrawEllipse(rotorBrush, null, start, rotorR, rotorR);
        }
    }

    private static void DrawShellPlates(DrawingContext context, Point center, double radius, double headingRad, double shellNorm)
    {
        var segments = 4 + (int)Math.Round(shellNorm * 4.0);
        var sector = Math.Tau / segments;
        var span = sector * 0.68;

        for (var i = 0; i < segments; i++)
        {
            var a0 = headingRad + i * sector;
            var am = a0 + span * 0.5;
            var a1 = a0 + span;
            var p0 = new Point(center.X + Math.Cos(a0) * radius, center.Y + Math.Sin(a0) * radius);
            var pm = new Point(center.X + Math.Cos(am) * (radius + 1.4), center.Y + Math.Sin(am) * (radius + 1.4));
            var p1 = new Point(center.X + Math.Cos(a1) * radius, center.Y + Math.Sin(a1) * radius);

            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(p0, false);
                g.QuadraticBezierTo(pm, p1);
                g.EndFigure(false);
            }
            context.DrawGeometry(null, ChitinPlatePen, arc);
            context.DrawGeometry(null, ChitinPlateHighlight, arc);
        }
    }

    private static StreamGeometry BuildOrganicContour(
        Point center,
        double radius,
        double headingRad,
        uint seed,
        bool isVegetable,
        double timePhase,
        double wobbleAmp,
        double elongation)
    {
        const int count = 12;
        Span<Point> pts = stackalloc Point[count];
        var (sinH, cosH) = Math.SinCos(headingRad);
        var p1 = (seed % 29) * 0.23;
        var p2 = (seed % 47) * 0.17;
        var squeeze = 1.0 / Math.Sqrt(elongation);

        for (var i = 0; i < count; i++)
        {
            var localAngle = i * (Math.Tau / count);
            // Smooth harmonic undulation so membrane feels soft & fluid, never jagged
            var harmonic =
                Math.Sin(localAngle * 2.0 + p1 + timePhase) * (wobbleAmp * 0.55) +
                Math.Cos(localAngle * 3.0 + p2 - timePhase * 0.7) * (wobbleAmp * 0.45);
            if (!isVegetable)
            {
                // Subtle streamlined anterior fullness (gentle teardrop protozoan silhouette)
                harmonic += Math.Cos(localAngle) * 0.04;
            }

            var r = radius * (1.0 + harmonic);
            var lx = Math.Cos(localAngle) * r * elongation;
            var ly = Math.Sin(localAngle) * r * squeeze;
            pts[i] = new Point(
                center.X + lx * cosH - ly * sinH,
                center.Y + lx * sinH + ly * cosH);
        }

        // Smooth closed midpoint-quadratic spline (C1 continuous organic membrane)
        var geo = new StreamGeometry();
        using var g = geo.Open();
        var startMid = Mid(pts[count - 1], pts[0]);
        g.BeginFigure(startMid, true);
        for (var i = 0; i < count; i++)
        {
            var next = pts[(i + 1) % count];
            g.QuadraticBezierTo(pts[i], Mid(pts[i], next));
        }
        g.EndFigure(true);
        return geo;
    }

    private static Point Mid(Point a, Point b) => new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

    private static Color SoftenBiologicalPigment(Color c, bool isVegetable)
    {
        // Slightly temper harsh primary/neon pigments toward natural stained-microscopy tones
        if (isVegetable)
        {
            return Color.FromRgb(
                BlendByte(c.R, 118, 0.25),
                BlendByte(c.G, 186, 0.25),
                BlendByte(c.B, 134, 0.25));
        }
        return Color.FromRgb(
            BlendByte(c.R, 148, 0.16),
            BlendByte(c.G, 168, 0.16),
            BlendByte(c.B, 174, 0.16));
    }

    private static Color Desaturate(Color c, double amount)
    {
        var gray = (byte)(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
        return Color.FromRgb(
            BlendByte(c.R, gray, amount),
            BlendByte(c.G, gray, amount),
            BlendByte(c.B, gray, amount));
    }

    private static byte BlendByte(byte a, byte b, double t) =>
        (byte)Math.Clamp(Math.Round(a + (b - a) * t), 0, 255);

    private static byte ScaleByte(byte a, double scale) =>
        (byte)Math.Clamp(Math.Round(a * scale), 0, 255);
}
