using O2Tom.Core;
using Xunit;

namespace O2Tom.Core.Tests;

public class ScoreStateTests
{
    [Fact]
    public void JamBar_IsAPointsBar_25CoolsMakeAJam()
    {
        var s = new ScoreState();
        for (int i = 0; i < 24; i++) s.Apply(JudgementTier.Cool);
        Assert.Equal(48, s.JamBar);
        Assert.Equal(0, s.JamCount);
        s.Apply(JudgementTier.Cool);            // bar hits 50 → rollover
        Assert.Equal(0, s.JamBar);
        Assert.Equal(1, s.JamCount);
    }

    [Fact]
    public void JamBar_50GoodsMakeAJam()
    {
        var s = new ScoreState();
        for (int i = 0; i < 50; i++) s.Apply(JudgementTier.Good);
        Assert.Equal(1, s.JamCount);
        Assert.Equal(0, s.JamBar);
    }

    [Fact]
    public void BadAndMiss_ResetJamBarAndJamChain()
    {
        var s = new ScoreState();
        for (int i = 0; i < 25; i++) s.Apply(JudgementTier.Cool);   // 1 jam
        for (int i = 0; i < 10; i++) s.Apply(JudgementTier.Cool);   // bar at 20
        s.Apply(JudgementTier.Miss);
        Assert.Equal(0, s.JamBar);
        Assert.Equal(0, s.JamCount);   // the chain counter resets too
    }

    [Fact]
    public void TotalJams_CountsEveryJamEarned_EvenAfterTheChainResets()
    {
        var s = new ScoreState();
        for (int i = 0; i < 25; i++) s.Apply(JudgementTier.Cool);   // jam 1
        s.Apply(JudgementTier.Miss);                                // chain back to zero
        for (int i = 0; i < 25; i++) s.Apply(JudgementTier.Cool);   // jam 2
        Assert.Equal(1, s.JamCount);        // live chain — authentic, drives the HUD
        Assert.Equal(2, s.TotalJams);       // what the run actually earned
    }

    [Fact]
    public void Score_CoolIs200Plus10PerJam_AtMomentOfHit()
    {
        var s = new ScoreState();
        Assert.Equal(JudgementTier.Cool, s.Apply(JudgementTier.Cool));
        Assert.Equal(200, s.Score);                 // jam 0 → 200
        for (int i = 0; i < 24; i++) s.Apply(JudgementTier.Cool);   // completes jam 1
        long before = s.Score;
        s.Apply(JudgementTier.Cool);
        Assert.Equal(before + 210, s.Score);        // jam 1 → 210
    }

    [Fact]
    public void Score_GoodIs100()
    {
        var s = new ScoreState();
        Assert.Equal(JudgementTier.Good, s.Apply(JudgementTier.Good));   // §4, no pill involved
        Assert.Equal(100, s.Score);
    }

    [Fact]
    public void Score_MissClampsAtZero()
    {
        var s = new ScoreState();
        s.Apply(JudgementTier.Bad);                 // +4
        Assert.Equal(4, s.Score);
        s.Apply(JudgementTier.Miss);                // score < 10 → −score, not −10
        Assert.Equal(0, s.Score);
        s.Apply(JudgementTier.Miss);
        Assert.Equal(0, s.Score);
    }

    [Fact]
    public void Pills_EarnedAt15ConsecutiveCools_OverflowCarries_Max5()
    {
        var s = new ScoreState();
        for (int i = 0; i < 15; i++) s.Apply(JudgementTier.Cool);
        Assert.Equal(1, s.Pills);
        Assert.Equal(0, s.ConsecutiveCools);        // decremented by 15, remainder carries
        for (int i = 0; i < 14; i++) s.Apply(JudgementTier.Cool);
        Assert.Equal(1, s.Pills);
        s.Apply(JudgementTier.Cool);
        Assert.Equal(2, s.Pills);
        for (int i = 0; i < 15 * 10; i++) s.Apply(JudgementTier.Cool);
        Assert.Equal(5, s.Pills);                   // capped
    }

