using O2Tom.Core;
using Xunit;

namespace O2Tom.Core.Tests;

public class JudgeEngineTests
{
    // 120 BPM throughout: COOL ±66.4 ms, GOOD ±166 ms, BAD ±265.6 ms.

    private static Chart MakeChart(params (double t, int col, double d)[] notes)
    {
        var chart = new Chart();
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
        foreach (var (t, col, d) in notes)
            chart.Notes.Add(new ChartNote { T = t, Col = col, D = d });
        return chart;
    }

    /// <summary>Variable-tempo chart — the windows follow the BPM at the note (§1.2).</summary>
    private static Chart MakeChart((double t, double bpm)[] bpmMap, params (double t, int col, double d)[] notes)
    {
        var chart = new Chart();
        foreach (var (t, bpm) in bpmMap)
            chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = t, Bpm = bpm });
        foreach (var (t, col, d) in notes)
            chart.Notes.Add(new ChartNote { T = t, Col = col, D = d });
        return chart;
    }

    private static JudgeEngine MakeEngine(Chart chart, out ScoreState score)
    {
        score = new ScoreState();
        return new JudgeEngine(chart, new BeatJudge(chart.BuildBeatMap()), score);
    }

    [Fact]
    public void Tap_OnTime_IsCool()
    {
        var engine = MakeEngine(MakeChart((1000, 3, 0)), out var score);
        JudgeEvent? e = engine.Press(3, 1000);
        Assert.NotNull(e);
        Assert.Equal(JudgementTier.Cool, e.Value.Tier);
        Assert.Equal(0, e.Value.DeltaMs, 10);
        Assert.Equal(1, score.Combo);
        Assert.True(engine.Finished);
    }

    [Fact]
    public void TooEarlyPress_DoesNotConsumeNote()
    {
        var engine = MakeEngine(MakeChart((1000, 3, 0)), out var score);
        Assert.Null(engine.Press(3, 700));          // 300 ms early > BAD window
        Assert.Equal(0, score.TotalJudged);
        JudgeEvent? e = engine.Press(3, 1010);      // note still there
        Assert.Equal(JudgementTier.Cool, e!.Value.Tier);
    }

    [Fact]
    public void TooLatePress_DoesNotConsumeNote_AndCannotCharge_A_Miss()
    {
        // §1.4: pressing outside ±BAD does nothing to the note — there is no way to hit a MISS by
        // pressing. A long frame can let a press land past the BAD edge before the sweep runs; the
        // note must simply stay queued and retire on the sweep, with no delta to skew the meter.
        var engine = MakeEngine(MakeChart((1000, 3, 0)), out var score);
        Assert.Null(engine.Press(3, 1300));         // 300 ms late > BAD window
        Assert.Equal(0, score.TotalJudged);
        Assert.Equal(new ScoreState().Life, score.Life);

        var events = engine.Sweep(1300);
        Assert.Equal(JudgementTier.Miss, Assert.Single(events).Tier);
        Assert.True(double.IsNaN(events[0].DeltaMs));
    }

    [Fact]
    public void EmptyColumnPress_IsNull()
    {
        var engine = MakeEngine(MakeChart((1000, 3, 0)), out _);
        Assert.Null(engine.Press(2, 1000));
    }

    [Fact]
    public void Sweep_MissesNotePastLateWindow()
    {
        var engine = MakeEngine(MakeChart((1000, 0, 0)), out var score);
        Assert.Empty(engine.Sweep(1265));           // still inside BAD window
        var events = engine.Sweep(1267);
        Assert.Single(events);
        Assert.Equal(JudgementTier.Miss, events[0].Tier);
        Assert.True(double.IsNaN(events[0].DeltaMs));
        Assert.Equal(1, score.CountOf(JudgementTier.Miss));
        Assert.True(engine.Finished);
    }

    [Fact]
    public void OnePress_ConsumesOneNote_EarliestFirst()
    {
        var engine = MakeEngine(MakeChart((1000, 0, 0), (1200, 0, 0)), out var score);
        JudgeEvent? e = engine.Press(0, 1150);
        // earliest note (1000) is consumed: 150 ms late → GOOD; note at 1200 untouched
        Assert.Equal(JudgementTier.Good, e!.Value.Tier);
        Assert.Equal(1, score.TotalJudged);
        JudgeEvent? e2 = engine.Press(0, 1200);
        Assert.Equal(JudgementTier.Cool, e2!.Value.Tier);
    }

    [Fact]
    public void LongNote_HeadAndTail_EachFullyJudged()
    {
        var engine = MakeEngine(MakeChart((1000, 2, 1000)), out var score);
        JudgeEvent? head = engine.Press(2, 1000);
        Assert.Equal(JudgementTier.Cool, head!.Value.Tier);
        Assert.False(head.Value.IsLnTail);
        Assert.Equal(1, score.Combo);

        JudgeEvent? tail = engine.Release(2, 2010); // 10 ms late on tail at 2000
        Assert.Equal(JudgementTier.Cool, tail!.Value.Tier);
        Assert.True(tail.Value.IsLnTail);
        Assert.Equal(2, score.Combo);               // two judgements, two combo
        Assert.Equal(2, score.TotalJudged);
        Assert.True(engine.Finished);
    }

    [Fact]
    public void LongNote_EarlyRelease_JudgedByHowEarly_NotAutoMiss()
    {
        var engine = MakeEngine(MakeChart((1000, 2, 1000)), out _);
        engine.Press(2, 1000);
        // release 150 ms before the tail → GOOD, not MISS
        JudgeEvent? tail = engine.Release(2, 1850);
        Assert.Equal(JudgementTier.Good, tail!.Value.Tier);
        // release 300 ms early would be MISS:
        var engine2 = MakeEngine(MakeChart((1000, 2, 1000)), out _);
        engine2.Press(2, 1000);
        Assert.Equal(JudgementTier.Miss, engine2.Release(2, 1700)!.Value.Tier);
    }

    [Fact]
    public void LongNote_HeldPastTailWindow_TailMissViaSweep()
    {
        var engine = MakeEngine(MakeChart((1000, 2, 1000)), out var score);
        engine.Press(2, 1000);
        Assert.Empty(engine.Sweep(2200));           // still within tail BAD window
        var events = engine.Sweep(2300);            // 300 ms past tail
        Assert.Single(events);
        Assert.Equal(JudgementTier.Miss, events[0].Tier);
        Assert.True(events[0].IsLnTail);
        Assert.Equal(1, score.CountOf(JudgementTier.Miss));
    }

    [Fact]
    public void SkippedLongNote_IsExactlyOneMiss()
    {
        var engine = MakeEngine(MakeChart((1000, 2, 1000)), out var score);
        var events = engine.Sweep(5000);            // way past everything
        Assert.Single(events);                      // ONE miss, tail never judged
        Assert.Equal(1, score.CountOf(JudgementTier.Miss));
        Assert.True(engine.Finished);
    }

    [Fact]
    public void WindowsTighten_AcrossAMidSongBpmChange()
    {
        // §1.2: the window follows the BPM AT THE NOTE. Same 60 ms error, two verdicts —
        // 0.12 beats at 120 BPM → hit 0.181 (COOL), 0.24 beats at 240 BPM → hit 0.361 (GOOD).
        var engine = MakeEngine(MakeChart(
            new[] { (0.0, 120.0), (10000.0, 240.0) },
            (5000, 0, 0), (12000, 1, 0)), out var score);

        JudgeEvent? before = engine.Press(0, 4940);
        Assert.Equal(JudgementTier.Cool, before!.Value.Tier);

        JudgeEvent? after = engine.Press(1, 11940);
        Assert.Equal(JudgementTier.Good, after!.Value.Tier);

        Assert.Equal(2, score.TotalJudged);
        Assert.True(engine.Finished);
    }

    [Fact]
    public void InteriorBpmZeroStop_StillMissesAndKeepsTimesFinite()
    {
        // A STOP is a BPM-0 segment (BeatMap.cs:42): beats freeze, so a press during the stop is
        // still "too early", and the note must MISS once real beats resume — never hang the run.
        var engine = MakeEngine(MakeChart(
            new[] { (0.0, 120.0), (4000.0, 0.0), (6000.0, 120.0) },
            (8000, 0, 0)), out var score);

        Assert.Null(engine.Press(0, 5000));         // inside the stop: far too early, note untouched
        Assert.Equal(0, score.TotalJudged);

        Assert.Empty(engine.Sweep(8200));           // still inside the BAD window (±265.6 ms)
        var events = engine.Sweep(8300);
        Assert.Single(events);
        Assert.Equal(JudgementTier.Miss, events[0].Tier);
        Assert.True(double.IsFinite(events[0].NoteTimeMs));
        Assert.True(double.IsFinite(events[0].SongTimeMs));
        Assert.True(engine.Finished);

        // and a note judged by a press across the same stop yields a finite delta
        var engine2 = MakeEngine(MakeChart(
            new[] { (0.0, 120.0), (4000.0, 0.0), (6000.0, 120.0) },
            (8000, 0, 0)), out _);
        JudgeEvent? hit = engine2.Press(0, 8000);
        Assert.Equal(JudgementTier.Cool, hit!.Value.Tier);
        Assert.True(double.IsFinite(hit.Value.DeltaMs));
    }

    [Fact]
    public void TapBehindAnActiveHold_MissesOnTime_NotWhenTheHoldEnds()
    {
        // A tap inside an open LN is a real O2Jam pattern (OjnConverter warns on it). The hold owns
        // the column's cursor, so the tap must still be swept on its own schedule — a whole second
        // early here, not when the tail at 3000 finally retires.
        var engine = MakeEngine(MakeChart((1000, 2, 2000), (2000, 2, 0)), out var score);
        Assert.Equal(JudgementTier.Cool, engine.Press(2, 1000)!.Value.Tier);

        Assert.Empty(engine.Sweep(2200));               // tap still inside its BAD window
        var events = engine.Sweep(2300);
        JudgeEvent miss = Assert.Single(events);
        Assert.Equal(JudgementTier.Miss, miss.Tier);
        Assert.False(miss.IsLnTail);
        Assert.Equal(2000, miss.NoteTimeMs);
        Assert.True(double.IsNaN(miss.DeltaMs));
        Assert.Equal(1, score.CountOf(JudgementTier.Miss));

        // the hold is untouched and still releases normally
        Assert.Equal(JudgementTier.Cool, engine.Release(2, 3000)!.Value.Tier);
        Assert.True(engine.Finished);
    }

    [Fact]
    public void ReleaseWithoutHold_IsNull()
    {
        var engine = MakeEngine(MakeChart((1000, 2, 0)), out _);
        Assert.Null(engine.Release(2, 1000));
    }
}

