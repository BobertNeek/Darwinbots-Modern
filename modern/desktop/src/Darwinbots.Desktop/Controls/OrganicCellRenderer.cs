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
internal static partial class OrganicCellRenderer
{
    private static readonly RadialGradientBrush MembraneLight = new()
    {
        GradientStops =
        [
            new GradientStop(Color.Parse("#140D633F"), 0),
            new GradientStop(Color.Parse("#2271DBB9"), .63),
            new GradientStop(Color.Parse("#008FF5D8"), 1),
        ],
    };
    private static readonly RadialGradientBrush NucleusLight = new()
    {
        Center = new RelativePoint(.44, .44, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(.3, .26, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#FFFBD3"), 0),
            new GradientStop(Color.Parse("#F8F5BC52"), .41),
            new GradientStop(Color.Parse("#DEBE6D21"), .88),
            new GradientStop(Color.Parse("#FBF8DC82"), 1),
        ],
    };
    private static readonly RadialGradientBrush Chlorophyll = new()
    {
        Center = new RelativePoint(.48, .45, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(.36, .29, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#EECDEA74"), 0),
            new GradientStop(Color.Parse("#EC77BC45"), .49),
            new GradientStop(Color.Parse("#EA32864C"), .79),
            new GradientStop(Color.Parse("#EB225A3A"), 1),
        ],
    };
    private static readonly LinearGradientBrush Refraction = new()
    {
        StartPoint = new RelativePoint(.17, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(.8, 1, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#C7F8FFDA"), 0),
            new GradientStop(Color.Parse("#24FEF6D2"), .2),
            new GradientStop(Color.Parse("#0F15352E"), .52),
            new GradientStop(Color.Parse("#69053230"), .76),
            new GradientStop(Color.Parse("#8CC4FEE6"), 1),
        ],
    };

    private static readonly ImmutablePen PlastidLamella = new(0x99d2f590, .8, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen NucleusRim = new(0xb1ffe0a0, .85);
    private static readonly ImmutableSolidColorBrush Granule = new(Color.FromArgb(146, 229, 249, 188));
    private static readonly ImmutableSolidColorBrush Vesicle = new(Color.FromArgb(128, 15, 79, 72));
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
    private static readonly ImmutablePen PlantCellWallOuter = new(0x9cddf3a7, .92);

    private static readonly ImmutableSolidColorBrush MucilageFill = new(Color.FromArgb(34, 152, 216, 182));
    private static readonly ImmutablePen MucilageRim = new(Color.FromArgb(98, 168, 224, 192).ToUInt32(), 1.3);
    private static readonly ImmutablePen ChitinPlatePen = new(Color.FromArgb(215, 222, 216, 200).ToUInt32(), 2.1, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ChitinPlateHighlight = new(Color.FromArgb(150, 248, 245, 236).ToUInt32(), 0.85, lineCap: PenLineCap.Round);

    // Visual accents for the 10 cellular game powers
    private static readonly ImmutablePen SwimHairPen = new(Color.FromArgb(155, 220, 236, 238).ToUInt32(), 0.95, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen FoodPullWavePen = new(Color.FromArgb(115, 166, 224, 210).ToUInt32(), 1.15, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush HibernationFill = new(Color.FromArgb(185, 178, 134, 68));
    private static readonly ImmutablePen HibernationOuterWall = new(Color.FromArgb(230, 226, 184, 112).ToUInt32(), 2.6);
    private static readonly ImmutablePen HibernationInnerWall = new(Color.FromArgb(180, 116, 84, 38).ToUInt32(), 1.2);
    private static readonly ImmutableSolidColorBrush NestGlueFill = new(Color.FromArgb(46, 204, 196, 134));
    private static readonly ImmutablePen NestGlueRim = new(Color.FromArgb(145, 216, 208, 148).ToUInt32(), 1.6);
    private static readonly ImmutableSolidColorBrush AirBubbleFill = new(Color.FromArgb(145, 222, 242, 250));
    private static readonly ImmutablePen AirBubbleRim = new(Color.FromArgb(190, 244, 252, 255).ToUInt32(), 0.85);
    private static readonly ImmutablePen HarpoonLinePen = new(Color.FromArgb(225, 236, 198, 128).ToUInt32(), 1.6, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush HarpoonBarbFill = new(Color.FromArgb(240, 248, 222, 166));
    private static readonly ImmutablePen GeneShareBridgePen = new(Color.FromArgb(195, 134, 222, 184).ToUInt32(), 1.5, lineCap: PenLineCap.Round);
    private static readonly ImmutableSolidColorBrush GeneShareOrbFill = new(Color.FromArgb(230, 182, 245, 214));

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
        IReadOnlyList<FlagellumSnapshot>? flagella = null,
        CellPowersSnapshot? powers = null,
        OverviewCache? cache = null,
        bool classicTail = true)
    {
        if (radius < 1.5) return;

        // Color Disguise shifts the cell's displayed pigment toward the copied neighbor color
        var effectivePigment = powers?.DisguiseColor is { } disguiseArgb && !isCorpse
            ? Color.FromUInt32(disguiseArgb)
            : pigment;
        var bioColor = isCorpse ? Desaturate(effectivePigment, 0.72) : SoftenBiologicalPigment(effectivePigment, isVegetable);
        var phase = (seed % 97) * 0.19;
        var breathe = isCorpse ? 0.0 : Math.Sin(tick * 0.085 + phase);

        // Hibernation Shell: curled amber survival pod
        if (!isCorpse && powers?.Sleeping == true)
        {
            var podR = radius * 0.88;
            context.DrawEllipse(HibernationFill, HibernationOuterWall, center, podR, podR * 0.94);
            context.DrawEllipse(null, HibernationInnerWall, center, podR * 0.74, podR * 0.69);
            context.DrawEllipse(SpecularMeniscus, null, new Point(center.X - podR * 0.28, center.Y - podR * 0.28), podR * 0.24, podR * 0.14);
            return;
        }

        // Glow Flash startle halo
        if (!isCorpse && powers is { Glow: >= 20 } glowPower && radius >= 4.0)
        {
            var intensity = glowPower.Glow / 100.0;
            var flashPulse = 1.0 + 0.14 * Math.Sin(tick * 0.45 + phase);
            var glowAlpha = (byte)Math.Clamp(30 + intensity * 65, 25, 105);
            var glowBrush = new SolidColorBrush(Color.FromArgb(glowAlpha, 246, 240, 198));
            context.DrawEllipse(glowBrush, null, center, radius * (1.55 + 0.45 * intensity) * flashPulse, radius * (1.55 + 0.45 * intensity) * flashPulse);
        }

        // Sticky Slime Nest webbing when huddled with friends
        if (!isCorpse && powers?.NestGlued == true && radius >= 5.0)
        {
            var nestR = radius * 1.24;
            var nestGeo = BuildOrganicContour(center, nestR, headingRad, seed + 41, isVegetable: true, tick * 0.02, 0.07, 1.0);
            context.DrawGeometry(NestGlueFill, NestGlueRim, nestGeo);
        }

        // 1. Optional mucilage (.slime) capsule around membrane
        if (!isCorpse && slimeNorm > 0.01 && radius >= 5.0)
        {
            var slimeR = radius * (1.14 + 0.10 * slimeNorm);
            var slimeGeo = BuildOrganicContour(center, slimeR, headingRad, seed + 17, isVegetable, tick * 0.05, 0.045, 1.0);
            context.DrawGeometry(MucilageFill, MucilageRim, slimeGeo);
        }

        var elongation = isVegetable ? 1.03 + seed % 4 * .025
            : flagella is { Count: > 0 } ? 1.38 : powers is { Hairs: > 0 } ? 1.18 : 1.25;

        var body = isCorpse || !drawOrganelles || powers is { Bubbles: > 5 } or { StolenSolar: true }
            ? null : cache?.Get(radius, bioColor, isVegetable, seed, energyNorm, wasteNorm, elongation);

        // 2. Gentle phase-contrast optical halo
        if (body is null && radius >= 4.5)
        {
            var haloR = radius * 1.64;
            if (!isCorpse) context.DrawEllipse(MembraneLight, null, center, haloR, haloR);
        }

        // 2b. Tiny Swim Hairs (Cilia) fringe & Food Puller suction waves
        if (!isCorpse && powers is { Hairs: > 0 } hairPower && radius >= 5.5)
        {
            DrawSwimHairs(context, center, radius, headingRad, tick, seed, hairPower.Hairs, hairPower.HairPull);
        }

        // 2c. Stretchy Arm reaching outward from the cell membrane
        if (!isCorpse && powers?.ArmAngleRad is { } armOffset && radius >= 5.5)
        {
            DrawStretchyArm(context, center, radius, headingRad - armOffset, bioColor, tick, seed);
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
            else if (classicTail && !isVegetable && radius >= 6.5)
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

        // 4. Membrane and organelles rotate as one with the cell's heading.
        if (body is not null) OverviewCache.Draw(context, body, center, radius, headingRad, breathe);
        else
        {
            DrawBody(context, center, radius, headingRad, bioColor, isVegetable, isCorpse, tick, seed,
                energyNorm, wasteNorm, elongation, breathe, drawOrganelles, powers);
        }

        // 6. Calcified / chitinous .shell armor plates hugging the outer membrane
        if (!isCorpse && shellNorm > 0.01 && radius >= 5.5)
        {
            DrawShellPlates(context, center, radius * 1.03, headingRad, shellNorm);
        }
    }

    private static void DrawBody(DrawingContext context, Point center, double radius, double headingRad,
        Color bioColor, bool isVegetable, bool isCorpse, ulong tick, uint seed, double energyNorm,
        double wasteNorm, double elongation, double breathe, bool drawOrganelles, CellPowersSnapshot? powers)
    {
        var wobbleAmp = isCorpse ? 0.065 : isVegetable ? 0.028 : 0.042;
        var contour = BuildOrganicContour(center, radius, headingRad, seed, isVegetable, tick * 0.075, wobbleAmp, elongation);

        // Translucent 3D cytoplasmic radial gradient (lighter translucent endoplasm center, richer ectoplasm cortex)
        var centerColor = Color.FromArgb(
            (byte)(isCorpse ? 95 : isVegetable ? 115 : 94),
            BlendByte(bioColor.R, 232, 0.44),
            BlendByte(bioColor.G, 240, 0.44),
            BlendByte(bioColor.B, 238, 0.44));
        var midColor = Color.FromArgb(
            (byte)(isCorpse ? 104 : 132),
            bioColor.R, bioColor.G, bioColor.B);
        var cortexColor = Color.FromArgb(
            (byte)(isCorpse ? 140 : 207),
            ScaleByte(bioColor.R, 0.72),
            ScaleByte(bioColor.G, 0.72),
            ScaleByte(bioColor.B, 0.72));

        var cytoplasmBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.42, 0.40, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.36, 0.34, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.58, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.58, RelativeUnit.Relative),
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
                BlendByte(bioColor.R, 220, .24),
                BlendByte(bioColor.G, 245, .24),
                BlendByte(bioColor.B, 210, .24))),
            Math.Clamp(radius * .056, .9, 1.65));

        context.DrawGeometry(cytoplasmBrush, outerMembranePen, contour);

        // Reuse the membrane path so both layers flex together even at high zoom.
        if (radius >= 5.5)
        {
            using var inset = context.PushTransform(Matrix.CreateTranslation(-center.X, -center.Y)
                * Matrix.CreateScale(.9, .9) * Matrix.CreateTranslation(center.X, center.Y));
            if (!isCorpse) context.DrawGeometry(null, new Pen(Refraction, Math.Clamp(radius * .123, 1.1, 8.4)), contour);
            context.DrawGeometry(null, isVegetable ? PlantCellWallOuter : VacuoleRim, contour);
        }

        // 5. Internal biological organelles
        if (drawOrganelles && radius >= 6.0)
        {
            var (sinH, cosH) = Math.SinCos(headingRad);

            if (!isCorpse && radius >= 9)
            {
                // Stable per-cell granules rotate with the cytoplasm. Keep them inside the membrane.
                var grain = seed + 131U;
                var count = Math.Clamp((int)(radius * .8), 7, 50);
                for (var i = 0; i < count; i++)
                {
                    grain = unchecked(grain * 1664525U + 1013904223U);
                    var a = grain * (Math.Tau / uint.MaxValue);
                    var d = (.23 + .53 * ((grain >> 12) & 255) / 255.0) * radius;
                    var u = Math.Cos(a) * d * elongation;
                    var v = Math.Sin(a) * d / Math.Sqrt(elongation);
                    var size = Math.Clamp(radius * (.012 + (grain & 7) * .004), .45, 2.6);
                    context.DrawEllipse(i % 3 == 0 ? Vesicle : Granule, null,
                        new Point(center.X + u * cosH - v * sinH, center.Y + u * sinH + v * cosH), size, size);
                }
            }

            if (isVegetable)
            {
                DrawPlantOrganelles(context, center, radius, headingRad, seed, isCorpse, energyNorm);
            }
            else
            {
                DrawAnimalOrganelles(context, center, radius, headingRad, sinH, cosH, seed, isCorpse, breathe, energyNorm, wasteNorm, bioColor);
            }

            // Stolen green solar blobs (Solar Thief power inside a predator!)
            if (!isVegetable && !isCorpse && powers?.StolenSolar == true && radius >= 7.5)
            {
                for (var si = 0; si < 3; si++)
                {
                    var sa = headingRad + 1.4 + si * 1.65;
                    var sp = new Point(center.X + Math.Cos(sa) * radius * 0.44, center.Y + Math.Sin(sa) * radius * 0.44);
                    context.DrawEllipse(ChloroplastOuter, ChloroplastRim, sp, radius * 0.15, radius * 0.11);
                    context.DrawEllipse(ChloroplastInner, null, sp, radius * 0.07, radius * 0.05);
                }
            }

            // Shiny internal Air Bubbles (Float & Dive power)
            if (!isCorpse && powers is { Bubbles: > 5 } bubblePower && radius >= 7.0)
            {
                var bubbleCount = 1 + bubblePower.Bubbles / 28;
                for (var bi = 0; bi < bubbleCount; bi++)
                {
                    var ba = -Math.PI * 0.5 + (bi - (bubbleCount - 1) * 0.5) * 0.58;
                    var bd = radius * (0.28 + (bi % 2) * 0.16);
                    var bp = new Point(center.X + Math.Cos(ba) * bd, center.Y + Math.Sin(ba) * bd);
                    var br = radius * (0.11 + (bubblePower.Bubbles / 100.0) * 0.07) * (bi == 0 ? 1.15 : 0.85);
                    context.DrawEllipse(AirBubbleFill, AirBubbleRim, bp, br, br);
                    context.DrawEllipse(SpecularPinpoint, null, new Point(bp.X - br * 0.3, bp.Y - br * 0.3), br * 0.28, br * 0.28);
                }
            }

            // Subtle wet convex specular meniscus on upper-left quadrant
            if (!isCorpse && radius >= 8.0)
            {
                var specCenter = new Point(center.X - radius * 0.30, center.Y - radius * 0.30);
                context.DrawEllipse(SpecularMeniscus, null, specCenter, radius * 0.25, radius * 0.14);
                context.DrawEllipse(SpecularPinpoint, null, new Point(center.X - radius * 0.36, center.Y - radius * 0.35), radius * 0.08, radius * 0.06);
            }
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
            context.DrawEllipse(isCorpse ? nucFill : NucleusLight, nucMembrane, new Point(0, 0), nucRx, nucRy);
            // Nucleolus core
            var nucleolusFill = new SolidColorBrush(Color.FromArgb(
                (byte)(isCorpse ? 85 : 185),
                ScaleByte(bioColor.R, 0.32),
                ScaleByte(bioColor.G, 0.30),
                ScaleByte(bioColor.B, 0.38)));
            context.DrawEllipse(isCorpse ? nucleolusFill : EnergyDropletFill, null, new Point(nucRx * 0.16, -nucRy * 0.10), nucRx * 0.33, nucRy * 0.33);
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

        var (sin, cos) = Math.SinCos(headingRad);
        var nucleus = new Point(center.X - cos * radius * .09, center.Y - sin * radius * .09);
        if (radius >= 10)
        {
            context.DrawEllipse(NucleusLight, NucleusRim, nucleus, radius * .16, radius * .145);
            context.DrawEllipse(EnergyDropletFill, null, nucleus, radius * .085, radius * .075);
        }

        // Unevenly spaced lenticular plastids. The finer internal ridges are only
        // resolved when the player zooms in or opens a workshop specimen.
        var count = radius >= 13 ? 5 + (int)(seed % 3) : 3;
        for (var i = 0; i < count; i++)
        {
            var phase = (seed % 31) + 2.4 * i;
            var theta = headingRad + (seed % 11) * .27 + i * (Math.Tau / count) + .08 * Math.Sin(phase);
            var orbit = radius * (.55 + .068 * Math.Cos(phase));
            var px = center.X + Math.Cos(theta) * orbit;
            var py = center.Y + Math.Sin(theta) * orbit;
            var rx = radius * (.21 + .05 * energyNorm + .032 * Math.Sin(phase));
            var ry = radius * (.112 + .022 * energyNorm + .016 * Math.Cos(phase));
            using (context.PushTransform(Matrix.CreateRotation(theta + Math.PI * .5 + .31 * Math.Cos(phase))
                * Matrix.CreateTranslation(px, py)))
            {
                context.DrawEllipse(Chlorophyll, ChloroplastRim, default, rx, ry);
                if (radius >= 29)
                {
                    for (var ridge = -1; ridge <= 1; ridge++)
                    {
                        var y = ry * ridge * .38;
                        var length = rx * (ridge == 0 ? .74 : .53);
                        context.DrawLine(PlastidLamella, new Point(-length, y), new Point(length, y));
                    }
                }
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
        var tailLen = radius * (1.52 + 0.65 * speedNorm) * lengthScale;
        var wavePhase = tick * (0.24 + 0.28 * speedNorm) + (seed % 31) * 0.41;
        var amp = radius * (0.27 + 0.18 * speedNorm);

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

    private static void DrawSwimHairs(
        DrawingContext context,
        Point center,
        double radius,
        double headingRad,
        ulong tick,
        uint seed,
        byte density,
        bool pullingFood)
    {
        var count = 10 + density * 6;
        var hairLen = Math.Clamp(radius * (0.22 + density * 0.04), 2.5, 9.0);
        for (var i = 0; i < count; i++)
        {
            var angle = headingRad + i * (Math.Tau / count);
            var wave = Math.Sin(tick * 0.35 + i * 0.9 + seed) * 0.22;
            var root = new Point(center.X + Math.Cos(angle) * radius * 0.97, center.Y + Math.Sin(angle) * radius * 0.97);
            var tip = new Point(
                center.X + Math.Cos(angle + wave) * (radius + hairLen),
                center.Y + Math.Sin(angle + wave) * (radius + hairLen));
            context.DrawLine(SwimHairPen, root, tip);
        }

        if (pullingFood && radius >= 7.0)
        {
            // Gentle curved water-suction ripples in front of the mouth
            var (sinH, cosH) = Math.SinCos(headingRad);
            var perpX = -sinH;
            var perpY = cosH;
            for (var rIdx = 0; rIdx < 2; rIdx++)
            {
                var phase = 1.0 - ((tick * 0.09 + rIdx * 0.5) % 1.0);
                var dist = radius * (1.35 + phase * 1.45);
                var spread = radius * (0.55 + phase * 0.45);
                var mid = new Point(center.X + cosH * dist, center.Y + sinH * dist);
                var left = new Point(mid.X + perpX * spread - cosH * radius * 0.22, mid.Y + perpY * spread - sinH * radius * 0.22);
                var right = new Point(mid.X - perpX * spread - cosH * radius * 0.22, mid.Y - perpY * spread - sinH * radius * 0.22);
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(left, false);
                    g.QuadraticBezierTo(mid, right);
                    g.EndFigure(false);
                }
                context.DrawGeometry(null, FoodPullWavePen, arc);
            }
        }
    }

    private static void DrawStretchyArm(
        DrawingContext context,
        Point center,
        double radius,
        double armAngleRad,
        Color bioColor,
        ulong tick,
        uint seed)
    {
        var (sinA, cosA) = Math.SinCos(armAngleRad);
        var perpX = -sinA;
        var perpY = cosA;
        var reach = radius * (1.72 + 0.14 * Math.Sin(tick * 0.16 + seed));
        var baseHalfW = radius * 0.36;
        var tipHalfW = radius * 0.24;

        var baseL = new Point(center.X + cosA * radius * 0.65 + perpX * baseHalfW, center.Y + sinA * radius * 0.65 + perpY * baseHalfW);
        var baseR = new Point(center.X + cosA * radius * 0.65 - perpX * baseHalfW, center.Y + sinA * radius * 0.65 - perpY * baseHalfW);
        var tip = new Point(center.X + cosA * reach, center.Y + sinA * reach);
        var midL = new Point(center.X + cosA * (reach * 0.72) + perpX * tipHalfW, center.Y + sinA * (reach * 0.72) + perpY * tipHalfW);
        var midR = new Point(center.X + cosA * (reach * 0.72) - perpX * tipHalfW, center.Y + sinA * (reach * 0.72) - perpY * tipHalfW);

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(baseL, true);
            g.QuadraticBezierTo(midL, tip);
            g.QuadraticBezierTo(midR, baseR);
            g.EndFigure(true);
        }

        var fill = new SolidColorBrush(Color.FromArgb(165, BlendByte(bioColor.R, 215, 0.35), BlendByte(bioColor.G, 228, 0.35), BlendByte(bioColor.B, 224, 0.35)));
        var rim = new Pen(new SolidColorBrush(Color.FromArgb(195, ScaleByte(bioColor.R, 0.55), ScaleByte(bioColor.G, 0.55), ScaleByte(bioColor.B, 0.55))), 1.2);
        context.DrawGeometry(fill, rim, geo);
    }

    public static void DrawHarpoonFlash(DrawingContext context, Point from, Point to)
    {
        context.DrawLine(HarpoonLinePen, from, to);
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 2.0) return;
        var ux = dx / len;
        var uy = dy / len;
        var px = -uy;
        var py = ux;
        var barb = new StreamGeometry();
        using (var g = barb.Open())
        {
            g.BeginFigure(to, true);
            g.LineTo(new Point(to.X - ux * 7 + px * 4, to.Y - uy * 7 + py * 4));
            g.LineTo(new Point(to.X - ux * 4, to.Y - uy * 4));
            g.LineTo(new Point(to.X - ux * 7 - px * 4, to.Y - uy * 7 - py * 4));
            g.EndFigure(true);
        }
        context.DrawGeometry(HarpoonBarbFill, null, barb);
    }

    public static void DrawGeneShareBridge(DrawingContext context, Point from, Point to, ulong tick)
    {
        context.DrawLine(GeneShareBridgePen, from, to);
        var t = (tick % 10) / 10.0;
        var orb = new Point(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
        context.DrawEllipse(GeneShareOrbFill, null, orb, 3.2, 3.2);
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
