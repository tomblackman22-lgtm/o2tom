namespace O2Tom.Core;

/// <summary>
/// COOL/GOOD/BAD/MISS — the exact O2Jam ladder. No PERFECT: it exists in open2jam's enum but is
/// never awarded (docs/o2jam-behaviour.md §2).
/// </summary>
public enum JudgementTier { Cool, Good, Bad, Miss }

public interface IJudge
{
    /// <summary>
    /// Signed hit value in the judge's native unit; positive = early, negative = late.
    /// noteTimeMs is the chart time of the edge being judged (head or tail).
    /// </summary>
    double CalculateHit(double noteTimeMs, double pressTimeMs);

    /// <summary>Press gate: should this press consume the note? Rejects too-early presses only
    /// (a too-late note is removed by the Missed sweep first). o2jam-behaviour.md §1.4.</summary>
    bool Accept(double hit);

    /// <summary>Per-frame sweep: has this un-hit note passed beyond the BAD window?</summary>
    bool Missed(double hit);

    JudgementTier Judge(double hit);
}

/// <summary>
/// Beat-relative judgement — the O2Jam default. Windows are 0.2/0.5/0.8 in units of 0.664 beats
/// (effective ±0.1328/±0.332/±0.5312 beats). Source: BeatJudgment.java:13-42 via
/// docs/o2jam-behaviour.md §1.2. The 0.664 normaliser is empirical; keep verbatim.
/// </summary>
public sealed class BeatJudge : IJudge
{
    public const double Normaliser = 0.664;
    public const double CoolThreshold = 0.2;
    public const double GoodThreshold = 0.5;
    public const double BadThreshold = 0.8;

    private readonly BeatMap _beatMap;

    public BeatJudge(BeatMap beatMap) => _beatMap = beatMap;

    public double CalculateHit(double noteTimeMs, double pressTimeMs) =>
        (_beatMap.GetBeat(noteTimeMs) - _beatMap.GetBeat(pressTimeMs)) / Normaliser;

    public bool Accept(double hit) => hit <= BadThreshold;

    public bool Missed(double hit) => hit < -BadThreshold;

    public JudgementTier Judge(double hit)
    {
        double a = Math.Abs(hit);
        if (a <= CoolThreshold) return JudgementTier.Cool;
        if (a <= GoodThreshold) return JudgementTier.Good;
        if (a <= BadThreshold) return JudgementTier.Bad;
        return JudgementTier.Miss;
    }
}

/// <summary>
/// Millisecond judgement — open2jam's opt-in alternative mode. ±41/±125/±173 ms.
/// Source: TimeJudgment.java:12-14 via docs/o2jam-behaviour.md §1.3.
/// </summary>
public sealed class MsJudge : IJudge
{
    public const double CoolMs = 41;
    public const double GoodMs = 125;
    public const double BadMs = 173;

    public double CalculateHit(double noteTimeMs, double pressTimeMs) => noteTimeMs - pressTimeMs;

    public bool Accept(double hit) => hit <= BadMs;

    public bool Missed(double hit) => hit < -BadMs;

    public JudgementTier Judge(double hit)
    {
        double a = Math.Abs(hit);
        if (a <= CoolMs) return JudgementTier.Cool;
        if (a <= GoodMs) return JudgementTier.Good;
        if (a <= BadMs) return JudgementTier.Bad;
        return JudgementTier.Miss;
    }
}
