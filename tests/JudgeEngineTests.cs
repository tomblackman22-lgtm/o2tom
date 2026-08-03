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
