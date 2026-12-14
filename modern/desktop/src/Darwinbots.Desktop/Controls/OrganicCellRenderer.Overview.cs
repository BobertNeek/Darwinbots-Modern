using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Darwinbots.Desktop.Controls;

internal static partial class OrganicCellRenderer
{
    /// <summary>
    /// Reuse small, repeated membranes and organelles at colony scale. Each viewport owns
    /// its textures. Movement, cell powers, appendages, armor and selection stay live.
    /// </summary>
    internal sealed class OverviewCache
    {
        // Even a full cache at maximum resolution is bounded to 6 MiB of pixel data.
        internal const int Capacity = 96;
        private const int BuildsPerFrame = 16;
        private static readonly Rect Tile = new(-1.75, -1.75, 3.5, 3.5);

        private readonly record struct Key(Color Color, bool Plant, int Radius, double Elongation,
            uint Variant, int Energy, int Waste);
        private sealed class Surface(RenderTargetBitmap image, long frame)
        {
            public readonly RenderTargetBitmap Image = image;
            public long LastDraw = frame;
        }

        private readonly Dictionary<Key, Surface> _surfaces = [];
        private readonly HashSet<Key> _seen = [];
        private long _frame;
        private double _dpi;
        private int _remaining;
        internal int Count => _surfaces.Count;

        internal void BeginFrame(double dpi)
        {
            if (_dpi != dpi)
            {
                Clear();
                _dpi = dpi;
            }
            _seen.Clear();
            _frame++;
            _remaining = BuildsPerFrame;
        }

        internal Bitmap? Get(double radius, Color color, bool plant, uint seed,
            double energy, double waste, double elongation)
        {
            // Near the lens, keep the exact flexing contour and every individual grain.
            if (radius * _dpi > 24 || radius < 2) return null;
            var energyBand = energy <= .25 ? 0 : energy < .7 ? 1 : 2;
            var wasteDots = plant || waste <= .12 ? 0 : Math.Clamp((int)(waste * 6), 1, 5);
            var key = new Key(color, plant, (int)radius, elongation, seed % 4, energyBand, wasteDots);
            if (!_surfaces.TryGetValue(key, out var surface))
            {
                // A one-off mutant does not need its own bitmap. Bound both the number
                // of probes and the cost of cold frames after a zoom or palette change.
                if (_remaining == 0) return null;
                if (!_seen.Contains(key))
                {
                    if (_seen.Count < 256) _seen.Add(key);
                    return null;
                }
                if (_surfaces.Count >= Capacity && !RetireUnused())
                {
                    _remaining = 0;
                    return null;
                }
                _remaining--;
                surface = new Surface(Paint(key), _frame);
                _surfaces.Add(key, surface);
            }

            surface.LastDraw = _frame;
            return surface.Image;
        }

        internal static void Draw(DrawingContext context, Bitmap body, Point center,
            double radius, double angle, double breathe)
        {
            var (sin, cos) = Math.SinCos(angle);
            var scale = radius * (1 + .012 * breathe);
            using var transform = context.PushTransform(new Matrix(cos * scale, sin * scale,
                -sin * scale, cos * scale, center.X, center.Y));
            context.DrawImage(body, Tile);
        }

        private RenderTargetBitmap Paint(Key key)
        {
            var radius = key.Radius + .5;
            var pixels = Math.Clamp((int)Math.Ceiling(radius * _dpi * 5), 24, 128);
            var image = new RenderTargetBitmap(new PixelSize(pixels, pixels), new Vector(96, 96));
            try
            {
                using var context = image.CreateDrawingContext();
                var scale = pixels / (Tile.Width * radius);
                using var transform = context.PushTransform(new Matrix(scale, 0, 0, scale, pixels / 2.0, pixels / 2.0));
                if (radius >= 4.5) context.DrawEllipse(MembraneLight, null, default, radius * 1.64, radius * 1.64);
                OrganicCellRenderer.DrawBody(context, default, radius, 0, key.Color, key.Plant,
                    false, 0, key.Variant * 53 + 12, key.Energy switch { 0 => .15, 1 => .5, _ => .9 },
                    key.Waste / 6.0, key.Elongation, 0, true, null);
                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        private bool RetireUnused()
        {
            foreach (var (key, surface) in _surfaces)
            {
                if (_frame - surface.LastDraw < 6) continue;
                _surfaces.Remove(key);
                surface.Image.Dispose();
                return true;
            }
            return false;
        }

        internal void Clear()
        {
            foreach (var surface in _surfaces.Values) surface.Image.Dispose();
            _surfaces.Clear();
            _seen.Clear();
        }
    }
}
