namespace O2Tom.Core;

/// <summary>Accuracy → letter grade, O2Jam-flavoured.</summary>
public static class GradeScale
{
    public static string ForAccuracy(double acc) => acc switch
    {
        >= 0.98 => "S+",
        >= 0.95 => "S",
        >= 0.90 => "A",
        >= 0.80 => "B",
        >= 0.70 => "C",
        _ => "D",
    };
}

/// <summary>Accuracy within one local-density band (notes/sec around each judged note).</summary>
public sealed class DensityBand
{
    public required string Label { get; init; }
    public required double MinNps { get; init; }
    public int Judged;
    public int Problems;
    public double ProblemRate => Judged > 0 ? (double)Problems / Judged : 0;
}

public sealed class ColumnAggregate
{
    public int Total;
    public int Miss;
    public int Bad;
    public double DeltaSum;
    public int DeltaCount;

    public double ProblemRate => Total > 0 ? (double)(Miss + Bad) / Total : 0;
    public double MeanMs => DeltaCount > 0 ? DeltaSum / DeltaCount : 0;
}

public sealed class ChartAggregate
{
    public required string ChartKey { get; init; }
    /// <summary>Key width these runs were played at — part of the chart's identity.</summary>
    public int Keys;
    public int Runs;
    public double BestAccuracy;
    public double LatestAccuracy;
    public long BestScore;
    public string LastPlayed = "";
}

/// <summary>One rule-based insight for the stats screen: something going well or badly.</summary>
public readonly record struct Insight(bool Positive, string Text);

/// <summary>
/// Aggregates the full play history + raw replay records into the in-game stats view:
/// per-column weakness, LN/chord patterns, timing bias, trends, and plain-English insights.
/// Pure C# — the Godot layer only supplies file contents.
/// </summary>
public sealed class StatsAggregate
{
    public int RunCount;
    public int RecordCount;
    /// <summary>The key width every aggregated run was played at, or 0 when they span more than
    /// one. Column 0 is a different physical key at 3 keys than at 7, so a mixed set has no
    /// per-finger meaning at all — anything that names a column must check this first.</summary>
    public int Keys;
    public ColumnAggregate[] Columns { get; } = new ColumnAggregate[7];
    public double LnHeadProblemRate;
    public double LnTailProblemRate;
    public double ChordProblemRate;
    public double SingleProblemRate;
    public double OverallMeanMs;
    public double OverallStdMs;
    public List<ChartAggregate> Charts { get; } = new();
    /// <summary>Accuracy per run, chronological — the trend line. Downsampled to at most
    /// <see cref="TrendPoints"/> bucket means; see Build.</summary>
    public List<double> AccuracyTrend { get; } = new();
    /// <summary>Points the trend line is capped at — one per pixel of the ~400 px stats graph.
    /// The screen redraws a line segment per point every frame, so an uncapped history costs
    /// frames for segments narrower than a pixel.</summary>
    public const int TrendPoints = 400;
    public List<Insight> Insights { get; } = new();

    // ---- new: speed ceiling, tilt, lifetime ----
    public DensityBand[] DensityBands { get; } =
    {
        new() { Label = "<4 nps", MinNps = 0 },
        new() { Label = "4-6", MinNps = 4 },
        new() { Label = "6-8", MinNps = 6 },
        new() { Label = "8-10", MinNps = 8 },
        new() { Label = "10+", MinNps = 10 },
    };
    /// <summary>P(another BAD/MISS within 2 s after a miss) vs the baseline problem rate.</summary>
    public double CascadeRate;
    public double BaselineProblemRate;
    public int TotalJams;
    public int BestComboEver;
    public double TotalPlayMs;
    public Dictionary<string, int> GradeCounts { get; } = new();

