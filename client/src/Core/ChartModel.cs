using System.Text.Json;
using System.Text.Json.Serialization;

namespace O2Tom.Core;

/// <summary>Canonical chart format v1 — see format/chart-format.md. Unknown fields are ignored.</summary>
public sealed class Chart
{
    [JsonPropertyName("formatVersion")] public int FormatVersion { get; set; } = 1;
    [JsonPropertyName("meta")] public ChartMeta Meta { get; set; } = new();
    [JsonPropertyName("timing")] public ChartTiming Timing { get; set; } = new();
    [JsonPropertyName("notes")] public List<ChartNote> Notes { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Chart FromJson(string json)
    {
        Chart chart = JsonSerializer.Deserialize<Chart>(json, Options)
            ?? throw new InvalidDataException("chart JSON deserialised to null");
        chart.Validate();
        return chart;
    }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    public BeatMap BuildBeatMap() =>
        new(Timing.BpmMap.Select(b => (b.TimeMs, b.Bpm)).ToList());

    private void Validate()
    {
        if (FormatVersion != 1)
            throw new InvalidDataException($"unsupported formatVersion {FormatVersion}");
        if (Timing.BpmMap.Count == 0)
            throw new InvalidDataException("timing.bpmMap is empty");
        if (Timing.BpmMap[0].TimeMs != 0)
            throw new InvalidDataException("first bpmMap entry must be at timeMs 0");
        // BPM 0 stays legal in the INTERIOR — that is how BeatMap encodes a STOP (BeatMap.cs:42).
        // At either end it freezes time forever, so no note can ever be judged or missed.
        // The !(x > 0) form rejects NaN too.
        if (!(Timing.BpmMap[0].Bpm > 0))
            throw new InvalidDataException("first bpmMap entry must have a positive bpm");
        if (!(Timing.BpmMap[^1].Bpm > 0))
            throw new InvalidDataException("last bpmMap entry must have a positive bpm");
        for (int i = 0; i < Timing.BpmMap.Count; i++)
        {
            BpmPoint b = Timing.BpmMap[i];
            if (b.Bpm < 0 || !double.IsFinite(b.Bpm))
                throw new InvalidDataException($"bpmMap {i}: bpm {b.Bpm} is not a finite non-negative number");
            if (!double.IsFinite(b.TimeMs))
                throw new InvalidDataException($"bpmMap {i}: timeMs {b.TimeMs} is not finite");
        }
        for (int i = 1; i < Timing.BpmMap.Count; i++)
            if (Timing.BpmMap[i].TimeMs < Timing.BpmMap[i - 1].TimeMs)
                throw new InvalidDataException("bpmMap not sorted by timeMs");
        for (int i = 0; i < Notes.Count; i++)
        {
            ChartNote n = Notes[i];
            if (n.Col is < 0 or > 6)
                throw new InvalidDataException($"note {i}: column {n.Col} out of range 0-6");
            if (n.D < 0)
                throw new InvalidDataException($"note {i}: negative duration");
            if (!double.IsFinite(n.T) || !double.IsFinite(n.D))
                throw new InvalidDataException($"note {i}: non-finite t/d");
            if (i > 0 && n.T < Notes[i - 1].T)
                throw new InvalidDataException($"note {i}: notes not sorted by t");
        }
    }
}

public sealed class ChartMeta
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("artist")] public string Artist { get; set; } = "";
    [JsonPropertyName("creator")] public string Creator { get; set; } = "";
    [JsonPropertyName("generatorVersion")] public string GeneratorVersion { get; set; } = "";
    [JsonPropertyName("seed")] public long Seed { get; set; }
    [JsonPropertyName("audioFile")] public string AudioFile { get; set; } = "";
    [JsonPropertyName("audioHashSha256")] public string AudioHashSha256 { get; set; } = "";
    [JsonPropertyName("difficulty")] public ChartDifficulty Difficulty { get; set; } = new();
}

public sealed class ChartDifficulty
{
    [JsonPropertyName("name")] public string Name { get; set; } = "NX";
    [JsonPropertyName("rating")] public double Rating { get; set; }
}

public sealed class ChartTiming
{
    [JsonPropertyName("bpmMap")] public List<BpmPoint> BpmMap { get; set; } = new();
}

public sealed class BpmPoint
{
    [JsonPropertyName("timeMs")] public double TimeMs { get; set; }
    [JsonPropertyName("bpm")] public double Bpm { get; set; }
}

public sealed class ChartNote
{
    [JsonPropertyName("t")] public double T { get; set; }
    [JsonPropertyName("col")] public int Col { get; set; }
    [JsonPropertyName("d")] public double D { get; set; }
    [JsonPropertyName("layer")] public string Layer { get; set; } = "drums";
    [JsonPropertyName("conf")] public double Conf { get; set; } = 1.0;

    [JsonIgnore] public bool IsLong => D > 0;
    [JsonIgnore] public double TailT => T + D;
}
