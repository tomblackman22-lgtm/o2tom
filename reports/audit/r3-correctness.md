# r3 — correctness + resources audit

Reviewer: correctness. Scope: O2Jam fidelity engine vs `docs/o2jam-behaviour.md`, resource lifetime,
failure handling, concurrency, and TEST GAPS.

Evidence gathered this pass:
- `-- --smoke` → SMOKE PASS
- `-- --autotest-duo` → DUO SELFTEST OK (232/232, 91/91)
- `-- --autotest` → AUTOTEST OK, **and `WARNING: 2 ObjectDB instances were leaked at exit`**
- `-- --autotest --verbose` → `Leaked instance: AudioStreamWAV… Reference count: 1` /
  `Leaked instance: AudioStreamPlaybackWAV… Reference count: 1`
- `reports/shots/duo_play.png` read as pixels — combo 6 / 2, score 1200 / 400, 100% accuracy,
  **no judgement word, no hit burst on either side**

No LOCKED decision is challenged anywhere below.

---

## 1. Theme Studio writes settings to DISK mid-song (breaks LOCKED decision 8)

**Where:** `client/src/Game/Main.cs:1931` (`StudioAdjust`), `client/src/Game/Main.cs:1888`
(`StudioAction`)

**Issue.** The studio dock is explicitly reachable while playing —
`Main.cs:1227`: `if (_state is State.Menu or State.Playing) { … if (_studioOpen && StudioInput(key)) return; }`.
`StudioInput` routes `←/→` into `StudioAdjust` and `Enter` into `StudioAction`, and both end with a
bare `SaveSettings()`. `SaveSettings()` → `Settings.Save()` performs, synchronously on the main
thread: `File.WriteAllText(user://o2tom_library.json)`, then
`File.WriteAllText(settings.json.tmp)`, then `File.Move(… overwrite: true)` — **two full file
writes plus a rename per keypress**, and arrow keys autorepeat.

The rest of the in-song code already knows this is forbidden: `[`/`]` combo cycling
(`Main.cs:2311`), speed (`2292`), volume (`2333`) and the duo keys all set `_settingsDirty = true`
and defer to `FlushSettings()`. `FlushSettings`'s own comment states the rule: *"a synchronous file
write must never share a frame with the judgement clock."* The studio path bypasses it.

At 1000 fps a frame is 1 ms; a Windows write + rename (with a virus scanner in the path) is
routinely 5–30 ms. That is a guaranteed judgement-clock hiccup exactly while the player is
watching the field.

**Fix.** In both methods replace `SaveSettings();` with
`if (_state == State.Playing) _settingsDirty = true; else SaveSettings();`
(`RebuildSkin()` stays — it is cache-backed and cheap). `AbortToMenu`/`FinishSession`/
`RestartSession`/`_Notification` already call `FlushSettings()`, so nothing is lost.

**Impact:** high · **Risk:** low

---

## 2. A BMS extended-tempo value of 0 produces a run that can never end

**Where:** `client/src/Core/Bms/BmsParser.cs:104`

```csharp
if (id >= 0 && double.TryParse(line[6..].Trim(), …, out double v))
    exBpm[id] = v;                      // <-- no  && v > 0
```

**Issue.** Every other tempo entry point is guarded: the `#BPM` header checks `b > 0`
(`BmsParser.cs:84`), and the inline hex channel-03 path checks `hexBpm > 0`
(`BmsParser.cs:141`). The `#BPMxx` extended-tempo table is not. A `#BPM01 0` referenced on channel
08 then reaches `BmsParser.cs:206` (`bpm = o.FloatValue`), and the very next
`timer += … * 60000.0 / bpm` (`BmsParser.cs:196` and `:200`) divides by zero → `timer` becomes
`+∞`, and the first `∞ − ∞` makes it `NaN`. Every later note time is non-finite.

