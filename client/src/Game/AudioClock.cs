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
    /// <summary>Song time RIGHT NOW, not as of the last frame boundary. Godot delivers input in
    /// _unhandled_input BEFORE _process runs, so judging a keypress against CurrentMs times it
    /// up to a frame early; every input site must use this, drawing keeps CurrentMs so the
    /// visuals of one frame stay coherent with each other.</summary>
    double NowMs { get; }
    double DriftStdDevMs { get; }
    double LastDriftMs { get; }
    /// <summary>Hard resyncs this run. A snap moves song time by 50+ ms — wider than the whole
    /// COOL window — so a run containing snaps can carry misses the player did not earn. The
    /// count is surfaced rather than buried, and snapped samples are kept out of DriftStdDevMs.</summary>
    int SnapCount { get; }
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
    public double NowMs => CurrentMs;   // already live — read straight off the tick counter
    public double DriftStdDevMs => 0;
    public double LastDriftMs => 0;
    public int SnapCount => 0;          // nothing to resync against — a MonoClock never snaps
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
    private ulong _lastUpdateUsec;

    /// <summary>Last raw-vs-smoothed divergence (ms) — the M0 debug metric.</summary>
    public double LastDriftMs { get; private set; }

    // running stats over drift, for the M0 jitter readout
    private int _driftSamples;
    private double _driftMean;
    private double _driftM2;
    public double DriftStdDevMs => _driftSamples > 1 ? Math.Sqrt(_driftM2 / (_driftSamples - 1)) : 0;

    /// <summary>Hard resyncs this run (see IClock.SnapCount). Non-zero means the jitter figure
    /// alone understates how rough the timing was.</summary>
    public int SnapCount { get; private set; }

    public AudioClock(AudioStreamPlayer player) => _player = player;

    public void Start()
    {
        _player.Play();
        _smoothedMs = RawMs();
        _running = true;
        _lastUpdateUsec = Godot.Time.GetTicksUsec();
        _driftSamples = 0; _driftMean = 0; _driftM2 = 0;
        SnapCount = 0;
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
        _lastUpdateUsec = Godot.Time.GetTicksUsec();
    }

    public bool Playing => _running && _player.Playing;

    private double RawMs() =>
        (_player.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - AudioServer.GetOutputLatency()) * 1000.0;

    /// <summary>Correction time constant (s). Time-based, not per-frame: a fixed 5%-per-frame
    /// correction is a ~20 ms constant at 1000 fps and a ~330 ms one at 60 fps, so the same rig
    /// behaved like a different game whenever frames dipped.</summary>
    private const double Tau = 0.15;

    /// <summary>Advance by one frame and return the current song time in ms.</summary>
    public double Update(double frameDeltaSeconds)
    {
        if (!_running || _paused) return _smoothedMs;

        double predicted = _smoothedMs + frameDeltaSeconds * 1000.0;

        // stream finished: GetPlaybackPosition() reports 0 from here on, so raw≈0 reads as a
        // drift of minus the whole song and snaps the clock back to zero EVERY frame — which
        // stalls the last 1.5 s tail that decides GameSession.Over. Free-run instead.
        if (!_player.Playing)
        {
            LastDriftMs = 0;
            _lastUpdateUsec = Godot.Time.GetTicksUsec();
            return _smoothedMs = predicted;
        }

        double raw = RawMs();
        double drift = raw - predicted;
        LastDriftMs = drift;

        if (Math.Abs(drift) > 50.0)
        {
            _smoothedMs = raw;                      // desync — snap (must be free to go backwards)
            SnapCount++;
        }
        else
        {
            // a snapped sample is a resync, not jitter: folding it into the accumulator let a run
            // with three violent resyncs report the same σ as a clean one, hiding the very thing
            // the M0 gate is watching for. Only smoothly-tracked frames feed the statistic.
            _driftSamples++;
            double d1 = drift - _driftMean;
            _driftMean += d1 / _driftSamples;
            _driftM2 += d1 * (drift - _driftMean);

            // gentle correction toward hardware, clamped monotonic: a single negative drift
            // spike used to hand Sweep() a time it had already processed
            double alpha = 1.0 - Math.Exp(-frameDeltaSeconds / Tau);
            _smoothedMs = Math.Max(_smoothedMs, predicted + drift * alpha);
        }
        _lastUpdateUsec = Godot.Time.GetTicksUsec();
        return _smoothedMs;
    }

    public double CurrentMs => _smoothedMs;

    public double NowMs => !_running || _paused ? _smoothedMs
        : _smoothedMs + (Godot.Time.GetTicksUsec() - _lastUpdateUsec) / 1000.0;
}
