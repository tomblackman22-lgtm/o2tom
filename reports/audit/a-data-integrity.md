# Audit A — data integrity (persisted files)

Reviewer: `data-integrity`. Date: 2026-08-04.
Scope: everything o2Tom writes to `C:/Users/you/AppData/Roaming/Godot/app_userdata/o2Tom/`
— 3 settings files, the machine-wide library file, solo history, duo race history, replays —
plus the Python tooling that reads them.

## Method

The owner's real files were **read and parsed**, not assumed. A throwaway console project
(scratchpad) compiled `client/src/Core/**` verbatim and a Godot-free mirror of `Settings.cs`,
then ran the actual production loaders over the actual on-disk bytes. Every claim below marked
**PROVEN** is a printed result from that run, reproduced inline.

### The owner's files, as the current build sees them

| file | verdict |
|---|---|
| `history.jsonl` (4 runs, schema 1) | **readable**; all four normalise to `keys=7`, chart keys become `…\|HX\|7K`, accuracies 79.4 / 93.2 / 98.7 / 91.2 % |
| `history_duo.jsonl` (2 races, schema 1) | **readable as races**; `HandicapKnown=false`, legacy `p2Level:2` correctly suppressed. **Also readable — wrongly — as solo runs** (finding 1) |
| `o2tom_settings.json` | **readable**; `menuSkin=ez2red`, 3 presets, legacy `comboScale=0.8999…` still present but inert |
| `o2tom_settings_duo.json` | **readable**; `keyCount=6`; carries a stale `audioOffsetMs=69.13` (finding 4) |
| `o2tom_settings_mia.json` | **readable**; `keyCount=3`, `songDirs=[]`, no `judgeScale` key → defaults to 1.0 correctly |
| `o2tom_library.json` | **readable**; `audioOffsetMs=33.3`, `tapJitterMs` absent, 1 song dir |
| `replays/*.json` (6 files) | **readable**; every `replayFile` reference in `history.jsonl` resolves |

Nothing on disk today is unreadable. The defects below are about what happens next.

---

## 1. `history_duo.jsonl` is two different schemas sharing one filename — HIGH

`Main.cs:547` builds the per-profile solo history path as
`history_{ActiveProfile}.jsonl`, and the 2-player profile's id is literally `"duo"`. So for the
duo profile `HistoryPath` resolves to `user://history_duo.jsonl` — the exact file
`Main.Duo.cs:266` appends **races** to.

Every solo-history consumer runs against that file whenever the duo profile is signed in:
`LoadBests` (`Main.Menu.cs:335`, called by `BuildMenu`), `OpenStats` (`Main.Results.cs:403`,
bound to an ungated `T` at `Main.Menu.cs:867`), the kid star total (`Main.Results.cs:381`), and
`PreviousBest` (`Main.cs:1152`).

PROVEN — the owner's two races, loaded by `PlayHistory.LoadAll`:

```
PHANTOM RUN: chartKey='%5|EX|7K'                keys=7 totalJudged=0 acc=0.0% score=0 grade=D
PHANTOM RUN: chartKey='%E - XT [O2 HDMIX]|HX|7K' keys=7 totalJudged=0 acc=0.0% score=0 grade=D
```

`System.Text.Json` ignores the unmapped race members and keeps `title`/`difficulty`/`playedAt`,
so each race becomes a zero-note, zero-score, grade-D "run". Today that means: sign in as
2-player, and the song list marks both raced songs as played with a 0 % best, and `T` reports
"2 runs · σ 0.0 ms · D×2". It gets worse with every race.

The reverse direction is currently blocked only by luck: `SaveRunArtifacts` returns early when
`_session is null`, and `BeginSession` always takes the duo branch under this profile. One future
solo screen reachable from the duo profile writes `RunSummary` lines into the race log.

**Fix.** Rename the race log to a name `HistoryPath` can never mint, and migrate once at startup:

