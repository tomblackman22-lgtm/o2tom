using System.Globalization;
using System.Text;

namespace O2Tom.Core.Bms;

/// <summary>A parsed BMS song: chart + keysound file references + BGM schedule.</summary>
public sealed class BmsSong
{
    public required Chart Chart { get; init; }
    /// <summary>Keysound per playable note → file name from #WAVxx (resolve in the BMS folder).</summary>
    public required Dictionary<ChartNote, string> NoteSounds { get; init; }
    /// <summary>Background keysounds: (timeMs, wav file name).</summary>
    public required List<(double TimeMs, string File)> Bgm { get; init; }
    public required List<string> Warnings { get; init; }
    public string Genre = "";
}

/// <summary>
/// BMS/BME importer (M2) — the common 7-key subset:
/// #TITLE/#ARTIST/#BPM/#GENRE/#PLAYLEVEL, #WAVxx, #BPMxx (exBPM), #STOPxx, #LNOBJ,
/// channel 01 BGM, 02 measure length, 03 hex BPM, 08 exBPM, 09 STOP,
/// 11-19 note channels (7K mapping, scratch 16 dropped with a warning),
/// 51-59 long-note channels (LNTYPE 1 on/off pairs). Base-36 ids.
/// #RANDOM/#IF blocks are not evaluated (warned; all branches read).
/// </summary>
public static class BmsParser
{
    private static readonly Dictionary<string, int> KeyChannels = new()
    {
        ["11"] = 0, ["12"] = 1, ["13"] = 2, ["14"] = 3, ["15"] = 4, ["18"] = 5, ["19"] = 6,
    };
    private static readonly Dictionary<string, int> LnChannels = new()
    {
        ["51"] = 0, ["52"] = 1, ["53"] = 2, ["54"] = 3, ["55"] = 4, ["58"] = 5, ["59"] = 6,
    };

    private enum RawKind { Bpm, Stop, Tap, Ln, Bgm }

    private readonly record struct RawObj(int Measure, double Position, RawKind Kind, int Column, int Value, double FloatValue);

