namespace Darwinbots.Desktop.Services;

/// <summary>
/// Real-time procedural moody classical chamber score synthesizer (44.1 kHz stereo).
/// Combines a warm felt upright piano, expressive bowed cello, muted string ensemble,
/// and a stereo Schroeder concert-hall reverb across four evolving minor-key movements
/// inspired by Satie, Chopin, and Arvo Pärt.
/// </summary>
public sealed class MoodyClassicalComposer
{
    public const int SampleRate = 44_100;

    private readonly struct MovementDef(
        string title,
        double bpm,
        int[][] chords,          // Each chord is [bassMidi, lowMid, mid, upper]
        int[] melodyPool,        // Expressive upper-register melodic pitches
        int[][] arpeggioPattern, // Step offsets into the active chord
        int barsPerChord)
    {
        public string Title { get; } = title;
        public double Bpm { get; } = bpm;
        public int[][] Chords { get; } = chords;
        public int[] MelodyPool { get; } = melodyPool;
        public int[][] ArpeggioPattern { get; } = arpeggioPattern;
        public int BarsPerChord { get; } = barsPerChord;
    }

    private sealed class PianoVoice
    {
        public bool Active;
        public double Phase1, Phase2, Phase3, Phase4;
        public double Inc1, Inc2, Inc3, Inc4;
        public double Env, DecayRate, Attack;
        public double Velocity;
        public double PanL, PanR;
        public double LpState;
        public double Brightness;
        public int AgeSamples;
    }

    private sealed class CelloVoice
    {
        public bool Active;
        public double TargetFreq, CurrentFreq;
        public double Phase, SubPhase;
        public double VibPhase;
        public double Env, TargetEnv;
        public double Lp1, Lp2;
        public int HoldSamples, AgeSamples;
        public double PanL, PanR;
    }

    private sealed class StringPadVoice
    {
        public bool Active;
        public double PhaseA, PhaseB;
        public double IncA, IncB;
        public double Env, TargetEnv;
        public double LpState;
        public double PanL, PanR;
    }

    private sealed class CombFilter
    {
        private readonly float[] _buf;
        private int _idx;
        private float _lp;
        private readonly float _feedback;
        private readonly float _damp;

        public CombFilter(int delaySamples, float feedback, float damp)
        {
            _buf = new float[delaySamples];
            _feedback = feedback;
            _damp = damp;
        }

        public float Process(float input)
        {
            var outVal = _buf[_idx];
            _lp = outVal * (1f - _damp) + _lp * _damp;
            _buf[_idx] = input + _lp * _feedback;
            if (++_idx >= _buf.Length) _idx = 0;
            return outVal;
        }
    }

    private sealed class AllPassFilter
    {
        private readonly float[] _buf;
        private int _idx;
        private readonly float _gain;

        public AllPassFilter(int delaySamples, float gain = 0.5f)
        {
            _buf = new float[delaySamples];
            _gain = gain;
        }

        public float Process(float input)
        {
            var bufOut = _buf[_idx];
            var outVal = -input + bufOut;
            _buf[_idx] = input + bufOut * _gain;
            if (++_idx >= _buf.Length) _idx = 0;
            return outVal;
        }
    }

