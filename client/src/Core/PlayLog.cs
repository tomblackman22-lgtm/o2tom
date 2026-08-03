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