```csharp
// Main.Duo.cs
private static string DuoHistoryPath => ProjectSettings.GlobalizePath("user://races_duo.jsonl");

/// One-time move: history_duo.jsonl only ever held races (duo never records a solo run),
/// but it collides with the duo PROFILE's solo history path, which reads races as 0% runs.
private static void MigrateDuoHistory()
{
    string legacy = ProjectSettings.GlobalizePath("user://history_duo.jsonl");
    if (File.Exists(legacy) && !File.Exists(DuoHistoryPath))
        try { File.Move(legacy, DuoHistoryPath); }
        catch (Exception e) { GD.PushWarning($"duo history migrate: {e.Message}"); }
}
```

Call it once from `_Ready`, before the first `LoadDuoRaces()`/`DuoRecordLine()`. After the move
the duo profile's `HistoryPath` points at a file that does not exist → an empty solo history,
which is the truth.

Belt and braces: give both records a discriminator (`"kind":"run"` / `"kind":"race"`) and have
each loader skip lines whose `kind` is present and wrong. Old lines have no `kind` and stay
readable.

**Tests that would have caught it** (Core, once finding 11 is done):
`History_IgnoresDuoRaceLines` — feed `LoadAll` a real race line, expect zero runs;
`DuoHistory_IgnoresSoloRunLines` — the mirror; and a plain
`Assert.NotEqual(HistoryPathFor("duo"), DuoHistoryPath)` guard test.

---

## 2. The duo race log has no torn-write guard — HIGH

`PlayHistory.Append` (`PlayLog.cs:191`) deliberately terminates a partial final line before
appending, so a crash mid-write costs at most the torn run. The duo writer added later
(`Main.Duo.cs:323`) is a bare `File.AppendAllText` with no such guard, so the next race's JSON is
concatenated onto the stump and **both** lines become unparseable.

PROVEN:

```
3 races written, 1 torn -> readable=1 unreadable=1     (duo path)
solo equivalent via PlayHistory.Append -> readable=2   (guard works)
```

Two races lost instead of one, and the second was written perfectly — it was destroyed by the
first one's stump. The head-to-head tally on the profile card is the thing Mia checks; it silently
gets shorter.

**Fix.** Move both halves into Core next to `PlayHistory`, reusing the same guard:

```csharp
// Core/PlayLog.cs
public static class DuoHistory
{
    public static void Append(string path, DuoRunSummary race)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string payload = JsonSerializer.Serialize(race) + "\n";
        if (PlayHistory.LastByteIsNotNewline(path)) payload = "\n" + payload;   // make internal
        File.AppendAllText(path, payload);
    }

    public static List<DuoRunSummary> LoadAll(string path) { /* same shape as PlayHistory.LoadAll */ }
}
```

`Main.Duo.cs:311-327` then calls `DuoHistory.Append(DuoHistoryPath, race)` and `LoadDuoRaces`
becomes `DuoHistory.LoadAll(DuoHistoryPath)`.

**Test:** `DuoHistory_RecoversFromTornFinalLine` — append a race, append a stump with no newline,
append a race, assert `LoadAll` returns 2 and the last one is the newest race. (This is
`PlayLogTests.History_RecoversFromTornFinalLine` copy-pasted; its absence on the duo side is
exactly why the guard was never added.)

---

## 3. Arrowing over a profile card on the picker cancels that profile's first-run setup — HIGH

`Main.Options.cs:69-70`: on the "WHO'S PLAYING?" screen, ↑/↓ changes the highlighted profile's key
count via `SetKeysForProfile`. When that profile has no settings file yet,
`Main.cs:1457` creates one from `new Settings()` and writes it.

`Settings.Load` (`Settings.cs:280`) applies the kid/duo first-run defaults **only when the file did
not exist**:

```csharp
if (!existed && (IsMia || ActiveProfile == "duo")) s.ApplyMiaDefaults();
```

So one tap of ↑ over Mia's card before she has ever played permanently costs her:
`gaugeMode` practice → **survival** (she can now fail a song), Unicorn Sparkle combo style →
style 0, combo scale 1.3 → 1.0, opacity 0.9 → 0.4. Nothing ever restores them; there is no
"reset this profile" anywhere. The legend on that screen advertises "↑↓ keys", so this is a
first-session action, not a corner case.

Both profile files exist on Tom's machine today, so the damage window has closed **for now** — it
reopens the moment a file is quarantined (finding 6), hand-deleted, or the game runs on a second
machine.

**Fix.** Make the defaults a property of *creating* a profile, not of loading a missing one:

