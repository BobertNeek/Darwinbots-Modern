using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

/// <summary>
/// Phase 8.1: Renders shareable Spore-style PNG "Gene Cards" (440x620) with the bot's
/// dark-field microscopy specimen portrait, live stats, and lineage summary, with full
/// raw RPN DNA + metadata embedded inside PNG tEXt chunks via PngGeneCardCodec.
/// </summary>
public static class GeneCardRenderer
{
    public const int CardWidth = 440;
    public const int CardHeight = 620;

    public static byte[] RenderGeneCardPng(GeneCardPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        using var bitmap = new RenderTargetBitmap(new PixelSize(CardWidth, CardHeight), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            DrawCard(ctx, payload);
        }
        using var ms = new MemoryStream();
        bitmap.Save(ms, new PngBitmapEncoderOptions());
        return PngGeneCardCodec.EmbedMetadata(ms.ToArray(), payload);
    }

    private static void DrawCard(DrawingContext ctx, GeneCardPayload payload)
    {
        // Mid-tone wet-lab slate card surface
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#2B343B")), new Rect(0, 0, CardWidth, CardHeight));

        // Outer architectural frame
        var frameRect = new RoundedRect(new Rect(10, 10, CardWidth - 20, CardHeight - 20), 12);
        ctx.DrawRectangle(
            new SolidColorBrush(Color.Parse("#364149")),
            new Pen(new SolidColorBrush(Color.Parse("#566672")), 1.5),
            frameRect);

        // Specimen tint header rule
        var accentColor = Color.FromUInt32(payload.ColorArgb == 0 ? 0xff6dc2b3u : payload.ColorArgb);
        ctx.DrawRectangle(
            new SolidColorBrush(accentColor),
            null,
            new RoundedRect(new Rect(22, 22, CardWidth - 44, 4), 2));

        // Header: Species Name + Archetype
        DrawText(ctx, payload.SpeciesName, 22, 34, 21, FontWeight.Bold, "#F1F5F7", CardWidth - 44);
        DrawText(ctx, $"{payload.Archetype.ToUpperInvariant()}  ·  {(payload.IsVegetable ? "AUTOTROPH" : "HETEROTROPH")}",
            22, 62, 11, FontWeight.SemiBold, "#82D1C2", CardWidth - 44);

        // Phase-contrast optical slide portrait well
        var dishRect = new Rect(22, 86, CardWidth - 44, 216);
        var dishGradient = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse("#2E3E47"), 0.0),
                new GradientStop(Color.Parse("#212D35"), 1.0),
            ],
        };
        ctx.DrawRectangle(
            dishGradient,
            new Pen(new SolidColorBrush(Color.Parse("#4C5D68")), 1),
            new RoundedRect(dishRect, 10));

        // Subtle microscope reticle rings inside dish
        var cx = dishRect.X + dishRect.Width / 2.0;
        var cy = dishRect.Y + dishRect.Height / 2.0;
        var center = new Point(cx, cy);
        var reticlePen = new Pen(new SolidColorBrush(Color.FromArgb(34, 220, 236, 242)), 1);
        ctx.DrawEllipse(null, reticlePen, center, 86, 86);
        ctx.DrawEllipse(null, reticlePen, center, 56, 56);
        ctx.DrawLine(reticlePen, new Point(cx - 96, cy), new Point(cx + 96, cy));
        ctx.DrawLine(reticlePen, new Point(cx, cy - 96), new Point(cx, cy + 96));

        // Authentic microscopic cell portrait
        const double r = 56.0;
        OrganicCellRenderer.DrawCell(
            ctx,
            center,
            r,
            headingRad: -0.22,
            pigment: accentColor,
            isVegetable: payload.IsVegetable,
            isCorpse: false,
            tick: 24,
            seed: (uint)Math.Abs(payload.SpeciesName.GetHashCode()),
            energyNorm: Math.Clamp(payload.Energy / 8000.0, 0.15, 1.0),
            shellNorm: Math.Clamp(payload.Shell / 1000.0, 0.0, 1.0),
            slimeNorm: Math.Clamp(payload.Slime / 1000.0, 0.0, 1.0),
            wasteNorm: 0.0,
            speedNorm: payload.IsVegetable ? 0.0 : 0.55,
            drawOrganelles: true);

        // Stat bars section
        var stats = new (string Label, int Value, double Reference, string ColorHex)[]
        {
            ("ENERGY", payload.Energy, 10_000.0, "#F59E0B"),
            ("BODY MASS", payload.Body, 2_000.0, "#38BDF8"),
            ("SHELL ARMOR", payload.Shell, 1_000.0, "#CBD5E1"),
            ("SLIME MEMBRANE", payload.Slime, 1_000.0, "#4ADE80"),
            ("GENOME LENGTH (BP)", payload.DnaLength, 400.0, "#C084FC"),
        };

        var y = 320.0;
        var barWidth = CardWidth - 52.0;
        foreach (var (label, value, reference, hex) in stats)
        {
            DrawText(ctx, label, 26, y, 11, FontWeight.Bold, "#8B949E", 220);
            DrawText(ctx, value.ToString("N0", CultureInfo.InvariantCulture), CardWidth - 126, y, 12, FontWeight.SemiBold, "#F0F6FC", 100, TextAlignment.Right);

            var trackRect = new RoundedRect(new Rect(26, y + 19, barWidth, 7), 3.5);
            ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#1B2432")), null, trackRect);

            var fillW = Math.Max(4.0, barWidth * Math.Clamp(value / reference, 0.0, 1.0));
            ctx.DrawRectangle(new SolidColorBrush(Color.Parse(hex)), null, new RoundedRect(new Rect(26, y + 19, fillW, 7), 3.5));
            y += 38.0;
        }

        // Footer divider & Lineage summary
        ctx.DrawLine(
            new Pen(new SolidColorBrush(Color.Parse("#263446")), 1),
            new Point(22, 520),
            new Point(CardWidth - 22, 520));

        DrawText(ctx, $"GENOME · {payload.GeneCount} GENES  ·  GEN {payload.Generation}  ·  {payload.Mutations:N0} MUTATIONS",
            26, 532, 11, FontWeight.Bold, "#39D0D8", CardWidth - 52);
        var founder = string.IsNullOrWhiteSpace(payload.FounderName) ? "Wild Isolate" : payload.FounderName;
        DrawText(ctx, $"Founder: {founder}", 26, 554, 12, FontWeight.Normal, "#C9D1D9", CardWidth - 52);
        DrawText(ctx, "DARWINBOTS MODERN · EMBEDDED RPN GENE CARD (PNG)",
            26, 578, 10, FontWeight.SemiBold, "#6E7681", CardWidth - 52);
    }

    private static void DrawText(
        DrawingContext ctx,
        string text,
        double x,
        double y,
        double size,
        FontWeight weight,
        string hex,
        double maxWidth,
        TextAlignment align = TextAlignment.Left)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(DesktopFonts.Heading, FontStyle.Normal, weight),
            size,
            new SolidColorBrush(Color.Parse(hex)))
        {
            MaxTextWidth = maxWidth,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = align,
        };
        ctx.DrawText(formatted, new Point(x, y));
    }
}
