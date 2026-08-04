using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

/// <summary>
/// Two players, one keyboard, one song. Both sides receive the SAME folded 3-lane pattern —
/// left is played with S/D/F, right with J/K/L — so it is a straight race. Player 2 (Mia by
/// default) can run a thinned pattern and gets the pink/unicorn treatment.
///
/// Judgement fidelity is unchanged: each side owns a full JudgeEngine + ScoreState, exactly as
/// in solo play. Music is played from a fixed schedule so a missed note never silences the song
/// mid-battle — nobody's turn gets ruined by the other player's mistakes.
/// </summary>
public sealed class DuoSession
{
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
    private const float SpineW = 240f;             // wide centre gap — two people, two fields
    private const float PanelGap = 6f;             // void between the judge line and the console
    private const float PanelH = 16f;              // O2Jam-style key console under the line

    /// <summary>One player's half: chart, engine, score, and its transient visual state.
    /// Sides are independent — one can be a 7-key expert chart, the other 3-key.</summary>
    private sealed class Side
    {
        public required string Name { get; init; }
        public required Chart Chart { get; init; }
        public required BeatMap BeatMap { get; init; }
        public required JudgeEngine Engine { get; init; }
        public required ScoreState Score { get; init; }
        public required bool Pink { get; init; }          // Mia's identity
        public required int ComboStyle { get; init; }
        public required int Lanes { get; init; }
        public required float LaneW { get; init; }
        public float FieldW => Lanes * LaneW;
        /// <summary>Accuracy 0-1 — the fair yardstick when the two sides play different charts.</summary>
        public double Accuracy => Score.TotalJudged == 0 ? 0
            : (Score.CountOf(JudgementTier.Cool) + Score.CountOf(JudgementTier.Good) * 0.5) / Score.TotalJudged;
        public HitRecorder Recorder { get; } = new();
        public readonly double[] KeyFlashUntil = new double[JudgeEngine.Columns];
        /// <summary>Physically-held keys — the console stays lit for the whole hold, as in solo.</summary>
        public readonly bool[] KeyDown = new bool[JudgeEngine.Columns];
        public readonly List<(int lane, double t0)> Bursts = new();
        public JudgeEvent? LastEvent;
        public double LastEventAt;
        public int LastCombo;
        public double ComboPopAt = double.MinValue;
        public float[] Beats = Array.Empty<float>();
        public float[] TailBeats = Array.Empty<float>();
        public int AutoCursor;   // autoplay only walks forward through the note list
        public int DrawStart;    // ...and so does the draw loop (leading Done run is skipped once)
    }

    private readonly Side _left, _right;
    private readonly Side[] _sides;   // allocated once: Update runs at up to 1000fps
    private readonly Settings _settings;
    private readonly KeysoundBank? _bank;
    private readonly List<(double t, int sample, float vol)> _schedule = new();
    private int _scheduleIndex;
    private readonly double _lastNoteTime;
    private double _songTimeMs = double.MinValue;
    private double _finishedAt = double.MaxValue;
    private float _w = 1280, _h = 720, _judgeY;

    public bool Over => _songTimeMs > _finishedAt;
    public double LastNoteTimeMs => _lastNoteTime;

    /// <summary>Note times per side, for the headless duo self-test (--autotest-duo).</summary>
    public IReadOnlyList<ChartNote> NotesOf(int player) => (player == 0 ? _left : _right).Chart.Notes;

    /// <summary>
    /// Final standings for the results screen: player 1 first, player 2 second.
    /// <para><c>accuracy</c> is 0-1 = (COOL + GOOD/2) / judged, and it is what DECIDES THE RACE —
    /// rank the results screen on it, not on <c>score</c>. The two sides can be playing charts of
    /// very different sizes (a 7-key expert chart vs a thinned 3-lane one), so raw score just
    /// measures who was given more notes: 6 perfect notes beats 2 perfect notes 1200 to 400 while
    /// both players are flawless. This is the same yardstick the centre spine uses live
    /// (see <see cref="DrawSpine"/>), so the in-song bar and the results screen agree.</para>
    /// <para><c>pink</c> marks Mia's side — her identity colour, used for nothing else.</para>
    /// </summary>
    public (string name, ScoreState score, bool pink, double accuracy)[] Standings =>
        new[]
        {
            (_left.Name, _left.Score, _left.Pink, _left.Accuracy),
            (_right.Name, _right.Score, _right.Pink, _right.Accuracy),
        };

