# R4 audit — KEY WIDTHS (3/4/5/6/7) across the whole game

Reviewer: `key-widths`. Date: 2026-08-04. Read-only review — no code changed.

## Verdict on the spec

The declared layouts are **correct in code** (`Main.cs:27-34`):

| width | layout | code |
|---|---|---|
| 7 | S D F **Space** J K L | ✅ matches |
| 6 | S D F J K L | ✅ matches |
| 5 | S D **Space** J K | ✅ matches |
| 4 | D F J K | ✅ matches |
| 3 | J K L, Mia = numpad 4/5/6 | ✅ matches (`ActiveLayout`, `Main.cs:38-39`) |

Input routing (`Main.cs:3381-3397`) indexes those same arrays, so **presses land on the right lane at every width**. The playfield geometry is genuinely width-driven: `GameSession.Columns` (`GameSession.cs:26,118`) is used for the field width, dividers, console and receptors (`299,315,412-426,468`), and `DuoSession.Side.Lanes` likewise (`DuoSession.cs:320,351,494-501`). Scroll-rate/field-height scaling is untouched. Width cannot change mid-session (Options is menu-only, the duo level screen is pre-match), and `BeginSession` re-folds from scratch on every restart — **I found no stale-lane-state bug**.

Everything *downstream* of the lane count, however, still assumes 7.

---

## Findings

### 1. HIGH — Keysounds go silent at every width except 7 (solo)
`Main.cs:523` — `Chart solo = DuoChart.ToLanes(chart, _settings.Keys)`.
`DuoChart.Copy` (`DuoChart.cs:37-40`) builds **brand-new `ChartNote` instances**. `OjnAudioContext.NoteSounds` is a `Dictionary<ChartNote, KeysoundRef>` built with `ReferenceEqualityComparer.Instance` (`OjnConverter.cs:44`, `ChartRemixer.cs:40`, `Main.cs:3217`), and `GameSession.PlayKeysound` (`GameSession.cs:174`) looks up by that reference. After a fold every lookup misses.

Result: at **3, 4, 5 and 6 keys every per-note keysound is lost** in OJN and BMS songs — only the BGM channel survives. At 7 keys `ToLanes` returns `source` unchanged so it works, which is exactly why this was never noticed. Mia's profile defaults to 3 keys, so her songs are the ones missing their melody.

Second half of the same bug: notes **dropped** by the fold (chord collapse, `DuoChart.cs:74`) lose their audio with nothing taking over. `ChartRemixer.ThinNotes` handles the identical situation correctly by demoting the removed note's sound to BGM (`ChartRemixer.cs:73-74`); `ToLanes` does not.

**Fix.** Give `ToLanes` an overload that also yields the source→folded note map, e.g.
`public static Chart ToLanes(Chart source, int lanes, out List<(ChartNote src, ChartNote folded)> kept, out List<ChartNote> dropped)`.
In `Main.BeginSession`, when `audio is not null` and `_settings.Keys < 7`, rebuild the context: a fresh `Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance)` re-keyed on the folded notes, plus a copy of `Bgm` with one `BgmEvent(src.T, sound.SampleId, sound.Volume)` appended for every dropped note. Pass that context to `GameSession`. Duo is already safe — `DuoSession` builds `_schedule` from the untouched `source` (`DuoSession.cs:142-147`).

---

### 2. HIGH — Note colours are wrong at 4, 5 and 6 keys
`GameSession.cs:374` — `Texture2D noteTex = _skin.NoteByCol[col]`, straight index, no width awareness. `SkinAssets.ColClass` is the fixed 7-key palette `white blue white **yellow** white blue white` (`SkinAssets.cs:105`), so the gold thumb note lands wherever index 3 happens to be:

| width | drawn colours (index 0→N-1) | what index 3 actually is |
|---|---|---|
| 7 | w b w **y** w b w | Space ✅ |
| 6 | w b w **y** w b | **J** ❌ (no thumb lane exists at 6K) |
| 5 | w b w **y** w | **J** ❌ — and the real Space lane (index 2) is plain white |
| 4 | w b w **y** | **K** ❌ |
| 3 | w b w | fine by luck |

Duo has a remap but it is worse: `DuoSession.SkinCol` (`DuoSession.cs:334-335`) is `lanes == 7 ? lane : lane switch { 0 => 0, 1 => 1, _ => 6 }`, so **any** non-7 side draws `white, blue, white, white, white, white…` — at 6 keys four lanes share one colour and the hands stop being readable at a glance.

