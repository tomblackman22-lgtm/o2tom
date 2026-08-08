using System.Text.Json;
using System.Text.Json.Serialization;

namespace O2Tom.Core;

/// <summary>Per-run summary — one line of history.jsonl and the header of every replay file.</summary>
public sealed class RunSummary
{
    [JsonPropertyName("schema")] public int Schema { get; set; } = 2;
    /// <summary>Stable identity for progress tracking: "title|difficulty|NK".</summary>
    [JsonPropertyName("chartKey")] public string ChartKey { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("difficulty")] public string Difficulty { get; set; } = "";
    /// <summary>Key width this run was played on (3-7). Part of the identity because a 3-key
    /// fold is a far easier chart than its 7-key original — pooled, one narrow run would own the
    /// personal best forever. 0 on schema-1 lines; LoadAll normalises those to 7.</summary>
    [JsonPropertyName("keys")] public int Keys { get; set; }
    [JsonPropertyName("playedAt")] public string PlayedAt { get; set; } = "";   // ISO-8601 local
    [JsonPropertyName("judgeMode")] public string JudgeMode { get; set; } = "";
    [JsonPropertyName("gaugeMode")] public string GaugeMode { get; set; } = "";
    [JsonPropertyName("score")] public long Score { get; set; }
    [JsonPropertyName("cool")] public int Cool { get; set; }
    [JsonPropertyName("good")] public int Good { get; set; }
    [JsonPropertyName("bad")] public int Bad { get; set; }
    [JsonPropertyName("miss")] public int Miss { get; set; }
    [JsonPropertyName("maxCombo")] public int MaxCombo { get; set; }
    [JsonPropertyName("jams")] public int Jams { get; set; }
    [JsonPropertyName("meanMs")] public double MeanMs { get; set; }
    [JsonPropertyName("stdDevMs")] public double StdDevMs { get; set; }
    [JsonPropertyName("failed")] public bool Failed { get; set; }
    /// <summary>Practice rate the run was played at. Absent (= 1.0) on every line written before
    /// schema 3, exactly as Keys was absent before schema 2. A slowed run is a different task, so
    /// it is kept out of records rather than thrown away.</summary>
    [JsonPropertyName("rate")] public double Rate { get; set; } = 1.0;
    [JsonPropertyName("replayFile")] public string ReplayFile { get; set; } = "";

    /// <summary>True when this run was played at the real speed, and so may own a record.</summary>
    [JsonIgnore] public bool AtFullRate => Math.Abs(Rate - 1.0) < 0.001;

    [JsonIgnore] public int TotalJudged => Cool + Good + Bad + Miss;
    /// <summary>COOL-weighted accuracy in [0,1]: (cool + good/2) / total.</summary>
    [JsonIgnore] public double Accuracy => TotalJudged == 0 ? 0 : (Cool + Good * 0.5) / TotalJudged;

    /// <summary>Chart identity: title, difficulty and the width it was played at.</summary>
    public static string KeyOf(string title, string difficulty, int keys)
        => $"{title}|{difficulty}|{NormaliseKeys(keys)}K";

    /// <summary>A missing width means a schema-1 line, and everything before widths was 7-key.</summary>
    public static int NormaliseKeys(int keys) => keys <= 0 ? JudgeEngine.Columns : keys;

    /// <summary>True when a chart key already carries its "|NK" width segment.</summary>
    public static bool HasWidth(string chartKey)
    {
        int bar = chartKey.LastIndexOf('|');
        if (bar < 0 || bar >= chartKey.Length - 2) return false;
        string tail = chartKey[(bar + 1)..];
        return tail[^1] == 'K' && tail[..^1].All(char.IsAsciiDigit);
    }

    /// <summary>Widen a legacy "title|difficulty" query to the 7-key era it came from.</summary>
    public static string WithDefaultWidth(string chartKey)
        => HasWidth(chartKey) ? chartKey : $"{chartKey}|{JudgeEngine.Columns}K";

