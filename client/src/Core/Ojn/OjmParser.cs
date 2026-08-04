namespace O2Tom.Core.Ojn;

/// <summary>One audio sample from an .ojm bank. Ogg bytes are a complete file; WAV samples are
/// raw PCM plus the format fields needed to build a stream.</summary>
public sealed class OjmSample
{
    public required string Name { get; init; }
    public required byte[] Data { get; init; }
    public required bool IsOgg { get; init; }
    // WAV-only fields (PCM)
    public short AudioFormat { get; init; }
    public short Channels { get; init; }
    public int SampleRate { get; init; }
    public short BitsPerSample { get; init; }
}

/// <summary>
/// .ojm reader — C# port of open2jam's OJMParser.java (see _reference/, Artistic License 2.0).
/// Three container variants: M30 (OGG + optional 4-byte XOR "nami"/"0412"), OMC (WAV block-
/// rearrange + rolling XOR, plus plain OGG), and OJM (OMC layout, unencrypted).
/// Sample ids: WAV set 0–999, OGG set 1000+ — matching the +1000 offset in the OJN events.
/// </summary>
public static class OjmParser
{
    private const int M30Signature = 0x0030334D;  // "M30\0"
    private const int OmcSignature = 0x00434D4F;  // "OMC\0"
    private const int OjmSignature = 0x004D4A4F;  // "OJM\0"

    private static readonly byte[] MaskNami = { 0x6E, 0x61, 0x6D, 0x69 };
    private static readonly byte[] Mask0412 = { 0x30, 0x34, 0x31, 0x32 };

    // dumped from NoteTool by the open2jam project (OJMParser.java:34-71)
    private static readonly byte[] RearrangeTable =
    {
        0x10, 0x0E, 0x02, 0x09, 0x04, 0x00, 0x07, 0x01,
        0x06, 0x08, 0x0F, 0x0A, 0x05, 0x0C, 0x03, 0x0D,
        0x0B, 0x07, 0x02, 0x0A, 0x0B, 0x03, 0x05, 0x0D,
        0x08, 0x04, 0x00, 0x0C, 0x06, 0x0F, 0x0E, 0x10,
        0x01, 0x09, 0x0C, 0x0D, 0x03, 0x00, 0x06, 0x09,
        0x0A, 0x01, 0x07, 0x08, 0x10, 0x02, 0x0B, 0x0E,
        0x04, 0x0F, 0x05, 0x08, 0x03, 0x04, 0x0D, 0x06,
        0x05, 0x0B, 0x10, 0x02, 0x0C, 0x07, 0x09, 0x0A,
        0x0F, 0x0E, 0x00, 0x01, 0x0F, 0x02, 0x0C, 0x0D,
        0x00, 0x04, 0x01, 0x05, 0x07, 0x03, 0x09, 0x10,
        0x06, 0x0B, 0x0A, 0x08, 0x0E, 0x00, 0x04, 0x0B,
        0x10, 0x0F, 0x0D, 0x0C, 0x06, 0x05, 0x07, 0x01,
        0x02, 0x03, 0x08, 0x09, 0x0A, 0x0E, 0x03, 0x10,
        0x08, 0x07, 0x06, 0x09, 0x0E, 0x0D, 0x00, 0x0A,
        0x0B, 0x04, 0x05, 0x0C, 0x02, 0x01, 0x0F, 0x04,
        0x0E, 0x10, 0x0F, 0x05, 0x08, 0x07, 0x0B, 0x00,
        0x01, 0x06, 0x02, 0x0C, 0x09, 0x03, 0x0A, 0x0D,
        0x06, 0x0D, 0x0E, 0x07, 0x10, 0x0A, 0x0B, 0x00,
        0x01, 0x0C, 0x0F, 0x02, 0x03, 0x08, 0x09, 0x04,
        0x05, 0x0A, 0x0C, 0x00, 0x08, 0x09, 0x0D, 0x03,
        0x04, 0x05, 0x10, 0x0E, 0x0F, 0x01, 0x02, 0x0B,
        0x06, 0x07, 0x05, 0x06, 0x0C, 0x04, 0x0D, 0x0F,
        0x07, 0x0E, 0x08, 0x01, 0x09, 0x02, 0x10, 0x0A,
        0x0B, 0x00, 0x03, 0x0B, 0x0F, 0x04, 0x0E, 0x03,
        0x01, 0x00, 0x02, 0x0D, 0x0C, 0x06, 0x07, 0x05,
        0x10, 0x09, 0x08, 0x0A, 0x03, 0x02, 0x01, 0x00,
        0x04, 0x0C, 0x0D, 0x0B, 0x10, 0x05, 0x06, 0x0F,
        0x0E, 0x07, 0x09, 0x0A, 0x08, 0x09, 0x0A, 0x00,
        0x07, 0x08, 0x06, 0x10, 0x03, 0x04, 0x01, 0x02,
        0x05, 0x0B, 0x0E, 0x0F, 0x0D, 0x0C, 0x0A, 0x06,
        0x09, 0x0C, 0x0B, 0x10, 0x07, 0x08, 0x00, 0x0F,
        0x03, 0x01, 0x02, 0x05, 0x0D, 0x0E, 0x04, 0x0D,
        0x00, 0x01, 0x0E, 0x02, 0x03, 0x08, 0x0B, 0x07,
        0x0C, 0x09, 0x05, 0x0A, 0x0F, 0x04, 0x06, 0x10,
        0x01, 0x0E, 0x02, 0x03, 0x0D, 0x0B, 0x07, 0x00,
        0x08, 0x0C, 0x09, 0x06, 0x0F, 0x10, 0x05, 0x0A,
        0x04, 0x00,
    };