Nothing catches it downstream: `Chart.Validate()` compares with `<`, and every comparison against
`NaN` is false, so the chart validates. `BeatMap.GetBeat` then returns `NaN`,
`BeatJudge.CalculateHit` returns `NaN`, and `Missed(NaN)` (`Judgement.cs:48`, `NaN < -0.8`) is
**false forever** — so the per-frame sweep never retires the notes, `Engine.Finished` never becomes
true, `_finishedAt` is never set (`GameSession.cs:151`), and `Over` never fires. The player sits on
a field of notes stacked at `NaN` coordinates with no way out except Esc-Esc, and no result is
recorded. A negative `#BPMxx` instead walks `timer` backwards, so `BpmMap` is unsorted and
`BuildBeatMap` throws — at least that path is caught.

**Fix.** `exBpm[id] = v;` → guard with `&& v > 0` exactly as lines 84 and 141 do. Add a
`BmsTests` case that feeds `#BPM01 0` + a channel-08 reference and asserts the tempo is ignored and
all note times are finite.

**Impact:** high · **Risk:** low

---

## 3. `Chart.Validate()` never checks tempo or finiteness

**Where:** `client/src/Core/ChartModel.cs:33-54`

**Issue.** `Validate()` checks format version, that `bpmMap` is non-empty, starts at `timeMs 0`
and is sorted, plus note column / duration / ordering. It never checks the **BPM values** and never
checks that any number is finite. So `{"bpmMap":[{"timeMs":0,"bpm":0}]}` is a legal o2Tom chart.

Consequence is the same terminal state as finding 2, reached from a different door: a single
BPM-0 segment makes `BeatMap.GetBeat(t)` return a constant, so `CalculateHit` is always `0` →
every note is COOL regardless of when you press, `Missed()` never fires, and the song never ends.
`BeatToY` also collapses, so the whole chart is drawn stacked on the judge line. The reachable
sources are the librosa library generator (`library/**/*.o2t.json`) and any hand-edited or
truncated chart file — a tempo-detection failure writing `0` is exactly the kind of thing that
pipeline can emit. (I scanned the 5 charts currently on disk: all clean, so this is latent.)

BPM-0 must stay legal *inside* the map — that is how STOPs are encoded (`BeatMap.cs` doc comment,
`BmsParser.cs:213`) — so the rule is first-and-last only.

**Fix.** In `Validate()` add:
```csharp
if (!(Timing.BpmMap[0].Bpm > 0)) throw new InvalidDataException("first bpm must be > 0");
if (!(Timing.BpmMap[^1].Bpm > 0)) throw new InvalidDataException("chart ends inside a stop");
foreach (BpmPoint b in Timing.BpmMap)
    if (b.Bpm < 0 || !double.IsFinite(b.Bpm) || !double.IsFinite(b.TimeMs))
        throw new InvalidDataException("bpmMap contains a negative or non-finite value");
```
plus `!double.IsFinite(n.T) || !double.IsFinite(n.D)` in the existing note loop (`!(… > 0)` is
deliberate — it also rejects `NaN`). Add `ChartModelTests` cases for bpm 0 / negative / NaN.

**Impact:** high · **Risk:** low

---

## 4. Duo autoplay throws its judgements away — no words, no bursts, no combo pop

**Where:** `client/src/Game/DuoSession.cs:182` and `:186`

```csharp
s.Engine.Press(n.Chart.Col, n.Chart.T);        // return value discarded
…
s.Engine.Release(n.Chart.Col, n.Chart.TailT);  // return value discarded
```

**Issue.** `DuoSession.Press`/`Release` (`:200-209`) both do `if (e.HasValue) Register(s, e.Value);`,
and `GameSession.AutoplayStep` (`GameSession.cs:212-213`) does the same. `DuoSession.AutoplayStep`
alone drops the `JudgeEvent?`. `Register` (`:211-220`) is what fills `s.LastEvent` / `s.LastEventAt`
(the judgement word), `s.Bursts` (the hit sparkles / discs), `s.ComboPopAt` (the combo punch) and
`s.Recorder`. Score and combo still move because `ScoreState.Apply` runs inside the engine — which
is precisely why this looked fine.

