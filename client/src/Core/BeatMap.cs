namespace O2Tom.Core;

/// <summary>
/// Time↔beat mapping over a variable-BPM map, replicating open2jam's TimingData
/// (docs/o2jam-behaviour.md §1.2). Stops are BPM-0 segments. Piecewise linear:
/// beat(t) = segBeat + (t − segTime) × bpm / 60000.
/// </summary>
public sealed class BeatMap
{
    private readonly struct Segment
    {
        public readonly double TimeMs;
        public readonly double Bpm;
        public readonly double BeatAtStart;
        public Segment(double timeMs, double bpm, double beatAtStart)
        {
            TimeMs = timeMs; Bpm = bpm; BeatAtStart = beatAtStart;
        }
        public double BeatAt(double t) => BeatAtStart + (t - TimeMs) * Bpm / 60000.0;
    }

    private readonly Segment[] _segments;

    public BeatMap(IReadOnlyList<(double timeMs, double bpm)> bpmMap)
    {
        if (bpmMap.Count == 0)
            throw new ArgumentException("bpmMap must have at least one entry");
        if (bpmMap[0].timeMs != 0)
            throw new ArgumentException("first bpmMap entry must be at timeMs 0");

        _segments = new Segment[bpmMap.Count];
        _segments[0] = new Segment(0, bpmMap[0].bpm, 0);
        for (int i = 1; i < bpmMap.Count; i++)
        {
            if (bpmMap[i].timeMs < bpmMap[i - 1].timeMs)
                throw new ArgumentException("bpmMap must be sorted ascending by timeMs");
            double beat = _segments[i - 1].BeatAt(bpmMap[i].timeMs);
            _segments[i] = new Segment(bpmMap[i].timeMs, bpmMap[i].bpm, beat);
        }
    }

    /// <summary>BPM in effect at time t (ms). 0 during a stop.</summary>
    public double BpmAt(double timeMs) => FindSegment(timeMs).Bpm;

    /// <summary>Elapsed beats at time t (ms). Times before 0 extrapolate through the first segment.</summary>
    public double GetBeat(double timeMs) => FindSegment(timeMs).BeatAt(timeMs);

    private Segment FindSegment(double timeMs)
    {
        int lo = 0, hi = _segments.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_segments[mid].TimeMs <= timeMs) lo = mid;
            else hi = mid - 1;
        }
        return _segments[lo];
    }
}