```csharp
// Settings.cs — make the first-run shape reusable and public to the Game layer
public static Settings CreateFor(string profileId)
{
    var s = new Settings();
    if (profileId is "mia" or "duo") s.ApplyMiaDefaults();
    return s;
}
```

then in `Main.cs:1455-1457`:

```csharp
Settings s = File.Exists(path)
    ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? Settings.CreateFor(id)
    : Settings.CreateFor(id);
```

**Test** (after finding 11): `NewProfileFile_ForMia_CarriesKidDefaults` — `Settings.CreateFor("mia")`
has `GaugeMode == "practice"` and a Unicorn combo style; and
`ProfileCreatedByKeyNudge_StillGetsKidDefaults` — write a file the `SetKeysForProfile` way, load it
as "mia", assert the same.

---

## 4. An unreadable `o2tom_library.json` leaves Mia with zero songs and the duo profile 36 ms out — HIGH

`Settings.LoadShared` (`Settings.cs:175-195`) wraps the read, the seed and the repair in one
`try`. If the deserialize throws, the `catch` at line 193 logs a warning and returns the
placeholder `SharedState` — the seed at line 184 is never reached, and nothing is quarantined or
rewritten. Two consequences, both permanent until somebody happens to change a setting:

**Songs.** `s.SongDirs = shared.SongDirs` falls back to the profile's own list.
Mia's file has `"songDirs": []` (verified on disk) — her song list is **empty**. She opens the
game and there is nothing to play. Tom is unaffected, so it looks like her profile is broken.

**Calibration.** `s.AudioOffsetMs` falls back to the per-profile copy. PROVEN:

```
o2tom_settings.json     : own 33.30 ms   shared 33.30 ms   drift  +0.00 ms
o2tom_settings_duo.json : own 69.13 ms   shared 33.30 ms   drift +35.83 ms   <-- on disk right now
o2tom_settings_mia.json : own 33.30 ms   shared 33.30 ms   drift  +0.00 ms
```

35.8 ms is larger than the COOL window. Every note in 2-player mode would land late by more than
a judgement tier, and the only visible clue is "set by Tom" on a row nobody can edit.

**Fix (two lines each).** Treat a corrupt shared file exactly like a missing one, and stop the
stale per-profile copies from being a landmine:

```csharp
// Settings.cs LoadShared — replace the single swallowing catch
try { shared = JsonSerializer.Deserialize<SharedState>(File.ReadAllText(SharedPath)) ?? shared; }
catch (Exception e)
{
    GD.PushWarning($"shared settings unreadable, re-seeding: {e.Message}");
    try { File.Move(SharedPath, SharedPath + ".bad", overwrite: true); } catch { }
    existed = false;                       // fall into the seed path below
}
```

and in `Settings.Load`, after the shared value is resolved, write it back so the fallback can
never diverge again:

```csharp
if (shared.AudioOffsetMs is double off) { s.AudioOffsetMs = off; ... }
else if (_sharedOffsetAtLoad is null) { /* leave the profile value; it IS the source */ }
```

— i.e. the profile file only ever holds the value the shared file just handed it. Also move
`SaveShared`'s empty-song-list guard so a *failed* read of the on-disk file (line 243's silent
`catch`) blocks the write rather than allowing an empty list through.

**Tests:** `SharedLibrary_CorruptFile_ReSeedsFromProfiles` (write garbage, assert song dirs come
back and a `.bad` exists); `SharedLibrary_EmptyListNeverOverwritesAPopulatedOne`, including the
case where the on-disk file is unparseable.

---

## 5. A run vanishes from history when the replay file cannot be written — MED

`Main.cs:1361` sets `_runSaved = true`, then a single `try` does replay-then-history:

```csharp
File.WriteAllText(_replayPath, replay.ToJson());   // 1376
PlayHistory.Append(HistoryPath, summary);          // 1377
```

Any failure on 1376 — disk full, a virus scanner or backup agent holding the file, a path length
blowout on a long EUC-KR title, a `Sanitize`d title that is still not a legal filename — skips
1377 entirely, so the score, accuracy and personal best are never recorded. `_runSaved` is
already `true`, so it cannot be retried; the only trace is a `GD.PushWarning`. The player sees a
normal results screen and then finds the run missing from stats.