    // Four brooding, intimate minor-key chamber movements
    private static readonly MovementDef[] Movements =
    [
        new(
            "Nocturne in D Minor",
            60.0,
            [
                [38, 50, 57, 64, 65], // Dm9
                [34, 46, 53, 57, 62], // Bbmaj7
                [43, 50, 55, 58, 65], // Gm7
                [45, 52, 57, 61, 64], // A7
                [38, 50, 57, 62, 65], // Dm
                [36, 48, 55, 62, 64], // Csus2
                [34, 46, 53, 60, 62], // Bbadd9
                [45, 52, 57, 62, 64], // Asus4
            ],
            [69, 70, 72, 74, 76, 77, 81, 65, 67, 64], // D minor lyrical upper register
            [[1, 2, 3, 4, 3, 2], [1, 3, 2, 4, 2, 3]],
            1),
        new(
            "Microscope Elegy (G Minor)",
            56.0,
            [
                [43, 50, 55, 58, 69], // Gm9
                [39, 46, 55, 58, 62], // Ebmaj7
                [36, 48, 55, 58, 63], // Cm7
                [38, 50, 57, 60, 66], // D7
                [43, 50, 58, 62, 67], // Gm
                [41, 48, 53, 57, 65], // F6
                [39, 46, 55, 62, 63], // Ebmaj7
                [38, 50, 55, 57, 62], // Dsus4
            ],
            [74, 75, 77, 79, 81, 82, 70, 72, 69, 67],
            [[1, 2, 4, 3, 2, 3], [1, 2, 3, 4, 2, 1]],
            1),
        new(
            "Still Water (A Minor)",
            58.0,
            [
                [45, 52, 57, 60, 71], // Am9
                [41, 48, 53, 57, 64], // Fmaj7
                [38, 50, 57, 60, 64], // Dm9
                [40, 47, 52, 57, 59], // Esus4
                [45, 52, 60, 64, 67], // Am7
                [43, 50, 55, 59, 64], // G6
                [41, 48, 57, 60, 64], // Fmaj7
                [40, 47, 52, 56, 62], // E7
            ],
            [76, 77, 79, 81, 83, 84, 72, 74, 71, 69],
            [[1, 3, 4, 2, 3, 4], [1, 2, 4, 3, 4, 2]],
            1),
        new(
            "Petri Glass Reverie (C Minor)",
            54.0,
            [
                [36, 48, 55, 58, 62], // Cm9
                [32, 44, 51, 55, 60], // Abmaj7
                [41, 48, 53, 56, 63], // Fm7
                [43, 50, 55, 59, 62], // G7
                [36, 48, 55, 60, 63], // Cm
                [34, 46, 53, 60, 62], // Bbadd9
                [32, 44, 51, 58, 60], // Abadd9
                [43, 50, 55, 60, 62], // Gsus4
            ],
            [72, 74, 75, 77, 79, 80, 67, 68, 70, 63],
            [[1, 2, 3, 4, 3, 1], [1, 4, 3, 2, 3, 4]],
            1),
    ];

    private readonly PianoVoice[] _piano = Enumerable.Range(0, 18).Select(_ => new PianoVoice()).ToArray();
    private readonly CelloVoice _cello = new();
    private readonly StringPadVoice[] _strings = Enumerable.Range(0, 5).Select(_ => new StringPadVoice()).ToArray();

    // Stereo Schroeder concert-hall reverb (prime delay lengths, asymmetric L/R for width)
    private readonly CombFilter[] _combsL =
    [
        new(1557, 0.83f, 0.34f),
        new(1617, 0.81f, 0.36f),
        new(1491, 0.84f, 0.32f),
        new(1422, 0.82f, 0.38f),
    ];
    private readonly CombFilter[] _combsR =
    [
        new(1583, 0.83f, 0.34f),
        new(1641, 0.81f, 0.36f),
        new(1515, 0.84f, 0.32f),
        new(1447, 0.82f, 0.38f),
    ];
    private readonly AllPassFilter[] _allPassL = [new(556, 0.5f), new(441, 0.5f)];
    private readonly AllPassFilter[] _allPassR = [new(579, 0.5f), new(463, 0.5f)];

    private int _movementIdx;
    private int _chordIdx;
    private int _stepInBar;
    private int _phraseCount;
    private double _samplesUntilNextStep = 1200; // Soft immediate entry
    private uint _rng = 0x5EED_C1A5u;
    private float _intensity = 0.35f; // Gently tracks pond activity (0.15 quiet .. 0.85 bustling)
    private int _lastMelodyMidi = 74;

    public static IReadOnlyList<string> MovementTitles { get; } = Movements.Select(m => m.Title).ToArray();

    public string CurrentMovementTitle => Movements[_movementIdx].Title;

    public int CurrentMovementIndex => _movementIdx;

    public void SelectMovement(int index)
    {
        if (index < 0 || index >= Movements.Length) return;
        _movementIdx = index;
        _chordIdx = 0;
        _stepInBar = 0;
        _samplesUntilNextStep = 600;
    }

    public void SetPondIntensity(float intensity) =>
        _intensity = Math.Clamp(intensity, 0.12f, 0.90f);

