# Round 4 audit — CORRECTNESS and TEST GAPS

Reviewer lane: correctness. Scope: fidelity engine spot-check against `docs/o2jam-behaviour.md`,
then logic defects in the last few days' features (shared machine calibration, per-side duo charts,
the CUSTOM difficulty tab, window fitting, settings migration for the new fields).

Nothing proposed here touches the LOCKED list (O2Jam judgement semantics, hardcoded base UI, theme =
combo number + judgement words only, classic note colours, one-colour holds, gauge right of the solo
field, FPS 1000/240) or undoes the RECENT WORK (key layouts 3–7, per-side duo keys/levels, scroll
rate scaling with field height, hit structure, clickable header, denylist kid-proofing, full combo
count).

---

## Part 1 — fidelity spot-check (PASS)

I diffed the Core engine line-by-line against `_reference/open2jam/.../Render.java` and
`docs/o2jam-behaviour.md`. **Everything I checked is faithful.** Recording it so a later round does
not re-litigate it:

| Documented behaviour | Code | Verdict |
|---|---|---|
| §1.2 beat windows `abs(beatDelta)/0.664` vs 0.2/0.5/0.8 | `Judgement.cs:43-57` | exact |
| §1.3 ms windows 41/125/173 | `Judgement.cs:70-83` | exact |
| §1.4 `accept` signed (early-only) gate, no lower bound | `Judgement.cs:46,72` + `JudgeEngine.cs:92` | exact |
| §1.4 one press consumes at most one note, earliest first | `JudgeEngine.NextNote` cursor | exact |
| §2 no PERFECT tier | `JudgementTier` has 4 members | exact |
| §3.1 combo on COOL/GOOD, breaks on BAD/MISS, pill-BAD keeps it | `ScoreState.cs:124-132` (uses the EFFECTIVE tier) | exact |
| §3.1 **full combo count shown** (owner ruling, not open2jam's −1) | solo + duo both read `Score.Combo` | correct per ruling |
| §3.2 jam = 50-point bar, +2/+1, reset on unpilled BAD/MISS | `ScoreState.cs:68,75,99` | exact |
| §3.3 pills: 15 consecutive COOLs, max 5, `-= 15` overflow carry | `ScoreState.cs:115-119` | exact, **including** the source quirk that `ConsecutiveCools` keeps accruing while 5 pills are held (verified against `Render.java:1195-1201`) |
| §3.4 life 12000×{2,3,4}, +96/+48, 0, −240, −1440, clamped | `ScoreState.cs:52,70,92,102,143` | exact |
| §4 score 200+10×jam / 100 / 100 / 4 / −10 clamped at 0 | `ScoreState.cs:71,77,86,93,103` | exact |
| §5 LN head+tail each fully judged; skipped LN = ONE miss; early release judged by how early | `JudgeEngine.cs:97-108, 116-127, 141-163` | exact |

No fidelity defects found. The defects below are all in the Godot layer added over the last few days.

---

## FINDING 1 — [HIGH] Playing solo on 3–6 keys silences every note keysound

**Where:** `client/src/Game/Main.cs:523` (`BeginSession`), `client/src/Core/DuoChart.cs:37-81`,
`client/src/Game/GameSession.cs:172-176`.

`BeginSession` folds the chart for the player's width:

```csharp
Chart solo = DuoChart.ToLanes(chart, _settings.Keys);
_session = new GameSession(solo, _settings, _autoplay, rank, audio, _gameSkin);
```

`DuoChart.ToLanes` builds **new `ChartNote` instances** (`DuoChart.Copy`, line 37). But the audio
context it is handed is the untouched one, and `OjnAudioContext.NoteSounds` is a
`Dictionary<ChartNote, KeysoundRef>` created with `ReferenceEqualityComparer.Instance`
(`OjnConverter.cs:44`, `ChartRemixer.cs:40`, `Main.cs:3217`). `ChartNote` is a `sealed class`
(`ChartModel.cs:103`), so every lookup in

```csharp
if (_ojnAudio is not null && _ojnAudio.NoteSounds.TryGetValue(note, out KeysoundRef sound))
```

misses. **Not one note keysound plays.** Only the OJN/BMS BGM channel is audible — in O2Jam that is
the backing, not the melody. `ToLanes` returns `source` unchanged at 7 lanes, which is exactly why
this was never seen: Tom defaults to 7. **Mia's profile defaults to 3 keys** (`Settings.Keys`), so
every O2Jam song she has ever played solo has been missing its melody.

Second half of the same defect: notes the fold *drops* (chord members collapsing onto one lane,
notes inside an active hold) lose their sound entirely — they are not pushed into `Bgm` either, so
the music is gutted rather than merely un-triggered. `ChartRemixer.ThinNotes` already does the right
thing here (`ChartRemixer.cs:87-90`) and is the pattern to copy.

**Fix (concrete):** give `ToLanes` two out-parameters and rebuild the audio context in `BeginSession`.

```csharp
// DuoChart.cs
public static Chart ToLanes(Chart source, int lanes,
    out Dictionary<ChartNote, ChartNote> origin, out List<ChartNote> dropped)
{
    origin = new Dictionary<ChartNote, ChartNote>(ReferenceEqualityComparer.Instance);
    dropped = new List<ChartNote>();
    ... // on keep:  ChartNote c = Copy(n, lane); origin[c] = n; notes.Add(c);
    ... // on skip:  dropped.Add(n);
}

// Main.BeginSession, solo branch
Chart solo = DuoChart.ToLanes(chart, _settings.Keys, out var origin, out var dropped);
OjnAudioContext? folded = audio;
if (!ReferenceEquals(solo, chart) && audio is not null)
{
    var ns = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
    foreach (ChartNote n in solo.Notes)
        if (origin.TryGetValue(n, out ChartNote? src) && audio.NoteSounds.TryGetValue(src, out KeysoundRef s))
            ns[n] = s;
    var bgm = new List<BgmEvent>(audio.Bgm);
    foreach (ChartNote d in dropped)
        if (audio.NoteSounds.TryGetValue(d, out KeysoundRef s))
            bgm.Add(new BgmEvent(d.T, s.SampleId, s.Volume, s.Pan));   // dropped notes still SOUND
    bgm.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
    folded = new OjnAudioContext { Bank = audio.Bank, NoteSounds = ns, Bgm = bgm };
}
_session = new GameSession(solo, _settings, _autoplay, rank, folded, _gameSkin);
```

Duo is unaffected — `DuoSession` builds its schedule from the ORIGINAL `source` chart
(`DuoSession.cs:142-147`), which is why the duo autotest is green and never caught this.

**Tests to add** (`tests/DuoChartTests.cs`):
- `ToLanes_EveryKeptNoteMapsBackToItsSourceNote` — for lanes 3..6, `origin` covers `solo.Notes` 1:1.
- `ToLanes_DroppedNotesAreReported` — the chord/hold-collision cases already asserted at lines 43-60
  additionally appear in `dropped`, and `kept.Count + dropped.Count == source.Notes.Count`.

---

## FINDING 2 — [HIGH] Setting another profile's key count can wipe the shared song library and the machine calibration

**Where:** `client/src/Game/Main.cs:3977-3995` (`SetKeysForProfile`), `client/src/Game/Settings.cs:315-330`.

The profile picker lets Up/Down set the *highlighted* profile's key count, even one that is not
active (`Main.cs:142-149`). For an inactive profile the code does:

```csharp
Settings s = File.Exists(path) ? JsonSerializer.Deserialize<Settings>(...) ?? new Settings() : new Settings();
s.KeyCount = keys;
string was = Settings.ActiveProfile;
Settings.ActiveProfile = id;
s.Save();                       // <-- writes the SHARED file too
Settings.ActiveProfile = was;
```

`Settings.Save()` unconditionally rewrites the machine-wide `user://o2tom_library.json`:

```csharp
var shared = new SharedState { SongDirs = SongDirs, AudioOffsetMs = ..., TapJitterMs = ... };
SaveShared(shared);
```

Two ways this destroys shared state:

1. **Song library wipe.** If that profile has no settings file yet (`new Settings()` → `SongDirs`
   empty), the shared file is rewritten with `songDirs: []`. `LoadShared` only re-seeds when
   `AudioOffsetMs is null`, so it will not recover — **the whole family's 714-song library is gone
   from the shared file** and the next launch shows an empty menu.
2. **Calibration overwrite.** `offsetChanged` is `ActiveProfile == "tom" && (…)`, and this code
   *temporarily makes `id` the active profile*. Highlighting TOM's card from inside Mia's session
   and pressing Up therefore evaluates the guard as Tom, comparing the static `_sharedOffsetAtLoad`
   (loaded under Mia) against `s.AudioOffsetMs` read raw from Tom's file — 0 if that file does not
   exist. The measured machine offset is then overwritten with 0. This is exactly the "can a
   profile still clobber it?" hole.

**Fix (concrete):** `SetKeysForProfile` is not authoritative for shared state, so it must not go
through `Save()`. Write the profile JSON directly:

```csharp
s.KeyCount = keys;
string tmp = path + ".tmp";
File.WriteAllText(tmp, JsonSerializer.Serialize(s, new JsonSerializerOptions
{ WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
File.Move(tmp, path, overwrite: true);
```

Belt-and-braces: in `Settings.Save()`, refuse to write an empty `SongDirs` over a non-empty shared
list (`SongDirs = SongDirs.Count > 0 ? SongDirs : shared-on-disk`).

---

## FINDING 3 — [MED-HIGH] F8 and the CALIBRATE button bypass the "only Tom calibrates" rule that the Settings screen enforces

**Where:** `Main.cs:2038` (mouse) and `Main.cs:2213` (F8) vs `Main.cs:4085, 4113, 4123`.

The Settings screen is careful: the offset row renders as `"set by Tom"`, `OptionAdjust` returns
early, and Enter on the wizard row returns early for any non-Tom profile. But the two *other*
entry points have no guard at all:

```csharp
if (_calibrateBtnRect.HasPoint(p)) { _wizardReturn = State.Menu; StartWizard(); return; }   // 2038
case Key.F8: _wizardReturn = State.Menu; StartWizard(); return;                             // 2213
```

So in Mia's (or the duo) profile the wizard runs, `WizardInput` writes
`_settings.AudioOffsetMs`/`LastTapJitterMs` and calls `SaveSettings()`, and the screen flashes
**"OFFSET … APPLIED — ALL PLAYERS"**. It is not applied to all players: `Settings.Save()` drops the
shared write for non-Tom, so the value lands only in her own profile file — where it *is* used for
judgement (`Main.cs:3376`) for the rest of the session and then silently reverts to Tom's value on
the next launch. A child mistapping her way through 12 taps quietly de-tunes her own timing until
she quits, and the UI told her it fixed the machine.

**Fix (concrete):** gate both entry points identically to the Settings screen, and stop drawing the
button for profiles that cannot use it.

```csharp
// both 2038 and 2213
if (Settings.ActiveProfile != "tom") { Flash("CALIBRATION IS SET BY TOM"); return; }
_wizardReturn = State.Menu; StartWizard(); return;
```
and in `DrawMenu` (2473) skip `DrawCalibrateButton` when `Settings.ActiveProfile != "tom"` (collapse
the header slot so nothing shifts). Also make the flash truthful: it should only say "ALL PLAYERS"
on the path that actually wrote the shared file.

---

## FINDING 4 — [MED] F4 in duo is dead, and the in-song header + saved race record lie about player 1's width

**Where:** `Main.cs:3360-3365` (F4), `Main.cs:3660` (HUD), `Main.cs:843` (history),
`Settings.cs:120` (`DuoPlayer1SevenKey`).

`DuoPlayer1SevenKey` is *written* by F4 and *read* in exactly two places, both cosmetic/record:

```csharp
$"{_currentSlot?.SongTitle} · {(_settings.DuoPlayer1SevenKey ? 7 : 3)}K "   // 3660
DuoRunSummary.Build(..., _settings.DuoPlayer2Level, _settings.DuoPlayer1SevenKey);   // 843
```

The chart build (`BuildDuoCharts`, 547) and the input router (3381) both use `_settings.Keys`.
Consequences:
- F4 does nothing. It flashes "PLAYER 1 3 KEYS — R restarts"; R restarts and the layout is unchanged.
- The in-song header reads "7K" or "3K" only, so a 4/5/6-key player 1 is always mislabelled — and
  after one F4 press it is wrong even at 7.
- `duo_history.jsonl` records `p1SevenKey` from a flag nobody honours, so every race in the record
  is stamped with a width that may not be the one played. The head-to-head tally on the profile card
  is therefore comparing races it cannot correctly describe.

**Fix (concrete):**
1. Delete the `Key.F4` case and the `DuoPlayer1SevenKey` field (the level screen owns this now).
2. `Main.cs:3660` → `$"{_settings.Keys}K vs {Math.Clamp(_settings.DuoPlayer2Keys,3,7)}K"`.
3. `DuoRunSummary`: replace `p1SevenKey`/`p2Level` with `p1Keys`, `p2Keys`, `p1Level`, `p2Level`
   (ints), bump `Schema` to 2, and treat a missing field on old rows as 7/3/0/0 when loading.

---

## FINDING 5 — [MED] F3 "player 2 level" is dead too, and DuoSession's own footer advertises it

**Where:** `Main.cs:3352-3358`, `DuoSession.cs:571`, `DuoSession.cs:104` (`GapForLevel`),
`Settings.cs:111-112`, `Main.cs:534-554` (`BuildDuoCharts`).

`DuoPlayer2Level` is written by F3 and never read by anything that shapes play. The real player-2
difficulty is `DuoChartLevel2` via `ChartRemixer`, and the no-OJN fallback computes its own gap:

```csharp
if (playable is null && l2 > 0 && songLevel > 0 && l2 < songLevel)
    right = DuoChart.Thin(right, Math.Clamp(180 + (songLevel - l2) * 45, 180, 800));
```

`GapForLevel` therefore has **no production caller at all** — only `DuoSelfTestOne` and
`DuoAutoplaySelfTest`. Meanwhile `DuoSession.Draw` still prints `"F4 keys · F3 level {DuoPlayer2Level}"`
in-song, so both players are told about two controls that do nothing. The XML doc on
`DuoPlayer2Level` ("Only used for songs with no remixable chart data") is also false.

**Fix (concrete):** point F3 at the number that is actually used, and delete the dead one.

```csharp
case Key.F3 when _duo is not null:
    _settings.DuoChartLevel2 = _settings.DuoChartLevel2 >= 60 ? 1 : _settings.DuoChartLevel2 + 1;
    _settingsDirty = true;
    Flash($"PLAYER 2 LEVEL {_settings.DuoChartLevel2} — R restarts");
    return;
```
Then delete `DuoPlayer2Level` and `GapForLevel`, change `DuoSession.cs:571` to read
`_settings.DuoChartLevel2`, and update the self-test to use `BuildDuoCharts` (Finding 6).

---

## FINDING 6 — [MED] `--autotest-duo` exercises a preparation path the game no longer runs, and none of the one it does

**Where:** `Main.cs:1119-1126` (`DuoSelfTestOne`) vs `Main.cs:509-554` (`BeginSession`/`BuildDuoCharts`).

The gate builds the two sides itself:

```csharp
Chart folded = DuoChart.ToThreeLanes(chart);
double thinGap = DuoSession.GapForLevel(level);
var duo = new DuoSession(chart, seven ? chart : folded,
    thinGap > 0 ? DuoChart.Thin(folded, thinGap) : folded,
    _settings, "TOM", "MIA", seven ? JudgeEngine.Columns : DuoChart.Lanes, DuoChart.Lanes);
```

A real match goes through `BuildDuoCharts`: per-side `ChartRemixer.Remix` at `DuoChartLevel1/2`,
then `ToLanes` at `_settings.Keys` and `DuoPlayer2Keys` (3–7 each). The self-test hardcodes 3 lanes
for player 2, never calls the remixer, and never touches widths 4/5/6 on either side. The newest
two commits (per-side keys, per-side levels, the 3–7 layouts) therefore have **zero** automated
coverage in the one gate that exists for duo — and the 10 configurations it does sweep are ones the
product cannot produce.

**Fix (concrete):** make the self-test drive the production builder.

```csharp
private int DuoSelfTestOne(Chart chart, int p1Keys, int p2Keys, int lvl1, int lvl2)
{
    _settings.KeyCount = p1Keys;
    _settings.DuoPlayer2Keys = p2Keys;
    _settings.DuoChartLevel1 = lvl1;
    _settings.DuoChartLevel2 = lvl2;
    (Chart left, Chart right) = BuildDuoCharts(chart, _keysoundPlayable, songLevel);
    var duo = new DuoSession(chart, left, right, _settings, "TOM", "MIA", p1Keys, p2Keys);
    // …existing empty-chart / lane-count / played-through-all-COOL assertions…
    // NEW: every note's Col is < that side's key count (a lane the player has no key for is unhittable)
}
```
Sweep `p1Keys × p2Keys ∈ {3,4,5,6,7}²` (25 configs) with `(lvl1, lvl2) ∈ {(songLevel, 3), (1, 60), (60, 1)}`.
The new `Col < keys` assertion is the one that would have caught a bad `FoldLane(col, lanes)`.

---

## FINDING 7 — [MED] The CUSTOM tab claims a difficulty it cannot deliver on non-O2Jam songs

**Where:** `Main.cs:1909-1932` (`SlotFor`), `Main.cs:2477-2479` (tab label), `Main.cs:3177-3183`
(the only consumer of `CustomLevel`).

`SlotFor` stamps `CustomLevel = level` onto a synthesised slot for **any** song, and the tab header
reads `"CUSTOM 24"`. But `CustomLevel` is honoured only in `FinishOjnLoad`. A library (`LibraryPath`)
or BMS (`BmsPath`) song takes `StartLibrarySession`/`StartBmsSession`, which never look at it — the
song plays at its written difficulty while the header says otherwise. The `C` dialog gets this right
and refuses out loud (`Main.cs:2287`: `"custom level — O2Jam songs only"`); the tab does not.

**Fix (concrete):** in `SlotFor`, do not synthesise a custom slot the pipeline cannot honour:

```csharp
if (_diffFilter == CustomTab)
{
    DiffSlot bas = entry.Slots.OrderByDescending(s => s.Level).First();
    if (bas.Ojn is null) return bas;            // no remixable data — play it as written
    …
}
```
and in the tab loop draw the CUSTOM label in `UiTokens.Muted` (never `Text`) when
`SlotFor(_filtered[_menuIndex])?.CustomLevel is null or 0`, so "CUSTOM 24" is never shown for a song
that will ignore it.

**Test to add** (`tests/RemixerTests.cs` or a new `CustomLevelTests`): `Remix_IsIdentityAtSameLevel`
(ratio inside 0.98–1.02 returns the same note count and the same sounds) and
`Remix_ClampsTargetToOneToSixty` — neither exists today, and both are the invariants the tab relies on.

---

## FINDING 8 — [MED] The shared calibration's measured jitter is erased by the next ordinary save

**Where:** `client/src/Game/Settings.cs:320-330`.

```csharp
bool offsetChanged = ActiveProfile == "tom" && (…);
var shared = new SharedState
{
    SongDirs = SongDirs,
    AudioOffsetMs = offsetChanged ? AudioOffsetMs : _sharedOffsetAtLoad,
    TapJitterMs   = offsetChanged && LastTapJitterMs >= 0 ? LastTapJitterMs : null,
};
```

The offset is carefully carried forward when unchanged. The jitter is not: it is set to `null` on
every save where the offset did not change — which is essentially every save (toggling a favourite,
nudging the volume, closing the Settings screen). `SaveShared` writes with
`DefaultIgnoreCondition.WhenWritingNull`, so the key disappears, and `LoadShared` only re-seeds when
`AudioOffsetMs` is null — which it is not. The measured σ is **permanently** lost after the first
unrelated save, so the Settings screen reverts to `"not run — press Enter"` for every profile and
the machine looks uncalibrated even though the offset is still correct.

**Fix (concrete):** mirror the offset's own carry-forward.

```csharp
private static double? _sharedJitterAtLoad;              // beside _sharedOffsetAtLoad
// in Load():  _sharedJitterAtLoad = shared.TapJitterMs;
// in Save():
TapJitterMs = offsetChanged && LastTapJitterMs >= 0 ? LastTapJitterMs : _sharedJitterAtLoad,
// and on the offsetChanged branch: _sharedJitterAtLoad = LastTapJitterMs;
```

---

## FINDING 9 — [MED] The calibration lock is pinned to hardcoded row numbers, and the comment describing them is already one out of date

**Where:** `Main.cs:4075-4081`, `4083-4100`, `4121-4148`.

```csharp
/// <summary>Rows 5 (manual offset trim) and 9 (offset wizard) write the MACHINE calibration …</summary>
private static bool CalibrationRow(int row) => row is 6 or 10;
```

The code is currently right (Audio offset = 6, Offset wizard = 10) and the comment is wrong — proof
that the row list has already shifted by one under this guard once, when `"Keys"` was inserted at the
front. `OptionValue` and `OptionAdjust` are two more hardcoded index switches over the same array.
The next row anyone inserts above index 6 silently moves the lock onto the wrong setting; the failure
mode is that Mia's profile gets write access to the machine calibration while the row that says
"set by Tom" is her hi-speed. Given Findings 2 and 3, this is the third independent way the shared
offset can be reached — it deserves to stop being positional.

**Fix (concrete):** key the guard and the switches off the row *name*, which cannot drift:

```csharp
private bool CalibrationRow(int row) =>
    OptionRows[row] is "Audio offset" or "Offset wizard";

private string OptionValue(int row) => OptionRows[row] switch
{
    "Keys" => $"{_settings.Keys} keys",
    "Judge mode" => …,
    "Audio offset" => $"{_settings.AudioOffsetMs:+0.0;-0.0} ms",
    …
};
```
and the same for `OptionAdjust`. Delete the stale doc comment.

**Test to add:** a headless check in `InputSelfTest` — for each profile, walk `_optionsRow` across
every row, press ←/→/Enter, and assert `_settings.AudioOffsetMs` is unchanged for every non-Tom
profile regardless of which row is selected. That single assertion covers Findings 3 and 9 and any
future row insertion.

---

## FINDING 10 — [LOW-MED] `FitWindowToScreen` can place the window off the top-left of a small display

**Where:** `Main.cs:856-871`.

```csharp
var fitted = new Vector2I(
    Math.Clamp(want.X, 720, Math.Max(720, usable.X - 40)),
    Math.Clamp(want.Y, 480, Math.Max(480, usable.Y - 60)));
if (fitted != want) DisplayServer.WindowSetSize(fitted);
DisplayServer.WindowSetPosition(origin + (usable - fitted) / 2);
```

The `Math.Max(720, …)` floor means that on any display whose usable area is narrower than 760 px (or
shorter than 540 px) — a scaled-down secondary monitor, a projector at 640×480, a remote-desktop
session — `fitted` comes out **larger than `usable`**, `(usable - fitted)` is negative, and the
window is positioned partly off the top-left with its title bar potentially unreachable. `Vector2I`
division also truncates toward zero, so the centring is a pixel off on odd differences (cosmetic).

**Fix (concrete):**

```csharp
var fitted = new Vector2I(
    Math.Min(Math.Clamp(want.X, 720, Math.Max(720, usable.X - 40)), usable.X),
    Math.Min(Math.Clamp(want.Y, 480, Math.Max(480, usable.Y - 60)), usable.Y));
if (fitted != want) DisplayServer.WindowSetSize(fitted);
Vector2I origin = DisplayServer.ScreenGetUsableRect(screen).Position;
DisplayServer.WindowSetPosition(origin + new Vector2I(
    Math.Max(0, (usable.X - fitted.X) / 2), Math.Max(0, (usable.Y - fitted.Y) / 2)));
```

---

## Part 2 — documented behaviour with NO test (inventory)

Everything in `docs/o2jam-behaviour.md` §1–§5 is covered by the 99 xunit tests. The gaps are all in
the newer Godot-layer behaviour, which currently has **no** unit coverage at all because `Settings.cs`
takes a hard dependency on `Godot.ProjectSettings`/`GD`.

| Documented / intended behaviour | Where stated | Test today | Proposed test |
|---|---|---|---|
| Any song folds to any width 3–7 | `DuoChart.ToLanes` doc, `Settings.Keys` doc | **only 3** (`DuoChartTests` all call `ToThreeLanes`) | `ToLanes_Theory(3,4,5,6,7)`: every note's `Col < lanes`; no note inside an active hold on its lane; note count is monotone non-increasing as `lanes` falls; `ToLanes(x,7)` is reference-identical to `x` |
| Folded charts keep their keysounds | implied by Finding 1 | none | `ToLanes_EveryKeptNoteMapsBackToItsSourceNote`, `ToLanes_DroppedNotesAreReported` |
| Audio calibration is MACHINE-WIDE, and a kid profile cannot overwrite it | `Settings.cs:163-166, 320-322` | none | extract the merge into `Core.SharedSettingsMerge` (pure: `(profileValue, sharedOnDisk, isOwner) → newShared`) and test: non-owner save preserves offset **and** jitter; owner save with no change preserves both; owner save with a change writes both; empty `SongDirs` never overwrites a non-empty shared list |
| Settings migration: legacy flat fields → per-context themes, presets padded/trimmed to 3, corrupt file quarantined to `.bad` | `Settings.MigrateLegacy`, `Load` | none | same extraction: `Migrate_LegacySkinFillsBothProfiles`, `Migrate_LeavesTouchedProfilesAlone`, `Load_PadsPresetsToExactlyThree`, `Load_TreatsQuarantineAsFirstRun` (this last one drives `ApplyMiaDefaults`, which today only runs in production) |
| Per-side duo charts at different LEVELS and different WIDTHS | `BuildDuoCharts` doc, level screen | **none** — the autotest bypasses `BuildDuoCharts` (Finding 6) | rewrite `DuoSelfTestOne` per Finding 6; 25 width pairs × 3 level pairs |
| Player 2 is numpad-only so the layouts can never collide | `Main.cs:41-54` | none | pure test: `LayoutFor(k)` ∩ `DuoRightKeysFor(j)` is empty for all `k,j ∈ 3..7`; and `LayoutFor(k).Length == k`, `DuoRightKeysFor(j).Length == j` (move both arrays to Core so this is unit-testable) |
| Remixer is deterministic and respects its hard constraints | `ChartRemixer` doc | partial (`Constraints_HoldAfterRemix`) | `Remix_IsDeterministic` (two calls → identical `(T,Col)` sequence), `Remix_IsIdentityInsideTheDeadband` (ratio 0.98–1.02), `Remix_ClampsTargetToOneToSixty`, `Remix_HandlesSingleDifficultySongWithNoBgm` (Intensify falls straight through to pass 2 and warns) |
| Winner is decided on ACCURACY, not score | `DuoRunSummary.Build:102-103`, `DuoSession.Standings` doc | none | `Winner_IsAccuracyNotScore`: p1 = 6/6 COOL on a big chart, p2 = 2/2 COOL on a thin one → draw, not a p1 win; and a 5/6 vs 2/2 case → p2 wins despite a far lower score |
| Combo shows the FULL count in BOTH modes (owner ruling §3.1) | `docs/o2jam-behaviour.md:155-164` | none | `ComboDisplay_IsTheFullCount`: after 3 COOLs `Score.Combo == 3` (guards against a future "restore the −1" edit; the doc explicitly warns two lanes have already done this once) |
| Non-Tom profiles cannot reach the calibration by any route | `Main.cs:4078-4081` | none | headless `InputSelfTest` sweep per Finding 9, plus F8 and a synthetic click on `_calibrateBtnRect` |

**Structural recommendation:** the top three rows all need the same thing — lift the pure logic out
of `Settings.cs` (the shared/profile merge, the legacy migration, the preset padding) and the two key
layout tables out of `Main.cs` into `client/src/Core`. They are Godot-free by nature; only the file
I/O and `GD.PushWarning` need to stay behind. That converts three untestable areas — the ones that
produced Findings 2, 3 and 8 — into ordinary xunit tests.