This is the LOCKED "classic note colours" rule being *broken*, not preserved — 7-key colouring is untouched by the fix.

**Fix.** One table in `SkinAssets`, and one accessor both renderers call:
```csharp
private static readonly string[][] ClassFor = {          // index = lanes
    /*3*/ new[]{"white","blue","white"},
    /*4*/ new[]{"white","blue","blue","white"},
    /*5*/ new[]{"white","blue","yellow","blue","white"},
    /*6*/ new[]{"white","blue","white","white","blue","white"},
    /*7*/ new[]{"white","blue","white","yellow","white","blue","white"},
};
public Texture2D NoteFor(int lanes, int col);   // + LnBodyFor(int lanes, int col)
```
Build the per-width texture arrays once in `Default()` / `Build()` from the same generated art, then `GameSession.cs:374,389` become `_skin.NoteFor(Columns, col)` / `LnBodyFor(...)` and `DuoSession.cs:368,384` become `skin.NoteFor(s.Lanes, note.Col)`; delete `SkinCol`. `MapToColumns` (`SkinAssets.cs:356`) needs the same treatment so PNG skin packs follow.

---

### 3. HIGH — Personal bests and history are width-blind
`PlayLog.cs:37` — `ChartKey = $"{title}|{difficulty}"`. `RunSummary` has **no key-count field at all**.

A 3-key fold of a song is drastically easier than the 7-key chart (fewer notes, wider spacing), so the first 3-key run permanently owns the "best" for that chart. `PlayHistory.PreviousBest` (`PlayLog.cs:165`), the NEW BEST banner (`Main.cs:3486-3488`), the song-list best column (`Main.cs:1564-1583`) and the whole Stats screen all mix widths into one bucket. Tom only has to press ↑ once on the profile card (`Main.cs:146`) to poison his own history.

**Fix.** Add `[JsonPropertyName("keys")] public int Keys { get; set; }` to `RunSummary`, take it as a `Build` parameter and pass `_settings.Keys` from `SaveRunArtifacts` (`Main.cs:3484`). Make `ChartKey` `$"{title}|{difficulty}|{keys}K"`, and read legacy lines with `Keys == 0` as 7 so the existing `history.jsonl` keeps working. `DiffSlot.ChartKey` (`Main.cs:381`) and the `_prevBest` lookup at `Main.cs:3249` must use the same composed key.

---

### 4. HIGH — F4 "player 1 keys" is a dead toggle and the duo results screen reports the wrong widths
`Main.cs:3361-3365` still flips `_settings.DuoPlayer1SevenKey` and flashes "PLAYER 1 7 KEYS / 3 KEYS — R restarts", and the pause overlay advertises it (`Main.cs:4463`, `DuoSession.cs:571`). But **nothing reads it any more**: `BeginSession` (`Main.cs:517`) and `BuildDuoCharts` (`Main.cs:547`) both use `_settings.Keys`. Pressing F4 and restarting changes nothing.

Worse, the stale flag is still *displayed as fact*: the duo results header (`Main.cs:3660-3661`) prints `{(DuoPlayer1SevenKey ? 7 : 3)}K … vs 3K` — so a 5-key-vs-4-key race is reported as "7K vs 3K" — and `SaveDuoRun` writes it into permanent history (`Main.cs:843`, `PlayLog.cs:79`).

**Fix.** Delete the `Key.F4` case and its pause-overlay hint; delete `Settings.DuoPlayer1SevenKey`. Expose the real widths from `DuoSession` (`public int LanesOf(int player) => (player == 0 ? _left : _right).Lanes;` beside the existing `NotesOf`) and use them at `Main.cs:3660`. Replace `DuoRunSummary.P1SevenKey` with `P1Keys`/`P2Keys` ints fed from `LanesOf(0)`/`LanesOf(1)`; treat a missing/0 value in old lines as 7/3.

---

### 5. MED — In-song key legends lie at 4/5/6 keys, both modes
`DuoSession.cs:453-454`:
```csharp
string hint = s.Pink ? "NUMPAD  4 5 6"
    : s.Lanes == JudgeEngine.Columns ? "S  D  F  SPACE  J  K  L" : "S   D   F";
```
A 3-way hardcode under a 5-way feature. Player 1 at 4, 5 or 6 keys is told to press **S D F**. Player 2 at 4-7 keys is told **4 5 6** when `DuoRightKeysFor` actually hands them 4 5 6 1 2 3 0 (`Main.cs:50-53`).
The pause countdown does the same (`Main.cs:4435`): it prints `KeyList(ColumnKeys)` and `KeyList(DuoRightKeysNumpad)` — the fixed 7-key and 3-key rows — regardless of what either player chose.
Solo has **no key legend anywhere on the playfield**, and the Settings row just says "5 keys" (`Main.cs:4084`) without saying which five.

