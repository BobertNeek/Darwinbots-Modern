using System.Collections.Concurrent;

namespace Darwinbots.Desktop.Services;

public enum BioLabSfxKind
{
    EnergyShot,
    BodyShot,
    VenomShot,
    VirusShot,
    Impact,
    Birth,
    Death,
    TieCreated,
    Mutation,
    NutrientDrop,
    BarrierPlaced,
    BiomePlaced,
    CellSelect,
    TransportPlay,
    TransportPause,
}

/// <summary>
/// Polyphonic procedural sound effects engine for wet-lab microscopy mechanics.
/// Synthesizes gentle, organic aquatic pops, chitin snaps, pizzicato tie plucks,
/// crystalline mutation chimes, and glass-dish tool cues with density throttling.
/// </summary>
public sealed class BioLabSoundEffects
{
    public const int SampleRate = MoodyClassicalComposer.SampleRate;

    private readonly record struct TriggerRequest(BioLabSfxKind Kind, float Pan, float Volume);

    private sealed class SfxVoice
    {
        public bool Active;
        public BioLabSfxKind Kind;
        public double Phase, Phase2;
        public double FreqStart, FreqEnd;
        public double NoiseLp;
        public int SampleIndex, DurationSamples, DelaySamples;
        public double Volume, PanL, PanR;
        public double PitchJitter;
    }

    private readonly SfxVoice[] _voices = Enumerable.Range(0, 28).Select(_ => new SfxVoice()).ToArray();
    private readonly ConcurrentQueue<TriggerRequest> _pending = new();
    private readonly long[] _lastTriggerMs = new long[Enum.GetValues<BioLabSfxKind>().Length];
    private uint _rng = 0xB101_AB5Fu;

    public void Trigger(BioLabSfxKind kind, float pan = 0f, float volume = 1f)
    {
        var idx = (int)kind;
        var nowMs = Environment.TickCount64;
        var cooldownMs = kind switch
        {
            BioLabSfxKind.EnergyShot => 85,
            BioLabSfxKind.BodyShot => 95,
            BioLabSfxKind.VenomShot => 110,
            BioLabSfxKind.VirusShot => 180,
            BioLabSfxKind.Impact => 75,
            BioLabSfxKind.Birth => 130,
            BioLabSfxKind.Death => 120,
            BioLabSfxKind.TieCreated => 140,
            BioLabSfxKind.Mutation => 160,
            _ => 35,
        };
        var prev = Volatile.Read(ref _lastTriggerMs[idx]);
        if (nowMs - prev < cooldownMs) return;
        Volatile.Write(ref _lastTriggerMs[idx], nowMs);

        if (_pending.Count < 48)
            _pending.Enqueue(new TriggerRequest(kind, Math.Clamp(pan, -0.85f, 0.85f), Math.Clamp(volume, 0.1f, 1.4f)));
    }

    public void MixIntoStereo(Span<float> interleavedStereo, float masterGain)
    {
        while (_pending.TryDequeue(out var req))
            Spawn(req);

        if (masterGain <= 0.0005f) return;

        var frames = interleavedStereo.Length / 2;
        for (var f = 0; f < frames; f++)
        {
            double sumL = 0, sumR = 0;
            for (var i = 0; i < _voices.Length; i++)
            {
                var v = _voices[i];
                if (!v.Active) continue;

                if (v.DelaySamples > 0)
                {
                    v.DelaySamples--;
                    continue;
                }

                var t = v.SampleIndex / (double)v.DurationSamples;
                if (t >= 1.0)
                {
                    v.Active = false;
                    continue;
                }
                v.SampleIndex++;

                var sample = RenderVoiceSample(v, t) * v.Volume * masterGain;
                sumL += sample * v.PanL;
                sumR += sample * v.PanR;
            }

            if (sumL != 0 || sumR != 0)
            {
                interleavedStereo[f * 2] = SoftClip(interleavedStereo[f * 2] + (float)sumL);
                interleavedStereo[f * 2 + 1] = SoftClip(interleavedStereo[f * 2 + 1] + (float)sumR);
            }
        }
    }

