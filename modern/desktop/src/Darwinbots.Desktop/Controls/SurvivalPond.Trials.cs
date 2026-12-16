using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Survival;

namespace Darwinbots.Desktop.Controls;

public sealed partial class SurvivalPond
{
    private static readonly ImmutableSolidColorBrush NightWater = new(0x8b07112c);
    private static readonly ImmutableSolidColorBrush CurrentWater = new(0x35026cb0);
    private static readonly ImmutableSolidColorBrush QuietWater = new(0x334dc58b);
    private static readonly ImmutableSolidColorBrush StreamWater = new(0x3689dfeb);

    private void DrawTrial(DrawingContext dc, CellTrial t)
    {
        var tick = (ulong)(t.Seconds * 60);
        var center = Place(t.Player.Position);
        if (t.Role is CellRole.SunCell or CellRole.SolarThief or CellRole.Partners)
        {
            if (t.Night) dc.FillRectangle(NightWater, new Rect(Bounds.Size));
            else
            {
                var light = Place(t.Light);
                var rx = CellTrial.LightRadius * Bounds.Width / CellTrial.Width;
                var ry = CellTrial.LightRadius * Bounds.Height / CellTrial.Height;
                dc.DrawEllipse(Sun, null, light, rx * 1.55, ry * 1.55);
                dc.DrawEllipse(null, Gold, light, rx, ry);
            }
        }

        if (t.Role == CellRole.FilterFeeder)
        {
            dc.DrawLine(Guide, new Point(0, Bounds.Height / 2), new Point(Bounds.Width, Bounds.Height / 2));
            var last = Place(new Vector2(0, t.Stream(0)));
            var band = new Pen(StreamWater, 36 * Scale, lineCap: PenLineCap.Round);
            for (var i = 1; i <= 30; i++)
            {
                var x = i * CellTrial.Width / 30;
                var next = Place(new(x, t.Stream(x)));
                dc.DrawLine(band, last, next);
                last = next;
            }
            foreach (var speck in t.Specks)
                dc.DrawEllipse(Mint, null, Place(speck.Position), speck.Radius * Scale, speck.Radius * Scale);
            if (t.Filtering) dc.DrawEllipse(null, Guide, center, 54 * Scale, 54 * Scale);
        }

        if (t.Role == CellRole.Colony)
        {
            var width = Bounds.Width;
            dc.FillRectangle(CurrentWater, new Rect(width * .5, 0, width * .25, Bounds.Height));
            dc.FillRectangle(QuietWater, new Rect(width * .75, 0, width * .25, Bounds.Height));
            dc.DrawLine(Chosen, new Point(.75 * width, 0), new Point(.75 * width, Bounds.Height));
            for (var i = 0; i < 12; i++)
            {
                var x = width * (.735 - (t.Seconds / 2 + i * .38) % 1 * .208);
                var y = Bounds.Height * ((i + .5) / 12);
                dc.DrawLine(Cord, new Point(x + 17, y), new Point(x, y));
                dc.DrawLine(Cord, new Point(x + 5, y - 4), new Point(x, y));
                dc.DrawLine(Cord, new Point(x + 5, y + 4), new Point(x, y));
            }
        }

        if (t.Goal is { } goal)
        {
            var target = Place(goal);
            dc.DrawLine(Guide, center, target);
            dc.DrawEllipse(null, Chosen, target, 5, 5);
        }
        foreach (var plant in t.Plants)
            if (plant.Respawn <= 0) DrawAlgae(dc, Place(plant.Position), plant.Radius * Scale, plant.Angle);
        if (t.Host != null) DrawLink(dc, center, Place(t.Host.Position), true);
        uint seed = 1;
        foreach (var other in t.Swimmers)
        {
            if (other.Respawn > 0) continue;
            var p = Place(other.Position);
            var r = other.Radius * Scale;
            var color = t.Role switch
            {
                CellRole.Hunter => 0xffa9f37au,
                CellRole.Parasite => 0xff7fcbe4u,
                _ => 0xfffe6546u
            };
            OrganicCellRenderer.DrawCell(dc, p, r, other.Angle, Color.FromUInt32(color), false, false,
                tick, ++seed, other.Reserve / 43, 0, 0, 0, .65, true, Tail);
            if (t.Role == CellRole.Parasite)
            {
                dc.DrawEllipse(null, other.Taken >= 12 ? Gold : Cord, p, 1.3 * r + 4, 1.3 * r + 4);
                var bar = new Rect(p.X - 17, p.Y + 1.3 * r + 7, 34, 4);
                dc.FillRectangle(Ink, bar, 2);
                dc.FillRectangle(other.Taken >= 12 ? Amber : Mint, bar.WithWidth(Math.Clamp(34 * other.Reserve / 43, 0, 34)), 2);
            }
        }

        var lastLink = center;
        foreach (var link in t.Links)
        {
            var p = Place(link.Position);
            DrawLink(dc, lastLink, p, true);
            var partner = t.Role == CellRole.Partners;
            OrganicCellRenderer.DrawCell(dc, p, link.Radius * Scale, link.Angle,
                Color.FromUInt32(partner ? 0xffffc05d : t.Spec.Color), false, false, tick, ++seed,
                (partner ? t.PartnerEnergy : t.Energy) / 100, 0, 0, 0, .4);
            lastLink = p;
        }
        var radius = t.Player.Radius * Scale;
        if (t.Flash > 0)
            dc.DrawEllipse(Shine, Chosen, center, 100 * Scale, 100 * Scale);
        dc.DrawEllipse(Shine, null, center, radius * 2.1, radius * 2.1);
        dc.DrawEllipse(null, t.Hurt > 0 ? Gold : Chosen, center, radius * 1.3 + 5, radius * 1.3 + 5);
        OrganicCellRenderer.DrawCell(dc, center, radius, t.Player.Angle, Color.FromUInt32(t.Spec.Color), false, false,
            tick, 11, t.Energy / 100, 0, 0, 0, Math.Clamp(t.Player.Velocity.Length() / 150, 0, 1), true, Tail,
            new CellPowersSnapshot(Hairs: (byte)(t.Role == CellRole.FilterFeeder && t.Filtering ? 16 : 0),
                Sleeping: t.Sleeping, StolenSolar: t.Role == CellRole.SolarThief && t.Bites > 0));
        if (t.State == PlayState.Ready) Label(dc, "You", new Point(center.X, center.Y - 1.3 * radius - 11), Mint);
        if (t.Sleeping) Label(dc, "Asleep", new Point(center.X, center.Y - 1.3 * radius - 11), Amber);
        foreach (var ripple in t.Ripples)
        {
            var point = Place(ripple.Position);
            Label(dc, ripple.Text, new Point(point.X, point.Y - 18 - 36 * (t.Seconds - ripple.Born)), ripple.Damage ? Coral : Mint);
        }
    }
}
