# Round 4 audit — verified survivors

Every one of the 60 submitted findings was checked against the code at the cited line.
Nothing below is taken on the reviewer's word: each line number, string literal and guard was
read. 14 die (duplicates, one superseded fix, two of no value); 50 survive, emitted as 54
lane-scoped items because four of them straddle two lanes and are split.

Verified against: `Main.cs` (4571 lines), `GameSession.cs` (759), `DuoSession.cs` (582),
`Settings.cs` (358), `Core/DuoChart.cs` (116), `Core/PlayLog.cs` (170),
`Core/Ojn/ChartRemixer.cs`, `Core/Ojn/OjnConverter.cs`, `Core/StatsAggregator.cs`,
`Game/SkinAssets.cs`, `Game/UiKit.cs`, `Game/UiTokens.cs`, `Game/ComboStyles.cs`,
`tests/DuoChartTests.cs`.

---

## KILLED (with reason)

| # | Claim | Why it dies |
|---|---|---|
| 1 | Keysound loss (key-widths) vs keysound loss (correctness) | **Duplicate.** Both cite `Main.cs:523`. Kept the correctness version (its fix names `Pan` on the re-issued `BgmEvent` and correctly notes duo is unaffected because `DuoSession` builds `_schedule` from the untouched `source`, DuoSession.cs:142-147). |
| 2 | `DuoChart.Thin` 3-lane (key-widths, DuoChart.cs:93) vs (kid, DuoChart.cs:96) | **Duplicate.** Kept the kid version: sizing `laneRank` from the chart itself needs no signature change, no call-site change and no test change, so it is strictly lower-risk than adding a `lanes` parameter plus an overload. |
| 3 | Duo key legend (key-widths) / (duo-flow) / (kid, the `4435` half) | **Triplicate.** All three land on `DuoSession.cs:453-454` + `Main.cs:4435`. Merged into one item; the unique fourth site (`Main.cs:336`, the duo card reading the *signed-in* profile) is folded in. |
| 4 | Wizard prompt (key-widths, `3565`) vs (input-mouse, `3565`) | **Duplicate.** Kept input-mouse: it alone spots that on Mia's profile `ActiveLayout` resolves to `DuoRightKeysNumpad`, so *none* of the seven named keys work. |
| 5 | CALIBRATE unguarded (input-mouse) / (kid) / (correctness) | **Triplicate** on `Main.cs:2038` + `2213`. Merged. |
| 6 | `DuoPlayer1SevenKey` dead flag (key-widths) / (duo-flow) / (correctness) / (kid) | **Quadruplicate.** Merged with the F3 half into one "delete both dead in-song duo hotkeys" item. |
| 7 | F3 → repoint at `DuoChartLevel2` (correctness) | **Superseded.** `BuildDuoCharts` reads `DuoChartLevel2`, so repointing F3 would work — but the pre-match level screen now owns per-side levels, and keeping a second, hidden way to set the same value is the thing that produced this bug class. Deletion (duo-flow's fix) is kept instead. |
| 8 | `Settings.Save` nulls the shared `TapJitterMs` (correctness, Settings.cs:327) | **No user-visible impact.** Traced end to end: the per-profile file keeps `lastTapJitterMs` (it is a plain `double`, not nullable), and `Load` only overwrites it when `shared.TapJitterMs` is non-null — so Tom's Settings screen still reads "measured", and every other profile shows "set by Tom" via `CalibrationRow`. The finding's stated symptom ("reverts to *not run* for every profile") does not occur. Real but latent shared-state asymmetry; not worth a change this round. |
| 9 | `DuoSession.GapForLevel` is dead production code (correctness) | **Folded** into the duo self-test item — it is only reachable from `DuoSelfTestOne`/`DuoAutoplaySelfTest`, and it dies when that test is rewritten against `BuildDuoCharts`. Not a standalone finding. |
| 10 | Stats screen recomputes its display text at 240fps (perf, `4237`) | **Real but not worth it.** Confirmed (`Where/Select/Join`, `Take(7)`, `Take(8)`, aligned composite format per row per frame). Killed on value: the Stats screen is transient, holds no clock, and the fix is a pure refactor with no observable benefit. `Main.cs` is the most-findings file and this is the weakest item in it. |

**Nothing was killed as hallucinated.** Every cited line, literal and guard in the 60 findings
was present as described. Two claims were *narrower* than stated and are recorded with corrected
scope: the shots at `reports/shots_720/` are **stale** (they predate the profile chip, the
SETTINGS/CALIBRATE buttons, the search box and the CUSTOM tab), so they are not evidence for the
current header — the 720px collision below stands on arithmetic from the live code, and a fresh
capture is part of the fix.

---

## Header collision — the arithmetic, shown

`DrawMenu` at `_w = 720`:

```
listW      = round((720 − 96 − 48) × 0.60) = 346      → listRight = 394
searchX    = listRight − 240                = 154      → search box spans 154 … 394
chip       ends at _w − 48 = 672, ~107 wide → x ≈ 565
settings   rightEdge = 553, ~132 wide       → x ≈ 421
calibrate  rightEdge = 409, ~138 wide       → CALIBRATE spans 271 … 409
tabs       start at margin + 176 = 224 and run right, under CALIBRATE
```

Draw order: chip → settings → **calibrate** → tabs → **search** (search is on top).
Hit order (`Main.cs:2030-2044`): settings → chip → **calibrate** → search → tabs.
The pixels say *search* (or *NX*); the click runs `StartWizard()`.

---

## SURVIVORS

### Lane `main` — Main.cs + Settings.cs (24)

| # | Impact | Line | Issue |
|---|---|---|---|
| M1 | high | 523 | `BeginSession` folds the chart but passes the ORIGINAL audio context |
| M2 | high | 3977 | `SetKeysForProfile` routes another profile's write through `Save()` |
| M3 | high | 4121 | `OptionAdjust` has no profile guard — F1 returns every denied switch |
| M4 | high | 38 | `ActiveLayout` binds the numpad to `Keys == 3` only |
| M5 | high | 112 | Mia's EASY tab opens title-sorted; `Level()` sorts by the *hardest* chart |
| M6 | high | 2030 | Header hit rects overlap and are scanned in draw order, not reverse |
| M7 | high | 2026 | Seven screens are keyboard-only |
| M8 | high | 539 | Duo difficulty screen is inert when `songLevel == 0`, and invents "level 1" |
| M9 | high | 551 | Level 1 for the child = ¼ of an expert chart + 100% of its long notes |
| M10 | high | 4042 | Kid results draws only earned stars — no count, no next target |
| M11 | high | 3660 | Duo results prints key counts nobody played, never names the levels |
| M12 | high | 3354 | F3 and F4 are dead but advertised in-song and on the pause card |
| M13 | high | 3478 | Personal bests pool every key width into one bucket |
| M14 | high | 1061 | `InputSelfTest` never presses a lane key, never clicks, never leaves Menu/Playing |
| M15 | high | 2014 | No `InputEventMouseMotion` handler anywhere — zero hover feedback |
| M16 | high | 4435 | Countdown card / duo card / level screen name the wrong keys |
| M17 | high | 337 | `KeysForProfile` does `File.ReadAllText` + `Deserialize` twice per frame |
| M18 | high | 3565 | Wizard prompt names keys it ignores; on Mia's profile **none** work |
| M19 | med | 2038 | CALIBRATE + F8 unguarded for non-Tom, and the flash lies |
| M20 | med | 59 | `KeyLabel` renders `Kp0`–`Kp3` as control characters |
| M21 | med | 3934 | Results + Stats label columns with keys not in the layout |
| M22 | med | 1913 | CUSTOM tab shows a level it will silently ignore on non-OJN songs |
| M23 | med | 2027 | The custom-level modal is click-through and wheel-through |
| M24 | med | 570 | Duo level seed sticks to every later song; Esc keeps every change |
| M25 | med | 574 | Player 2 cannot touch the two-player setup screen |
| M26 | med | 1119 | `DuoSelfTestOne` tests a preparation path the game no longer runs |
| M27 | med | 2018 | Wheel only scrolls the song list; Stats charts 9+ unreachable |
| M28 | med | 2245 | Kid ←/→ cycles four tabs; the footer promises three |
| M29 | med | 3723 | `LoadDuoRaces()` re-reads history from disk every frame |
| M30 | med | 3831 | `DrawResults` redraws a frozen report — up to 4000 `DrawRect`/frame |
| M31 | med | 1909 | `DrawMenu` rebuilds every row's slot/badges/labels per frame |
| M32 | med | 4460 | Pause overlay re-shapes ~48 key hints per frame at 1000 fps |
| M33 | med | 470 | OJN cache bounded by entry count, not bytes; no dispose on evict |
| M34 | low | 337 | Profile card says "F1 to change"; F1 does nothing in `State.Profile` |
| M35 | low | 4081 | `CalibrationRow` pinned to row indices that already drifted once |
| M36 | low | 2730 | Adult footer documents none of the list navigation |
| M37 | low | 27 | `LayoutFor`/`DuoRightKeysFor` allocate on the input path |
| M38 | low | 863 | `FitWindowToScreen` can position the window off-screen |

*(38 rows; M1–M18 are the ones worth doing first.)*

### Lane `duo` — DuoSession.cs + Core/DuoChart.cs (8)

D1 `DuoChart.Thin` hardcoded to 3 lanes · D2 legend is a 3-way hardcode under a 5-way feature ·
D3 `ToLanes` needs origin/dropped out-params · D4 ~20 string allocations per frame at 1000 fps ·
D5 `SkinCol` sends every lane ≥2 to column 6 · D6 the 7→N fold is a flat arithmetic squeeze ·
D7 `DrawSpine` draws fixed-size text into a scaled width · D8 duo combo hardcodes `84f`.

### Lane `session` — GameSession.cs (4)

S1 note textures indexed off the fixed 7-key palette · S2 the solo playfield never names Mia's
keys · S3 the combo glyph overflows narrow fields · S4 `Accent()` parses hex colour strings
~10× per frame.

### Lane `core` — Core/** (except DuoChart) + tests/** (4)

C1 `RunSummary` has no key count · C2 `DuoRunSummary` stores the dead handicap fields and
disagrees with the results screen about what a draw is · C3 `StatsAggregator` keeps its own
7-key label array · C4 `DuoChartTests` has zero coverage of `ToLanes` at 4/5/6.

---

## Cross-lane splits

| Finding | main | duo | core |
|---|---|---|---|
| Keysound loss at 3-6 keys | M1 (rebuild the context in `BeginSession`) | D3 (`ToLanes` out-params) | — |
| Per-width note colours | — | D5 (`SkinCol`) | — (+ S1 owns the `SkinAssets` table) |
| Key count in history | M13 (write + read sites) | — | C1 (`RunSummary.Keys`) |
| Duo race honesty | M11 (pass the real values) | — | C2 (schema 2 + `DrawEpsilon`) |
| Per-column labels | M21 (both screens) | — | C3 (`StatsAggregator`) |

Totals: **main 38 · duo 8 · session 4 · core 4 = 54 items**, from 50 distinct findings.

---

## Notes for the implementers

- **Nothing here touches the LOCKED set.** Judgement semantics, the pitch-black uniform lanes,
  the one-colour hold notes, the gauge position, the FPS caps and the full-combo ruling are all
  untouched. S1's per-width colour table is **byte-identical at 7 keys**, so the classic O2Jam
  colouring is preserved rather than changed.
- **Nothing here undoes RECENT WORK.** The 3-7 layouts stay exactly as specified; M4 only stops
  Mia's *solo* hands leaving the numpad above 3 keys, which is what the comment on `Main.cs:36-37`
  already claims happens. Player 2 stays numpad-only at every width. Scroll-rate-scales-with-height,
  the 4px line + 6px gap + recessed console, the clickable header, machine-wide calibration and
  the denylist are all left alone (M3 *strengthens* the denylist rather than replacing it).
- **`reports/shots_720/` is stale** — regenerate it after the header fix (M6); it predates the
  profile chip, both header buttons, the search box and the CUSTOM tab.
- **M6 and M7 share one mechanism.** Do them together: the reverse-scanned `_zones` list is what
  makes record-while-drawing correct, and it is the same list M15's cursor test reads.