Pixel-confirmed in `reports/shots/duo_play.png`: TOM combo 6 / score 1200 / 100%, MIA combo 2 /
score 400 / 100% — and **not one judgement word or hit burst anywhere on screen**, at a moment when
8 notes have just been hit COOL.

Two costs. The player-facing one: switch a 2-player song to autoplay to demo it and the screen
looks dead. The worse one: `--shots-duo` runs with `_autoplay = true` (`Main.cs:508`), so the only
pixel-verification tour for the duo screen can never show the judgement/burst layer — those
elements are untestable by the existing workflow.

**Fix.** Make both calls mirror the solo path:
```csharp
JudgeEvent? e = s.Engine.Press(n.Chart.Col, n.Chart.T);
if (e.HasValue) s_owner.Register(s, e.Value);
```
`AutoplayStep` is `static`; either drop `static` (it is a private instance-scoped helper) or pass
the `DuoSession`. `Register` reads `_songTimeMs`, which `Update` sets before calling `AutoplayStep`,
so ordering is already correct.

**Impact:** med · **Risk:** low

---

## 5. Missing or corrupt Mia art is re-probed every single frame

**Where:** `client/src/Game/GameSession.cs:248-256` (`MiaTex`), `client/src/Game/DuoSession.cs:237-245`
(`Art`)

```csharp
if (cache is not null) return cache;
string path = …;
if (!File.Exists(path)) return null;          // never remembered
Image img = Image.LoadFromFile(path);
if (img is not null) cache = ImageTexture.CreateFromImage(img);
```

**Issue.** The cache is only ever populated on the success path. If `star.png` / `unicorn.png` is
missing, every frame does a fresh `File.Exists` syscall — `MiaTex` is called from `Draw`, so at the
in-song 1000 fps cap that is ~2000 stat calls a second, and the duo path calls `Art` once per side
per frame. Worse, if the PNG is present but corrupt, `Image.LoadFromFile` returns null and the game
performs a **full image decode attempt every frame, forever** — a permanent stutter on the
playfield, with Godot spewing a decode error per frame into the log.

This is the "missing Mia art" failure mode in the brief, and it degrades exactly the profile that
can least explain what went wrong.

**Fix.** Cache the failure. Change both helpers to a tri-state, e.g. a
`static readonly Dictionary<string, Texture2D?> _miaArt` (or a parallel `bool _triedStar`) so the
lookup is attempted at most once per process:
```csharp
if (_miaArt.TryGetValue(file, out Texture2D? t)) return t;   // includes the null "we tried" entry
… _miaArt[file] = tex;  return tex;
```

**Impact:** med · **Risk:** low

---

## 6. No shutdown teardown — ObjectDB leak reproduced, and native audio is held to process exit

**Where:** `client/src/Game/Main.cs:334-337` (the only `_Notification` handler)

```csharp
public override void _Notification(int what)
{
    if (what == NotificationWMCloseRequest) FlushSettings();
}
```

**Issue.** Reproduced on this machine:

```
$ … -- --autotest --verbose
Leaked instance: AudioStreamWAV:…            - Reference count: 1
Leaked instance: AudioStreamPlaybackWAV:…    - Reference count: 1
WARNING: 2 ObjectDB instances were leaked at exit
```

That pair is the test-chart stream: `StartTestSession` (`Main.cs:2002`) assigns
`_player.Stream = stream` and **nothing ever clears it or stops the player on the way out** — the
game quits straight from `_Process`/`_Ready` (`GetTree().Quit(…)` at `Main.cs:391`, `:395`, `:519`,
`:574`, `:653`, `ProfileInput` `:71`), and none of those paths run any teardown.