    /// <summary>Player 2's difficulty 1-5 → note spacing. Level 5 is the same pattern player 1
    /// gets; every step below thins it further so a learner can race an expert on one song.</summary>
    public static double GapForLevel(int level) => Math.Clamp(level, 1, 5) switch
    {
        1 => 650, 2 => 500, 3 => 380, 4 => 260, _ => 0,
    };

    /// <summary>
    /// Each side's chart is prepared by the caller (it owns the remixer and the OJN data), so the
    /// two players can be on genuinely different difficulties of the same song — level 30 against
    /// level 3. <paramref name="source"/> is still the ORIGINAL chart: the music schedule is built
    /// from it so the song plays complete no matter how either side's notes were thinned.
    /// </summary>
    public DuoSession(Chart source, Chart leftChart, Chart rightChart, Settings settings,
        string leftName, string rightName, int leftKeys, int rightKeys, OjnAudioContext? audio = null)
    {
        _settings = settings;

        float wideLane = (float)Math.Clamp(settings.LaneWidth, 48, 80);
        // the shared "duo" profile inherits Mia's unicorn defaults, so player 1 would otherwise
        // wear player 2's identity theme — pink means Mia and only Mia
        int p1Style = settings.GameTheme.ComboStyle == UnicornStyle()
            ? (UnicornStyle() + 1) % ComboStyles.All.Count
            : settings.GameTheme.ComboStyle;
        // each side is drawn at its own width; narrow sides get chunkier lanes so a 3-key
        // field does not look like a sliver next to a 7-key one
        leftKeys = Math.Clamp(leftKeys, 3, JudgeEngine.Columns);
        rightKeys = Math.Clamp(rightKeys, 3, JudgeEngine.Columns);
        _left = MakeSide(leftName, leftChart, settings, pink: false, p1Style,
            leftKeys, leftKeys >= 6 ? wideLane : 74f);
        _right = MakeSide(rightName, rightChart, settings, pink: true, UnicornStyle(),
            rightKeys, rightKeys >= 6 ? wideLane : 74f);
        _sides = new[] { _left, _right };

        _lastNoteTime = source.Notes.Count > 0 ? source.Notes.Max(n => n.TailT) : 0;

        // one fixed sound schedule for the whole song — keysounds and BGM alike
        if (audio is not null)
        {
            _bank = audio.Bank;
            foreach (ChartNote n in source.Notes)
                if (audio.NoteSounds.TryGetValue(n, out KeysoundRef s))
                    _schedule.Add((n.T, s.SampleId, s.Volume));
            foreach (BgmEvent b in audio.Bgm)
                _schedule.Add((b.TimeMs, b.SampleId, b.Volume));
            _schedule.Sort((a, b) => a.t.CompareTo(b.t));
        }
    }

    private static int UnicornStyle()
    {
        int i = ComboStyles.All.FindIndex(s => s.Name.Contains("Unicorn"));
        return i >= 0 ? i : 0;
    }

    private static Side MakeSide(string name, Chart chart, Settings settings, bool pink, int comboStyle,
        int lanes, float laneW)
    {
        BeatMap map = chart.BuildBeatMap();
        IJudge judge = settings.JudgeMode == "ms" ? new MsJudge() : new BeatJudge(map);
        // duo is a party mode: practice gauge so neither player can be knocked out early
        var score = new ScoreState(Rank.Normal, GaugeMode.Practice);
        var side = new Side
        {
            Name = name, Chart = chart, BeatMap = map, Pink = pink, ComboStyle = comboStyle,
            Engine = new JudgeEngine(chart, judge, score), Score = score,
            Lanes = lanes, LaneW = laneW,
        };
        side.Beats = new float[chart.Notes.Count];
        side.TailBeats = new float[chart.Notes.Count];
        for (int i = 0; i < chart.Notes.Count; i++)
        {
            side.Beats[i] = (float)map.GetBeat(chart.Notes[i].T);
            side.TailBeats[i] = (float)map.GetBeat(chart.Notes[i].TailT);
        }
        return side;
    }

