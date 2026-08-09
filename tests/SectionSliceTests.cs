using O2Tom.Core;
using O2Tom.Core.Ojn;
using Xunit;

namespace O2Tom.Core.Tests;

public class SectionSliceTests
{
    /// <summary>Notes every 400 ms from 1000 ms, each with its own keysound, plus a BGM bed.</summary>
    private static OjnPlayableChart MakeSource(int notes = 100, int bgmEvents = 100)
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
        for (int i = 0; i < bgmEvents; i++) bgm.Add(new BgmEvent(1000 + i * 400, 100 + i % 10, 1f, 0f));
        return new OjnPlayableChart { Chart = chart, NoteSounds = sounds, Bgm = bgm, Warnings = new List<string>() };
    }

    [Fact]
    public void Slice_KeepsOnlyTheSection_AtItsOriginalTimes()
    {
        OjnPlayableChart src = MakeSource();
        OjnPlayableChart lap = SectionSlice.Slice(src, 10_000, 14_000, leadInMs: 2000);

        Assert.NotEmpty(lap.Chart.Notes);
        Assert.All(lap.Chart.Notes, n => Assert.InRange(n.T, 10_000, 14_000));
        // NOT rebased to zero: the BPM map and the beat-based judge are anchored to song time,
        // so a rebase would silently re-time every window in the section
        Assert.True(lap.Chart.Notes[0].T >= 10_000);
        Assert.Equal(100, src.Chart.Notes.Count);          // the source is reusable, lap after lap
        Assert.All(lap.Chart.Notes, n => Assert.True(lap.NoteSounds.ContainsKey(n)));
    }

    [Fact]
    public void Slice_DemotesTheRestOfTheSongToBackgroundMusic()
    {
        OjnPlayableChart src = MakeSource();
        OjnPlayableChart lap = SectionSlice.Slice(src, 10_000, 14_000, leadInMs: 2000);

        // the run-in still sounds like the record: notes before the section play themselves
        Assert.Contains(lap.Bgm, e => e.TimeMs >= 8_000 && e.TimeMs < 10_000);
        // and nothing outside the lap window is scheduled at all
        Assert.All(lap.Bgm, e => Assert.InRange(e.TimeMs, 8_000, 14_000 + SectionSlice.TailGraceMs));
    }

    [Fact]
    public void Slice_DropsALongNoteThatStartedBeforeTheSection()
    {
        var chart = new Chart();
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
        var straddling = new ChartNote { T = 9_000, Col = 0, D = 3_000 };   // head out, tail in
        var inside = new ChartNote { T = 11_000, Col = 1, D = 500 };
        chart.Notes.Add(straddling);
        chart.Notes.Add(inside);
        var sounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance)
        {
            [straddling] = new KeysoundRef(1, 1f, 0f),
            [inside] = new KeysoundRef(2, 1f, 0f),
        };
        var src = new OjnPlayableChart
        { Chart = chart, NoteSounds = sounds, Bgm = new List<BgmEvent>(), Warnings = new List<string>() };

        OjnPlayableChart lap = SectionSlice.Slice(src, 10_000, 12_000, leadInMs: 2000);

        // a clipped LN is a tail the player is asked to release without having pressed the head:
        // JudgeEngine.Release returns null for it and the sweep banks a MISS nobody could avoid
        Assert.Single(lap.Chart.Notes);
        Assert.Equal(11_000, lap.Chart.Notes[0].T);
        Assert.Contains(lap.Bgm, e => e.TimeMs == 9_000);   // it still SOUNDS, it is just not played
    }

    [Fact]
    public void LapEnd_OutlastsALongNoteHangingOffTheSectionEnd()
    {
        var chart = new Chart();
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
        chart.Notes.Add(new ChartNote { T = 11_900, Col = 0, D = 2_000 });   // ends at 13,900

        double end = SectionSlice.LapEndMs(chart, toMs: 12_000);

        Assert.Equal(13_900 + SectionSlice.TailGraceMs, end);
        Assert.Equal(12_000 + SectionSlice.TailGraceMs, SectionSlice.LapEndMs(new Chart(), 12_000));
    }

    [Fact]
    public void LapEnd_OutlastsTheMissBoundaryOnSlowCharts()
    {
        var chart = new Chart();
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 80 });
        chart.Notes.Add(new ChartNote { T = 12_000, Col = 0 });

        // 80 BPM beat-mode BAD window = 0.664 × 0.8 × 60000 / 80 ≈ 398 ms — wider than the flat
        // 300 ms grace. A lap that ends before the sweep's boundary tears down a note the full
        // song would bank as a MISS, so the wider of the two must win.
        double badMs = BeatJudge.Normaliser * BeatJudge.BadThreshold * 60_000.0 / 80;
        Assert.True(badMs > SectionSlice.TailGraceMs);
        Assert.Equal(12_000 + badMs, SectionSlice.LapEndMs(chart, 12_000, badMs), 3);
        // and on fast charts the breath still applies — the grace never shrinks
        Assert.Equal(12_000 + SectionSlice.TailGraceMs, SectionSlice.LapEndMs(chart, 12_000, 100.0));
    }

    [Fact]
    public void LeadIn_IsTwoBarsAtTheTempoWhereTheSectionStarts()
    {
        var beats = new BeatMap(new List<(double, double)> { (0, 120), (30_000, 240) });

        Assert.Equal(4000, SectionSlice.LeadInMs(beats, 10_000), 3);   // 8 beats at 120 BPM
        Assert.Equal(2000, SectionSlice.LeadInMs(beats, 40_000), 3);   // 8 beats at 240 BPM
    }

    [Fact]
    public void Slice_TakesTheWindowEvenIfTheMarksArriveBackwards()
    {
        OjnPlayableChart src = MakeSource();
        OjnPlayableChart forwards = SectionSlice.Slice(src, 10_000, 14_000, 2000);
        OjnPlayableChart backwards = SectionSlice.Slice(src, 14_000, 10_000, 2000);

        Assert.Equal(forwards.Chart.Notes.Count, backwards.Chart.Notes.Count);
    }
}
