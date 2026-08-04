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
    public void Conversion_LeavesTheSourceChartUntouched()
    {
        Chart src = Make((1000, 2, 0), (1000, 3, 0), (1000, 4, 0));
        DuoChart.Thin(DuoChart.ToThreeLanes(src));

        Assert.Equal(3, src.Notes.Count);
        Assert.Equal(2, src.Notes[0].Col);
    }
}
