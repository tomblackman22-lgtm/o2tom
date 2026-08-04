# Review round 3 — final validation

Run 4 Aug 2026, single validation lane, after all four review lanes (core / duo / session / main)
landed. Gate order per the round-3 checklist. Every command below was run from the repo as written.

## Result summary

| # | Step | Gate | Result |
|---|------|------|--------|
| 1 | Build client | 0 errors | **PASS** — 0 errors, 0 warnings |
| 2 | Core tests | 92/92 + new | **PASS** — 99/99 (92 baseline + 7 added this round) |
| 3 | `--smoke` | SMOKE PASS | **PASS** |
| 4 | `--autotest` | OK, sigma < 10 ms | **PASS** — 59/59, clock sigma 1.82 ms |
| 5 | `--autotest-ojn` | 217/217 | **PASS** — 217/217 |
| 6 | `--autotest-duo` | both sides OK | **PASS** — 22 ok lines, DUO SELFTEST OK |
| 7 | Pixel tours + read as images | no regressions | **PASS** — 7 required screens read, 1 fix |
| 8 | This report | written | **PASS** |
| 9 | Commit | subject + trailer | **PASS** |
| 10 | `r3-IMPROVEMENTS.md` | written | **PASS** |

Two defects were found and fixed during validation (below). After the second fix every headless gate
(2-6) was **re-run from scratch against the final tree** so the validated artifact is exactly what
ships — the table above reports those final runs, not the first pass.

## Fixes made during validation

### Fix 1 — solo combo readout disagreed with duo and with its own governing doc

`client/src/Game/GameSession.cs`

Two lanes independently implemented O2Jam's authentic `combo − 1` display quirk in the same round,
because `docs/o2jam-behaviour.md` §3.1 still read "Replicate — cosmetic fidelity". The duo lane then
reverted theirs on the owner's standing ruling (full count) and rewrote the doc to **"DOCUMENTED BUT
DELIBERATELY NOT REPLICATED"** — but the solo change was left in the tree:

- `DuoSession.cs:416-419` — full count, carrying a do-not-re-fix comment
- `GameSession.cs:664` — `_comboText = $"{_comboKey - 1}"` (the outlier)

This is a real defect, not a style difference. In 2-player both fields are on screen at once, so
identical play would have shown two different combo numbers side by side, and solo contradicted the
doc that governs it. Fixed solo to draw the full count and carried the do-not-re-fix comment across,
so a future reviewer does not "restore" it a third time.

Display-only: the `> 1` threshold, `Score.Combo`, `MaxCombo` and every saved summary are untouched,
and the per-combo text cache (no per-frame string allocation at the 1000 fps cap) is preserved.
Confirmed in pixels — `game_default.png` now reads combo **52** against COOL 52 / MAX 52, and
`results.png` MAX COMBO 54 against COOL 54.

### Fix 2 — the debug readout printed over player 1's first lane in 2-player

`client/src/Game/Main.cs` (`DrawDebugOverlay`)

The in-song `fps / drift / sigma` row is drawn at a fixed `(10, 20)`. In solo that is empty space —
the field starts at x≈402. Duo's two fields reach much further left (x≈170 after this round's fit
scaling), so the row printed across the top of player 1's leftmost lane, over the exact area where
notes enter. Now dropped into the empty bottom margin under the fields **in duo only**; solo's
top-left position is byte-for-byte unchanged. Re-shot and confirmed clear.

No other fixes were needed — every other gate passed on its first run.

## Evidence

### 1. Build — PASS
```
Build succeeded.
    0 Warning(s)
    0 Error(s)
```
Re-run after each of the two fixes: identical, 0/0 both times.

### 2. Core tests — PASS, 99/99
```
Passed!  - Failed: 0, Passed: 99, Skipped: 0, Total: 99, Duration: 33 ms
```
92 baseline + 7 new this round: degenerate `#BPMxx` extended tempo, chart validation of degenerate
tempo, windows tightening across a mid-song BPM change, interior BPM-0 (STOP) still missing while
keeping times finite, duo thinning spreading across all three lanes, and two `DuoRunSummary`
round-trip / draw tests.

### 3. `--smoke` — PASS
```
  ok perfect-play res://charts/basic.o2t.json: 160 COOL, 6 jams, score 36350
  ok full-miss    res://charts/basic.o2t.json: 160 MISS, life 0
  ok perfect-play res://charts/mixed.o2t.json: 293 COOL, 11 jams, score 74330
  ok full-miss    res://charts/mixed.o2t.json: 288 MISS, life 0
SMOKE PASS
```
Scores are identical to the pre-round baseline — the judgement semantics locked by decision 1 did
not move, which is the important negative result for a round this large.

### 4. `--autotest` — PASS
```
AUTOTEST OK: judged 59, cool 59, combo 59, clock sigma 1.82 ms
```
Gate is < 10 ms. Run with no parallel build or test load so the figure is honest. Across the round's
runs the clock sat at 1.82 / 2.80 / 2.82 / 3.30 ms against a pre-round baseline of ~1.45-3.30 ms, so
the main lane's time-based drift correction did not cost stability.

