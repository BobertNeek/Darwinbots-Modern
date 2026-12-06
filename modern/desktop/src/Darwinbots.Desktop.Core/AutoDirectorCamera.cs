namespace Darwinbots.Desktop.Core;

public sealed record DirectorTarget(
    float WorldX,
    float WorldY,
    double TargetZoom,
    string Headline,
    double Score);

/// <summary>
/// Spectator Auto-Director camera brain that identifies high-action pond hotspots
/// (viral outbreaks, shot clusters, multibot tie grappling) and smoothly frames them.
/// </summary>
public sealed class AutoDirectorCamera
{
    private const ulong MinimumDwellTicks = 30;
    private const double SwitchMargin = 1.35;

    private DirectorTarget? _current;
    private ulong _lockedAtTick;

    public DirectorTarget? CurrentTarget => _current;

    public void Reset()
    {
        _current = null;
        _lockedAtTick = 0;
    }

    public DirectorTarget? Update(EngineSnapshot snapshot)
    {
        var candidate = FindBestHotspot(snapshot);
        if (candidate is null)
        {
            return _current;
        }

        if (_current is null)
        {
            _current = candidate;
            _lockedAtTick = snapshot.Tick;
            return _current;
        }

        var dwellElapsed = snapshot.Tick >= _lockedAtTick
            ? snapshot.Tick - _lockedAtTick
            : MinimumDwellTicks;

        // Smoothly follow an active hotspot near the current focus, or switch to a much hotter event after dwell.
        var dx = candidate.WorldX - _current.WorldX;
        var dy = candidate.WorldY - _current.WorldY;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var worldDiag = Math.Sqrt(
            snapshot.WorldSize[0] * (double)snapshot.WorldSize[0]
            + snapshot.WorldSize[1] * (double)snapshot.WorldSize[1]);

        if (distance < worldDiag * 0.14)
        {
            // Gently pan along with the same skirmish.
            _current = candidate with
            {
                WorldX = _current.WorldX + (candidate.WorldX - _current.WorldX) * 0.25f,
                WorldY = _current.WorldY + (candidate.WorldY - _current.WorldY) * 0.25f,
                TargetZoom = _current.TargetZoom + (candidate.TargetZoom - _current.TargetZoom) * 0.15,
            };
            return _current;
        }

        if (dwellElapsed >= MinimumDwellTicks && candidate.Score >= _current.Score * SwitchMargin)
        {
            _current = candidate;
            _lockedAtTick = snapshot.Tick;
            return _current;
        }

        // Decay current score slightly over time so the camera eventually rotates when action cools down.
        _current = _current with { Score = _current.Score * 0.96 };
        return _current;
    }

    public static DirectorTarget? FindBestHotspot(EngineSnapshot snapshot)
    {
        if (snapshot.Organisms.Count == 0) return null;

        var cellSize = Math.Max(300f, Math.Min(snapshot.WorldSize[0], snapshot.WorldSize[1]) / 10f);
        var buckets = new Dictionary<(int X, int Y), BucketStats>();

        BucketStats GetBucket(float x, float y)
        {
            var key = ((int)MathF.Floor(x / cellSize), (int)MathF.Floor(y / cellSize));
            if (!buckets.TryGetValue(key, out var b))
            {
                b = new BucketStats();
                buckets[key] = b;
            }
            return b;
        }

        // 1. Score shots & viral outbreaks
        foreach (var shot in snapshot.Shots)
        {
            if (!shot.Alive && !shot.ImpactFlash) continue;
            var x = shot.End[0];
            var y = shot.End[1];
            var bucket = GetBucket(x, y);
            if (shot.Kind == -7)
            {
                bucket.Add(x, y, 8.0);
                bucket.VirusSignals++;
            }
            else if (shot.Kind is -1 or -6 or -3 or -5)
            {
                bucket.Add(x, y, shot.ImpactFlash ? 4.5 : 3.0);
                bucket.CombatShots++;
            }
        }

        // 2. Score multibot tie-grappling
        if (snapshot.Ties.Count > 0)
        {
            var lookup = new Dictionary<OrganismKey, OrganismSnapshot>(snapshot.Organisms.Count);
            foreach (var org in snapshot.Organisms)
            {
                if (org.Exists && !org.IsHidden)
                    lookup[new OrganismKey(org.Slot, org.Generation)] = org;
            }
            foreach (var tie in snapshot.Ties)
            {
                if (!lookup.TryGetValue(tie.First, out var a) || !lookup.TryGetValue(tie.Second, out var b))
                    continue;
                var mx = (a.Position[0] + b.Position[0]) * 0.5f;
                var my = (a.Position[1] + b.Position[1]) * 0.5f;
                var bucket = GetBucket(mx, my);
                bucket.Add(mx, my, 4.0);
                bucket.Ties++;
            }
        }

        // 3. Score infected bots & dense living activity as fallback
        foreach (var org in snapshot.Organisms)
        {
            if (!org.Exists || org.IsHidden || org.IsCorpse) continue;
            var x = org.Position[0];
            var y = org.Position[1];
            var bucket = GetBucket(x, y);
            if (org.VirusTimer > 0)
            {
                bucket.Add(x, y, 6.0);
                bucket.VirusSignals++;
            }
            else if (!org.Vegetable)
            {
                bucket.Add(x, y, 0.75);
                bucket.Animals++;
            }
            else
            {
                bucket.Add(x, y, 0.15);
            }
        }

        BucketStats? best = null;
        foreach (var candidate in buckets.Values)
        {
            if (best is null || candidate.Score > best.Score)
                best = candidate;
        }

        if (best is null || best.WeightSum <= 0) return null;

        var cx = (float)(best.WeightedX / best.WeightSum);
        var cy = (float)(best.WeightedY / best.WeightSum);

        string headline;
        double zoom;
        if (best.VirusSignals > 0)
        {
            headline = $"AUTO-DIRECTOR · Viral Outbreak ({best.VirusSignals} active)";
            zoom = 2.8;
        }
        else if (best.CombatShots >= 3)
        {
            headline = $"AUTO-DIRECTOR · Combat Hotspot ({best.CombatShots} shots)";
            zoom = 2.6;
        }
        else if (best.Ties >= 2)
        {
            headline = $"AUTO-DIRECTOR · Multibot Grapple ({best.Ties} ties)";
            zoom = 2.5;
        }
        else
        {
            headline = $"AUTO-DIRECTOR · Colony Activity ({best.Animals} motile)";
            zoom = 1.9;
        }

        return new DirectorTarget(cx, cy, zoom, headline, best.Score);
    }

    private sealed class BucketStats
    {
        public double Score;
        public double WeightedX;
        public double WeightedY;
        public double WeightSum;
        public int CombatShots;
        public int VirusSignals;
        public int Ties;
        public int Animals;

        public void Add(float x, float y, double weight)
        {
            Score += weight;
            WeightedX += x * weight;
            WeightedY += y * weight;
            WeightSum += weight;
        }
    }
}