PROVEN (forcing the write to fail): `replay write THROWS DirectoryNotFoundException -> SaveRunArtifacts
aborts BEFORE PlayHistory.Append -> the run is never recorded`.

The trigger is unlikely with today's difficulty names (`EX`/`NX`/`HX`/`BMS`/`C12`/`TR` are all
filename-safe), so this is a robustness defect rather than a live one — but the cost is total and
the fix is four lines.

**Fix.** Sanitise the difficulty too, and never let the optional artefact take the mandatory one
down with it:

```csharp
string fileName = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Sanitize(title)}-{Sanitize(difficulty)}.json";
if (fileName.Length > 120) fileName = fileName[..116] + ".json";
RunSummary summary = RunSummary.Build(..., fileName, _runKeys);
try { File.WriteAllText(Path.Combine(dir, fileName), replay.ToJson()); _replayPath = Path.Combine(dir, fileName); }
catch (Exception e) { GD.PushWarning($"replay save failed: {e.Message}"); _replayPath = ""; summary.ReplayFile = ""; }
try { PlayHistory.Append(HistoryPath, summary); }   // the score is recorded either way
catch (Exception e) { GD.PushWarning($"history append failed: {e.Message}"); }
```

**Test:** `SaveRun_AppendsHistoryEvenWhenTheReplayCannotBeWritten` — needs the artefact writer
extracted to Core (`RunArtifacts.Save(historyPath, replayDir, summary, records)`), then point
`replayDir` at a read-only path and assert `LoadAll` still returns the run with `ReplayFile == ""`.

---

## 6. One bad field quarantines the whole settings file, silently — MED

`Settings.Load` (`Settings.cs:264-275`) deserializes the file as a unit. Any type mismatch —
a hand edit, a half-written file that happens to be valid JSON, a future build changing a field's
type — throws, and the handler renames the file to `.bad` and returns factory defaults.

PROVEN: `{"audioOffsetMs":33.3,"hiSpeed":"fast"}` → *"The JSON value could not be converted to
System.Double"* → whole file rejected.

For Tom that is his 3 favourites, `hiSpeed 4.00`, the `ez2red` menu theme, the tuned game theme
(`comboStyle 86`, `hudScale 1.4`, `judgeY 190`) and his lane width — gone, replaced by defaults,
announced only by a `GD.PushWarning` that never reaches the screen. The `.bad` file is a real
mercy, but nobody is told it exists.

**Fix.**
1. Write a `.bak` alongside every successful `Save()` (`File.Copy(path, path + ".bak", true)`
   immediately before the `File.Move`), and on a load failure try `.bak` before falling back to
   defaults.
2. Make it visible: have `Load` set a static `Settings.LastLoadError`, and have `_Ready` call
   `Flash("SETTINGS RESET — previous file kept as o2tom_settings.json.bad")` when it is set.

**Tests:** `Load_CorruptFile_RecoversFromBackup`; `Load_CorruptFileWithNoBackup_QuarantinesAndReportsIt`
(assert the `.bad` exists *and* the error is surfaced, not just logged).

---

## 7. The legacy theme migration drops the background pack — MED

`Settings.MigrateLegacy` (`Settings.cs:318-322`) rebuilds the mix field by field and omits
`Background`, which `ThemeMix` has had all along:

```csharp
profile.Mix = new ThemeMix
{
    Notes = ..., Sidebar = ..., Effects = ..., Judgement = ..., Combo = ..., Hud = ...,
};                                                              // Background never copied
```

PROVEN: `background='unicorn'` in, `background=''` out. `Save()` then clears `LegacySkin`, so the
old value is erased from the file on the very next write — one-way, unrecoverable.

**Fix.** `profile.Mix = LegacyMix.Clone();` — `ThemeMix.Clone()` already exists and copies all
seven, and cloning (rather than sharing) keeps the menu and game profiles independent, which the
current code also gets right only by accident (it builds a fresh instance per profile).

**Test:** `MigrateLegacy_CarriesEveryComponentOfTheOldMix` — build a legacy `ThemeMix` with all
seven components set to distinct values, migrate, assert all seven survive on both profiles. A
test that asserts field-by-field would have failed the day `Background` was added to `ThemeMix`.

