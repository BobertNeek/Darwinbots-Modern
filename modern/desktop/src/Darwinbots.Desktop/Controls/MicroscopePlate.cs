using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;

namespace Darwinbots.Desktop.Controls;

/// <summary>A shared, pigment-independent optical relief. Art never enters the engine or its snapshots.</summary>
internal static class MicroscopePlate
{
    internal const int Virus = 4;
    private const int Spiral = 5;
    private const int Chain = 6;
    private const int TileCount = Chain + 1;
    private static readonly Rect UnitTile = new(-1, -1, 2, 2);
    private static readonly Rect SurfaceTile = new(-1.08, -1.08, 2.16, 2.16);
    private static readonly Pen Membrane = new(new SolidColorBrush(Color.FromArgb(112, 231, 244, 238)), 0.035);
    private static readonly IBrush CollapsedCenter = new SolidColorBrush(Color.FromArgb(200,29,42,48));
    private static readonly Geometry[] Outlines = ReadOutlines();
    private static readonly Bitmap Overview = ReadRelief("relief-overview.png");
    private static readonly Bitmap Colony = ReadRelief("relief-colony.png");
    private static readonly Bitmap Inspection = ReadRelief("relief.png");

    internal static int Form(bool vegetable, ulong lineage, uint species)
    {
        if (vegetable) return 3;
        // The family, not the individual slot or frame, determines morphology.
        var family = lineage == 0 ? species : lineage;
        return (family % 11) switch
        {
            8 => Spiral,
            9 => Chain,
            _ => (int)(family % 3),
        };
    }

    internal static void Draw(DrawingContext context, Point center, double radius, double angle,
        int form, ISolidColorBrush pigment, double outputScale, bool spent = false, SurfaceCache? cache = null)
    {
        var (sine, cosine) = Math.SinCos(angle);
        var transform = new Matrix(cosine * radius, sine * radius, -sine * radius, cosine * radius,
            center.X, center.Y);
        using var world = context.PushTransform(transform);
        // Choose using physical pixels so a scaled desktop doesn't get a blurry inspection.
        var diameter = 2 * radius * outputScale;
        if (!spent && form != Virus && cache?.Get(form, pigment.Color, diameter) is { } surface)
        {
            context.DrawImage(surface, SurfaceTile);
            return;
        }
        DrawLayers(context, form, pigment, diameter <= 36 ? Overview : diameter <= 112 ? Colony : Inspection, spent);
    }

    private static void DrawLayers(DrawingContext context, int form, IBrush pigment, Bitmap atlas, bool spent)
    {
        context.DrawGeometry(pigment, Membrane, Outlines[form]);
        var tile = atlas.Size.Width / TileCount;
        context.DrawImage(atlas, new Rect(form * tile, spent ? tile : 0, tile, tile), UnitTile);
    }

    /// <summary>One precomposited transparent surface per real pigment, material and physical-size bin.
    /// Selected, macro, corpse and virus comparisons keep the reference renderer.</summary>
    internal sealed class SurfaceCache
    {
        internal const int MaxEntries = 128;
        private const int MaxPixelBytes = 2 * 1024 * 1024;
        private readonly Dictionary<(int Form, uint Tint, int Pixels), RenderTargetBitmap> _surfaces = [];
        private int _bytes;

        internal Bitmap? Get(int form, Color tint, double diameter)
        {
            if (diameter > 56) return null;
            var resolution = diameter <= 18 ? 40 : diameter <= 27 ? 58 : diameter <= 36 ? 78 : 120;
            var key = (form, tint.ToUInt32(), resolution);
            if (_surfaces.TryGetValue(key, out var sprite)) return sprite;
            var pixelBytes = resolution * resolution * 4;
            if (_surfaces.Count >= MaxEntries || _bytes + pixelBytes > MaxPixelBytes) return null;
            sprite = new RenderTargetBitmap(new PixelSize(resolution, resolution), new Vector(96, 96));
            try
            {
                using var graphics = sprite.CreateDrawingContext();
                var scale = resolution / SurfaceTile.Width;
                using var transform = graphics.PushTransform(new Matrix(scale, 0, 0, scale, resolution / 2.0, resolution / 2.0));
                DrawLayers(graphics, form, new ImmutableSolidColorBrush(tint), diameter <= 36 ? Overview : Colony, spent: false);
            }
            catch
            {
                sprite.Dispose();
                throw;
            }
            _surfaces.Add(key, sprite);
            _bytes += pixelBytes;
            return sprite;
        }

        internal void Clear()
        {
            foreach (var surface in _surfaces.Values) surface.Dispose();
            _surfaces.Clear();
            _bytes = 0;
        }
    }

    internal static void MarkCollapsedDot(DrawingContext context, Point center, double radius)
    {
        // Keep underlying native colour. At low magnification show the dark,
        // flattened void rather than trying to draw three subpixel folds.
        context.DrawEllipse(CollapsedCenter, null, center, radius * .61, Math.Max(.5, radius * .23));
    }

    internal static StreamGeometry EtchReticle(Size size, double spacing)
    {
        var marks = new StreamGeometry();
        using var path = marks.Open();
        for (var x = spacing; x < size.Width; x += spacing)
        for (var y = spacing; y < size.Height; y += spacing)
        {
            path.BeginFigure(new Point(x - 2.5, y), false);
            path.LineTo(new Point(x + 2.5, y));
            path.EndFigure(false);
            path.BeginFigure(new Point(x, y - 2.5), false);
            path.LineTo(new Point(x, y + 2.5));
            path.EndFigure(false);
        }
        return marks;
    }

    internal static bool Contains(Vector offset, double radius, double angle, int form)
    {
        var (sin, cos) = Math.SinCos(angle);
        return Outlines[form].FillContains(new Point((cos * offset.X + sin * offset.Y) / radius, (-sin * offset.X + cos * offset.Y) / radius));
    }

    private static Stream Open(string name) => AssetLoader.Open(
        new Uri($"avares://Darwinbots.Desktop/Assets/Microscopy/{name}"));

    private static Geometry[] ReadOutlines()
    {
        using var reader = new StreamReader(Open("contours.txt"));
        return Enumerable.Range(0, TileCount).Select(_ => Geometry.Parse(reader.ReadLine()!)).ToArray();
    }

    private static Bitmap ReadRelief(string filename)
    {
        using var stream = Open(filename);
        return new Bitmap(stream);
    }
}
