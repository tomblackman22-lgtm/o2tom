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
    /// <summary>Practice rate: song time advances at Rate × real time. 1.0 is the real song.
    /// Everything downstream (judgement, scoring, the beat map) works in SONG time and is
    /// untouched by this — the one term that is not song time is the calibration offset, which
    /// is a real-hardware constant and must be scaled at the point of use.</summary>
    double Rate { get; set; }
}

/// <summary>
/// Monotonic clock for keysound-only songs (O2Jam .ojn/.ojm): every sound is *emitted* on this
/// clock, so there is no external track to drift against — internal consistency is what matters.
/// </summary>
public sealed class MonoClock : IClock
{
    // song time = _baseMs banked so far + what the CURRENT rate segment has earned since _epochUsec.
    // Banking on every rate change (and on pause) is what keeps song time monotonic across a
    // change: without it, re-reading elapsed real time at a new rate rewrites the whole past.
    private ulong _epochUsec;
    private double _baseMs;
    private bool _running;
    private bool _paused;
    private double _rate = 1.0;

    public double Rate
    {
        get => _rate;
        set
        {
            double r = Math.Clamp(value, MinRate, MaxRate);
            if (Math.Abs(r - _rate) < 1e-9) return;
            _baseMs = CurrentMs;                       // bank at the OLD rate before switching
            _epochUsec = Godot.Time.GetTicksUsec();
            _rate = r;
        }
    }

    /// <summary>Practice-rate bounds, shared by both clocks and by the key that steps them.</summary>
    public const double MinRate = 0.60, MaxRate = 1.50;

    public void Start() => StartAt(0);

    /// <summary>Start with song time already at <paramref name="ms"/> — a section loop enters two
    /// bars before its start point rather than replaying the ninety seconds in front of it.</summary>
    public void StartAt(double ms)
    {
        _epochUsec = Godot.Time.GetTicksUsec();
        _baseMs = ms;
        _running = true;
        _paused = false;
    }

    public void Stop() => _running = false;

    public void Pause()
    {
        if (_paused || !_running) return;
        _baseMs = CurrentMs;
        _paused = true;
    }

    public void Resume()
    {
        if (!_paused) return;
        _epochUsec = Godot.Time.GetTicksUsec();   // the pause gap earns nothing
        _paused = false;
    }

    public bool Playing => _running;
    public double Update(double frameDeltaSeconds) => CurrentMs;
    public double CurrentMs => !_running ? 0
        : _paused ? _baseMs
        : _baseMs + (Godot.Time.GetTicksUsec() - _epochUsec) / 1000.0 * _rate;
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

    /// <summary>Backing tracks get the rate for free: PitchScale makes the stream itself advance
    /// at rate × real time, and GetPlaybackPosition() is already in stream (= song) time. Only
    /// the two REAL-time terms in RawMs have to be converted.</summary>
    public double Rate
    {
        get => _player.PitchScale;
        set => _player.PitchScale = (float)Math.Clamp(value, MonoClock.MinRate, MonoClock.MaxRate);
    }

    public void Start()
    {
        _player.Play();
        _smoothedMs = RawMs();
        _running = true;
        _lastUpdateUsec = Godot.Time.GetTicksUsec();
        _driftSamples = 0; _driftMean = 0; _driftM2 = 0;
        SnapCount = 0;
    }

    /// <summary>Symmetric with <see cref="Pause"/>, exactly as KeysoundBank.StopAll is. Godot's
    /// Stop() does not reset stream_paused, and Resume() is guarded by `if (!_paused) return` —
    /// so a Stop on a PAUSED clock (which is what Esc and "end song" both do from the pause card)
    /// used to strand the property true with nothing left able to clear it. The shared player then
    /// could not be paused again at all, because set_stream_paused is change-guarded: the next
    /// run booked itself as paused, froze its smoothed time, and jumped forward by the whole
    /// length of the pause on resume.</summary>
    public void Stop()
    {
        _player.Stop();
        _player.StreamPaused = false;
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
        (_player.GetPlaybackPosition()
         + (AudioServer.GetTimeSinceLastMix() - AudioServer.GetOutputLatency()) * _player.PitchScale) * 1000.0;

    /// <summary>Correction time constant (s). Time-based, not per-frame: a fixed 5%-per-frame
    /// correction is a ~20 ms constant at 1000 fps and a ~330 ms one at 60 fps, so the same rig
    /// behaved like a different game whenever frames dipped.</summary>
    private const double Tau = 0.15;

    /// <summary>Advance by one frame and return the current song time in ms.</summary>
    public double Update(double frameDeltaSeconds)
    {
        if (!_running || _paused) return _smoothedMs;

        // the smoothed clock is in SONG time, and a frame of real time is worth rate× that
        double predicted = _smoothedMs + frameDeltaSeconds * 1000.0 * _player.PitchScale;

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
        : _smoothedMs + (Godot.Time.GetTicksUsec() - _lastUpdateUsec) / 1000.0 * _player.PitchScale;
}