---

## 8. A settings file from a newer build loses preset slots, and the loss is committed — MED

`Settings.cs:277-279` normalises the preset list by padding **and truncating**:

```csharp
if (s.Presets.Count > 3) s.Presets.RemoveRange(3, s.Presets.Count - 3);
```

PROVEN: a file with 5 presets loads 5, is cut to 3, and the next `Save()` writes 3 — slots 4 and 5
are destroyed by a *downgrade*, which is precisely the "file from a future version" case. The same
shape applies to any future field this build maps but narrows.

**Fix.** Pad, never truncate; clamp at the point of *use* instead:

```csharp
s.Presets ??= new List<ThemeProfile?>();
while (s.Presets.Count < PresetSlots) s.Presets.Add(null);   // no RemoveRange
```

and have the Theme Studio iterate `Math.Min(PresetSlots, Presets.Count)`. Extra slots then ride
through this build untouched.

**Test:** `Load_FutureFileWithExtraPresets_KeepsThemThroughASaveCycle`.

---

## 9. A nameless race line counts as a win for both players — MED

`Main.Duo.cs:304-305` and `442-443` tally by name equality:

```csharp
int p1 = races.Count(r => r.Winner == r.P1Name);
int p2 = races.Count(r => r.Winner == r.P2Name);
```

A draw is stored as `Winner == ""`. That is safe only because `P1Name`/`P2Name` are always
non-empty in practice. Any line where they are not — a hand edit, a zeroed record, or the
cross-read in finding 1 — satisfies **both** predicates.

PROVEN, feeding one solo run line through the duo tally: `p1Wins=1  p2Wins=1` from a single line.

**Fix.** Put the rule in Core where it can be tested, and require a real name:

```csharp
// DuoRunSummary
public bool WonBy(string name) => Winner.Length > 0 && Winner == name;
```

then `races.Count(r => r.WonBy(r.P1Name))` in both places.

**Test:** `DuoTally_ADrawIsNotAWinForEitherSide` and
`DuoTally_ARecordWithNoNamesCountsForNobody`.

---

## 10. `analyze_history.py` splits every chart in two and names the wrong keys — MED

Two problems, both created by today's schema change:

- **Line 155** groups by the raw stored `chartKey`. Schema-1 lines carry `"Gargoyle|HX"`, schema-2
  lines carry `"Gargoyle|HX|7K"` — the same chart appears as two sections in
  `reports/analysis-latest.md`, and the progress-over-time view (the whole point of the report) is
  broken exactly across the boundary of today's change. The C# side already solves this in
  `PlayHistory.LoadAll` by recomposing the key; Python does not.
- **Lines 169-172** pool replay records from every run into a fixed 7-key `KEY_NAMES` table. A
  3-key run's column 0 is Mia's numpad `4`, but it is reported as `S`, and `worst_columns` then
  feeds those pooled ranks into `drill_columns`/`drill_ln`, so the generated training packs drill
  the wrong fingers.

**Fix.**

```python
def chart_key(run: dict) -> str:
    key = run.get("chartKey", "?")
    keys = run.get("keys") or 7          # schema 1 predates widths; it was all 7-key
    return key if key.endswith("K") and key.rsplit("|", 1)[-1][:-1].isdigit() else f"{key}|{keys}K"
```

and add `--keys N` (default 7), filtering `runs` to `run.get("keys", 7) == N` before
`load_records`, with `KEY_NAMES` selected per width to match `KeyLayout.LabelsFor` in Core.

**Test:** the charter tooling has none at all. A single `charter/tests/test_analyze_history.py`
with a two-line fixture (one schema-1, one schema-2 of the same song) asserting `len(by_chart) == 1`
would have caught the first half; a 3-key fixture asserting the report says `J K L` catches the second.

---

## 11. Nothing in the test suite can reach any of this — MED (structural)

`tests/o2Tom.Core.Tests.csproj:14` compiles `client/src/Core/**` only, by design. But the
persistence logic that changed today lives in the Godot layer:

- `Settings.cs` — every migration path (legacy theme, preset normalisation, `.bad` quarantine,
  Mia first-run defaults, shared-library seeding and merging). **Zero tests.**
