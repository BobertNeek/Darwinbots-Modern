using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
        int form, IBrush pigment, double outputScale, bool spent = false)
    {
        var (sine, cosine) = Math.SinCos(angle);
        var transform = new Matrix(cosine * radius, sine * radius, -sine * radius, cosine * radius,
            center.X, center.Y);
        using var world = context.PushTransform(transform);
        context.DrawGeometry(pigment, Membrane, Outlines[form]);
        // Choose using physical pixels so a scaled desktop doesn't get a blurry inspection.
        var diameter = 2 * radius * outputScale;
        var atlas = diameter <= 36 ? Overview : diameter <= 112 ? Colony : Inspection;
        var tile = atlas.Size.Width / TileCount;
        context.DrawImage(atlas, new Rect(form * tile, spent ? tile : 0, tile, tile), UnitTile);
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
