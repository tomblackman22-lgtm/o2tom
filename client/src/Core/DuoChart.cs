namespace O2Tom.Core;

/// <summary>
/// 2-player same-keyboard support: fold a 7-lane chart into a 3-lane pattern that BOTH players
/// receive side by side (identical patterns = a fair race). The kid variant thins density so a
/// six-year-old can race a grown-up on the same song. Deterministic: same chart in, same out.
/// </summary>
public static class DuoChart
{
    /// <summary>Lanes per side in duo mode (S/D/F and J/K/L).</summary>
    public const int Lanes = 3;

    /// <summary>7→3 fold: outer pairs merge, the centre three become the middle lane.</summary>
    public static int FoldLane(int col) => col switch
    {
        0 or 1 => 0,
        2 or 3 or 4 => 1,
        _ => 2,
    };

    private static ChartNote Copy(ChartNote n, int col) => new()
    {
        T = n.T, Col = col, D = n.D, Layer = n.Layer, Conf = n.Conf,
    };

    private static Chart WithNotes(Chart source, List<ChartNote> notes) => new()
    {
        FormatVersion = source.FormatVersion,
        Meta = source.Meta,
        Timing = source.Timing,
        Notes = notes,
    };

    /// <summary>
    /// Fold to 3 lanes. Chord members collapsing onto one lane keep the first arrival, and a
    /// note landing inside an active hold on its lane is dropped — the result is always
    /// playable with three fingers.
    /// </summary>
    public static Chart ToThreeLanes(Chart source)
    {
        var notes = new List<ChartNote>(source.Notes.Count);
        var laneBusyUntil = new double[Lanes];
        for (int i = 0; i < Lanes; i++) laneBusyUntil[i] = double.MinValue;

        foreach (ChartNote n in source.Notes.OrderBy(n => n.T).ThenByDescending(n => n.D))
        {
            int lane = FoldLane(n.Col);
            if (n.T < laneBusyUntil[lane] + 2) continue;   // 2ms epsilon covers chord jitter
            notes.Add(Copy(n, lane));
            laneBusyUntil[lane] = n.IsLong ? n.TailT : n.T;
        }

        notes.Sort((a, b) => a.T.CompareTo(b.T));
        return WithNotes(source, notes);
    }

    /// <summary>
    /// Kid-difficulty thinning: one note at a time (no chords) with at least
    /// <paramref name="minGapMs"/> of breathing room. Holds are kept — they're the fun part.
    /// </summary>
    public static Chart Thin(Chart threeLane, double minGapMs = 350)
    {
        var notes = new List<ChartNote>();
        double lastKept = double.MinValue;
        foreach (ChartNote n in threeLane.Notes.OrderBy(n => n.T).ThenBy(n => n.Col))
        {
            if (n.T - lastKept < minGapMs) continue;
            notes.Add(Copy(n, n.Col));
            // a hold occupies its whole span; the next note may land minGap before its tail
            lastKept = n.IsLong ? Math.Max(n.T, n.TailT - minGapMs) : n.T;
        }
        return WithNotes(threeLane, notes);
    }
}
