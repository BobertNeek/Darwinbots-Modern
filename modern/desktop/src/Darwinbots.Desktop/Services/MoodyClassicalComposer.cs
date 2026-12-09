namespace Darwinbots.Desktop.Services;

/// <summary>
/// Real-time procedural classical soundtrack synthesizer (44.1 kHz stereo).
/// Synthesizes five genuinely distinct classical pieces with different meters, tempos,
/// composed melodic themes, and instrumental timbres (felt upright piano, plucked baroque
/// harpsichord, expressive bowed cello, lush string quartet, and crystalline celesta),
/// plus playlist cycling, single-track repeat, and shuffle playback modes.
/// </summary>
public sealed class MoodyClassicalComposer
{
    public const int SampleRate = 44_100;

    private enum TrackStyle
    {
        NocturnePiano,
        BaroqueHarpsichord,
        AdagioStrings,
        GymnopedieCelesta,
        ScherzoWaltz,
    }

    private enum VoiceTimbre
    {
        FeltPiano,
        Harpsichord,
        CelestaBell,
        Pizzicato,
    }

    private readonly struct TrackDef(
        string title,
        TrackStyle style,
        double bpm,
        int stepsPerBar,
        double stepBeats,
        int[][] chords,          // Each chord: [bassMidi, lowMid, mid, upper, top]
        int[] composedMelody,    // Fixed melodic motif per step (0 = rest, >0 = MIDI pitch)
        int[][] pattern,         // Accompaniment chord-slot offsets
        int phrasesBeforeAdvance)
    {
        public string Title { get; } = title;
        public TrackStyle Style { get; } = style;
        public double Bpm { get; } = bpm;
        public int StepsPerBar { get; } = stepsPerBar;
        public double StepBeats { get; } = stepBeats;
        public int[][] Chords { get; } = chords;
        public int[] ComposedMelody { get; } = composedMelody;
        public int[][] Pattern { get; } = pattern;
        public int PhrasesBeforeAdvance { get; } = phrasesBeforeAdvance;
    }

    private sealed class PluckedVoice
    {
        public bool Active;
        public VoiceTimbre Timbre;
        public double Phase1, Phase2, Phase3, Phase4;
        public double Inc1, Inc2, Inc3, Inc4;
        public double Env, DecayRate, Attack, AttackStep;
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
        public double Phase;
        public double VibPhase;
        public double Env, TargetEnv;
        public double Lp1, Lp2;
        public double Cutoff = 0.12;
        public int HoldSamples, AgeSamples;
        public double PanL = 0.78, PanR = 0.62;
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

    private sealed class CombFilter(int delaySamples, float feedback, float damp)
    {
        private readonly float[] _buf = new float[delaySamples];
        private int _idx;
        private float _lp;

        public float Process(float input)
        {
            var outVal = _buf[_idx];
            _lp = outVal * (1f - damp) + _lp * damp;
            _buf[_idx] = input + _lp * feedback;
            if (++_idx >= _buf.Length) _idx = 0;
            return outVal;
        }
    }

    private sealed class AllPassFilter(int delaySamples, float gain = 0.5f)
    {
        private readonly float[] _buf = new float[delaySamples];
        private int _idx;

        public float Process(float input)
        {
            var bufOut = _buf[_idx];
            var outVal = -input + bufOut;
            _buf[_idx] = input + bufOut * gain;
            if (++_idx >= _buf.Length) _idx = 0;
            return outVal;
        }
    }

