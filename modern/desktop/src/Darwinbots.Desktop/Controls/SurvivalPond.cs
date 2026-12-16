using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Survival;

namespace Darwinbots.Desktop.Controls;

/// <summary>Same microscope optics in both modes. All hit tests use the camera that drew the cells.</summary>
public sealed partial class SurvivalPond : Control
{
    private static readonly ImmutableSolidColorBrush Mint = new(0xffacffe2);
    private static readonly ImmutableSolidColorBrush Amber = new(0xffffdc81);
    private static readonly ImmutableSolidColorBrush Coral = new(0xffff9779);
    private static readonly ImmutableSolidColorBrush Algae = new(0xff79ba54);
    private static readonly ImmutableSolidColorBrush Core = new(0xffd4f18a);
    private static readonly ImmutableSolidColorBrush Ink = new(0xbf031b1a);
    private static readonly ImmutablePen Bond = new(0xffffefb4, 2.6, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen BondLight = new(0x45f7ec99, 6.5, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen Cord = new(0x9cb0cfbf, 1.2);
    private static readonly Pen Guide = new(new ImmutableSolidColorBrush(0x7f9de7cd), 1.2, DashStyle.Dash);
    private static readonly ImmutablePen Rim = new(0xc3c2fc82, .9);
    private static readonly ImmutablePen Chosen = new(0xff9fffe0, 1.6);
    private static readonly ImmutablePen Gold = new(0xffffd274, 1.6);
    private static readonly RadialGradientBrush Sun = Halo(0x9cffdf83);
    private static readonly RadialGradientBrush Shine = Halo(0x4daeefd3);
    private static readonly RadialGradientBrush Bloom = Halo(0x3047bd69);
    private static readonly IReadOnlyList<FlagellumSnapshot> Tail = [new(MathF.PI, 1.05f)];
    private static readonly Typeface Readout = new(DesktopFonts.Body, FontStyle.Normal, FontWeight.SemiBold);
    private readonly Dictionary<ulong, Relative> _previous = [];
    internal EvolutionPond? Quest { get; set; }
    internal CellTrial? Trial { get; set; }
    internal float Interpolation { get; set; } = 1f;

    internal void BeginStep()
    {
        _previous.Clear();
        if (Quest is null) return;
        foreach (var cell in Quest.Family) _previous[cell.Bot.UniqueId] = cell;
    }

    internal void ResetCamera()
    {
        _previous.Clear();
        Interpolation = 1f;
        InvalidateVisual();
    }

    private static RadialGradientBrush Halo(uint color) => new()
    {
        GradientStops = [new(Color.FromUInt32(color), 0), new(Color.FromUInt32(color & 0xffffff), 1)]
    };

    private double WorldWidth => Quest == null ? CellTrial.Width : EvolutionPond.Width;
    private double WorldHeight => Quest == null ? CellTrial.Height : EvolutionPond.Height;
    private double Scale => Math.Min(Bounds.Width / WorldWidth, Bounds.Height / WorldHeight);
    private Point Place(Vector2 p) => new(p.X * Bounds.Width / WorldWidth, p.Y * Bounds.Height / WorldHeight);
    internal Vector2 WorldPoint(Point p) => new((float)(p.X * WorldWidth / Math.Max(1, Bounds.Width)),
                                               (float)(p.Y * WorldHeight / Math.Max(1, Bounds.Height)));

    private Vector2 VisiblePosition(Relative cell) => Vector2.Lerp(
        _previous.GetValueOrDefault(cell.Bot.UniqueId, cell).Position, cell.Position, Interpolation);

    internal Vector2 PickRelative(Vector2 target)
    {
        var nearest = Quest?.Family.MinBy(cell => Vector2.DistanceSquared(target, VisiblePosition(cell)));
        return nearest != null && Vector2.Distance(target, VisiblePosition(nearest)) <= nearest.Bot.Radius * 1.28 + 30
            ? nearest.Position : target;
    }

    public override void Render(DrawingContext context)
    {
        if (Scale <= 0) return;
        // A transparent fill also makes the water between cells a pointer target.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        DrawWater(context);
        if (Quest is { } pond) DrawFamily(context, pond);
        else if (Trial is { } trial) DrawTrial(context, trial);
    }

    private void DrawFamily(DrawingContext dc, EvolutionPond pond)
    {
        var bloom = Place(pond.Bloom);
        dc.DrawEllipse(Bloom, null, bloom, 800 * Scale, 800 * Scale);
        dc.DrawEllipse(null, Guide, bloom, 305 * Scale, 305 * Scale);
        if (!pond.Withhold)
        {
            var index = 0;
            foreach (var alga in pond.Algae)
            {
                if (alga.Ready == 0) DrawAlgae(dc, Place(alga.Position), Math.Max(3, 42 * Scale), index);
                index++;
            }
        }
        if (pond.Habitat != Habitat.Sheltered)
        {
            var progress = 1.0 - pond.NextPulse / (double)EvolutionPond.Pulse;
            if (progress > .86 || progress < .08)
            {
                var x = Bounds.Width * ((progress + .14) % 1 / .22);
                using var fade = dc.PushOpacity(.34);
                dc.DrawEllipse(Shine, null, new Point(x, Bounds.Height / 2), Bounds.Width * .15, Bounds.Height);
            }
        }

        var positions = new Dictionary<OrganismKey, Point>();
        foreach (var cell in pond.Family) positions[cell.Key] = Place(VisiblePosition(cell));
        foreach (var tie in pond.Ties)
            if (positions.TryGetValue(tie.First, out var a) && positions.TryGetValue(tie.Second, out var b))
            {
                DrawLink(dc, a, b, tie.Hardened);
                if (Math.Abs(tie.EnergyFlow) < .1f) continue;
                var phase = AnimationCycle / 15 % 1;
                if (tie.EnergyFlow < 0) phase = 1 - phase;
                var pulse = new Point(a.X + (b.X - a.X) * phase, a.Y + (b.Y - a.Y) * phase);
                dc.DrawEllipse(Sun, null, pulse, 9, 9);
                dc.DrawEllipse(Amber, null, pulse, 3, 3);
            }

        var selected = pond.Selected;
        foreach (var cell in pond.Family)
        {
            var bot = cell.Bot;
            var p = positions[cell.Key];
            var previous = _previous.GetValueOrDefault(bot.UniqueId, cell).Bot;
            var r = Math.Max(4, Scale * (previous.Radius + (bot.Radius - previous.Radius) * Interpolation));
            var aim = previous.Aim + Math.IEEERemainder(bot.Aim - previous.Aim, 1256) * Interpolation;
            var carrier = cell.Genes[pond.Signature] > 0 && pond.Method == Method.Evolve;
            var pigment = carrier ? 0xffffba61u : bot.UniqueId == 1 ? 0xff63eed6u : 0xff6cc6e3u;
            var speed = Math.Clamp(new Vector2(bot.Velocity[0], bot.Velocity[1]).Length() / 22, 0, 1);
            dc.DrawEllipse(Shine, null, p, 1.7 * r, 1.7 * r);
            var flagella = bot.Flagella;
            if (pond.State == PlayState.Ready && cell.Genes.Flagella > 0)
                flagella = Enumerable.Range(0, cell.Genes.Flagella).Select(i =>
                    new FlagellumSnapshot(MathF.PI + (i - (cell.Genes.Flagella - 1) * .5f) * .47f, 1)).ToArray();
            OrganicCellRenderer.DrawCell(dc, p, r, -aim / 200.0, Color.FromUInt32(pigment), false, false,
                (ulong)AnimationCycle, (uint)bot.UniqueId, Math.Min(1, bot.Energy / 7000d),
                Math.Min(1, bot.Shell / 120d), 0, 0, speed, true, flagella, bot.Powers, classicTail: false);

            if (cell == selected || carrier)
                dc.DrawEllipse(null, cell == selected ? Chosen : Gold, p, 1.28 * r + 3, 1.28 * r + 3);
            if (bot.Energy < 1100 || cell == selected || pond.Family.Count == 1)
            {
                var rect = new Rect(p.X - 16, p.Y + 1.28 * r + 6, 32, 4);
                dc.FillRectangle(Ink, rect, 2);
                dc.FillRectangle(bot.Energy < 1100 ? Coral : Mint, rect.WithWidth(Math.Clamp(bot.Energy / 225d, 1, 32)), 2);
            }
        }
        foreach (var flash in pond.Flashes)
        {
            var t = (pond.Cycle - flash.Cycle) / 35d;
            using var fade = dc.PushOpacity(1 - t);
            dc.DrawEllipse(null, Chosen, Place(flash.Position), 4 + t * 21, 4 + t * 21);
        }
    }

    private static void DrawLink(DrawingContext dc, Point a, Point b, bool solid)
    {
        if (solid) dc.DrawLine(BondLight, a, b);
        dc.DrawLine(solid ? Bond : Cord, a, b);
    }

    private static void DrawAlgae(DrawingContext dc, Point p, double radius, double phase)
    {
        dc.DrawEllipse(Bloom, null, p, radius * 2, radius * 2);
        for (var j = 0; j < 6; j++)
        {
            double angle = j * 2.4 + phase, s = Math.Sqrt(j) * radius * .4;
            var seed = new Point(p.X + s * Math.Cos(angle), p.Y + s * Math.Sin(angle));
            var r = radius * (.42 - .035 * j);
            dc.DrawEllipse(Algae, Rim, seed, r, r);
            dc.DrawEllipse(Core, null, new Point(seed.X - .14 * r, seed.Y - .2 * r), r * .4, r * .32);
        }
    }

    private void Label(DrawingContext dc, string value, Point point, IBrush color)
    {
        var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Readout, 14, color);
        var x = Math.Clamp(point.X - text.Width / 2, 4, Math.Max(4, Bounds.Width - text.Width - 4));
        var y = Math.Clamp(point.Y - text.Height, 4, Math.Max(4, Bounds.Height - text.Height - 4));
        dc.FillRectangle(Ink, new Rect(x - 4, y - 2, text.Width + 8, text.Height + 4), 4);
        dc.DrawText(text, new Point(x, y));
    }
}
