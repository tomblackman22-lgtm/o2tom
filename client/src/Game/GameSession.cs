using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

/// <summary>Keysound wiring for an O2Jam session: sample bank + per-note sounds + BGM schedule.</summary>
public sealed class OjnAudioContext
{
    public required KeysoundBank Bank { get; init; }
    public required Dictionary<ChartNote, KeysoundRef> NoteSounds { get; init; }
    public required List<BgmEvent> Bgm { get; init; }
}

/// <summary>
/// One play-through of one chart. Rendering follows visual-direction §4.1 — an analysis
/// instrument, not a spaceship: [left instrument strip][playfield][right readout], flat `void`
/// background, hairline rules, micro-label-over-value blocks, and the density waveform as the
/// progress bar. The playfield uses the FULL window height (judge line pinned near the bottom)
/// and centres horizontally. All colour/type/spacing through UiTokens.
/// </summary>
public sealed class GameSession
{
    /// <summary>Lanes this session actually plays: the player's key count (3-7). The chart is
    /// folded to match before the session is built, so every draw/input loop runs on this.</summary>
    private readonly int Columns;
    /// <summary>
    /// Scroll rate in pixels per beat, SCALED TO THE FIELD HEIGHT.
    ///
    /// O2Jam ran at a fixed resolution, so "hi-speed" meant a fixed amount of TIME between a note
    /// appearing and reaching the judge line. With a resizable window, a constant px/beat does not:
    /// a taller field makes the same note travel further at the same pixel speed, so it lingers
    /// longer and every note sits further from the line than muscle memory expects at that spot on
    /// screen - which reads as hitting early. Scaling the rate by the field height restores a
    /// constant lead TIME at any window size, which is what the player actually learned.
    ///
    /// Judgement is unaffected either way: it is computed from the clock, never from pixels.
    /// </summary>
    private const float ReferenceJudgeY = 624f;    // the 1280x720 window this was tuned on
    private float PxPerBeat => 130f * (_judgeY / ReferenceJudgeY);
    private const float Gutter = 24f;        // strips dock to the playfield with 24px gutters
    private const float GaugeW = 20f;        // O2Jam-style life gauge right of the notechart
    private const float LeftStripW = 120f;   // §4.1 left instrument strip
    private const float RightBlockW = 240f;  // §4.1 right readout
    /// <summary>A BGM slice this far behind the emission clock is dropped, not played late.</summary>
    private const double StaleMs = 150;

    /// <summary>Lane width from settings (playfield = 7×) — a layout token, not theme property.</summary>
    private float LaneW => (float)Math.Clamp(_settings.LaneWidth, 48, 80);

    public Chart Chart { get; }
    public JudgeEngine Engine { get; }
    public HitRecorder Recorder { get; } = new();
    public ScoreState Score { get; }
    public bool Autoplay { get; }

    /// <summary>
    /// How far AHEAD of the judged clock sound is emitted, in ms — the calibration offset, and
    /// the only thing that moves audio relative to the notechart.
    ///
    /// The clock handed to Update/Press has already had AudioOffsetMs subtracted, so judgement
    /// and the falling notes are both shifted by it. On a MonoClock song (every .ojn and .bms —
    /// i.e. the whole library) the scheduler used to read that same shifted clock, so a note
    /// judged perfect at wall time T+offset also SOUNDED at T+offset: the offset appeared on both
    /// sides and cancelled exactly, and the wizard measured a real number that changed nothing.
    /// Adding it back here emits the sound on the raw wall clock while the notes still fall late
    /// by `offset`, which is what compensates for hardware output latency.
    ///
    /// Defaults to the live setting; Main may set it explicitly. Judgement never reads it.
    /// </summary>
    public double AudioLeadMs { get; init; }

    /// <summary>Practice rate, set live by Main. AudioLeadMs is real hardware ms and everything
    /// it is added to is song ms, so the conversion belongs here rather than at the call site.</summary>
    public double Rate { get; set; } = 1.0;

    /// <summary>Section-loop window in song ms, or −1 when there is no loop. Drawn on the density
    /// bar; the session itself does not enforce it — Main laps the clock.</summary>
    public double LoopFromMs { get; set; } = -1;
    public double LoopToMs { get; set; } = -1;

    private readonly BeatMap _beatMap;
    private readonly Settings _settings;
    private readonly OjnAudioContext? _ojnAudio;
    private SkinAssets _skin;

    /// <summary>Swap the visual theme mid-song (Theme Studio / RebuildSkin) — pure presentation,
    /// judgement untouched.</summary>
    public void SetSkin(SkinAssets skin) => _skin = skin;
    private int _bgmIndex;
    private readonly double[] _keyFlashUntil = new double[JudgeEngine.Columns];
    private readonly bool[] _keyDown = new bool[JudgeEngine.Columns];
    /// <summary>Last sample this column actually played — open2jam replays it for a press with
    /// no note to sound (Render.java nextNoteKey == null; doc §1.4). Without it a lane that has
    /// run out of notes becomes a dead button for the rest of the song.</summary>
    private readonly KeysoundRef?[] _lastSound = new KeysoundRef?[JudgeEngine.Columns];
    private readonly List<(int col, double t0, Color color)> _bursts = new();
    private JudgeEvent? _lastEvent;
    private double _lastEventShownAt;
    private double _songTimeMs = double.MinValue;
    private double _finishedAt = double.MaxValue;
    private int _lastJamCount;
    private double _jamFlashAt = double.MinValue;
    private int _lastCombo;
    private double _comboPopAt = double.MinValue;
    private readonly double _lastNoteTime;
    private readonly float[] _densityCurve;   // signature waveform (§3), computed once
    /// <summary>Her keys, spelled out under the console (kid profiles only) — space-separated,
    /// ONE label per lane and nothing else. Main builds it from `ActiveLayout`, the same array
    /// PlayingInput indexes, so it can never name a key that does nothing; the constructor drops
    /// any string whose label count disagrees with <see cref="Columns"/>.</summary>
    private readonly string _keyHint;

    // draw-loop acceleration: chart order is time-sorted (ChartModel validates), so beats are
    // precomputed once and the leading run of Done notes is skipped via a cursor
    private readonly float[] _headBeats;
    private readonly float[] _tailBeats;
    private int _drawStart;

    // rolling hit-delta ring (~24 samples) feeding the left-strip TIMING readout — display only
    private readonly double[] _deltaRing = new double[24];
    private int _deltaCount, _deltaHead, _deltaSeq;