    // Five genuinely distinct classical pieces: distinct keys, meters, tempos, timbres, and melodies.
    private static readonly TrackDef[] Tracks =
    [
        // 0: Slow, intimate Chopin-style 6/8 felt piano & cello nocturne (58 BPM)
        new(
            "Nocturne in D Minor",
            TrackStyle.NocturnePiano,
            bpm: 58.0,
            stepsPerBar: 6,
            stepBeats: 0.5,
            chords:
            [
                [38, 50, 57, 62, 65], // Dm
                [34, 46, 53, 57, 62], // Bbmaj7
                [43, 50, 55, 58, 65], // Gm7
                [45, 52, 57, 61, 64], // A7
                [38, 50, 57, 64, 65], // Dm9
                [36, 48, 55, 60, 64], // C
                [34, 46, 53, 60, 62], // Bbadd9
                [45, 52, 57, 61, 64], // A7
            ],
            composedMelody:
            [
                69, 0, 0, 74, 0, 72,
                70, 0, 69, 65, 0, 0,
                67, 0, 70, 74, 0, 72,
                69, 0, 0, 64, 0, 0,
                77, 0, 76, 74, 0, 72,
                76, 0, 74, 72, 0, 67,
                70, 0, 74, 72, 0, 69,
                69, 0, 67, 64, 0, 0,
            ],
            pattern: [[1, 2, 3, 4, 3, 2], [1, 3, 2, 4, 2, 3]],
            phrasesBeforeAdvance: 2),

        // 1: Brisk Bach-style 4/4 plucked harpsichord prelude (112 BPM, 8th-note baroque motor)
        new(
            "Baroque Prelude in G Minor",
            TrackStyle.BaroqueHarpsichord,
            bpm: 112.0,
            stepsPerBar: 8,
            stepBeats: 0.5,
            chords:
            [
                [43, 55, 58, 62, 67], // Gm
                [42, 54, 57, 62, 66], // D/F#
                [43, 55, 58, 62, 67], // Gm
                [36, 48, 55, 60, 63], // Cm
                [41, 53, 57, 60, 65], // F
                [34, 46, 53, 58, 62], // Bb
                [39, 51, 55, 58, 63], // Eb
                [38, 50, 57, 60, 66], // D7
            ],
            composedMelody:
            [
                74, 79, 77, 75, 74, 72, 70, 69,
                70, 74, 72, 70, 69, 66, 69, 74,
                79, 77, 75, 74, 75, 79, 82, 79,
                75, 72, 74, 75, 79, 75, 74, 72,
                77, 74, 72, 70, 72, 77, 81, 77,
                74, 70, 69, 67, 70, 74, 77, 74,
                75, 70, 67, 70, 75, 79, 77, 75,
                74, 72, 70, 69, 66, 69, 72, 74,
            ],
            pattern: [[1, 2, 3, 4, 2, 3, 4, 3], [1, 3, 2, 4, 3, 2, 1, 2]],
            phrasesBeforeAdvance: 3),

        // 2: Deep, slow cinematic 4/4 string quartet & singing cello Adagio (44 BPM, almost no piano)
        new(
            "Adagio for Strings (C Minor)",
            TrackStyle.AdagioStrings,
            bpm: 44.0,
            stepsPerBar: 4,
            stepBeats: 1.0,
            chords:
            [
                [36, 48, 55, 60, 63], // Cm
                [35, 47, 55, 62, 65], // G7/B
                [36, 48, 55, 60, 67], // Cm
                [32, 44, 51, 56, 63], // Ab
                [41, 53, 56, 60, 65], // Fm
                [36, 48, 55, 60, 63], // Cm/G
                [38, 50, 56, 59, 65], // Dm7b5
                [43, 50, 55, 59, 62], // G
            ],
            composedMelody:
            [
                67, 0, 68, 67,
                65, 0, 62, 0,
                63, 0, 67, 72,
                75, 0, 72, 68,
                72, 0, 70, 68,
                67, 0, 63, 0,
                65, 63, 62, 60,
                62, 0, 59, 0,
            ],
            pattern: [[1, 0, 3, 0]],
            phrasesBeforeAdvance: 2),

        // 3: Minimalist Satie-inspired 3/4 waltz with crystalline celesta bells (76 BPM)
        new(
            "Gymnopédie Waltz (A Minor)",
            TrackStyle.GymnopedieCelesta,
            bpm: 76.0,
            stepsPerBar: 3,
            stepBeats: 1.0,
            chords:
            [
                [45, 57, 60, 64, 71], // Am9
                [41, 53, 57, 60, 64], // Fmaj7
                [45, 57, 60, 64, 71], // Am9
                [41, 53, 57, 60, 64], // Fmaj7
                [38, 50, 57, 60, 64], // Dm9
                [40, 52, 55, 59, 64], // Em7
                [41, 53, 57, 60, 67], // Fadd9
                [40, 52, 56, 59, 64], // E7
            ],
            composedMelody:
            [
                0, 76, 79,
                77, 76, 72,
                0, 71, 72,
                76, 0, 0,
                0, 74, 77,
                76, 74, 71,
                0, 72, 76,
                71, 0, 0,
            ],
            pattern: [[0, 2, 0]],
            phrasesBeforeAdvance: 3),

        // 4: Lively, kinetic 3/4 chamber Scherzo with crisp pizzicato strings & agile melody (128 BPM)
        new(
            "Scherzo in E Minor",
            TrackStyle.ScherzoWaltz,
            bpm: 128.0,
            stepsPerBar: 6,
            stepBeats: 0.5,
            chords:
            [
                [40, 52, 55, 59, 64], // Em
                [47, 54, 59, 63, 66], // B7
                [40, 52, 55, 59, 64], // Em
                [45, 52, 57, 60, 64], // Am
                [43, 55, 59, 62, 67], // G
                [38, 50, 54, 57, 62], // D
                [36, 48, 55, 60, 64], // C
                [47, 54, 57, 59, 63], // B7
            ],
            composedMelody:
            [
                76, 0, 79, 78, 76, 71,
                75, 0, 78, 76, 75, 71,
                76, 79, 83, 0, 79, 76,
                81, 0, 79, 76, 72, 0,
                79, 0, 83, 81, 79, 74,
                78, 0, 81, 79, 78, 74,
                76, 72, 76, 79, 76, 72,
                75, 0, 71, 75, 78, 0,
            ],
            pattern: [[0, 0, 2, 3, 2, 0]],
            phrasesBeforeAdvance: 3),
    ];