    private double RenderVoiceSample(SfxVoice v, double t)
    {
        // Smooth exponential frequency glide
        var freq = v.FreqStart + (v.FreqEnd - v.FreqStart) * Math.Pow(t, 0.65);
        v.Phase += Math.Tau * freq / SampleRate;

        switch (v.Kind)
        {
            case BioLabSfxKind.EnergyShot:
            {
                // Soft liquid bubble chirp
                var env = Math.Sin(Math.Min(1.0, t * 8.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 2.2);
                return (Math.Sin(v.Phase) * 0.8 + Math.Sin(v.Phase * 2.0) * 0.2) * env * 0.22;
            }
            case BioLabSfxKind.BodyShot:
            {
                // Crisp organic chitin click + short body thump
                var env = Math.Pow(1.0 - t, 3.8);
                var noise = NextSigned() * 0.35;
                v.NoiseLp += (noise - v.NoiseLp) * 0.28;
                return (Math.Sin(v.Phase) * 0.65 + v.NoiseLp) * env * 0.28;
            }
            case BioLabSfxKind.VenomShot:
            {
                // Delicate aqueous dart hiss + downward harmonic zip
                var env = Math.Sin(Math.Min(1.0, t * 7.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 2.4);
                var n = NextSigned();
                v.NoiseLp += (n - v.NoiseLp) * 0.36;
                var hp = n - v.NoiseLp;
                return (hp * 0.38 + Math.Sin(v.Phase) * 0.48) * env * 0.22;
            }
            case BioLabSfxKind.VirusShot:
            {
                // Eerie glassy harmonic shimmer (minor ninth beating)
                v.Phase2 += Math.Tau * (freq * 1.498) / SampleRate;
                var env = Math.Sin(Math.Min(1.0, t * 5.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 1.8);
                return (Math.Sin(v.Phase) * 0.6 + Math.Sin(v.Phase2) * 0.4) * env * 0.20;
            }
            case BioLabSfxKind.Impact:
            {
                // Warm muted water-drop thump
                var env = Math.Pow(1.0 - t, 3.2);
                return Math.Sin(v.Phase) * env * 0.24;
            }
            case BioLabSfxKind.Birth:
            {
                // Pearly warm harmonic bubble chime
                v.Phase2 += Math.Tau * (freq * 2.0) / SampleRate;
                var env = Math.Sin(Math.Min(1.0, t * 10.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 2.0);
                return (Math.Sin(v.Phase) * 0.78 + Math.Sin(v.Phase2) * 0.22) * env * 0.24;
            }
            case BioLabSfxKind.Death:
            {
                // Soft downward bubble release sigh
                var env = Math.Sin(Math.Min(1.0, t * 6.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 2.1);
                var n = NextSigned() * 0.14;
                v.NoiseLp += (n - v.NoiseLp) * 0.08;
                return (Math.Sin(v.Phase) * 0.7 + v.NoiseLp) * env * 0.24;
            }
            case BioLabSfxKind.TieCreated:
            {
                // Warm cello pizzicato string pluck
                var env = Math.Pow(1.0 - t, 2.8);
                var raw = Math.Sin(v.Phase) * 0.64 + Math.Sin(v.Phase * 2.0) * 0.25 + Math.Sin(v.Phase * 3.0) * 0.11;
                v.NoiseLp += (raw - v.NoiseLp) * 0.22;
                return v.NoiseLp * env * 0.30;
            }
            case BioLabSfxKind.Mutation:
            {
                // Crystalline glass bio-sparkle
                v.Phase2 += Math.Tau * (freq * 2.005) / SampleRate;
                var env = Math.Sin(Math.Min(1.0, t * 12.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 1.9);
                return (Math.Sin(v.Phase) * 0.65 + Math.Sin(v.Phase2) * 0.35) * env * 0.22;
            }
            case BioLabSfxKind.NutrientDrop:
            {
                // Clean resonant water droplet plop
                var env = Math.Sin(Math.Min(1.0, t * 14.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 2.6);
                return Math.Sin(v.Phase) * env * 0.28;
            }
            case BioLabSfxKind.BarrierPlaced:
            {
                // Solid frosted-glass lab plate clink-thud
                v.Phase2 += Math.Tau * (freq * 2.75) / SampleRate;
                var env = Math.Pow(1.0 - t, 3.0);
                return (Math.Sin(v.Phase) * 0.65 + Math.Sin(v.Phase2) * 0.35 * Math.Pow(1.0 - t, 4.0)) * env * 0.30;
            }
            case BioLabSfxKind.BiomePlaced:
            {
                // Atmospheric glass-bowl harmonic swell
                v.Phase2 += Math.Tau * (freq * 1.5) / SampleRate;
                var env = Math.Sin(t * Math.PI) * Math.Pow(1.0 - t, 0.7);
                return (Math.Sin(v.Phase) * 0.65 + Math.Sin(v.Phase2) * 0.35) * env * 0.24;
            }
            case BioLabSfxKind.CellSelect:
            {
                // Ultra-delicate microscope glass click
                var env = Math.Pow(1.0 - t, 4.5);
                return Math.Sin(v.Phase) * env * 0.20;
            }
            case BioLabSfxKind.TransportPlay:
            case BioLabSfxKind.TransportPause:
            {
                var env = Math.Sin(Math.Min(1.0, t * 10.0) * Math.PI * 0.5) * Math.Pow(1.0 - t, 2.2);
                return (Math.Sin(v.Phase) * 0.8 + Math.Sin(v.Phase * 2.0) * 0.2) * env * 0.20;
            }
            default:
                return 0;
        }
    }

    private void Spawn(TriggerRequest req)
    {
        var jitter = 0.94 + NextUnit() * 0.12;
        switch (req.Kind)
        {
            case BioLabSfxKind.EnergyShot:
                Allocate(req.Kind, 380 * jitter, 640 * jitter, 0.085, req.Pan, req.Volume * 0.65);
                break;
            case BioLabSfxKind.BodyShot:
                Allocate(req.Kind, 240 * jitter, 115 * jitter, 0.075, req.Pan, req.Volume * 0.72);
                break;
            case BioLabSfxKind.VenomShot:
                Allocate(req.Kind, 960 * jitter, 460 * jitter, 0.11, req.Pan, req.Volume * 0.68);
                break;
            case BioLabSfxKind.VirusShot:
                Allocate(req.Kind, 740 * jitter, 820 * jitter, 0.26, req.Pan, req.Volume * 0.72);
                break;
            case BioLabSfxKind.Impact:
                Allocate(req.Kind, 210 * jitter, 95 * jitter, 0.09, req.Pan, req.Volume * 0.65);
                break;
            case BioLabSfxKind.Birth:
                // Two-note ascending pearly chime (D5 -> A5)
                Allocate(req.Kind, 587.33 * jitter, 600 * jitter, 0.24, req.Pan - 0.08f, req.Volume * 0.72, delaySec: 0);
                Allocate(req.Kind, 880.00 * jitter, 895 * jitter, 0.30, req.Pan + 0.08f, req.Volume * 0.62, delaySec: 0.065);
                break;
            case BioLabSfxKind.Death:
                Allocate(req.Kind, 310 * jitter, 125 * jitter, 0.22, req.Pan, req.Volume * 0.68);
                break;
            case BioLabSfxKind.TieCreated:
                Allocate(req.Kind, 293.66 * jitter, 289 * jitter, 0.22, req.Pan, req.Volume * 0.76);
                break;
            case BioLabSfxKind.Mutation:
                // Three-note crystalline D-minor9 upward sparkle
                Allocate(req.Kind, 587.33, 592, 0.28, req.Pan - 0.16f, req.Volume * 0.65, 0.00);
                Allocate(req.Kind, 698.46, 704, 0.30, req.Pan, req.Volume * 0.65, 0.055);
                Allocate(req.Kind, 987.77, 995, 0.38, req.Pan + 0.16f, req.Volume * 0.60, 0.115);
                break;
            case BioLabSfxKind.NutrientDrop:
                // Three organic water droplets
                Allocate(req.Kind, 420 * jitter, 760 * jitter, 0.085, req.Pan - 0.14f, req.Volume * 0.75, 0.00);
                Allocate(req.Kind, 500 * jitter, 890 * jitter, 0.085, req.Pan, req.Volume * 0.72, 0.055);
                Allocate(req.Kind, 610 * jitter, 1020 * jitter, 0.09, req.Pan + 0.14f, req.Volume * 0.68, 0.11);
                break;
            case BioLabSfxKind.BarrierPlaced:
                Allocate(req.Kind, 185 * jitter, 130 * jitter, 0.16, req.Pan, req.Volume * 0.85);
                break;
            case BioLabSfxKind.BiomePlaced:
                Allocate(req.Kind, 293.66 * jitter, 310 * jitter, 0.55, req.Pan, req.Volume * 0.78);
                break;
            case BioLabSfxKind.CellSelect:
                Allocate(req.Kind, 720 * jitter, 980 * jitter, 0.045, req.Pan, req.Volume * 0.55);
                break;
            case BioLabSfxKind.TransportPlay:
                Allocate(req.Kind, 440, 445, 0.18, -0.1f, req.Volume * 0.55, 0.00);
                Allocate(req.Kind, 587.33, 592, 0.24, 0.1f, req.Volume * 0.55, 0.06);
                break;
            case BioLabSfxKind.TransportPause:
                Allocate(req.Kind, 587.33, 580, 0.16, 0.1f, req.Volume * 0.50, 0.00);
                Allocate(req.Kind, 440, 434, 0.22, -0.1f, req.Volume * 0.50, 0.06);
                break;
        }
    }

    private void Allocate(
        BioLabSfxKind kind,
        double freqStart,
        double freqEnd,
        double durationSec,
        double pan,
        double volume,
        double delaySec = 0)
    {
        SfxVoice? slot = null;
        var oldestProgress = -1.0;
        for (var i = 0; i < _voices.Length; i++)
        {
            if (!_voices[i].Active) { slot = _voices[i]; break; }
            var prog = _voices[i].SampleIndex / (double)Math.Max(1, _voices[i].DurationSamples);
            if (prog > oldestProgress) { oldestProgress = prog; slot = _voices[i]; }
        }
        if (slot is null) return;

        var clampedPan = Math.Clamp(pan, -0.85, 0.85);
        slot.Active = true;
        slot.Kind = kind;
        slot.Phase = 0;
        slot.Phase2 = 0;
        slot.FreqStart = freqStart;
        slot.FreqEnd = freqEnd;
        slot.NoiseLp = 0;
        slot.SampleIndex = 0;
        slot.DurationSamples = Math.Max(64, (int)(durationSec * SampleRate));
        slot.DelaySamples = Math.Max(0, (int)(delaySec * SampleRate));
        slot.Volume = volume;
        slot.PanL = Math.Sqrt(0.5 * (1.0 - clampedPan));
        slot.PanR = Math.Sqrt(0.5 * (1.0 + clampedPan));
        slot.PitchJitter = 1.0;
    }

    private double NextUnit()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng & 0x00FF_FFFFu) / (double)0x0100_0000u;
    }

    private double NextSigned() => NextUnit() * 2.0 - 1.0;

    private static float SoftClip(float x) => x / (1f + MathF.Abs(x) * 0.35f);
}