    // ---- format-once string caches: the HUD redraws at thousands of fps but these strings
    // change a few times a second at most — each rebuilds only when its source value changes ----
    private static readonly string[] TierWords = { "COOL", "GOOD", "BAD", "MISS" }; // (int)JudgementTier order
    private static readonly (string label, JudgementTier tier)[] JudgeRows =
    {
        ("COOL", JudgementTier.Cool), ("GOOD", JudgementTier.Good),
        ("BAD", JudgementTier.Bad), ("MISS", JudgementTier.Miss),
    };
    private readonly string _metaLine;   // constant per session, pre-uppercased
    private readonly string _bpmText;    // BpmMap[0] is constant per chart
    private readonly int[] _countKey = { -1, -1, -1, -1 };
    private readonly string[] _countText = new string[4];
    private int _accKey = -1; private string _accText = "--";
    private int _maxComboKey = -1; private string _maxComboText = "";
    private int _meanKey = -1; private string _meanText = "mean --";
    private double _speedKey = double.NaN; private string _speedText = "";
    private double _rateKey = double.NaN; private string _rateText = "";
    private int _gaugeKey = int.MinValue; private string _gaugeText = "";
    private long _scoreKey = -1; private string _scoreText = "";
    private int _jamKey = -1; private string _jamText = "";
    private long _clockKey = -1; private string _clockText = "";
    private int _comboKey = -1; private string _comboText = "";

    // per-frame layout (set at the top of Draw from the live viewport size)
    private float _w = 1280, _h = 720, _fieldLeft, _judgeY;
    /// <summary>The live accent for THIS frame. It is a pure function of the wall clock, so it
    /// is decided once at the top of Draw and read from here by Draw and DrawHud alike — it used
    /// to be recomputed ~10× a frame (once per pill), at the 1000fps in-song cap.</summary>
    private Color _accent;

    public GameSession(Chart chart, Settings settings, bool autoplay,
        Rank rank = Rank.Normal, OjnAudioContext? ojnAudio = null, SkinAssets? skin = null,
        string keyHint = "")
    {
        Chart = chart;
        _settings = settings;
        Columns = Math.Clamp(settings.Keys, 3, JudgeEngine.Columns);
        // The hint must describe THIS width. Mia is on the NUMPAD at every width (ActiveLayout
        // routes her through DuoRightKeysFor whatever her key count) — she never moves to the
        // letter row — so a string built for another width would name keys that do nothing, the
        // precise failure this hint exists to prevent. One label per lane or it is dropped
        // (showing nothing is the old behaviour; showing a lie is worse). Counted once here,
        // never on the 1000fps draw path.
        _keyHint = keyHint.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == Columns
            ? keyHint
            : "";
        Autoplay = autoplay;
        AudioLeadMs = settings.AudioOffsetMs;   // an `init` set may still override this
        _ojnAudio = ojnAudio;
        _skin = skin ?? SkinAssets.Default();
        _beatMap = chart.BuildBeatMap();
        IJudge judge = settings.JudgeMode == "ms" ? new MsJudge() : new BeatJudge(_beatMap);
        Score = new ScoreState(rank, settings.ParseGaugeMode());
        Engine = new JudgeEngine(chart, judge, Score);
        _lastNoteTime = chart.Notes.Count > 0 ? chart.Notes.Max(n => n.TailT) : 0;
        _densityCurve = ChartAnalysis.DensityCurve(chart);

        _headBeats = new float[chart.Notes.Count];
        _tailBeats = new float[chart.Notes.Count];
        for (int i = 0; i < chart.Notes.Count; i++)
        {
            _headBeats[i] = (float)_beatMap.GetBeat(chart.Notes[i].T);
            _tailBeats[i] = (float)_beatMap.GetBeat(chart.Notes[i].TailT);
        }

        string title = chart.Meta.Title;
        _metaLine = (string.IsNullOrEmpty(chart.Meta.Artist) ? title : $"{title} — {chart.Meta.Artist}")
            .ToUpperInvariant();
        _bpmText = chart.Timing.BpmMap.Count > 0 ? $"BPM {chart.Timing.BpmMap[0].Bpm:F0}" : "";
    }

    public bool Over => Score.RunEnded || (_songTimeMs > _finishedAt);

    /// <summary>Chart end time (ms) — results-screen timeline scaling.</summary>
    public double LastNoteTimeMs => _lastNoteTime;

    public void Update(double judgedTimeMs)
    {
        _songTimeMs = judgedTimeMs;

        if (_ojnAudio is not null)
        {
            // sound is emitted against the JUDGED clock plus the calibration lead — see
            // AudioLeadMs. Judgement below still runs on judgedTimeMs alone.
            double emitTimeMs = judgedTimeMs + AudioLeadMs * Rate;
            List<BgmEvent> bgm = _ojnAudio.Bgm;
            while (_bgmIndex < bgm.Count && bgm[_bgmIndex].TimeMs <= emitTimeMs)
            {
                BgmEvent e = bgm[_bgmIndex++];
                // A stall (GC, texture decode, mid-song skin rebuild, OS swap) leaves every event
                // that came due during it sitting in this queue. Firing them all in one frame is
                // a gunshot AND drains the voice pool, so the next second of real music is stolen
                // too. Anything this far past is gone: skip it. 150ms is well past MISS.
                if (emitTimeMs - e.TimeMs > StaleMs) continue;
                _ojnAudio.Bank.Play(e.SampleId, e.Volume, bgm: true);
            }
        }

        if (Autoplay) AutoplayStep(judgedTimeMs);

        foreach (JudgeEvent e in Engine.Sweep(judgedTimeMs))
            Register(e);

        bool bgmDone = _ojnAudio is null || _bgmIndex >= _ojnAudio.Bgm.Count;
        if (Engine.Finished && bgmDone && _finishedAt == double.MaxValue)
            _finishedAt = judgedTimeMs + (_ojnAudio is null ? 1500 : 3000);
    }

    private void PlayKeysound(ChartNote note)
    {
        if (_ojnAudio is not null && _ojnAudio.NoteSounds.TryGetValue(note, out KeysoundRef sound))
        {
            _lastSound[note.Col] = sound;
            _ojnAudio.Bank.Play(sound.SampleId, sound.Volume);
        }
    }

