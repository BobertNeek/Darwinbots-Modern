using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Controls;

internal enum PondMeasure { Population, Turnover, Energy, Mutations }

internal sealed class PondPlot : Control
{
    private static readonly IBrush Mint = new ImmutableSolidColorBrush(0xff9fefb5);
    private static readonly IBrush Amber = new ImmutableSolidColorBrush(0xffffc26c);
    private static readonly IBrush Muted = new ImmutableSolidColorBrush(0xffb4d1c8);
    private static readonly IPen GridPen = new ImmutablePen(0xff244941, 1);
    private static readonly IPen CursorPen = new ImmutablePen(0xff739d98, 1);
    private static readonly IPen FirstPen = new ImmutablePen(0xff9fefb5, 2.4);
    private static readonly IPen SecondPen = new ImmutablePen(0xffffc26c, 2.4);
    private readonly PondTimeline _timeline;
    private Point? _pointer;
    internal PondMeasure MeasureKind { get; set; }
    private Rect Plot => new(82, 60, Math.Max(1, Bounds.Width - 114), Math.Max(1, Bounds.Height - 104));

    internal PondPlot(PondTimeline timeline)
    {
        _timeline = timeline;
        Name = "PondPlot";
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var count = _timeline.Count;
        if (count == 0) return;
        var rect = Plot;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var start = _timeline[0].Cycle;
        var end = _timeline[count - 1].Cycle;
        var duration = Math.Max(1UL, end - start);
        var (firstCaption, secondCaption) = MeasureKind switch
        {
            PondMeasure.Population => ("Animals", "Plants"),
            PondMeasure.Turnover => ("Births", "Deaths"),
            PondMeasure.Energy => ("Energy in living cells", ""),
            _ => ("Mutations", ""),
        };
        var hasSecond = secondCaption.Length > 0;
        var max = 1d;
        var chosen = count - 1;
        var closest = double.PositiveInfinity;
        for (var i = 0; i < count; i++)
        {
            var values = At(i);
            max = Math.Max(max, Math.Max(values.A, values.B));
            if (_pointer is { } pointer && Math.Abs(X(i) - pointer.X) < closest)
            {
                closest = Math.Abs(X(i) - pointer.X);
                chosen = i;
            }
        }
        var unit = Math.Pow(10, Math.Floor(Math.Log10(max / 4)));
        var step = Math.Max(1, Math.Ceiling(max / 4 / unit) * unit);
        max = 4 * step;
        for (var l = 0; l <= 4; l++)
        {
            var y = rect.Bottom - rect.Height * l / 4;
            context.DrawLine(GridPen, new Point(rect.Left, y), new Point(rect.Right, y));
            Label($"{step * l:N0}", rect.Left - 11, y - 8, Muted, 12, 1);
        }
        var current = At(chosen);
        Label($"{firstCaption}   {current.A:N0}", 10, 8, Mint, 16);
        if (hasSecond) Label($"{secondCaption}   {current.B:N0}", 206, 8, Amber, 16);
        Label($"Cycle {_timeline[chosen].Cycle:N0}", rect.Right, 9, Muted, 14, 1);
        Label($"{start:N0}", rect.Left, rect.Bottom + 10, Muted, 12);
        if (count > 1) Label($"{end:N0}", rect.Right, rect.Bottom + 10, Muted, 12, 1);
        Label("Cycles", rect.Center.X, rect.Bottom + 10, Muted, 12, 0.5);
        context.DrawLine(CursorPen, new Point(X(chosen), rect.Top), new Point(X(chosen), rect.Bottom));
        if (hasSecond) Line(second: true, SecondPen, Amber);
        Line(second: false, FirstPen, Mint);
        if (count == 1) Label("Fast-forward to plot more cycles", rect.Center.X, rect.Center.Y - 10, Muted, 14, .5);

        double X(int i) => rect.Left + rect.Width * (_timeline[i].Cycle - start) / duration;

        (double A, double B) At(int i)
        {
            var point = _timeline[i];
            return MeasureKind switch
            {
                PondMeasure.Population => (point.Animals, point.Plants),
                PondMeasure.Turnover => (point.Births, point.Deaths),
                PondMeasure.Energy => (point.Energy, 0d),
                _ => (point.Mutations, 0d),
            };
        }

        void Label(string text, double x, double y, IBrush brush, double size, double alignment = 0)
        {
            var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(DesktopFonts.Heading), size, brush);
            context.DrawText(label, new Point(x - label.Width * alignment, y));
        }

        void Line(bool second, IPen pen, IBrush color)
        {
            Point Marker(int i)
            {
                var values = At(i);
                return new Point(X(i), rect.Bottom - rect.Height * Math.Clamp((second ? values.B : values.A) / max, 0, 1));
            }
            if (count > 1)
            {
                var curve = new StreamGeometry();
                using (var path = curve.Open())
                {
                    path.BeginFigure(Marker(0), false);
                    for (var i = 1; i < count; i++) path.LineTo(Marker(i));
                    path.EndFigure(false);
                }
                context.DrawGeometry(null, pen, curve);
            }
            context.DrawEllipse(color, null, Marker(chosen), 4.5, 4.5);
        }
    }
}
