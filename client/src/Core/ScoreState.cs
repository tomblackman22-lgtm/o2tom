namespace O2Tom.Core;

public enum GaugeMode
{
    /// <summary>Original drain; life reaching 0 ends the run (fail condition is ours — open2jam has none).</summary>
    Classic,
    /// <summary>Default. Gauge shown and recorded, song always plays to completion.</summary>
    Survival,
    /// <summary>No gauge.</summary>
    Practice,
}

/// <summary>Chart rank for gauge sizing: Easy=0, Normal=1, Hard=2 (open2jam song-select ranks).</summary>
public enum Rank { Easy = 0, Normal = 1, Hard = 2 }

/// <summary>
/// Combo, jam, pills, life, and score — a faithful port of open2jam's Render.handleJudgment /
/// setNoteJudgment (docs/o2jam-behaviour.md §3–4). Operation order matters and mirrors the
/// source: tier effects (incl. pill conversion) → score add → jam-bar rollover → pill grant →
/// combo update → max-combo update.
/// </summary>
public sealed class ScoreState
{
    public const int JamBarLimit = 50;             // Render.java:498
    public const int PillCoolStreak = 15;          // Render.java:1195
    public const int MaxPills = 5;                 // Render.java:1195
    public const int LifeBase = 12000;             // Render.java:672

    public Rank Rank { get; }
    public GaugeMode GaugeMode { get; }

    public int MaxLife { get; }
    public int Life { get; private set; }
    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }
    public int JamBar { get; private set; }
    /// <summary>Live jam chain — zeroed by an unpilled BAD or a MISS (§3.2). Drives the HUD and
    /// the COOL score bonus, so it must keep resetting.</summary>
    public int JamCount { get; private set; }
    /// <summary>Jams EARNED over the whole run, never reset — the high-water twin of JamCount, the
    /// same shape as MaxCombo. History and lifetime totals record this; a run that jammed 14 times
    /// and dropped one note in the last bar is not a zero-jam run.</summary>
    public int TotalJams { get; private set; }
    public int Pills { get; private set; }
    public int ConsecutiveCools { get; private set; }
    public long Score { get; private set; }
    /// <summary>True once life hit 0 (recorded in all modes; ends the run only in Classic).</summary>
    public bool Failed { get; private set; }

    private readonly int[] _tierCounts = new int[4];
    public int CountOf(JudgementTier tier) => _tierCounts[(int)tier];
    public int TotalJudged => _tierCounts[0] + _tierCounts[1] + _tierCounts[2] + _tierCounts[3];

    public ScoreState(Rank rank = Rank.Normal, GaugeMode gaugeMode = GaugeMode.Survival)
    {
        Rank = rank;
        GaugeMode = gaugeMode;
        int multiplier = rank >= Rank.Hard ? 4 : rank >= Rank.Normal ? 3 : 2; // Render.java:673-680
        MaxLife = LifeBase * multiplier;
        Life = MaxLife;
    }

    /// <summary>
    /// Apply one judgement. Returns the effective tier (a pill can convert BAD → GOOD,
    /// Render.java:1155-1163). Both LN edges call this — an LN scores twice.
    /// </summary>
    public JudgementTier Apply(JudgementTier tier)
    {
        long scoreDelta = 0;

        switch (tier)
        {
            case JudgementTier.Cool:
                JamBar = Math.Min(JamBar + 2, JamBarLimit);
                ConsecutiveCools++;
                AddLife(Rank >= Rank.Hard ? 48 : 96);              // Render.java:1145
                scoreDelta = 200 + JamCount * 10;                  // jam count at moment of hit
                break;

            case JudgementTier.Good:
                JamBar = Math.Min(JamBar + 1, JamBarLimit);
                ConsecutiveCools = 0;
                scoreDelta = 100;
                break;

            case JudgementTier.Bad:
                if (Pills > 0)
                {
                    Pills--;
                    tier = JudgementTier.Good;                     // pill converts BAD → GOOD
                    JamBar = Math.Min(JamBar + 1, JamBarLimit);
                    scoreDelta = 100;                              // Render.java:1162 ("not sure")
                }
                else
                {
                    JamBar = 0;
                    JamCount = 0;
                    AddLife(-240);
                    scoreDelta = 4;
                }
                ConsecutiveCools = 0;
                break;

            case JudgementTier.Miss:
                JamBar = 0;
                JamCount = 0;
                ConsecutiveCools = 0;
                AddLife(-1440);
                scoreDelta = Score >= 10 ? -10 : -Score;           // clamp: never below 0
                break;
        }

        Score += scoreDelta;

        if (JamBar >= JamBarLimit)                                 // Render.java:1189-1193
        {
            JamBar = 0;
            JamCount++;
            TotalJams++;
        }

        if (ConsecutiveCools >= PillCoolStreak && Pills < MaxPills) // Render.java:1195-1201
        {
            ConsecutiveCools -= PillCoolStreak;                     // overflow carries
            Pills++;
        }

        _tierCounts[(int)tier]++;

        // combo uses the EFFECTIVE tier (pill-converted BAD keeps combo alive)
        if (tier is JudgementTier.Cool or JudgementTier.Good)
        {
            Combo++;
            if (Combo > MaxCombo) MaxCombo = Combo;
        }
        else
        {
            Combo = 0;
        }

        return tier;
    }

    /// <summary>Run is over in Classic mode only; Survival records the failure and plays on.</summary>
    public bool RunEnded => GaugeMode == GaugeMode.Classic && Failed;

    private void AddLife(int delta)
    {
        if (GaugeMode == GaugeMode.Practice) return;
        Life = Math.Clamp(Life + delta, 0, MaxLife);
        if (Life == 0) Failed = true;
    }
}
