using System.Diagnostics;
using Avalonia;
using Avalonia.Media;

namespace Darwinbots.Desktop.Controls;

/// <summary>Cosmetic water glass: no per-pixel backdrop, simulation light, or resampling.</summary>
internal sealed class AquariumBackdrop
{
    private const double PeriodMs = 18_000;
    private const int PhaseCount = 48;
    private static readonly IBrush Halo = new SolidColorBrush(Color.FromArgb(11, 112, 152, 173));
    private static readonly IBrush Filament = new SolidColorBrush(Color.FromArgb(9, 119, 165, 182));
    private static readonly (double X, double Y, double Length, double Rise)[] Glimmers =
    [
        (.09, .24, .24, .065), (.57, .19, .25, .065),
        (.35, .44, .27, .065), (.14, .66, .23, .048), (.65, .71, .20, .053),
    ];

    private readonly StreamGeometry _halo = MakeGlimmers(.022);
    private readonly StreamGeometry _filament = MakeGlimmers(.007);
    private uint? _source;
    private ulong? _tick;
    private long _lastTime;
    private double _elapsed;

    public Color Midwater { get; private set; }
    public Color Deepwater { get; private set; }
    public IBrush? Slate { get; private set; }

    public void EnsurePalette(uint nativeArena)
    {
        if (_source == nativeArena) return;
        Clear();
        var source = Color.FromUInt32(nativeArena);
        var value = Math.Clamp(((2 * source.R + 7 * source.G + source.B) / 10 - 30) / 6, -4, 4);
        var cool = Math.Clamp((source.B - source.R) / 20, -3, 3);
        Midwater = Color.FromRgb((byte)(19 + value), (byte)(37 + value), (byte)(55 + value + cool));
        Deepwater = Color.FromRgb((byte)(12 + value), (byte)(25 + value), (byte)(38 + value + cool));
        Slate = new SolidColorBrush(Midwater);
        _source = nativeArena;
    }

    public void DrawGlimmers(DrawingContext context, Rect destination, ulong tick)
    {
        // Advance only on actual snapshots, never on pause or camera redraw.
        if (_tick != tick)
        {
            var now = Stopwatch.GetTimestamp();
            if (_tick is null || tick < _tick) _elapsed = 0;
            else _elapsed = (_elapsed + Math.Min(125, Stopwatch.GetElapsedTime(_lastTime, now).TotalMilliseconds)) % PeriodMs;
            _lastTime = now;
            _tick = tick;
        }
        // Keep individual native ticks visually stable and avoid subpixel jitter.
        var step = (int)(_elapsed * PhaseCount / PeriodMs);
        var phase = step * (2 * Math.PI / PhaseCount);
        var x = destination.X + Math.Sin(phase) * destination.Width * .018;
        var y = destination.Y + (Math.Cos(phase) - 1) * destination.Height * .012;
        // Five tapered reflections, well inside the physical chamber, not
        // bright dots one could mistake for projectiles, cells, or resources.
        using var projection = context.PushTransform(new Matrix(destination.Width, 0, 0, destination.Height, x, y));
        context.DrawGeometry(Halo, null, _halo);
        context.DrawGeometry(Filament, null, _filament);
    }

    public void Clear()
    {
        _source = null;
        _tick = null;
    }

    private static StreamGeometry MakeGlimmers(double thickness)
    {
        var shape = new StreamGeometry();
        using var path = shape.Open();
        foreach (var (x, y, length, rise) in Glimmers)
        {
            path.BeginFigure(new Point(x, y), true);
            path.CubicBezierTo(new Point(x + .33 * length, y + .12 * rise),
                new Point(x + .71 * length, y + .92 * rise), new Point(x + length, y + rise));
            path.CubicBezierTo(new Point(x + .72 * length, y + .86 * rise + thickness),
                new Point(x + .31 * length, y + .15 * rise + thickness), new Point(x, y));
            path.EndFigure(true);
        }
        return shape;
    }
}
