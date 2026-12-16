using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Survival;

namespace Darwinbots.Desktop.Controls;

public sealed partial class SurvivalPond
{
    private static readonly RadialGradientBrush Condenser = Halo(0x3845A792);
    private static readonly RadialGradientBrush Bokeh = Halo(0x329add92);
    private static readonly ImmutableSolidColorBrush Glint = new(0x6AB0D989);
    private static readonly ImmutableSolidColorBrush Dust = new(0x4A7DB5A9);
    private static readonly ImmutablePen Valve = new(0x405a9b8c, 1.1);
    private static readonly ImmutablePen Lens = new(0x213e8578, 4.5, lineCap: PenLineCap.Round);
    private static readonly (double X, double Y, double R)[] Sediment = Scatter();
    private double AnimationCycle => Quest is { } pond
        ? Math.Max(0, pond.Cycle - (1 - Interpolation) * EvolutionPond.Interval)
        : (Trial?.Seconds ?? 0) * 24;

    private static (double, double, double)[] Scatter()
    {
        var rng = new Random(4753);
        return Enumerable.Range(0, 208).Select(_ => (rng.NextDouble(), rng.NextDouble(), rng.NextDouble())).ToArray();
    }

    private void DrawWater(DrawingContext dc)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var time = AnimationCycle * .007;
        dc.DrawEllipse(Condenser, null, new Point(w * .43, h * .4), w * .7, h * .89);
        for (var i = 0; i < Sediment.Length; i++)
        {
            var (u, v, r) = Sediment[i];
            var p = new Point(u * w + 7 * Math.Sin(time + u * 31), v * h + 4 * Math.Cos(time + v * 17));
            if (i % 19 == 0)
            {
                var end = p + new Vector(Math.Cos(i * 1.3) * 14, Math.Sin(i * 1.3) * 14);
                dc.DrawLine(Lens, p, end);
                dc.DrawLine(Valve, p, end);
            }
            else if (i % 7 == 0)
                dc.DrawEllipse(Bokeh, null, p, 3 + 7 * r, 3 + 7 * r);
            else
                dc.DrawEllipse(i % 4 == 0 ? Glint : Dust, null, p, .45 + r, .45 + r);
        }
    }
}
