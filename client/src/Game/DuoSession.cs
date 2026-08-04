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
    private const float PxPerBeat = 130f;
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
        public readonly List<(int lane, double t0)> Bursts = new();
        public JudgeEvent? LastEvent;
        public double LastEventAt;
        public int LastCombo;
        public double ComboPopAt = double.MinValue;
        public float[] Beats = Array.Empty<float>();
        public float[] TailBeats = Array.Empty<float>();
        public int AutoCursor;   // autoplay only walks forward through the note list
    }

    private readonly Side _left, _right;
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

    /// <summary>Final standings for the results screen.</summary>
    public (string name, ScoreState score, bool pink)[] Standings =>
        new[] { (_left.Name, _left.Score, _left.Pink), (_right.Name, _right.Score, _right.Pink) };

    /// <summary>Player 2's difficulty 1-5 → note spacing. Level 5 is the same pattern player 1
    /// gets; every step below thins it further so a learner can race an expert on one song.</summary>
    public static double GapForLevel(int level) => Math.Clamp(level, 1, 5) switch
    {
        1 => 650, 2 => 500, 3 => 380, 4 => 260, _ => 0,
    };

    public DuoSession(Chart source, Settings settings, string leftName, string rightName,
        int rightLevel, bool leftSevenKey, OjnAudioContext? audio = null)
    {
        _settings = settings;

        // player 1 either plays the REAL 7-key chart (expert) or the same 3-lane fold as
        // player 2 (an even race); player 2 always plays 3 lanes, thinned to their level
        Chart folded = DuoChart.ToThreeLanes(source);
        Chart leftChart = leftSevenKey ? source : folded;
        double gap = GapForLevel(rightLevel);
        Chart rightChart = gap > 0 ? DuoChart.Thin(folded, gap) : folded;

        float wideLane = (float)Math.Clamp(settings.LaneWidth, 48, 80);
        _left = MakeSide(leftName, leftChart, settings, pink: false, settings.GameTheme.ComboStyle,
            leftSevenKey ? JudgeEngine.Columns : DuoChart.Lanes, leftSevenKey ? wideLane : 74f);
        _right = MakeSide(rightName, rightChart, settings, pink: true, UnicornStyle(),
            DuoChart.Lanes, 74f);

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

        foreach (Side s in new[] { _left, _right })
            foreach (JudgeEvent e in s.Engine.Sweep(judgedTimeMs))
                Register(s, e);

        bool soundsDone = _scheduleIndex >= _schedule.Count;
        if (_left.Engine.Finished && _right.Engine.Finished && soundsDone && _finishedAt == double.MaxValue)
            _finishedAt = judgedTimeMs + (_schedule.Count == 0 ? 1500 : 2500);
    }

    /// <summary>Autoplay a side: hit every note on time and release holds at their tail.
    /// Both sides play themselves, so a demo run shows the whole layout in motion.</summary>
    private static void AutoplayStep(Side s, double t)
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
                s.Engine.Press(n.Chart.Col, n.Chart.T);
            }
            else if (n.State == NoteState.Holding && n.Chart.TailT <= t)
            {
                s.Engine.Release(n.Chart.Col, n.Chart.TailT);
            }
        }
    }

    /// <summary>Both sides play themselves — demo mode; never recorded to anyone's stats.</summary>
    public bool Autoplay { get; init; }

    /// <summary>player 0 = left (S/D/F), player 1 = right (J/K/L).</summary>
    public void Press(int player, int lane, double judgedTimeMs)
    {
        Side s = player == 0 ? _left : _right;
        // the receptor stays lit at least 90ms so even a fast tap is visibly registered
        s.KeyFlashUntil[lane] = Math.Max(s.KeyFlashUntil[lane], judgedTimeMs + UiTokens.Instant);
        JudgeEvent? e = s.Engine.Press(lane, judgedTimeMs);
        if (e.HasValue) Register(s, e.Value);
    }

    public void Release(int player, int lane, double judgedTimeMs)
    {
        Side s = player == 0 ? _left : _right;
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
        float h = Time.GetTicksMsec() % 8000 / 8000f;
        return Color.FromHsv(h, 0.62f, 1f);
    }

    private static Texture2D? _star, _unicorn;

    private static Texture2D? Art(ref Texture2D? cache, string file)
    {
        if (cache is not null) return cache;
        string path = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", file);
        if (!File.Exists(path)) return null;
        Image img = Image.LoadFromFile(path);
        if (img is not null) cache = ImageTexture.CreateFromImage(img);
        return cache;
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

        float totalW = _left.FieldW + _right.FieldW + SpineW;
        float leftX = MathF.Round((_w - totalW) / 2f);
        float rightX = leftX + _left.FieldW + SpineW;

        DrawField(c, skin, _left, leftX);
        DrawField(c, skin, _right, rightX);
        DrawSpine(c, leftX + _left.FieldW, SpineW);
    }

    /// <summary>Lane colouring: a 7-key side keeps the classic O2Jam layout (white outer,
    /// blue 2nd/6th, gold centre); a 3-lane side is white / light blue / white (Tom's call).</summary>
    private static int SkinCol(Side s, int lane) =>
        s.Lanes == JudgeEngine.Columns ? lane : lane switch { 0 => 0, 1 => 1, _ => 6 };

    private void DrawField(CanvasItem c, SkinAssets skin, Side s, float x0)
    {
        float LaneW = s.LaneW;
        float FieldW = s.FieldW;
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

        // notes
        for (int i = 0; i < s.Chart.Notes.Count; i++)
        {
            ChartNote note = s.Chart.Notes[i];
            PlayNote pn = s.Engine.AllNotes[i];
            if (pn.State == NoteState.Done) continue;

            float x = x0 + note.Col * LaneW + 4;
            float w = LaneW - 8;
            Texture2D tex = skin.NoteByCol[SkinCol(s, note.Col)];
            float headY = (float)(_judgeY - (s.Beats[i] - songBeat) * PxPerBeat * hiSpeed);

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
                if (headY < -30) break;                 // chart is time-sorted: nothing later is visible
                if (headY - 20 > _judgeY) continue;     // fully past the bar → gone
                c.DrawTextureRect(tex, new Rect2(x, headY - 20, w, 20), false);
            }
        }

        DrawHitBar(c, s, x0, FieldW, LaneW, accent, beatPulse, t);

        // hit bursts — stars for Mia's side, discs for the other
        s.Bursts.RemoveAll(b => t - b.t0 > UiTokens.Quick);
        Texture2D? star = s.Pink ? Art(ref _star, "star.png") : null;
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

        if (s.Pink && Art(ref _unicorn, "unicorn.png") is { } uni)
            c.DrawTextureRect(uni, new Rect2(x0 + FieldW / 2f - 18, y + 8, 36, 36), false);
    }

    /// <summary>Centre spine: who is ahead, as a tug-of-war bar plus the raw gap.</summary>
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
            if (s.KeyFlashUntil[lane] <= t) continue;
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
        float leftShare = la + ra <= 0 ? 0.5f : (float)(la / (la + ra));

        float barY = _h * 0.5f - 90, barH = 180, barX = x0 + w / 2f - 5;
        c.DrawRect(new Rect2(barX, barY, 10, barH), UiTokens.Raise);
        float split = barH * leftShare;
        c.DrawRect(new Rect2(barX, barY, 10, split), Accent(false));
        c.DrawRect(new Rect2(barX, barY + split, 10, barH - split), Accent(true));

        c.DrawString(data, new Vector2(x0, barY - 34), Autoplay ? "AUTOPLAY" : "VS",
            HorizontalAlignment.Center, (int)w, UiTokens.Body,
            Autoplay ? UiTokens.Signal : UiTokens.Muted);
        // live accuracy, tucked in beside the bar (never out at the field edges)
        c.DrawString(data, new Vector2(x0 + w / 2f - 66, barY + barH / 2f - 4), $"{la * 100:F0}%",
            HorizontalAlignment.Right, 52, UiTokens.Data, Accent(false));
        c.DrawString(data, new Vector2(x0 + w / 2f + 14, barY + barH / 2f - 4), $"{ra * 100:F0}%",
            HorizontalAlignment.Left, 52, UiTokens.Data, Accent(true));

        bool levelPegged = Math.Abs(la - ra) < 0.005;
        string lead = levelPegged ? "LEVEL"
            : $"{(la > ra ? _left.Name : _right.Name).ToUpperInvariant()} +{Math.Abs(la - ra) * 100:F0}%";
        c.DrawString(data, new Vector2(x0, barY + barH + 26), lead, HorizontalAlignment.Center, (int)w,
            UiTokens.Data, levelPegged ? UiTokens.Muted : Accent(ra > la));

        // the handicap, stated plainly: who plays how many keys and how many notes
        c.DrawString(data, new Vector2(x0, barY + barH + 52),
            $"{_left.Lanes}K {_left.Chart.Notes.Count}  ·  {_right.Lanes}K {_right.Chart.Notes.Count} notes",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);
        c.DrawString(data, new Vector2(x0, barY + barH + 72),
            $"SPEED  ×{_settings.HiSpeed:F2}  ·  ×{_settings.DuoPlayer2HiSpeed:F2}",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);
        c.DrawString(data, new Vector2(x0, barY + barH + 90), "−/=   ·   numpad −/+",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted with { A = 0.7f });
        c.DrawString(data, new Vector2(x0, barY + barH + 108),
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
