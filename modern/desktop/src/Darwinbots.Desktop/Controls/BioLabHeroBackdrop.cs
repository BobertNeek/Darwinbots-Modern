using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Darwinbots.Desktop.Controls;

/// <summary>
/// Calm phase-contrast wet-lab microscope header backdrop with drifting organic cells
/// (chloroplast-filled algae and flagellated protozoa) on mid-tone mineral glass.
/// </summary>
public sealed class BioLabHeroBackdrop : Control
{
    private readonly record struct MicroSpecimen(
        double XRatio,
        double YRatio,
        double Radius,
        double SpeedX,
        double SpeedY,
        double HeadingRad,
        bool IsVegetable,
        uint Seed,
        Color Pigment);

    private static readonly MicroSpecimen[] Specimens =
    [
        new(0.11, 0.34, 15,  0.0028,  0.0006,  0.18, true,  101, Color.Parse("#63B882")),
        new(0.24, 0.72, 11,  0.0036, -0.0008, -0.22, false, 207, Color.Parse("#6AA8C2")),
        new(0.39, 0.32, 16,  0.0021,  0.0007,  0.30, true,  313, Color.Parse("#74BD8B")),
        new(0.51, 0.68, 13, -0.0031, -0.0007,  2.95, false, 419, Color.Parse("#CCA063")),
        new(0.64, 0.42, 18,  0.0024,  0.0005,  0.12, false, 523, Color.Parse("#70B5B0")),
        new(0.76, 0.66, 12, -0.0025,  0.0009, -2.75, true,  631, Color.Parse("#65B47F")),
        new(0.88, 0.36, 14, -0.0029, -0.0006,  3.05, false, 739, Color.Parse("#839EC4")),
    ];

    private static readonly LinearGradientBrush BaseGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#233038"), 0.0),
            new GradientStop(Color.Parse("#2A3942"), 0.52),
            new GradientStop(Color.Parse("#24323B"), 1.0),
        ],
    };

    private static readonly RadialGradientBrush CondenserLight = new()
    {
        Center = new RelativePoint(0.56, 0.48, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.56, 0.48, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.46, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(1.35, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#26DAEAEF"), 0.0),
            new GradientStop(Color.Parse("#00DAEAEF"), 1.0),
        ],
    };

    private static readonly Pen ReticlePen = new(new SolidColorBrush(Color.Parse("#1DD8E6EC")), 0.9);
    private static readonly Pen TickPen = new(new SolidColorBrush(Color.Parse("#14D8E6EC")), 0.75);

    private DispatcherTimer? _timer;
    private double _elapsedSeconds;

    public BioLabHeroBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_timer is not null) return;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(55), DispatcherPriority.Background, (_, _) =>
        {
            if (!IsEffectivelyVisible) return;
            _elapsedSeconds += 0.055;
            InvalidateVisual();
        });
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 1 || bounds.Height <= 1) return;

        context.FillRectangle(BaseGradient, bounds);
        context.FillRectangle(CondenserLight, bounds);

        // Subtle etched stage micrometer lines
        const double step = 52;
        for (var x = step; x < bounds.Width; x += step)
            context.DrawLine(TickPen, new Point(x, bounds.Height - 7), new Point(x, bounds.Height));

        var lensCenter = new Point(bounds.Width * 0.60, bounds.Height * 0.50);
        context.DrawEllipse(null, ReticlePen, lensCenter, 58, 58);
        context.DrawEllipse(null, ReticlePen, lensCenter, 122, 122);

        var tick = (ulong)(_elapsedSeconds * 16.0);
        for (var i = 0; i < Specimens.Length; i++)
        {
            var s = Specimens[i];
            var nx = (s.XRatio + _elapsedSeconds * s.SpeedX) % 1.0;
            if (nx < 0) nx += 1.0;
            var ny = s.YRatio + Math.Sin(_elapsedSeconds * 0.65 + i * 1.3) * 0.11;
            var pt = new Point(nx * bounds.Width, ny * bounds.Height);
            var driftHeading = s.HeadingRad + Math.Sin(_elapsedSeconds * 0.5 + i) * 0.18;

            OrganicCellRenderer.DrawCell(
                context,
                pt,
                s.Radius,
                driftHeading,
                s.Pigment,
                s.IsVegetable,
                isCorpse: false,
                tick: tick,
                seed: s.Seed,
                energyNorm: 0.72,
                shellNorm: 0.0,
                slimeNorm: i == 4 ? 0.45 : 0.0,
                wasteNorm: 0.0,
                speedNorm: s.IsVegetable ? 0.05 : 0.42,
                drawOrganelles: true);
        }
    }
}
