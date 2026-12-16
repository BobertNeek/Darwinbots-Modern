using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Controls;

public sealed partial class WorldViewport
{
    private uint? _markedFamily;
    internal uint? MarkedFamily
    {
        get => _markedFamily;
        set
        {
            if (value == _markedFamily) return;
            _markedFamily = value;
            InvalidateVisual();
        }
    }

    private void DrawFamilyMarks(DrawingContext context, uint species, double scaleX, double scaleY)
    {
        foreach (var cell in _snapshot.Organisms)
        {
            if (cell.Species != species || !cell.Exists || cell.IsCorpse || cell.IsHidden) continue;
            var center = ScreenPoint(cell.Position, scaleX, scaleY);
            var radius = Math.Max(5, cell.Radius * Math.Min(scaleX, scaleY) * _zoom);
            var point = center - new Vector(0, radius + 13);
            if (!IsOnScreen(point, 7)) continue;
            using var turn = context.PushTransform(Matrix.CreateRotation(Math.PI / 4) * Matrix.CreateTranslation(point.X, point.Y));
            context.DrawRectangle(MissionInk, null, new Rect(-5, -5, 10, 10), 1.8, 1.8);
            context.DrawRectangle(MissionGold, null, new Rect(-3.5, -3.5, 7, 7), 1.2, 1.2);
        }
    }

