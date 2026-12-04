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
    private static readonly Color DeepContourInk = Color.FromArgb(235, 16, 27, 36);
    private static readonly Color LightContourInk = Color.FromArgb(219, 166, 198, 209);
    private static readonly ImmutablePen[] DeepRims = LivingRims(DeepContourInk);
    private static readonly ImmutablePen[] LightRims = LivingRims(LightContourInk);
    private static ImmutablePen[] LivingRims(Color ink) =>
        // Unit geometry scales by radius. The first four bands are exactly the
        // existing surface-cache bins, so direct and cached widths agree.
        new double[] { .143, .092, .067, .044, .028, .016, .011 }
            .Select(thickness => new ImmutablePen(ink.ToUInt32(), thickness)).ToArray();
    internal static bool NeedsLightContour(Color color) => 2 * color.R + 7 * color.G + color.B <= 830;
    private static int RimBand(double diameter) => diameter <= 18 ? 0 : diameter <= 27 ? 1
        : diameter <= 36 ? 2 : diameter <= 56 ? 3 : diameter <= 112 ? 4 : diameter <= 168 ? 5 : 6;
    private static readonly Geometry CourierFacet = Geometry.Parse("M0,-2.5 L2.5,0 L0,2.5 L-2.5,0 Z");
    private static readonly IBrush CourierGlaze = new ImmutableSolidColorBrush(Color.FromArgb(130, 180, 247, 237));
    private static readonly Pen CourierOutline = new(new ImmutableSolidColorBrush(Color.FromArgb(188, 25, 47, 53)), 0.75);
    private static readonly IBrush CollapsedCenter = new SolidColorBrush(Color.FromArgb(200,29,42,48));
    private static readonly Geometry[] Outlines = ReadOutlines();
    private static readonly Bitmap Overview = ReadRelief("relief-overview.png");
    private static readonly Bitmap LowLightOverview = ReadRelief("relief-overview-low-light.png");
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

    // Encoded RGB approximation. Only nearly black pigment on nearly black
    // paper needs the original light edge; normal specimens keep the overlap lip.
    internal static bool IsLowLight(Color color) => 2 * color.R + 7 * color.G + color.B <= 320;

    internal static void Draw(DrawingContext context, Point center, double radius, double angle,
        int form, ISolidColorBrush pigment, double outputScale, bool spent = false, SurfaceCache? cache = null,
        bool lowLightPlate = false)
    {
        var (sine, cosine) = Math.SinCos(angle);
        var transform = new Matrix(cosine * radius, sine * radius, -sine * radius, cosine * radius,
            center.X, center.Y);
        using var world = context.PushTransform(transform);
        // Choose using physical pixels so a scaled desktop doesn't get a blurry inspection.
        var diameter = 2 * radius * outputScale;
        var atlas = diameter > 112 ? Inspection : diameter > 36 ? Colony
            : lowLightPlate && !spent && form != Virus && IsLowLight(pigment.Color) ? LowLightOverview
            : Overview;
        if (!spent && form != Virus && cache?.Get(form, pigment.Color, diameter, atlas) is { } surface)
        {
            context.DrawImage(surface, SurfaceTile);
            return;
        }
        DrawLayers(context, form, pigment, atlas, spent, diameter);
    }

    private static void DrawLayers(DrawingContext context, int form, ISolidColorBrush pigment, Bitmap atlas, bool spent, double diameter)
    {
        // Use the existing contour draw; impressions may soften the inside of
        // the rim, but the stronger outer spine stays readable against water.
        // Inert material and real projectiles keep their previous silhouettes.
        IPen rim = spent || form == Virus ? Membrane :
            (NeedsLightContour(pigment.Color) ? LightRims : DeepRims)[RimBand(diameter)];
        context.DrawGeometry(pigment, rim, Outlines[form]);
        var tile = atlas.Size.Width / TileCount;
        context.DrawImage(atlas, new Rect(form * tile, spent ? tile : 0, tile, tile), UnitTile);
    }

    /// <summary>One precomposited transparent surface per real pigment, material and physical-size bin.
    /// Selected, macro, corpse and virus comparisons keep the reference renderer.</summary>
    internal sealed class SurfaceCache
    {
        internal const int MaxEntries = 128;
        private const int MaxPixelBytes = 2 * 1024 * 1024;
        private const int MaxProbes = 256, BuildBudget = 8, RetireBudget = 8, DormantFrames = 8;
        private sealed class Surface(RenderTargetBitmap bitmap, long lastFrame)
        {
            public RenderTargetBitmap Bitmap { get; } = bitmap;
            public long LastFrame { get; set; } = lastFrame;
        }

        private readonly Dictionary<(int Form, uint Tint, int Pixels), Surface> _surfaces = [];
        private readonly HashSet<(int Form, uint Tint, int Pixels)> _misses = [];
        private int _bytes;
        private int _builds, _retired;
        private bool _noDormantSurfaces;
        private bool _lowLightPlate;
        private long _frame;

        internal void BeginFrame(bool lowLightPlate)
        {
            // The plate rarely changes. Retire stale textures rather than adding
            // a second cache key dimension or retaining two copies of every pigment.
            if (_lowLightPlate != lowLightPlate)
            {
                Clear();
                _lowLightPlate = lowLightPlate;
            }
            _frame++;
            _builds = _retired = 0;
            _noDormantSurfaces = false;
            _misses.Clear();
        }

        internal Bitmap? Get(int form, Color tint, double diameter, Bitmap atlas)
        {
            if (diameter > 56) return null;
            var resolution = diameter <= 18 ? 40 : diameter <= 27 ? 58 : diameter <= 36 ? 78 : 120;
            var key = (form, tint.ToUInt32(), resolution);
            if (_surfaces.TryGetValue(key, out var existing))
            {
                existing.LastFrame = _frame;
                return existing.Bitmap;
            }
            if (_builds >= BuildBudget) return null;
            // A one-off mutation colour doesn't justify an offscreen render. Only
            // material variants shared by multiple visible bodies can take a slot.
            if (!_misses.Contains(key))
            {
                if (_misses.Count < MaxProbes) _misses.Add(key);
                return null;
            }

            var pixelBytes = resolution * resolution * 4;
            while (_surfaces.Count >= MaxEntries || _bytes + pixelBytes > MaxPixelBytes)
                if (!RetireDormant()) return null;
            var sprite = new RenderTargetBitmap(new PixelSize(resolution, resolution), new Vector(96, 96));
            try
            {
                using var graphics = sprite.CreateDrawingContext();
                var scale = resolution / SurfaceTile.Width;
                using var transform = graphics.PushTransform(new Matrix(scale, 0, 0, scale, resolution / 2.0, resolution / 2.0));
                DrawLayers(graphics, form, new ImmutableSolidColorBrush(tint), atlas, spent: false, diameter);
            }
            catch
            {
                sprite.Dispose();
                throw;
            }
            _surfaces.Add(key, new Surface(sprite, _frame));
            _bytes += pixelBytes;
            _builds++;
            return sprite;
        }

        private bool RetireDormant()
        {
            if (_noDormantSurfaces || _retired >= RetireBudget) return false;
            (int Form, uint Tint, int Pixels) evicted = default;
            Surface? oldest = null;
            foreach (var candidate in _surfaces)
            {
                if (_frame - candidate.Value.LastFrame < DormantFrames ||
                    (oldest is not null && oldest.LastFrame <= candidate.Value.LastFrame)) continue;
                evicted = candidate.Key;
                oldest = candidate.Value;
            }
            if (oldest is null)
            {
                _noDormantSurfaces = true;
                return false;
            }

            _surfaces.Remove(evicted);
            _bytes -= evicted.Pixels * evicted.Pixels * 4;
            _retired++;
            oldest.Bitmap.Dispose();
            return true;
        }

        internal void Clear()
        {
            foreach (var surface in _surfaces.Values) surface.Bitmap.Dispose();
            _surfaces.Clear();
            _misses.Clear();
            _bytes = 0;
        }
    }

    internal static void DrawCompactCourier(DrawingContext context, Point center)
    {
        // A sub-cell crystal silhouette. The caller paints the exact native
        // endpoint afterward, so this adds shape without replacing shot pigment.
        using var translate = context.PushTransform(new Matrix(1, 0, 0, 1, center.X, center.Y));
        context.DrawGeometry(CourierGlaze, CourierOutline, CourierFacet);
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
