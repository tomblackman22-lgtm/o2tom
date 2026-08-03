using O2Tom.Core;
using O2Tom.Core.Ojn;
using Xunit;

namespace O2Tom.Core.Tests;

public class ChartRemixerTests
{
    private static OjnPlayableChart MakeSource(int notes, int bgmEvents)
    {
        var chart = new Chart();
        chart.Meta.Title = "Song";
        chart.Meta.Difficulty.Name = "HX";
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
        var sounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < notes; i++)
        {
            var n = new ChartNote { T = 1000 + i * 400, Col = i % 7 };
            chart.Notes.Add(n);
            sounds[n] = new KeysoundRef(i % 20, 1f, 0f);
        }
        var bgm = new List<BgmEvent>();
        for (int i = 0; i < bgmEvents; i++)
            bgm.Add(new BgmEvent(1200 + i * 400, 100 + i % 10, 1f, 0f));
        return new OjnPlayableChart { Chart = chart, NoteSounds = sounds, Bgm = bgm, Warnings = new List<string>() };
    }

    [Fact]
    public void RaisingLevel_AddsNotes_FromBgmFirst()
    {
        OjnPlayableChart src = MakeSource(100, 80);
        OjnPlayableChart remix = ChartRemixer.Remix(src, 19, 35);

        Assert.True(remix.Chart.Notes.Count > 130, $"got {remix.Chart.Notes.Count}");
        Assert.True(remix.Bgm.Count < 80);                       // some promoted
        Assert.Equal(100, src.Chart.Notes.Count);                // source untouched
        Assert.Equal("C35", remix.Chart.Meta.Difficulty.Name);
        // every promoted note carries a real keysound
        foreach (ChartNote n in remix.Chart.Notes)
            Assert.True(remix.NoteSounds.ContainsKey(n));
    }

    [Fact]
    public void Constraints_HoldAfterRemix()
    {
        OjnPlayableChart remix = ChartRemixer.Remix(MakeSource(120, 200), 10, 40);
        var byCol = remix.Chart.Notes.GroupBy(n => n.Col);
        foreach (var lane in byCol)
        {
            var sorted = lane.OrderBy(n => n.T).ToList();
            for (int i = 1; i < sorted.Count; i++)
                Assert.True(sorted[i].T - sorted[i - 1].TailT >= 59.0,
                    $"col {lane.Key}: gap {sorted[i].T - sorted[i - 1].TailT}");
        }
        // sorted output
        for (int i = 1; i < remix.Chart.Notes.Count; i++)
            Assert.True(remix.Chart.Notes[i].T >= remix.Chart.Notes[i - 1].T);
    }

    [Fact]
    public void LoweringLevel_DemotesNotesToBgm_KeepsMusicComplete()
    {
        OjnPlayableChart src = MakeSource(100, 10);
        OjnPlayableChart remix = ChartRemixer.Remix(src, 30, 12);

        Assert.True(remix.Chart.Notes.Count < 60, $"got {remix.Chart.Notes.Count}");
        // total sound events preserved: playable + bgm == original playable + bgm
        Assert.Equal(110, remix.Chart.Notes.Count + remix.Bgm.Count);
    }

    [Fact]
    public void RemixedChart_PlaysThroughJudgeEngine()
    {
        OjnPlayableChart remix = ChartRemixer.Remix(MakeSource(60, 60), 15, 30);
        var score = new ScoreState();
        var engine = new JudgeEngine(remix.Chart, new BeatJudge(remix.Chart.BuildBeatMap()), score);
        foreach (ChartNote n in remix.Chart.Notes.OrderBy(n => n.T))
        {
            JudgeEvent? e = engine.Press(n.Col, n.T);
            Assert.Equal(JudgementTier.Cool, e!.Value.Tier);
            if (n.IsLong) engine.Release(n.Col, n.TailT);
        }
        Assert.True(engine.Finished);
    }
}
