using O2Tom.Core;
using Xunit;

namespace O2Tom.Core.Tests;

public class DuoChartTests
{
    private static Chart Make(params (double t, int col, double d)[] notes)
    {
        var chart = new Chart();
        chart.Meta.Title = "Song";
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
        foreach ((double t, int col, double d) in notes)
            chart.Notes.Add(new ChartNote { T = t, Col = col, D = d });
        return chart;
    }

    /// <summary>A dense 7-key chart: rolling chords across every source column, plus a hold.
    /// The fold has to make real decisions on this — a sparse chart survives any mapping.</summary>
    private static Chart Dense()
    {
        var notes = new List<(double, int, double)>();
        for (double t = 0; t < 12000; t += 125)
        {
            int shape = (int)(t / 125) % 5;
            int[] cols = shape switch
            {
                0 => new[] { 0, 3, 6 },
                1 => new[] { 1, 4 },
                2 => new[] { 2, 3, 5 },
                3 => new[] { 0, 1, 2 },
                _ => new[] { 4, 5, 6 },
            };
            foreach (int col in cols)
                notes.Add((t, col, shape == 2 && col == 3 ? 200 : 0));
        }
        return Make(notes.ToArray());
    }

    [Fact]
    public void Fold_MapsSevenLanesToThree()
    {
        Assert.Equal(0, DuoChart.FoldLane(0));
        Assert.Equal(0, DuoChart.FoldLane(1));
        Assert.Equal(1, DuoChart.FoldLane(2));
        Assert.Equal(1, DuoChart.FoldLane(3));
        Assert.Equal(1, DuoChart.FoldLane(4));
        Assert.Equal(2, DuoChart.FoldLane(5));
        Assert.Equal(2, DuoChart.FoldLane(6));
    }

