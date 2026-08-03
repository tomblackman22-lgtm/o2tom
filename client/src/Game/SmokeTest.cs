using Godot;
using O2Tom.Core;

namespace O2Tom.Game;

/// <summary>
/// Headless end-to-end check (run with: godot --headless -- --smoke). Loads every shipped chart,
/// plays it perfectly via the real engine, and asserts the score math lands where the M1 doc
/// says it must. Exit code 0 = pass.
/// </summary>
public static class SmokeTest
{
    public static int Run(List<string> chartPaths)
    {
        int failures = 0;
        foreach (string path in chartPaths)
        {
            try
            {
                Chart chart = Chart.FromJson(Godot.FileAccess.GetFileAsString(path));
                failures += CheckPerfectPlay(path, chart);
                failures += CheckFullMiss(path, chart);
            }
            catch (Exception e)
            {
                GD.PrintErr($"SMOKE FAIL {path}: {e.Message}");
                failures++;
            }
        }
        GD.Print(failures == 0 ? "SMOKE PASS" : $"SMOKE: {failures} failure(s)");
        return failures == 0 ? 0 : 1;
    }

    private static int CheckPerfectPlay(string path, Chart chart)
    {
        var score = new ScoreState();
        var engine = new JudgeEngine(chart, new BeatJudge(chart.BuildBeatMap()), score);

        foreach (PlayNote note in engine.AllNotes.OrderBy(n => n.Chart.T))
        {
            JudgeEvent? head = engine.Press(note.Chart.Col, note.Chart.T);
            if (head?.Tier != JudgementTier.Cool)
                return Fail(path, $"perfect press at {note.Chart.T} judged {head?.Tier.ToString() ?? "null"}");
            if (note.Chart.IsLong)
            {
                JudgeEvent? tail = engine.Release(note.Chart.Col, note.Chart.TailT);
                if (tail?.Tier != JudgementTier.Cool)
                    return Fail(path, $"perfect release at {note.Chart.TailT} judged {tail?.Tier.ToString() ?? "null"}");
            }
        }

        int lnCount = chart.Notes.Count(n => n.IsLong);
        int expectedJudgements = chart.Notes.Count + lnCount;

        if (!engine.Finished) return Fail(path, "engine not finished after perfect play");
        if (score.CountOf(JudgementTier.Cool) != expectedJudgements)
            return Fail(path, $"expected {expectedJudgements} COOLs, got {score.CountOf(JudgementTier.Cool)}");
        if (score.MaxCombo != expectedJudgements)
            return Fail(path, $"expected max combo {expectedJudgements}, got {score.MaxCombo}");
        // 25 COOLs per jam (50-point bar, +2 each)
        if (score.JamCount != expectedJudgements / 25)
            return Fail(path, $"expected {expectedJudgements / 25} jams, got {score.JamCount}");
        if (score.Life != score.MaxLife) return Fail(path, "life not full after perfect play");
        if (score.Failed) return Fail(path, "failed flag set on perfect play");

        GD.Print($"  ok perfect-play {path}: {expectedJudgements} COOL, {score.JamCount} jams, score {score.Score}");
        return 0;
    }

    private static int CheckFullMiss(string path, Chart chart)
    {
        var score = new ScoreState(Rank.Normal, GaugeMode.Survival);
        var engine = new JudgeEngine(chart, new BeatJudge(chart.BuildBeatMap()), score);

        double end = chart.Notes.Max(n => n.TailT) + 5000;
        var events = new List<JudgeEvent>();
        // sweep in coarse steps so ordering bugs would surface
        for (double t = 0; t <= end; t += 100)
            events.AddRange(engine.Sweep(t));

        // skipped LN = ONE miss → total misses = note count
        if (score.CountOf(JudgementTier.Miss) != chart.Notes.Count)
            return Fail(path, $"expected {chart.Notes.Count} misses, got {score.CountOf(JudgementTier.Miss)}");
        if (!engine.Finished) return Fail(path, "engine not finished after full-miss sweep");
        if (score.Score != 0) return Fail(path, $"score should clamp to 0, got {score.Score}");
        if (!score.Failed) return Fail(path, "expected failed flag after full miss");
        if (score.RunEnded) return Fail(path, "survival mode must not end the run");

        GD.Print($"  ok full-miss {path}: {score.CountOf(JudgementTier.Miss)} MISS, life {score.Life}");
        return 0;
    }

    private static int Fail(string path, string message)
    {
        GD.PrintErr($"SMOKE FAIL {path}: {message}");
        return 1;
    }
}
