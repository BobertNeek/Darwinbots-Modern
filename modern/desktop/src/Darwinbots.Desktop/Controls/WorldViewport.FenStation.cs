using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

public sealed partial class WorldViewport
{
    private static readonly ImmutablePen StationEtch = new(0x505baba1, 1);
    private static readonly ImmutablePen StationRail = new(0xff508780, 1.5);
    private static readonly ImmutablePen StationLive = new(0xff92efc0, 2.2);
    private static readonly ImmutableSolidColorBrush StationGlass = new(0xff082729);
    private static readonly ImmutableSolidColorBrush StationFluid = new(0xff51bc98);
    private static readonly LinearGradientBrush StationPlate = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(.35, 1, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.FromUInt32(0xfa245451), 0),
            new GradientStop(Color.FromUInt32(0xfa0d3032), .48),
            new GradientStop(Color.FromUInt32(0xfa061d22), 1),
        ],
    };

    private void DrawFenStation(DrawingContext context, RoundedRect frame, DividedFenProgress fen, bool selected)
    {
        var rect = frame.Rect;
        context.DrawRectangle(StationPlate, selected ? BarrierSelectedPen : StationRail, frame);
        if (rect.Width < 90 || rect.Height < 60) return;

        Point At(double u, double v) => new(rect.Left + rect.Width * u, rect.Top + rect.Height * v);
        void Label(string caption, IBrush ink, Point center)
        {
            var text = MissionText(caption, ink);
            context.DrawText(text, center - new Vector(text.Width / 2, text.Height / 2));
        }

        context.DrawRectangle(null, StationEtch, rect.Deflate(5), 8, 8);
        var unit = Math.Clamp(Math.Min(rect.Width / 340, rect.Height / 220), .45, 1.5);
        var detailed = rect.Width >= 204 && rect.Height >= 125;
        if (detailed)
        {
            for (var i = 0; i <= 40; i++)
            {
                var x = .1 + i * .02;
                var tick = new Vector(0, i % 5 == 0 ? 6 : 3);
                context.DrawLine(StationEtch, At(x, 0) + new Vector(0, 5), At(x, 0) + new Vector(0, 5) + tick);
                context.DrawLine(StationEtch, At(x, 1) - new Vector(0, 5), At(x, 1) - new Vector(0, 5) - tick);
            }
        }
        if (fen.Phase == "cultivate")
        {
            DrawRack(.26, "West samples", !fen.LampEast, fen.WestCrates, fen.WestPacked, fen.WestCharge, fen.WestDrawSize);
            DrawRack(.74, "East samples", fen.LampEast, fen.EastCrates, fen.EastPacked, fen.EastCharge, fen.EastDrawSize);
            context.DrawLine(StationEtch, At(.5, .12), At(.5, .52));
            context.DrawEllipse(StationGlass, LampEdge, At(.5, .72), unit * 9, unit * 9);
            context.DrawEllipse(MissionGold, null, At(.5, .72), unit * 4, unit * 4);
            return;
        }

        // The chart follows the two real legs, including the pause between them.
        var span = fen.EastEdge - fen.WestEdge;
        if (span <= 0) return;
        var station = (fen.StationX - fen.WestEdge) / span;
        var position = fen.Phase == "crossing" ? fen.StationX - fen.Distance : fen.EastEdge - fen.Distance;
        var progress = Math.Clamp((position - fen.WestEdge) / span, 0, 1);
        var passage = fen.Route == "south" ? .73 : .27;
        Point Track(double distance, double level) =>
            At(.10 + distance * .80, .5 + (level - .5) * Math.Min(1, Math.Min(distance, 1 - distance) / .2));

        DrawLeg(.27, 1, StationEtch);
        DrawLeg(.73, 1, StationEtch);
        DrawLeg(passage, 1, StationRail);
        DrawLeg(passage, progress, StationLive);
        var stop = Track(station, passage);
        context.DrawEllipse(StationGlass, LampEdge, stop, 8 * unit, 8 * unit);
        context.DrawEllipse(MissionGold, null, stop, 3 * unit, 3 * unit);
        context.DrawEllipse(MissionMint, StationLive, At(.1, .5), 4 * unit, 4 * unit);
        context.DrawEllipse(StationGlass, fen.Phase == "final_reach" ? LampEdge : StationRail, At(.9, .5), 5 * unit, 5 * unit);
        var dot = Track(progress, passage);
        context.DrawEllipse(PollenGlow, null, dot, 16 * unit, 16 * unit);
        context.DrawEllipse(StationGlass, StationLive, dot, 7 * unit, 7 * unit);
        context.DrawEllipse(MissionMint, null, dot, 4 * unit, 4 * unit);
        if (detailed) Label(fen.Route == "south" ? "South passage" : "North passage", MissionMint, rect.Center);

        void DrawLeg(double level, double end, IPen pen)
        {
            var start = Track(0, level);
            foreach (var corner in (ReadOnlySpan<double>)[.2, .8, 1])
            {
                var to = Track(Math.Min(corner, end), level);
                context.DrawLine(pen, start, to);
                if (corner >= end) break;
                start = to;
            }
        }

        // At compact sizes the mission controls cover the bottom of the plate.
        // Keep all readings in the top half, with just the lamp circuit below.
        void DrawRack(double x, string bank, bool lit, int shipped, ulong packed, ulong charge, ulong draw)
        {
            if (detailed) Label(bank, lit ? MissionGold : MissionMint, At(x, .16));
            if (lit) context.DrawEllipse(PollenGlow, null, At(x, .34), 52 * unit, 38 * unit);
            var wire = lit ? LampEdge : StationEtch;
            context.DrawLine(wire, At(x, .54), At(x, .72));
            context.DrawLine(wire, At(x, .72), At(.5, .72));
            context.DrawEllipse(StationGlass, wire, At(x, .72), 4 * unit, 4 * unit);
            var count = Math.Clamp(fen.CratesPerBank, 1, 4);
            for (var i = 0; i < count; i++)
            {
                var center = At(x + (i - (count - 1) * .5) * (.25 / count), .34);
                var half = Math.Min(10 * unit, rect.Width * .10 / count);
                var vial = new Rect(center.X - half, center.Y - 13 * unit, 2 * half, 29 * unit);
                var level = i < shipped ? 1 : i == shipped && fen.CrateEnergy > 0
                    ? Math.Min(1, (double)packed / fen.CrateEnergy) : 0;
                context.DrawRectangle(StationGlass, i < shipped ? FriendlyRim : StationRail, vial, half, half);
                if (level > 0)
                {
                    var well = vial.Deflate(2 * unit);
                    using var clip = context.PushClip(new RoundedRect(well, half));
                    context.FillRectangle(StationFluid, well.Translate(new Vector(0, well.Height * (1 - level))));
                    if (i < shipped)
                        context.DrawEllipse(MissionMint, null, center - new Vector(half * .24, 3 * unit), 2 * unit, 2 * unit);
                }
                context.DrawLine(i < shipped ? StationLive : StationRail,
                    vial.TopLeft + new Vector(half * .35, 0), vial.TopRight - new Vector(half * .35, 0));
            }
            var meter = new Rect(At(x - .12, .47), new Size(rect.Width * .24, Math.Max(2, 4 * unit)));
            context.DrawRectangle(StationGlass, StationEtch, meter, 2, 2);
            var fraction = draw == 0 ? 1 : Math.Min(1, (double)charge / draw);
            if (fraction > 0)
                context.DrawRectangle(lit && draw > 0 ? MissionGold : MissionMint, null,
                    meter.WithWidth(meter.Width * fraction), 2, 2);
        }
    }
}