- `Main.Duo.cs` — the duo append and load. **Zero tests.**
- `Main.cs` — `HistoryPath`, `SetKeysForProfile`, `SaveRunArtifacts` ordering. **Zero tests.**

That is findings 1-9 in one sentence: the 118 green tests cover `RunSummary`/`DuoRunSummary`
shapes beautifully and cover *the files* not at all. `Main.Harness.cs` self-tests exercise input
and duo chart building, but never a load/save round trip.

**Fix.** Move the Godot-free half of persistence into Core, where `ProjectSettings.GlobalizePath`
and `GD.PushWarning` are the only obstacles — both are trivially injectable:

- `Core/SettingsModel.cs` — the POCOs (`Settings`, `ThemeProfile`, `ThemeMix`, `SharedState`),
  plus pure statics `MigrateLegacy`, `NormalisePresets`, `MergeShared`, `CreateFor(profileId)`.
- `Core/SettingsStore.cs` — `Load(path, sharedPath)` / `Save(...)` taking explicit paths and an
  `Action<string> warn` callback.
- `Core/DuoHistory.cs` — as in finding 2.
- `Game/Settings.cs` shrinks to path resolution + `GD.PushWarning` wiring.

Then every fix above gets a test in the existing project with no new infrastructure. Suggested
first file `tests/SettingsTests.cs`, ~10 tests, all of which are named in findings 3-8.

---

## 12. History lines are trusted verbatim when opening files — LOW

`Main.Results.cs:408`: `Path.Combine(dir, run.ReplayFile)`. `.NET`'s `Path.Combine` discards
`dir` entirely when the second argument is rooted, and does not reject `..`. A hand-edited
`history.jsonl` line — which the brief explicitly asks about — makes the stats screen read an
arbitrary file off the disk and hand it to `ReplayFileModel.FromJson`.

Not a security concern on a two-person machine, but it is a correctness bug: the field is a
*filename*, and nothing enforces that.

**Fix.** `string path = Path.Combine(dir, Path.GetFileName(run.ReplayFile));` and skip when the
result is empty. Mirror it in `charter/analyze_history.py:89`.

**Test:** `Stats_IgnoresAReplayPathThatEscapesTheReplayFolder`.

---

## Smaller notes (no finding raised)

- `StatsAggregator.cs:124` orders charts with `OrderByDescending(c => c.LastPlayed)` — a **string**
  sort over ISO-8601 stamps that carry a UTC offset. PROVEN: `2026-10-25T01:30+01:00` (00:30 UTC)
  sorts above `2026-10-25T01:15+00:00` (01:15 UTC), which is genuinely later. One hour a year, on
  the UK clock change. `DateTimeOffset.TryParse` and sort on that.
- `Settings.Save` clears `LegacySkin` and `LegacyMix` but never `LegacyComboScale` /
  `LegacyComboOpacity`, so Tom's file still writes `"comboScale": 0.8999999999999992` on every
  save. Inert (the migration gate needs `LegacySkin` non-empty) but it is dead weight that will
  confuse the next reader.
- `o2tom_settings_duo.json` still carries `duoPlayer2Level` and `duoPlayer1SevenKey`, correctly
  ignored as unmapped. Nothing removes them; unmapped keys accumulate forever. Harmless.
- `o2tom_library.json` has no `tapJitterMs` and never will: `Save` only writes it when the offset
  itself changed *and* Tom is the active profile. Invisible today because non-Tom profiles show
  "set by Tom" on that row (`Main.Options.cs:525`).
- Screenshot tours and self-tests all set `_autoplay = true` before `Activate`, and both
  `SaveRunArtifacts` and `SaveDuoRun` skip autoplay runs — **verified**, the harness does not
  pollute the family's history.
- `Settings.Load` can write to disk (`LoadShared` → `SaveShared`) even while `_tourActive` blocks
  `SaveSettings()`. It cannot fire on the current files (the shared offset is set), but the tour
  guard is not as complete as it reads.

---

## Suggested order

1, 3, 4 first — those are the ones Tom and Mia would actually feel. 2 and 11 next (11 makes the
rest cheap to land). 5-10 and 12 are one sitting after that.