    /// <summary>
    /// The fold is a deliberate table per width, not arithmetic: it mirrors the key layout the
    /// player is actually given (7 = S D F Space J K L, 6 = S D F J K L, 5 = S D Space J K,
    /// 4 = D F J K, 3 = J K L). An even squeeze puts the notes on the wrong fingers — pinning the
    /// exact mapping here means a "simplification" back to arithmetic fails loudly.
    /// </summary>
    [Theory]
    [InlineData(3, new[] { 0, 0, 1, 1, 1, 2, 2 })]
    [InlineData(4, new[] { 0, 0, 1, 1, 2, 3, 3 })]
    [InlineData(5, new[] { 0, 0, 1, 2, 3, 4, 4 })]
    [InlineData(6, new[] { 0, 1, 2, 2, 3, 4, 5 })]
    [InlineData(7, new[] { 0, 1, 2, 3, 4, 5, 6 })]
    public void FoldLane_UsesTheDeliberateTable_AtEveryWidth(int lanes, int[] expected)
    {
        for (int col = 0; col < JudgeEngine.Columns; col++)
            Assert.Equal(expected[col], DuoChart.FoldLane(col, lanes));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void ToLanes_AtEveryWidth_IsInRangeSortedAndPlayable(int lanes)
    {
        Chart src = Dense();
        var before = src.Notes.Select(n => (n.T, n.Col, n.D)).ToList();
        Chart folded = DuoChart.ToLanes(src, lanes);

        Assert.NotEmpty(folded.Notes);
        Assert.All(folded.Notes, n => Assert.InRange(n.Col, 0, lanes - 1));
        for (int i = 1; i < folded.Notes.Count; i++)
            Assert.True(folded.Notes[i].T >= folded.Notes[i - 1].T, $"{lanes} lanes: output is unsorted");

        // one finger per lane: no lane may be asked for two notes at once, or for a note that
        // lands while it is still holding one down
        var busyUntil = new double[lanes];
        for (int i = 0; i < lanes; i++) busyUntil[i] = double.MinValue;
        foreach (ChartNote n in folded.Notes)
        {
            Assert.True(n.T >= busyUntil[n.Col], $"{lanes} lanes: lane {n.Col} is double-booked at {n.T}ms");
            busyUntil[n.Col] = n.IsLong ? n.TailT : n.T;
        }

        Assert.True(folded.Notes.Count <= before.Count, $"{lanes} lanes: the fold invented notes");
        // library charts are shared between the two duo sides — folding must never edit the source
        Assert.Equal(before, src.Notes.Select(n => (n.T, n.Col, n.D)).ToList());
    }

    [Fact]
    public void ToLanes_AtSevenKeys_ReturnsTheSourceChartItself()
    {
        Chart src = Dense();
        Assert.Same(src, DuoChart.ToLanes(src, JudgeEngine.Columns));
        Assert.Same(src, DuoChart.ToLanes(src, 9));   // clamped, still the untouched original
    }

    [Fact]
    public void ToLanes_WiderKeepsMoreOfTheMusic()
    {
        Chart src = Dense();
        var kept = new int[8];
        for (int lanes = 3; lanes <= 7; lanes++) kept[lanes] = DuoChart.ToLanes(src, lanes).Notes.Count;

        // Each of 3 → 4 → 5 → 7 and 4 → 6 → 7 splits a lane the narrower width merged, so it can
        // only keep MORE of the chart. 5 → 6 is deliberately NOT in that chain: the 6-key layout
        // has no thumb, so Space merges into F and a chord on both loses a note there.
        Assert.True(kept[3] <= kept[4], $"3K kept {kept[3]}, 4K kept {kept[4]}");
        Assert.True(kept[4] <= kept[5], $"4K kept {kept[4]}, 5K kept {kept[5]}");
        Assert.True(kept[4] <= kept[6], $"4K kept {kept[4]}, 6K kept {kept[6]}");
        Assert.True(kept[5] <= kept[7], $"5K kept {kept[5]}, 7K kept {kept[7]}");
        Assert.True(kept[6] <= kept[7], $"6K kept {kept[6]}, 7K kept {kept[7]}");
        Assert.Equal(src.Notes.Count, kept[7]);
        Assert.True(kept[3] < kept[7], "the 3-key fold should be visibly easier than the source");
    }

    [Fact]
    public void ToThreeLanes_KeepsEveryNoteInRange_AndStaysSorted()
    {
        Chart src = Make((0, 0, 0), (500, 3, 0), (1000, 6, 0), (1500, 2, 0));
        Chart duo = DuoChart.ToThreeLanes(src);

        Assert.Equal(4, duo.Notes.Count);
        Assert.All(duo.Notes, n => Assert.InRange(n.Col, 0, DuoChart.Lanes - 1));
        for (int i = 1; i < duo.Notes.Count; i++)
            Assert.True(duo.Notes[i].T >= duo.Notes[i - 1].T);
    }

    [Fact]
    public void ToThreeLanes_CollapsesChordMembersLandingOnOneLane()
    {
        // cols 2,3,4 all fold to lane 1 at the same instant — only one survives
        Chart duo = DuoChart.ToThreeLanes(Make((1000, 2, 0), (1000, 3, 0), (1000, 4, 0)));
        Assert.Single(duo.Notes);
        Assert.Equal(1, duo.Notes[0].Col);
    }

    [Fact]
    public void ToThreeLanes_DropsNotesInsideAnActiveHold()
    {
        // a 1s hold on lane 0, then a note mid-hold on the same lane, then one after it ends
        Chart duo = DuoChart.ToThreeLanes(Make((0, 0, 1000), (500, 1, 0), (1200, 0, 0)));
        Assert.Equal(2, duo.Notes.Count);
        Assert.Equal(1000d, duo.Notes[0].D);   // the hold survived intact
        Assert.Equal(1200d, duo.Notes[1].T);
    }

    [Fact]
    public void ToThreeLanes_PreservesHoldDurations()
    {
        Chart duo = DuoChart.ToThreeLanes(Make((0, 6, 750)));
        Assert.Single(duo.Notes);
        Assert.True(duo.Notes[0].IsLong);
        Assert.Equal(750d, duo.Notes[0].D);
        Assert.Equal(750d, duo.Notes[0].TailT);
    }

    [Fact]
    public void Thin_EnforcesMinimumGap_AndRemovesChords()
    {
        Chart dense = Make((0, 0, 0), (100, 1, 0), (100, 2, 0), (200, 0, 0), (900, 1, 0));
        Chart thin = DuoChart.Thin(dense, 350);

        Assert.Equal(2, thin.Notes.Count);           // t=0 and t=900
        Assert.Equal(0d, thin.Notes[0].T);
        Assert.Equal(900d, thin.Notes[1].T);
    }

    [Fact]
    public void Thin_IsDeterministic()
    {
        Chart src = Make((0, 0, 0), (120, 4, 0), (700, 6, 200), (760, 1, 0), (2000, 3, 0));
        Chart a = DuoChart.Thin(DuoChart.ToThreeLanes(src));
        Chart b = DuoChart.Thin(DuoChart.ToThreeLanes(src));

        Assert.Equal(a.Notes.Count, b.Notes.Count);
        for (int i = 0; i < a.Notes.Count; i++)
        {
            Assert.Equal(a.Notes[i].T, b.Notes[i].T);
            Assert.Equal(a.Notes[i].Col, b.Notes[i].Col);
        }
    }

    [Fact]
    public void Thin_SpreadsAcrossAllThreeLanes_OnAChordHeavyChart()
    {
        // every 100ms, cycling chord shapes — the folded pattern a real chart produces
        var src = new List<(double, int, double)>();
        for (double t = 0; t < 6000; t += 100)
        {
            int shape = (int)(t % 300) / 100;
            foreach (int col in shape switch { 0 => new[] { 0, 3, 6 }, 1 => new[] { 0, 3 }, _ => new[] { 3, 6 } })
                src.Add((t, col, 0));
        }
        Chart folded = DuoChart.ToThreeLanes(Make(src.ToArray()));

        foreach (double gap in new[] { 650d, 500d, 380d, 260d })   // DuoSession levels 1-4
        {
            Chart thin = DuoChart.Thin(folded, gap);
            var used = new int[DuoChart.Lanes];
            foreach (ChartNote n in thin.Notes) used[n.Col]++;

            Assert.All(used, n => Assert.True(n > 0, $"gap {gap}: a lane is never played"));
            foreach (int n in used)
                Assert.True(n <= thin.Notes.Count * 0.6,
                    $"gap {gap}: one lane takes {n}/{thin.Notes.Count} of the notes");
        }
    }

    [Fact]
    public void Thin_SpreadsAcrossEveryLane_AtFiveKeys()
    {
        // player 2 is thinned AFTER folding to their own width, which is 3-7 — not always 3
        Chart folded = DuoChart.ToLanes(Dense(), 5);

        foreach (double gap in new[] { 650d, 500d, 380d, 260d })   // DuoSession levels 1-4
        {
            Chart thin = DuoChart.Thin(folded, gap);
            var used = new int[5];
            foreach (ChartNote n in thin.Notes) used[Math.Clamp(n.Col, 0, 4)]++;

            Assert.All(thin.Notes, n => Assert.InRange(n.Col, 0, 4));
            Assert.All(used, n => Assert.True(n > 0, $"gap {gap}: a lane is never played"));
            foreach (int n in used)
                Assert.True(n <= thin.Notes.Count * 0.5,
                    $"gap {gap}: one lane takes {n}/{thin.Notes.Count} of the notes");
        }
    }

    [Fact]
    public void Conversion_LeavesTheSourceChartUntouched()
    {
        Chart src = Make((1000, 2, 0), (1000, 3, 0), (1000, 4, 0));
        DuoChart.Thin(DuoChart.ToThreeLanes(src));

        Assert.Equal(3, src.Notes.Count);
        Assert.Equal(2, src.Notes[0].Col);
    }
}
