using System.Text;

namespace O2Tom.Core.Ojn;

/// <summary>One difficulty inside an .ojn file (each file carries EX/NX/HX).</summary>
public sealed class OjnChartInfo
{
    public required int DifficultyIndex { get; init; }   // 0=EX(easy) 1=NX(normal) 2=HX(hard)
    public required short Level { get; init; }
    public required int NoteCount { get; init; }
    public required int DurationSeconds { get; init; }
    public required int NoteOffset { get; init; }
    public required int NoteOffsetEnd { get; init; }
    public string DifficultyName => DifficultyIndex switch { 0 => "EX", 1 => "NX", _ => "HX" };
}

public sealed class OjnHeader
{
    public required int SongId { get; init; }
    public required string Genre { get; init; }
    public required float Bpm { get; init; }
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public required string Noter { get; init; }
    public required string OjmFile { get; init; }
    public required int CoverOffset { get; init; }
    public required int CoverSize { get; init; }
    public required OjnChartInfo[] Charts { get; init; }  // always 3
    public required string SourcePath { get; init; }
}

/// <summary>Raw OJN note-block event, before time conversion.</summary>
public readonly record struct OjnEvent(
    int Measure,
    double Position,       // 0..1 within the measure
    int Channel,           // 0=time sig, 1=BPM, 2-8=notes 1-7, 9+=autoplay
    float FloatValue,      // time-sig / BPM channels
    int SampleId,          // note channels (zero-based, +1000 for OGG-set samples)
    float Volume,
    float Pan,
    OjnNoteFlag Flag);

public enum OjnNoteFlag { None, Hold, Release }

/// <summary>
/// .ojn reader — a C# port of open2jam's OJNParser.java (see _reference/, Artistic License 2.0).
/// Header layout, event decoding, volume/pan nibbles, the +1000 OGG sample offset, and the
/// %4 note-type flag mapping all follow that implementation.
/// </summary>
public static class OjnParser
{
    private const int Signature = 0x006E6A6F; // "ojn\0"
    private static readonly string[] GenreMap =
        { "Ballad", "Rock", "Dance", "Techno", "Hip-hop", "Soul/R&B", "Jazz", "Funk", "Classical", "Traditional", "Etc" };

    private static Encoding? _eucKr;

    /// <summary>EUC-KR if available (Korean titles), else Latin-1. Callers on .NET must have
    /// registered CodePagesEncodingProvider for 949 to resolve.</summary>
    private static Encoding FallbackEncoding
    {
        get
        {
            if (_eucKr is null)
            {
                try { _eucKr = Encoding.GetEncoding(949); }
                catch (Exception) { _eucKr = Encoding.Latin1; }
            }
            return _eucKr;
        }
    }

    private static string CString(byte[] raw)
    {
        int len = Array.IndexOf(raw, (byte)0);
        if (len < 0) len = raw.Length;
        var slice = raw.AsSpan(0, len);
        // ASCII fast path, else EUC-KR
        bool ascii = true;
        foreach (byte b in slice) if (b > 0x7F) { ascii = false; break; }
        return ascii ? Encoding.ASCII.GetString(slice) : FallbackEncoding.GetString(slice);
    }

