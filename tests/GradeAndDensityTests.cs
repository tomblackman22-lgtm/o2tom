using O2Tom.Core;
using Xunit;

namespace O2Tom.Core.Tests;

public class GradeAndDensityTests
{
    [Theory]
    [InlineData(0.99, "S+")]
    [InlineData(0.98, "S+")]
    [InlineData(0.96, "S")]
    [InlineData(0.92, "A")]
    [InlineData(0.85, "B")]
    [InlineData(0.75, "C")]
    [InlineData(0.50, "D")]
    public void Grades_MapFromAccuracy(double acc, string expected) =>
        Assert.Equal(expected, GradeScale.ForAccuracy(acc));

    private static HitRecord Rec(double t, string tier, int col = 0) =>
        new() { SongTimeMs = t, NoteT = t, Col = col, Tier = tier, DeltaMs = tier == "Miss" ? null : 5 };

    [Fact]
    public void DensityBands_SlowCleanFastMessy_ProducesCeilingInsight()
    {
        var records = new List<HitRecord>();
        // slow section: 2 nps, all COOL (60 notes over 30 s)
        for (int i = 0; i < 60; i++) records.Add(Rec(i * 500, "Cool", i % 7));
        // fast section: ~12 nps, half misses (120 notes over 10 s)
        for (int i = 0; i < 120; i++) records.Add(Rec(100000 + i * 83, i % 2 == 0 ? "Miss" : "Cool", i % 7));

        var runs = new List<RunSummary>();
        StatsAggregate s = StatsAggregate.Build(runs, new[] { (IReadOnlyList<HitRecord>)records });

        DensityBand slow = s.DensityBands[0];
        DensityBand fast = s.DensityBands[^1];
        Assert.True(slow.Judged > 30 && slow.ProblemRate < 0.05, $"slow {slow.Judged}/{slow.ProblemRate}");
        Assert.True(fast.Judged > 30 && fast.ProblemRate > 0.3, $"fast {fast.Judged}/{fast.ProblemRate}");
        Assert.Contains(s.Insights, i => !i.Positive && i.Text.Contains("Speed ceiling"));
    }

    [Fact]
    public void CascadeRate_DetectsSnowballingMisses()
    {
        var records = new List<HitRecord>();
        // clustered misses: every miss followed by another within 2 s
        for (int i = 0; i < 200; i++) records.Add(Rec(i * 400, "Cool", i % 7));
        for (int i = 0; i < 10; i++)
        {
            records.Add(Rec(100000 + i * 5000, "Miss"));
            records.Add(Rec(100000 + i * 5000 + 800, "Miss", 2));
        }
        StatsAggregate s = StatsAggregate.Build(new List<RunSummary>(),
            new[] { (IReadOnlyList<HitRecord>)records.OrderBy(r => r.NoteT).ToList() });

        Assert.True(s.CascadeRate > 0.4, $"cascade {s.CascadeRate}");
    }

    /// <summary>A clean lane 0 and a broken lane 2 — enough for both column insights to fire.</summary>
    private static IReadOnlyList<HitRecord> OneSolidOneWeakColumn()
    {
        var records = new List<HitRecord>();
        for (int i = 0; i < 30; i++) records.Add(Rec(i * 500, "Cool", 0));
        for (int i = 0; i < 30; i++) records.Add(Rec(i * 500 + 100, i < 20 ? "Miss" : "Cool", 2));
        return records;
    }

    [Fact]
    public void ColumnInsights_NameTheKeysOfTheWidthThatWasPlayed()
    {
        var runs = new List<RunSummary>
        {
            new() { ChartKey = "A|HX|3K", Keys = 3, Cool = 90, Miss = 10, PlayedAt = "2026-08-01" },
        };
        StatsAggregate s = StatsAggregate.Build(runs, new[] { OneSolidOneWeakColumn() });

        Assert.Equal(3, s.Keys);
        Assert.Equal(3, s.Charts[0].Keys);
        // 3 keys is J K L — the run never had an S, F or Space to be weak on
        Assert.Contains(s.Insights, i => i.Positive && i.Text.StartsWith("J column"));
        Assert.Contains(s.Insights, i => !i.Positive && i.Text.StartsWith("L column"));
        Assert.DoesNotContain(s.Insights, i => i.Text.Contains("Space"));
    }

    [Fact]
    public void ColumnInsights_AreSuppressedWhenRunsSpanSeveralWidths()
    {
        var runs = new List<RunSummary>
        {
            new() { ChartKey = "A|HX|3K", Keys = 3, Cool = 90, Miss = 10, PlayedAt = "2026-08-01" },
            new() { ChartKey = "A|HX|7K", Keys = 7, Cool = 80, Miss = 20, PlayedAt = "2026-08-02" },
        };
        StatsAggregate s = StatsAggregate.Build(runs, new[] { OneSolidOneWeakColumn() });

        // column 0 is J on one run and S on the other: their average names no finger at all
        Assert.Equal(0, s.Keys);
        Assert.DoesNotContain(s.Insights, i => i.Text.Contains(" column "));
        Assert.NotEmpty(s.Insights);   // the width-independent coaching still runs
    }

    [Fact]
    public void AccuracyTrend_IsCappedButKeepsItsShape()
    {
        // 4000 runs climbing from 50% to 100%: the graph is ~400 px wide, so every extra segment
        // past that is sub-pixel work. Cap the points, keep the curve.
        var runs = new List<RunSummary>();
        for (int i = 0; i < 4000; i++)
            runs.Add(new RunSummary { ChartKey = "A|HX|7K", Keys = 7, Cool = 50 + i / 80, Miss = 50 - i / 80, PlayedAt = "2026-08-01" });

        StatsAggregate s = StatsAggregate.Build(runs, Array.Empty<IReadOnlyList<HitRecord>>());

        Assert.Equal(4000, s.RunCount);                                 // every run still counted
        Assert.InRange(s.AccuracyTrend.Count, 2, StatsAggregate.TrendPoints);
        Assert.True(s.AccuracyTrend[0] < s.AccuracyTrend[^1]);          // still rising
        Assert.InRange(s.AccuracyTrend[0], 0.50, 0.52);
        Assert.InRange(s.AccuracyTrend[^1], 0.98, 1.0);
        Assert.Contains(s.Insights, i => i.Positive && i.Text.StartsWith("Improving"));

        // a small history is left exactly as it was
        StatsAggregate small = StatsAggregate.Build(runs.Take(10).ToList(), Array.Empty<IReadOnlyList<HitRecord>>());
        Assert.Equal(10, small.AccuracyTrend.Count);
    }

    [Fact]
    public void Lifetime_AggregatesFromRuns()
    {
        var runs = new List<RunSummary>
        {
            new() { ChartKey = "A|HX", Cool = 96, Good = 2, Bad = 1, Miss = 1, MaxCombo = 500, Jams = 7, PlayedAt = "2026-08-01" },
            new() { ChartKey = "A|HX", Cool = 60, Good = 20, Bad = 10, Miss = 10, MaxCombo = 120, Jams = 2, PlayedAt = "2026-08-02" },
        };
        StatsAggregate s = StatsAggregate.Build(runs, Array.Empty<IReadOnlyList<HitRecord>>());
        Assert.Equal(9, s.TotalJams);
        Assert.Equal(500, s.BestComboEver);
        Assert.Equal(1, s.GradeCounts["S"]);    // run 1: (96 + 2·0.5)/100 = 97.0% → S
        Assert.Equal(1, s.GradeCounts["C"]);    // run 2: (60 + 20·0.5)/100 = 70.0% → C
    }
}
