using O2Tom.Core;
using O2Tom.Core.Ojn;
using Xunit;

namespace O2Tom.Core.Tests;

public class OjnParserTests
{
    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Fact]
    public void Header_ParsesAllFields()
    {
        OjnHeader h = OjnParser.ParseHeader(Fixture("test_song.ojn"));
        Assert.Equal(999, h.SongId);
        Assert.Equal("Dance", h.Genre);
        Assert.Equal(120f, h.Bpm);
        Assert.Equal("Fixture Song", h.Title);
        Assert.Equal("o2tom tests", h.Artist);
        Assert.Equal("pytest", h.Noter);
        Assert.Equal("test_song.ojm", h.OjmFile);
        Assert.Equal(new short[] { 3, 5, 7 }, h.Charts.Select(c => c.Level).ToArray());
        Assert.Equal(new[] { "EX", "NX", "HX" }, h.Charts.Select(c => c.DifficultyName).ToArray());
        Assert.All(h.Charts, c => Assert.Equal(3, c.NoteCount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Convert_ProducesExactTimings_AllDifficulties(int difficulty)
    {
        // ground truth documented in tests/fixtures/make_ojn_fixture.py build_note_section()
        OjnHeader h = OjnParser.ParseHeader(Fixture("test_song.ojn"));
        OjnPlayableChart p = OjnConverter.Convert(h, difficulty);

        Assert.Empty(p.Warnings);
        Assert.Equal(3, p.Chart.Notes.Count);

        ChartNote tap1 = p.Chart.Notes[0];
        Assert.Equal(1500, tap1.T, 6);
        Assert.Equal(0, tap1.Col);
        Assert.False(tap1.IsLong);
        Assert.Equal(0, p.NoteSounds[tap1].SampleId);

        ChartNote tap2 = p.Chart.Notes[1];
        Assert.Equal(2500, tap2.T, 6);
        Assert.Equal(1, p.NoteSounds[tap2].SampleId);

        ChartNote ln = p.Chart.Notes[2];
        Assert.Equal(3500, ln.T, 6);
        Assert.Equal(1, ln.Col);
        Assert.Equal(500, ln.D, 6);                 // release at 240 BPM: half measure = 500 ms
        Assert.Equal(2, p.NoteSounds[ln].SampleId);

        Assert.Equal(2, p.Chart.Timing.BpmMap.Count);
        Assert.Equal(0, p.Chart.Timing.BpmMap[0].TimeMs);
        Assert.Equal(120, p.Chart.Timing.BpmMap[0].Bpm);
        Assert.Equal(3500, p.Chart.Timing.BpmMap[1].TimeMs, 6);
        Assert.Equal(240, p.Chart.Timing.BpmMap[1].Bpm);

        BgmEvent bgm = Assert.Single(p.Bgm);
        Assert.Equal(4500, bgm.TimeMs, 6);
        Assert.Equal(3, bgm.SampleId);
    }

    [Fact]
    public void ConvertedChart_PlaysThroughJudgeEngine()
    {
        OjnHeader h = OjnParser.ParseHeader(Fixture("test_song.ojn"));
        OjnPlayableChart p = OjnConverter.Convert(h, 1);
        var score = new ScoreState();
        var engine = new JudgeEngine(p.Chart, new BeatJudge(p.Chart.BuildBeatMap()), score);

        Assert.Equal(JudgementTier.Cool, engine.Press(0, 1500)!.Value.Tier);
        Assert.Equal(JudgementTier.Cool, engine.Press(0, 2500)!.Value.Tier);
        Assert.Equal(JudgementTier.Cool, engine.Press(1, 3500)!.Value.Tier);
        Assert.Equal(JudgementTier.Cool, engine.Release(1, 4000)!.Value.Tier);
        Assert.True(engine.Finished);
        Assert.Equal(4, score.CountOf(JudgementTier.Cool));
    }
}

public class OjmParserTests
{
    private static string Fixture(string name) =>
        Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    [Fact]
    public void PlainOjm_ParsesWavSamples()
    {
        var samples = OjmParser.ParseFile(Fixture("test_song.ojm"));
        Assert.Equal(4, samples.Count);
        for (int i = 0; i < 4; i++)
        {
            OjmSample s = samples[i];
            Assert.False(s.IsOgg);
            Assert.Equal($"beep{i}.wav", s.Name);
            Assert.Equal(1, s.AudioFormat);
            Assert.Equal(1, s.Channels);
            Assert.Equal(44100, s.SampleRate);
            Assert.Equal(16, s.BitsPerSample);
            Assert.Equal(4410 * 2, s.Data.Length);   // 100 ms of 16-bit mono
        }
    }

    [Fact]
    public void M30_DecryptsNamiXor_AndMapsIds()
    {
        var samples = OjmParser.ParseFile(Fixture("m30_fixture.ojm"));
        Assert.Equal(2, samples.Count);
        // codec 5 = W set at ref id; codec 0 = M set at ref+1000
        Assert.Equal(System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("OGGDATA1", 4))), samples[7].Data);
        Assert.Equal(System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("OGGDATA2", 4))), samples[1003].Data);
        Assert.True(samples[7].IsOgg);
    }

    [Fact]
    public void Omc_DecryptsRearrangeAndRollingXor()
    {
        var samples = OjmParser.ParseFile(Fixture("omc_fixture.ojm"));
        byte[] expected = File.ReadAllBytes(Fixture("omc_expected_plain.bin"));
        OjmSample s = Assert.Single(samples).Value;
        Assert.Equal("enc.wav", s.Name);
        Assert.Equal(expected, s.Data);
    }

    /// <summary>Copy a fixture with one 32-bit length field overwritten — exactly what a truncated
    /// or corrupt .ojm out of a downloaded song pack looks like to the parser.</summary>
    private static string Corrupt(string fixture, int offset, int value)
    {
        byte[] bytes = File.ReadAllBytes(Fixture(fixture));
        BitConverter.GetBytes(value).CopyTo(bytes, offset);
        string path = Path.Combine(Path.GetTempPath(), $"o2tom_bad_{Guid.NewGuid():N}.ojm");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // Offsets are the size fields of the FIRST sample in each container:
    //   M30 — 4 signature + 24 header + 32 name  = 60
    //   OMC — 4 signature + 12 header, oggStart 16, then 32 name + 32 fmt/"data" = 72 chunk size
    [Theory]
    [InlineData("m30_fixture.ojm", 60)]     // M30 sample payload
    [InlineData("test_song.ojm", 72)]       // OMC-layout WAV chunk
    [InlineData("test_song.ojm", 16)]       // OMC header fileSize
    public void ImpossibleLength_IsRejected_NotAllocated(string fixture, int offset)
    {
        string path = Corrupt(fixture, offset, int.MaxValue);
        try
        {
            Assert.Throws<InvalidDataException>(() => OjmParser.ParseFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