    public void Update(double judgedTimeMs)
    {
        _songTimeMs = judgedTimeMs;

        while (_scheduleIndex < _schedule.Count && _schedule[_scheduleIndex].t <= judgedTimeMs)
        {
            (double _, int sample, float vol) = _schedule[_scheduleIndex];
            _bank?.Play(sample, vol, bgm: true);
            _scheduleIndex++;
        }

        if (Autoplay)
        {
            AutoplayStep(_left, judgedTimeMs);
            AutoplayStep(_right, judgedTimeMs);
        }

        foreach (Side s in _sides)
            foreach (JudgeEvent e in s.Engine.Sweep(judgedTimeMs))
                Register(s, e);

        bool soundsDone = _scheduleIndex >= _schedule.Count;
        if (_left.Engine.Finished && _right.Engine.Finished && soundsDone && _finishedAt == double.MaxValue)
            _finishedAt = judgedTimeMs + (_schedule.Count == 0 ? 1500 : 2500);
    }

    /// <summary>Autoplay a side: hit every note on time and release holds at their tail.
    /// Both sides play themselves, so a demo run shows the whole layout in motion. Events are
    /// registered exactly as a human press would (solo does the same) — without that the demo
    /// scores but shows no judgement words and no hit bursts.</summary>
    private void AutoplayStep(Side s, double t)
    {
        IReadOnlyList<PlayNote> notes = s.Engine.AllNotes;
        // advance past everything already dealt with, then act on what is now due
        while (s.AutoCursor < notes.Count && notes[s.AutoCursor].State == NoteState.Done)
            s.AutoCursor++;
        for (int i = s.AutoCursor; i < notes.Count; i++)
        {
            PlayNote n = notes[i];
            if (n.Chart.T > t) break;                    // chart is time-sorted
            if (n.State == NoteState.NotJudged)
            {
                s.KeyFlashUntil[n.Chart.Col] = Math.Max(s.KeyFlashUntil[n.Chart.Col], t + UiTokens.Instant);
                JudgeEvent? e = s.Engine.Press(n.Chart.Col, n.Chart.T);
                if (e.HasValue) Register(s, e.Value);
            }
            else if (n.State == NoteState.Holding && n.Chart.TailT <= t)
            {
                JudgeEvent? e = s.Engine.Release(n.Chart.Col, n.Chart.TailT);
                if (e.HasValue) Register(s, e.Value);
            }
        }
    }

    /// <summary>Both sides play themselves — demo mode; never recorded to anyone's stats.</summary>
    public bool Autoplay { get; init; }

    /// <summary>player 0 = left (S/D/F), player 1 = right (J/K/L).</summary>
    public void Press(int player, int lane, double judgedTimeMs)
    {
        Side s = player == 0 ? _left : _right;
        // the receptor stays lit at least 90ms so even a fast tap is visibly registered, and for
        // as long as the key is physically down so a hold reads as being counted
        s.KeyDown[lane] = true;
        s.KeyFlashUntil[lane] = Math.Max(s.KeyFlashUntil[lane], judgedTimeMs + UiTokens.Instant);
        JudgeEvent? e = s.Engine.Press(lane, judgedTimeMs);
        if (e.HasValue) Register(s, e.Value);
    }

    public void Release(int player, int lane, double judgedTimeMs)
    {
        Side s = player == 0 ? _left : _right;
        s.KeyDown[lane] = false;
        s.KeyFlashUntil[lane] = Math.Max(s.KeyFlashUntil[lane], judgedTimeMs + UiTokens.Instant);
        JudgeEvent? e = s.Engine.Release(lane, judgedTimeMs);
        if (e.HasValue) Register(s, e.Value);
    }

    private void Register(Side s, JudgeEvent e)
    {
        s.Recorder.Add(e);
        s.LastEvent = e;
        s.LastEventAt = _songTimeMs;
        if (e.Tier is JudgementTier.Cool or JudgementTier.Good && !double.IsNaN(e.DeltaMs))
            s.Bursts.Add((e.Column, e.SongTimeMs));
        if (s.Score.Combo > s.LastCombo) s.ComboPopAt = _songTimeMs;
        s.LastCombo = s.Score.Combo;
    }

    // ---------------------------------------------------------------- drawing