    public static BmsSong Parse(string path)
    {
        var warnings = new List<string>();
        string[] lines = ReadLinesDetectEncoding(path);

        var chart = new Chart();
        chart.Meta.Creator = "BMS import";
        chart.Meta.Difficulty.Name = "BMS";
        double initialBpm = 130;
        var wavMap = new Dictionary<int, string>();
        var exBpm = new Dictionary<int, double>();
        var stops = new Dictionary<int, double>();       // 1/192nds of a whole note
        var measureLength = new Dictionary<int, double>();
        int? lnObj = null;
        string genre = "";
        bool warnedRandom = false;

        var objs = new List<RawObj>();

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (!line.StartsWith('#')) continue;
            string upper = line.ToUpperInvariant();

            if (upper.StartsWith("#RANDOM") || upper.StartsWith("#IF") || upper.StartsWith("#ENDIF") || upper.StartsWith("#ELSE"))
            {
                if (!warnedRandom) warnings.Add("#RANDOM/#IF not supported — all branches read");
                warnedRandom = true;
                continue;
            }

            if (TryHeader(line, "#TITLE", out string title)) { chart.Meta.Title = title; continue; }
            if (TryHeader(line, "#ARTIST", out string artist)) { chart.Meta.Artist = artist; continue; }
            if (TryHeader(line, "#GENRE", out string g)) { genre = g; continue; }
            if (TryHeader(line, "#PLAYLEVEL", out string lvl))
            {
                if (double.TryParse(lvl, NumberStyles.Any, CultureInfo.InvariantCulture, out double rating))
                    chart.Meta.Difficulty.Rating = rating;
                continue;
            }
            if (upper.StartsWith("#BPM ") || upper.StartsWith("#BPM\t"))
            {
                if (double.TryParse(line[4..].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double b) && b > 0)
                    initialBpm = b;
                continue;
            }
            if (upper.StartsWith("#LNOBJ") && line.Length >= 8)
            {
                lnObj = Base36(line.Trim()[^2..]);
                continue;
            }
            if (upper.StartsWith("#LNTYPE")) continue;

            if (upper.StartsWith("#WAV") && line.Length > 7)
            {
                int id = Base36(line.Substring(4, 2));
                if (id >= 0) wavMap[id] = line[6..].Trim();
                continue;
            }
            if (upper.StartsWith("#BPM") && line.Length > 7 && line[4] is not (' ' or '\t'))
            {
                int id = Base36(line.Substring(4, 2));
                // v > 0 matches #BPM (:84) and channel 03 (:141) — a 0/negative/NaN exBPM would
                // divide the timer by zero below and turn every later note time into NaN
                if (id >= 0 && double.TryParse(line[6..].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v) && v > 0)
                    exBpm[id] = v;
                continue;
            }
            if (upper.StartsWith("#STOP") && line.Length > 8 && char.IsLetterOrDigit(line[5]))
            {
                int id = Base36(line.Substring(5, 2));
                if (id >= 0 && double.TryParse(line[7..].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v))
                    stops[id] = v;
                continue;
            }

            // measure data: #mmmcc:data
            if (line.Length >= 8 && line[6] == ':' && int.TryParse(line.AsSpan(1, 3), out int measure))
            {
                string channel = line.Substring(4, 2).ToUpperInvariant();
                string data = line[7..].Trim().Replace(" ", "");

                if (channel == "02")
                {
                    if (double.TryParse(data, NumberStyles.Any, CultureInfo.InvariantCulture, out double len) && len > 0)
                        measureLength[measure] = len;
                    continue;
                }

                int pairs = data.Length / 2;
                for (int i = 0; i < pairs; i++)
                {
                    string token = data.Substring(i * 2, 2);
                    if (token == "00") continue;
                    double pos = (double)i / pairs;
                    switch (channel)
                    {
                        case "01":
                            objs.Add(new RawObj(measure, pos, RawKind.Bgm, -1, Base36(token), 0));
                            break;
                        case "03":
                            if (int.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexBpm) && hexBpm > 0)
                                objs.Add(new RawObj(measure, pos, RawKind.Bpm, -1, 0, hexBpm));
                            break;
                        case "08":
                            if (exBpm.TryGetValue(Base36(token), out double xv))
                                objs.Add(new RawObj(measure, pos, RawKind.Bpm, -1, 0, xv));
                            else warnings.Add($"undefined exBPM {token} @ measure {measure}");
                            break;
                        case "09":
                            if (stops.TryGetValue(Base36(token), out double sv))
                                objs.Add(new RawObj(measure, pos, RawKind.Stop, -1, 0, sv));
                            break;
                        case "16":
                            warnings.Add($"scratch note dropped @ measure {measure} (7K only)");
                            break;
                        default:
                            if (KeyChannels.TryGetValue(channel, out int col))
                                objs.Add(new RawObj(measure, pos, RawKind.Tap, col, Base36(token), 0));
                            else if (LnChannels.TryGetValue(channel, out int lnCol))
                                objs.Add(new RawObj(measure, pos, RawKind.Ln, lnCol, Base36(token), 0));
                            break;
                    }
                }
            }
        }

        chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = initialBpm });

        // sort: measure → position → (BPM/STOP before notes on the same tick)
        objs.Sort((a, b) =>
        {
            int c = a.Measure.CompareTo(b.Measure);
            if (c != 0) return c;
            c = a.Position.CompareTo(b.Position);
            if (c != 0) return c;
            return TickOrder(a.Kind).CompareTo(TickOrder(b.Kind));
        });

        const double leadInMs = 1500;
        double timer = leadInMs;
        double bpm = initialBpm;
        int curMeasure = 0;
        double measurePointer = 0;

        double MeasureBeats(int m) => 4.0 * measureLength.GetValueOrDefault(m, 1.0);

        var noteSounds = new Dictionary<ChartNote, string>(ReferenceEqualityComparer.Instance);
        var bgmOut = new List<(double, string)>();
        var lnOpen = new (double t, string wav)?[7];
        var lastTap = new ChartNote?[7];

        foreach (RawObj o in objs)
        {
            while (o.Measure > curMeasure)
            {
                timer += (1.0 - measurePointer) * MeasureBeats(curMeasure) * 60000.0 / bpm;
                curMeasure++;
                measurePointer = 0;
            }
            timer += (o.Position - measurePointer) * MeasureBeats(curMeasure) * 60000.0 / bpm;
            measurePointer = o.Position;

            switch (o.Kind)
            {
                case RawKind.Bpm:
                    bpm = o.FloatValue;
                    chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = timer, Bpm = bpm });
                    break;

                case RawKind.Stop:
                {
                    double stopMs = o.FloatValue / 192.0 * 4.0 * 60000.0 / bpm;
                    chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = timer, Bpm = 0 });
                    chart.Timing.BpmMap.Add(new BpmPoint { TimeMs = timer + stopMs, Bpm = bpm });
                    timer += stopMs;
                    break;
                }

                case RawKind.Bgm:
                    if (wavMap.TryGetValue(o.Value, out string? bgmWav))
                        bgmOut.Add((timer, bgmWav));
                    break;

                case RawKind.Tap:
                {
                    if (lnObj.HasValue && o.Value == lnObj.Value && lastTap[o.Column] is { } head)
                    {
                        head.D = timer - head.T;         // LNOBJ: previous tap becomes the LN
                        lastTap[o.Column] = null;
                    }
                    else
                    {
                        var n = new ChartNote { T = timer, Col = o.Column, Layer = "melody" };
                        chart.Notes.Add(n);
                        noteSounds[n] = wavMap.GetValueOrDefault(o.Value, "");
                        lastTap[o.Column] = n;
                    }
                    break;
                }

                case RawKind.Ln:
                {
                    if (lnOpen[o.Column] is null)
                    {
                        lnOpen[o.Column] = (timer, wavMap.GetValueOrDefault(o.Value, ""));
                    }
                    else
                    {
                        (double start, string wav) = lnOpen[o.Column]!.Value;
                        lnOpen[o.Column] = null;
                        if (timer > start)
                        {
                            var n = new ChartNote { T = start, Col = o.Column, D = timer - start, Layer = "melody" };
                            chart.Notes.Add(n);
                            noteSounds[n] = wav;
                        }
                        else warnings.Add($"zero-length LN col {o.Column} @ measure {o.Measure}");
                    }
                    break;
                }
            }
        }

        for (int col = 0; col < 7; col++)
            if (lnOpen[col] is not null)
                warnings.Add($"unterminated LN col {col} at end of file — dropped");

        chart.Notes.Sort((a, b) =>
        {
            int c = a.T.CompareTo(b.T);
            return c != 0 ? c : a.Col.CompareTo(b.Col);
        });
        bgmOut.Sort((a, b) => a.Item1.CompareTo(b.Item1));

        return new BmsSong
        {
            Chart = chart,
            NoteSounds = noteSounds,
            Bgm = bgmOut,
            Warnings = warnings,
            Genre = genre,
        };
    }

    private static int TickOrder(RawKind kind) => kind switch
    {
        RawKind.Bpm => 0, RawKind.Stop => 1, _ => 2,
    };

    private static bool TryHeader(string line, string tag, out string value)
    {
        value = "";
        if (!line.StartsWith(tag, StringComparison.OrdinalIgnoreCase)) return false;
        if (line.Length <= tag.Length || line[tag.Length] is not (' ' or '\t')) return false;
        value = line[tag.Length..].Trim();
        return value.Length > 0;
    }

    private static int Base36(string s)
    {
        int result = 0;
        foreach (char raw in s)
        {
            char c = char.ToUpperInvariant(raw);
            int digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'Z' => c - 'A' + 10,
                _ => -1,
            };
            if (digit < 0) return -1;
            result = result * 36 + digit;
        }
        return result;
    }

    private static string[] ReadLinesDetectEncoding(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        // BMS files are traditionally Shift-JIS; prefer UTF-8 when it decodes cleanly
        try
        {
            var utf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
            return utf8.GetString(bytes).Split('\n');
        }
        catch (DecoderFallbackException)
        {
            try { return Encoding.GetEncoding(932).GetString(bytes).Split('\n'); }
            catch (Exception) { return Encoding.Latin1.GetString(bytes).Split('\n'); }
        }
    }
}