    public void Press(int col, double judgedTimeMs)
    {
        _keyDown[col] = true;
        _keyFlashUntil[col] = judgedTimeMs + 120;
        PlayNote? upcoming = Engine.PeekNext(col);
        if (upcoming is not null && upcoming.State == NoteState.NotJudged)
            PlayKeysound(upcoming.Chart);
        else if (_lastSound[col] is { } echo)
            _ojnAudio?.Bank.Play(echo.SampleId, echo.Volume);   // the key always makes a noise
        JudgeEvent? e = Engine.Press(col, judgedTimeMs);
        if (e.HasValue) Register(e.Value);
    }

    public void Release(int col, double judgedTimeMs)
    {
        _keyDown[col] = false;
        _keyFlashUntil[col] = Math.Max(_keyFlashUntil[col], judgedTimeMs + UiTokens.Instant);
        JudgeEvent? e = Engine.Release(col, judgedTimeMs);
        if (e.HasValue) Register(e.Value);
    }

    private void Register(JudgeEvent e)
    {
        Recorder.Add(e);
        _lastEvent = e;
        _lastEventShownAt = _songTimeMs;
        if (!double.IsNaN(e.DeltaMs))
        {
            _deltaRing[_deltaHead] = Math.Clamp(e.DeltaMs, -60, 60);
            _deltaHead = (_deltaHead + 1) % _deltaRing.Length;
            if (_deltaCount < _deltaRing.Length) _deltaCount++;
            _deltaSeq++;   // invalidates the cached TIMING mean text
        }
        if (e.Tier is JudgementTier.Cool or JudgementTier.Good && !double.IsNaN(e.DeltaMs))
            _bursts.Add((e.Column, e.SongTimeMs, TierColor(e.Tier)));
        if (Score.JamCount > _lastJamCount) _jamFlashAt = _songTimeMs;
        _lastJamCount = Score.JamCount;
        if (Score.Combo > _lastCombo) _comboPopAt = _songTimeMs;
        _lastCombo = Score.Combo;
    }

    private void AutoplayStep(double t)
    {
        // per-column cursor walk (PeekNext = earliest non-Done note) instead of scanning the
        // whole chart every frame. Judged times are identical; a due LN tail just releases in
        // the same frame as its press instead of the next.
        for (int col = 0; col < Columns; col++)
        {
            while (Engine.PeekNext(col) is { } note)
            {
                if (note.State == NoteState.NotJudged && note.Chart.T <= t)
                {
                    PlayKeysound(note.Chart);
                    JudgeEvent? e = Engine.Press(col, note.Chart.T);
                    if (e.HasValue) Register(e.Value);
                    _keyFlashUntil[col] = t + 100;
                    if (note.State == NoteState.NotJudged) break; // engine refused — never spin
                }
                else if (note.State == NoteState.Holding && note.Chart.TailT <= t)
                {
                    JudgeEvent? e = Engine.Release(col, note.Chart.TailT);
                    if (e.HasValue) Register(e.Value);
                    if (note.State == NoteState.Holding) break;
                }
                else break;
            }
        }
    }

    // ---------------------------------------------------------------- drawing

    private static readonly Color MiaSoft = new("FF9ED9");
    private static readonly Color MiaDeep = new("F45FBE");

    /// <summary>THE hardcoded live accent (Tom's rule: the base UI never changes with themes —
    /// only combo + judgement do). Tom's profile: the RGB look he chose — a slow hue-cycle,
    /// slightly desaturated so it reads as light, not paint. Mia's profile: pink, breathing
    /// gently between soft and deep instead of cycling hue.</summary>
    private static Color Accent(float offset = 0f)
    {
        if (Settings.IsMia)
        {
            float breathe = 0.5f + 0.5f * MathF.Sin(Time.GetTicksMsec() % 4000 / 4000f * MathF.Tau + offset);
            return MiaSoft.Lerp(MiaDeep, breathe);
        }
        float h = (Time.GetTicksMsec() % 8000 / 8000f + offset) % 1f;
        return Color.FromHsv(h, 0.62f, 1f);
    }

    /// <summary>Life-gauge ladder: healthy → warning → critical. Fixed UI, not theme.
    /// The three steps are separated by LUMINANCE, not hue alone: the old #57E389 measured 0.587
    /// against amber's 0.581 — 1.01:1, so the healthy→warning step carried no brightness signal
    /// at all and deuteranopia collapsed both to one yellow. Healthy is now the recessive dark
    /// green (L 0.26) and the bar brightens as it drops, which is the direction the eye should
    /// be pulled anyway.</summary>
    private static readonly Color GaugeGood = new("2FA85E");
    private static readonly Color GaugeWarn = new("F5C211");
    private static readonly Color GaugeCritical = new("ED333B");

    // Mia extras: sparkle-star hit bursts + a unicorn perched on the life gauge.
    // FAILURES are cached alongside the successes: Draw asks for these every frame, so a
    // missing file would otherwise cost a File.Exists per frame and a corrupt one a full
    // image decode per frame — permanent stutter at the 1000fps in-song cap.
    private static readonly Dictionary<string, Texture2D?> _miaArt = new();

    private static Texture2D? MiaTex(string file)
    {
        if (_miaArt.TryGetValue(file, out Texture2D? cached)) return cached;
        string path = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", file);
        Texture2D? tex = null;
        if (File.Exists(path))
        {
            Image img = Image.LoadFromFile(path);
            if (img is not null) tex = ImageTexture.CreateFromImage(img);
        }
        _miaArt[file] = tex;
        return tex;
    }

    /// <summary>Hardcoded tier palette — part of the fixed UI, not the theme.</summary>
    private static Color TierColor(JudgementTier tier) => UiTokens.Judge[(int)tier];


    /// <summary>Call-site compatibility only: the font argument was never used — every string
    /// here takes its face from UiTokens, exactly as DuoSession.Draw does. Delete once Main
    /// stops passing it.</summary>
    public void Draw(CanvasItem c, Font font) => Draw(c);

    public void Draw(CanvasItem c)
    {
        if (_songTimeMs == double.MinValue) return;

        // live layout from the actual viewport — full height playfield, centred
        Vector2 vp = c.GetViewportRect().Size;
        _w = vp.X; _h = vp.Y;
        _judgeY = _h - 96;
        float fieldW = LaneW * Columns;
        _fieldLeft = (_w - fieldW) / 2f;
        _accent = Accent();          // once per frame — see the field's note

        double t = _songTimeMs;
        double songBeat = _beatMap.GetBeat(t);
        float beatPulse = 1f - (float)(songBeat - Math.Floor(songBeat));

        // background: flat void, HARDCODED — themes never touch the base UI (Tom's rule)
        c.DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void);

