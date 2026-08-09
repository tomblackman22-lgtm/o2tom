using Godot;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

/// <summary>
/// Keysound playback for O2Jam songs: OJM samples → AudioStreams + a round-robin player pool.
/// O2Jam songs have no backing track — the BGM slices and note keysounds ARE the music.
/// </summary>
public sealed partial class KeysoundBank : Node
{
    // The BGM channel carries the actual music (a stream of overlapping multi-second slices) and
    // three paths pile note keysounds on top of it: lane-fold casualties, thinned remix notes and
    // every DuoSession voice. 16 voices ran out on dense charts — worst at Mia's 3 keys, where
    // DuoChart.ToLanes merges 7 columns down to 3 and demotes the losers. ~112 AudioStreamPlayer
    // nodes is nothing beside the 1000 fps draw loop.
    private const int PoolSize = 64;
    private const int BgmPoolSize = 48;

    private readonly Dictionary<int, AudioStream> _streams = new();
    private readonly List<AudioStreamPlayer> _pool = new();
    private readonly List<AudioStreamPlayer> _bgmPool = new();
    private int _next;
    private int _nextBgm;

    public int SampleCount => _streams.Count;
    public List<string> Warnings { get; } = new();

    public static KeysoundBank Load(string ojmPath) =>
        FromSamples(OjmParser.ParseFile(ojmPath));

    /// <summary>
    /// Build a bank from already-parsed samples. Parsing/decryption (the slow part) can run on
    /// a background thread; THIS must run on the main thread (creates Godot objects).
    /// </summary>
    public static KeysoundBank FromSamples(Dictionary<int, OjmSample> samples)
    {
        var bank = new KeysoundBank();
        foreach ((int id, OjmSample s) in samples)
        {
            try
            {
                AudioStream? stream = ToStream(s, bank.Warnings);
                if (stream is not null) bank._streams[id] = stream;
            }
            catch (Exception e)
            {
                bank.Warnings.Add($"sample {id} ({s.Name}): {e.Message}");
            }
        }
        bank.CreatePools();
        return bank;
    }

    /// <summary>
    /// Fixed pan positions. AudioStreamPlayer has no pan of its own in Godot 4, so the per-note
    /// pan decoded from the OJN volume/pan nibble is realised by routing each voice to the nearest
    /// of these buses. Charters place instruments across the field deliberately; without this
    /// every song collapses to dead centre.
    /// </summary>
    private static readonly float[] PanSteps = { -1f, -0.5f, 0f, 0.5f, 1f };
    private static readonly string[] PanBuses = { "Pan-1", "Pan-Half", "PanCentre", "Pan+Half", "Pan+1" };

    /// <summary>Buses live on the AudioServer, not on the bank, so they outlive a song change —
    /// build them once and reuse them for every bank.</summary>
    private static void EnsurePanBuses()
    {
        for (int i = 0; i < PanSteps.Length; i++)
        {
            if (AudioServer.GetBusIndex(PanBuses[i]) >= 0) continue;
            AudioServer.AddBus();
            int idx = AudioServer.BusCount - 1;
            AudioServer.SetBusName(idx, PanBuses[i]);
            AudioServer.SetBusSend(idx, "Master");
            AudioServer.AddBusEffect(idx, new AudioEffectPanner { Pan = PanSteps[i] });
        }
    }

    /// <summary>Nearest pan step for a pan in −1…+1 (OJN yields −0.875…+0.875).</summary>
    private static string BusFor(float pan) =>
        PanBuses[Math.Clamp((int)Math.Round((Mathf.Clamp(pan, -1f, 1f) + 1f) * 2f), 0, PanBuses.Length - 1)];

    private void CreatePools()
    {
        EnsurePanBuses();
        for (int i = 0; i < PoolSize; i++)
        {
            var p = new AudioStreamPlayer { Bus = "Master" };
            _pool.Add(p);
            AddChild(p);
        }
        for (int i = 0; i < BgmPoolSize; i++)
        {
            var p = new AudioStreamPlayer { Bus = "Master" };
            _bgmPool.Add(p);
            AddChild(p);
        }
    }

