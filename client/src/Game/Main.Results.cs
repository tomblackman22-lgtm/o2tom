using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

// Post-run screens: the solo results screen, Mia's kid results screen and the stats screen.
public partial class Main : Node2D
{
    // ---------------------------------------------------------------- results

    // the results footers, built once: the same array is drawn and hit-tested, so what the screen
    // offers and what a click does cannot drift apart
    private (string key, string label, Action act)[]? _resultsActions, _duoResultsActions;

    private void PlayCurrentAgain() { if (_currentSlot is not null) Activate(_currentSlot); }

    private (string key, string label, Action act)[] ResultsActions() => _resultsActions ??= new[]
    {
        ("R", "retry", (Action)PlayCurrentAgain), ("Esc", "menu", ResultsToMenu),
    };

    private (string key, string label, Action act)[] DuoResultsActions() => _duoResultsActions ??= new[]
    {
        ("R", "rematch", (Action)PlayCurrentAgain), ("Esc", "song list", ResultsToMenu),
    };

    /// <summary>Leave the results screen for the song list, releasing everything the run held.
    /// One method so the Esc key and the clickable "menu" action can never diverge.</summary>
    private void ResultsToMenu()
    {
        FreeKeysoundBank();
        _keysoundPlayable = null;
        _session = null;
        _duo = null;     // two whole engines + charts + a freed audio context otherwise
        _state = State.Menu;
    }