        // lanes: PITCH BLACK, all seven identical (Tom's rule — nothing visible behind the
        // notes; no raised thumb lane), 1px `rule` dividers only. The field ENDS at the judge
        // line (as duo does): below the line there is visibly nowhere for the eye to follow a
        // note into, so it stays on the target instead of drifting late.
        float fieldH = _judgeY + 2;
        c.DrawRect(new Rect2(_fieldLeft, 0, fieldW, fieldH), Colors.Black);
        for (int i = 1; i < Columns; i++)
            c.DrawRect(new Rect2(_fieldLeft + i * LaneW, 0, 1, fieldH), UiTokens.Rule);

        // rails: hardcoded 2px accent hairlines framing field + life gauge (O2Jam-style frame)
        Color accent = _accent;
        c.DrawRect(new Rect2(_fieldLeft - 2, 0, 2, fieldH), accent with { A = 0.8f });
        c.DrawRect(new Rect2(_fieldLeft + fieldW + GaugeW + 6, 0, 2, fieldH), accent with { A = 0.8f });

        // life gauge: RIGHT of the notechart, O2Jam feel — segmented vertical bar filling
        // bottom-up, green when healthy → amber → red when critical, pulsing tip segment.
        // practice mode shows the jam bar in the live accent instead.
        {
            bool practice = Score.GaugeMode == Core.GaugeMode.Practice;
            float frac = practice
                ? Score.JamBar / (float)ScoreState.JamBarLimit
                : Score.Life / (float)Score.MaxLife;
            frac = Math.Clamp(frac, 0f, 1f);
            float gx = _fieldLeft + fieldW + 4;
            float gh = _judgeY + 2;
            c.DrawRect(new Rect2(gx, 0, GaugeW, gh), UiTokens.Raise);
            const int segs = 28;
            float segH = (gh - (segs - 1) * 2f) / segs;
            int lit = (int)MathF.Round(frac * segs);
            Color gaugeCol = practice ? accent
                : frac > 0.50f ? GaugeGood
                : frac > 0.25f ? GaugeWarn
                : GaugeCritical;
            for (int s = 0; s < lit; s++)
            {
                float sy = gh - (s + 1) * segH - s * 2f;
                bool tip = s == lit - 1;
                float a = tip ? 0.55f + 0.45f * beatPulse * beatPulse : 0.9f;
                c.DrawRect(new Rect2(gx + 1, sy, GaugeW - 2, segH), gaugeCol with { A = a });
            }

            // the two thresholds, marked ON the bar and drawn OVER the fill: "about to die" is a
            // line the level passes, not a hue you have to name in the far right of your vision
            c.DrawRect(new Rect2(gx, gh - gh * 0.50f, GaugeW, 1), UiTokens.Rule);
            c.DrawRect(new Rect2(gx, gh - gh * 0.25f, GaugeW, 1), UiTokens.Rule);

            // Mia: her unicorn keeps watch from the top of the gauge
            if (Settings.IsMia && MiaTex("unicorn.png") is { } uni)
                c.DrawTextureRect(uni, new Rect2(gx + GaugeW / 2 - 22, 4, 44, 44), false);
        }

        // key beams REMOVED (Tom's rule): no lane backlight on keypress — the field stays
        // pitch black; the hit burst at the judge line is the only press feedback

        // progress lives in the right readout block (waveform sparkline) — nothing on the field

        // notes — flat skin textures, 20px tall. Notes are time-sorted, so the leading Done
        // run is skipped once via _drawStart, per-note beats come from the precomputed arrays,
        // and the loop breaks at the first RAW off-screen-top head (before the Holding override):
        // every later note is further in the future, so higher still, and LN tails sit at or
        // above their heads. Holding LNs have past-time heads and sit before the break point.
        IReadOnlyList<PlayNote> all = Engine.AllNotes;
        while (_drawStart < all.Count && all[_drawStart].State == NoteState.Done) _drawStart++;
        for (int i = _drawStart; i < all.Count; i++)
        {
            PlayNote note = all[i];
            if (note.State == NoteState.Done) continue;
            int col = note.Chart.Col;
            float x = _fieldLeft + col * LaneW + 4;
            float w = LaneW - 8;
            // colour by class AT THIS WIDTH, not by raw column: the palette is laid out for the
            // 7-key hand, so indexing it directly puts the gold thumb note on J at 6 keys and on
            // K at 4. At 7 keys NoteFor is the classic array lookup, unchanged.
            Texture2D noteTex = _skin.NoteFor(Columns, col);

            float headY = BeatToY(_headBeats[i], songBeat);
            if (headY < -60) break;
            // the play area ENDS at the hit bar: a note slides onto the bar and is gone once it
            // has fully crossed. Nothing is ever drawn past it (it used to fall on for another
            // 156px across the key console), and long-note bodies are clipped to the line.
            if (note.Chart.IsLong)
            {
                float tailY = BeatToY(_tailBeats[i], songBeat);
                if (tailY - 20 > _judgeY) continue;      // whole hold has passed the bar
                if (note.State == NoteState.Holding) headY = _judgeY;
                // full note width — head, body and tail read as ONE continuous bar
                float bodyBottom = Math.Min(headY, _judgeY);
                if (bodyBottom > tailY)
                    c.DrawTextureRect(_skin.LnBodyFor(Columns, col),
                        new Rect2(x, tailY, w, Math.Max(4, bodyBottom - tailY)), false);
                c.DrawTextureRect(noteTex, new Rect2(x, tailY - 20, w, 20), false);
                if (note.State != NoteState.Holding && headY - 20 <= _judgeY)
                    c.DrawTextureRect(noteTex, new Rect2(x, headY - 20, w, 20), false);
            }
            else
            {
                if (headY - 20 > _judgeY) continue;      // fully past the bar → gone
                c.DrawTextureRect(noteTex, new Rect2(x, headY - 20, w, 20), false);
            }
        }