    public static Dictionary<int, OjmSample> ParseFile(string path)
    {
        using var f = File.OpenRead(path);
        using var r = new BinaryReader(f);
        int signature = r.ReadInt32();
        return signature switch
        {
            M30Signature => ParseM30(r),
            OmcSignature => ParseOmc(r, decrypt: true),
            OjmSignature => ParseOmc(r, decrypt: false),
            _ => throw new InvalidDataException($"unknown OJM signature 0x{signature:X8} in {path}"),
        };
    }

    /// <summary>Bytes left in the file from the current position. Every payload length in an .ojm
    /// is a number the FILE claims — a truncated or corrupt song pack can claim int.MaxValue, and
    /// ReadBytes would try to allocate exactly that. Nothing may be read without checking this.</summary>
    private static int Remaining(BinaryReader r) =>
        (int)Math.Min(int.MaxValue, Math.Max(0, r.BaseStream.Length - r.BaseStream.Position));

    private static void CheckSize(BinaryReader r, int size, string what)
    {
        if (size < 0 || size > Remaining(r))
            throw new InvalidDataException($"{what}: bad chunk size {size} with {Remaining(r)} bytes left");
    }

    private static string CName(byte[] raw, string defaultExt)
    {
        int len = Array.IndexOf(raw, (byte)0);
        if (len < 0) len = raw.Length;
        string name = System.Text.Encoding.ASCII.GetString(raw, 0, len);
        return name.Contains('.') ? name : name + defaultExt;
    }

    private static Dictionary<int, OjmSample> ParseM30(BinaryReader r)
    {
        r.ReadInt32();                       // file format version
        int encryption = r.ReadInt32();
        int sampleCount = r.ReadInt32();
        r.ReadInt32();                       // sample offset
        r.ReadInt32();                       // payload size
        r.ReadInt32();                       // padding

        var samples = new Dictionary<int, OjmSample>();
        for (int i = 0; i < sampleCount; i++)
        {
            if (r.BaseStream.Length - r.BaseStream.Position < 52) break; // bad header count

            string name = CName(r.ReadBytes(32), ".ogg");
            int size = r.ReadInt32();
            short codec = r.ReadInt16();
            r.ReadInt16();                   // codec2
            r.ReadInt32();                   // music flag
            short refId = r.ReadInt16();
            r.ReadInt16();                   // unk zero
            r.ReadInt32();                   // pcm samples

            CheckSize(r, size, $"M30 sample {i}");
            byte[] data = r.ReadBytes(size);
            switch (encryption)
            {
                case 0: break;
                case 16: Xor4(data, MaskNami); break;
                case 32: Xor4(data, Mask0412); break;
                default: throw new InvalidDataException($"unknown M30 encryption flag {encryption}");
            }

            // codec 0 = the "M###" set stored at +1000 (matches note events); codec 5 = "W###" set
            int id = codec == 0 ? 1000 + refId : refId;
            samples[id] = new OjmSample { Name = name, Data = data, IsOgg = true };
        }
        return samples;
    }

