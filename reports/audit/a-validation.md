# Deep dive A — final validation

Run on 4–5 Aug 2026 against the working tree produced by the twelve implementation lanes
(`reports/audit/a-implementation-log.md`), immediately before the checkpoint commit.

Every step below was run in the order the brief specifies. **No step failed, so no fix was
needed and no step had to be re-run.** Raw logs were written to disk before being read.

| # | Step | Result | Evidence |
|---|------|--------|----------|
| 1 | BUILD | **PASS** | `Build succeeded. 0 Warning(s) 0 Error(s)` — unsilenced, no `-nowarn`, no output redirect |
| 2 | TESTS | **PASS** | `Passed! Failed: 0, Passed: 128, Skipped: 0, Total: 128` — **128/128** (was 118; +10 this round) |
| 3 | `-- --smoke` | **PASS** | `SMOKE PASS` — 4 scenarios, perfect-play and full-miss over both fixture charts |
| 4 | `-- --autotest` | **PASS** | `AUTOTEST OK: judged 56, cool 56, combo 56, clock σ 2.52 ms` — **σ 2.52 ms, well under the 10 ms ceiling** |
| 5 | `-- --autotest-ojn` | **PASS** | `AUTOTEST OK: judged 217, cool 217, combo 217, clock σ 0.00 ms` — **217/217** |
| 6 | `-- --autotest-duo` | **PASS** | `DUO SELFTEST OK` — 152 `ok` lines, 0 `FAIL`: all 25 width pairings × 2 players, plus autoplay both sides |
| 7 | `-- --autotest-input` | **PASS** | `INPUT SELFTEST OK` — 88 `ok` lines, 0 `FAIL` |
| 8 | `-- --shots` + `-- --shots-duo` | **PASS** | 12 + 3 frames captured, **zero `DUPLICATE` lines**, all 15 PNGs written fresh (23:58:46–23:59:23) |
| 9 | this report | **PASS** | you are reading it |
| 10 | checkpoint commit | **PASS** | see below |
| 11 | `a-IMPROVEMENTS.md` | **PASS** | written for Tom, no paths, no jargon |

---

## 1 · Build

```
powershell $env:PATH="$env:LOCALAPPDATA\Microsoft\dotnet;"+$env:PATH; ...
dotnet build C:/Users/you/o2tom/client/O2Tom.csproj -v q --nologo

Build succeeded.
    0 Warning(s)
    0 Error(s)
```

The build was **not** silenced — `-v q` suppresses per-project chatter, not diagnostics; a warning
or error still prints and still increments the counters shown above.

Staleness was checked rather than assumed, because a no-op incremental build looks identical to a
successful one:

| | timestamp |
|---|---|
| newest source file (`client/src/Game/KeysoundBank.cs`) | 04/08/2026 **23:45:20** |
| built `O2Tom.dll` | 04/08/2026 **23:45:31** |

The binary post-dates every source file, so all twelve lanes' edits are compiled in and every step
below tested a fresh binary.

## 2 · Tests — 128/128

```
dotnet test C:/Users/you/o2tom/tests/o2Tom.Core.Tests.csproj -v q --nologo
Passed!  - Failed: 0, Passed: 128, Skipped: 0, Total: 128, Duration: 33 ms
```

**118 → 128.** The ten new cases come from four lanes and each one locks a documented rule that
previously had no assertion behind it:

| file | new cases | what they lock |
|---|---|---|
| `tests/ScoreStateTests.cs` | **+4** | life clamps at FULL (§3.4); MISS resets the COOL/pill streak (§3.3); a plain GOOD scores +100 (§4); `TotalJams` counts every jam earned even after the chain resets |
| `tests/OjnTests.cs` | **+3** | one `[Theory]` × 3 `[InlineData]` — an impossible length in the M30 payload, the OMC WAV chunk and the OMC header `fileSize` is rejected, not allocated |
| `tests/JudgeEngineTests.cs` | **+2** | a tap queued behind a held long note MISSes on time, not when the hold ends; a too-late press does not consume the note and cannot charge a MISS (§1.4) |
| `tests/GradeAndDensityTests.cs` | **+1** | the accuracy trend is capped at 400 buckets but keeps its shape, however long the history gets |
| `tests/PlayLogTests.cs` | 0 | rewritten, not extended — the legacy case now builds its record directly so the reader assertion survives the deletion of `HitRecorder.ToJson` |