    private static readonly ImmutableSolidColorBrush MissionMint = new(0xffacfacb);
    private static readonly ImmutableSolidColorBrush MissionGold = new(0xffffd07f);
    private static readonly ImmutableSolidColorBrush MissionCoral = new(0xffffa38d);
    private static readonly ImmutableSolidColorBrush MissionInk = new(0xef071d20);
    private static readonly ImmutableSolidColorBrush BlackoutWash = new(0x83030a19);
    private static readonly ImmutablePen LampEdge = new(0x98f2ce78, 1.3);
    private static readonly ImmutablePen MarkerLight = new(0x99b8decf, 1.1);
    private static readonly ImmutablePen FriendlyRim = new(0xcd9dffd3, 1.45);
    private static readonly ImmutablePen RivalRim = new(0xc9ffa28f, 1.45);
    private static readonly LinearGradientBrush Sunbeam = new()
    {
        StartPoint = new RelativePoint(.5, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(.5, 1, RelativeUnit.Relative),
        GradientStops =
        [
            new GradientStop(Color.FromUInt32(0x51f4d779), 0),
            new GradientStop(Color.FromUInt32(0x1bf5d176), .55),
            new GradientStop(Color.FromUInt32(0x0de2b867), 1),
        ],
    };

    private static readonly RadialGradientBrush Shaft = new()
    {
        GradientStops =
        [
            new GradientStop(Color.FromUInt32(0x2affec9d), 0),
            new GradientStop(Color.FromUInt32(0x0ffbe79a), .6),
            new GradientStop(Color.FromUInt32(0x00fad879), 1),
        ],
    };
    private static readonly ImmutableSolidColorBrush Pollen = new(0x7affdc87);
    private static readonly ImmutableSolidColorBrush PollenGlow = new(0x19ffd85e);

    private void DrawSunlight(DrawingContext context, Rect band)
    {
        context.FillRectangle(Sunbeam, band);
        if (band.Width < 6 || _highContrastMode) return;
        using var clip = context.PushClip(band);
        var t = AmbientWaterMotion ? _snapshot.Tick : 0;
        // The soft caustics stay inside the two exact, scored light boundaries.
        using (context.PushTransform(Matrix.CreateTranslation(-band.Center.X, -band.Top)
            * Matrix.CreateSkew(-.13, 0) * Matrix.CreateTranslation(band.Center.X, band.Top)))
        {
            for (var i = 0; i < 5; i++)
            {
                var x = band.Left + band.Width * (.12 + i * .23 + Math.Sin(t * .009 + i * 4.1) * .04);
                context.DrawEllipse(Shaft, null, new Point(x, band.Top), band.Width * (i % 2 == 0 ? .11 : .26),
                    band.Height * (.74 + i * .09));
            }
        }
        if (!AmbientWaterMotion) return;
        for (var i = 0; i < 32; i++)
        {
            var speed = .0004 + (i % 4) * .00014;
            var y = (i * .618 + t * speed) % 1;
            var x = (i * .381966 + .1 + Math.Sin(y * 9 + i) * .045) % 1;
            var center = new Point(band.Left + band.Width * x, band.Top + band.Height * y);
            var size = .55 + .24 * (i % 4);
            if (i % 3 == 0) context.DrawEllipse(PollenGlow, null, center, size * 3, size * 3);
            context.DrawEllipse(Pollen, null, center, size, size);
        }
    }

    private readonly Dictionary<(string, IBrush), FormattedText> _missionText = [];
    private readonly List<Rect> _missionCaptions = [];

    private void DrawMissionBands(DrawingContext context, CampaignProgress run)
    {
        if (run.Culture?.Phase == "blackout")
            context.FillRectangle(BlackoutWash, new Rect(Bounds.Size));
        if (run.Extraction is { } extraction)
            Mark(extraction.DestinationX, "Extraction bank", true);
        if (run.Fen is { StationX: > 0 } fen)
        {
            Mark(fen.WestEdge, "West bank", false);
            if (fen.Phase is "crossing" or "station")
                Mark(fen.StationX, "Field station", true, fen.Route);
            Mark(fen.EastEdge, "East bank", fen.Phase is "final_reach" or "arrival");
        }

        void Mark(double worldX, string text, bool goal, string? passage = null)
        {
            var x = worldX * ScaleX * _zoom + _pan.X;
            if (x < 0 || x > Bounds.Width) return;
            var y = Bounds.Height * (passage == "south" ? .72 : run.Fen is { Route: "south" } && !goal ? .48 : .30);
            context.DrawLine(goal ? LampEdge : MarkerLight, new Point(x, passage == "south" ? y : 0),
                new Point(x, passage == "north" ? y : Bounds.Height));
            MissionCaption(context, text, goal ? MissionGold : MissionMint, new Point(x, y));
        }
    }

    private void DrawMissionCells(DrawingContext context, CampaignProgress run)
    {
        var scale = Math.Min(ScaleX, ScaleY) * _zoom;
        var firstPlayer = true;
        var firstThreat = true;
        foreach (var cell in _snapshot.Organisms)
        {
            if (!cell.Exists || cell.IsHidden || cell.IsCorpse) continue;
            var screen = ScreenPoint(cell.Position, ScaleX, ScaleY);
            var radius = RenderedRadius(cell.Radius * scale, RenderSkins) + 5;
            if (!IsOnScreen(screen, radius)) continue;
            var player = false;
            var threat = false;
            var below = false;
            string? label = null;
            switch (run.Scenario)
            {
                case "nursery" when cell.ParentAbsoluteId is null or 0:
                    player = true;
                    if (_snapshot.Population <= 4) label = "Founder";
                    break;
                case "cannibal":
                    if (cell.FounderName == "Cannibal founder.txt")
                    {
                        player = true;
                        below = cell.ParentAbsoluteId > 0;
                        label = below ? "Offspring" : "Hunter";
                    }
                    else if (cell.FounderName == "Rival.txt") { threat = true; label = "Rival"; }
                    else if (cell.FounderName == "Stranger.txt") { below = true; label = "Stranger"; }
                    break;
                case "leviathan":
                    player = cell.FounderName == "Player.txt";
                    threat = cell.FounderName == "Leviathan.txt";
                    below = threat;
                    label = player ? "Your cell" : threat ? "Leviathan" : null;
                    break;
                case "symbiosis" when cell.FounderName == "Symbiont Founder":
                case "pandemic" when cell.FounderName == "Player Strain":
                    player = true;
                    if (firstPlayer) label = "Your colony";
                    break;
                case "pandemic" when cell.FounderName == "Plague Vector":
                    threat = true;
                    if (firstThreat) label = "Infected";
                    break;
                case "divided_fen" when run.Fen is { } fen:
                    if (fen.Phase == "source" && cell.ParentAbsoluteId is null or 0)
                    {
                        player = true;
                        label = "Founder";
                    }
                    else if (fen.Phase == "launch" && cell.ParentAbsoluteId > 0)
                    {
                        player = true;
                        if (_selectedKey == KeyOf(cell)) label = "Selected daughter";
                    }
                    else if (fen.Phase != "cultivate" && cell.Slot == fen.MigrantSlot && cell.Generation == fen.MigrantGeneration)
                    {
                        player = true;
                        label = "Daughter";
                    }
                    break;
            }
            if (player || threat)
            {
                context.DrawEllipse(null, player ? FriendlyRim : RivalRim, screen, radius, radius);
                if (player) firstPlayer = false;
                if (threat) firstThreat = false;
            }
            if (label is null) continue;
            if (screen.Y < 108 + radius) below = true;
            if (screen.Y > Bounds.Height - 56 - radius) below = false;
            var sign = below ? 1 : -1;
            var target = new Point(screen.X, screen.Y + sign * (radius + 29));
            var caption = MissionCaption(context, label, player ? MissionMint : threat ? MissionCoral : MissionGold, target);
            context.DrawLine(MarkerLight, new Point(screen.X, screen.Y + sign * radius),
                new Point(caption.Center.X, below ? caption.Top : caption.Bottom));
        }
    }

    private FormattedText MissionText(string value, IBrush color)
    {
        if (!_missionText.TryGetValue((value, color), out var text))
        {
            text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(DesktopFonts.Body, FontStyle.Normal, FontWeight.SemiBold), 12.5, color);
            _missionText[(value, color)] = text;
        }
        return text;
    }

    private Rect MissionCaption(DrawingContext context, string value, IBrush color, Point target)
    {
        var text = MissionText(value, color);
        var width = text.Width + 18;
        var x = Math.Clamp(target.X - width * .5, 6, Math.Max(6, Bounds.Width - width - 6));
        var y = Math.Clamp(target.Y - 12, 7, Math.Max(7, Bounds.Height - 32));
        var rect = new Rect(x, y, width, 24);
        foreach (var placed in _missionCaptions)
            if (rect.Intersects(placed.Inflate(2)))
                rect = rect.Translate(new Vector(0, y < Bounds.Height * .5 ? -27 : 27));
        _missionCaptions.Add(rect);
        context.DrawRectangle(MissionInk, null, new RoundedRect(rect, 7));
        context.DrawText(text, new Point(rect.Left + 9, rect.Center.Y - text.Height * .5));
        return rect;
    }
}