**Fix.** Add `public required string KeyHint { get; init; }` to `DuoSession.Side` and pass the strings in from `Main` (which already has the exact helpers: `KeyList(LayoutFor(leftKeys))` and `"NUMPAD " + KeyList(DuoRightKeysFor(rightKeys))`); draw `s.KeyHint` at `DuoSession.cs:455`. Change `Main.cs:4435` to the same two expressions. Add the layout to the Settings value: `0 => $"{_settings.Keys} keys — {KeyList(ActiveLayout)}"` (`Main.cs:4084`).
Stale comments to correct while there: `DuoSession.cs:8-9` ("left is played with S/D/F, right with J/K/L") and `Main.cs:508` ("two identical 3-lane sides"). `DuoLeftKeys3` (`Main.cs:44`) and `DuoRightKeysRow` (`Main.cs:57`) are now unreferenced — delete them.

---

### 6. MED — Numpad key labels render as garbage above 3 keys
`Main.cs:59-64` — `KeyLabel` only special-cases `Kp4`/`Kp5`/`Kp6` and falls through to `((char)(int)k).ToString()`. Godot's `Key.Kp0`-`Key.Kp3` are `0x400000xx` values, so the cast produces control characters (BEL, backspace, tab), not digits.

Every surface that prints player 2's layout at 4-7 keys is affected: the duo level screen's keys row (`Main.cs:675`) and the duo profile card (`Main.cs:336`) show `4 5 6` followed by blanks or boxes.

**Fix.** Extend `KeyLabel` to cover the whole pool used by `DuoRightKeyPool`:
```csharp
Key.Kp0 => "0", Key.Kp1 => "1", Key.Kp2 => "2", Key.Kp3 => "3",
Key.Kp4 => "4", Key.Kp5 => "5", Key.Kp6 => "6",
Key.Kp7 => "7", Key.Kp8 => "8", Key.Kp9 => "9",
```
and make the default arm `k >= Key.A && k <= Key.Z ? ((char)(int)k).ToString() : k.ToString().ToUpperInvariant()` so a future key can never render as a control character again.

---

### 7. MED — `DuoChart.Thin` is hardcoded to 3 lanes but is called on charts up to 7 wide
`DuoChart.cs:93-115` sizes `laneRank` as `new int[Lanes]` (Lanes = 3) and indexes it with `Math.Clamp(n.Col, 0, Lanes - 1)`. `Main.cs:552` calls it on `right`, which is folded to `Math.Clamp(_settings.DuoPlayer2Keys, 3, 7)` lanes.

At player-2 widths 4-7 every lane ≥2 shares one rank slot, so the least-recently-used tie-break can't tell them apart and `.ThenBy(n => n.Col)` always wins — the thinned chart collapses onto lanes 0, 1 and 2 and **player 2's right hand never plays a note**. Reachable today: any library/generated chart (`_keysoundPlayable is null`) with player 2 below the song level.

**Fix.** `public static Chart Thin(Chart chart, int lanes, double minGapMs = 350)` — `var laneRank = new int[lanes]`, clamp on `lanes - 1`, keep the 3-lane call as an overload so the existing tests and `Main.cs:1125,1193` are unchanged. Call it as `DuoChart.Thin(right, Math.Clamp(_settings.DuoPlayer2Keys, 3, 7), gap)` at `Main.cs:552`.

---

### 8. MED — Results and Stats per-column readouts are hardwired to 7 rows with 7-key labels
`Main.cs:3922-3945` allocates `new int[7]`, loops `col < 7` and labels with `ColKeys = { "S","D","F","SPC","J","K","L" }` (`Main.cs:3758`). `Main.cs:4268-4286` (Stats) does the same. `StatsAggregator.BuildInsights` (`StatsAggregator.cs:199-209`) uses its own copy of that array.

At 4 keys (D F J K) the four bars are labelled **S D F SPC** — the wrong keys — and three rows are permanently "—". At 3 keys the coaching line can literally say *"Space column is your weak finger"* about a key that isn't in the layout.