    public void RenderStereo(Span<float> interleavedStereo, float masterGain)
    {
        if (masterGain <= 0.0005f)
        {
            interleavedStereo.Clear();
            return;
        }

        var frames = interleavedStereo.Length / 2;
        for (var f = 0; f < frames; f++)
        {
            if (_samplesUntilNextStep <= 0)
            {
                AdvanceScoreStep();
            }
            _samplesUntilNextStep -= 1.0;

            double dryL = 0, dryR = 0;
            double sendL = 0, sendR = 0;

            // 1. Felt Chamber Piano voices
            for (var i = 0; i < _piano.Length; i++)
            {
                var v = _piano[i];
                if (!v.Active) continue;

                v.AgeSamples++;
                if (v.Attack < 1.0) v.Attack = Math.Min(1.0, v.Attack + 0.0065); // Soft felt hammer attack (~3.5ms)
                v.Env *= v.DecayRate;
                if (v.Env < 0.00025)
                {
                    v.Active = false;
                    continue;
                }

                v.Phase1 += v.Inc1;
                v.Phase2 += v.Inc2;
                v.Phase3 += v.Inc3;
                v.Phase4 += v.Inc4;

                // Warm decaying harmonic content (upper partials fade faster than fundamental, like real strings)
                var upperFade = Math.Exp(-v.AgeSamples / (SampleRate * 0.65));
                var raw = Math.Sin(v.Phase1) * 0.68
                    + Math.Sin(v.Phase2) * (0.22 * (0.45 + 0.55 * upperFade))
                    + Math.Sin(v.Phase3) * (0.08 * upperFade)
                    + Math.Sin(v.Phase4) * (0.03 * upperFade * upperFade);

                // Warm felt low-pass filter
                v.LpState += (raw - v.LpState) * v.Brightness;
                var sample = v.LpState * v.Attack * v.Env * v.Velocity * 0.24;

                dryL += sample * v.PanL;
                dryR += sample * v.PanR;
                sendL += sample * v.PanL * 0.62;
                sendR += sample * v.PanR * 0.62;
            }

            // 2. Expressive Bowed Cello voice
            if (_cello.Active)
            {
                _cello.AgeSamples++;
                if (_cello.AgeSamples > _cello.HoldSamples)
                    _cello.TargetEnv = 0.0;

                // Smooth portamento & slow bow envelope
                _cello.CurrentFreq += (_cello.TargetFreq - _cello.CurrentFreq) * 0.0018;
                var envRate = _cello.TargetEnv > _cello.Env ? 0.00014 : 0.00011;
                _cello.Env += (_cello.TargetEnv - _cello.Env) * envRate;
                if (_cello.Env < 0.0002 && _cello.TargetEnv <= 0.0)
                {
                    _cello.Active = false;
                }
                else
                {
                    // Gentle expressive vibrato blooming after 0.45s
                    _cello.VibPhase += Math.Tau * 4.7 / SampleRate;
                    var vibDepth = Math.Clamp((_cello.AgeSamples - SampleRate * 0.40) / (SampleRate * 0.9), 0.0, 1.0) * 0.0045;
                    var freq = _cello.CurrentFreq * (1.0 + Math.Sin(_cello.VibPhase) * vibDepth);
                    var inc = Math.Tau * freq / SampleRate;
                    _cello.Phase += inc;
                    _cello.SubPhase += inc * 2.0;

                    // Rich bowed-string harmonic blend (warm wood body resonance)
                    var bow = Math.Sin(_cello.Phase) * 0.52
                        + Math.Sin(_cello.Phase * 2.0) * 0.28
                        + Math.Sin(_cello.Phase * 3.0) * 0.14
                        + Math.Sin(_cello.Phase * 4.0) * 0.06
                        + Math.Sin(_cello.Phase * 5.0) * 0.025;

                    // Two-pole warm cello body low-pass
                    _cello.Lp1 += (bow - _cello.Lp1) * 0.11;
                    _cello.Lp2 += (_cello.Lp1 - _cello.Lp2) * 0.11;
                    var sample = _cello.Lp2 * _cello.Env * 0.28;

                    dryL += sample * _cello.PanL;
                    dryR += sample * _cello.PanR;
                    sendL += sample * _cello.PanL * 0.72;
                    sendR += sample * _cello.PanR * 0.72;
                }
            }

            // 3. Muted Chamber Strings Pad (subtle harmonic haze that swells with pond life)
            var stringScale = 0.065 + _intensity * 0.075;
            for (var i = 0; i < _strings.Length; i++)
            {
                var s = _strings[i];
                if (!s.Active && s.Env < 0.0002) continue;
                s.Env += (s.TargetEnv - s.Env) * 0.000055;
                if (s.Env < 0.0002 && s.TargetEnv <= 0)
                {
                    s.Active = false;
                    continue;
                }
                s.PhaseA += s.IncA;
                s.PhaseB += s.IncB;
                var raw = (Math.Sin(s.PhaseA) + Math.Sin(s.PhaseA * 2.0) * 0.28
                         + Math.Sin(s.PhaseB) + Math.Sin(s.PhaseB * 2.0) * 0.28) * 0.42;
                s.LpState += (raw - s.LpState) * 0.07;
                var sample = s.LpState * s.Env * stringScale;
                dryL += sample * s.PanL * 0.45;
                dryR += sample * s.PanR * 0.45;
                sendL += sample * s.PanL * 0.85;
                sendR += sample * s.PanR * 0.85;
            }

            // 4. Stereo Schroeder Concert-Hall Reverb
            var inL = (float)(sendL + sendR * 0.25);
            var inR = (float)(sendR + sendL * 0.25);
            float revL = 0f, revR = 0f;
            for (var c = 0; c < _combsL.Length; c++)
            {
                revL += _combsL[c].Process(inL);
                revR += _combsR[c].Process(inR);
            }
            revL *= 0.25f;
            revR *= 0.25f;
            for (var a = 0; a < _allPassL.Length; a++)
            {
                revL = _allPassL[a].Process(revL);
                revR = _allPassR[a].Process(revR);
            }

            var outL = (float)(dryL * 0.72 + revL * 0.52) * masterGain;
            var outR = (float)(dryR * 0.72 + revR * 0.52) * masterGain;
            interleavedStereo[f * 2] = SoftClip(outL);
            interleavedStereo[f * 2 + 1] = SoftClip(outR);
        }
    }