    private readonly PluckedVoice[] _voices = Enumerable.Range(0, 22).Select(_ => new PluckedVoice()).ToArray();
    private readonly CelloVoice _cello = new();
    private readonly StringPadVoice[] _strings = Enumerable.Range(0, 5).Select(_ => new StringPadVoice()).ToArray();

    // Stereo Schroeder concert-hall reverb
    private readonly CombFilter[] _combsL =
    [
        new(1557, 0.81f, 0.34f),
        new(1617, 0.79f, 0.36f),
        new(1491, 0.82f, 0.32f),
        new(1422, 0.80f, 0.38f),
    ];
    private readonly CombFilter[] _combsR =
    [
        new(1583, 0.81f, 0.34f),
        new(1641, 0.79f, 0.36f),
        new(1515, 0.82f, 0.32f),
        new(1447, 0.80f, 0.38f),
    ];
    private readonly AllPassFilter[] _allPassL = [new(556, 0.5f), new(441, 0.5f)];
    private readonly AllPassFilter[] _allPassR = [new(579, 0.5f), new(463, 0.5f)];

    private readonly object _sync = new();
    private int _trackIdx;
    private int _chordIdx;
    private int _stepInBar;
    private int _phraseCount;
    private MusicPlaybackMode _playbackMode = MusicPlaybackMode.CyclePlaylist;
    private double _samplesUntilNextStep = 600;
    private uint _rng = 0x5EED_C1A5u;
    private float _intensity = 0.35f;

    public static IReadOnlyList<string> TrackTitles { get; } = Tracks.Select(m => m.Title).ToArray();
    public static IReadOnlyList<string> MovementTitles => TrackTitles;

    public string CurrentTrackTitle => Tracks[_trackIdx].Title;
    public int CurrentTrackIndex => _trackIdx;

    // Back-compat aliases
    public string CurrentMovementTitle => CurrentTrackTitle;
    public int CurrentMovementIndex => CurrentTrackIndex;

    public MusicPlaybackMode PlaybackMode
    {
        get => _playbackMode;
        set => _playbackMode = value;
    }

    public event Action<int, string>? TrackChanged;