        // ---- O2Jam's hit structure, which is two things and not one (same as duo):
        //   1. the JUDGEMENT LINE — bright, thin, unmistakable. Notes land on it and vanish;
        //      it is the only thing the eye should time against. Drawn AFTER the notes so a
        //      note crossing it passes underneath.
        //   2. the KEY CONSOLE — a separate, recessed panel BELOW a gap, showing keys down.
        // Merging them into one thick plate drags the eye into the middle of the block and
        // throws the timing off, which is exactly what used to happen here.
        {
            const float panelGap = 6f;
            const float panelH = 16f;
            c.DrawRect(new Rect2(_fieldLeft, _judgeY - 2, fieldW, 4),
                accent with { A = 0.7f + 0.3f * beatPulse * beatPulse });
            // a soft underglow gives the line body without thickening the target
            c.DrawRect(new Rect2(_fieldLeft, _judgeY + 2, fieldW, 2), accent with { A = 0.22f });

            float panelY = _judgeY + panelGap;
            c.DrawRect(new Rect2(_fieldLeft, panelY, fieldW, panelH), UiTokens.Raise);
            for (int i = 1; i < Columns; i++)
                c.DrawRect(new Rect2(_fieldLeft + i * LaneW, panelY, 1, panelH), UiTokens.Rule);
            for (int col = 0; col < Columns; col++)
            {
                if (!_keyDown[col] && _keyFlashUntil[col] <= t) continue;
                c.DrawRect(new Rect2(_fieldLeft + col * LaneW + 1, panelY + 1, LaneW - 2, panelH - 2),
                    accent with { A = 0.55f });
            }

            // Duo prints each side's keys under its console (DuoSession) because someone is
            // sitting next to her; solo is the mode she plays ALONE, and her layout moves with
            // the key width, so the field has to say it. Kid profiles only — Tom's stays clean.
            if (Settings.IsMia && _keyHint.Length > 0)
                c.DrawString(UiTokens.Data_, new Vector2(_fieldLeft, panelY + panelH + 18), _keyHint,
                    HorizontalAlignment.Center, (int)fieldW, UiTokens.MicroFor, UiTokens.MutedFor);
        }

        // hit bursts — small, brief soft disc; single pass, no core, no sparks. Quick lifetime,
        // fast deceleration and squared fade keep them per-hit crisp in streams.
        // Mia's profile: sparkle stars in pink, spinning gently as they fade.
        // Stale entries are always a (near-)prefix — trim from the front, no closure alloc.
        int staleBursts = 0;
        while (staleBursts < _bursts.Count && t - _bursts[staleBursts].t0 > UiTokens.Quick) staleBursts++;
        if (staleBursts > 0) _bursts.RemoveRange(0, staleBursts);
        Texture2D? star = Settings.IsMia ? MiaTex("star.png") : null;
        foreach ((int col, double t0, Color color) in _bursts)
        {
            float age = (float)((t - t0) / UiTokens.Quick);
            if (age is < 0 or > 1) continue;
            float ease = 1f - (1f - age) * (1f - age);
            float size = 24 + 28 * ease;
            float cx = _fieldLeft + col * LaneW + LaneW / 2;
            if (star is not null)
            {
                c.DrawSetTransformMatrix(new Transform2D(age * 0.9f, new Vector2(cx, _judgeY)));
                c.DrawTextureRect(star, new Rect2(-size / 2, -size / 2, size, size), false,
                    UiTokens.Pink with { A = 0.85f * (1 - age) });
                c.DrawSetTransformMatrix(Transform2D.Identity);
            }
            else
            {
                c.DrawTextureRect(_skin.HitBurst,
                    new Rect2(cx - size / 2, _judgeY - size / 2, size, size), false,
                    color with { A = 0.7f * (1 - age) * (1 - age) });
            }
        }