    private void AdvanceScoreStep()
    {
        var mov = Movements[_movementIdx];
        var chord = mov.Chords[_chordIdx];
        var pattern = mov.ArpeggioPattern[_phraseCount % mov.ArpeggioPattern.Length];

        // 6/8 waltz-nocturne eighth-note feel with expressive human rubato (±6%)
        var eighthSamples = (60.0 / mov.Bpm) * 0.5 * SampleRate;
        var rubato = 0.94 + NextUnit() * 0.12 + (_stepInBar == 5 ? 0.08 : 0.0);
        _samplesUntilNextStep = eighthSamples * rubato;

        // Beat 0 of bar: deep piano bass + bowed cello + gently shifting string pad
        if (_stepInBar == 0)
        {
            TriggerPiano(chord[0], velocity: 0.62 + NextUnit() * 0.12, decaySeconds: 5.2);
            TriggerCello(chord[0], holdBeats: 5.4, gain: 0.68 + _intensity * 0.22);
            UpdateStringPad(chord);
        }

        // Flowing Satie/Chopin chamber piano arpeggio
        var noteSlot = pattern[_stepInBar % pattern.Length];
        if (noteSlot < chord.Length)
        {
            var vel = _stepInBar == 0 ? 0.52 : (0.34 + NextUnit() * 0.16);
            TriggerPiano(chord[noteSlot], vel, decaySeconds: 3.6);
        }

        // Sparse, haunting upper-register lyrical piano melody on phrasing beats (0, 2, 3, or 4)
        var melodyChance = _stepInBar switch
        {
            0 => 0.68,
            3 => 0.54,
            2 or 4 => 0.28,
            _ => 0.08,
        };
        if (NextUnit() < melodyChance)
        {
            var target = PickStepwiseMelodyNote(mov.MelodyPool, chord);
            _lastMelodyMidi = target;
            TriggerPiano(target, velocity: 0.44 + NextUnit() * 0.20, decaySeconds: 4.5);

            // Occasional Arvo Pärt tintinnabuli octave whisper
            if (NextUnit() < 0.20 && target + 12 <= 93)
                TriggerPiano(target + 12, velocity: 0.16 + NextUnit() * 0.08, decaySeconds: 4.8);
        }

        // Expressive cello counter-note on beat 3 (sighing fifth or minor third)
        if (_stepInBar == 3 && NextUnit() < 0.45)
        {
            var counterMidi = NextUnit() < 0.55 ? chord[1] : chord[2];
            TriggerCello(counterMidi, holdBeats: 2.8, gain: 0.56 + _intensity * 0.18);
        }

        _stepInBar++;
        if (_stepInBar >= 6)
        {
            _stepInBar = 0;
            _chordIdx++;
            if (_chordIdx >= mov.Chords.Length)
            {
                _chordIdx = 0;
                _phraseCount++;
                // After 2 full 8-bar phrases (~55-65s), transition gracefully into the next moody movement
                if (_phraseCount % 2 == 0)
                {
                    _movementIdx = (_movementIdx + 1) % Movements.Length;
                }
            }
        }
    }

