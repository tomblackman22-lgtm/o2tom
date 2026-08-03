using O2Tom.Core;
using Xunit;

namespace O2Tom.Core.Tests;

public class BeatMapTests
{
    [Fact]
    public void ConstantBpm_BeatIsLinear()
    {
        var map = new BeatMap(new[] { (0.0, 120.0) });
        Assert.Equal(0, map.GetBeat(0), 10);
        Assert.Equal(1, map.GetBeat(500), 10);     // 120 BPM → 500 ms/beat
        Assert.Equal(4, map.GetBeat(2000), 10);
        Assert.Equal(-1, map.GetBeat(-500), 10);   // extrapolates before 0
    }

    [Fact]
    public void BpmChange_SlopeChangesAtBoundary()
    {
        // 120 BPM for 2s (4 beats), then 240 BPM (250 ms/beat)
        var map = new BeatMap(new[] { (0.0, 120.0), (2000.0, 240.0) });
        Assert.Equal(4, map.GetBeat(2000), 10);
        Assert.Equal(5, map.GetBeat(2250), 10);
        Assert.Equal(8, map.GetBeat(3000), 10);
        Assert.Equal(120, map.BpmAt(1999));
        Assert.Equal(240, map.BpmAt(2000));
    }

    [Fact]
    public void Stop_IsBpmZeroSegment_BeatFrozen()
    {
        // 120 BPM, stop [1000,1500), resume 120
        var map = new BeatMap(new[] { (0.0, 120.0), (1000.0, 0.0), (1500.0, 120.0) });
        Assert.Equal(2, map.GetBeat(1000), 10);
        Assert.Equal(2, map.GetBeat(1250), 10);  // frozen during stop
        Assert.Equal(2, map.GetBeat(1500), 10);
        Assert.Equal(3, map.GetBeat(2000), 10);
    }

    [Fact]
    public void InvalidMaps_Throw()
    {
        Assert.Throws<ArgumentException>(() => new BeatMap(Array.Empty<(double, double)>()));
        Assert.Throws<ArgumentException>(() => new BeatMap(new[] { (100.0, 120.0) }));
        Assert.Throws<ArgumentException>(() => new BeatMap(new[] { (0.0, 120.0), (500.0, 130.0), (400.0, 140.0) }));
    }
}

public class BeatJudgeTests
{
    // 120 BPM: 1 beat = 500 ms. Effective windows = threshold × 0.664 beats:
    // COOL ±0.1328 beats = ±66.4 ms; GOOD ±166 ms; BAD ±265.6 ms.
    private static BeatJudge MakeJudge() => new(new BeatMap(new[] { (0.0, 120.0) }));

    [Theory]
    [InlineData(0, JudgementTier.Cool)]
    [InlineData(66, JudgementTier.Cool)]     // just inside ±66.4
    [InlineData(-66, JudgementTier.Cool)]
    [InlineData(67, JudgementTier.Good)]     // just outside COOL
    [InlineData(165, JudgementTier.Good)]    // just inside ±166
    [InlineData(167, JudgementTier.Bad)]
    [InlineData(265, JudgementTier.Bad)]     // just inside ±265.6
    [InlineData(-265, JudgementTier.Bad)]
    [InlineData(267, JudgementTier.Miss)]
    public void Windows_MatchEffectiveBeatValues(double offsetMs, JudgementTier expected)
    {
        BeatJudge judge = MakeJudge();
        const double noteTime = 10000;
        double hit = judge.CalculateHit(noteTime, noteTime + offsetMs);
        Assert.Equal(expected, judge.Judge(hit));
    }

    [Fact]
    public void WindowsScaleWithBpm()
    {
        // 240 BPM: 1 beat = 250 ms → COOL = ±33.2 ms. 60 ms early is GOOD at 240, COOL at 120 (±66.4).
        var fast = new BeatJudge(new BeatMap(new[] { (0.0, 240.0) }));
        var slow = MakeJudge();
        Assert.Equal(JudgementTier.Good, fast.Judge(fast.CalculateHit(10000, 10000 - 60)));
        Assert.Equal(JudgementTier.Cool, slow.Judge(slow.CalculateHit(10000, 10000 - 60)));
    }

    [Fact]
    public void Accept_RejectsOnlyTooEarly()
    {
        BeatJudge judge = MakeJudge();
        const double noteTime = 10000;
        // 300 ms early (> BAD window 265.6): hit > 0.8 → rejected
        Assert.False(judge.Accept(judge.CalculateHit(noteTime, noteTime - 300)));
        // 200 ms early: inside BAD → accepted
        Assert.True(judge.Accept(judge.CalculateHit(noteTime, noteTime - 200)));
        // arbitrarily late: accepted (signed check has no lower bound; miss sweep handles it)
        Assert.True(judge.Accept(judge.CalculateHit(noteTime, noteTime + 1000)));
    }

    [Fact]
    public void Missed_FiresBeyondLateBadWindow()
    {
        BeatJudge judge = MakeJudge();
        const double noteTime = 10000;
        Assert.False(judge.Missed(judge.CalculateHit(noteTime, noteTime + 265)));
        Assert.True(judge.Missed(judge.CalculateHit(noteTime, noteTime + 267)));
    }
}

public class MsJudgeTests
{
    [Theory]
    [InlineData(41, JudgementTier.Cool)]
    [InlineData(-41, JudgementTier.Cool)]
    [InlineData(42, JudgementTier.Good)]
    [InlineData(125, JudgementTier.Good)]
    [InlineData(126, JudgementTier.Bad)]
    [InlineData(173, JudgementTier.Bad)]
    [InlineData(174, JudgementTier.Miss)]
    public void Windows_AreExactly41_125_173(double offsetMs, JudgementTier expected)
    {
        var judge = new MsJudge();
        Assert.Equal(expected, judge.Judge(judge.CalculateHit(5000, 5000 + offsetMs)));
    }
}