    /// <summary>
    /// Build a bank from loose keysound files (BMS packs). Returns the bank plus a
    /// filename→sampleId map. Handles the classic BMS quirks: referenced ".wav" files that are
    /// actually OGG data, and files shipped with a different extension than referenced.
    /// </summary>
    public static (KeysoundBank bank, Dictionary<string, int> ids) LoadFromFolder(
        string folder, IEnumerable<string> fileNames)
    {
        var bank = new KeysoundBank();
        var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int nextId = 0;
        foreach (string name in fileNames.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? path = ResolveAudioFile(folder, name);
            if (path is null) { bank.Warnings.Add($"keysound not found: {name}"); continue; }
            try
            {
                AudioStream? stream = StreamFromFile(path, bank.Warnings);
                if (stream is null) continue;
                bank._streams[nextId] = stream;
                ids[name] = nextId;
                nextId++;
            }
            catch (Exception e) { bank.Warnings.Add($"{name}: {e.Message}"); }
        }
        bank.CreatePools();
        return (bank, ids);
    }

    private static string? ResolveAudioFile(string folder, string name)
    {
        string exact = Path.Combine(folder, name);
        if (File.Exists(exact)) return exact;
        string stem = Path.Combine(folder, Path.GetFileNameWithoutExtension(name));
        foreach (string ext in new[] { ".ogg", ".wav", ".mp3" })
            if (File.Exists(stem + ext)) return stem + ext;
        return null;
    }