    public static StatsAggregate Build(List<RunSummary> runs, IEnumerable<IReadOnlyList<HitRecord>> replayRecords)
    {
        var s = new StatsAggregate { RunCount = runs.Count };
        for (int i = 0; i < 7; i++) s.Columns[i] = new ColumnAggregate();

        // one width across the whole history, or 0 for a mix — the column table below pools every
        // run into seven slots, and those slots only name fingers if every run used the same keys
        int[] widths = runs.Select(r => RunSummary.NormaliseKeys(r.Keys)).Distinct().ToArray();
        s.Keys = widths.Length == 1 ? widths[0] : 0;

        // ---- per-run history ----
        var byChart = new Dictionary<string, ChartAggregate>();
        foreach (RunSummary run in runs)
        {
            s.AccuracyTrend.Add(run.Accuracy);
            s.TotalJams += run.Jams;
            // the same line the menu and the personal best draw: every attempt counts towards
            // "what you did", only full-rate ones count towards "your best". A chart at 0.75× is
            // an easier chart, so a slowed run may not own a BEST column anywhere.
            if (run.AtFullRate && run.MaxCombo > s.BestComboEver) s.BestComboEver = run.MaxCombo;
            string grade = GradeScale.ForAccuracy(run.Accuracy);
            s.GradeCounts[grade] = s.GradeCounts.GetValueOrDefault(grade) + 1;
            if (!byChart.TryGetValue(run.ChartKey, out ChartAggregate? c))
                byChart[run.ChartKey] = c = new ChartAggregate
                    { ChartKey = run.ChartKey, Keys = RunSummary.NormaliseKeys(run.Keys) };
            c.Runs++;
            c.LatestAccuracy = run.Accuracy;
            c.LastPlayed = run.PlayedAt;
            if (run.AtFullRate && run.Accuracy > c.BestAccuracy) c.BestAccuracy = run.Accuracy;
            if (run.AtFullRate && run.Score > c.BestScore) c.BestScore = run.Score;
        }
        s.Charts.AddRange(byChart.Values.OrderByDescending(c => c.LastPlayed));
        Downsample(s.AccuracyTrend, TrendPoints);   // bound the graph's per-frame work, once, here

        // ---- raw records ----
        int lnHeadProblems = 0, lnHeads = 0, lnTailProblems = 0, lnTails = 0;
        int chordProblems = 0, chordNotes = 0, singleProblems = 0, singleNotes = 0;
        var deltas = new List<double>();

        int missFollowed = 0, missTotal = 0;

        foreach (IReadOnlyList<HitRecord> records in replayRecords)
        {
            var chordSizes = records.GroupBy(r => Math.Round(r.NoteT, 1))
                .ToDictionary(g => g.Key, g => g.Count());

            // local density + cascade need time-ordered records
            var ordered = records.OrderBy(r => r.NoteT).ToList();
            if (ordered.Count > 0)
                s.TotalPlayMs += Math.Max(0, ordered[^1].NoteT - ordered[0].NoteT);
            for (int i = 0; i < ordered.Count; i++)
            {
                HitRecord r = ordered[i];
                // notes within ±1 s → local NPS
                int nearby = 0;
                for (int j = i - 1; j >= 0 && ordered[j].NoteT >= r.NoteT - 1000; j--) nearby++;
                for (int j = i + 1; j < ordered.Count && ordered[j].NoteT <= r.NoteT + 1000; j++) nearby++;
                double nps = (nearby + 1) / 2.0;
                DensityBand band = s.DensityBands[^1];
                foreach (DensityBand candidate in s.DensityBands)
                    if (nps >= candidate.MinNps) band = candidate;
                band.Judged++;
                if (r.Tier is "Bad" or "Miss") band.Problems++;

                // cascade: does a miss have company within the next 2 s?
                if (r.Tier == "Miss")
                {
                    missTotal++;
                    for (int j = i + 1; j < ordered.Count && ordered[j].NoteT <= r.NoteT + 2000; j++)
                        if (ordered[j].Tier is "Bad" or "Miss") { missFollowed++; break; }
                }
            }

            foreach (HitRecord r in records)
            {
                s.RecordCount++;
                bool problem = r.Tier is "Bad" or "Miss";
                if (r.Col is >= 0 and < 7)
                {
                    ColumnAggregate col = s.Columns[r.Col];
                    col.Total++;
                    if (r.Tier == "Miss") col.Miss++;
                    else if (r.Tier == "Bad") col.Bad++;
                    if (r.DeltaMs.HasValue) { col.DeltaSum += r.DeltaMs.Value; col.DeltaCount++; deltas.Add(r.DeltaMs.Value); }
                }
                if (r.LnTail) { lnTails++; if (problem) lnTailProblems++; }
                else { lnHeads++; if (problem) lnHeadProblems++; }
                bool chord = chordSizes.GetValueOrDefault(Math.Round(r.NoteT, 1)) > 1;
                if (chord) { chordNotes++; if (problem) chordProblems++; }
                else { singleNotes++; if (problem) singleProblems++; }
            }
        }

        s.LnHeadProblemRate = lnHeads > 0 ? (double)lnHeadProblems / lnHeads : 0;
        s.LnTailProblemRate = lnTails > 0 ? (double)lnTailProblems / lnTails : 0;
        s.ChordProblemRate = chordNotes > 0 ? (double)chordProblems / chordNotes : 0;
        s.SingleProblemRate = singleNotes > 0 ? (double)singleProblems / singleNotes : 0;
        if (deltas.Count > 0)
        {
            s.OverallMeanMs = deltas.Average();
            if (deltas.Count > 1)
            {
                double mean = s.OverallMeanMs;
                s.OverallStdMs = Math.Sqrt(deltas.Sum(d => (d - mean) * (d - mean)) / (deltas.Count - 1));
            }
        }

        int totalProblems = s.Columns.Sum(col => col.Miss + col.Bad);
        s.BaselineProblemRate = s.RecordCount > 0 ? (double)totalProblems / s.RecordCount : 0;
        s.CascadeRate = missTotal > 0 ? (double)missFollowed / missTotal : 0;

        s.BuildInsights();
        return s;
    }