    public static RunSummary Build(string title, string difficulty, string playedAtIso,
        string judgeMode, string gaugeMode, ScoreState score, HitRecorder recorder, string replayFile,
        int keys = JudgeEngine.Columns, double rate = 1.0)
        => new()
        {
            Schema = 3,
            Rate = rate,
            ChartKey = KeyOf(title, difficulty, keys),
            Title = title,
            Difficulty = difficulty,
            Keys = NormaliseKeys(keys),
            PlayedAt = playedAtIso,
            JudgeMode = judgeMode,
            GaugeMode = gaugeMode,
            Score = score.Score,
            Cool = score.CountOf(JudgementTier.Cool),
            Good = score.CountOf(JudgementTier.Good),
            Bad = score.CountOf(JudgementTier.Bad),
            Miss = score.CountOf(JudgementTier.Miss),
            MaxCombo = score.MaxCombo,
            Jams = score.TotalJams,     // earned over the run, not the live chain a late miss zeroes
            MeanMs = recorder.MeanMs,
            StdDevMs = recorder.StdDevMs,
            Failed = score.Failed,
            ReplayFile = replayFile,
        };
}

/// <summary>
/// Per-race summary for 2-player mode. A duo run is one song played on two different-sized
/// charts (player 1 may be on the full 7-key chart, player 2 always on 3 thinned lanes), so it
/// cannot be described by a single RunSummary — accuracy, not score, decides the winner.
/// </summary>
public sealed class DuoRunSummary
{
    /// <summary>Accuracy gap below which a race is a draw. The results screen and the in-song
    /// spine call a draw at the same number, so the tally can never award a win to a race the
    /// screen has just called level.</summary>
    public const double DrawEpsilon = 0.005;

    [JsonPropertyName("schema")] public int Schema { get; set; } = 2;
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("difficulty")] public string Difficulty { get; set; } = "";
    [JsonPropertyName("playedAt")] public string PlayedAt { get; set; } = "";   // ISO-8601 local
    [JsonPropertyName("p1Name")] public string P1Name { get; set; } = "";
    [JsonPropertyName("p2Name")] public string P2Name { get; set; } = "";
    [JsonPropertyName("p1Accuracy")] public double P1Accuracy { get; set; }
    [JsonPropertyName("p2Accuracy")] public double P2Accuracy { get; set; }
    [JsonPropertyName("p1MaxCombo")] public int P1MaxCombo { get; set; }
    [JsonPropertyName("p2MaxCombo")] public int P2MaxCombo { get; set; }
    [JsonPropertyName("p1Score")] public long P1Score { get; set; }
    [JsonPropertyName("p2Score")] public long P2Score { get; set; }
    /// <summary>The terms each side actually raced on: chart level and key width. 0 = unknown,
    /// which is every schema-1 line — those stored a 1-5 thinning handicap and a "player 1 is on
    /// 7 keys" flag that never tracked what the level screen chose, so a reader must print "—"
    /// rather than a number it cannot trust.</summary>
    [JsonPropertyName("p1Level")] public int P1Level { get; set; }
    [JsonPropertyName("p2Level")] public int P2Level { get; set; }
    [JsonPropertyName("p1Keys")] public int P1Keys { get; set; }
    [JsonPropertyName("p2Keys")] public int P2Keys { get; set; }
    /// <summary>Winning player's name, or "" for a draw.</summary>
    [JsonPropertyName("winner")] public string Winner { get; set; } = "";

    /// <summary>True when the race recorded what each side was actually playing.</summary>
    [JsonIgnore] public bool HandicapKnown => Schema >= 2 && P1Level > 0 && P2Level > 0;
    /// <summary>Same chart level on the same number of keys — the only kind of race whose
    /// result belongs in a straight win/loss column.</summary>
    [JsonIgnore] public bool MatchedLevels => HandicapKnown && P1Level == P2Level && P1Keys == P2Keys;

    public static DuoRunSummary Build(string title, string difficulty, string playedAtIso,
        string p1Name, ScoreState p1, string p2Name, ScoreState p2,
        int p1Level = 0, int p2Level = 0, int p1Keys = 0, int p2Keys = 0)
    {
        double a1 = AccuracyOf(p1), a2 = AccuracyOf(p2);
        return new DuoRunSummary
        {
            Title = title,
            Difficulty = difficulty,
            PlayedAt = playedAtIso,
            P1Name = p1Name,
            P2Name = p2Name,
            P1Accuracy = a1,
            P2Accuracy = a2,
            P1MaxCombo = p1.MaxCombo,
            P2MaxCombo = p2.MaxCombo,
            P1Score = p1.Score,
            P2Score = p2.Score,
            P1Level = p1Level,
            P2Level = p2Level,
            P1Keys = p1Keys,
            P2Keys = p2Keys,
            // Accuracy decides — the charts are different sizes, so raw score is not comparable.
            // The margin must clear the same epsilon the screens use to say "IT'S A DRAW!".
            Winner = a1 - a2 > DrawEpsilon ? p1Name : a2 - a1 > DrawEpsilon ? p2Name : "",
        };
    }

    private static double AccuracyOf(ScoreState s) => s.TotalJudged == 0 ? 0
        : (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged;
}