    /// <summary>Sniff real format by magic bytes — extensions lie in BMS packs.</summary>
    public static AudioStream? StreamFromFile(string path, List<string> warnings)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 12) return null;

        if (bytes[0] == 'O' && bytes[1] == 'g' && bytes[2] == 'g' && bytes[3] == 'S')
            return AudioStreamOggVorbis.LoadFromBuffer(bytes);

        if (bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
            return WavFromRiff(bytes, path, warnings);

        if ((bytes[0] == 'I' && bytes[1] == 'D' && bytes[2] == '3') || (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0))
            return new AudioStreamMP3 { Data = bytes };

        warnings.Add($"{Path.GetFileName(path)}: unknown audio container");
        return null;
    }

    private static AudioStream? WavFromRiff(byte[] bytes, string path, List<string> warnings)
    {
        using var r = new BinaryReader(new MemoryStream(bytes));
        r.BaseStream.Seek(12, SeekOrigin.Begin);            // skip RIFF size WAVE
        short format = 0, channels = 0, bits = 0;
        int rate = 0;
        byte[]? data = null;
        while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
        {
            string chunkId = new(r.ReadChars(4));
            int size = r.ReadInt32();
            long next = r.BaseStream.Position + size + (size % 2);
            if (chunkId == "fmt ")
            {
                format = r.ReadInt16();
                channels = r.ReadInt16();
                rate = r.ReadInt32();
                r.ReadInt32(); r.ReadInt16();
                bits = r.ReadInt16();
            }
            else if (chunkId == "data")
            {
                data = r.ReadBytes(size);
            }
            if (next > r.BaseStream.Length) break;
            r.BaseStream.Seek(next, SeekOrigin.Begin);
        }
        if (data is null || format != 1 || bits is not (8 or 16))
        {
            warnings.Add($"{Path.GetFileName(path)}: unsupported WAV (fmt {format}, {bits}-bit)");
            return null;
        }
        return new AudioStreamWav
        {
            Data = bits == 8 ? UnsignedToSigned(data) : data,
            Format = bits == 16 ? AudioStreamWav.FormatEnum.Format16Bits : AudioStreamWav.FormatEnum.Format8Bits,
            MixRate = rate,
            Stereo = channels == 2,
        };
    }

    /// <summary>
    /// WAV stores 8-bit PCM UNSIGNED (0-255, silence at 128). Godot's Format8Bits is SIGNED —
    /// its own WAV importer subtracts 128 on the way in, and we were handing it the raw bytes.
    /// Every 8-bit keysound therefore played with its sign bit inverted: silence sat at full
    /// negative and the waveform wrapped, which is gross distortion, not a subtle level error.
    /// 285 such samples turned up in the first 40 songs of the library, so this was audible on
    /// most nights. A copy, never in place: the source buffer is the parsed sample and a second
    /// conversion would undo the first.
    /// </summary>
    private static byte[] UnsignedToSigned(byte[] pcm8)
    {
        var signed = new byte[pcm8.Length];
        for (int i = 0; i < pcm8.Length; i++) signed[i] = (byte)(pcm8[i] ^ 0x80);
        return signed;
    }

    private static AudioStream? ToStream(OjmSample s, List<string> warnings)
    {
        if (s.IsOgg)
            return AudioStreamOggVorbis.LoadFromBuffer(s.Data);

        if (s.AudioFormat != 1) { warnings.Add($"{s.Name}: unsupported WAV format {s.AudioFormat}"); return null; }
        if (s.BitsPerSample is not (8 or 16)) { warnings.Add($"{s.Name}: unsupported bit depth {s.BitsPerSample}"); return null; }
        return new AudioStreamWav
        {
            // same unsigned->signed conversion as the RIFF path — see UnsignedToSigned
            Data = s.BitsPerSample == 8 ? UnsignedToSigned(s.Data) : s.Data,
            Format = s.BitsPerSample == 16 ? AudioStreamWav.FormatEnum.Format16Bits : AudioStreamWav.FormatEnum.Format8Bits,
            MixRate = s.SampleRate,
            Stereo = s.Channels == 2,
        };
    }

    /// <summary>
    /// Play a sample. BGM slices get their own dedicated pool so a flurry of keysounds can
    /// never steal the voice carrying the background music (audible music drop-outs).
    /// Keysound voices prefer an idle player and only steal round-robin when all are busy.
    /// <paramref name="pan"/> is the note's own −1…+1 placement; it is quantised to the nearest
    /// pan bus (pan is trailing and optional so callers that have no pan to give stay unchanged).
    /// </summary>
    public void Play(int sampleId, float volume, bool bgm = false, float pan = 0f)
    {
        if (!_streams.TryGetValue(sampleId, out AudioStream? stream)) return;
        List<AudioStreamPlayer> pool = bgm ? _bgmPool : _pool;
        ref int next = ref bgm ? ref _nextBgm : ref _next;

        AudioStreamPlayer? player = null;
        for (int i = 0; i < pool.Count; i++)
        {
            int idx = (next + i) % pool.Count;
            if (!pool[idx].Playing) { player = pool[idx]; next = (idx + 1) % pool.Count; break; }
        }
        if (player is null)                          // all busy — steal round-robin
        {
            player = pool[next];
            next = (next + 1) % pool.Count;
        }

        player.Stop();
        player.Stream = stream;
        player.Bus = BusFor(pan);
        player.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(volume, 0.05f, 1f));
        player.PitchScale = _rate;   // a stolen voice must sound at the CURRENT rate, not the last one
        player.Play();
    }

    private float _rate = 1f;

    /// <summary>Practice rate. With no backing track the music IS this pool, so scaling every
    /// voice is an exact tape slowdown: slices lengthen by the same factor as the gaps between
    /// them, which is why no time-stretching is needed and no gaps open up.</summary>
    public void SetRate(double rate)
    {
        _rate = (float)Math.Clamp(rate, MonoClock.MinRate, MonoClock.MaxRate);
        foreach (AudioStreamPlayer p in _pool.Concat(_bgmPool)) p.PitchScale = _rate;
    }

    public void StopAll()
    {
        foreach (AudioStreamPlayer p in _pool.Concat(_bgmPool)) { p.Stop(); p.StreamPaused = false; }
    }

    /// <summary>Freeze/unfreeze currently sounding samples (long BGM slices must pause with the song).</summary>
    public void SetPaused(bool paused)
    {
        foreach (AudioStreamPlayer p in _pool.Concat(_bgmPool)) p.StreamPaused = paused;
    }
}
