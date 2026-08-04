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
/// Collects raw hit deltas during a run and computes the timing summary the results screen shows.
/// The records themselves travel to disk inside <see cref="ReplayFileModel"/>; the deeper
/// breakdowns (per column, per density band) are derived later by <see cref="StatsAggregate"/>.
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

}
