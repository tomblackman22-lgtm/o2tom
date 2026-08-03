namespace O2Tom.Core;

/// <summary>Chart-derived data for the signature density waveform (visual-direction §3).</summary>
public static class ChartAnalysis
{
    /// <summary>
    /// Note density over the song as a normalized curve (0..1 per bucket, max bucket = 1).
    /// Smoothed with a small triangular kernel so the waveform reads as a shape, not noise.
    /// </summary>
    public static float[] DensityCurve(Chart chart, int buckets = 96)
    {
        var curve = new float[buckets];
        if (chart.Notes.Count == 0) return curve;
        double start = chart.Notes[0].T;
        double end = chart.Notes.Max(n => n.TailT);
        double span = Math.Max(1, end - start);

        foreach (ChartNote n in chart.Notes)
        {
            int b = Math.Clamp((int)((n.T - start) / span * buckets), 0, buckets - 1);
            curve[b] += 1;
            if (n.IsLong)
            {
                int bt = Math.Clamp((int)((n.TailT - start) / span * buckets), 0, buckets - 1);
                for (int i = b + 1; i <= bt; i++) curve[i] += 0.25f;   // sustains add body, not spikes
            }
        }

        // triangular smoothing (1-2-1)
        var smooth = new float[buckets];
        for (int i = 0; i < buckets; i++)
        {
            float sum = curve[i] * 2 + (i > 0 ? curve[i - 1] : curve[i]) + (i < buckets - 1 ? curve[i + 1] : curve[i]);
            smooth[i] = sum / 4f;
        }

        float max = smooth.Max();
        if (max > 0)
            for (int i = 0; i < buckets; i++) smooth[i] /= max;
        return smooth;
    }
}
