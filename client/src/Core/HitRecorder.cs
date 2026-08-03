using System.Text.Json;
using System.Text.Json.Serialization;

namespace O2Tom.Core;

/// <summary>One recorded judgement, raw. Store raw, compute derived (brief §9).</summary>
public sealed class HitRecord
{
    [JsonPropertyName("songTimeMs")] public double SongTimeMs { get; set; }
    /// <summary>Chart time of the judged note edge — the join key back to the chart.</summary>
    [JsonPropertyName("noteT")] public double NoteT { get; set; }
    [JsonPropertyName("col")] public int Col { get; set; }
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    /// <summary>Signed press−note ms; null for sweep MISSes (no press happened).</summary>
    [JsonPropertyName("deltaMs")] public double? DeltaMs { get; set; }
    [JsonPropertyName("lnTail")] public bool LnTail { get; set; }
}

/// <summary>
/// Collects raw hit deltas during a run and computes the derived stats the results screen shows:
/// mean/stddev, early/late histogram, per-column breakdown. Serialisable for replay storage.
/// </summary>
public sealed class HitRecorder
{
    public List<HitRecord> Records { get; } = new();

    public void Add(JudgeEvent e) => Records.Add(new HitRecord
    {
        SongTimeMs = e.SongTimeMs,
        NoteT = e.NoteTimeMs,
        Col = e.Column,
        Tier = e.Tier.ToString(),
        DeltaMs = double.IsNaN(e.DeltaMs) ? null : e.DeltaMs,
        LnTail = e.IsLnTail,
    });

    public IEnumerable<double> Deltas => Records.Where(r => r.DeltaMs.HasValue).Select(r => r.DeltaMs!.Value);

    public double MeanMs => Deltas.Any() ? Deltas.Average() : 0;

    public double StdDevMs
    {
        get
        {
            var d = Deltas.ToList();
            if (d.Count < 2) return 0;
            double mean = d.Average();
            return Math.Sqrt(d.Sum(x => (x - mean) * (x - mean)) / (d.Count - 1));
        }
    }

    /// <summary>Histogram of deltas: bucket index for delta in [minMs, maxMs) at bucketMs width.</summary>
    public int[] Histogram(double minMs, double maxMs, double bucketMs)
    {
        int buckets = (int)Math.Ceiling((maxMs - minMs) / bucketMs);
        var histogram = new int[buckets];
        foreach (double d in Deltas)
        {
            int i = (int)Math.Floor((d - minMs) / bucketMs);
            if (i >= 0 && i < buckets) histogram[i]++;
        }
        return histogram;
    }

    public (int count, double meanMs) ColumnStats(int col)
    {
        var d = Records.Where(r => r.Col == col && r.DeltaMs.HasValue).Select(r => r.DeltaMs!.Value).ToList();
        return (d.Count, d.Count > 0 ? d.Average() : 0);
    }

    public string ToJson() => JsonSerializer.Serialize(Records, new JsonSerializerOptions { WriteIndented = false });
}