4 + 3 + 2 + 1 = 10, and 118 + 10 = 128. The count reconciles.

**Additionally — the charter tooling has tests for the first time.** `charter/**` has never been
covered by anything; the `charter` lane added `charter/tests/test_analyze_history.py`:

```
python -m pytest charter/tests -q
.........                    [100%]
9 passed in 0.40s
```

Nine cases: chart grouping across both history schemas, width defaults, profile discovery, the
lane-fold round trip, zero-data `worst_columns`, and every generated drill validated at all five
key widths. These are **not** part of the 128 and are not run by the `dotnet test` command in the
brief; they are recorded here so the number is not lost.

## 3 · `-- --smoke`

```
audio similarity index: 714 songs
  ok perfect-play res://charts/basic.o2t.json: 160 COOL, 6 jams, score 36350
  ok full-miss    res://charts/basic.o2t.json: 160 MISS, life 0
  ok perfect-play res://charts/mixed.o2t.json: 293 COOL, 11 jams, score 74330
  ok full-miss    res://charts/mixed.o2t.json: 288 MISS, life 0
SMOKE PASS
```

The similarity index reports **714 songs** — up from 694 before this round, which is the `charter`
lane's OMC/OJM decoder fix landing in the client's own startup path. The 20 songs that were
previously unindexed are exactly the 19 OMC and 1 OJM containers it repaired.

## 4 · `-- --autotest` — clock σ 2.52 ms

```
AUTOTEST OK: judged 56, cool 56, combo 56, clock σ 2.52 ms
```

**σ = 2.52 ms, ceiling 10 ms — PASS with ~4× headroom.** Every judged note is COOL and the combo
equals the judged count, which is the full-count ruling (§3.1) still holding.

The audio lane changed two things that feed this number and neither hurt it: `AudioClock` now
counts resyncs separately (`SnapCount`) instead of folding a 50 ms+ snap into the drift statistic,
and `project.godot` dropped `driver/output_latency` from Godot's default 15 to 10.

## 5 · `-- --autotest-ojn` — 217/217

```
ojn cache: 1 songs, 8 MB resident
AUTOTEST OK: judged 217, cool 217, combo 217, clock σ 0.00 ms
```

**217/217, exactly the expected count.** This is the path that exercises the real OJN/OJM
pipeline, so it is also the check that the `core` lane's three new bounds clamps in `OjmParser`
did not reject a *valid* file while hardening against corrupt ones. They did not.

## 6 · `-- --autotest-duo`

`DUO SELFTEST OK` — **152 `ok` lines, 0 `FAIL`.** Coverage:

- all **25** left×right width pairings (3–7 vs 3–7), each verified for both players
- per pairing: the correct COOL count, 0 MISS, the expected score, and the combo equal to the count
- both autoplay sides
- chart integrity per side: non-empty, no note outside its own lane count, the right number of
  distinct lanes, and no note pair closer than the width's minimum gap

Sample of the tail:

```
  ok 7v3K/L60v1 TOM: 229/229 COOL, 0 MISS, score 55160, combo 229
  ok 7v3K/L60v1 MIA:   79/79 COOL, 0 MISS, score 16670, combo 79
  ok autoplay TOM: judged 229, 0 MISS, combo 229
  ok autoplay MIA: judged  79, 0 MISS, combo 79
DUO SELFTEST OK
```

Mia's side scores identically at every one of Tom's widths, which is the point of the fold: her
3-key chart is derived from the same song and does not change when he changes width.

## 7 · `-- --autotest-input`

`INPUT SELFTEST OK` — **88 `ok` lines, 0 `FAIL`.** What it covers, and what it proves this round:

| group | checks |
|---|---|
| search | Ctrl+F opens, typing does not fire shortcuts, the character reaches the query, Escape closes *and* clears, a shortcut works again after, Ctrl+F works a **second** time — for tom, duo and mia |
| **kid denylist** | `[mia] A cannot start autoplay`, `[mia] V cannot hide the whole library`, and `[mia] C opens custom level` — the denylist still denies exactly two and still permits everything else |
| key widths | the picker sets 3/4/5/6/7 keys and each width really is that many **distinct** keys, for tom and for mia, and the count clamps at 7 |
| duo widths | all 25 pairings are collision-free (no key serves both players) |
| in-song | ↓/↑ move volume, the change **reaches the audio bus** (−8.9 dB → −28.0 dB), `=` raises scroll speed, Ctrl pauses, volume still adjusts while paused |
| screens | settings / theme studio / duo level screen each open, change a value, and Escape both restores and closes |
| **machine-wide calibration** | `[mia] no settings row can change the machine calibration`, same for duo |
| mouse | SETTINGS opens settings, the profile chip opens the picker, the wheel moves the list, a click *behind* the custom-level box cannot start a song, the studio dock hides the header buttons rather than clipping them, and closing it brings them back |