    public void SelectTrack(int index)
    {
        if (index < 0 || index >= Tracks.Length) return;
        string title;
        lock (_sync)
        {
            _trackIdx = index;
            _chordIdx = 0;
            _stepInBar = 0;
            _phraseCount = 0;
            _samplesUntilNextStep = 450; // Audible immediate start (~10ms)
            DampAllVoicesLocked();
            title = Tracks[_trackIdx].Title;
        }
        TrackChanged?.Invoke(index, title);
    }

    public void SelectMovement(int index) => SelectTrack(index);

    public int NextTrack()
    {
        int next;
        string title;
        lock (_sync)
        {
            next = PickNextTrackIndexLocked(_playbackMode == MusicPlaybackMode.Shuffle);
            _trackIdx = next;
            _chordIdx = 0;
            _stepInBar = 0;
            _phraseCount = 0;
            _samplesUntilNextStep = 450;
            DampAllVoicesLocked();
            title = Tracks[_trackIdx].Title;
        }
        TrackChanged?.Invoke(next, title);
        return next;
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

        int? trackAdvancedTo = null;
        string? trackAdvancedTitle = null;

        lock (_sync)
        {
            var style = Tracks[_trackIdx].Style;
            var reverbSendScale = style switch
            {
                TrackStyle.AdagioStrings => 0.78,
                TrackStyle.GymnopedieCelesta => 0.70,
                TrackStyle.BaroqueHarpsichord => 0.34,
                TrackStyle.ScherzoWaltz => 0.36,
                _ => 0.56,
            };
            var stringScale = style switch
            {
                TrackStyle.AdagioStrings => 0.24 + _intensity * 0.12,
                TrackStyle.BaroqueHarpsichord => 0.0,
                TrackStyle.ScherzoWaltz => 0.04,
                TrackStyle.GymnopedieCelesta => 0.05,
                _ => 0.075 + _intensity * 0.07,
            };

            var frames = interleavedStereo.Length / 2;
            for (var f = 0; f < frames; f++)
            {
                if (_samplesUntilNextStep <= 0)
                {
                    var prev = _trackIdx;
                    AdvanceScoreStepLocked();
                    if (_trackIdx != prev)
                    {
                        trackAdvancedTo = _trackIdx;
                        trackAdvancedTitle = Tracks[_trackIdx].Title;
                        style = Tracks[_trackIdx].Style;
                    }
                }
                _samplesUntilNextStep -= 1.0;

                double dryL = 0, dryR = 0;
                double sendL = 0, sendR = 0;

                // 1. Plucked / Hammered / Bell Voices (Felt Piano, Harpsichord, Celesta, Pizzicato)
                for (var i = 0; i < _voices.Length; i++)
                {
                    var v = _voices[i];
                    if (!v.Active) continue;

                    v.AgeSamples++;
                    if (v.Attack < 1.0) v.Attack = Math.Min(1.0, v.Attack + v.AttackStep);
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

                    double raw;
                    switch (v.Timbre)
                    {
                        case VoiceTimbre.Harpsichord:
                        {
                            // Bright metallic plucked quill: strong upper harmonics & rapid bite
                            var bite = Math.Exp(-v.AgeSamples / (SampleRate * 0.28));
                            raw = Math.Sin(v.Phase1) * 0.36
                                + Math.Sin(v.Phase2) * (0.30 * (0.4 + 0.6 * bite))
                                + Math.Sin(v.Phase3) * (0.20 * (0.3 + 0.7 * bite))
                                + Math.Sin(v.Phase4) * (0.14 * bite);
                            break;
                        }
                        case VoiceTimbre.CelestaBell:
                        {
                            // Pure glassy celesta bell: fundamental + shimmering inharmonic upper shimmer
                            var bell = Math.Exp(-v.AgeSamples / (SampleRate * 0.45));
                            raw = Math.Sin(v.Phase1) * 0.74
                                + Math.Sin(v.Phase2) * (0.18 * bell)
                                + Math.Sin(v.Phase4) * (0.09 * bell * bell);
                            break;
                        }
                        case VoiceTimbre.Pizzicato:
                        {
                            // Snappy woody plucked chamber string
                            var snap = Math.Exp(-v.AgeSamples / (SampleRate * 0.12));
                            raw = Math.Sin(v.Phase1) * 0.64
                                + Math.Sin(v.Phase2) * (0.24 * snap)
                                + Math.Sin(v.Phase3) * (0.10 * snap * snap);
                            break;
                        }
                        default:
                        {
                            // Warm felt upright piano
                            var upperFade = Math.Exp(-v.AgeSamples / (SampleRate * 0.65));
                            raw = Math.Sin(v.Phase1) * 0.68
                                + Math.Sin(v.Phase2) * (0.22 * (0.45 + 0.55 * upperFade))
                                + Math.Sin(v.Phase3) * (0.08 * upperFade)
                                + Math.Sin(v.Phase4) * (0.03 * upperFade * upperFade);
                            break;
                        }
                    }

                    v.LpState += (raw - v.LpState) * v.Brightness;
                    var sample = v.LpState * v.Attack * v.Env * v.Velocity * 0.25;

                    dryL += sample * v.PanL;
                    dryR += sample * v.PanR;
                    sendL += sample * v.PanL * reverbSendScale;
                    sendR += sample * v.PanR * reverbSendScale;
                }

                // 2. Expressive Bowed Cello voice
                if (_cello.Active)
                {
                    _cello.AgeSamples++;
                    if (_cello.AgeSamples > _cello.HoldSamples)
                        _cello.TargetEnv = 0.0;

                    _cello.CurrentFreq += (_cello.TargetFreq - _cello.CurrentFreq) * 0.0020;
                    var envRate = _cello.TargetEnv > _cello.Env ? 0.00018 : 0.00016;
                    _cello.Env += (_cello.TargetEnv - _cello.Env) * envRate;
                    if (_cello.Env < 0.0002 && _cello.TargetEnv <= 0.0)
                    {
                        _cello.Active = false;
                    }
                    else
                    {
                        _cello.VibPhase += Math.Tau * 4.8 / SampleRate;
                        var vibDepth = Math.Clamp((_cello.AgeSamples - SampleRate * 0.35) / (SampleRate * 0.8), 0.0, 1.0) * 0.0048;
                        var freq = _cello.CurrentFreq * (1.0 + Math.Sin(_cello.VibPhase) * vibDepth);
                        _cello.Phase += Math.Tau * freq / SampleRate;

                        var bow = Math.Sin(_cello.Phase) * 0.50
                            + Math.Sin(_cello.Phase * 2.0) * 0.28
                            + Math.Sin(_cello.Phase * 3.0) * 0.14
                            + Math.Sin(_cello.Phase * 4.0) * 0.06
                            + Math.Sin(_cello.Phase * 5.0) * 0.03;

                        _cello.Lp1 += (bow - _cello.Lp1) * _cello.Cutoff;
                        _cello.Lp2 += (_cello.Lp1 - _cello.Lp2) * _cello.Cutoff;
                        var sample = _cello.Lp2 * _cello.Env * (style == TrackStyle.AdagioStrings ? 0.34 : 0.26);

                        dryL += sample * _cello.PanL;
                        dryR += sample * _cello.PanR;
                        sendL += sample * _cello.PanL * 0.72;
                        sendR += sample * _cello.PanR * 0.72;
                    }
                }

                // 3. Chamber String Quartet Pad
                for (var i = 0; i < _strings.Length; i++)
                {
                    var s = _strings[i];
                    if (!s.Active && s.Env < 0.0002) continue;
                    var target = stringScale <= 0.001 ? 0.0 : s.TargetEnv;
                    s.Env += (target - s.Env) * 0.00009;
                    if (s.Env < 0.0002 && target <= 0)
                    {
                        s.Active = false;
                        continue;
                    }
                    s.PhaseA += s.IncA;
                    s.PhaseB += s.IncB;
                    var raw = (Math.Sin(s.PhaseA) + Math.Sin(s.PhaseA * 2.0) * 0.26 + Math.Sin(s.PhaseA * 3.0) * 0.08
                             + Math.Sin(s.PhaseB) + Math.Sin(s.PhaseB * 2.0) * 0.26 + Math.Sin(s.PhaseB * 3.0) * 0.08) * 0.42;
                    s.LpState += (raw - s.LpState) * (style == TrackStyle.AdagioStrings ? 0.11 : 0.075);
                    var sample = s.LpState * s.Env * Math.Max(0.05, stringScale);
                    dryL += sample * s.PanL * 0.50;
                    dryR += sample * s.PanR * 0.50;
                    sendL += sample * s.PanL * 0.82;
                    sendR += sample * s.PanR * 0.82;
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

                var wetMix = style == TrackStyle.BaroqueHarpsichord ? 0.28 : style == TrackStyle.AdagioStrings ? 0.62 : 0.46;
                var outL = (float)(dryL * 0.78 + revL * wetMix) * masterGain;
                var outR = (float)(dryR * 0.78 + revR * wetMix) * masterGain;
                interleavedStereo[f * 2] = SoftClip(outL);
                interleavedStereo[f * 2 + 1] = SoftClip(outR);
            }
        }

        if (trackAdvancedTo is { } idx && trackAdvancedTitle is { } title)
            TrackChanged?.Invoke(idx, title);
    }

    private void DampAllVoicesLocked()
    {
        for (var i = 0; i < _voices.Length; i++)
        {
            if (_voices[i].Active)
                _voices[i].DecayRate = Math.Pow(0.001, 1.0 / (0.04 * SampleRate));
        }
        _cello.TargetEnv = 0.0;
        _cello.HoldSamples = 0;
        for (var i = 0; i < _strings.Length; i++)
            _strings[i].TargetEnv = 0.0;
    }

    private int PickNextTrackIndexLocked(bool shuffle)
    {
        if (Tracks.Length <= 1) return 0;
        if (!shuffle) return (_trackIdx + 1) % Tracks.Length;
        var pick = (int)(NextUnit() * (Tracks.Length - 1));
        return pick >= _trackIdx ? pick + 1 : pick;
    }

    private void AdvanceScoreStepLocked()
    {
        var track = Tracks[_trackIdx];
        var chord = track.Chords[_chordIdx];
        var globalStep = _chordIdx * track.StepsPerBar + _stepInBar;
        var melodyMidi = globalStep < track.ComposedMelody.Length ? track.ComposedMelody[globalStep] : 0;

        var stepSamples = (60.0 / track.Bpm) * track.StepBeats * SampleRate;
        var rubato = track.Style switch
        {
            TrackStyle.BaroqueHarpsichord => 0.99 + NextUnit() * 0.02, // Tight baroque clockwork
            TrackStyle.ScherzoWaltz => 0.98 + NextUnit() * 0.04,       // Crisp dance pulse
            _ => 0.95 + NextUnit() * 0.10,                             // Expressive human breath
        };
        _samplesUntilNextStep = stepSamples * rubato;

        switch (track.Style)
        {
            case TrackStyle.NocturnePiano:
            {
                if (_stepInBar == 0)
                {
                    TriggerVoice(chord[0], VoiceTimbre.FeltPiano, 0.62, 5.2);
                    TriggerCello(chord[0], holdBeats: 5.2, gain: 0.64, cutoff: 0.11);
                    UpdateStringPadLocked(chord, 0.50);
                }
                var pat = track.Pattern[_phraseCount % track.Pattern.Length];
                var slot = pat[_stepInBar % pat.Length];
                if (slot < chord.Length)
                    TriggerVoice(chord[slot], VoiceTimbre.FeltPiano, _stepInBar == 0 ? 0.50 : 0.36, 3.6);
                if (melodyMidi > 0)
                    TriggerVoice(melodyMidi, VoiceTimbre.FeltPiano, 0.58, 4.4);
                break;
            }

            case TrackStyle.BaroqueHarpsichord:
            {
                // Crisp Bach-style two-voice harpsichord + short staccato cello bass
                if (_stepInBar % 4 == 0)
                    TriggerVoice(chord[0], VoiceTimbre.Harpsichord, 0.56, 1.35);
                if (_stepInBar == 0)
                    TriggerCello(chord[0], holdBeats: 1.6, gain: 0.45, cutoff: 0.15);

                var pat = track.Pattern[_phraseCount % track.Pattern.Length];
                var slot = pat[_stepInBar % pat.Length];
                if (slot < chord.Length)
                    TriggerVoice(chord[slot], VoiceTimbre.Harpsichord, _stepInBar % 2 == 0 ? 0.48 : 0.36, 0.85);
                if (melodyMidi > 0)
                {
                    var octaveShift = (_phraseCount % 2 == 1 && _stepInBar % 2 == 0) ? 0 : 0;
                    TriggerVoice(melodyMidi + octaveShift, VoiceTimbre.Harpsichord, 0.56, 0.95);
                }
                break;
            }

            case TrackStyle.AdagioStrings:
            {
                // Pure slow string quartet + singing solo cello in tenor/alto register (no busy piano!)
                if (_stepInBar == 0)
                {
                    UpdateStringPadLocked(chord, 0.90);
                    TriggerVoice(chord[0] - 12 >= 28 ? chord[0] - 12 : chord[0], VoiceTimbre.FeltPiano, 0.32, 6.5);
                }
                if (melodyMidi > 0)
                {
                    // Singing expressive cello carries the slow melody
                    TriggerCello(melodyMidi - 12, holdBeats: 2.2, gain: 0.88, cutoff: 0.17);
                }
                break;
            }

            case TrackStyle.GymnopedieCelesta:
            {
                // Iconic 3/4 Satie waltz: Beat 0 low bass, Beat 1 warm mid-chord, Beat 2 open breath + celesta melody
                if (_stepInBar == 0)
                {
                    TriggerVoice(chord[0], VoiceTimbre.FeltPiano, 0.60, 4.0);
                    UpdateStringPadLocked(chord, 0.30);
                }
                else if (_stepInBar == 1)
                {
                    TriggerVoice(chord[1], VoiceTimbre.FeltPiano, 0.38, 3.0);
                    TriggerVoice(chord[2], VoiceTimbre.FeltPiano, 0.36, 3.0);
                    TriggerVoice(chord[3], VoiceTimbre.FeltPiano, 0.34, 3.0);
                }
                if (melodyMidi > 0)
                {
                    TriggerVoice(melodyMidi, VoiceTimbre.CelestaBell, 0.62, 3.4);
                    if (_phraseCount % 2 == 1 && melodyMidi + 12 <= 96)
                        TriggerVoice(melodyMidi + 12, VoiceTimbre.CelestaBell, 0.22, 3.0);
                }
                break;
            }

            case TrackStyle.ScherzoWaltz:
            {
                // Energetic 3/4 pizzicato waltz (OOM-pah-pah) with bouncy melody
                if (_stepInBar == 0)
                {
                    TriggerVoice(chord[0], VoiceTimbre.Pizzicato, 0.72, 0.85);
                    TriggerCello(chord[0], holdBeats: 0.75, gain: 0.50, cutoff: 0.16);
                }
                else if (_stepInBar is 2 or 4)
                {
                    TriggerVoice(chord[1], VoiceTimbre.Pizzicato, 0.44, 0.45);
                    TriggerVoice(chord[2], VoiceTimbre.Pizzicato, 0.42, 0.45);
                    TriggerVoice(chord[3], VoiceTimbre.Pizzicato, 0.38, 0.45);
                }
                if (melodyMidi > 0)
                    TriggerVoice(melodyMidi, _phraseCount % 2 == 0 ? VoiceTimbre.FeltPiano : VoiceTimbre.Pizzicato, 0.60, 1.1);
                break;
            }
        }

        _stepInBar++;
        if (_stepInBar >= track.StepsPerBar)
        {
            _stepInBar = 0;
            _chordIdx++;
            if (_chordIdx >= track.Chords.Length)
            {
                _chordIdx = 0;
                _phraseCount++;
                if (_phraseCount >= track.PhrasesBeforeAdvance)
                {
                    _phraseCount = 0;
                    if (_playbackMode != MusicPlaybackMode.RepeatTrack)
                    {
                        _trackIdx = PickNextTrackIndexLocked(_playbackMode == MusicPlaybackMode.Shuffle);
                        DampAllVoicesLocked();
                    }
                }
            }
        }
    }

    private void TriggerVoice(int midi, VoiceTimbre timbre, double velocity, double decaySeconds)
    {
        PluckedVoice? slot = null;
        var quietest = double.MaxValue;
        for (var i = 0; i < _voices.Length; i++)
        {
            if (!_voices[i].Active) { slot = _voices[i]; break; }
            if (_voices[i].Env < quietest) { quietest = _voices[i].Env; slot = _voices[i]; }
        }
        if (slot is null) return;

        var freq = MidiToFreq(midi);
        slot.Active = true;
        slot.Timbre = timbre;
        slot.Phase1 = 0;
        slot.Phase2 = 0.25;
        slot.Phase3 = 0.6;
        slot.Phase4 = 1.0;
        slot.Inc1 = Math.Tau * freq / SampleRate;
        slot.Inc2 = Math.Tau * (freq * (timbre == VoiceTimbre.CelestaBell ? 2.000 : 2.0012)) / SampleRate;
        slot.Inc3 = Math.Tau * (freq * 3.0028) / SampleRate;
        slot.Inc4 = Math.Tau * (freq * (timbre == VoiceTimbre.CelestaBell ? 4.02 : 4.006)) / SampleRate;
        slot.Env = 1.0;
        slot.Attack = 0.0;
        slot.AttackStep = timbre switch
        {
            VoiceTimbre.Harpsichord => 0.06,  // Instant quill pluck
            VoiceTimbre.Pizzicato => 0.045,   // Crisp finger snap
            VoiceTimbre.CelestaBell => 0.025, // Glassy chime strike
            _ => 0.0065,                      // Soft felt hammer
        };
        slot.AgeSamples = 0;

        var pitchDecay = decaySeconds * Math.Clamp(64.0 / Math.Max(36, midi), 0.55, 1.35);
        slot.DecayRate = Math.Pow(0.001, 1.0 / (Math.Max(0.12, pitchDecay) * SampleRate));
        slot.Velocity = Math.Clamp(velocity, 0.08, 0.95);
        slot.Brightness = timbre switch
        {
            VoiceTimbre.Harpsichord => 0.42,
            VoiceTimbre.CelestaBell => 0.32,
            VoiceTimbre.Pizzicato => 0.28,
            _ => Math.Clamp(0.09 + velocity * 0.14, 0.09, 0.24),
        };

        var pan = Math.Clamp((midi - 60) / 34.0, -0.55, 0.55);
        slot.PanL = Math.Sqrt(0.5 * (1.0 - pan));
        slot.PanR = Math.Sqrt(0.5 * (1.0 + pan));
        slot.LpState = 0;
    }

    private void TriggerCello(int midi, double holdBeats, double gain, double cutoff)
    {
        var freq = MidiToFreq(midi);
        if (!_cello.Active)
        {
            _cello.CurrentFreq = freq;
            _cello.Phase = 0;
            _cello.Env = 0;
            _cello.Lp1 = 0;
            _cello.Lp2 = 0;
        }
        _cello.Active = true;
        _cello.TargetFreq = freq;
        _cello.TargetEnv = Math.Clamp(gain, 0.2, 0.95);
        _cello.Cutoff = cutoff;
        _cello.AgeSamples = 0;
        var beatSec = 60.0 / Tracks[_trackIdx].Bpm;
        _cello.HoldSamples = (int)(holdBeats * beatSec * SampleRate);
        _cello.PanL = 0.78;
        _cello.PanR = 0.62;
    }

    private void UpdateStringPadLocked(int[] chord, double level)
    {
        var count = Math.Min(_strings.Length, chord.Length - 1);
        for (var i = 0; i < _strings.Length; i++)
        {
            var s = _strings[i];
            if (i >= count || level <= 0.01)
            {
                s.TargetEnv = 0.0;
                continue;
            }
            var midi = chord[i + 1];
            var freq = MidiToFreq(midi);
            s.Active = true;
            s.IncA = Math.Tau * (freq * 0.9985) / SampleRate;
            s.IncB = Math.Tau * (freq * 1.0015) / SampleRate;
            s.TargetEnv = level / Math.Sqrt(count);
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
