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

        Assert.Equal("Song|NX|7K", s.ChartKey);
        Assert.Equal(7, s.Keys);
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
    public void History_KeepsEachKeyWidthsRecordApart()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            (ScoreState score, HitRecorder recorder) = PlaySomething();
            RunSummary easy = RunSummary.Build("Song", "NX", "2026-08-01T12:00:00", "beat", "survival", score, recorder, "three.json", keys: 3);
            easy.Cool += 10; easy.Miss = 0; easy.Score += 50_000;    // a 3-key fold is much easier
            RunSummary real = RunSummary.Build("Song", "NX", "2026-08-01T13:00:00", "beat", "survival", score, recorder, "seven.json", keys: 7);

            PlayHistory.Append(path, easy);
            PlayHistory.Append(path, real);

            Assert.Equal("Song|NX|3K", easy.ChartKey);
            Assert.Single(PlayHistory.ForChart(path, RunSummary.KeyOf("Song", "NX", 3)));
            // the easy narrow run must not sit on top of the 7-key record
            Assert.Equal("seven.json", PlayHistory.PreviousBest(path, RunSummary.KeyOf("Song", "NX", 7))!.ReplayFile);
            Assert.Equal("three.json", PlayHistory.PreviousBest(path, RunSummary.KeyOf("Song", "NX", 3))!.ReplayFile);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void History_PracticeRateRunsAreKeptButNeverOwnTheRecord()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            (ScoreState score, HitRecorder recorder) = PlaySomething();
            RunSummary slow = RunSummary.Build("Song", "NX", "2026-08-01T12:00:00", "beat", "survival",
                score, recorder, "slow.json", rate: 0.75);
            slow.Cool += 10; slow.Miss = 0; slow.Score += 50_000;   // 0.75× flatters everything
            RunSummary real = RunSummary.Build("Song", "NX", "2026-08-01T13:00:00", "beat", "survival",
                score, recorder, "real.json");

            PlayHistory.Append(path, slow);
            PlayHistory.Append(path, real);

            Assert.False(slow.AtFullRate);
            Assert.True(real.AtFullRate);
            // both runs are still there — the slow one is practice worth seeing…
            Assert.Equal(2, PlayHistory.ForChart(path, "Song|NX").Count);
            // …but the record is the one played at the real speed, however much worse it is
            Assert.Equal("real.json", PlayHistory.PreviousBest(path, "Song|NX")!.ReplayFile);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>The game does not re-read the history file on the way into every song — it holds a
    /// cached list and asks for the record over that. It used to ask with its own hand-written copy
    /// of the query, and that copy had lost the practice-rate clause, so a 0.75× run became the bar
    /// every full-speed attempt was measured against while this file's tests went on passing.
    /// One definition now, over runs in memory, and this is it.</summary>
    [Fact]
    public void BestOf_OverRunsInMemory_ExcludesPracticeRunsAndMatchesPreviousBest()
    {
        (ScoreState score, HitRecorder recorder) = PlaySomething();
        RunSummary slow = RunSummary.Build("Song", "NX", "2026-08-01T12:00:00", "beat", "survival",
            score, recorder, "slow.json", rate: 0.75);
        slow.Cool += 10; slow.Miss = 0; slow.Score += 50_000;
        RunSummary real = RunSummary.Build("Song", "NX", "2026-08-01T13:00:00", "beat", "survival",
            score, recorder, "real.json");
        RunSummary otherChart = RunSummary.Build("Other", "NX", "2026-08-01T14:00:00", "beat",
            "survival", score, recorder, "other.json");
        otherChart.Score += 90_000;

        var runs = new List<RunSummary> { slow, real, otherChart };
        Assert.Equal("real.json", PlayHistory.BestOf(runs, "Song|NX")!.ReplayFile);
        // a legacy key with no width segment still resolves to the 7-key era it was written in
        Assert.Equal("real.json", PlayHistory.BestOf(runs, "Song|NX|7K")!.ReplayFile);
        // and a chart with nothing but practice runs on it has no record at all — not the practice one
        Assert.Null(PlayHistory.BestOf(new List<RunSummary> { slow }, "Song|NX"));
    }

    [Fact]
    public void History_LinesWrittenBeforeRateExistedCountAsFullSpeed()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            Directory.CreateDirectory(dir);
            // a real schema-2 line: every run Tom has ever played, none of which carry "rate"
            File.WriteAllText(path,
                "{\"schema\":2,\"chartKey\":\"Song|NX|7K\",\"title\":\"Song\",\"difficulty\":\"NX\"," +
                "\"keys\":7,\"cool\":100,\"good\":0,\"bad\":0,\"miss\":0,\"score\":20000,\"replayFile\":\"old.json\"}\n");

            RunSummary old = PlayHistory.LoadAll(path).Single();
            Assert.Equal(1.0, old.Rate);
            Assert.True(old.AtFullRate);
            Assert.Equal("old.json", PlayHistory.PreviousBest(path, "Song|NX")!.ReplayFile);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void History_ExplicitJsonNullsAreNormalisedNotPropagated()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            Directory.CreateDirectory(dir);
            // valid JSON, hostile content: .NET 8 assigns an explicit null OVER the ""
            // initializer without throwing, so the corrupt-LINE skip cannot catch this shape —
            // and these strings are indexed and sliced inside draw code
            File.WriteAllText(path,
                "{\"schema\":2,\"title\":\"Song\",\"difficulty\":\"NX\",\"keys\":7,\"cool\":10," +
                "\"playedAt\":null,\"replayFile\":null,\"judgeMode\":null,\"gaugeMode\":null}\n");

            RunSummary s = PlayHistory.LoadAll(path).Single();
            Assert.Equal("", s.PlayedAt);
            Assert.Equal("", s.ReplayFile);
            Assert.Equal("", s.JudgeMode);
            Assert.Equal("", s.GaugeMode);
            Assert.Equal("Song|NX|7K", s.ChartKey);   // still resolves against the record tables
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void History_LegacyLinesLoadAsSevenKey()
    {
        string dir = Path.Combine(Path.GetTempPath(), "o2tom_test_" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "history.jsonl");
        try
        {
            Directory.CreateDirectory(dir);
            // exactly what schema 1 wrote: no "keys", no width in the chart key
            File.AppendAllText(path,
                "{\"schema\":1,\"chartKey\":\"Song|NX\",\"title\":\"Song\",\"difficulty\":\"NX\"," +
                "\"playedAt\":\"2026-07-01T10:00:00\",\"cool\":100,\"replayFile\":\"old.json\"}\n");

            RunSummary old = Assert.Single(PlayHistory.LoadAll(path));
            Assert.Equal(7, old.Keys);
            Assert.Equal("Song|NX|7K", old.ChartKey);
            // Tom's records still resolve, whether the caller knows about widths yet or not
            Assert.Equal("old.json", PlayHistory.PreviousBest(path, "Song|NX")!.ReplayFile);
            Assert.Equal("old.json", PlayHistory.PreviousBest(path, RunSummary.KeyOf("Song", "NX", 7))!.ReplayFile);
            Assert.Null(PlayHistory.PreviousBest(path, RunSummary.KeyOf("Song", "NX", 3)));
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
            "TOM", p1, "MIA", p2, p1Level: 20, p2Level: 3, p1Keys: 7, p2Keys: 3);

        Assert.Equal(1.0, s.P1Accuracy, 6);
        Assert.Equal(0.5, s.P2Accuracy, 6);
        Assert.Equal("TOM", s.Winner);          // accuracy decides, not raw score
        Assert.Equal(10, s.P1MaxCombo);
        Assert.Equal(20, s.P1Level);
        Assert.Equal(3, s.P2Level);
        Assert.Equal(7, s.P1Keys);
        Assert.Equal(3, s.P2Keys);
        Assert.True(s.HandicapKnown);
        Assert.False(s.MatchedLevels);          // a level-20 side did not beat a level-3 side fairly

        DuoRunSummary back = System.Text.Json.JsonSerializer.Deserialize<DuoRunSummary>(
            System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.Equal(s.Title, back.Title);
        Assert.Equal(s.P2Name, back.P2Name);
        Assert.Equal(s.P1Accuracy, back.P1Accuracy);
        Assert.Equal(s.P2Score, back.P2Score);
        Assert.Equal(s.Winner, back.Winner);
        Assert.Equal(s.P1Level, back.P1Level);
        Assert.Equal(s.P2Keys, back.P2Keys);
        Assert.Equal(2, back.Schema);
    }

    [Fact]
    public void DuoRunSummary_MatchedLevelsNeedsSameLevelAndWidth()
    {
        var p1 = new ScoreState();
        var p2 = new ScoreState();
        p1.Apply(JudgementTier.Cool);
        p2.Apply(JudgementTier.Miss);

        Assert.True(DuoRunSummary.Build("S", "NX", "t", "TOM", p1, "MIA", p2, 8, 8, 7, 7).MatchedLevels);
        Assert.False(DuoRunSummary.Build("S", "NX", "t", "TOM", p1, "MIA", p2, 8, 8, 7, 3).MatchedLevels);
        // a schema-1 race never recorded the terms, so it can never claim they matched
        var legacy = new DuoRunSummary { Schema = 1, P2Level = 2, P1Keys = 7 };
        Assert.False(legacy.HandicapKnown);
        Assert.False(legacy.MatchedLevels);
    }

    [Fact]
    public void DuoRunSummary_EqualAccuracy_IsADraw()
    {
        var p1 = new ScoreState();
        var p2 = new ScoreState();
        p1.Apply(JudgementTier.Cool);
        p2.Apply(JudgementTier.Cool);
        DuoRunSummary s = DuoRunSummary.Build("S", "NX", "t", "TOM", p1, "MIA", p2, 1, 1, 3, 3);
        Assert.Equal("", s.Winner);
    }

    [Fact]
    public void DuoRunSummary_MarginInsideDrawEpsilon_IsNotAWin()
    {
        // 200 notes each: player 1 is 0.25 points ahead — the screens print "IT'S A DRAW!",
        // so the record must not quietly add a win in the line underneath.
        var p1 = new ScoreState();
        var p2 = new ScoreState();
        for (int i = 0; i < 200; i++) p1.Apply(i == 0 ? JudgementTier.Good : JudgementTier.Cool);
        for (int i = 0; i < 200; i++) p2.Apply(i < 2 ? JudgementTier.Good : JudgementTier.Cool);

        DuoRunSummary s = DuoRunSummary.Build("S", "NX", "t", "TOM", p1, "MIA", p2, 8, 8, 7, 7);
        Assert.InRange(s.P1Accuracy - s.P2Accuracy, 0, DuoRunSummary.DrawEpsilon);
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