The warning itself is cosmetic, but the same missing teardown governs everything expensive:
`_keysoundBank` (an OJM decodes to hundreds of MB of PCM across `_streams`), `_previewBank`,
`_ojnCache` (4 × full `OjmSample` sets, `Main.cs:238`), `_coverCache` (48 × ~1.9 MB,
`Main.cs:1785`), `_profileUnicorn`, and the process-lifetime statics
`SkinAssets._default` / `SkinAssets._namedCache` (`SkinAssets.cs:121-122`),
`GameSession._miaStar/_miaUnicorn` (`GameSession.cs:246`), `DuoSession._star/_unicorn`
(`DuoSession.cs:235`). On a machine documented at a ~35.6 GB commit ceiling that is a real number,
not bookkeeping. Related: `ResultsInput` (`Main.cs:2578-2583`) nulls `_session` but **not `_duo`**,
so a finished duo run's two `JudgeEngine`s, both charts and an `OjnAudioContext` pointing at an
already-`QueueFree`d bank stay reachable for the rest of the menu session.

**Fix.** Add a single teardown and call it from `_Notification` for both
`NotificationWMCloseRequest` and `NotificationPredelete`:
```csharp
private void Teardown()
{
    FlushSettings();
    StopPreview();
    FreeKeysoundBank();
    _player.Stop();  _player.Stream = null;
    _session = null; _duo = null; _keysoundPlayable = null;
    _ojnCache.Clear(); _ojnCacheOrder.Clear();
    foreach (ImageTexture? t in _coverCache.Values) t?.Dispose();
    _coverCache.Clear(); _coverOrder.Clear();
    _profileUnicorn?.Dispose(); _profileUnicorn = null;
}
```
and add `_duo = null;` to `ResultsInput`'s Escape branch alongside the existing `_session = null;`.

**Impact:** med · **Risk:** low

---

## 7. The combo counter does not replicate O2Jam's "−1" display

**Where:** `client/src/Game/GameSession.cs:595` + `:605`, `client/src/Game/DuoSession.cs:356` + `:360`

**Issue.** `docs/o2jam-behaviour.md` §3.1 records the quirk (`Render.java:505`,
`ComboCounterEntity.java:84-91`): O2Jam's counter has display threshold 2 and shows **`combo − 1`** —
"number of consecutive hits *after* the first". §7's decision table lists it as
`Replicate (cosmetic fidelity)`.

The threshold is implemented (`if (Score.Combo > 1)`) but the value is not:
`_comboText = $"{_comboKey}"` where `_comboKey = Score.Combo`. Every combo number in the game reads
one higher than the original client. Confirmed in `reports/shots/duo_play.png`: score 1200 = 6 COOLs
× 200, and the counter shows `6` where O2Jam would show `5`.

Only the *display* is wrong — `Score.Combo`, `MaxCombo`, the 92 tests and every saved
`RunSummary` are correct and must not change.

**Fix.** One-line change in each renderer: `$"{_comboKey - 1}"` in `GameSession` (keep
`_comboKey = Score.Combo` so the cache key logic is untouched) and `$"{s.Score.Combo - 1}"` in
`DuoSession.cs:360`. Leave the `> 1` threshold as is. Nothing else reads these strings.

**Impact:** med · **Risk:** low

---

## 8. A corrupt settings file silently strips Mia's first-run defaults

**Where:** `client/src/Game/Settings.cs:218-236`

```csharp
existed = File.Exists(p);
if (existed) s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(p)) ?? new Settings();
…
catch (Exception e) {
    GD.PushWarning(…);
    try { File.Move(PathOnDisk, PathOnDisk + ".bad", overwrite: true); } catch { }
}
…
if (!existed && (IsMia || ActiveProfile == "duo")) s.ApplyMiaDefaults();
```

**Issue.** The quarantine step is right, but `existed` is never reset. After a corrupt
`o2tom_settings_mia.json` is moved aside, the profile *is* a first run — the file is gone — yet
`existed` is still `true`, so `ApplyMiaDefaults()` (`Settings.cs:251`: practice gauge, HiSpeed 2.0,
Unicorn Sparkle combo style at 1.3× / 0.9 opacity) is skipped. A six-year-old whose settings file
got truncated by a crash or a full disk reboots into Survival gauge and the default combo theme
with no indication anything happened, and it sticks, because the next `Save()` writes those
defaults back as if she had chosen them.

