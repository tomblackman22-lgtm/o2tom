namespace O2Tom.Core.Ojn;

/// <summary>
/// Cut a practice section out of a keysound chart: the notes inside [from, to] stay playable at
/// their ORIGINAL times, everything outside is demoted to background music, and the music around
/// the section still plays.
///
/// Times are never rebased. The BPM map and the beat-based judge are both anchored to song time,
/// so shifting notes to start at zero would quietly re-time every judgement window in the section.
/// The clock is started late instead, which is the same effect with none of the lying.
/// </summary>
public static class SectionSlice
{
    /// <summary>How long a note may hang past the section end before the lap gives up waiting.
    /// A long note whose head is inside the window is kept whole, so the lap has to outlast it.</summary>
    public const double TailGraceMs = 300.0;

    /// <summary>
    /// Slice <paramref name="source"/> to the window [<paramref name="fromMs"/>,
    /// <paramref name="toMs"/>], keeping <paramref name="leadInMs"/> of music before it.
    /// </summary>
    public static OjnPlayableChart Slice(OjnPlayableChart source, double fromMs, double toMs, double leadInMs)
    {
        if (toMs < fromMs) (fromMs, toMs) = (toMs, fromMs);
        double bgmFrom = fromMs - Math.Max(0, leadInMs);

        var chart = new Chart
        {
            Meta = source.Chart.Meta,   // same song, same title — this is not a new chart
        };
        chart.Timing.BpmMap.AddRange(source.Chart.Timing.BpmMap
            .Select(p => new BpmPoint { TimeMs = p.TimeMs, Bpm = p.Bpm }));

        var noteSounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
        var bgm = new List<BgmEvent>();

        foreach (ChartNote n in source.Chart.Notes)
        {
            KeysoundRef sound = source.NoteSounds.GetValueOrDefault(n, new KeysoundRef(-1, 1f, 0f));
            // A long note straddling the start is DROPPED WHOLE rather than clipped. A clipped LN
            // is a tail the player is asked to release without ever having pressed the head:
            // JudgeEngine.Release returns null for it and the sweep then banks a MISS nobody could
            // have avoided. Dropping it costs one note; clipping it costs the lap.
            bool inside = n.T >= fromMs && n.T <= toMs;
            if (inside)
            {
                var copy = new ChartNote { T = n.T, Col = n.Col, D = n.D, Layer = n.Layer, Conf = n.Conf };
                chart.Notes.Add(copy);
                if (sound.SampleId >= 0) noteSounds[copy] = sound;
            }
            else if (sound.SampleId >= 0)
            {
                // outside the section it is still part of the song — demote to BGM exactly as
                // ChartRemixer.ThinNotes does, so the run-in still sounds like the record
                bgm.Add(new BgmEvent(n.T, sound.SampleId, sound.Volume, sound.Pan));
            }
        }

        bgm.AddRange(source.Bgm);
        // only the music that plays during the lap: the rest is a whole song of events the
        // scheduler would have to walk past on every lap
        bgm = bgm.Where(e => e.TimeMs >= bgmFrom && e.TimeMs <= toMs + TailGraceMs)
                 .OrderBy(e => e.TimeMs)
                 .ToList();

        return new OjnPlayableChart
        {
            Chart = chart,
            NoteSounds = noteSounds,
            Bgm = bgm,
            Warnings = new List<string>(),
        };
    }

    /// <summary>When a lap over [from, to] is finished: the section end, plus any long note that
    /// started inside it and hangs past it, plus whichever is longer of a breath and the BAD
    /// window at the lap's end. The fixed 300 ms grace alone was SHORTER than the beat-mode BAD
    /// window below ~106 BPM (398 ms at 80 BPM), so a note skipped right at the section end was
    /// torn down before the sweep could bank its MISS — the drill's counts silently omitted a
    /// judgement the full song banks for the same inputs.</summary>
    public static double LapEndMs(Chart sliced, double toMs, double badWindowMs = 0) =>
        (sliced.Notes.Count == 0 ? toMs : Math.Max(toMs, sliced.Notes.Max(n => n.TailT)))
        + Math.Max(TailGraceMs, badWindowMs);

    /// <summary>Two bars of run-in at the tempo where the section starts, so the section is
    /// entered in time rather than cold. Falls back to a second when there is no tempo to read.</summary>
    public static double LeadInMs(BeatMap beats, double fromMs)
    {
        double bpm = beats.BpmAt(fromMs);
        return bpm > 0 ? 8.0 * 60_000.0 / bpm : 1000.0;
    }
}