/// <summary>Full replay: run summary + every raw judgement (store raw, compute derived).</summary>
public sealed class ReplayFileModel
{
    [JsonPropertyName("summary")] public RunSummary Summary { get; set; } = new();
    [JsonPropertyName("records")] public List<HitRecord> Records { get; set; } = new();

    public string ToJson() => JsonSerializer.Serialize(this);
    public static ReplayFileModel FromJson(string json) =>
        JsonSerializer.Deserialize<ReplayFileModel>(json) ?? throw new InvalidDataException("bad replay json");
}

/// <summary>Append-only play history (JSONL) + queries the results screen and analyser use.</summary>
public static class PlayHistory
{
    public static void Append(string historyPath, RunSummary summary)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(historyPath)!);
        string payload = JsonSerializer.Serialize(summary) + "\n";
        // Torn-write recovery: if a crash left a partial final line (no trailing newline),
        // terminate it so this append can't concatenate onto it and corrupt two runs.
        if (LastByteIsNotNewline(historyPath)) payload = "\n" + payload;
        File.AppendAllText(historyPath, payload);
    }

    private static bool LastByteIsNotNewline(string path)
    {
        if (!File.Exists(path)) return false;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length == 0) return false;
        fs.Seek(-1, SeekOrigin.End);
        return fs.ReadByte() != '\n';
    }

    public static List<RunSummary> LoadAll(string historyPath)
    {
        var result = new List<RunSummary>();
        if (!File.Exists(historyPath)) return result;
        foreach (string line in File.ReadLines(historyPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                RunSummary? s = JsonSerializer.Deserialize<RunSummary>(line);
                if (s is null) continue;
                // The JSON-null class fix (D3): .NET 8 assigns an explicit "playedAt": null OVER
                // the "" initializer without throwing, and downstream readers index and slice
                // these strings inside _Draw — the corrupt-LINE skip above cannot catch a line
                // that is valid JSON with a null field, so the fields are normalised instead.
                s.Title ??= ""; s.Difficulty ??= ""; s.PlayedAt ??= "";
                s.ReplayFile ??= ""; s.JudgeMode ??= ""; s.GaugeMode ??= "";
                s.ChartKey ??= "";
                // Schema-1 lines predate key widths — they are all 7-key runs. Normalising here
                // (and recomposing the derived key from it) means every consumer of the history
                // sees one shape, and Tom's existing records still resolve.
                s.Keys = RunSummary.NormaliseKeys(s.Keys);
                s.ChartKey = RunSummary.KeyOf(s.Title, s.Difficulty, s.Keys);
                result.Add(s);
            }
            catch (JsonException) { /* skip corrupt lines, keep the rest */ }
        }
        return result;
    }

    /// <summary>Runs on one chart AT ONE WIDTH. A legacy "title|difficulty" key (no width
    /// segment) is read as the 7-key era it was written in.</summary>
    public static List<RunSummary> ForChart(string historyPath, string chartKey)
    {
        string key = RunSummary.WithDefaultWidth(chartKey);
        return LoadAll(historyPath).Where(s => s.ChartKey == key).ToList();
    }

    /// <summary>Best previous run for a chart (by accuracy, ties by score), or null. Practice-rate
    /// runs are excluded: a chart at 0.75× is an easier chart, and letting one own the record
    /// would mean the record could never be beaten at the real speed again.</summary>
    public static RunSummary? PreviousBest(string historyPath, string chartKey) =>
        BestOf(LoadAll(historyPath), chartKey);

    /// <summary>The ONE definition of "the record", over runs already in memory. The game holds a
    /// cached history and used to run its own copy of this query on the way into every song — a
    /// copy whose comment claimed to match this one while omitting the practice-rate clause, so a
    /// 0.75× run quietly became the bar every full-speed attempt was measured against. Both paths
    /// come through here now, because a guard that lives in only one of two identical queries is
    /// a guard that is going to be missing from one of them.</summary>
    public static RunSummary? BestOf(IEnumerable<RunSummary> runs, string chartKey)
    {
        string key = RunSummary.WithDefaultWidth(chartKey);
        return runs
            .Where(s => s.ChartKey == key && s.AtFullRate)
            .OrderByDescending(s => s.Accuracy)
            .ThenByDescending(s => s.Score)
            .FirstOrDefault();
    }
}
