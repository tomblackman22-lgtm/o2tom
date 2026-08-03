using Godot;

namespace O2Tom.Game;

/// <summary>Song-time source. Implementations: AudioClock (backing-track songs, hardware-driven)
/// and MonoClock (keysound songs, which have no backing track to sync against).</summary>
public interface IClock
{
    void Start();
    void Stop();
    void Pause();
    void Resume();
    bool Playing { get; }
    double Update(double frameDeltaSeconds);
    double CurrentMs { get; }
    double DriftStdDevMs { get; }
    double LastDriftMs { get; }
}

/// <summary>
/// Monotonic clock for keysound-only songs (O2Jam .ojn/.ojm): every sound is *emitted* on this
/// clock, so there is no external track to drift against — internal consistency is what matters.
/// </summary>
public sealed class MonoClock : IClock
{
    private ulong _startUsec;
    private ulong _pausedAtUsec;
    private bool _running;
    private bool _paused;

    public void Start() { _startUsec = Godot.Time.GetTicksUsec(); _running = true; _paused = false; }
    public void Stop() => _running = false;

    public void Pause()
    {
        if (_paused || !_running) return;
        _pausedAtUsec = Godot.Time.GetTicksUsec();
        _paused = true;
    }

    public void Resume()
    {
        if (!_paused) return;
        _startUsec += Godot.Time.GetTicksUsec() - _pausedAtUsec;  // shift epoch by pause length
        _paused = false;
    }

    public bool Playing => _running;
    public double Update(double frameDeltaSeconds) => CurrentMs;
    public double CurrentMs => !_running ? 0
        : _paused ? (_pausedAtUsec - _startUsec) / 1000.0
        : (Godot.Time.GetTicksUsec() - _startUsec) / 1000.0;
    public double DriftStdDevMs => 0;
    public double LastDriftMs => 0;
}

/// <summary>
/// Song clock driven by the audio hardware, never by frame delta (brief §3.1, §9).
/// Raw position = playbackPosition + timeSinceLastMix − outputLatency. The raw value is chunky
/// (it advances per mix block), so a monotonic smoothed clock advances by frame delta and is
/// continuously drift-corrected toward the raw audio position; large divergence snaps.
/// </summary>
public sealed class AudioClock : IClock
{
    private readonly AudioStreamPlayer _player;
    private double _smoothedMs;
    private bool _running;
    private bool _paused;

    /// <summary>Last raw-vs-smoothed divergence (ms) — the M0 debug metric.</summary>
    public double LastDriftMs { get; private set; }

    // running stats over drift, for the M0 jitter readout
    private int _driftSamples;
    private double _driftMean;
    private double _driftM2;
    public double DriftStdDevMs => _driftSamples > 1 ? Math.Sqrt(_driftM2 / (_driftSamples - 1)) : 0;

    public AudioClock(AudioStreamPlayer player) => _player = player;

    public void Start()
    {
        _player.Play();
        _smoothedMs = RawMs();
        _running = true;
        _driftSamples = 0; _driftMean = 0; _driftM2 = 0;
    }

    public void Stop()
    {
        _player.Stop();
        _running = false;
        _paused = false;
    }

    public void Pause()
    {
        if (_paused || !_running) return;
        _player.StreamPaused = true;
        _paused = true;
    }

    public void Resume()
    {
        if (!_paused) return;
        _player.StreamPaused = false;
        _paused = false;
        _smoothedMs = RawMs();   // resync after the pause gap
    }

    public bool Playing => _running && _player.Playing;

    private double RawMs() =>
        (_player.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - AudioServer.GetOutputLatency()) * 1000.0;

    /// <summary>Advance by one frame and return the current song time in ms.</summary>
    public double Update(double frameDeltaSeconds)
    {
        if (!_running || _paused) return _smoothedMs;

        double predicted = _smoothedMs + frameDeltaSeconds * 1000.0;
        double raw = RawMs();
        double drift = raw - predicted;
        LastDriftMs = drift;

        _driftSamples++;
        double d1 = drift - _driftMean;
        _driftMean += d1 / _driftSamples;
        _driftM2 += d1 * (drift - _driftMean);

        if (Math.Abs(drift) > 50.0)
            _smoothedMs = raw;                      // desync — snap
        else
            _smoothedMs = predicted + drift * 0.05; // gentle correction toward hardware
        return _smoothedMs;
    }

    public double CurrentMs => _smoothedMs;
}