**Fix.** Once finding 3 lands, `RunSummary.Keys` is available: loop `for (int col = 0; col < keys; col++)` and label from `LayoutFor(keys)` via `KeyLabel` in both Main screens. Give `StatsAggregator` a `Keys` field (majority of the runs it aggregated, or group by width) and replace the literal `string[] keys` at `StatsAggregator.cs:201` with the same per-width table; suppress the best/worst-column insight when the runs it saw span more than one width.

---

### 9. MED — The 7→N fold is a flat arithmetic squeeze, and widths 4/5/6 have zero test coverage
`DuoChart.cs:34` — `Math.Clamp(col * lanes / JudgeEngine.Columns, 0, lanes - 1)`. Worked through:

| lanes | source col → lane |
|---|---|
| 6 | 0,1→0 · 2→1 · 3→2 · 4→3 · 5→4 · 6→5 |
| 5 | 0,1→0 · 2→1 · 3,4→2 · 5→3 · 6→4 |
| 4 | 0,1→0 · 2,3→1 · 4,5→2 · 6→3 |

5-key is a happy accident (source lane 3, the thumb, lands on index 2 = the Space key). 6-key is not: it merges the two leftmost source lanes into S and slides the **thumb line onto F**, so every 0+1 chord silently loses a note and the hand shape stops matching the music. The natural 7→6 fold is "drop the thumb, keep the six fingers where they are". 4-key gives lane 3 (K) only source col 6 — one seventh of the notes on one hand's outer finger.

`tests/DuoChartTests.cs` only asserts the 3-lane `FoldLane` (lines 21-27). **Nothing tests `ToLanes(chart, 4|5|6)`** — no lane-range assertion, no "no two notes on one lane overlap", no note-count sanity.

**Fix.** Replace the arithmetic with an explicit table so each width is a deliberate choice, keeping 3 and 7 exactly as they are:
```csharp
private static readonly int[][] FoldTable = {           // index = lanes
    /*3*/ new[]{0,0,1,1,1,2,2},
    /*4*/ new[]{0,0,1,1,2,3,3},
    /*5*/ new[]{0,0,1,2,3,4,4},
    /*6*/ new[]{0,1,2,2,3,4,5},   // thumb merges into F — the six fingers keep their keys
    /*7*/ new[]{0,1,2,3,4,5,6},
};
```
Then add xunit coverage over 3-7: every output col is in `[0, lanes)`; no two notes overlap on a lane (the `laneBusyUntil` invariant); output count is monotone non-decreasing in `lanes`; and `ToLanes(chart, 7)` is reference-identical to the source. The headless harnesses need the same widening — `DuoSelfTestOne` (`Main.cs:1119-1126`) only ever builds 7K-vs-3K, and `--autotest-input`'s key-count "test" (`Main.cs:1060-1065`) just sets `_settings.KeyCount` and asserts the property echoes it back, without ever pressing a lane key at a non-7 width.

---

### 10. LOW — The offset wizard tells you to press keys it will ignore
`Main.cs:3548` accepts only `ActiveLayout`, but `Main.cs:3565` prints the fixed line *"tap any note key (S D F SPACE J K L)"*. A 3-key Mia (numpad 4/5/6) and a 4-key Tom (D F J K) are both told to tap keys that do nothing, on the one screen where a non-responding key reads as a broken game. Calibration is machine-wide, so this is the first screen a new width meets.

**Fix.** `$"tap any note key ({KeyList(ActiveLayout)}) exactly on every click"` at `Main.cs:3565`.

---

## Also noted (not raised as findings)

- **Solo field is a sliver at 3 keys.** `GameSession.LaneW` is `Settings.LaneWidth` (default 68) with no width compensation, so a 3-key field is 204px on any monitor. `DuoSession` already solves exactly this by bumping narrow sides to a 74px lane (`DuoSession.cs:130-133`); solo could do the same (`Columns >= 6 ? LaneWidth : 74`). Mia is 3-key by default, so this is her whole screen.
- `JudgeEngine` always allocates and sweeps 7 columns regardless of width (`JudgeEngine.cs:40,45-46,133`). Harmless — the extra columns are empty — and it keeps the LOCKED judgement semantics untouched. Leave it.
- `GameSession._keyFlashUntil` / `_keyDown` are sized `JudgeEngine.Columns`, which is correct and safe at every width.