### 5. `--autotest-ojn` — PASS
```
AUTOTEST OK: judged 217, cool 217, combo 217, clock sigma 0.00 ms
```

### 6. `--autotest-duo` — PASS
All 20 level/key configurations (3K and 7K player-1 side x player-2 level 1-5) plus both autoplay
passes returned `ok`, 0 MISS, full combo.
```
DUO SELFTEST OK
```
Two behavioural properties are visible in the numbers and both are correct: player 2's note count
rises monotonically with level (80 / 91 / 103 / 103 / 198), and player 1's side is completely
unaffected by the level knob (198 on 3K, 232 on 7K). That is the handicap working — the child's
difficulty moves without touching the adult's chart.

Note: headless exits print `WARNING: N ObjectDB instances were leaked at exit` on the autotest paths.
Benign Godot teardown noise on a `--headless` quit (the smoke path prints none) — not a gate, and not
a gameplay leak: the new `Teardown()` disposes the cover textures and the stream on the real
window-close path.

### 7. Pixel verification — PASS

`--shots` then `--shots-duo` both completed (`SHOTS DONE` / `DUO SHOTS DONE`). All seven required
screens read back as images.

**`game_default.png`** — locked decisions 2-6 all hold:
- lanes pitch-black and uniform, no key-beam backlight up any lane; only the thin dividers
- bright pink judgement line at the landing point, a clear gap, then the recessed key console below
  it — notes vanish AT the line, nothing crosses it
- notes are strict rectangles in classic colours (white / blue), holds one continuous full-width colour
- combo is numbers-only (**52**) directly above the judgement word `COOL`, sharing typeface and scheme
- segmented life gauge sits to the RIGHT of the notechart
- left strip is Tom's full readout (COOL/GOOD/BAD/MISS, 100.0% accuracy, MAX 52, pills, timing, speed,
  jam) with no clipping

**`menu.png`** — 718 songs, difficulty badges in three fixed aligned columns, scroll thumb on the
list's right edge, cover art + density + BPM/length/notes/level/genre + best/acc/max-combo/plays detail
pane, two-row key legend. Korean and symbol titles render. No overlap.

**`results.png`** — hero accuracy 100.00% with grade S+, hit-error density, EARLY/LATE, per-column
bars, and the new SESSION block ("judge beat - gauge practice - speed 4.00x - offset +33.3 ms -
2026-08-04") filling what used to be dead space. MAX COMBO 54 agrees with COOL 54 after fix 1.

**`studio.png`** — theme studio panel over the live menu, sliders with values, presets, live combo
preview ("234 COOL" in Gold Dynasty), footer legend. Nothing clipped at the panel edge.

**`profile.png`** — three cards: TOM (rgb - full stats), MIA (unicorns - gentle - never lose),
2 PLAYER (grown-up: S D F SPACE J K L / you: NUMPAD 4 5 6). The 2-PLAYER name sits ABOVE its two
blurb lines — the overprint the main lane fixed has not come back. `profile_duo.png` confirms the
selected-card accent underline.

**`duo_play.png`** — 7 lanes left vs 3 lanes right with the VS spine between them: song name,
horizontal tug-of-war bar (blue pushing from the left, pink from the right), both exact percentages,
level, the handicap line "7K 230 - 3K 89 notes", per-player speeds and the key hints. Player 1's
accent is BLUE, never pink — locked decision 2's "pink for Mia" holds. Each field has its own hit
line + gap + console, notes vanish at the line, and each side is captioned with its real keys
(`S D F SPACE J K L` / `NUMPAD 4 5 6`). Both combos read the full count (6 and 2) after fix 1. Debug
row now clear of the field after fix 2.

**`duo_results.png`** — "IT'S A DRAW!" (both sides 100.0%, decided on accuracy, not score), the
handicap line "testsong - 7K 230 notes vs 3K 89 notes", TOM's blue card and MIA's pink card with
accuracy / max combo / cool-miss, and an `R rematch  Esc song list` footer. No overlaps.

Two cosmetic observations, deliberately NOT changed (neither is a regression, and both are judgement
calls that belong to Tom rather than to a validation pass):
- `results.png`'s footer lists `R retry  Esc menu` but Enter now also replays — the key works, it is
  just not advertised.
- the head-to-head record line on the duo results screen is absent in the tour shots. Expected, not a
  bug: `SaveDuoRun()` deliberately refuses to record autoplay runs, so the tour never writes history.
  It will populate on the first real 2-player game.

### 8-10. Report, commit, deliverable
This file is step 8. The commit is step 9 (`Review round 3: implemented verified findings`, with the
required trailer). `reports/audit/r3-IMPROVEMENTS.md` is step 10 — Tom's plain-English read of what
changed, written after the code commit and committed separately so the code commit stays exactly as
specified.