**Fix.** Set `existed = false;` inside the catch after a successful `File.Move` (and also when the
move fails but the parse did — the in-memory `s` is defaults either way):
```csharp
catch (Exception e)
{
    GD.PushWarning($"settings load failed, using defaults: {e.Message}");
    try { File.Move(PathOnDisk, PathOnDisk + ".bad", overwrite: true); } catch { }
    existed = false;   // the file is gone → treat as a first run so profile defaults apply
}
```

**Impact:** med · **Risk:** low

---

## 9. Test gaps: variable BPM, the settings path, and duo autoplay

**Where:** `tests/JudgeEngineTests.cs`, `tests/JudgementTests.cs`, `tests/DuoChartTests.cs`,
`client/src/Game/Settings.cs`

Three documented behaviours have no test, and each one already has (or nearly has) a live defect
sitting behind it.

**(a) Judgement across a mid-song BPM change / STOP.** `docs/o2jam-behaviour.md` §1.2's headline
claim is *"the window tightness follows the BPM at the note, automatically, including mid-song
changes"*. `BeatJudgeTests.WindowsScaleWithBpm` proves it with **two separate constant-BPM maps**;
`BeatMapTests` proves `GetBeat` alone. No test ever runs `JudgeEngine` over a map with a change or
a BPM-0 STOP in it — which is why findings 2 and 3 (both degenerate-tempo bugs) went unnoticed.
*Fix:* add `JudgeEngineTests` cases on `MakeChart` with `BpmMap = [(0,120),(10000,240)]`, asserting
a 60 ms-early press on a note before 10 000 ms is COOL and on one after it is GOOD; plus a chart
with an interior STOP asserting the note still eventually MISSes via `Sweep`.

**(b) `Settings` is structurally untestable.** `Settings.Load/Save/MigrateLegacy/LoadShared/
SeedShared/ApplyMiaDefaults` (~200 lines of migration, quarantine, preset normalisation and
cross-profile merge logic) lives in the Godot assembly and calls `ProjectSettings.GlobalizePath` /
`GD.PushWarning`, so the xunit project cannot reach a single line of it. That is the same
"settings-save path had no test" hole that shipped a crash yesterday, and findings 8 and 10 both
live in it. *Fix:* move the pure logic to `Core/PlayerSettings.cs` taking an
`interface ISettingsStore { bool Exists(string); string Read(string); void Write(string,string); void Move(string,string); }`,
leave a thin Godot adapter in `Settings.cs`, and test round-trip, legacy migration, corrupt-file
quarantine + `existed=false`, preset padding/trimming to 3, and the shared-offset merge with an
in-memory store.

**(c) Duo autoplay.** `DuoSelfTest` (`Main.cs:438`) drives `duo.Press`/`duo.Release` directly — the
exact two methods that *do* call `Register`. `AutoplayStep` is never executed by any test, which is
why finding 4 shipped. *Fix:* extend `--autotest-duo` with a second pass constructing
`new DuoSession(chart, …) { Autoplay = true }`, stepping `Update` across the song, and asserting
`Standings[i].score.MaxCombo == expected` **and** that the recorders are non-empty.

**Impact:** med · **Risk:** low

---

## 10. The shared tap-calibration figure is wiped on every ordinary save

**Where:** `client/src/Game/Settings.cs:288-297`

```csharp
var shared = new SharedState
{
    SongDirs = SongDirs,
    AudioOffsetMs = offsetChanged ? AudioOffsetMs : _sharedOffsetAtLoad,
    TapJitterMs = offsetChanged && LastTapJitterMs >= 0 ? LastTapJitterMs : null,
};
```

