using O2Tom.Core;
using Xunit;

namespace O2Tom.Core.Tests;

public class PlayLogTests
{
    private static (ScoreState, HitRecorder) PlaySomething()
    {
        var score = new ScoreState();
        var recorder = new HitRecorder();
        var chart = new Chart();
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
        for (int i = 0; i < 30; i++)
            chart.Notes.Add(new ChartNote { T = 1000 + i * 500, Col = i % 7 });
        var engine = new JudgeEngine(chart, new BeatJudge(chart.BuildBeatMap()), score);
        for (int i = 0; i < 30; i++)
        {
            // alternate slightly-late COOLs and GOODs, one miss at the end
            double offset = i == 29 ? 400 : i % 2 == 0 ? 10 : 100;
            JudgeEvent? e = engine.Press(i % 7, 1000 + i * 500 + offset);
            if (e.HasValue) recorder.Add(e.Value);
        }
        foreach (JudgeEvent e in engine.Sweep(999999)) recorder.Add(e);
        return (score, recorder);
    }

    [Fact]
    public void RunSummary_BuildMatchesState()
    {
        (ScoreState score, HitRecorder recorder) = PlaySomething();
        RunSummary s = RunSummary.Build("Song", "NX", "2026-08-01T12:00:00", "beat", "survival", score, recorder, "r.json");

        Assert.Equal("Song|NX", s.ChartKey);
        Assert.Equal(score.CountOf(JudgementTier.Cool), s.Cool);
        Assert.Equal(score.CountOf(JudgementTier.Good), s.Good);
        Assert.Equal(1, s.Miss);
        Assert.Equal(score.Score, s.Score);
        Assert.Equal(30, s.TotalJudged);
        Assert.InRange(s.Accuracy, 0.5, 1.0);
    }

    [Fact]
    public void History_AppendLoadPreviousBest()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            (ScoreState score, HitRecorder recorder) = PlaySomething();
            RunSummary run1 = RunSummary.Build("Song", "NX", "2026-08-01T12:00:00", "beat", "survival", score, recorder, "a.json");
            RunSummary run2 = RunSummary.Build("Song", "NX", "2026-08-01T13:00:00", "beat", "survival", score, recorder, "b.json");
            run2.Cool += 5; run2.Miss = 0; run2.Score += 1000;   // strictly better
            RunSummary other = RunSummary.Build("Other", "EX", "2026-08-01T14:00:00", "beat", "survival", score, recorder, "c.json");

            PlayHistory.Append(path, run1);
            PlayHistory.Append(path, run2);
            PlayHistory.Append(path, other);

            Assert.Equal(3, PlayHistory.LoadAll(path).Count);
            Assert.Equal(2, PlayHistory.ForChart(path, "Song|NX").Count);

            RunSummary? best = PlayHistory.PreviousBest(path, "Song|NX");
            Assert.NotNull(best);
            Assert.Equal("b.json", best!.ReplayFile);

            Assert.Null(PlayHistory.PreviousBest(path, "Nope|HX"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void History_SkipsCorruptLines()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            (ScoreState score, HitRecorder recorder) = PlaySomething();
            PlayHistory.Append(path, RunSummary.Build("S", "NX", "t", "beat", "survival", score, recorder, "a.json"));
            File.AppendAllText(path, "{corrupt!!\n");
            PlayHistory.Append(path, RunSummary.Build("S", "NX", "t", "beat", "survival", score, recorder, "b.json"));
            Assert.Equal(2, PlayHistory.LoadAll(path).Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void History_RecoversFromTornFinalLine()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            (ScoreState score, HitRecorder recorder) = PlaySomething();
            PlayHistory.Append(path, RunSummary.Build("S", "NX", "t", "beat", "survival", score, recorder, "a.json"));
            File.AppendAllText(path, "{\"schema\":1,\"chartKey\":\"S|NX");   // torn write: no trailing newline
            PlayHistory.Append(path, RunSummary.Build("S", "NX", "t", "beat", "survival", score, recorder, "b.json"));
            List<RunSummary> all = PlayHistory.LoadAll(path);   // torn line skipped, next run intact
            Assert.Equal(2, all.Count);
            Assert.Equal("b.json", all[^1].ReplayFile);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DuoRunSummary_BuildsAndRoundTrips()
    {
        var p1 = new ScoreState();
        var p2 = new ScoreState();
        for (int i = 0; i < 10; i++) p1.Apply(JudgementTier.Cool);          // 100% accuracy
        for (int i = 0; i < 10; i++) p2.Apply(i < 5 ? JudgementTier.Cool : JudgementTier.Miss);

        DuoRunSummary s = DuoRunSummary.Build("Song", "NX", "2026-08-04T12:00:00",
            "TOM", p1, "MIA", p2, p2Level: 3, p1SevenKey: true);

        Assert.Equal(1.0, s.P1Accuracy, 6);
        Assert.Equal(0.5, s.P2Accuracy, 6);
        Assert.Equal("TOM", s.Winner);          // accuracy decides, not raw score
        Assert.Equal(10, s.P1MaxCombo);
        Assert.Equal(3, s.P2Level);
        Assert.True(s.P1SevenKey);

        DuoRunSummary back = System.Text.Json.JsonSerializer.Deserialize<DuoRunSummary>(
            System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.Equal(s.Title, back.Title);
        Assert.Equal(s.P2Name, back.P2Name);
        Assert.Equal(s.P1Accuracy, back.P1Accuracy);
        Assert.Equal(s.P2Score, back.P2Score);
        Assert.Equal(s.Winner, back.Winner);
        Assert.Equal(s.P1SevenKey, back.P1SevenKey);
        Assert.Equal(1, back.Schema);
    }

    [Fact]
    public void DuoRunSummary_EqualAccuracy_IsADraw()
    {
        var p1 = new ScoreState();
        var p2 = new ScoreState();
        p1.Apply(JudgementTier.Cool);
        p2.Apply(JudgementTier.Cool);
        DuoRunSummary s = DuoRunSummary.Build("S", "NX", "t", "TOM", p1, "MIA", p2, 1, false);
        Assert.Equal("", s.Winner);
    }

    [Fact]
    public void Replay_RoundTrips()
    {
        (ScoreState score, HitRecorder recorder) = PlaySomething();
        var replay = new ReplayFileModel
        {
            Summary = RunSummary.Build("Song", "NX", "t", "beat", "survival", score, recorder, "r.json"),
            Records = recorder.Records,
        };
        ReplayFileModel back = ReplayFileModel.FromJson(replay.ToJson());
        Assert.Equal(replay.Records.Count, back.Records.Count);
        Assert.Equal(replay.Summary.Score, back.Summary.Score);
        Assert.Equal(replay.Records[0].NoteT, back.Records[0].NoteT);
        Assert.Equal(replay.Records[^1].DeltaMs, back.Records[^1].DeltaMs);
    }
}