public class ChartModelTests
{
    [Fact]
    public void RoundTrip_PreservesTimingsExactly()
    {
        var chart = new Chart();
        chart.Meta.Title = "rt";
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 128.333333333333 });
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 4321.0987654321, Bpm = 0 });
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 5000.5, Bpm = 200.25 });
        chart.Notes.Add(new ChartNote { T = 1234.56789012345, Col = 6, D = 987.654321 });

        Chart back = Chart.FromJson(chart.ToJson());
        Assert.Equal(chart.Timing.BpmMap[0].Bpm, back.Timing.BpmMap[0].Bpm);
        Assert.Equal(chart.Timing.BpmMap[1].TimeMs, back.Timing.BpmMap[1].TimeMs);
        Assert.Equal(chart.Notes[0].T, back.Notes[0].T);
        Assert.Equal(chart.Notes[0].D, back.Notes[0].D);
    }

    [Fact]
    public void Validation_RejectsBadCharts()
    {
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[]},"notes":[]}
            """));
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":120}]},
             "notes":[{"t":100,"col":9,"d":0}]}
            """));
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":120}]},
             "notes":[{"t":200,"col":0,"d":0},{"t":100,"col":0,"d":0}]}
            """));
    }

    [Fact]
    public void Validation_RejectsDegenerateTempo()
    {
        // BPM 0 at either end freezes time: every note judges COOL, nothing ever misses,
        // the song never ends. Interior BPM 0 must stay legal — that is a STOP.
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":0}]},"notes":[]}
            """));
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":120},{"timeMs":5000,"bpm":0}]},
             "notes":[]}
            """));
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":-120}]},"notes":[]}
            """));
        // 1e400 overflows to Infinity in the JSON reader rather than throwing
        // (a bare NaN literal is not valid JSON, so NaN cannot reach Validate this way)
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":1e400}]},"notes":[]}
            """));
        Assert.Throws<InvalidDataException>(() => Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":120}]},
             "notes":[{"t":1e400,"col":0,"d":0}]}
            """));

        // interior stop still loads
        Chart ok = Chart.FromJson("""
            {"formatVersion":1,"timing":{"bpmMap":[{"timeMs":0,"bpm":120},{"timeMs":4000,"bpm":0},
             {"timeMs":6000,"bpm":120}]},"notes":[{"t":1000,"col":0,"d":0}]}
            """);
        Assert.Equal(3, ok.Timing.BpmMap.Count);
    }

    [Fact]
    public void UnknownFields_AreIgnored()
    {
        Chart chart = Chart.FromJson("""
            {"formatVersion":1,"futureField":{"x":1},
             "timing":{"bpmMap":[{"timeMs":0,"bpm":120}]},
             "notes":[{"t":100,"col":0,"d":0,"newThing":true}]}
            """);
        Assert.Single(chart.Notes);
    }
}