    private static void Xor4(byte[] data, byte[] mask)
    {
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            data[i] ^= mask[0]; data[i + 1] ^= mask[1];
            data[i + 2] ^= mask[2]; data[i + 3] ^= mask[3];
        }
    }

    private static Dictionary<int, OjmSample> ParseOmc(BinaryReader r, bool decrypt)
    {
        var samples = new Dictionary<int, OjmSample>();
        r.ReadInt16(); r.ReadInt16();        // unk
        r.ReadInt32();                       // wav start (=20)
        int oggStart = r.ReadInt32();
        int fileSize = r.ReadInt32();
        // both are section ends the FILE claims; a truncated pack can put them past the last byte
        long length = r.BaseStream.Length;
        if (oggStart < 0 || oggStart > length || fileSize < 0 || fileSize > length)
            throw new InvalidDataException(
                $"bad OMC header: oggStart {oggStart}, fileSize {fileSize}, file is {length} bytes");

        long offset = 20;
        int sampleId = 0;
        int accKeyByte = 0xFF, accCounter = 0;   // rolling-xor state spans ALL wav chunks

        while (offset < oggStart)            // WAV set, ids 0-999
        {
            r.BaseStream.Seek(offset, SeekOrigin.Begin);
            string name = CName(r.ReadBytes(32), ".wav");
            short audioFormat = r.ReadInt16();
            short channels = r.ReadInt16();
            int sampleRate = r.ReadInt32();
            r.ReadInt32();                   // bit rate
            r.ReadInt16();                   // block align
            short bitsPerSample = r.ReadInt16();
            r.ReadInt32();                   // "data"
            int chunkSize = r.ReadInt32();
            offset += 56;

            if (chunkSize == 0) { sampleId++; continue; }

            r.BaseStream.Seek(offset, SeekOrigin.Begin);
            CheckSize(r, chunkSize, $"OMC wav sample {sampleId}");
            byte[] data = r.ReadBytes(chunkSize);
            offset += chunkSize;

            if (decrypt)
            {
                data = Rearrange(data);
                OmcXor(data, ref accKeyByte, ref accCounter);
            }

            samples[sampleId] = new OjmSample
            {
                Name = name, Data = data, IsOgg = false,
                AudioFormat = audioFormat, Channels = channels,
                SampleRate = sampleRate, BitsPerSample = bitsPerSample,
            };
            sampleId++;
        }

        sampleId = 1000;
        while (offset < fileSize)            // OGG set, ids 1000+
        {
            r.BaseStream.Seek(offset, SeekOrigin.Begin);
            string name = CName(r.ReadBytes(32), ".ogg");
            int size = r.ReadInt32();
            offset += 36;
            if (size == 0) { sampleId++; continue; }

            r.BaseStream.Seek(offset, SeekOrigin.Begin);
            CheckSize(r, size, $"OMC ogg sample {sampleId}");
            byte[] data = r.ReadBytes(size);
            offset += size;
            samples[sampleId] = new OjmSample { Name = name, Data = data, IsOgg = true };
            sampleId++;
        }
        return samples;
    }

    private static byte[] Rearrange(byte[] encoded)
    {
        int length = encoded.Length;
        int key = ((length % 17) << 4) + (length % 17);
        int blockSize = length / 17;

        byte[] plain = new byte[length];
        Array.Copy(encoded, plain, length);
        for (int block = 0; block < 17; block++)
        {
            Array.Copy(encoded, blockSize * block, plain, blockSize * RearrangeTable[key], blockSize);
            key++;
        }
        return plain;
    }

    private static void OmcXor(byte[] data, ref int accKeyByte, ref int accCounter)
    {
        for (int i = 0; i < data.Length; i++)
        {
            byte temp = data[i];
            byte b = temp;
            if (((accKeyByte << accCounter) & 0x80) != 0) b = (byte)~b;
            data[i] = b;
            accCounter++;
            if (accCounter > 7) { accCounter = 0; accKeyByte = temp; }
        }
    }
}