    private static Color Accent(bool pink)
    {
        if (pink)
        {
            float breathe = 0.5f + 0.5f * MathF.Sin(Time.GetTicksMsec() % 4000 / 4000f * MathF.Tau);
            return new Color("FF9ED9").Lerp(new Color("F45FBE"), breathe);
        }
        // player 1 cycles a COOL band (green → blue → violet) that can never reach magenta, so
        // the pink half of the screen is always unmistakably Mia's. Solo keeps the full circle.
        float h = 0.30f + 0.45f * (Time.GetTicksMsec() % 8000 / 8000f);
        return Color.FromHsv(h, 0.62f, 1f);
    }

    // probe each art file at most once per process — a miss is cached too, so a missing or
    // corrupt png cannot cost a File.Exists (or a full decode) twice per frame forever
    private static readonly Dictionary<string, Texture2D?> ArtCache = new();

    private static Texture2D? Art(string file)
    {
        if (ArtCache.TryGetValue(file, out Texture2D? cached)) return cached;
        string path = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", file);
        Texture2D? tex = null;
        if (File.Exists(path))
        {
            Image img = Image.LoadFromFile(path);
            if (img is not null) tex = ImageTexture.CreateFromImage(img);
        }
        ArtCache[file] = tex;
        return tex;
    }

    public void Draw(CanvasItem c, SkinAssets skin)
    {
        if (_songTimeMs == double.MinValue) return;

        Vector2 vp = c.GetViewportRect().Size;
        _w = vp.X; _h = vp.Y;
        // O2Jam sits the judgement line well clear of the bottom, with the key console and the
        // player readout below it — a line hugging the floor reads late and wrecks timing
        _judgeY = _h - 175;

        c.DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void);

        // two fields plus the spine can want more than the window has (7-key player 1 at the
        // 80px lane maximum needs 1022px), and a negative leftX put whole lanes off-screen with
        // no warning. Shrink everything to fit — never upscale.
        float rawW = _left.FieldW + _right.FieldW + SpineW;
        float fit = Math.Clamp((_w - 48f) / rawW, 0.25f, 1f);
        float leftLaneW = _left.LaneW * fit, rightLaneW = _right.LaneW * fit;
        float leftFieldW = leftLaneW * _left.Lanes, rightFieldW = rightLaneW * _right.Lanes;
        float spineW = SpineW * fit;

        float totalW = leftFieldW + rightFieldW + spineW;
        float leftX = MathF.Round((_w - totalW) / 2f);
        float rightX = leftX + leftFieldW + spineW;