        DrawHud(c, t);
    }

    private float BeatToY(double noteBeat, double songBeat) =>
        (float)(_judgeY - (noteBeat - songBeat) * PxPerBeat * _settings.HiSpeed);

    private void DrawHud(CanvasItem c, double t)
    {
        ThemeProfile prof = _settings.GameTheme;
        float fieldW = LaneW * Columns;
        // the HUD scale slider drives everything in both strips; readable results-screen-like
        // sizes by default (Tom: the in-song stats were far too small)
        float hs = (float)Math.Clamp(prof.HudScale, 0.7, 1.6);
        int szLabel = (int)(UiTokens.Body * hs);            // judgement rows / jam
        // micro-labels (stay label-sized) — MicroFor is 10 for Tom and 15 for a kid profile, so
        // this is identical on Tom's screen and readable on Mia's, where HITS and STREAK are the
        // only two words on the whole strip
        int szMicro = (int)(UiTokens.MicroFor * hs);
        int szAcc = (int)(34 * hs);                          // accuracy hero value
        int szScore = (int)(UiTokens.JudgementSize * hs);   // score value
        int szData = (int)(UiTokens.Data * hs);              // secondary readouts
        // The field is window-centred but the composition is NOT symmetric: the life gauge and
        // its rail eat ~26px on the right only, and the right block is twice the left strip. So
        // each strip is docked to the edge of what it must clear and sized to the room that
        // actually exists there — never to `RightBlockW * hs` pushed back off the window edge,
        // which is what used to print SCORE, JAM and the waveform straight over the gauge, the
        // rail and Mia's unicorn at 1280 wide with the slider up at 1.6.
        float leftEdge = _fieldLeft - Gutter;
        float rightEdge = _fieldLeft + fieldW + GaugeW + 8 + Gutter;
        float stripW = Math.Min(LeftStripW * hs, Math.Max(96f, leftEdge - 8));
        float blockW = Math.Min(RightBlockW * hs, Math.Max(160f, _w - 8 - rightEdge));
        float leftX = leftEdge - stripW;
        float rightX = rightEdge;
        Font data = UiTokens.Data_;

        // ---- header: one muted line at the very top (y=20 — shared baseline with the
        // fps/drift debug row so the fragments read as one line) ----
        // AUTOPLAY says the run is not real and will not be recorded, so it gets duo's treatment
        // (DuoSession.DrawSpine): body size, in `signal`, CENTRED OVER THE FIELD. At micro on the
        // y=20 baseline it read as the fourth field of `fps 1000 drift -0.5ms sigma 3.97ms`. The
        // top of the field is dead space — the notes are hundreds of px below — and it vanishes
        // the moment autoplay is off.
        if (Autoplay)
            c.DrawString(data, new Vector2(_fieldLeft, 40), "AUTOPLAY",
                HorizontalAlignment.Center, (int)fieldW, UiTokens.Body, UiTokens.Signal);
        if (_metaLine.Length > 0)
            c.DrawString(data, new Vector2(leftX, 20), _metaLine,
                HorizontalAlignment.Right, (int)(rightX + blockW - leftX), UiTokens.Micro, UiTokens.Muted);

        // ---- left instrument strip. Tom gets the full lab readout; Mia gets three items from
        // the same Score object — what she got RIGHT and her best streak. No MISS column, no
        // accuracy, no timing mean, no life percentage: nothing on her screen measures how
        // badly she is doing. Display only — the engine still counts every tier, so judgement
        // semantics are untouched, and Tom's strip is bit-identical inside the else. ----
        if (Settings.IsMia)
        {
            c.DrawString(data, new Vector2(leftX, 64), "HITS",
                HorizontalAlignment.Left, -1, szMicro, UiTokens.MutedFor);
            for (int i = 0; i < 2; i++)   // COOL and GOOD only
            {
                int n = Score.CountOf(JudgeRows[i].tier);
                if (n != _countKey[i]) { _countKey[i] = n; _countText[i] = $"{n}"; }
                float rowBase = MathF.Round(64 + (36 + i * 34) * hs);
                c.DrawString(data, new Vector2(leftX, rowBase), JudgeRows[i].label,
                    HorizontalAlignment.Left, -1, szLabel, UiTokens.Judge[(int)JudgeRows[i].tier]);
                c.DrawString(data, new Vector2(leftX, rowBase), _countText[i],
                    HorizontalAlignment.Right, (int)stripW, szLabel, UiTokens.Text);
            }
            c.DrawString(data, new Vector2(leftX, MathF.Round(64 + 116 * hs)), "STREAK",
                HorizontalAlignment.Left, -1, szMicro, UiTokens.MutedFor);
            if (Score.MaxCombo != _maxComboKey) { _maxComboKey = Score.MaxCombo; _maxComboText = $"{_maxComboKey}"; }
            c.DrawString(UiTokens.Display, new Vector2(leftX, MathF.Round(64 + 160 * hs)), _maxComboText,
                HorizontalAlignment.Left, -1, szAcc, _accent);
            // the gauge readout is the unicorn perched on the bar itself — no LIFE%, no JAM text
        }
        else
        {
            // judgement counts + share bars, hairline-separated rows; opens with a section
            // micro-label on the shared y=64 line like the right block
            c.DrawString(data, new Vector2(leftX, 64), "JUDGEMENT",
                HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
            float rowH = 40 * hs;
            float ly = MathF.Round(64 + 16 * hs);
            for (int i = 0; i < JudgeRows.Length; i++)
            {
                int n = Score.CountOf(JudgeRows[i].tier);
                if (n != _countKey[i]) { _countKey[i] = n; _countText[i] = $"{n}"; }
                float rowBase = MathF.Round(ly + 22 * hs);
                c.DrawString(data, new Vector2(leftX, rowBase), JudgeRows[i].label,
                    HorizontalAlignment.Left, -1, szLabel, UiTokens.Judge[(int)JudgeRows[i].tier]);
                c.DrawString(data, new Vector2(leftX, rowBase), _countText[i],
                    HorizontalAlignment.Right, (int)stripW, szLabel, UiTokens.Text);
                // 2px proportional share bar on a 1px rule track (track doubles as the row divider)
                float barY = MathF.Round(ly + 30 * hs);
                c.DrawRect(new Rect2(leftX, barY, stripW, 1), UiTokens.Rule);
                if (Score.TotalJudged > 0)
                    c.DrawRect(new Rect2(leftX, barY - 1, stripW * n / Score.TotalJudged, 2),
                        UiTokens.Judge[(int)JudgeRows[i].tier] with { A = 0.8f });
                ly = MathF.Round(ly + rowH);
            }
            ly = MathF.Round(ly + 16 * hs);
            c.DrawString(data, new Vector2(leftX, ly), "ACCURACY",
                HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
            if (Score.TotalJudged != _accKey)
            {
                _accKey = Score.TotalJudged;
                _accText = _accKey > 0
                    ? $"{(Score.CountOf(JudgementTier.Cool) + Score.CountOf(JudgementTier.Good) * 0.5) / _accKey * 100:F1}%"
                    : "--";
            }
            c.DrawString(UiTokens.Display, new Vector2(leftX, MathF.Round(ly + 40 * hs)), _accText,
                HorizontalAlignment.Left, -1, szAcc, UiTokens.Text);
            if (Score.MaxCombo != _maxComboKey) { _maxComboKey = Score.MaxCombo; _maxComboText = $"MAX {_maxComboKey}"; }
            c.DrawString(data, new Vector2(leftX, MathF.Round(ly + 66 * hs)), _maxComboText,
                HorizontalAlignment.Left, -1, szData, UiTokens.Text);
            ly = MathF.Round(ly + 90 * hs);

            // PILLS — O2Jam BAD-saver stock: filled squares in the live accent, empties in rule
            c.DrawString(data, new Vector2(leftX, ly), "PILLS",
                HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
            float pill = 8 * hs;
            for (int i = 0; i < ScoreState.MaxPills; i++)
                c.DrawRect(new Rect2(leftX + i * (pill + 4), MathF.Round(ly + 8 * hs), pill, pill),
                    i < Score.Pills ? _accent : UiTokens.Rule);
            ly = MathF.Round(ly + 8 * hs + pill + 28 * hs);

            // TIMING — ±60ms scale, centre notch, mark at the rolling mean of recent hit deltas
            c.DrawString(data, new Vector2(leftX, ly), "TIMING",
                HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
            float scaleY = MathF.Round(ly + 14 * hs);
            c.DrawRect(new Rect2(leftX, scaleY, stripW, 1), UiTokens.Rule);
            c.DrawRect(new Rect2(leftX + stripW / 2f, scaleY - 3, 1, 7), UiTokens.Muted);
            if (_deltaCount > 0)
            {
                double mean = 0;
                for (int i = 0; i < _deltaCount; i++) mean += _deltaRing[i];
                mean /= _deltaCount;
                float mx = leftX + stripW / 2f + (float)(mean / 60.0) * (stripW / 2f);
                mx = Math.Clamp(mx, leftX + 1, leftX + stripW - 1);
                c.DrawRect(new Rect2(mx - 1, scaleY - 4, 2, 9), _accent);
                if (_deltaSeq != _meanKey) { _meanKey = _deltaSeq; _meanText = $"mean {mean:+0.0;-0.0}ms"; }
            }
            c.DrawString(data, new Vector2(leftX, MathF.Round(scaleY + 22 * hs)), _meanText,
                HorizontalAlignment.Left, -1, szData, UiTokens.Text);
            ly = MathF.Round(scaleY + 34 * hs);

            // strip footer: speed + gauge readouts under a hairline
            UiKit.Hairline(c, leftX, ly, stripW);
            if (_settings.HiSpeed != _speedKey) { _speedKey = _settings.HiSpeed; _speedText = $"SPEED {_speedKey:F1}×"; }
            c.DrawString(data, new Vector2(leftX, MathF.Round(ly + 18 * hs)), _speedText,
                HorizontalAlignment.Left, -1, szData, UiTokens.Text);
            // a practice rate is drawn in the ACCENT and never hidden: a rate you forgot you set
            // is a corrupted practice session, and every number on this screen would be a lie
            if (Math.Abs(Rate - 1.0) > 0.001)
            {
                if (Rate != _rateKey) { _rateKey = Rate; _rateText = $"RATE {_rateKey:0.00}×"; }
                c.DrawString(data, new Vector2(leftX + stripW, MathF.Round(ly + 18 * hs)), _rateText,
                    HorizontalAlignment.Right, -1, szData, _accent);
            }
            bool practiceHud = Score.GaugeMode == Core.GaugeMode.Practice;
            int gaugeNow = practiceHud ? Score.JamBar : (int)Math.Round(Score.Life * 100.0 / Score.MaxLife);
            if (gaugeNow != _gaugeKey)
            {
                _gaugeKey = gaugeNow;
                _gaugeText = practiceHud ? $"JAM {gaugeNow}/{ScoreState.JamBarLimit}" : $"LIFE {gaugeNow}%";
            }
            c.DrawString(data, new Vector2(leftX, MathF.Round(ly + 36 * hs)), _gaugeText,
                HorizontalAlignment.Left, -1, szData, UiTokens.Text);
        }

        // ---- right readout: score / jam / progress — the ONLY progress + jam readout ----
        c.DrawString(data, new Vector2(rightX, 64), "SCORE",
            HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
        if (Score.Score != _scoreKey) { _scoreKey = Score.Score; _scoreText = $"{_scoreKey}"; }
        c.DrawString(UiTokens.Display, new Vector2(rightX, MathF.Round(64 + 52 * hs)), _scoreText,
            HorizontalAlignment.Right, (int)blockW, szScore,
            Autoplay ? UiTokens.Muted : UiTokens.Text);

        double jamAge = t - _jamFlashAt;
        Color jamCol = jamAge >= 0 && jamAge < UiTokens.Base ? _accent : UiTokens.Text;
        float jamY = MathF.Round(64 + 88 * hs);
        c.DrawString(data, new Vector2(rightX, jamY), "JAM",
            HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
        if (Score.JamCount != _jamKey) { _jamKey = Score.JamCount; _jamText = $"×{_jamKey}"; }
        c.DrawString(data, new Vector2(rightX, jamY), _jamText,
            HorizontalAlignment.Right, (int)blockW, szLabel, jamCol);

        // the classic O2Jam jam bar — 3px accent fill over a rule track, live fraction;
        // a completed jam drains from full over Quick (anchored on _jamFlashAt) instead of
        // teleporting to empty in one frame
        float jamBarY = MathF.Round(jamY + 10 * hs);
        c.DrawRect(new Rect2(rightX, jamBarY, blockW, 3), UiTokens.Rule);
        float jamFrac = Math.Clamp(Score.JamBar / (float)ScoreState.JamBarLimit, 0f, 1f);
        float drawFrac = jamAge >= 0 && jamAge < UiTokens.Quick
            ? Mathf.Lerp(1f, jamFrac, (float)(jamAge / UiTokens.Quick)) : jamFrac;
        if (drawFrac > 0)
            c.DrawRect(new Rect2(rightX, jamBarY, blockW * drawFrac, 3), _accent);

        c.DrawRect(new Rect2(rightX, MathF.Round(jamBarY + 16 * hs), blockW, 1), UiTokens.Rule);

        // density waveform sparkline — the ONLY progress display — with a 1px playhead
        float waveY = MathF.Round(jamBarY + 26 * hs);
        float waveH = 48 * hs;
        if (_lastNoteTime > 0)
        {
            float playedFrac = (float)Math.Clamp(t / _lastNoteTime, 0, 1);
            UiKit.Waveform(c, new Rect2(rightX, waveY, blockW, waveH), _densityCurve, playedFrac,
                played: _accent);
            c.DrawRect(new Rect2(Math.Min(rightX + blockW * playedFrac, rightX + blockW - 1),
                waveY, 1, waveH), UiTokens.Text);
            // section loop: two verticals and a rule between them, on the bar that already shows
            // where you are — the drill window has to be visible from the seat, not remembered
            if (LoopFromMs >= 0 && LoopToMs > LoopFromMs)
            {
                float ax = rightX + blockW * (float)Math.Clamp(LoopFromMs / _lastNoteTime, 0, 1);
                float bx = rightX + blockW * (float)Math.Clamp(LoopToMs / _lastNoteTime, 0, 1);
                c.DrawRect(new Rect2(ax, waveY, 1, waveH), _accent);
                c.DrawRect(new Rect2(bx, waveY, 1, waveH), _accent);
                c.DrawRect(new Rect2(ax, waveY + waveH, Math.Max(1f, bx - ax), 1), _accent);
            }
            int cur = (int)Math.Clamp(t / 1000, 0, _lastNoteTime / 1000);
            int total = (int)(_lastNoteTime / 1000);
            float pct = (float)Math.Clamp(t / _lastNoteTime * 100, 0, 100);
            long clockKey = (long)cur * 1000 + (long)MathF.Round(pct);
            if (clockKey != _clockKey)
            {
                _clockKey = clockKey;
                _clockText = $"{pct:F0}%  {cur / 60}:{cur % 60:D2} / {total / 60}:{total % 60:D2}";
            }
            c.DrawString(data, new Vector2(rightX, MathF.Round(waveY + waveH + 20 * hs)), _clockText,
                HorizontalAlignment.Right, (int)blockW, szData, UiTokens.Muted);
        }
        if (_bpmText.Length > 0)
            c.DrawString(data, new Vector2(rightX, MathF.Round(waveY + waveH + 40 * hs)), _bpmText,
                HorizontalAlignment.Right, (int)blockW, szData, UiTokens.Muted);

        // ---- combo: numbers ONLY (no wording), rendered by the selected style from the
        // 100-entry gallery (ComboStyles). The position slider's FULL ±300 range maps across
        // the combo band (15–30% height), so every step visibly moves it ----
        float comboY = Mathf.Lerp(_h * 0.15f, _h * 0.30f, ((float)prof.ComboY + 300f) / 600f);
        ComboStyles.ComboStyle comboStyle = ComboStyles.Get(prof.ComboStyle);
        if (Score.Combo > 1)
        {
            double comboAge = t - _comboPopAt;
            float punch = comboAge >= 0 && comboAge < UiTokens.Instant
                ? 1f - (float)(comboAge / UiTokens.Instant) : 0f;
            double jAge = t - _jamFlashAt;
            float jamBoost = jAge >= 0 && jAge < UiTokens.Quick
                ? 1f - (float)(jAge / UiTokens.Quick) : 0f;
            // clamp the GLYPH to the field: the combo is centred on `LaneW * Columns`, which is
            // only ~204px at 3 keys, and Mia's profile ships ComboScale 1.3 — unclamped, her
            // digits cross the right rail onto the life gauge and her unicorn. The combo VALUE
            // is untouched (full count, owner ruling §3.1); this bounds size only, and at 7 keys
            // the cap (476 × 0.62 = 295) is far above 120 × 1.3, so Tom's field is unchanged.
            float sizePx = MathF.Min(UiTokens.ComboSize * (float)prof.ComboScale, fieldW * 0.62f);
            float alpha = Math.Min(1f, (float)prof.ComboOpacity + 0.20f * punch);
            // Full combo count by owner ruling: O2Jam's authentic readout is Combo − 1 (docs §3.1,
            // threshold 2 kept), but a number one behind the hit you just made reads as a bug, and
            // solo must agree with duo — both are on screen at once in 2-player. Do NOT "restore"
            // the −1: the doc marks it DOCUMENTED BUT DELIBERATELY NOT REPLICATED. Text is cached
            // per distinct combo so the hot draw path does no per-frame string allocation.
            if (Score.Combo != _comboKey) { _comboKey = Score.Combo; _comboText = $"{_comboKey}"; }
            ComboStyles.Draw(c, comboStyle, _comboText,
                new Vector2(_fieldLeft + fieldW / 2f, comboY - sizePx * 0.36f),
                sizePx, alpha, Score.JamCount, punch, jamBoost);
        }

        // ---- judgement: uppercase word in the combo style's face AND colour scheme (they
        // always match; MISS keeps the universal red). Full slider range maps across the
        // judgement band (33–46% height) ----
        float judgeTextY = Mathf.Lerp(_h * 0.33f, _h * 0.46f, ((float)prof.JudgeY + 300f) / 600f);
        double showAge = t - _lastEventShownAt;
        if (_lastEvent.HasValue && showAge < UiTokens.Quick + UiTokens.Base)
        {
            JudgeEvent e = _lastEvent.Value;
            // one shared fade for word + tick: hold, then a fast squared tail — spends almost
            // no time translucent (anti-ghost) but never pops off in a single frame
            float alpha = showAge <= UiTokens.Quick + 0.6f * UiTokens.Base
                ? 1f
                : 1f - (float)((showAge - UiTokens.Quick - 0.6f * UiTokens.Base) / (0.4f * UiTokens.Base));
            alpha *= alpha;
            // per-hit punch so a run of identical judgements re-articulates instead of freezing
            float wp = showAge < UiTokens.Instant ? 1f - (float)(showAge / UiTokens.Instant) : 0f;
            // word colour comes from the combo style's scheme so the pair always match;
            // the tick below keeps the theme tier colour (that carries the timing info)
            Color wordCol = ComboStyles.WordColor(comboStyle, Score.JamCount, e.Tier);
            Color tierCol = UiTokens.Judge[(int)e.Tier];
            // judgement size slider mirrors the combo one (JudgeScale 0.5–2.0)
            float judgePx = UiTokens.JudgementSize * (float)prof.JudgeScale;
            ComboStyles.DrawWord(c, comboStyle, TierWords[(int)e.Tier],
                new Vector2(_fieldLeft + fieldW / 2f, judgeTextY - judgePx * 0.36f),
                judgePx, wordCol with { A = alpha }, punch: wp * wp);

            // timing-deviation tick: 60px scale, centre notch, 2px mark at the hit's early/late delta
            if (!double.IsNaN(e.DeltaMs))
            {
                float cx = _fieldLeft + fieldW / 2f;
                float ty = judgeTextY + 16 + Math.Max(0, judgePx - UiTokens.JudgementSize) * 0.5f;
                c.DrawRect(new Rect2(cx - 30, ty, 60, 1), UiTokens.Rule with { A = alpha });
                c.DrawRect(new Rect2(cx, ty - 3, 1, 7), UiTokens.Muted with { A = alpha });
                float dx = (float)Math.Clamp(e.DeltaMs, -120, 120) / 120f * 30f;
                c.DrawRect(new Rect2(cx + dx - 1, ty - 4, 2, 9), tierCol with { A = alpha });
            }
        }

        DrawShortcuts(c, t);
    }

    /// <summary>Shortcuts legend, bottom-right: plain 10px muted rows — fades after the intro;
    /// the pause overlay carries the keys after that.</summary>
    private static readonly (string key, string what)[] Shortcuts =
    {
        ("= / −", "speed"),
        ("↑ / ↓", "volume"),
        ("[ ]", "combo style"),
        ("F2", "theme studio"),
        ("Ctrl", "pause"),
        ("R", "restart"),
        ("Ctrl→Enter", "end song"),
        ("Esc", "pause / menu"),
    };

    private void DrawShortcuts(CanvasItem c, double t)
    {
        float alpha = t < 5000 ? 1f : t < 6800 ? 1f - (float)((t - 5000) / 1800.0) : 0f;
        if (alpha <= 0.01f) return;
        const float w = 160;
        const float rowH = 16;
        float x = _w - w - 16;
        float y = _h - Shortcuts.Length * rowH - 16;
        Color rowCol = UiTokens.Muted with { A = UiTokens.Muted.A * alpha };
        foreach ((string key, string what) in Shortcuts)
        {
            c.DrawString(UiTokens.Data_, new Vector2(x, y), key, HorizontalAlignment.Left, -1, UiTokens.Micro, rowCol);
            c.DrawString(UiTokens.Data_, new Vector2(x, y), what, HorizontalAlignment.Right, w, UiTokens.Micro, rowCol);
            y += rowH;
        }
    }
}