    /// <summary>Collapse a long series into at most <paramref name="maxPoints"/> bucket means.
    /// The curve keeps its shape — Min/Max and the improving/dipping halves read the same — while
    /// the drawn segment count stops growing with the size of the history.</summary>
    private static void Downsample(List<double> series, int maxPoints)
    {
        if (series.Count <= maxPoints) return;
        int stride = (series.Count + maxPoints - 1) / maxPoints;
        var buckets = new List<double>(maxPoints);
        for (int i = 0; i < series.Count; i += stride)
        {
            int end = Math.Min(i + stride, series.Count);
            double sum = 0;
            for (int j = i; j < end; j++) sum += series[j];
            buckets.Add(sum / (end - i));
        }
        series.Clear();
        series.AddRange(buckets);
    }

    private void BuildInsights()
    {
        const int minSample = 20;

        var ranked = Columns.Select((c, i) => (c, i)).Where(x => x.c.Total >= minSample)
            .OrderBy(x => x.c.ProblemRate).ToList();
        // Only name a finger when every run used the same keys. Across widths, column 0 is S on a
        // 7-key run and J on a 3-key one, so the average is not a statement about any one key —
        // and the labels would name keys the player never pressed.
        string[] keys = KeyLayout.LabelsFor(Keys);
        if (ranked.Count >= 2 && Keys > 0 && ranked[0].i < keys.Length && ranked[^1].i < keys.Length)
        {
            (ColumnAggregate best, int bi) = ranked[0];
            (ColumnAggregate worst, int wi) = ranked[^1];
            if (best.ProblemRate < 0.05)
                Insights.Add(new Insight(true, $"{keys[bi]} column is solid — {best.ProblemRate:P0} problem rate over {best.Total} notes"));
            if (worst.ProblemRate > 0.10 && worst.ProblemRate > 2 * Math.Max(0.01, best.ProblemRate))
                Insights.Add(new Insight(false, $"{keys[wi]} column is your weak finger — {worst.ProblemRate:P0} problem rate (vs {best.ProblemRate:P0} best). Drill it."));
        }

        if (Math.Abs(OverallMeanMs) > 10 && RecordCount >= minSample)
            Insights.Add(new Insight(false, OverallMeanMs < 0
                ? $"You hit {-OverallMeanMs:F0} ms EARLY on average — re-run the offset wizard"
                : $"You hit {OverallMeanMs:F0} ms LATE on average — re-run the offset wizard"));
        else if (RecordCount >= minSample)
            Insights.Add(new Insight(true, $"Timing is centred ({OverallMeanMs:+0.0;-0.0} ms average) — calibration is good"));

        if (lnComparable() && LnTailProblemRate > 1.5 * Math.Max(0.02, LnHeadProblemRate))
            Insights.Add(new Insight(false, $"Long-note RELEASES are costing you — {LnTailProblemRate:P0} tail problems vs {LnHeadProblemRate:P0} on heads"));
        else if (lnComparable() && LnTailProblemRate <= LnHeadProblemRate)
            Insights.Add(new Insight(true, "Long-note releases are as clean as your presses"));

        if (chordComparable() && ChordProblemRate > 1.5 * Math.Max(0.02, SingleProblemRate))
            Insights.Add(new Insight(false, $"Chords break you — {ChordProblemRate:P0} problems vs {SingleProblemRate:P0} on singles"));

        if (AccuracyTrend.Count >= 6)
        {
            double firstHalf = AccuracyTrend.Take(AccuracyTrend.Count / 2).Average();
            double secondHalf = AccuracyTrend.Skip(AccuracyTrend.Count / 2).Average();
            if (secondHalf > firstHalf + 0.02)
                Insights.Add(new Insight(true, $"Improving: accuracy {firstHalf:P0} → {secondHalf:P0} across your sessions"));
            else if (secondHalf < firstHalf - 0.02)
                Insights.Add(new Insight(false, $"Recent accuracy dip: {firstHalf:P0} → {secondHalf:P0} — fatigue, or charts got harder?"));
        }

        if (OverallStdMs > 0 && RecordCount >= minSample)
            Insights.Add(new Insight(OverallStdMs < 25,
                OverallStdMs < 25
                    ? $"Consistency is strong — σ {OverallStdMs:F1} ms"
                    : $"Spread is wide (σ {OverallStdMs:F1} ms) — slow a chart down and groove the rhythm"));

        // speed ceiling: first density band where problems exceed 20%
        DensityBand? ceiling = DensityBands.FirstOrDefault(b => b.Judged >= 30 && b.ProblemRate > 0.20);
        DensityBand? comfort = DensityBands.LastOrDefault(b => b.Judged >= 30 && b.ProblemRate <= 0.10);
        if (ceiling is not null)
            Insights.Add(new Insight(false,
                $"Speed ceiling: accuracy collapses at {ceiling.Label} density ({ceiling.ProblemRate:P0} problems) — rate-down dense charts and build up"));
        else if (comfort is not null)
            Insights.Add(new Insight(true, $"Density handled well up to {comfort.Label} ({comfort.ProblemRate:P0} problems)"));

        // tilt: do misses snowball?
        if (CascadeRate > 0 && RecordCount >= minSample)
        {
            bool tilty = CascadeRate > Math.Max(0.15, 2.5 * BaselineProblemRate);
            Insights.Add(new Insight(!tilty, tilty
                ? $"Misses snowball — {CascadeRate:P0} of misses are followed by another mistake within 2 s. After a drop: breathe, find the beat, re-enter"
                : $"Good recovery — only {CascadeRate:P0} of misses cascade into another mistake"));
        }

        bool lnComparable() => LnTailProblemRate > 0 || LnHeadProblemRate > 0;
        bool chordComparable() => ChordProblemRate > 0 || SingleProblemRate > 0;
    }
}
