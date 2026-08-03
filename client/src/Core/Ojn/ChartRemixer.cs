namespace O2Tom.Core.Ojn;

/// <summary>
/// On-the-fly custom difficulty: remix an existing keysound chart toward a target level.
///
/// Raising difficulty works the way official harder charts were often authored — by
/// PROMOTING background-music events into playable notes (they carry real keysounds, so every
/// added note is a genuine part of the song) and then adding chord partners on strong beats.
/// Lowering difficulty demotes the weakest playable notes back into BGM (the music still
/// plays; you just don't have to hit them).
///
/// Level→density model is approximate: notes-per-second scales ~linearly with O2Jam level.
/// Deterministic for (chart, target) — same input, same remix. Hard constraints respected:
/// ≥60 ms same-column spacing, no column-3 jacks, no long-note overlaps.
/// </summary>
public static class ChartRemixer
{
    private const double MinGapMs = 60.0;

    public static OjnPlayableChart Remix(OjnPlayableChart source, double sourceLevel, double targetLevel)
    {
        sourceLevel = Math.Max(1, sourceLevel);
        targetLevel = Math.Clamp(targetLevel, 1, 60);
        double ratio = targetLevel / sourceLevel;

        var chart = new Chart
        {
            Meta = new ChartMeta
            {
                Title = source.Chart.Meta.Title,
                Artist = source.Chart.Meta.Artist,
                Creator = source.Chart.Meta.Creator + " + o2tom remix",
                AudioFile = source.Chart.Meta.AudioFile,
                Difficulty = new ChartDifficulty { Name = $"C{targetLevel:F0}", Rating = targetLevel },
            },
        };
        chart.Timing.BpmMap.AddRange(source.Chart.Timing.BpmMap
            .Select(p => new BpmPoint { TimeMs = p.TimeMs, Bpm = p.Bpm }));

        var noteSounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
        var bgm = new List<BgmEvent>(source.Bgm);
        var warnings = new List<string>(source.Warnings);

        // copy playable notes (fresh ChartNote instances so the source stays reusable)
        var notes = new List<(ChartNote note, KeysoundRef sound)>();
        foreach (ChartNote n in source.Chart.Notes)
        {
            var copy = new ChartNote { T = n.T, Col = n.Col, D = n.D, Layer = n.Layer, Conf = n.Conf };
            KeysoundRef sound = source.NoteSounds.GetValueOrDefault(n, new KeysoundRef(-1, 1f, 0f));
            notes.Add((copy, sound));
        }

        if (ratio < 0.98)
            ThinNotes(notes, bgm, ratio);
        else if (ratio > 1.02)
            Intensify(notes, ref bgm, ratio, warnings);

        notes.Sort((a, b) =>
        {
            int c = a.note.T.CompareTo(b.note.T);
            return c != 0 ? c : a.note.Col.CompareTo(b.note.Col);
        });
        foreach ((ChartNote note, KeysoundRef sound) in notes)
        {
            chart.Notes.Add(note);
            if (sound.SampleId >= 0) noteSounds[note] = sound;
        }
        bgm.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

        return new OjnPlayableChart { Chart = chart, NoteSounds = noteSounds, Bgm = bgm, Warnings = warnings };
    }

    /// <summary>Demote every k-th playable note to BGM (its sound still plays automatically).</summary>
    private static void ThinNotes(List<(ChartNote note, KeysoundRef sound)> notes, List<BgmEvent> bgm, double ratio)
    {
        double keep = Math.Max(0.25, ratio);
        double acc = 0;
        var kept = new List<(ChartNote, KeysoundRef)>();
        foreach ((ChartNote note, KeysoundRef sound) in notes)
        {
            acc += keep;
            if (acc >= 1.0 || note.IsLong)   // keep LNs — they define the chart's character
            {
                acc -= 1.0;
                kept.Add((note, sound));
            }
            else if (sound.SampleId >= 0)
            {
                bgm.Add(new BgmEvent(note.T, sound.SampleId, sound.Volume, sound.Pan));
            }
        }
        notes.Clear();
        notes.AddRange(kept);
    }

    private static void Intensify(List<(ChartNote note, KeysoundRef sound)> notes,
        ref List<BgmEvent> bgm, double ratio, List<string> warnings)
    {
        if (notes.Count == 0) return;
        double lengthSec = Math.Max(1, (notes.Max(n => n.note.TailT) - notes.Min(n => n.note.T)) / 1000.0);
        int targetAdd = (int)(notes.Count * (ratio - 1.0));

        // per-column occupancy for constraint checks
        var occupancy = new List<(double start, double end)>[7];
        for (int i = 0; i < 7; i++) occupancy[i] = new List<(double, double)>();
        foreach ((ChartNote n, _) in notes)
            occupancy[n.Col].Add((n.T - MinGapMs, n.TailT + MinGapMs));
        foreach (List<(double, double)> lane in occupancy) lane.Sort();

        bool Fits(int col, double t)
        {
            foreach ((double s, double e) in occupancy[col])
            {
                if (t >= s && t <= e) return false;
                if (s > t) break;
            }
            return true;
        }
        void Occupy(int col, double t)
        {
            occupancy[col].Add((t - MinGapMs, t + MinGapMs));
            occupancy[col].Sort();
        }

        int added = 0;

        // pass 1: promote BGM events into playable notes — real sounds become real notes.
        // Deterministic column choice: hash of the event time walks a preference order.
        var remainingBgm = new List<BgmEvent>();
        foreach (BgmEvent e in bgm)
        {
            if (added >= targetAdd) { remainingBgm.Add(e); continue; }
            int start = (int)(e.TimeMs / 97) % 7;   // deterministic pseudo-spread
            int chosen = -1;
            for (int k = 0; k < 7; k++)
            {
                int col = (start + k) % 7;
                if (col == 3 && !Fits(3, e.TimeMs - 200)) continue;  // stay gentle on the thumb
                if (Fits(col, e.TimeMs)) { chosen = col; break; }
            }
            if (chosen < 0) { remainingBgm.Add(e); continue; }
            var n = new ChartNote { T = e.TimeMs, Col = chosen, Layer = "melody", Conf = 0.5 };
            notes.Add((n, new KeysoundRef(e.SampleId, e.Volume, e.Pan)));
            Occupy(chosen, e.TimeMs);
            added++;
        }
        bgm = remainingBgm;

        // pass 2: chord partners on existing notes (reuse the same keysound, quieter)
        if (added < targetAdd)
        {
            var baseNotes = notes.Where(n => !n.note.IsLong).OrderBy(n => n.note.T).ToList();
            int step = Math.Max(1, baseNotes.Count / Math.Max(1, targetAdd - added));
            for (int i = 0; i < baseNotes.Count && added < targetAdd; i += step)
            {
                (ChartNote src, KeysoundRef sound) = baseNotes[i];
                foreach (int offset in new[] { 2, -2, 3, -3 })
                {
                    int col = src.Col + offset;
                    if (col is < 0 or > 6 || col == 3) continue;
                    if (!Fits(col, src.T)) continue;
                    var n = new ChartNote { T = src.T, Col = col, Layer = src.Layer, Conf = 0.4 };
                    notes.Add((n, sound with { Volume = sound.Volume * 0.75f }));
                    Occupy(col, src.T);
                    added++;
                    break;
                }
            }
        }

        if (added < targetAdd)
            warnings.Add($"remix: wanted +{targetAdd} notes, placed +{added} (constraint-limited)");
    }
}