**Issue.** `AudioOffsetMs` is carefully preserved when this profile did not change it, but
`TapJitterMs` is set to `null` in that case, and `SaveShared` serialises with
`DefaultIgnoreCondition.WhenWritingNull` (`Settings.cs:209`) — so the key is **dropped from
`user://o2tom_library.json`**. Any ordinary save (toggling a favourite, `B`, `G`, a studio tweak)
therefore deletes the machine's stored tap-jitter. On the next `Load` for another profile,
`LoadShared` sees a non-null `AudioOffsetMs` so it does not re-seed (`Settings.cs:164`), and
`shared.TapJitterMs is double jitter` fails (`:244`), leaving `LastTapJitterMs = -1`. The offset
survives; the quality figure that tells you whether to trust it silently does not.

**Fix.** Mirror the offset's treatment — remember the loaded value and carry it forward:
```csharp
private static double? _sharedJitterAtLoad;          // set beside _sharedOffsetAtLoad in Load()
…
TapJitterMs = offsetChanged && LastTapJitterMs >= 0 ? LastTapJitterMs : _sharedJitterAtLoad,
```

**Impact:** low · **Risk:** low

---

## Checked and found correct (no action)

- `ScoreState` (`ScoreState.cs:61-135`) matches §3–§4 exactly: jam is a 50-point bar (+2/+1),
  BAD/MISS zero both bar and chain, pills at 15 consecutive COOLs with `-= 15` overflow carry and a
  cap of 5, pill-converted BAD scores 100 / keeps combo / counts as GOOD, COOL scores
  `200 + jamCount×10` read **before** the rollover, MISS `-10` clamped at 0, life
  `12000×{2,3,4}` with `+96/+48/0/-240/-1440` and Practice bypassing the gauge. Operation order
  matches the source ordering the doc specifies.
- `BeatJudge` / `MsJudge` (`Judgement.cs`): `/0.664` kept verbatim, 0.2/0.5/0.8, signed `Accept`
  with no lower bound, `Missed` strictly `< -0.8`. No PERFECT tier anywhere.
- `JudgeEngine` LN semantics (`JudgeEngine.cs:86-169`): head and tail each fully judged, skipped LN
  is exactly one MISS (`Sweep` sets `Done` on head miss), early release judged by how early rather
  than auto-MISS, hold-past-tail miss via the sweep, one press consumes at most the earliest
  un-judged note. `--smoke` corroborates: `mixed.o2t.json` gives 293 COOL on a perfect play and 288
  MISS on a full miss — the 5-note gap is exactly the LN tails that are never reached.
- Async OJN loading (`Main.cs:1028-1046`, `:1154-1162`, `:2049-2112`): faults are always observed
  (`IsFaulted` checked on the preview, abandoned and main tasks), an Esc'd load is parked and later
  adopted or banked rather than dropped, an in-flight preview parse of the same key is adopted
  instead of racing a second decrypt, and all Godot object creation stays on the main thread in
  `FinishOjnLoad`. This is solid.
- Song-directory scanning (`Main.cs:745-768`): the manual stack walk with per-directory
  `try/catch` correctly avoids the lazy-enumerator truncation it documents.
- Font failure handling (`UiTokens.cs:80-109`): missing TTFs fall back to `ThemeDB.FallbackFont`
  with a warning; `tokens.json` failure falls back to built-in colours.

### Minor, not worth a finding slot

- `DuoSession.DrawField` (`DuoSession.cs:293`) walks every note of both sides each frame and calls
  `s.Bursts.RemoveAll(closure)` (`:331`) — `GameSession` already solved both with `_drawStart`
  (`GameSession.cs:355`) and a front-trim loop (`:390-392`). Pure perf/GC, no wrong output.
- `OjnConverter` (`OjnConverter.cs:128`) sorts `chart.Notes` but never `chart.Timing.BpmMap`; an
  OJN with out-of-order intra-measure events throws from `BuildBeatMap` instead of loading. It is
  caught and reported, so it degrades gracefully.
- `PlayingInput` (`Main.cs:2357`) routes keys into `_duo.Press` without the
  `_session.Autoplay` guard the solo path uses (`:2363`), so pressing keys during a duo autoplay
  demo double-judges. Cosmetic in a demo mode.
