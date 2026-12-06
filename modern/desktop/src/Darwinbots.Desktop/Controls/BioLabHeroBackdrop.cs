using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Darwinbots.Desktop.Controls;

/// <summary>
/// Atmospheric dark-field microscopy banner backdrop with subtle drifting bioluminescent cells
/// and optical reticle geometry for the commercial startup header.
/// </summary>
public sealed class BioLabHeroBackdrop : Control
{
    private readonly record struct MicroCell(
        double XRatio,
        double YRatio,
        double Radius,
        double SpeedX,
        double SpeedY,
        double Phase,
        Color CoreColor,
        Color HaloColor);

    private static readonly MicroCell[] Cells =
    [
        new(0.08, 0.28, 12,  0.0045,  0.0012, 0.2, Color.Parse("#22D3EE"), Color.Parse("#2822D3EE")),
        new(0.16, 0.72,  8,  0.0032, -0.0014, 1.4, Color.Parse("#34D399"), Color.Parse("#2610B981")),
        new(0.24, 0.36, 15,  0.0024,  0.0011, 2.7, Color.Parse("#38BDF8"), Color.Parse("#2238BDF8")),
        new(0.35, 0.68,  9, -0.0029,  0.0015, 0.9, Color.Parse("#FBBF24"), Color.Parse("#22F59E0B")),
        new(0.46, 0.25, 13,  0.0036, -0.0010, 4.1, Color.Parse("#10B981"), Color.Parse("#2610B981")),
        new(0.55, 0.74, 10, -0.0022, -0.0016, 3.3, Color.Parse("#22D3EE"), Color.Parse("#2822D3EE")),
        new(0.64, 0.40, 17,  0.0019,  0.0009, 5.2, Color.Parse("#38BDF8"), Color.Parse("#2038BDF8")),
        new(0.73, 0.65,  8, -0.0034,  0.0012, 1.9, Color.Parse("#A78BFA"), Color.Parse("#248B5CF6")),
        new(0.82, 0.30, 14,  0.0026, -0.0013, 2.4, Color.Parse("#34D399"), Color.Parse("#2610B981")),
        new(0.91, 0.62, 11, -0.0025,  0.0010, 0.5, Color.Parse("#22D3EE"), Color.Parse("#2422D3EE")),
    ];

    private static readonly LinearGradientBrush BaseGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#06131D"), 0.0),
            new GradientStop(Color.Parse("#091C2B"), 0.48),
            new GradientStop(Color.Parse("#0B2430"), 1.0),
        ],
    };

    private static readonly RadialGradientBrush OpticalGlowLeft = new()
    {
        Center = new RelativePoint(0.18, 0.5, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.18, 0.5, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.36, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(1.3, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#3310B981"), 0.0),
            new GradientStop(Color.Parse("#0010B981"), 1.0),
        ],
    };

    private static readonly RadialGradientBrush OpticalGlowRight = new()
    {
        Center = new RelativePoint(0.72, 0.35, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(0.72, 0.35, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(0.38, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(1.4, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.Parse("#2C22D3EE"), 0.0),
            new GradientStop(Color.Parse("#0022D3EE"), 1.0),
        ],
    };

    private static readonly Pen ReticlePen = new(new SolidColorBrush(Color.Parse("#1F38BDF8")), 1.0);
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#1194A3B8")), 0.75);
    private static readonly Pen TiePen = new(new SolidColorBrush(Color.Parse("#2A22D3EE")), 1.0);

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
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(45), DispatcherPriority.Background, (_, _) =>
        {
            if (!IsEffectivelyVisible) return;
            _elapsedSeconds += 0.045;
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
        context.FillRectangle(OpticalGlowLeft, bounds);
        context.FillRectangle(OpticalGlowRight, bounds);

        // Subtle scientific reticle grid lines
        const double gridStep = 44;
        for (var x = gridStep; x < bounds.Width; x += gridStep)
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, bounds.Height));
        context.DrawLine(GridPen, new Point(0, bounds.Height * 0.5), new Point(bounds.Width, bounds.Height * 0.5));

        // Concentric microscope objective rings near center-right
        var lensCenter = new Point(bounds.Width * 0.62, bounds.Height * 0.52);
        context.DrawEllipse(null, ReticlePen, lensCenter, 54, 54);
        context.DrawEllipse(null, ReticlePen, lensCenter, 108, 108);
        context.DrawEllipse(null, ReticlePen, lensCenter, 168, 168);

        // Compute cell positions and draw faint vascular connections between close neighbors
        Span<Point> positions = stackalloc Point[Cells.Length];
        for (var i = 0; i < Cells.Length; i++)
        {
            var c = Cells[i];
            var nx = (c.XRatio + _elapsedSeconds * c.SpeedX) % 1.0;
            if (nx < 0) nx += 1.0;
            var ny = c.YRatio + Math.Sin(_elapsedSeconds * 0.8 + c.Phase) * 0.14;
            positions[i] = new Point(nx * bounds.Width, ny * bounds.Height);
        }

        for (var i = 0; i < Cells.Length; i++)
        {
            for (var j = i + 1; j < Cells.Length; j++)
            {
                var dx = positions[i].X - positions[j].X;
                var dy = positions[i].Y - positions[j].Y;
                if (dx * dx + dy * dy < 145 * 145)
                    context.DrawLine(TiePen, positions[i], positions[j]);
            }
        }

        // Bioluminescent microorganisms (outer halo, membrane ring, pulsing nucleus)
        for (var i = 0; i < Cells.Length; i++)
        {
            var c = Cells[i];
            var pt = positions[i];
            var pulse = 1.0 + 0.10 * Math.Sin(_elapsedSeconds * 2.1 + c.Phase);
            var haloBrush = new SolidColorBrush(c.HaloColor);
            var rimPen = new Pen(new SolidColorBrush(Color.FromArgb(135, c.CoreColor.R, c.CoreColor.G, c.CoreColor.B)), 1.15);
            var coreBrush = new SolidColorBrush(Color.FromArgb(190, c.CoreColor.R, c.CoreColor.G, c.CoreColor.B));

            context.DrawEllipse(haloBrush, null, pt, c.Radius * 1.9 * pulse, c.Radius * 1.9 * pulse);
            context.DrawEllipse(null, rimPen, pt, c.Radius, c.Radius);
            context.DrawEllipse(coreBrush, null, new Point(pt.X + c.Radius * 0.18, pt.Y - c.Radius * 0.12), c.Radius * 0.34 * pulse, c.Radius * 0.34 * pulse);
        }
    }
}
