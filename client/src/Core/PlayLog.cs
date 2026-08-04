using System.Text.Json;
using System.Text.Json.Serialization;

namespace O2Tom.Core;

/// <summary>Per-run summary — one line of history.jsonl and the header of every replay file.</summary>
public sealed class RunSummary
{
    [JsonPropertyName("schema")] public int Schema { get; set; } = 1;
    /// <summary>Stable identity for progress tracking: "title|difficulty".</summary>
    [JsonPropertyName("chartKey")] public string ChartKey { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("difficulty")] public string Difficulty { get; set; } = "";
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
    [JsonPropertyName("replayFile")] public string ReplayFile { get; set; } = "";

    [JsonIgnore] public int TotalJudged => Cool + Good + Bad + Miss;
    /// <summary>COOL-weighted accuracy in [0,1]: (cool + good/2) / total.</summary>
    [JsonIgnore] public double Accuracy => TotalJudged == 0 ? 0 : (Cool + Good * 0.5) / TotalJudged;

    public static RunSummary Build(string title, string difficulty, string playedAtIso,
        string judgeMode, string gaugeMode, ScoreState score, HitRecorder recorder, string replayFile)
        => new()
        {
            ChartKey = $"{title}|{difficulty}",
            Title = title,
            Difficulty = difficulty,
            PlayedAt = playedAtIso,
            JudgeMode = judgeMode,
            GaugeMode = gaugeMode,
            Score = score.Score,
            Cool = score.CountOf(JudgementTier.Cool),
            Good = score.CountOf(JudgementTier.Good),
            Bad = score.CountOf(JudgementTier.Bad),
            Miss = score.CountOf(JudgementTier.Miss),
            MaxCombo = score.MaxCombo,
            Jams = score.JamCount,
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
    [JsonPropertyName("schema")] public int Schema { get; set; } = 1;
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
    /// <summary>Player 2's handicap level 1-5 (the thinning gap), so a race is comparable later.</summary>
    [JsonPropertyName("p2Level")] public int P2Level { get; set; }
    /// <summary>True when player 1 raced the full 7-key chart rather than the folded 3 lanes.</summary>
    [JsonPropertyName("p1SevenKey")] public bool P1SevenKey { get; set; }
    /// <summary>Winning player's name, or "" for a draw.</summary>
    [JsonPropertyName("winner")] public string Winner { get; set; } = "";

    public static DuoRunSummary Build(string title, string difficulty, string playedAtIso,
        string p1Name, ScoreState p1, string p2Name, ScoreState p2, int p2Level, bool p1SevenKey)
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
            P2Level = p2Level,
            P1SevenKey = p1SevenKey,
            // accuracy decides — the charts are different sizes, so raw score is not comparable
            Winner = a1 > a2 ? p1Name : a2 > a1 ? p2Name : "",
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
                if (s is not null) result.Add(s);
            }
            catch (JsonException) { /* skip corrupt lines, keep the rest */ }
        }
        return result;
    }

    public static List<RunSummary> ForChart(string historyPath, string chartKey) =>
        LoadAll(historyPath).Where(s => s.ChartKey == chartKey).ToList();

    /// <summary>Best previous run for a chart (by accuracy, ties by score), or null.</summary>
    public static RunSummary? PreviousBest(string historyPath, string chartKey) =>
        ForChart(historyPath, chartKey)
            .OrderByDescending(s => s.Accuracy)
            .ThenByDescending(s => s.Score)
            .FirstOrDefault();
}