    private int PickStepwiseMelodyNote(int[] pool, int[] chord)
    {
        // Favor smooth classical stepwise motion (1-4 semitones from last melody note) or chord tones
        var best = pool[(int)(NextUnit() * pool.Length) % pool.Length];
        var bestScore = double.MaxValue;
        for (var tries = 0; tries < 5; tries++)
        {
            var cand = pool[(int)(NextUnit() * pool.Length) % pool.Length];
            var dist = Math.Abs(cand - _lastMelodyMidi);
            var isChordTone = chord.Any(c => (c % 12) == (cand % 12));
            var score = (dist == 0 ? 5.5 : dist) - (isChordTone ? 2.2 : 0.0) + NextUnit() * 2.5;
            if (score < bestScore)
            {
                bestScore = score;
                best = cand;
            }
        }
        return best;
    }

    private void TriggerPiano(int midi, double velocity, double decaySeconds)
    {
        PianoVoice? slot = null;
        var quietest = double.MaxValue;
        for (var i = 0; i < _piano.Length; i++)
        {
            if (!_piano[i].Active) { slot = _piano[i]; break; }
            if (_piano[i].Env < quietest) { quietest = _piano[i].Env; slot = _piano[i]; }
        }
        if (slot is null) return;

        var freq = MidiToFreq(midi);
        slot.Active = true;
        slot.Phase1 = 0;
        slot.Phase2 = 0.3;
        slot.Phase3 = 0.7;
        slot.Phase4 = 1.1;
        slot.Inc1 = Math.Tau * freq / SampleRate;
        slot.Inc2 = Math.Tau * (freq * 2.0012) / SampleRate; // Subtle acoustic inharmonicity
        slot.Inc3 = Math.Tau * (freq * 3.0028) / SampleRate;
        slot.Inc4 = Math.Tau * (freq * 4.0060) / SampleRate;
        slot.Env = 1.0;
        slot.Attack = 0.0;
        slot.AgeSamples = 0;
        // Higher notes decay slightly quicker like real piano strings
        var pitchDecay = decaySeconds * Math.Clamp(64.0 / Math.Max(36, midi), 0.55, 1.35);
        slot.DecayRate = Math.Pow(0.001, 1.0 / (pitchDecay * SampleRate));
        slot.Velocity = Math.Clamp(velocity, 0.08, 0.95);
        slot.Brightness = Math.Clamp(0.08 + velocity * 0.16, 0.08, 0.24);

        // Realistic pianist stereo image: bass slightly left, treble slightly right
        var pan = Math.Clamp((midi - 60) / 34.0, -0.55, 0.55);
        slot.PanL = Math.Sqrt(0.5 * (1.0 - pan));
        slot.PanR = Math.Sqrt(0.5 * (1.0 + pan));
        slot.LpState = 0;
    }

    private void TriggerCello(int midi, double holdBeats, double gain)
    {
        var freq = MidiToFreq(midi);
        if (!_cello.Active)
        {
            _cello.CurrentFreq = freq;
            _cello.Phase = 0;
            _cello.SubPhase = 0;
            _cello.Env = 0;
            _cello.Lp1 = 0;
            _cello.Lp2 = 0;
        }
        _cello.Active = true;
        _cello.TargetFreq = freq;
        _cello.TargetEnv = Math.Clamp(gain, 0.2, 0.95);
        _cello.AgeSamples = 0;
        var beatSec = 60.0 / Movements[_movementIdx].Bpm;
        _cello.HoldSamples = (int)(holdBeats * beatSec * SampleRate);
        _cello.PanL = 0.78; // Slightly center-left like an orchestra cello desk
        _cello.PanR = 0.62;
    }

    private void UpdateStringPad(int[] chord)
    {
        var count = Math.Min(_strings.Length, chord.Length - 1);
        for (var i = 0; i < _strings.Length; i++)
        {
            var s = _strings[i];
            if (i >= count)
            {
                s.TargetEnv = 0.0;
                continue;
            }
            var midi = chord[i + 1];
            var freq = MidiToFreq(midi);
            s.Active = true;
            s.IncA = Math.Tau * (freq * 0.9985) / SampleRate;
            s.IncB = Math.Tau * (freq * 1.0015) / SampleRate;
            s.TargetEnv = 0.55 / Math.Sqrt(count);
            var pan = -0.35 + i * 0.24;
            s.PanL = Math.Sqrt(0.5 * (1.0 - pan));
            s.PanR = Math.Sqrt(0.5 * (1.0 + pan));
        }
    }

    private double NextUnit()
    {
        _rng ^= _rng << 13;
        _rng ^= _rng >> 17;
        _rng ^= _rng << 5;
        return (_rng & 0x00FF_FFFFu) / (double)0x0100_0000u;
    }

    private static double MidiToFreq(int midi) => 440.0 * Math.Pow(2.0, (midi - 69) / 12.0);

    private static float SoftClip(float x) => x / (1f + MathF.Abs(x) * 0.45f);
}
