using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Darwinbots.Desktop.Controls;

/// <summary>A shared, pigment-independent optical relief. Art never enters the engine or its snapshots.</summary>
internal static class MicroscopePlate
{
    internal const int Virus = 4;
    private const int TileCount = Virus + 1;
    private static readonly Rect UnitTile = new(-1, -1, 2, 2);
    private static readonly Pen Membrane = new(new SolidColorBrush(Color.FromArgb(112, 231, 244, 238)), 0.035);
    private static readonly Geometry[] Outlines = ReadOutlines();
    private static readonly Bitmap Relief = ReadRelief();
    private static readonly double Tile = Relief.Size.Height;

    internal static int Form(bool vegetable, ulong lineage, uint species)
    {
        if (vegetable) return 3;
        // The family, not the individual slot or frame, determines morphology.
        return (int)((lineage == 0 ? species : lineage) % 3);
    }

    internal static void Draw(DrawingContext context, Point center, double radius, double angle,
        int form, IBrush pigment, bool relief)
    {
        var (sine, cosine) = Math.SinCos(angle);
        var transform = new Matrix(cosine * radius, sine * radius, -sine * radius, cosine * radius,
            center.X, center.Y);
        using var world = context.PushTransform(transform);
        context.DrawGeometry(pigment, Membrane, Outlines[form]);
        if (relief)
            context.DrawImage(Relief, new Rect(form * Tile, 0, Tile, Tile), UnitTile);
    }

    private static Stream Open(string name) => AssetLoader.Open(
        new Uri($"avares://Darwinbots.Desktop/Assets/Microscopy/{name}"));

    private static Geometry[] ReadOutlines()
    {
        using var reader = new StreamReader(Open("contours.txt"));
        return Enumerable.Range(0, TileCount).Select(_ => Geometry.Parse(reader.ReadLine()!)).ToArray();
    }

    private static Bitmap ReadRelief()
    {
        using var stream = Open("relief.png");
        return new Bitmap(stream);
    }
}
