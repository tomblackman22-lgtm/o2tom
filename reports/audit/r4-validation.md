# Audit round 4 — final validation

Date: 2026-08-04
Build under test: working tree after the round-4 implementation lanes (core / session / duo / main),
plus the two fixes made during this validation pass (F1, F2 below).

Result: **ALL 11 STEPS PASS.** Two real defects were found by this pass and fixed; both are covered
by new automated checks so they cannot come back silently.

---

## Step-by-step

| # | Step | Verdict | Evidence |
|---|------|---------|----------|
| 1 | BUILD | **PASS** | `Build succeeded. 0 Warning(s) 0 Error(s)`. Run three times (baseline, after F1, after F2). Never silenced — full output captured each time, and the emitted `O2Tom.dll` timestamp was checked against the source timestamps to prove the binary under test was not stale. |
| 2 | TESTS | **PASS — 118/118** | `Passed! Failed: 0, Passed: 118, Skipped: 0, Total: 118`. The brief expected 99; round 4 added 19 (per-width fold table sweep 3-7, source-chart immutability, wider-keeps-more refinement chain, 5-key `Thin` lane coverage, history key-width separation, schema-1 legacy load, duo draw-epsilon, matched-level). Re-run after F1 and F2: still 118/118. |
| 3 | `-- --smoke` | **PASS** | `SMOKE PASS`; 4 checks — perfect-play and full-miss over `basic.o2t.json` (160 COOL / 160 MISS, life 0) and `mixed.o2t.json` (293 COOL / 288 MISS, life 0). |
| 4 | `-- --autotest` | **PASS (σ 2.56 ms < 10 ms)** | `AUTOTEST OK: judged 59, cool 59, combo 59, clock σ 2.56 ms`. Earlier run in the same pass measured σ 1.92 ms — both comfortably inside the 10 ms budget. |
| 5 | `-- --autotest-ojn` | **PASS — 217/217** | `AUTOTEST OK: judged 217, cool 217, combo 217, clock σ 0.00 ms`. |
| 6 | `-- --autotest-duo` | **PASS** | `DUO SELFTEST OK`; 152 `ok` lines, 0 `FAIL`. Sweeps every p1×p2 width pairing in {3..7} at three level pairs through the REAL `BuildDuoCharts` path, asserting no note lands in a lane its player has no key for, plus the gap floor per side, plus both autoplay sides. |
| 7 | `-- --autotest-input` | **PASS** | `INPUT SELFTEST OK`; 89 checks, 0 `FAIL` (87 before this pass + 2 new from F2). Covers menu keys, in-song keys, widths 3-7 driven through the real profile picker, all 25 duo width pairings for key collisions, Settings / Theme Studio / duo level screen open-adjust-close, the machine calibration lock on mia and duo, and the mouse (SETTINGS, profile chip, wheel, modal click-swallowing). |
| 8 | `-- --shots` + `-- --shots-duo`, images read | **PASS** | Both tours completed (`SHOTS DONE`, `DUO SHOTS DONE`). All seven required images read as images and checked against the locked visual contract — see the pixel audit below. Regenerated and re-read after F2. |
| 9 | This report | **PASS** | `C:/Users/you/o2tom/reports/audit/r4-validation.md` |
| 10 | Commit | **PASS** | See "Checkpoint" below. |
| 11 | `r4-IMPROVEMENTS.md` | **PASS** | `C:/Users/you/o2tom/reports/audit/r4-IMPROVEMENTS.md` — plain English, no file paths, no jargon. |

---

## Fixes made during this pass

### F1 — the in-song duo spine advertised two hotkeys that no longer exist

`client/src/Game/DuoSession.cs:673-676` printed `F4 keys · F3 level {N}`, read live from
`Settings.DuoPlayer2Level`. Round 4 deleted the F3/F4 handlers from `Main.cs` (they wrote settings
that nothing shaping a race had read since the pre-match level screen took over), so that row was
telling both players, mid-song, to press two dead keys — and quoting a number that no longer
described anything. The round-4 implementation log flagged this twice (items 61, 70) and skipped it
both times as another lane's file.

Fixed properly rather than deleted:

- `DuoSession` gained optional `leftLevel` / `rightLevel` constructor parameters and now formats the
  row **once**, in the constructor, as `LEVEL {p1} · {p2}` — the levels the two charts were actually
  built at. A side with no rating prints `—`; if neither side has one the row is not drawn at all,
  so an unrated song can never show a fabricated level.
- `Main.cs` passes `_raceP1Level` / `_raceP2Level`, the values `BuildDuoCharts` recorded when it
  built the charts. These are the same numbers the results screen and the race history already use,
  so the in-song spine, the results screen and the saved record now cannot disagree.
- Moving the row from a per-frame settings read to a build-once string also removes a comparison and
  a potential `$"..."` allocation from a draw path that runs at the 1000 fps in-song cap.
- `Settings.DuoPlayer2Level` and `Settings.DuoPlayer1SevenKey` were the last two dead fields; that
  caption was the only remaining reader. Both are now **deleted**, with a comment in their place
  pointing at the live values (`DuoChartLevel1/2`, `KeyCount`/`DuoPlayer2Keys`). An older settings
  file carrying the two keys still loads — unmapped JSON members are ignored by default.

