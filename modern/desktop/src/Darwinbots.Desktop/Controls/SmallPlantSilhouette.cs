using Avalonia;
using Avalonia.Media;

namespace Darwinbots.Desktop.Controls;

/// <summary>A tiny plant's two curved tips remain visible without relying on a pigment.</summary>
internal static class SmallPlantSilhouette
{
    internal const double MinimumRadius = 3.25;
    internal const double MaximumRadius = 6.0;
    private const int StepsPerPixel = 8;
    private static readonly Geometry[] Outlines = Enumerable
        .Range(0, (int)((MaximumRadius - MinimumRadius) * StepsPerPixel) + 1)
        .Select(i => Outline(MinimumRadius + (double)i / StepsPerPixel))
        .ToArray();

    internal static void Draw(DrawingContext context, Point center, double radius, IBrush pigment, IPen edge)
    {
        var index = Math.Clamp((int)Math.Round((radius - MinimumRadius) * StepsPerPixel), 0, Outlines.Length - 1);
        using var translate = context.PushTransform(Matrix.CreateTranslation(center.X, center.Y));
        context.DrawGeometry(pigment, edge, Outlines[index]);
    }

    private static Geometry Outline(double r)
    {
        // Broad, round sides and two soft lean tips, not the straight-sided
        // courier diamond. Reuse a small series of outlines at real pixel sizes.
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(new Point(.24 * r, -.97 * r), true);
        path.CubicBezierTo(new Point(.18 * r, -.47 * r), new Point(.92 * r, -.24 * r),
            new Point(.61 * r, .32 * r));
        path.CubicBezierTo(new Point(.50 * r, .63 * r), new Point(.12 * r, .81 * r),
            new Point(-.26 * r, .96 * r));
        path.CubicBezierTo(new Point(-.19 * r, .51 * r), new Point(-.87 * r, .23 * r),
            new Point(-.59 * r, -.30 * r));
        path.CubicBezierTo(new Point(-.45 * r, -.57 * r), new Point(-.12 * r, -.79 * r),
            new Point(.24 * r, -.97 * r));
        path.EndFigure(true);
        return geometry;
    }
}