**Known, pre-existing noise:** this run emits 1,315 `ERROR: Drawing is only allowed inside this
node's _draw()` lines. The harness itself prints `(headless: the ERROR lines from the next few
layout passes are expected)` immediately before them — the mouse checks drive a layout pass by
calling `_Draw()` outside a draw notification so the hit rectangles get populated; the geometry is
computed, only the paint is refused. This was 1,314 lines before this round's changes
(`split-verification.md` line 137), so the one extra line is the one extra check, not a regression.

## 8 · Screenshot tours — no DUPLICATE frames

```
-- --shots        SHOT menu, profile, studio, game_o2classic, game_neon, game_aurora,
                  game_glass, game_minimal, game_ez2red, game_rgb, game_default, results
                  SHOTS DONE
-- --shots-duo    SHOT profile_duo, duo_play, duo_results
                  DUO SHOTS DONE
```

**Zero `DUPLICATE` lines in either tour**, so every frame advanced and the captures are admissible
evidence. All 15 PNGs were rewritten in this run (23:58:46 → 23:59:23) — verified by file
timestamp, not by trusting the log.

### The seven required frames, read as images

**`menu.png`** — 722 songs, difficulty tabs, search field, CALIBRATE / SETTINGS / TOM header
chips, cover art, density sparkline, and the metadata column (BPM 130, 2:03, 1580 notes, level 28,
best C, 79.4%, max combo 1127, 1 play). The shortcut grid runs three clean rows across the footer.
No overlap, no clipping, no truncated label anywhere. The Korean and mixed-script titles
(`만인에 미디어`, `천명아`, `?따쉘`) render inside their rows.

**`game_default.png`** — checked against the LOCKED list line by line:

| locked rule | frame |
|---|---|
| pitch-black uniform lanes | ✅ lanes are `#000`, identical across all seven, dividers are hairlines |
| no lane backlight | ✅ — and confirmed in source: `GameSession.cs:428` reads *"key beams REMOVED (Tom's rule): no lane backlight on keypress"*. The only light near the floor is the hit burst at the judge line, which is the sanctioned press feedback |
| hue-cycling accent | ✅ pink at the captured instant |
| combo shows the FULL count | ✅ **COOL 49, combo 49** — no −1 |
| note colours classic per width | ✅ the two visible notes sit in columns 3 and 7, both white — correct for a 7-key layout |
| notes vanish at the line | ✅ nothing is drawn below the judge line |
| hit structure | ✅ zoomed to 2×: bright 4 px line, a gap, then the recessed console strip |
| life gauge right of the field | ✅ 28-segment bar immediately right of column 7, with the accent rail outside it |

The gauge reads pink rather than the new green because the tour runs in **practice** gauge mode
(`results.png` records `gauge practice`), and practice deliberately draws in the profile accent.
The `session` lane's new healthy/warning luminance split (`#57E389` → `#2FA85E`) applies to the
normal gauge and is simply not the mode on screen.

