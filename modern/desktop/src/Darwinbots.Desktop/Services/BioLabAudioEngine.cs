using System.Runtime.InteropServices;
using Darwinbots.Desktop.Core;

namespace Darwinbots.Desktop.Services;

/// <summary>
/// Real-time stereo audio engine combining the procedural moody classical chamber score
/// and wet-lab microscopy sound effects. Streams 44.1 kHz 16-bit stereo PCM directly to
/// Windows audio via native winmm.dll triple-buffering (zero NuGet dependencies).
/// Automatically skips hardware device opening under headless test environments while
/// keeping RenderMixedBlock available for deterministic DSP verification.
/// </summary>
public sealed class BioLabAudioEngine : IDisposable
{
    public static BioLabAudioEngine Shared { get; } = new();

    private const int SampleRate = MoodyClassicalComposer.SampleRate;
    private const int Channels = 2;
    private const int FramesPerBuffer = 2048; // ~46.4 ms per buffer
    private const int BufferCount = 3;

    private readonly MoodyClassicalComposer _composer = new();
    private readonly BioLabSoundEffects _sfx = new();
    private readonly BioLabSoundEffects _uiSfx = new();

    private volatile bool _musicEnabled = true;
    private volatile bool _sfxEnabled = true;
    private volatile bool _ambientEnabled = true;
    private volatile bool _uiSoundsEnabled = true;
    private volatile bool _muted;
    private volatile bool _monoAudio;
    private volatile bool _muteWhenUnfocused = true;
    private volatile bool _appFocused = true;
    private volatile AudioDynamicRangeOption _dynamicRange = AudioDynamicRangeOption.Standard;
    private float _masterVolume = 0.85f;
    private float _musicVolume = 0.55f;
    private float _sfxVolume = 0.65f;
    private float _ambientVolume = 0.50f;
    private float _uiSoundsVolume = 0.65f;
    private uint _ambientRng = 0xA0B1_E471u;
    private float _ambLp1L, _ambLp2L, _ambLp1R, _ambLp2R;
    private double _ambLfoPhase;

    // Simulation snapshot delta tracking for automatic world sound effects
    private bool _hasBaseline;
    private ulong _lastBirths;
    private ulong _lastDeaths;
    private ulong _lastShotsFired;
    private ulong _lastTiesCreated;
    private ulong _lastMutations;
    private ulong _lastImpacts;

    private Thread? _audioThread;
    private volatile bool _running;
    private bool _disposed;

    public bool MusicEnabled
    {
        get => _musicEnabled;
        set => _musicEnabled = value;
    }

    public bool SfxEnabled
    {
        get => _sfxEnabled;
        set => _sfxEnabled = value;
    }

