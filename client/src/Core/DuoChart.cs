namespace O2Tom.Core;

/// <summary>
/// Key-width support: fold a 7-lane chart down to any playable width (3-7), for solo play and for
/// each side of a 2-player race — the two players can be on different widths. The kid variant
/// thins density so a six-year-old can race a grown-up on the same song.
/// Deterministic: same chart in, same out.
/// </summary>
public static class DuoChart
{
    /// <summary>The narrowest playable width, and duo's default per side (3 keys).</summary>
    public const int Lanes = 3;

    /// <summary>Key counts a player can choose. 7 is the real O2Jam layout; the rest are folds
    /// of it, so any song can be played at any width.</summary>
    public static readonly int[] KeyCounts = { 3, 4, 5, 6, 7 };

    /// <summary>7→3 fold: outer pairs merge, the centre three become the middle lane.</summary>
    public static int FoldLane(int col) => col switch
    {
        0 or 1 => 0,
        2 or 3 or 4 => 1,
        _ => 2,
    };

    // source column 0-6 → lane, one deliberate row per width. An even arithmetic squeeze put
    // source cols 0 AND 1 on the same key at 6 lanes and slid the thumb line onto F, so every
    // 0+1 chord quietly lost a note at the width closest to the real layout.
    private static readonly int[] Fold4 = { 0, 0, 1, 1, 2, 3, 3 };  // two fingers per hand
    private static readonly int[] Fold5 = { 0, 0, 1, 2, 3, 4, 4 };  // thumb stays the centre
    private static readonly int[] Fold6 = { 0, 1, 2, 2, 3, 4, 5 };  // thumb merges into F

    /// <summary>
    /// 7→N fold for any supported key count, chosen per width rather than computed: 3 keeps the
    /// hand-tuned mapping above (outer pairs merge, centre three become the thumb lane), 6 drops
    /// the thumb into F and leaves the six fingers on their own keys, 5 keeps the thumb as the
    /// centre of a symmetric five, 4 is two fingers per hand. These mirror the key layouts the
    /// player is given (Main.LayoutFor), so the hand shape matches the music at every width.
    /// </summary>
    public static int FoldLane(int col, int lanes)
    {
        if (lanes >= JudgeEngine.Columns) return col;
        int c = Math.Clamp(col, 0, JudgeEngine.Columns - 1);
        int lane = lanes switch
        {
            Lanes => FoldLane(c),
            4 => Fold4[c],
            5 => Fold5[c],
            6 => Fold6[c],
            _ => c * lanes / JudgeEngine.Columns,   // widths outside 3-7 keep the even squeeze
        };
        return Math.Clamp(lane, 0, lanes - 1);
    }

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
    public static Chart ToThreeLanes(Chart source) => ToLanes(source, Lanes);

    /// <summary>
    /// Fold a 7-lane chart down to <paramref name="lanes"/> keys (3-7). Chord members landing on
    /// one lane keep the first arrival, and a note inside an active hold on its lane is dropped,
    /// so the result is always physically playable at that width. 7 returns the chart unchanged.
    /// </summary>
    public static Chart ToLanes(Chart source, int lanes) => ToLanes(source, lanes, out _, out _);

    /// <summary>
    /// As <see cref="ToLanes(Chart,int)"/>, but reporting what the fold did to the notes so the
    /// caller can carry their KEYSOUNDS across. Every NoteSounds dictionary in the codebase is
    /// keyed by reference (OjnConverter, ChartRemixer, Main), and the fold hands back fresh
    /// <see cref="ChartNote"/> instances, so without this the folded chart is silent.
    /// <para><paramref name="origin"/> maps each surviving copy → its source note (reference-keyed
    /// itself); <paramref name="dropped"/> collects the source notes the fold could not place.
    /// At 7 lanes the source chart is returned as-is and both come back EMPTY — the caller should
    /// then use its audio context unchanged.</para>
    /// </summary>
    public static Chart ToLanes(Chart source, int lanes,
        out Dictionary<ChartNote, ChartNote> origin, out List<ChartNote> dropped)
    {
        origin = new Dictionary<ChartNote, ChartNote>(ReferenceEqualityComparer.Instance);
        dropped = new List<ChartNote>();
        lanes = Math.Clamp(lanes, 1, JudgeEngine.Columns);
        if (lanes >= JudgeEngine.Columns) return source;

        var notes = new List<ChartNote>(source.Notes.Count);
        var laneBusyUntil = new double[lanes];
        for (int i = 0; i < lanes; i++) laneBusyUntil[i] = double.MinValue;

        foreach (ChartNote n in source.Notes.OrderBy(n => n.T).ThenByDescending(n => n.D))
        {
            int lane = FoldLane(n.Col, lanes);
            if (n.T < laneBusyUntil[lane] + 2) { dropped.Add(n); continue; }   // 2ms epsilon covers chord jitter
            ChartNote copy = Copy(n, lane);
            origin[copy] = n;
            notes.Add(copy);
            laneBusyUntil[lane] = n.IsLong ? n.TailT : n.T;
        }

        notes.Sort((a, b) => a.T.CompareTo(b.T));
        return WithNotes(source, notes);
    }

    /// <summary>
    /// Kid-difficulty thinning: one note at a time (no chords) with at least
    /// <paramref name="minGapMs"/> of breathing room. Holds are kept — they're the fun part.
    ///
    /// Chords are resolved by keeping the note on the LEAST RECENTLY PLAYED lane rather than the
    /// lowest-numbered one: most charts are chord-heavy, and always keeping lane 0 turned the easy
    /// pattern into repeated taps on a single key. (Simply picking the lane furthest from the last
    /// one isn't enough — a stream of full three-note chords then bounces between the two outer
    /// keys and never touches the middle.) Still fully deterministic: same chart in, same out.
    /// </summary>
    public static Chart Thin(Chart folded, double minGapMs = 350)
    {
        var notes = new List<ChartNote>();
        // sized from the chart, not from Lanes: player 2 is thinned AFTER folding to their own
        // width (3-7), and a fixed 3-entry array made every lane from 2 up share one rank —
        // the least-recently-played rule then collapsed and the whole pattern piled onto lane 0.
        int lanes = folded.Notes.Count == 0 ? Lanes : Math.Max(1, folded.Notes.Max(n => n.Col) + 1);
        var laneRank = new int[lanes];     // pick number each lane was last used on, -1 = never
        for (int i = 0; i < lanes; i++) laneRank[i] = -1;
        double lastKept = double.MinValue;
        int picked = 0;
        foreach (IGrouping<double, ChartNote> at in folded.Notes
                     .OrderBy(n => n.T).ThenBy(n => n.Col).GroupBy(n => n.T))
        {
            if (at.Key - lastKept < minGapMs) continue;
            ChartNote pick = at
                .OrderByDescending(n => n.IsLong)                  // holds are the fun part
                .ThenBy(n => laneRank[Math.Clamp(n.Col, 0, lanes - 1)])
                .ThenBy(n => n.Col)
                .First();
            notes.Add(Copy(pick, pick.Col));
            laneRank[Math.Clamp(pick.Col, 0, lanes - 1)] = picked++;
            // a hold occupies its whole span; the next note may land minGap before its tail
            lastKept = pick.IsLong ? Math.Max(pick.T, pick.TailT - minGapMs) : pick.T;
        }
        return WithNotes(folded, notes);
    }
}