**`results.png`** — 100.00% S+, judgement table, score 10470, max combo 51, jam ×2, the timing
block, and the session line `judge beat · gauge practice · speed 4.00× · offset +33.3 ms`.
**COOL 51 / MAX COMBO 51** — full count again. PER COLUMN lists **S D F SPACE J K L**, which is
the exact locked 7-key layout, and the bars now sit on a visible track in the profile signal colour
(the `main-results` lane's contrast fix) instead of the old 1.77:1 grey. Nothing overlaps.

**`studio.png`** — the dock occupies the right column, the song list has been re-laid to the
narrower width rather than clipped, and the header chips are **hidden** (not overdrawn) — the
behaviour the input self-test asserts in both directions. Eleven live rows, three preset slots, and
the live preview renders `234 COOL` in Gold Dynasty. That preview is itself evidence for the
`charter` lane's fix: `o2classic` used to point at style 82 and now points at 0, the Georgia gold
italic it always claimed to be.

**`profile.png`** — three cards. TOM (`rgb · full stats`, `7 keys`), MIA (`unicorns · gentle ·
never lose`, `3 keys`), 2 PLAYER (`grown-up: S D F J K L`, `you: NUMPAD 4 5 6`, `2 races · TOM
2 — 0 MIA`). The duo card states the numpad-only rule for player 2 on its face. No clipping.

**`duo_play.png`** — TOM on the left at 6 keys labelled **S D F J K L**, MIA on the right at 3 keys
labelled **NUMPAD 4 5 6**. Both are exactly the locked layouts. Each field is pitch black with its
own accent (blue / pink), each has its own floor line and console, and the shared spine carries the
song, the two life bars, the note counts, both speeds and both levels. The `duo` lane's contrast
work is visible: the spine rows are legible at the raised micro size, and player 1's accent band
sits in the green→blue arc so it cannot read as Mia's pink.

**`duo_results.png`** — `IT'S A DRAW!` over `testsong · TOM 6K Lv20 (100 notes) vs MIA 3K Lv3
(79 notes)` and the explanatory line *different difficulties — accuracy, not notes, decides*. Both
players hit 100.0%, so a draw is correct even though Tom's raw score is 400 to Mia's 200. Tom's
card carries the stat rows; Mia's carries `AMAZING!`, three stars and `you hit 1 in a row!` at the
`main-duo` lane's new 15 px kid size. The head-to-head line reads `TOM 2 — 0 MIA · last 5: T T`,
which is the `WonBy` tally — a draw now counts for nobody, and this frame is a draw, so the record
did not move.

**No regression against any LOCKED item, and no overlapping or clipped text in any of the seven.**

---

## Noticed but not a failure

**Headless exits still report leaked ObjectDB instances.** `--autotest` leaks 2 and
`--autotest-ojn` leaks 114. This is pre-existing and already on the record in `r3-correctness.md`
§6, `r3-validation.md`, `r4-validation.md` and `split-verification.md` — nothing is freed on quit
and the operating system reclaims it at process exit.

The **count** on the OJN path changed this round, and the arithmetic explains it exactly: the
`audio` lane raised the keysound pools from 16 + 48 to 48 + 64 voices, and 48 + 64 + 2 = 114. So
the leak did not get worse in kind, it got bigger in proportion to a deliberate pool increase. It
has no effect on a real session, which holds one bank at a time and frees it on song exit.

## Cross-file work the lanes deliberately left behind

Each lane owned a file set, so several fixes landed as a half. These are **recorded, not fixed** —
this step is validation and a checkpoint, every gate is green, and none of these is a defect that
the green gates are hiding. They are the natural first items for the next round:

1. `Main.Results.cs:121` still prints `score.JamCount` where `core` added the never-reset
   `TotalJams`. The history log is now right and the results screen is not, for the one case of a
   run that ends on a miss.
2. `GameSession.Draw(CanvasItem, Font)` is a dead overload kept alive only by `Main.cs:1553`.
   Switch the call site, then delete it.
3. `AudioClock.SnapCount` is counted but never displayed — the M0 readout and a results-screen
   "audio resync ×N" are still to be added.
4. `KeysoundBank.Play` now takes a pan argument, but nothing passes one, so every voice still
   routes to centre and the OJN pan nibble still cannot reach the speakers.
5. `SkinAssets.LoadFromDir` still reads the combo style by index; `charter/make_skins.py` now also
   writes `comboStyleName`, and the name lookup has not been added.
6. `_rowHeight` / `_rowFirst` / `_tabRects` are confirmed write-only but are assigned in
   `Main.Menu.cs`, so they are marked DEAD in place rather than deleted.
7. `README.md` was outside the docs lane's ownership and did not get the treatment the other five
   documents did.

## Repo hygiene applied before the commit

`git add -A` would have committed Python bytecode. `__pycache__/` was added to `.gitignore` and the
two tracked `.pyc` files were untracked — the same direction as the previous two commits, which
stopped committing build output. Nothing else about what gets staged was altered.

The 694 old `reports/fingerprints/*.npy` files are replaced by 714 new `*.v2.npy` files. That is
the `charter` lane's verified fix landing: the cache now carries a schema version and a hash of the
resolved path, so two song packs holding the same `o2ma100.ojn` can no longer share one vector.
1.1 MB total.

## Checkpoint commit

Committed on `master` with the subject `Deep dive A: implemented verified findings`, a body listing
all twelve lanes, and the required co-author trailer as the last line.
