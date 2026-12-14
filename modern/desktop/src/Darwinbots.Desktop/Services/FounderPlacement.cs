using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

/// <summary>Pick an open nursery when the workshop releases one founder.</summary>
internal static class FounderPlacement
{
    public static string AvailableName(EngineSnapshot pond, string original)
    {
        var name = original;
        for (var i = 2; pond.Species.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); ++i)
            name = $"{original} {i}";
        return name;
    }

    public static SpeciesPlacement Find(EngineSnapshot pond)
    {
        var width = pond.WorldSize[0];
        var height = pond.WorldSize[1];
        var best = new SpeciesPlacement(SpeciesPlacementMode.Center);
        var bestScore = float.NegativeInfinity;
        // Sample broadly even in a mostly empty pond, and consider the exact centers of
        // small vents that might otherwise fall between two sample positions.
        for (var y = 3; y <= 17; y++)
            for (var x = 4; x <= 26; x++)
                Consider(width * x / 30, height * y / 20);
        foreach (var zone in pond.Biomes)
            if (zone.Kind == "thermal_vent") Consider(zone.Center[0], zone.Center[1]);
        return best;

        void Consider(float x, float y)
        {
            var clearance = Math.Min(Math.Min(x, width - x), Math.Min(y, height - y));
            foreach (var wall in pond.Obstacles)
            {
                var dx = Math.Max(0, Math.Max(wall.Minimum[0] - x, x - wall.Maximum[0]));
                var dy = Math.Max(0, Math.Max(wall.Minimum[1] - y, y - wall.Maximum[1]));
                if (dx == 0 && dy == 0) return;
                clearance = Math.Min(clearance, MathF.Sqrt(dx * dx + dy * dy));
            }
            foreach (var cell in pond.Organisms)
            {
                if (!cell.Exists || cell.IsHidden) continue;
                var dx = cell.Position[0] - x;
                var dy = cell.Position[1] - y;
                clearance = Math.Min(clearance, MathF.Sqrt(dx * dx + dy * dy) - cell.Radius);
            }
            var score = Math.Min(clearance, 800);
            foreach (var zone in pond.Biomes)
            {
                var dx = x - zone.Center[0];
                var dy = y - zone.Center[1];
                if (dx * dx + dy * dy > zone.Radius * zone.Radius) continue;
                if (zone.Kind == "toxin_pocket") { score -= 1000; break; }
                if (zone.Kind == "thermal_vent" && clearance > 320)
                    score = Math.Max(score, 820 + Math.Min(clearance, 800) * .5f - MathF.Sqrt(dx * dx + dy * dy) * .22f);
            }
            score -= (Math.Abs(x / width - .5f) + Math.Abs(y / height - .5f)) * 145;
            if (score <= bestScore) return;
            bestScore = score;
            best = new SpeciesPlacement(SpeciesPlacementMode.Fixed, x, y);
        }
    }
}
