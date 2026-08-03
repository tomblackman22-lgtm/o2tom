namespace O2Tom.Core.Ojn;

public readonly record struct KeysoundRef(int SampleId, float Volume, float Pan);

public readonly record struct BgmEvent(double TimeMs, int SampleId, float Volume, float Pan);

/// <summary>An OJN difficulty converted to the o2Tom runtime model plus its keysound wiring.</summary>
public sealed class OjnPlayableChart
{
    public required Chart Chart { get; init; }
    /// <summary>Keysound for each playable note (reference-keyed to Chart.Notes entries).</summary>
    public required Dictionary<ChartNote, KeysoundRef> NoteSounds { get; init; }
    /// <summary>Background samples (channel ≥ 9) scheduled on the song clock.</summary>
    public required List<BgmEvent> Bgm { get; init; }
    public required List<string> Warnings { get; init; }
}

/// <summary>
/// Measure/position → millisecond conversion, ported from open2jam's
/// Render.construct_velocity_tree (Render.java:1427-1518): a "measure" is 4 beats
/// (BEATS_PER_MSEC = 4·60·1000), TIME_SIGNATURE events shrink the current measure
/// (frac_measure), and for OJN sources event positions are NOT scaled by the fraction.
/// The fixed 1500 ms lead-in (DELAY_TIME) is kept — O2Jam charts assume it.
/// </summary>
public static class OjnConverter
{
    private const double BeatsPerMsec = 4 * 60 * 1000;
    private const double DelayTimeMs = 1500;

    public static OjnPlayableChart Convert(OjnHeader header, int difficultyIndex)
    {
        List<OjnEvent> events = OjnParser.ParseEvents(header, difficultyIndex);
        var warnings = new List<string>();

        var chart = new Chart();
        chart.Meta.Title = header.Title;
        chart.Meta.Artist = header.Artist;
        chart.Meta.Creator = header.Noter;
        chart.Meta.AudioFile = header.OjmFile;
        chart.Meta.Difficulty.Name = header.Charts[difficultyIndex].DifficultyName;
        chart.Meta.Difficulty.Rating = header.Charts[difficultyIndex].Level;
        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = header.Bpm });

        var noteSounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
        var bgm = new List<BgmEvent>();
        // open long-note heads per column: (start time, keysound)
        var lnOpen = new (double timeMs, KeysoundRef sound)?[7];

        double timer = DelayTimeMs;
        double bpm = header.Bpm;
        int measure = 0;
        double fracMeasure = 1;
        double measurePointer = 0;

        foreach (OjnEvent e in events)
        {
            while (e.Measure > measure)
            {
                timer += BeatsPerMsec * (fracMeasure - measurePointer) / bpm;
                measure++;
                fracMeasure = 1;
                measurePointer = 0;
            }

            double eventPosition = e.Position;   // OJN: unscaled by fracMeasure
            timer += BeatsPerMsec * (eventPosition - measurePointer) / bpm;
            measurePointer = eventPosition;

            switch (e.Channel)
            {
                case 0: // TIME_SIGNATURE (fractional measure)
                    fracMeasure = e.FloatValue;
                    break;

                case 1: // BPM_CHANGE
                    if (e.FloatValue > 0)
                    {
                        bpm = e.FloatValue;
                        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = timer, Bpm = bpm });
                    }
                    break;

                case >= 2 and <= 8: // playable notes, channels 2-8 → columns 0-6
                {
                    int col = e.Channel - 2;
                    var sound = new KeysoundRef(e.SampleId, e.Volume, e.Pan);
                    switch (e.Flag)
                    {
                        case OjnNoteFlag.None:
                            if (lnOpen[col] is not null)
                                warnings.Add($"tap inside open LN, col {col}, measure {e.Measure}");
                            AddNote(chart, noteSounds, timer, col, 0, sound);
                            break;
                        case OjnNoteFlag.Hold:
                            if (lnOpen[col] is not null)
                                warnings.Add($"HOLD inside open LN, col {col}, measure {e.Measure}");
                            lnOpen[col] = (timer, sound);
                            break;
                        case OjnNoteFlag.Release:
                            if (lnOpen[col] is null)
                            {
                                warnings.Add($"orphan RELEASE, col {col}, measure {e.Measure} — dropped");
                            }
                            else
                            {
                                var (start, headSound) = lnOpen[col]!.Value;
                                lnOpen[col] = null;
                                if (timer > start)
                                    AddNote(chart, noteSounds, start, col, timer - start, headSound);
                                else
                                    warnings.Add($"zero/negative LN, col {col}, measure {e.Measure} — dropped");
                            }
                            break;
                    }
                    break;
                }

                default: // channel ≥ 9: autoplay / background samples
                    bgm.Add(new BgmEvent(timer, e.SampleId, e.Volume, e.Pan));
                    break;
            }
        }

        for (int col = 0; col < 7; col++)
            if (lnOpen[col] is not null)
                warnings.Add($"unterminated LN at end of chart, col {col} — dropped");

        chart.Notes.Sort((a, b) =>
        {
            int c = a.T.CompareTo(b.T);
            return c != 0 ? c : a.Col.CompareTo(b.Col);
        });
        bgm.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

        return new OjnPlayableChart { Chart = chart, NoteSounds = noteSounds, Bgm = bgm, Warnings = warnings };
    }

    private static void AddNote(Chart chart, Dictionary<ChartNote, KeysoundRef> sounds,
        double timeMs, int col, double durationMs, KeysoundRef sound)
    {
        var note = new ChartNote { T = timeMs, Col = col, D = durationMs, Layer = "melody" };
        chart.Notes.Add(note);
        sounds[note] = sound;
    }
}