    public static OjnHeader ParseHeader(string path)
    {
        using var f = File.OpenRead(path);
        using var r = new BinaryReader(f);

        int songId = r.ReadInt32();
        if (r.ReadInt32() != Signature)
            throw new InvalidDataException($"not an OJN file: {path}");
        r.ReadSingle();                             // encode_version
        int genre = r.ReadInt32();
        float bpm = r.ReadSingle();
        short[] levels = { r.ReadInt16(), r.ReadInt16(), r.ReadInt16() };
        r.ReadInt16();                              // always 0
        _ = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };  // event counts
        int[] notes = { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
        _ = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };  // measure counts
        _ = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };  // package counts
        r.ReadInt16(); r.ReadInt16();               // old encode version / old songid
        r.ReadBytes(20);                            // old genre
        r.ReadInt32();                              // bmp_size
        r.ReadInt32();                              // file_version
        string title = CString(r.ReadBytes(64));
        string artist = CString(r.ReadBytes(32));
        string noter = CString(r.ReadBytes(32));
        string ojmFile = CString(r.ReadBytes(32));
        int coverSize = r.ReadInt32();
        int[] durations = { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
        int[] noteOffsets = { r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
        int coverOffset = r.ReadInt32();

        var charts = new OjnChartInfo[3];
        for (int i = 0; i < 3; i++)
        {
            charts[i] = new OjnChartInfo
            {
                DifficultyIndex = i,
                Level = levels[i],
                NoteCount = notes[i],
                DurationSeconds = durations[i],
                NoteOffset = noteOffsets[i],
                NoteOffsetEnd = i < 2 ? noteOffsets[i + 1] : coverOffset,
            };
        }

        return new OjnHeader
        {
            SongId = songId,
            Genre = GenreMap[genre is < 0 or > 10 ? 10 : genre],
            Bpm = bpm,
            Title = title,
            Artist = artist,
            Noter = noter,
            OjmFile = ojmFile,
            CoverOffset = coverOffset,
            CoverSize = coverSize,
            Charts = charts,
            SourcePath = path,
        };
    }

    /// <summary>Embedded cover image bytes (JPEG), or null if the file has none.</summary>
    public static byte[]? ReadCover(OjnHeader header)
    {
        if (header.CoverSize <= 0) return null;
        using var f = File.OpenRead(header.SourcePath);
        f.Seek(header.CoverOffset, SeekOrigin.Begin);
        byte[] cover = new byte[header.CoverSize];
        f.ReadExactly(cover);
        return cover;
    }

    public static List<OjnEvent> ParseEvents(OjnHeader header, int difficultyIndex)
    {
        OjnChartInfo info = header.Charts[difficultyIndex];
        using var f = File.OpenRead(header.SourcePath);
        f.Seek(info.NoteOffset, SeekOrigin.Begin);
        byte[] block = new byte[info.NoteOffsetEnd - info.NoteOffset];
        f.ReadExactly(block);

        var events = new List<OjnEvent>();
        using var r = new BinaryReader(new MemoryStream(block));

        while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
        {
            int measure = r.ReadInt32();
            short channel = r.ReadInt16();
            short count = r.ReadInt16();
            if (r.BaseStream.Position + count * 4L > r.BaseStream.Length) break;

            for (int i = 0; i < count; i++)
            {
                double position = (double)i / count;
                if (channel is 0 or 1)              // time signature / BPM
                {
                    float v = r.ReadSingle();
                    if (v == 0) continue;
                    events.Add(new OjnEvent(measure, position, channel, v, 0, 0, 0, OjnNoteFlag.None));
                }
                else                                 // note / autoplay
                {
                    short value = r.ReadInt16();
                    byte volumePan = r.ReadByte();
                    int type = r.ReadByte();
                    if (value == 0) continue;       // 0 = no event

                    float volume = ((volumePan >> 4) & 0x0F) / 16f;
                    if (volume == 0) volume = 1;
                    float pan = volumePan & 0x0F;
                    if (pan == 0) pan = 8;
                    pan = (pan - 8) / 8f;

                    int sampleId = value - 1;       // zero-based
                    if (type % 8 > 3) sampleId += 1000;  // OGG sample set
                    type %= 4;

                    OjnNoteFlag flag = type switch
                    {
                        2 => OjnNoteFlag.Hold,
                        3 => OjnNoteFlag.Release,
                        _ => OjnNoteFlag.None,
                    };
                    events.Add(new OjnEvent(measure, position, channel, 0, sampleId, volume, pan, flag));
                }
            }
        }

        events.Sort((a, b) =>
        {
            int c = a.Measure.CompareTo(b.Measure);
            return c != 0 ? c : a.Position.CompareTo(b.Position);
        });
        return events;
    }
}