Evidence: `reports/shots/duo_play.png` now reads `LEVEL 20 · 3` under the SPEED row, matching
`TOM 6K Lv20 (101 notes) vs MIA 3K Lv3 (80 notes)` on `reports/shots/duo_results.png`.

### F2 — the theme studio dock sliced CALIBRATE in half (**a round-4 regression**)

Caught by the pixel pass, not by any test. The round-4 header work made CALIBRATE / SETTINGS / the
profile chip permanent top-right furniture, but the theme studio dock is an opaque 360 px panel down
the right edge and is drawn *after* the menu. The header buttons sit underneath it, so the dock cut
the word "CALIBRATE" clean through the middle, and the stub still showing was a live-looking target
that does nothing — the dock swallows the click.

Confirmed as a regression, not a pre-existing wart, by extracting the committed `studio.png` from
`HEAD` and reading it side by side: at HEAD that corner is empty.

Fixed in `Main.cs`: while the dock is open the three header buttons are not drawn at all and their
hit rects are cleared, and the search field anchors to the dock edge instead of the button edge.
This follows the precedent already in the same function, where the footer key legend stands down for
the dock with the comment "a clipped legend reads as broken".

Two new `--autotest-input` checks lock it in:

- `ok the studio dock hides the header buttons rather than clipping them`
- `ok closing the studio brings the header buttons back`

The second matters as much as the first: it is what stops a future "fix" from hiding the buttons
permanently.

---

## Pixel audit (step 8)

All seven required images read as images. Every item of the locked visual contract confirmed present.

| Image | Confirmed |
|-------|-----------|
| `game_default.png` | Pitch-black **uniform** lanes, no lane backlight anywhere. Bright judgement line, clear gap, recessed key console below it — notes vanish at the line, none drawn past it. Life gauge is the vertical bar to the **right** of the solo field. Left panel (judgement counts, accuracy, pills, timing), right panel (score, jam, density, BPM). `fps 1000`. No overlap, nothing clipped. |
| `menu.png` | Header intact: wordmark, EX/NX/HX/CUSTOM tabs, search field, **CALIBRATE (F8), SETTINGS (F1), TOM chip (P)** all fully drawn and separated. 718 songs, detail pane with cover/density/metadata/best. Full footer legend on three rows. No overlap. |
| `results.png` | Accuracy, grade S+, density with hit-error overlay, EARLY/LATE, session line, judgement counts, score, per-column bars labelled **S D F SPACE J K L** — the width actually played. Nothing clipped. |
| `studio.png` | **Post-F2**: dock clean down the right edge, live "234 COOL" specimen, no half-word under it. Matches HEAD's clean look. |
| `profile.png` | Three cards — TOM (7 keys), MIA (3 keys, unicorn), 2 PLAYER (`grown-up: S D F J K L` / `you: NUMPAD 4 5 6`, `2 races · TOM 2 — 0 MIA`). Key counts named per card. |
| `duo_play.png` | Two sides, VS spine between them. TOM 6 lanes with legend `S D F J K L`; MIA 3 lanes with `NUMPAD 4 5 6` — each side names only its own keys. Spine: title, accuracy bar, `6K 101 · 3K 80 notes`, SPEED, **`LEVEL 20 · 3`**. Both sides pitch-black uniform, own judgement line + console, blue/pink identity. |
| `duo_results.png` | `IT'S A DRAW!` at equal accuracy, `TOM 6K Lv20 (101 notes) vs MIA 3K Lv3 (80 notes)`, `different difficulties — accuracy, not notes, decides`, both cards, running tally. |

### One thing that looked wrong and is not

`duo_results.png` shows `IT'S A DRAW!` while the tally beneath reads `TOM 2 — 0 MIA`, which looks
like draws being banked as Tom wins. Checked against the actual record
(`AppData/Roaming/Godot/app_userdata/o2Tom/history_duo.jsonl`): the two logged races are genuine wins
(63.5% vs 35.2%, and 74.9% vs 0%), and the draw on screen is an **autoplay demo**, which `SaveDuoRun`
never records. The screen is correct. Noted here so the next reader does not re-investigate it.

### Known-benign console noise (both pre-existing, both intentional)

- `WARNING: N ObjectDB instances were leaked at exit` on headless autotest exits. Already recorded in
  `r3-validation.md`; a Godot shutdown-order artefact, not a gameplay leak.
- A block of `ERROR: Drawing is only allowed inside this node's _draw()` during `--autotest-input`.
  The mouse checks deliberately call `_Draw()` outside a frame to populate the click-zone list; the
  engine refuses the draw *commands* but the zones and hit rects are still recorded, which is all the
  test needs. The test prints its own warning line immediately before it
  (`(headless: the ERROR lines from the next few layout passes are expected)`), updated in this pass
  from "next two" to "next few" because F2's checks add a third and fourth layout pass.

---

## Checkpoint

Committed as `Audit round 4: implemented verified findings` on `master`, covering the four
implementation lanes (core, session, duo, main), the new `KeyLayout` module, the expanded test suite,
the regenerated screenshots, the eight round-4 audit documents, and the two fixes above.