    [Fact]
    public void Pill_ConvertsBadToGood_KeepsComboAndJam()
    {
        var s = new ScoreState();
        for (int i = 0; i < 15; i++) s.Apply(JudgementTier.Cool);   // earn a pill; combo 15, bar 30
        long scoreBefore = s.Score;
        JudgementTier effective = s.Apply(JudgementTier.Bad);
        Assert.Equal(JudgementTier.Good, effective);
        Assert.Equal(0, s.Pills);
        Assert.Equal(16, s.Combo);                  // combo survives
        Assert.Equal(31, s.JamBar);                 // +1 like a GOOD, not reset
        Assert.Equal(scoreBefore + 100, s.Score);
        Assert.Equal(1, s.CountOf(JudgementTier.Good));
        Assert.Equal(0, s.CountOf(JudgementTier.Bad));  // counted as the effective tier
    }

    [Fact]
    public void GoodResetsCoolStreak_BadWithoutPillBreaksCombo()
    {
        var s = new ScoreState();
        for (int i = 0; i < 14; i++) s.Apply(JudgementTier.Cool);
        s.Apply(JudgementTier.Good);                // streak resets before pill earned
        Assert.Equal(0, s.Pills);
        Assert.Equal(0, s.ConsecutiveCools);
        Assert.Equal(15, s.Combo);
        s.Apply(JudgementTier.Bad);                 // no pill → combo breaks
        Assert.Equal(0, s.Combo);
        Assert.Equal(15, s.MaxCombo);
    }

    [Fact]
    public void MissResetsCoolStreak()
    {
        // §3.3: the pill streak is CONSECUTIVE COOLs. A miss in the middle is not a gap to be
        // stepped over — the 14 before it must count for nothing.
        var s = new ScoreState();
        for (int i = 0; i < 14; i++) s.Apply(JudgementTier.Cool);
        s.Apply(JudgementTier.Miss);
        Assert.Equal(0, s.ConsecutiveCools);
        for (int i = 0; i < 15; i++) s.Apply(JudgementTier.Cool);
        Assert.Equal(1, s.Pills);                   // one streak of 15, not 29 cools' worth of two
    }

    [Theory]
    [InlineData(Rank.Easy, 24000, 96)]
    [InlineData(Rank.Normal, 36000, 96)]
    [InlineData(Rank.Hard, 48000, 48)]
    public void Life_SizeAndCoolGainByRank(Rank rank, int expectedMax, int coolGain)
    {
        var s = new ScoreState(rank);
        Assert.Equal(expectedMax, s.MaxLife);
        Assert.Equal(expectedMax, s.Life);          // starts full — drain to test gain
        s.Apply(JudgementTier.Miss);                // −1440
        s.Apply(JudgementTier.Cool);
        Assert.Equal(expectedMax - 1440 + coolGain, s.Life);
    }

    [Fact]
    public void Life_ClampsAtFull_CoolsCannotBankHealing()
    {
        // §3.4 clamps BOTH ends. Without the top clamp a clean opening would bank invisible life
        // and the first misses of a song would cost nothing on the gauge.
        var s = new ScoreState(Rank.Easy);
        Assert.Equal(24000, s.Life);
        for (int i = 0; i < 5; i++) s.Apply(JudgementTier.Cool);
        Assert.Equal(24000, s.Life);
        s.Apply(JudgementTier.Miss);
        Assert.Equal(24000 - 1440, s.Life);          // the very next miss is charged in full
    }

    [Fact]
    public void Life_GoodHealsNothing_BadAndMissDrain_ClampsAtZero()
    {
        var s = new ScoreState(Rank.Normal, GaugeMode.Classic);
        s.Apply(JudgementTier.Bad);
        Assert.Equal(36000 - 240, s.Life);
        s.Apply(JudgementTier.Good);
        Assert.Equal(36000 - 240, s.Life);          // GOOD does not heal
        for (int i = 0; i < 30; i++) s.Apply(JudgementTier.Miss);
        Assert.Equal(0, s.Life);
        Assert.True(s.Failed);
        Assert.True(s.RunEnded);                    // Classic: run over
    }

    [Fact]
    public void Survival_RecordsFailureButRunContinues()
    {
        var s = new ScoreState(Rank.Normal, GaugeMode.Survival);
        for (int i = 0; i < 30; i++) s.Apply(JudgementTier.Miss);
        Assert.True(s.Failed);
        Assert.False(s.RunEnded);
    }

    [Fact]
    public void Practice_NoGauge()
    {
        var s = new ScoreState(Rank.Normal, GaugeMode.Practice);
        for (int i = 0; i < 100; i++) s.Apply(JudgementTier.Miss);
        Assert.Equal(s.MaxLife, s.Life);
        Assert.False(s.Failed);
    }
}
