using O2Tom.Core;
using O2Tom.Core.Bms;
using Xunit;

namespace O2Tom.Core.Tests;

public class BmsParserTests
{
    private static string WriteBms(string content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"o2tom_bms_{Guid.NewGuid():N}.bms");
        File.WriteAllText(path, content);
        return path;
    }

    // 120 BPM, lead-in 1500 ms → measure 0 starts at 1500, one 4/4 measure = 2000 ms.

    [Fact]
    public void Taps_ExactTimings()
    {
        string path = WriteBms("""
            #TITLE Test
            #ARTIST Someone
            #BPM 120
            #WAV01 kick.wav
            #WAV02 snare.wav
            #00011:01000200
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            Assert.Equal("Test", song.Chart.Meta.Title);
            Assert.Equal(2, song.Chart.Notes.Count);
            // 4 slots over 2000 ms: slot 0 → 1500, slot 2 → 2500
            Assert.Equal(1500, song.Chart.Notes[0].T, 6);
            Assert.Equal(2500, song.Chart.Notes[1].T, 6);
            Assert.Equal(0, song.Chart.Notes[0].Col);
            Assert.Equal("kick.wav", song.NoteSounds[song.Chart.Notes[0]]);
            Assert.Equal("snare.wav", song.NoteSounds[song.Chart.Notes[1]]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ExBpm_And_HexBpm_ChangeTiming()
    {
        // measure 0: bpm change to 240 at pos 0.5 via exBPM; note at measure 1 pos 0
        // measure 0 first half at 120 (1000 ms), second half at 240 (500 ms) → measure 1 at 3000
        string path = WriteBms("""
            #BPM 120
            #BPM01 240
            #WAV01 a.wav
            #00008:0001
            #00111:01
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            ChartNote note = Assert.Single(song.Chart.Notes);
            Assert.Equal(3000, note.T, 6);
            Assert.Equal(2, song.Chart.Timing.BpmMap.Count);   // initial + change
            Assert.Equal(240, song.Chart.Timing.BpmMap[1].Bpm);
            Assert.Equal(2500, song.Chart.Timing.BpmMap[1].TimeMs, 6);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DegenerateExBpm_IsIgnored_TimesStayFinite()
    {
        // #BPM01 0 referenced on channel 08 would set bpm = 0 and divide the timer by zero,
        // making every later note time Infinity → NaN (unjudgeable, run never ends).
        string path = WriteBms("""
            #BPM 120
            #BPM01 0
            #WAV01 a.wav
            #00008:0001
            #00111:01010101
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            Assert.Single(song.Chart.Timing.BpmMap);            // initial only, tempo change ignored
            Assert.Equal(120, song.Chart.Timing.BpmMap[0].Bpm);
            Assert.Contains(song.Warnings, w => w.Contains("undefined exBPM"));
            Assert.All(song.Chart.Notes, n => Assert.True(double.IsFinite(n.T)));
            Assert.Equal(3500, song.Chart.Notes[0].T, 6);       // measure 1 pos 0, unaffected
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MeasureLength_Shortens()
    {
        // measure 0 is half length (2 beats = 1000 ms) → measure 1 note at 2500
        string path = WriteBms("""
            #BPM 120
            #WAV01 a.wav
            #00002:0.5
            #00011:01
            #00113:01
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            Assert.Equal(2, song.Chart.Notes.Count);
            Assert.Equal(1500, song.Chart.Notes[0].T, 6);   // measure 0 pos 0 (col 0)
            Assert.Equal(2500, song.Chart.Notes[1].T, 6);   // measure 1 pos 0 (col 2)
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LnChannel_PairsIntoLongNote()
    {
        string path = WriteBms("""
            #BPM 120
            #LNTYPE 1
            #WAV01 pad.wav
            #00051:01000100
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            ChartNote ln = Assert.Single(song.Chart.Notes);
            Assert.True(ln.IsLong);
            Assert.Equal(1500, ln.T, 6);
            Assert.Equal(1000, ln.D, 6);        // pos 0 → pos 0.5 of a 2000 ms measure
            Assert.Equal(0, ln.Col);
            Assert.Equal("pad.wav", song.NoteSounds[ln]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LnObj_ConvertsPreviousTap()
    {
        string path = WriteBms("""
            #BPM 120
            #LNOBJ ZZ
            #WAV01 pad.wav
            #WAVZZ end.wav
            #00012:0100ZZ00
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            ChartNote ln = Assert.Single(song.Chart.Notes);
            Assert.True(ln.IsLong);
            Assert.Equal(1500, ln.T, 6);
            Assert.Equal(1000, ln.D, 6);
            Assert.Equal(1, ln.Col);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Bgm_Stop_And_Scratch()
    {
        string path = WriteBms("""
            #BPM 120
            #STOP01 192
            #WAV01 song.wav
            #WAV02 fx.wav
            #00001:01
            #00009:0001
            #00016:02
            #00211:02
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            // BGM at measure 0 pos 0
            Assert.Single(song.Bgm);
            Assert.Equal(1500, song.Bgm[0].TimeMs, 6);
            // STOP of 192/192 whole note at 120 BPM = 2000 ms at measure 0 pos 0.5 (=2500ms)
            // measure 1 would start at 3500+2000... note at measure 2 pos 0:
            // m0: 1500..3500 plus stop 2000 → m1 starts 5500, m2 starts 7500
            ChartNote note = Assert.Single(song.Chart.Notes);
            Assert.Equal(7500, note.T, 6);
            // scratch dropped with warning
            Assert.Contains(song.Warnings, w => w.Contains("scratch"));
            // stop encoded as bpm-0 segment
            Assert.Contains(song.Chart.Timing.BpmMap, p => p.Bpm == 0);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ParsedBms_PlaysThroughJudgeEngine()
    {
        string path = WriteBms("""
            #TITLE Playable
            #BPM 120
            #WAV01 a.wav
            #00111:01010101
            #00113:01010101
            """);
        try
        {
            BmsSong song = BmsParser.Parse(path);
            Assert.Equal(8, song.Chart.Notes.Count);
            var score = new ScoreState();
            var engine = new JudgeEngine(song.Chart, new BeatJudge(song.Chart.BuildBeatMap()), score);
            foreach (ChartNote n in song.Chart.Notes.OrderBy(n => n.T))
                Assert.Equal(JudgementTier.Cool, engine.Press(n.Col, n.T)!.Value.Tier);
            Assert.True(engine.Finished);
        }
        finally { File.Delete(path); }
    }
}