        DrawField(c, skin, _left, leftX, leftLaneW);
        DrawField(c, skin, _right, rightX, rightLaneW);
        DrawSpine(c, leftX + leftFieldW, spineW);
    }

    /// <summary>Lane colouring: a 7-key side keeps the classic O2Jam layout (white outer,
    /// blue 2nd/6th, gold centre); a 3-lane side is white / light blue / white (Tom's call).</summary>
    private static int SkinCol(Side s, int lane) =>
        s.Lanes == JudgeEngine.Columns ? lane : lane switch { 0 => 0, 1 => 1, _ => 6 };

    private void DrawField(CanvasItem c, SkinAssets skin, Side s, float x0, float laneW)
    {
        float LaneW = laneW;                  // scaled to fit the window (Draw)
        float FieldW = laneW * s.Lanes;
        // each player reads at their own speed — changed live, no restart
        float hiSpeed = (float)(s.Pink ? _settings.DuoPlayer2HiSpeed : _settings.HiSpeed);
        double t = _songTimeMs;
        double songBeat = s.BeatMap.GetBeat(t);
        float beatPulse = 1f - (float)(songBeat - Math.Floor(songBeat));
        Color accent = Accent(s.Pink);

        // pitch-black field ending at the judge line — the name plate below it stays clean
        float fieldH = _judgeY + 2;
        c.DrawRect(new Rect2(x0, 0, FieldW, fieldH), Colors.Black);
        for (int i = 1; i < s.Lanes; i++)
            c.DrawRect(new Rect2(x0 + i * LaneW, 0, 1, fieldH), UiTokens.Rule);
        c.DrawRect(new Rect2(x0 - 2, 0, 2, fieldH), accent with { A = 0.8f });
        c.DrawRect(new Rect2(x0 + FieldW, 0, 2, fieldH), accent with { A = 0.8f });

        // notes — chart is time-sorted, so the leading run of Done notes is skipped once via the
        // side's own cursor instead of rescanning it every frame (as the solo renderer does)
        IReadOnlyList<PlayNote> all = s.Engine.AllNotes;
        while (s.DrawStart < all.Count && all[s.DrawStart].State == NoteState.Done) s.DrawStart++;
        for (int i = s.DrawStart; i < s.Chart.Notes.Count; i++)
        {
            ChartNote note = s.Chart.Notes[i];
            PlayNote pn = all[i];
            if (pn.State == NoteState.Done) continue;

            float x = x0 + note.Col * LaneW + 4;
            float w = LaneW - 8;
            Texture2D tex = skin.NoteByCol[SkinCol(s, note.Col)];
            float headY = (float)(_judgeY - (s.Beats[i] - songBeat) * PxPerBeat * hiSpeed);
            // off the top: nothing later is visible (a held LN has a past-time head, so it can
            // never be the note that stops the scan)
            if (headY < -30 && pn.State != NoteState.Holding) break;

            // the play area ENDS at the hit bar: a note slides onto the bar and is gone once
            // it has fully crossed. Nothing is ever drawn past it (it used to fly on over the
            // name plates), and long-note bodies are clipped to the line.
            if (note.IsLong)
            {
                float tailY = (float)(_judgeY - (s.TailBeats[i] - songBeat) * PxPerBeat * hiSpeed);
                if (tailY - 20 > _judgeY) continue;     // whole hold has passed the bar
                if (pn.State == NoteState.Holding) headY = _judgeY;
                float bodyBottom = Math.Min(headY, _judgeY);
                if (bodyBottom > tailY)
                    c.DrawTextureRect(skin.LnBodyByCol[SkinCol(s, note.Col)],
                        new Rect2(x, tailY, w, Math.Max(4, bodyBottom - tailY)), false);
                c.DrawTextureRect(tex, new Rect2(x, tailY - 20, w, 20), false);
                if (pn.State != NoteState.Holding && headY - 20 <= _judgeY)
                    c.DrawTextureRect(tex, new Rect2(x, headY - 20, w, 20), false);
            }
            else
            {
                if (headY - 20 > _judgeY) continue;     // fully past the bar → gone
                c.DrawTextureRect(tex, new Rect2(x, headY - 20, w, 20), false);
            }
        }

        DrawHitBar(c, s, x0, FieldW, LaneW, accent, beatPulse, t);

        // hit bursts — stars for Mia's side, discs for the other.
        // Stale entries are always a (near-)prefix — trim from the front, no closure alloc.
        int staleBursts = 0;
        while (staleBursts < s.Bursts.Count && t - s.Bursts[staleBursts].t0 > UiTokens.Quick) staleBursts++;
        if (staleBursts > 0) s.Bursts.RemoveRange(0, staleBursts);
        Texture2D? star = s.Pink ? Art("star.png") : null;
        foreach ((int lane, double t0) in s.Bursts)
        {
            float age = (float)((t - t0) / UiTokens.Quick);
            if (age is < 0 or > 1) continue;
            float size = 26 + 30 * (1 - (1 - age) * (1 - age));
            float cx = x0 + lane * LaneW + LaneW / 2;
            float a = 0.8f * (1 - age) * (1 - age);
            if (star is not null)
            {
                c.DrawSetTransformMatrix(new Transform2D(age * 0.9f, new Vector2(cx, _judgeY)));
                c.DrawTextureRect(star, new Rect2(-size / 2, -size / 2, size, size), false,
                    UiTokens.Pink with { A = a });
                c.DrawSetTransformMatrix(Transform2D.Identity);
            }
            else
            {
                c.DrawTextureRect(skin.HitBurst, new Rect2(cx - size / 2, _judgeY - size / 2, size, size),
                    false, accent with { A = a });
            }
        }

        // combo + judgement, centred over the side's own field
        ComboStyles.ComboStyle style = ComboStyles.Get(s.ComboStyle);
        if (s.Score.Combo > 1)
        {
            double age = t - s.ComboPopAt;
            float punch = age >= 0 && age < UiTokens.Instant ? 1f - (float)(age / UiTokens.Instant) : 0f;
            // Full combo count by owner ruling: O2Jam's authentic readout is Combo − 1 (docs §3.1),
            // but a number one behind the hit you just made reads as broken. Solo draws the full
            // count, and duo must match it — both are on screen at once. Do not "fix" this back.
            ComboStyles.Draw(c, style, $"{s.Score.Combo}",
                new Vector2(x0 + FieldW / 2f, _h * 0.26f), 84f, 0.95f, s.Score.JamCount, punch, 0f);
        }
        double showAge = t - s.LastEventAt;
        if (s.LastEvent.HasValue && showAge < UiTokens.Quick + UiTokens.Base)
        {
            JudgeEvent e = s.LastEvent.Value;
            float alpha = showAge <= UiTokens.Quick + 0.6f * UiTokens.Base
                ? 1f : 1f - (float)((showAge - UiTokens.Quick - 0.6f * UiTokens.Base) / (0.4f * UiTokens.Base));
            alpha *= alpha;
            ComboStyles.DrawWord(c, style, e.Tier.ToString().ToUpperInvariant(),
                new Vector2(x0 + FieldW / 2f, _h * 0.40f), 34f,
                ComboStyles.WordColor(style, s.Score.JamCount, e.Tier) with { A = alpha });
        }

        // readout below the console: keys, name, score, accuracy — laid out from a running y
        Font data = UiTokens.Data_;
        float y = _judgeY + PanelGap + PanelH + 14;
        string hint = s.Pink ? "NUMPAD  4 5 6"
            : s.Lanes == JudgeEngine.Columns ? "S  D  F  SPACE  J  K  L" : "S   D   F";
        c.DrawString(data, new Vector2(x0, y), hint,
            HorizontalAlignment.Center, (int)FieldW, UiTokens.Micro, UiTokens.Muted);
        y += 26;
        c.DrawString(UiTokens.Display, new Vector2(x0, y), s.Name.ToUpperInvariant(),
            HorizontalAlignment.Center, (int)FieldW, 22, accent);
        y += 30;
        c.DrawString(data, new Vector2(x0, y), $"{s.Score.Score}",
            HorizontalAlignment.Center, (int)FieldW, 28, UiTokens.Text);
        y += 24;
        string acc = s.Score.TotalJudged > 0
            ? $"{s.Accuracy * 100:F0}%  x{s.Score.MaxCombo}"
            : "--";
        c.DrawString(data, new Vector2(x0, y), acc,
            HorizontalAlignment.Center, (int)FieldW, UiTokens.Data, UiTokens.Muted);

        if (s.Pink && Art("unicorn.png") is { } uni)
            c.DrawTextureRect(uni, new Rect2(x0 + FieldW / 2f - 18, y + 8, 36, 36), false);
    }

    /// <summary>
    /// O2Jam's hit structure, which is two things, not one:
    ///   1. the JUDGEMENT LINE — bright, thin, unmistakable. Notes land on it and vanish. This
    ///      is the only thing the eye should time against.
    ///   2. the KEY PANEL — a separate, recessed console BELOW a gap, showing which key is down.
    /// Merging them into one thick plate drags the eye to the middle of the block and throws
    /// the timing off, which is exactly what happened.
    /// </summary>
    private void DrawHitBar(CanvasItem c, Side s, float x0, float fieldW, float laneW,
        Color accent, float beatPulse, double t)
    {
        // 1. the judgement line — 4px, bright, beat-pulsing, sitting ON the landing point
        c.DrawRect(new Rect2(x0, _judgeY - 2, fieldW, 4),
            accent with { A = 0.8f + 0.2f * beatPulse * beatPulse });
        // a soft underglow gives the line body without thickening the target
        c.DrawRect(new Rect2(x0, _judgeY + 2, fieldW, 2), accent with { A = 0.22f });

        // 2. the key panel — clearly separated, clearly NOT the target
        float panelY = _judgeY + PanelGap;
        c.DrawRect(new Rect2(x0, panelY, fieldW, PanelH), UiTokens.Raise);
        for (int lane = 1; lane < s.Lanes; lane++)
            c.DrawRect(new Rect2(x0 + lane * laneW, panelY, 1, PanelH), UiTokens.Rule);
        for (int lane = 0; lane < s.Lanes; lane++)
        {
            if (!s.KeyDown[lane] && s.KeyFlashUntil[lane] <= t) continue;
            c.DrawRect(new Rect2(x0 + lane * laneW + 1, panelY + 1, laneW - 2, PanelH - 2),
                accent with { A = 0.6f });
        }
    }

    private void DrawSpine(CanvasItem c, float x0, float w)
    {
        Font data = UiTokens.Data_;
        // the sides can be playing different charts (7-key vs 3-key), so the race is decided
        // on ACCURACY, not raw score — otherwise the bigger chart always "wins"
        double la = _left.Accuracy, ra = _right.Accuracy;

        // rows run down a clamped y so a short window stacks instead of overlapping the
        // progress readout at the bottom
        float y = MathF.Max(56f, _h * 0.5f - 130f);

        // what is actually playing — duo mode never named the song anywhere
        string title = _left.Chart.Meta.Title;
        if (title.Length > 0)
        {
            c.DrawString(data, new Vector2(x0, y), title.ToUpperInvariant(),
                HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);
            y = MathF.Min(y + 24, _h - 60);
        }

        c.DrawString(data, new Vector2(x0, y), Autoplay ? "AUTOPLAY" : "VS",
            HorizontalAlignment.Center, (int)w, UiTokens.Body,
            Autoplay ? UiTokens.Signal : UiTokens.Muted);
        y = MathF.Min(y + 26, _h - 60);

        // the precise numbers stay, each over its own half of the bar; inset so they never sit
        // on the field rails
        float barX = x0 + 10, barW = MathF.Max(20f, w - 20f);
        c.DrawString(data, new Vector2(barX, y), $"{la * 100:F0}%",
            HorizontalAlignment.Left, (int)barW, UiTokens.Data, Accent(false));
        c.DrawString(data, new Vector2(barX, y), $"{ra * 100:F0}%",
            HorizontalAlignment.Right, (int)barW, UiTokens.Data, Accent(true));
        y = MathF.Min(y + 10, _h - 60);

        // HORIZONTAL tug-of-war, drawn the way the players are sitting: player 1 pushes from the
        // left, player 2 from the right. The gap is amplified ×5 — a share of the total accuracy
        // barely moved (95% vs 80% is a rout and shifted the bar 4%), whereas ±20 points of lead
        // now spans the whole width.
        float lead = (float)Math.Clamp((la - ra) * 5.0, -1.0, 1.0);
        float split = barW * (0.5f + lead * 0.5f);
        c.DrawRect(new Rect2(barX, y, barW, 14), UiTokens.Raise);
        c.DrawRect(new Rect2(barX, y, split, 14), Accent(false));
        c.DrawRect(new Rect2(barX + split, y, barW - split, 14), Accent(true));
        // centre notch = dead level, so a small lead is still readable as a direction
        c.DrawRect(new Rect2(barX + barW / 2f - 1, y - 3, 2, 20), UiTokens.Text with { A = 0.7f });
        y = MathF.Min(y + 34, _h - 60);

        bool levelPegged = Math.Abs(la - ra) < 0.005;
        string leadText = levelPegged ? "LEVEL"
            : $"{(la > ra ? _left.Name : _right.Name).ToUpperInvariant()} +{Math.Abs(la - ra) * 100:F0}%";
        c.DrawString(data, new Vector2(x0, y), leadText, HorizontalAlignment.Center, (int)w,
            UiTokens.Data, levelPegged ? UiTokens.Muted : Accent(ra > la));
        y = MathF.Min(y + 26, _h - 60);

        // the handicap, stated plainly: who plays how many keys and how many notes
        c.DrawString(data, new Vector2(x0, y),
            $"{_left.Lanes}K {_left.Chart.Notes.Count}  ·  {_right.Lanes}K {_right.Chart.Notes.Count} notes",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);
        y = MathF.Min(y + 20, _h - 60);
        c.DrawString(data, new Vector2(x0, y),
            $"SPEED  ×{_settings.HiSpeed:F2}  ·  ×{_settings.DuoPlayer2HiSpeed:F2}",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);
        y = MathF.Min(y + 18, _h - 60);
        c.DrawString(data, new Vector2(x0, y), "−/=   ·   numpad −/+",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted with { A = 0.7f });
        y = MathF.Min(y + 18, _h - 60);
        c.DrawString(data, new Vector2(x0, y),
            $"F4 keys  ·  F3 level {_settings.DuoPlayer2Level}",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted with { A = 0.7f });

        // song progress down the spine
        if (_lastNoteTime > 0)
        {
            float frac = (float)Math.Clamp(_songTimeMs / _lastNoteTime, 0, 1);
            c.DrawString(data, new Vector2(x0, _h - 40), $"{frac * 100:F0}%",
                HorizontalAlignment.Center, (int)w, UiTokens.Data, UiTokens.Muted);
        }
    }
}
