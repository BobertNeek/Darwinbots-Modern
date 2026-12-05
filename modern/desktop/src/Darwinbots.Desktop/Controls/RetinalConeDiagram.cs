using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

internal readonly record struct RetinalInspectionSample(ulong Tick, int NativeCycle, OrganismSnapshot Actor)
{
    public VisionSnapshot? Vision => Actor.HasNativeRetinalSample && Actor.Vision is { FocusEye: < 9, Eyes.Length: 9 }
        ? Actor.Vision : null;
    public VisionSnapshot? VisibleVision =>
        Actor.NativeCanSee != false && Actor.NativeCanExecuteDna != false ? Vision : null;

    // A normal native tick increments before DNA. Retained flags from a
    // skipped tick, a newly released cell, or an older save are not current.
    public ActivationFrameSnapshot? CurrentGenes =>
        Actor.ActivationHistory is { Count: > 0 } history
        && history[history.Count - 1] is { Activations.Length: > 1 } frame
        && frame.Tick == Tick ? frame : null;
}

internal sealed class RetinalConeDiagram : Control
{
    private static readonly ImmutableSolidColorBrush Slate = new(0xff182e3c);
    private static readonly ImmutableSolidColorBrush ConeTint = new(0x324ab0ca);
    private static readonly ImmutableSolidColorBrush FocusTint = new(0x53ffd592);
    private static readonly ImmutablePen ConeEdge = new(0xff8ac4d2, 0.8);
    private static readonly ImmutablePen FocusEdge = new(0xffffd592, 1.3);
    private static readonly ImmutablePen InspectEdge = new(0xfffff4da, 2);
    private VisionSnapshot? _vision;
    private int _inspected = -1;

    internal void SetVision(VisionSnapshot? vision, int inspected)
    {
        var prior = _vision;
        var sameShape = ReferenceEquals(prior, vision)
            || (prior is not null && vision is not null && SameGeometry(prior, vision));
        var redraw = !sameShape || _inspected != inspected;
        _vision = vision;
        _inspected = inspected;
        if (redraw) InvalidateVisual();
    }

    private static bool SameGeometry(VisionSnapshot a, VisionSnapshot b)
    {
        if (a.FocusEye != b.FocusEye) return false;
        for (var i = 0; i < 9; i++)
        {
            var first = a.Eyes[i];
            var next = b.Eyes[i];
            if (first.CenterRadians != next.CenterRadians || first.HalfWidthRadians != next.HalfWidthRadians
                || first.Range != next.Range) return false;
        }
        return true;
    }

    internal static Point Project(Point origin, double radius, double angle) =>
        new(origin.X + Math.Cos(angle) * radius, origin.Y - Math.Sin(angle) * radius);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Slate, new Rect(Bounds.Size));
        if (_vision is not { } vision || Bounds.Width < 20 || Bounds.Height < 20) return;
        var origin = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var furthest = 0f;
        foreach (var eye in vision.Eyes) furthest = Math.Max(furthest, eye.Range);
        if (furthest <= 0) return;
        var fit = (Math.Min(Bounds.Width, Bounds.Height) / 2 - 8) / furthest;
        for (var i = 0; i < 9; i++)
            if (i != _inspected && i != vision.FocusEye) DrawActualCone(i, ConeTint, ConeEdge);
        if (_inspected != vision.FocusEye) DrawActualCone(vision.FocusEye, FocusTint, FocusEdge);
        if (_inspected is >= 0 and < 9)
            DrawActualCone(_inspected, _inspected == vision.FocusEye ? FocusTint : ConeTint, InspectEdge);

        void DrawActualCone(int index, IBrush fill, IPen edge)
        {
            var eye = vision.Eyes[index];
            var radius = eye.Range * fit;
            if (radius <= 0 || eye.HalfWidthRadians <= 0) return;
            var left = eye.CenterRadians - eye.HalfWidthRadians;
            var span = 2.0 * eye.HalfWidthRadians;
            var steps = Math.Max(3, (int)Math.Ceiling(span / (Math.PI / 16)));
            var sector = new StreamGeometry();
            using (var path = sector.Open())
            {
                path.BeginFigure(origin, true);
                for (var i = 0; i <= steps; i++)
                    path.LineTo(Project(origin, radius, left + span * i / steps));
                path.EndFigure(true);
            }
            context.DrawGeometry(fill, edge, sector);
        }
    }
}