    public bool Muted
    {
        get => _muted;
        set => _muted = value;
    }

    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = Math.Clamp(value, 0f, 1f);
    }

    public float MusicVolume
    {
        get => _musicVolume;
        set => _musicVolume = Math.Clamp(value, 0f, 1f);
    }

    public float SfxVolume
    {
        get => _sfxVolume;
        set => _sfxVolume = Math.Clamp(value, 0f, 1f);
    }

    public bool AmbientEnabled
    {
        get => _ambientEnabled;
        set => _ambientEnabled = value;
    }

    public float AmbientVolume
    {
        get => _ambientVolume;
        set => _ambientVolume = Math.Clamp(value, 0f, 1f);
    }

    public bool UiSoundsEnabled
    {
        get => _uiSoundsEnabled;
        set => _uiSoundsEnabled = value;
    }

    public float UiSoundsVolume
    {
        get => _uiSoundsVolume;
        set => _uiSoundsVolume = Math.Clamp(value, 0f, 1f);
    }

    public bool MonoAudio
    {
        get => _monoAudio;
        set => _monoAudio = value;
    }

    public bool MuteWhenUnfocused
    {
        get => _muteWhenUnfocused;
        set => _muteWhenUnfocused = value;
    }

    public AudioDynamicRangeOption DynamicRange
    {
        get => _dynamicRange;
        set => _dynamicRange = value;
    }

    public void SetApplicationFocused(bool focused) => _appFocused = focused;

    public void ApplyPreferences(AudioPreferences prefs)
    {
        _muted = prefs.MasterMuted;
        _masterVolume = Math.Clamp(prefs.MasterVolume, 0f, 1f);
        _musicEnabled = prefs.MusicEnabled;
        _musicVolume = Math.Clamp(prefs.MusicVolume, 0f, 1f);
        _composer.PlaybackMode = prefs.PlaybackMode;
        if (prefs.TrackIndex != _composer.CurrentTrackIndex)
            _composer.SelectTrack(prefs.TrackIndex);
        _sfxEnabled = prefs.SfxEnabled;
        _sfxVolume = Math.Clamp(prefs.SfxVolume, 0f, 1f);
        _ambientEnabled = prefs.AmbientEnabled;
        _ambientVolume = Math.Clamp(prefs.AmbientVolume, 0f, 1f);
        _uiSoundsEnabled = prefs.UiSoundsEnabled;
        _uiSoundsVolume = Math.Clamp(prefs.UiSoundsVolume, 0f, 1f);
        _dynamicRange = prefs.DynamicRange;
        _monoAudio = prefs.MonoAudio;
        _muteWhenUnfocused = prefs.MuteWhenUnfocused;
    }

    public string CurrentTrackTitle => _composer.CurrentTrackTitle;
    public int CurrentTrackIndex => _composer.CurrentTrackIndex;
    public static IReadOnlyList<string> TrackTitles => MoodyClassicalComposer.TrackTitles;
    public MusicPlaybackMode PlaybackMode
    {
        get => _composer.PlaybackMode;
        set => _composer.PlaybackMode = value;
    }
    public event Action<int, string>? TrackChanged
    {
        add => _composer.TrackChanged += value;
        remove => _composer.TrackChanged -= value;
    }
    public void SelectTrack(int index) => _composer.SelectTrack(index);
    public int NextTrack() => _composer.NextTrack();

    // Back-compat aliases
    public string CurrentMovementTitle => CurrentTrackTitle;
    public int CurrentMovementIndex => CurrentTrackIndex;
    public static IReadOnlyList<string> MovementTitles => TrackTitles;
    public void SelectMovement(int index) => SelectTrack(index);

    public bool IsStreaming => _running;

    public void Start()
    {
        if (_disposed || _running) return;
        if (!OperatingSystem.IsWindows()) return;
        if (IsHeadlessTestHost()) return;

        _running = true;
        _audioThread = new Thread(RunWindowsWaveOutLoop)
        {
            IsBackground = true,
            Name = "Darwinbots.BioLabAudio",
            Priority = ThreadPriority.AboveNormal,
        };
        _audioThread.Start();
    }

    public void PlaySfx(BioLabSfxKind kind, float pan = 0f, float volume = 1f)
    {
        if (_disposed || _muted || (_muteWhenUnfocused && !_appFocused)) return;
        var isUi = kind is BioLabSfxKind.CellSelect or BioLabSfxKind.TransportPlay or BioLabSfxKind.TransportPause;
        if (isUi)
        {
            if (_uiSoundsEnabled) _uiSfx.Trigger(kind, pan, volume);
        }
        else if (_sfxEnabled)
        {
            _sfx.Trigger(kind, pan, volume);
        }
    }

    /// <summary>
    /// Inspects a live EngineSnapshot and triggers subtle, spatially panned wet-lab SFX
    /// for new births, deaths, shots, impacts, ties, and mutations while scaling music warmth.
    /// </summary>
    public void ObserveSnapshot(EngineSnapshot snapshot)
    {
        if (_disposed) return;

        // Smoothly modulate classical chamber ensemble warmth based on pond liveliness
        var activity = Math.Clamp((snapshot.Population / 60f) * 0.45f + (snapshot.Shots.Count / 20f) * 0.40f, 0.15f, 0.85f);
        _composer.SetPondIntensity(activity);

        var stats = snapshot.Stats;
        if (!_hasBaseline)
        {
            _hasBaseline = true;
            _lastBirths = stats.Births;
            _lastDeaths = stats.Deaths;
            _lastShotsFired = stats.ShotsFired;
            _lastTiesCreated = stats.TiesCreated;
            _lastMutations = stats.Mutations;
            _lastImpacts = stats.ProjectileImpacts;
            return;
        }

        // If the world was reset or time-traveled backwards, reset counters cleanly
        if (stats.Births < _lastBirths || stats.Deaths < _lastDeaths || stats.ShotsFired < _lastShotsFired)
        {
            _lastBirths = stats.Births;
            _lastDeaths = stats.Deaths;
            _lastShotsFired = stats.ShotsFired;
            _lastTiesCreated = stats.TiesCreated;
            _lastMutations = stats.Mutations;
            _lastImpacts = stats.ProjectileImpacts;
            return;
        }

        var width = Math.Max(1f, snapshot.WorldSize[0]);
        float PanOf(float x) => Math.Clamp((x / width) * 1.5f - 0.75f, -0.75f, 0.75f);

        if (!_muted && _sfxEnabled)
        {
            if (stats.Births > _lastBirths)
                _sfx.Trigger(BioLabSfxKind.Birth, pan: 0f, volume: 0.75f);

            if (stats.Deaths > _lastDeaths)
                _sfx.Trigger(BioLabSfxKind.Death, pan: 0f, volume: 0.65f);

            if (stats.TiesCreated > _lastTiesCreated)
                _sfx.Trigger(BioLabSfxKind.TieCreated, pan: 0f, volume: 0.70f);

            if (stats.Mutations > _lastMutations)
                _sfx.Trigger(BioLabSfxKind.Mutation, pan: 0f, volume: 0.60f);

            if (stats.ProjectileImpacts > _lastImpacts || snapshot.Shots.Any(s => s.ImpactFlash))
            {
                var hit = snapshot.Shots.FirstOrDefault(s => s.ImpactFlash);
                var pan = hit is not null ? PanOf(hit.Start[0]) : 0f;
                _sfx.Trigger(BioLabSfxKind.Impact, pan, volume: 0.58f);
            }

            if (stats.ShotsFired > _lastShotsFired && snapshot.Shots.Count > 0)
            {
                // Pick the youngest airborne shot to determine its acoustic signature & stereo position
                var newest = snapshot.Shots.OrderBy(s => s.Age).First();
                var pan = PanOf(newest.End[0]);
                var kind = newest.Kind switch
                {
                    -6 => BioLabSfxKind.BodyShot,
                    -3 or -5 => BioLabSfxKind.VenomShot,
                    -7 => BioLabSfxKind.VirusShot,
                    _ => BioLabSfxKind.EnergyShot,
                };
                _sfx.Trigger(kind, pan, volume: 0.55f);
            }
        }

        _lastBirths = stats.Births;
        _lastDeaths = stats.Deaths;
        _lastShotsFired = stats.ShotsFired;
        _lastTiesCreated = stats.TiesCreated;
        _lastMutations = stats.Mutations;
        _lastImpacts = stats.ProjectileImpacts;
    }

    /// <summary>
    /// Renders one interleaved stereo float block [-1, 1] of music + SFX.
    /// Used both by the real-time audio thread and by unit tests.
    /// </summary>
    public void RenderMixedBlock(Span<float> interleavedStereo)
    {
        if (_muted || (_muteWhenUnfocused && !_appFocused) || _masterVolume <= 0.0005f)
        {
            interleavedStereo.Clear();
            return;
        }

        var master = _masterVolume;
        var musicGain = !_musicEnabled ? 0f : _musicVolume * 0.85f * master;
        var sfxGain = !_sfxEnabled ? 0f : _sfxVolume * 0.85f * master;
        var uiGain = !_uiSoundsEnabled ? 0f : _uiSoundsVolume * 0.85f * master;
        var ambGain = !_ambientEnabled ? 0f : _ambientVolume * 0.045f * master;

        _composer.RenderStereo(interleavedStereo, musicGain);
        if (ambGain > 0.0001f) MixPondAtmosphere(interleavedStereo, ambGain);
        _sfx.MixIntoStereo(interleavedStereo, sfxGain);
        _uiSfx.MixIntoStereo(interleavedStereo, uiGain);

        var mono = _monoAudio;
        var range = _dynamicRange;
        if (mono || range != AudioDynamicRangeOption.Standard)
        {
            for (var i = 0; i < interleavedStereo.Length; i += 2)
            {
                var l = interleavedStereo[i];
                var r = interleavedStereo[i + 1];
                if (range == AudioDynamicRangeOption.NightMode)
                {
                    // Soft-knee night-mode compression (raises whispers, tames peaks)
                    l = MathF.Tanh(l * 1.45f) * 0.68f;
                    r = MathF.Tanh(r * 1.45f) * 0.68f;
                }
                else if (range == AudioDynamicRangeOption.WideConcertHall)
                {
                    l = Math.Clamp(l * 1.12f, -0.995f, 0.995f);
                    r = Math.Clamp(r * 1.12f, -0.995f, 0.995f);
                }
                if (mono)
                {
                    var m = (l + r) * 0.5f;
                    l = m;
                    r = m;
                }
                interleavedStereo[i] = l;
                interleavedStereo[i + 1] = r;
            }
        }
    }

    private void MixPondAtmosphere(Span<float> stereo, float gain)
    {
        // Ultra-gentle low-passed aquatic lab hush with slow breathing swell
        for (var i = 0; i < stereo.Length; i += 2)
        {
            _ambLfoPhase += Math.Tau * 0.09 / SampleRate;
            var swell = (float)(0.75 + 0.25 * Math.Sin(_ambLfoPhase));
            var nL = NextAmbientSigned();
            var nR = NextAmbientSigned();
            _ambLp1L += (nL - _ambLp1L) * 0.018f;
            _ambLp2L += (_ambLp1L - _ambLp2L) * 0.018f;
            _ambLp1R += (nR - _ambLp1R) * 0.018f;
            _ambLp2R += (_ambLp1R - _ambLp2R) * 0.018f;
            stereo[i] = Math.Clamp(stereo[i] + _ambLp2L * gain * swell, -0.995f, 0.995f);
            stereo[i + 1] = Math.Clamp(stereo[i + 1] + _ambLp2R * gain * swell, -0.995f, 0.995f);
        }
    }

    private float NextAmbientSigned()
    {
        _ambientRng ^= _ambientRng << 13;
        _ambientRng ^= _ambientRng >> 17;
        _ambientRng ^= _ambientRng << 5;
        return ((_ambientRng & 0x00FF_FFFFu) / (float)0x0080_0000u) - 1f;
    }

    private void RunWindowsWaveOutLoop()
    {
        var format = new WaveFormatEx
        {
            wFormatTag = 1, // WAVE_FORMAT_PCM
            nChannels = Channels,
            nSamplesPerSec = SampleRate,
            wBitsPerSample = 16,
            nBlockAlign = Channels * 2,
            nAvgBytesPerSec = SampleRate * Channels * 2,
            cbSize = 0,
        };

        var openRes = WaveOutOpen(out var hWaveOut, unchecked((uint)-1), ref format, IntPtr.Zero, IntPtr.Zero, 0);
        if (openRes != 0 || hWaveOut == IntPtr.Zero)
        {
            _running = false;
            return;
        }

        var floatMix = new float[FramesPerBuffer * Channels];
        var pcmBuffers = new short[BufferCount][];
        var pins = new GCHandle[BufferCount];
        var headers = new WaveHdr[BufferCount];
        var headerPtrs = new IntPtr[BufferCount];

        try
        {
            var byteLen = (uint)(FramesPerBuffer * Channels * sizeof(short));
            for (var i = 0; i < BufferCount; i++)
            {
                pcmBuffers[i] = new short[FramesPerBuffer * Channels];
                pins[i] = GCHandle.Alloc(pcmBuffers[i], GCHandleType.Pinned);
                headers[i] = new WaveHdr
                {
                    lpData = pins[i].AddrOfPinnedObject(),
                    dwBufferLength = byteLen,
                    dwFlags = 0,
                };
                headerPtrs[i] = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
                Marshal.StructureToPtr(headers[i], headerPtrs[i], false);
                WaveOutPrepareHeader(hWaveOut, headerPtrs[i], (uint)Marshal.SizeOf<WaveHdr>());

                FillAndQueue(hWaveOut, headerPtrs[i], pcmBuffers[i], floatMix);
            }

            while (_running)
            {
                var queuedAny = false;
                for (var i = 0; i < BufferCount; i++)
                {
                    var flags = Marshal.ReadInt32(headerPtrs[i], Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.dwFlags)).ToInt32());
                    if ((flags & WHDR_DONE) != 0)
                    {
                        FillAndQueue(hWaveOut, headerPtrs[i], pcmBuffers[i], floatMix);
                        queuedAny = true;
                    }
                }
                if (!queuedAny) Thread.Sleep(10);
            }

            WaveOutReset(hWaveOut);
            for (var i = 0; i < BufferCount; i++)
            {
                if (headerPtrs[i] != IntPtr.Zero)
                    WaveOutUnprepareHeader(hWaveOut, headerPtrs[i], (uint)Marshal.SizeOf<WaveHdr>());
            }
        }
        catch
        {
            // Never crash the desktop app if an audio device disconnects mid-session
        }
        finally
        {
            WaveOutClose(hWaveOut);
            for (var i = 0; i < BufferCount; i++)
            {
                if (headerPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(headerPtrs[i]);
                if (pins[i].IsAllocated) pins[i].Free();
            }
            _running = false;
        }
    }

    private void FillAndQueue(IntPtr hWaveOut, IntPtr headerPtr, short[] pcm, float[] mix)
    {
        RenderMixedBlock(mix);
        for (var i = 0; i < mix.Length; i++)
        {
            var clamped = Math.Clamp(mix[i], -0.995f, 0.995f);
            pcm[i] = (short)(clamped * 32_767f);
        }
        WaveOutWrite(hWaveOut, headerPtr, (uint)Marshal.SizeOf<WaveHdr>());
    }

    private static bool IsHeadlessTestHost()
    {
        var name = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        if (name.Contains("testhost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("vstest", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DARWINBOTS_HEADLESS_AUDIO_OFF")))
            return true;
        return AppDomain.CurrentDomain.GetAssemblies()
            .Any(a => a.GetName().Name?.StartsWith("Avalonia.Headless", StringComparison.OrdinalIgnoreCase) == true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        if (_audioThread is { IsAlive: true })
            _audioThread.Join(350);
    }

    private const int WHDR_DONE = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static extern uint WaveOutOpen(out IntPtr hWaveOut, uint uDeviceId, ref WaveFormatEx lpFormat,
        IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

    [DllImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")]
    private static extern uint WaveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutWrite")]
    private static extern uint WaveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")]
    private static extern uint WaveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutReset")]
    private static extern uint WaveOutReset(IntPtr hWaveOut);

    [DllImport("winmm.dll", EntryPoint = "waveOutClose")]
    private static extern uint WaveOutClose(IntPtr hWaveOut);
}
