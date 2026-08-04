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
    private const float LaneW = 74f;               // chunky lanes: this is a party mode
    private const float FieldW = LaneW * DuoChart.Lanes;
    private const float SpineW = 280f;             // wide centre gap — two people, two fields

    /// <summary>One player's half: chart, engine, score, and its transient visual state.</summary>
    private sealed class Side
    {
        public required string Name { get; init; }
        public required Chart Chart { get; init; }
        public required BeatMap BeatMap { get; init; }
        public required JudgeEngine Engine { get; init; }
        public required ScoreState Score { get; init; }
        public required bool Pink { get; init; }          // Mia's identity
        public required int ComboStyle { get; init; }
        public HitRecorder Recorder { get; } = new();
        public readonly double[] KeyFlashUntil = new double[DuoChart.Lanes];
        public readonly List<(int lane, double t0)> Bursts = new();
        public JudgeEvent? LastEvent;
        public double LastEventAt;
        public int LastCombo;
        public double ComboPopAt = double.MinValue;
        public float[] Beats = Array.Empty<float>();
        public float[] TailBeats = Array.Empty<float>();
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
        int rightLevel, OjnAudioContext? audio = null)
    {
        _settings = settings;

        // player 1 always plays the full folded chart; player 2's is thinned to their level
        Chart shared = DuoChart.ToThreeLanes(source);
        double gap = GapForLevel(rightLevel);
        Chart rightChart = gap > 0 ? DuoChart.Thin(shared, gap) : shared;

        _left = MakeSide(leftName, shared, settings, pink: false, settings.GameTheme.ComboStyle);
        _right = MakeSide(rightName, rightChart, settings, pink: true, UnicornStyle());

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

    private static Side MakeSide(string name, Chart chart, Settings settings, bool pink, int comboStyle)
    {
        BeatMap map = chart.BuildBeatMap();
        IJudge judge = settings.JudgeMode == "ms" ? new MsJudge() : new BeatJudge(map);
        // duo is a party mode: practice gauge so neither player can be knocked out early
        var score = new ScoreState(Rank.Normal, GaugeMode.Practice);
        var side = new Side
        {
            Name = name, Chart = chart, BeatMap = map, Pink = pink, ComboStyle = comboStyle,
            Engine = new JudgeEngine(chart, judge, score), Score = score,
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

        foreach (Side s in new[] { _left, _right })
            foreach (JudgeEvent e in s.Engine.Sweep(judgedTimeMs))
                Register(s, e);

        bool soundsDone = _scheduleIndex >= _schedule.Count;
        if (_left.Engine.Finished && _right.Engine.Finished && soundsDone && _finishedAt == double.MaxValue)
            _finishedAt = judgedTimeMs + (_schedule.Count == 0 ? 1500 : 2500);
    }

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
        _judgeY = _h - 110;

        c.DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void);

        float totalW = FieldW * 2 + SpineW;
        float leftX = MathF.Round((_w - totalW) / 2f);
        float rightX = leftX + FieldW + SpineW;

        DrawField(c, skin, _left, leftX);
        DrawField(c, skin, _right, rightX);
        DrawSpine(c, leftX + FieldW, SpineW);
    }

    /// <summary>Three-lane colouring: white outer, light blue centre (Tom's call).</summary>
    private static int SkinCol(int lane) => lane switch { 0 => 0, 1 => 1, _ => 6 };

    private void DrawField(CanvasItem c, SkinAssets skin, Side s, float x0)
    {
        double t = _songTimeMs;
        double songBeat = s.BeatMap.GetBeat(t);
        float beatPulse = 1f - (float)(songBeat - Math.Floor(songBeat));
        Color accent = Accent(s.Pink);

        // pitch-black field ending at the judge line — the name plate below it stays clean
        float fieldH = _judgeY + 2;
        c.DrawRect(new Rect2(x0, 0, FieldW, fieldH), Colors.Black);
        for (int i = 1; i < DuoChart.Lanes; i++)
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
            Texture2D tex = skin.NoteByCol[SkinCol(note.Col)];
            float headY = (float)(_judgeY - (s.Beats[i] - songBeat) * PxPerBeat * _settings.HiSpeed);

            if (note.IsLong)
            {
                float tailY = (float)(_judgeY - (s.TailBeats[i] - songBeat) * PxPerBeat * _settings.HiSpeed);
                if (tailY > _h + 60) continue;
                if (pn.State == NoteState.Holding) headY = _judgeY;
                c.DrawTextureRect(skin.LnBodyByCol[SkinCol(note.Col)],
                    new Rect2(x, tailY, w, Math.Max(4, headY - tailY)), false);
                c.DrawTextureRect(tex, new Rect2(x, tailY - 20, w, 20), false);
                if (pn.State != NoteState.Holding)
                    c.DrawTextureRect(tex, new Rect2(x, headY - 20, w, 20), false);
            }
            else
            {
                if (headY < -30) break;                 // chart is time-sorted: nothing later is visible
                if (headY > _h + 60) continue;
                c.DrawTextureRect(tex, new Rect2(x, headY - 20, w, 20), false);
            }
        }

        // judge line
        c.DrawRect(new Rect2(x0, _judgeY, FieldW, 2),
            accent with { A = 0.55f + 0.45f * beatPulse * beatPulse });

        // RECEPTORS: one pad per lane sitting on the judge line, lighting while its key is
        // held. Without this a mistimed press looks identical to an unbound key — the whole
        // reason duo felt "not bound". No backlight up the lane; the pad stays at the line.
        for (int lane = 0; lane < DuoChart.Lanes; lane++)
        {
            bool lit = s.KeyFlashUntil[lane] > t;
            float px = x0 + lane * LaneW + 4;
            float pw = LaneW - 8;
            c.DrawRect(new Rect2(px, _judgeY + 4, pw, 6), UiTokens.Rule);
            if (lit) c.DrawRect(new Rect2(px, _judgeY + 4, pw, 6), accent);
        }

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

        // name plate + score under the field, with the player's key hints
        Font data = UiTokens.Data_;
        float footY = _judgeY + 30;
        c.DrawString(data, new Vector2(x0, footY - 12), s.Pink ? "J K L  ·  4 5 6" : "S   D   F",
            HorizontalAlignment.Center, (int)FieldW, UiTokens.Micro, UiTokens.Muted);
        footY += 12;
        c.DrawString(UiTokens.Display, new Vector2(x0, footY), s.Name.ToUpperInvariant(),
            HorizontalAlignment.Center, (int)FieldW, 22, accent);
        c.DrawString(data, new Vector2(x0, footY + 32), $"{s.Score.Score}",
            HorizontalAlignment.Center, (int)FieldW, 28, UiTokens.Text);
        string acc = s.Score.TotalJudged > 0
            ? $"{(s.Score.CountOf(JudgementTier.Cool) + s.Score.CountOf(JudgementTier.Good) * 0.5)
                / s.Score.TotalJudged * 100:F0}%  x{s.Score.MaxCombo}"
            : "--";
        c.DrawString(data, new Vector2(x0, footY + 54), acc,
            HorizontalAlignment.Center, (int)FieldW, UiTokens.Data, UiTokens.Muted);

        if (s.Pink && Art(ref _unicorn, "unicorn.png") is { } uni)
            c.DrawTextureRect(uni, new Rect2(x0 + FieldW / 2f - 22, footY + 76, 44, 44), false);
    }

    /// <summary>Centre spine: who is ahead, as a tug-of-war bar plus the raw gap.</summary>
    private void DrawSpine(CanvasItem c, float x0, float w)
    {
        Font data = UiTokens.Data_;
        long ls = _left.Score.Score, rs = _right.Score.Score;
        // dead level (including 0–0 at the start) reads as an even split, not a wipeout
        float leftShare = ls + rs <= 0 ? 0.5f : (float)ls / (ls + rs);

        float barY = _h * 0.5f - 90, barH = 180, barX = x0 + w / 2f - 5;
        c.DrawRect(new Rect2(barX, barY, 10, barH), UiTokens.Raise);
        float split = barH * leftShare;
        c.DrawRect(new Rect2(barX, barY, 10, split), Accent(false));
        c.DrawRect(new Rect2(barX, barY + split, 10, barH - split), Accent(true));

        c.DrawString(data, new Vector2(x0, barY - 34), "VS", HorizontalAlignment.Center, (int)w,
            UiTokens.Body, UiTokens.Muted);
        long gap = Math.Abs(ls - rs);
        string lead = ls == rs ? "LEVEL" : $"{(ls > rs ? _left.Name : _right.Name).ToUpperInvariant()} +{gap}";
        c.DrawString(data, new Vector2(x0, barY + barH + 26), lead, HorizontalAlignment.Center, (int)w,
            UiTokens.Data, ls == rs ? UiTokens.Muted : Accent(rs > ls));

        // note counts make the handicap visible: player 2 is playing a lighter chart
        c.DrawString(data, new Vector2(x0, barY + barH + 52),
            $"{_left.Chart.Notes.Count}  vs  {_right.Chart.Notes.Count} notes",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);
        c.DrawString(data, new Vector2(x0, barY + barH + 72),
            $"P2 LEVEL {_settings.DuoPlayer2Level}  (F3)",
            HorizontalAlignment.Center, (int)w, UiTokens.Micro, UiTokens.Muted);

        // song progress down the spine
        if (_lastNoteTime > 0)
        {
            float frac = (float)Math.Clamp(_songTimeMs / _lastNoteTime, 0, 1);
            c.DrawString(data, new Vector2(x0, _h - 40), $"{frac * 100:F0}%",
                HorizontalAlignment.Center, (int)w, UiTokens.Data, UiTokens.Muted);
        }
    }
}