    private void ResultsInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                ResultsToMenu();
                break;
            // Enter = the same "go again" the kid results screen puts on its footer
            case Key.R or Key.Enter or Key.KpEnter when _currentSlot is not null:
                Activate(_currentSlot);
                break;
        }
    }

    private float[]? _resultsCurve;
    /// <summary>Identity of the session the cached curve was built for — never dereferenced.</summary>
    private GameSession? _resultsCurveFor;

    /// <summary>Height of the results density/error band. Named because the scatter marks are
    /// pre-resolved against it.</summary>
    private const float ResultsWaveH = 112;

    /// <summary>
    /// Everything DrawResults derives from a finished run. The screen is a frozen report — none of
    /// this changes once the ~1 s entry sequence ends — yet at the menu cap it re-walked every
    /// judgement three times, re-allocated the tier and score strings, and re-computed up to
    /// 4,000 scatter marks EVERY FRAME. Built under the same ReferenceEquals guard the density
    /// curve already used.
    /// </summary>
    private sealed class ResultsDerived
    {
        public double Accuracy;
        public string Acc = "", Grade = "";
        public float AccW, GradeW;
        /// <summary>Not one BAD, not one MISS. Combo counts the EFFECTIVE tier — a pill-converted
        /// BAD lands as GOOD before the combo update (ScoreState.Apply) — so an unbroken run ends
        /// with MaxCombo == TotalJudged exactly. That equality holds because we show the FULL
        /// combo count (docs/o2jam-behaviour.md §3.1); it is not an off-by-one to "fix".</summary>
        public bool FullCombo;
        /// <summary>The one-line verdict under the hero: the margin over the previous best, the
        /// gap to it, or why there is no comparison. Empty when the run was not recorded.</summary>
        public string Verdict = "";
        /// <summary>Verdict is a personal best, so it earns the live-data accent (§2.1).</summary>
        public bool VerdictIsBest;
        public int Early, Late;
        public int[] ColTotal = new int[JudgeEngine.Columns];
        public int[] ColOk = new int[JudgeEngine.Columns];
        /// <summary>x as a fraction of the band, y as an offset from its centre line.</summary>
        public (float xFrac, float dy, int tier, bool pinTop)[] Marks =
            Array.Empty<(float, float, int, bool)>();
        public string[] TierLabels = Array.Empty<string>();
        public string[] TierCounts = Array.Empty<string>();
        public (string label, string value)[] ScoreRows = Array.Empty<(string, string)>();
        /// <summary>mean/σ, formatted once. Both getters walk every delta with LINQ, so reading
        /// them per frame re-averaged the whole run for two numbers frozen at the last note.</summary>
        public string Timing = "";
        /// <summary>The remaining strings the screen rebuilt every frame for values that are
        /// frozen the moment the run ends: the early/late counts and the per-column label and
        /// percentage (up to seven of each, per frame).</summary>
        public string EarlyText = "", LateText = "";
        public string[] ColLabels = Array.Empty<string>();
        public string[] ColAccText = Array.Empty<string>();
        /// <summary>The date of the RUN. This was `DateTime.Now` inside the draw, which is not
        /// only garbage per frame but wrong: a results screen left open across midnight quietly
        /// relabelled the run as tomorrow's.</summary>
        public string PlayedOn = "";
    }

    private ResultsDerived? _resultsDerived;

    /// <summary>Built once per finished run. <paramref name="prevBest"/>/<paramref name="newBest"/>/
    /// <paramref name="rate"/> come in as arguments rather than being read off the instance so the
    /// verdict line is a pure function of the run — the headless harness can build one and assert
    /// on it without a session.</summary>
    private static ResultsDerived BuildResultsDerived(ScoreState s, HitRecorder r, double lastNoteMs,
        RunSummary? prevBest, bool newBest, bool autoplay, double rate, bool wasLap = false,
        int runKeys = JudgeEngine.Columns)
    {
        var d = new ResultsDerived();
        d.Accuracy = s.TotalJudged > 0
            ? (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged : 0;
        d.Acc = $"{d.Accuracy:P2}";
        d.Grade = GradeScale.ForAccuracy(d.Accuracy);
        d.AccW = UiTokens.Display.GetStringSize(d.Acc, HorizontalAlignment.Left, -1, UiTokens.Hero).X;
        d.GradeW = UiTokens.Display.GetStringSize(d.Grade, HorizontalAlignment.Left, -1, UiTokens.Section).X;
        // a section drill is a slice of the chart: clearing fifteen seconds is not a full combo of
        // anything, and the badge on the screen is the whole point of the badge
        d.FullCombo = !wasLap && s.TotalJudged > 0 && s.MaxCombo == s.TotalJudged;
        BuildVerdict(d, s, prevBest, newBest, autoplay, rate, wasLap);

        foreach (double delta in r.Deltas) { if (delta < 0) d.Early++; else if (delta > 0) d.Late++; }
        foreach (HitRecord rec in r.Records)
        {
            if (rec.Col < 0 || rec.Col >= JudgeEngine.Columns) continue;
            d.ColTotal[rec.Col]++;
            if (TierIndex(rec.Tier) <= 1) d.ColOk[rec.Col]++;
        }
        d.EarlyText = $"{d.Early}";
        d.LateText = $"{d.Late}";
        d.PlayedOn = $"{DateTime.Now:yyyy-MM-dd}";

        int keys = Math.Clamp(runKeys, 3, JudgeEngine.Columns);
        string[] labels = KeyLayout.LabelsFor(keys);
        d.ColLabels = new string[keys];
        d.ColAccText = new string[keys];
        for (int col = 0; col < keys; col++)
        {
            d.ColLabels[col] = labels[col].ToUpperInvariant();
            d.ColAccText[col] = d.ColTotal[col] > 0
                ? $"{(double)d.ColOk[col] / d.ColTotal[col]:P0}" : "—";
        }

        double length = Math.Max(1, lastNoteMs);
        int stride = Math.Max(1, r.Records.Count / 4000);
        var marks = new List<(float, float, int, bool)>(r.Records.Count / stride + 1);
        for (int i = 0; i < r.Records.Count; i += stride)
        {
            HitRecord rec = r.Records[i];
            int tier = TierIndex(rec.Tier);
            bool pinTop = tier == 3 || rec.DeltaMs is null;   // a miss has no error to plot
            marks.Add(((float)Math.Clamp(rec.NoteT / length, 0, 1),
                pinTop ? 0f : (float)(Math.Clamp(rec.DeltaMs!.Value, -120, 120) / 120.0) * (ResultsWaveH / 2 - 2),
                tier, pinTop));
        }
        d.Marks = marks.ToArray();

        JudgementTier[] tiers = Enum.GetValues<JudgementTier>();
        d.TierLabels = tiers.Select(t => t.ToString().ToUpperInvariant()).ToArray();
        d.TierCounts = tiers.Select(t => $"{s.CountOf(t)}").ToArray();
        d.ScoreRows = new[] { ("SCORE", $"{s.Score}"), ("MAX COMBO", $"{s.MaxCombo}"), ("JAM", $"×{s.JamCount}") };
        d.Timing = $"mean {r.MeanMs:+0.0;-0.0} ms   σ {r.StdDevMs:F1} ms";
        return d;
    }

    /// <summary>
    /// "Better or worse than last time, by how much" — the sentence a training tool owes every
    /// run. Both numbers were already in memory; the screen used to show a 13px NEW BEST in one
    /// corner and a prev-best line 350 px away in the other, and left the subtraction to the eye.
    /// </summary>
    private static void BuildVerdict(ResultsDerived d, ScoreState s, RunSummary? prevBest,
        bool newBest, bool autoplay, double rate, bool wasLap = false)
    {
        d.VerdictIsBest = newBest;
        // a demo is not the player's run; nothing about it is recorded, so nothing is compared
        if (autoplay) return;
        if (wasLap)
        {
            // the lap never reached the history file, and comparing a section against the whole
            // chart's personal best would be arithmetic on two different things
            d.Verdict = "section drill — not measured against your best";
            return;
        }
        if (Math.Abs(rate - 1.0) > 0.001)
        {
            // a slowed chart is an easier chart: measuring it against a full-speed best would be
            // a false reading, which is the same reason _newBest is already false here
            d.Verdict = $"practice {rate:0.00}× — not measured against your best";
            return;
        }
        if (prevBest is null) { d.Verdict = "first recorded play of this chart"; return; }

        double dAcc = (d.Accuracy - prevBest.Accuracy) * 100;      // percentage POINTS, not percent
        long dScore = s.Score - prevBest.Score;
        int dMiss = s.CountOf(JudgementTier.Miss) - prevBest.Miss;
        // a hand-edited or truncated history line can carry a short timestamp; the old prev-best
        // line sliced it unconditionally
        string when = prevBest.PlayedAt.Length >= 10 ? prevBest.PlayedAt[..10] : prevBest.PlayedAt;
        string margin = $"{dAcc:+0.0;-0.0} pp · {dScore:+#,##0;-#,##0;0} score"
            + (dMiss != 0 ? $" · {dMiss:+0;-0} miss" : "");
        d.Verdict = newBest
            ? $"NEW BEST · {margin}  ·  beat {prevBest.Accuracy:P1} from {when}"
            : $"{margin} against your best {prevBest.Accuracy:P1} from {when}";
    }

    /// <summary>§4.4 entry sequencing: alpha of section `step`, ~80 ms offsets, Base-length fades.</summary>
    private float Seq(int step) =>
        Math.Clamp((Time.GetTicksMsec() - _resultsShownAt - step * 80f) / UiTokens.Base, 0f, 1f);

    private static readonly string[] ColKeys = { "S", "D", "F", "SPC", "J", "K", "L" };

    private static int TierIndex(string tier) => tier switch
    {
        "Cool" => 0, "Good" => 1, "Bad" => 2, _ => 3,
    };

    /// <summary>Results (§4.4): accuracy hero + density waveform with error deltas on the left,
    /// judgement counts / score block / per-column accuracy on the right. Score is small on purpose.</summary>
    private void DrawResults()
    {
        if (_duo is not null) { DrawDuoResults(); return; }
        if (_session is null) return;
        if (Settings.IsMia) { DrawKidResults(); return; }
        Font data = _font;
        Font disp = UiTokens.Display;
        ScoreState s = _session.Score;
        HitRecorder r = _session.Recorder;
        if (!ReferenceEquals(_resultsCurveFor, _session))
        {
            _resultsCurve = ChartAnalysis.DensityCurve(_session.Chart);
            _resultsCurveFor = _session;
            _resultsDerived = BuildResultsDerived(s, r, _session.LastNoteTimeMs,
                _prevBest, _newBest, _session.Autoplay, _runRate, _runWasLap, _runKeys);
        }
        ResultsDerived d = _resultsDerived ??= BuildResultsDerived(s, r, _session.LastNoteTimeMs,
            _prevBest, _newBest, _session.Autoplay, _runRate, _runWasLap, _runKeys);
        float a0 = Seq(0), a1 = Seq(1), a2 = Seq(2), a3 = Seq(3);
        // _runRate, not _rate: the banner has to follow the run, not the dial. Sliding back to
        // 1.00× before the last note used to hide the practice caption on a practised run.
        bool practiceRate = Math.Abs(_runRate - 1.0) > 0.001;

        const float margin = 64;
        float heroW = MathF.Round((_w - margin * 2 - 48) * 0.58f);
        float rightX = margin + heroW + 48;
        float rightW = _w - margin - rightX;

        string diffName = _currentSlot?.DiffName ?? _session.Chart.Meta.Difficulty.Name;
        UiTokens.MicroLabel(this, new Vector2(margin, 40), "results");
        DrawString(disp, new Vector2(margin, 72), $"{_session.Chart.Meta.Title}  {diffName}",
            HorizontalAlignment.Left, (int)(_w - margin * 2), UiTokens.Section, Fade(UiTokens.Text, a0));
        float noteY = 94;
        if (s.Failed)
        {
            DrawString(data, new Vector2(margin, noteY),
                s.RunEnded ? "failed — classic gauge" : "gauge hit zero — survival run completed",
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Muted, a0));
            noteY += 18;
        }
        if (_session.Autoplay)
            DrawString(data, new Vector2(margin, noteY), "autoplay — not recorded in your stats",
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Muted, a0));

        // ---- hero: ACCURACY micro-label + huge value, grade as flat type beside it ----
        double acc = d.Accuracy;
        const float heroY = 152;
        DrawString(data, new Vector2(margin, heroY), "ACCURACY", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a0));
        DrawString(disp, new Vector2(margin, heroY + 60), d.Acc, HorizontalAlignment.Left, -1,
            UiTokens.Hero, Fade(UiTokens.Text, a0));
        DrawString(disp, new Vector2(margin + d.AccW + 24, heroY + 60), d.Grade,
            HorizontalAlignment.Left, -1, UiTokens.Section, Fade(UiTokens.Text, a0));
        // The no-miss clear is the achievement in this genre, and until now nothing anywhere in
        // the game said it happened. Third element on the hero baseline, arriving ~320 ms after
        // the numbers so it reads as a verdict on them rather than competing with them. Autoplay
        // is excluded: a demo full-combos by construction and says nothing about the player.
        if (d.FullCombo && !_session.Autoplay)
            DrawString(data, new Vector2(margin + d.AccW + 24 + d.GradeW + 24, heroY + 60), "FULL COMBO",
                HorizontalAlignment.Left, -1, UiTokens.Data,
                // it really did drop nothing, but a slowed run is not a record and must not wear
                // the clean-tier colour that says one
                Fade(practiceRate ? UiTokens.Muted : UiTokens.Judge[0], Seq(4)));

        // ---- the run's verdict against the personal best: the last thing on the screen to move ----
        if (d.Verdict.Length > 0)
            DrawString(data, new Vector2(margin, heroY + 86), d.Verdict, HorizontalAlignment.Left,
                (int)heroW, UiTokens.Data,
                Fade(d.VerdictIsBest ? UiTokens.ProfileSignal : UiTokens.Muted, Seq(5)));

        // ---- density waveform with error deltas overlaid (§3: the hero of this screen) ----
        float wy = heroY + 116;
        const float wh = ResultsWaveH;
        if (_resultsCurve is { Length: > 0 })
        {
            DrawString(data, new Vector2(margin, wy), "DENSITY · HIT ERROR ±120 MS", HorizontalAlignment.Left,
                -1, UiTokens.Micro, Fade(UiTokens.Muted, a1));
            var wrect = new Rect2(margin, wy + 8, heroW, wh);
            UiKit.Waveform(this, wrect, _resultsCurve, 0f, unplayed: Fade(UiTokens.Muted with { A = 0.35f }, a1));
            UiKit.Hairline(this, margin, wy + 8 + wh / 2, heroW, 0.8f * a1);
            // a straight walk of pre-resolved marks: no clamping, no casting, no re-deriving the
            // same 4,000 positions on every one of 240 frames a second
            float centreY = wrect.Position.Y + wh / 2;
            foreach ((float xFrac, float dy, int tier, bool pinTop) in d.Marks)
                DrawRect(new Rect2(margin + xFrac * (heroW - 2),
                        pinTop ? wrect.Position.Y : centreY + dy - 1, 2, 2),
                    Fade(UiTokens.Judge[tier], a1));
        }

        // ---- EARLY/LATE distribution + mean/σ ----
        float ey = wy + 8 + wh + 40;
        int early = d.Early, late = d.Late;
        int maxSide = Math.Max(1, Math.Max(early, late));
        float distX = margin + 64;
        float distW = heroW - 64 - 72;
        DrawString(data, new Vector2(margin, ey), "EARLY", HorizontalAlignment.Left, -1, UiTokens.Micro, Fade(UiTokens.Muted, a2));
        DrawRect(new Rect2(distX, ey - 8, distW * early / maxSide, 8), Fade(UiTokens.Muted with { A = 0.55f }, a2));
        DrawString(data, new Vector2(margin, ey), d.EarlyText, HorizontalAlignment.Right, (int)heroW, UiTokens.Data, Fade(UiTokens.Text, a2));
        ey += 24;
        DrawString(data, new Vector2(margin, ey), "LATE", HorizontalAlignment.Left, -1, UiTokens.Micro, Fade(UiTokens.Muted, a2));
        DrawRect(new Rect2(distX, ey - 8, distW * late / maxSide, 8), Fade(UiTokens.Muted with { A = 0.55f }, a2));
        DrawString(data, new Vector2(margin, ey), d.LateText, HorizontalAlignment.Right, (int)heroW, UiTokens.Data, Fade(UiTokens.Text, a2));
        ey += 32;
        DrawString(data, new Vector2(margin, ey), d.Timing,
            HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Text, a2));

        // (the prev-best line that used to sit here is folded into the hero verdict above: it was
        // 350 px from the NEW BEST it belonged with, and neither of them was a comparison)
        ey += 40;
        if (_replayPath.Length > 0)
        {
            DrawString(data, new Vector2(margin, ey), $"replay {_replayPath}", HorizontalAlignment.Left,
                (int)heroW, UiTokens.Micro, Fade(UiTokens.Muted, a2));
            ey += 20;
        }

        // ---- the conditions the run was played under: without them there is no way to know
        // whether this score is comparable to the last one ----
        ey += 24;
        DrawString(data, new Vector2(margin, ey), "SESSION", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a2));
        DrawString(data, new Vector2(margin, ey + 22),
            $"judge {_settings.JudgeMode} · gauge {_settings.GaugeMode} · speed {_settings.HiSpeed:F2}× · "
            + (practiceRate ? $"rate {_runRate:0.00}× · " : "")
            + $"offset {_settings.AudioOffsetMs:+0.0;-0.0} ms · {d.PlayedOn}",
            HorizontalAlignment.Left, (int)heroW, UiTokens.Data, Fade(UiTokens.Text, a2));
        // a slowed run is an easier chart, so it is logged but can never take the record — say
        // so on the screen rather than leaving a missing NEW BEST to be read as a bad run
        if (practiceRate)
        {
            DrawString(data, new Vector2(margin, ey + 40),
                $"played at {_runRate:0.00}× — practice, not a record",
                HorizontalAlignment.Left, (int)heroW, UiTokens.Data, Fade(UiTokens.Signal, a2));
        }

        // ---- right column: judgement counts (hairline rows, tier-colour labels) ----
        float ry = 152;
        DrawString(data, new Vector2(rightX, ry), "JUDGEMENT", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a2));
        for (int tier = 0; tier < d.TierLabels.Length; tier++)
        {
            ry += 28;
            DrawString(data, new Vector2(rightX, ry), d.TierLabels[tier],
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Judge[tier], a2));
            DrawString(data, new Vector2(rightX, ry), d.TierCounts[tier], HorizontalAlignment.Right,
                (int)rightW, UiTokens.Body, Fade(UiTokens.Text, a2));
            UiKit.Hairline(this, rightX, ry + 8, rightW, 0.8f * a2);
        }
        ry += 44;
        foreach ((string label, string value) in d.ScoreRows)
        {
            DrawString(data, new Vector2(rightX, ry), label, HorizontalAlignment.Left, -1, UiTokens.Micro,
                Fade(UiTokens.Muted, a2));
            DrawString(data, new Vector2(rightX, ry), value, HorizontalAlignment.Right, (int)rightW,
                UiTokens.Section, Fade(UiTokens.Text, a2));
            ry += 32;
        }

        // ---- per-column accuracy: one label+bar+value row per lane THIS RUN USED ----
        ry += 16;
        DrawString(data, new Vector2(rightX, ry), "PER COLUMN", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a3));
        int[] colTotal = d.ColTotal, colOk = d.ColOk;   // counted once with the rest of the report
        // labels from the WIDTH that was played: a 4-key run used to be labelled S D F SPC —
        // keys the player never pressed — with three rows reading "—" forever. Both the label and
        // the percentage are formatted once now, with the rest of the report.
        for (int col = 0; col < d.ColLabels.Length; col++)
        {
            ry += 20;
            double colAcc = colTotal[col] > 0 ? (double)colOk[col] / colTotal[col] : 0;
            DrawString(data, new Vector2(rightX, ry), d.ColLabels[col],
                HorizontalAlignment.Left, -1,
                UiTokens.Micro, Fade(UiTokens.Muted, a3));
            float barW = rightW - 40 - 56;
            // a track behind every bar: without a full-width reference a 60% lane and a 100% lane
            // are two grey smudges of unknown length. Fill in the profile accent — this is the one
            // readout that says which finger failed, so it has to be legible on void
            DrawRect(new Rect2(rightX + 40, ry - 7, barW, 6), Fade(UiTokens.Rule, a3));
            DrawRect(new Rect2(rightX + 40, ry - 7, barW * (float)colAcc, 6),
                Fade(UiTokens.ProfileSignal, a3));
            DrawString(data, new Vector2(rightX, ry), d.ColAccText[col],
                HorizontalAlignment.Right, (int)rightW, UiTokens.Data, Fade(UiTokens.Text, a3));
        }

        ActionRow(new Vector2(margin, _h - 24), ResultsActions());
    }

    /// <summary>Mia's star texture, loaded once — shared by her solo results and her duo card.</summary>
    private Texture2D? MiaStar()
    {
        if (_kidStar is null)
        {
            string p = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", "star.png");
            if (File.Exists(p) && Image.LoadFromFile(p) is { } img) _kidStar = ImageTexture.CreateFromImage(img);
        }
        return _kidStar;
    }

    private static int StarsFor(double accuracy) =>
        accuracy >= 0.95 ? 3 : accuracy >= 0.80 ? 2 : accuracy >= 0.60 ? 1 : 0;

    /// <summary>
    /// Mia's results screen. Tom's DrawResults is a diagnostic report — accuracy to two decimals,
    /// hit error in ms, EARLY/LATE, per-column tables — and its only positive marker is a 13px
    /// "NEW BEST". This one is a reward: a big well done, stars that accumulate, and an obvious
    /// way to go again. Nothing about judgement, scoring or recording differs.
    /// </summary>
    private void DrawKidResults()
    {
        if (_session is null) return;
        Font data = _font;
        ScoreState s = _session.Score;
        double acc = s.TotalJudged > 0
            ? (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged : 0;
        float a0 = Seq(0), a1 = Seq(1), a2 = Seq(2);

        string headline = acc >= 0.95 ? "AMAZING!" : acc >= 0.80 ? "BRILLIANT!"
            : acc >= 0.60 ? "GREAT GOING!" : "GOOD TRY!";
        DrawString(UiTokens.Display, new Vector2(0, _h * 0.26f), headline, HorizontalAlignment.Center,
            (int)_w, UiTokens.Hero + 8, Fade(UiTokens.Pink, a0));
        DrawString(data, new Vector2(0, _h * 0.26f + 30), _session.Chart.Meta.Title,
            HorizontalAlignment.Center, (int)_w, UiTokens.Body, Fade(UiTokens.MutedFor, a0));

        // stars earned, scaling in one after the other
        Texture2D? star = MiaStar();
        int stars = StarsFor(acc);
        const float starSize = 88;
        float sy = _h * 0.42f;
        // ALL THREE slots, always: the ones still to win are what brings her back. At 0 stars the
        // middle of this screen used to be empty, and at 2 there was nothing to say a third existed.
        for (int i = 0; i < 3; i++)
        {
            bool earned = i < stars;
            float grow = earned
                ? Math.Clamp((Time.GetTicksMsec() - _resultsShownAt - 200f - i * 160f) / UiTokens.Base, 0f, 1f)
                : 1f;
            if (grow <= 0f) continue;
            float size = starSize * grow;
            float sx = _w / 2 - 3 * starSize / 2f + i * starSize + (starSize - size) / 2f;
            Color tint = earned ? UiTokens.Pink with { A = grow } : UiTokens.Pink with { A = 0.14f };
            if (star is not null)
                DrawTextureRect(star, new Rect2(sx, sy + (starSize - size) / 2f, size, size), false, tint);
            else
                DrawString(UiTokens.Display, new Vector2(sx, sy + size), "★", HorizontalAlignment.Left, -1,
                    (int)size, tint);
        }
        DrawString(data, new Vector2(0, sy + starSize + 28), $"{stars} of 3 stars",
            HorizontalAlignment.Center, (int)_w, UiTokens.Section, Fade(UiTokens.Text, a1));

        float ty = sy + starSize + 66;
        DrawString(data, new Vector2(0, ty), $"you hit {s.MaxCombo} in a row!", HorizontalAlignment.Center,
            (int)_w, UiTokens.Section, Fade(UiTokens.Text, a1));

        // exactly how close the next star is, in the only unit she has: good hits
        double next = stars >= 3 ? 0 : stars == 2 ? 0.95 : stars == 1 ? 0.80 : 0.60;
        if (next > 0 && s.TotalJudged > 0)
            DrawString(data, new Vector2(0, ty + 30),
                $"{Math.Max(1, Math.Ceiling((next - acc) * s.TotalJudged))} more good hits for the next star",
                HorizontalAlignment.Center, (int)_w, UiTokens.Body, Fade(UiTokens.MutedFor, a1));

        if (_kidStarTotal < 0)
        {
            try { _kidStarTotal = PlayHistory.LoadAll(HistoryPath).Sum(run => StarsFor(run.Accuracy)); }
            catch (Exception e) { GD.PushWarning($"star total: {e.Message}"); _kidStarTotal = 0; }
        }
        DrawString(data, new Vector2(0, ty + 66), $"{_kidStarTotal} stars collected",
            HorizontalAlignment.Center, (int)_w, UiTokens.Section, Fade(UiTokens.Text, a2));

        // "play again" is the point of this screen: a real button, not a 15px footer hint
        const float playW = 260, playH = 52;
        var play = new Rect2(MathF.Round((_w - playW) / 2), _h - 118, playW, playH);
        Zone(play, () => { if (_currentSlot is not null) Activate(_currentSlot); });
        DrawRect(play, UiTokens.Pink with { A = Hovering(play) ? 0.34f : 0.22f });
        DrawString(UiTokens.Display, new Vector2(play.Position.X, play.Position.Y + 35), "PLAY AGAIN",
            HorizontalAlignment.Center, (int)playW, 22, Fade(UiTokens.Pink, a2));

        var legend = new[] { ("Enter", "play again"), ("Esc", "pick a song") };
        UiKit.KeyRow(this, data, new Vector2((_w - UiKit.KeyRowWidth(data, legend)) / 2, _h - 40), legend);
    }

    /// <summary>How many runs' replay files the note-level analysis reads. Every replay is a
    /// ~180 KB file opened and fully deserialised inside the T key handler: at 1,000 runs that is
    /// 1.3 s and 200 MB, and it grows forever. Per-column / LN / chord / density / cascade are
    /// statements about current technique, not lifetime archaeology, so bound the window. The
    /// chart table, trend and grade counts still read every run — those come from history alone.</summary>
    private const int StatsReplayWindow = 200;

    /// <summary>True when the history is longer than the replay window, so the screen can say so.</summary>
    private bool _statsWindowed;

    private void OpenStats()
    {
        try
        {
            List<RunSummary> runs = PlayHistory.LoadAll(HistoryPath);
            var replays = new List<IReadOnlyList<HitRecord>>();
            string dir = ProjectSettings.GlobalizePath("user://replays");
            _statsWindowed = runs.Count > StatsReplayWindow;
            foreach (RunSummary run in runs.TakeLast(StatsReplayWindow))
            {
                // the field is a FILENAME: Path.Combine happily returns a rooted second argument
                // whole, and never rejects "..", so a hand-edited history line could point the
                // stats screen at any file on the disk
                string name = Path.GetFileName(run.ReplayFile);
                if (name.Length == 0) continue;
                string path = Path.Combine(dir, name);
                if (!File.Exists(path)) continue;
                try { replays.Add(ReplayFileModel.FromJson(File.ReadAllText(path)).Records); }
                catch (Exception) { /* skip corrupt replay */ }
            }
            _stats = StatsAggregate.Build(runs, replays);
            _state = State.Stats;
        }
        catch (Exception e)
        {
            GD.PushWarning($"stats failed: {e.Message}");
            _menuError = $"stats: {e.Message}";
        }
    }

    /// <summary>Play stats: token-flat data screen — insights, per-chart table, column bars, trend.</summary>
    private void DrawStats()
    {
        Font data = _font;
        Font disp = UiTokens.Display;
        const float margin = 64;
        UiTokens.MicroLabel(this, new Vector2(margin, 48), "play stats");
        if (_stats is null || _stats.RunCount == 0)
        {
            DrawString(data, new Vector2(margin, 88), "no recorded runs yet — play some songs (autoplay doesn't count)",
                HorizontalAlignment.Left, -1, UiTokens.Body, UiTokens.Muted);
            UiKit.KeyRow(this, data, new Vector2(margin, _h - 24), new[] { ("Esc", "back") });
            return;
        }
        StatsAggregate s = _stats;
        DrawString(disp, new Vector2(margin, 84), $"{s.RunCount} runs", HorizontalAlignment.Left, -1,
            UiTokens.Section, UiTokens.Text);
        DrawString(data, new Vector2(margin, 108),
            $"{s.RecordCount} judgements · bias {s.OverallMeanMs:+0.0;-0.0} ms · σ {s.OverallStdMs:F1} ms",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);
        var playSpan = TimeSpan.FromMilliseconds(s.TotalPlayMs);
        string grades = string.Join("  ", new[] { "S+", "S", "A", "B", "C", "D" }
            .Where(g => s.GradeCounts.ContainsKey(g)).Select(g => $"{g}×{s.GradeCounts[g]}"));
        DrawString(data, new Vector2(margin, 128),
            $"{playSpan.Hours + playSpan.Days * 24}h{playSpan.Minutes:D2}m played · {s.TotalJams} jams · best combo {s.BestComboEver} · {grades}",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);
        // say which numbers the replay window applies to, rather than quietly showing a partial total
        if (_statsWindowed)
            DrawString(data, new Vector2(margin, 148),
                $"judgements, timing, columns, density and hours cover your last {StatsReplayWindow} runs · charts and trend cover all {s.RunCount}",
                HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);

        // ---- left: insights + per-chart table ----
        float y = 176;
        UiTokens.MicroLabel(this, new Vector2(margin, y), "insights");
        foreach (Insight insight in s.Insights.Take(7))
        {
            y += 24;
            DrawString(data, new Vector2(margin, y), (insight.Positive ? "+ " : "− ") + insight.Text,
                HorizontalAlignment.Left, 560, UiTokens.Data,
                insight.Positive ? UiTokens.Text : UiTokens.Text with { A = 0.72f });
        }
        y += 48;
        UiTokens.MicroLabel(this, new Vector2(margin, y), "charts");
        y += 24;
        DrawString(data, new Vector2(margin, y), $"{"chart",-34} {"runs",4}  {"best",7}  {"latest",7}  {"best score",10}",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);
        UiKit.Hairline(this, margin, y + 8, 560);
        _statsScroll = Math.Clamp(_statsScroll, 0, Math.Max(0, s.Charts.Count - StatsChartRows));
        foreach (ChartAggregate chart in s.Charts.Skip(_statsScroll).Take(StatsChartRows))
        {
            y += 24;
            string name = chart.ChartKey.Length > 33 ? chart.ChartKey[..33] : chart.ChartKey;
            DrawString(data, new Vector2(margin, y),
                $"{name,-34} {chart.Runs,4}  {chart.BestAccuracy,7:P1}  {chart.LatestAccuracy,7:P1}  {chart.BestScore,10}",
                HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Text);
        }
        if (s.Charts.Count > StatsChartRows)
            DrawString(data, new Vector2(margin, y + 24),
                $"{_statsScroll + 1}–{Math.Min(s.Charts.Count, _statsScroll + StatsChartRows)} of {s.Charts.Count}",
                HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);

        // ---- right: per-column problem bars · density bands · accuracy trend ----
        float rx = MathF.Max(margin + 640, _w - 512);
        UiTokens.MicroLabel(this, new Vector2(rx, 176), "problem rate by column");
        double maxRate = Math.Max(0.15, s.Columns.Max(c => c.ProblemRate));
        const float colW = 48, colGap = 12, colH = 96, colBase = 296;
        // s.Keys is 0 when the aggregated runs span more than one width — column 0 is then S on
        // some runs and J on others, so the bars are still true but no key name is
        int statsKeys = s.Keys > 0 ? s.Keys : JudgeEngine.Columns;
        string[] statsLabels = KeyLayout.LabelsFor(statsKeys);
        for (int col = 0; col < statsKeys; col++)
        {
            ColumnAggregate c = s.Columns[col];
            float bx = rx + col * (colW + colGap);
            float bh = (float)(colH * c.ProblemRate / maxRate);
            DrawRect(new Rect2(bx, colBase - Math.Max(2, bh), colW, Math.Max(2, bh)), UiTokens.Muted with { A = 0.55f });
            DrawString(data, new Vector2(bx, colBase + 16),
                s.Keys > 0 ? statsLabels[col].ToUpperInvariant() : $"{col + 1}",
                HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
            DrawString(data, new Vector2(bx, colBase + 32), c.Total > 0 ? $"{c.ProblemRate:P0}" : "—",
                HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Text);
            if (c.DeltaCount > 0)
                DrawString(data, new Vector2(bx, colBase + 48), $"{c.MeanMs:+0;-0}", HorizontalAlignment.Left, -1,
                    UiTokens.Micro, UiTokens.Muted);
        }

        float dy = colBase + 80;
        if (s.Keys == 0)
            DrawString(data, new Vector2(rx, dy - 12), "columns pooled across key widths — lane numbers, not keys",
                HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);
        UiTokens.MicroLabel(this, new Vector2(rx, dy), "accuracy by note density");
        foreach (DensityBand band in s.DensityBands)
        {
            dy += 20;
            DrawString(data, new Vector2(rx, dy), band.Label, HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);
            if (band.Judged == 0)
            {
                DrawString(data, new Vector2(rx, dy), "—", HorizontalAlignment.Right, 400, UiTokens.Data, UiTokens.Muted);
                continue;
            }
            float bandW = 240f * (float)Math.Min(1, band.ProblemRate / 0.4);
            DrawRect(new Rect2(rx + 72, dy - 8, MathF.Max(2, bandW), 8), UiTokens.Muted with { A = 0.55f });
            DrawString(data, new Vector2(rx, dy), $"{band.ProblemRate:P0} ({band.Judged})",
                HorizontalAlignment.Right, 400, UiTokens.Data, UiTokens.Text);
        }

        if (s.AccuracyTrend.Count >= 2)
        {
            const float tw = 400, th = 96;
            float ty = MathF.Min(_h - 48, dy + 64 + th);
            UiTokens.MicroLabel(this, new Vector2(rx, ty - th - 16), "accuracy per run");
            UiKit.Hairline(this, rx, ty, tw);
            IReadOnlyList<double> trend = s.AccuracyTrend;
            double lo = Math.Max(0, trend.Min() - 0.05), hi = Math.Min(1, trend.Max() + 0.02);
            Vector2? prev = null;
            for (int i = 0; i < trend.Count; i++)
            {
                float px = rx + tw * i / Math.Max(1, trend.Count - 1);
                float py = ty - (float)(th * (trend[i] - lo) / Math.Max(0.01, hi - lo));
                var pt = new Vector2(px, py);
                if (prev.HasValue) DrawLine(prev.Value, pt, UiTokens.Text, 1);
                prev = pt;
            }
            DrawString(data, new Vector2(rx + tw + 8, ty - th + 4), $"{hi:P0}", HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
            DrawString(data, new Vector2(rx + tw + 8, ty), $"{lo:P0}", HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
        }

        // (regenerating the training drills is a developer command — it lives in docs/, not
        // next to a key legend where it reads as a broken keybind)
        UiKit.KeyRow(this, data, new Vector2(margin, _h - 24), new[]
        {
            ("↑↓", "scroll"), ("Esc", "back"), ("T", "close"),
        });
    }
}
