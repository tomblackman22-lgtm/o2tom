# a-verified — adversarial judge over 90 findings

Every claim below was checked against the file and line cited. Findings that could not be
reproduced, that duplicated a better-specified sibling, or whose fix was a redesign rather than a
change, are listed in **Killed** with the reason.

**66 survivors.** Verified 4 Aug 2026 against HEAD working tree.

Method: read each cited file/line; where a claim was measurable (chart contents, on-disk settings,
race history, generated jack rate, WCAG contrast, gallery indices) it was measured rather than
believed.

---

## Measured evidence gathered while judging

| Claim | Result |
|---|---|
| `library/testsong/*.o2t.json` bpm | **60.0927** — below the current 90 floor, so these files predate the octave guard. COOL window ±132.6 ms |
| Generated EX chart jack rate | **53 of 87 transitions (61%) same-column**; sequence opens `0,0,0,0,1,1,1,1,2,2,2,2`; column 5 unused in EX **and** HX |
| `history_duo.jsonl` on disk | 2 race lines, schema 1, `p1SevenKey` — read as `RunSummary` they yield `chartKey='%5\|EX\|7K'`, totalJudged 0, acc 0 |
| Per-profile `audioOffsetMs` | shared **33.30**, tom 33.30, mia 33.30, **duo 69.13** (+35.83 ms drift, on disk now) |
| `o2tom_settings_mia.json` songDirs | **`[]`** — a failed shared-file read leaves her list empty |
| `skins/neon/` contents | `note_gold.png`, no `note_yellow.png`; no `cool/good/bad/miss.png` |
| `reports/skin_samples.png` vs `make_skins.py` | 2 Aug 09:49 vs 3 Aug 21:36 — sheet is a design generation behind and cannot be regenerated |
| `ComboStyles.BuildGallery` | curated list is **25** entries (comment still says 000-023). Index 0 = `000 Gold Dynasty` (Georgia gold italic), index 16 = `016 Slime Clash` (lime/purple Consolas). Reconstructed matrix confirms index 25 = `025 Archivo · white`, index 41 = `041 Impact · magenta` |
| `Rail/RailFlipped/KeyBeam/Judgement/ComboDigits/ComboLabel/Grades/Logo/PanelTex/Background/BgColor/TierColors/JudgeLineColor/ComboAccent/HudAccent/LaneColors/LaneLive` | **0 consumers** outside `SkinAssets.cs` |
| `ThemeMix.Notes/Sidebar/…` writers | **0** — `ComponentSkin(x)` provably returns `Skin` always |
| `Key.N` in `client/src/Game/` | **0 hits** — HOW_TO_TEST's "N hot-swap theme" is dead |
| `mypy.ini` / `setup.cfg` / `pyproject.toml` | **none exist** — brief-v3.md:255 names a gate that was never set up |
| `_rowHeight` / `_rowFirst` / `_tabRects` | written in `Main.Menu.cs`, **read nowhere**. `_listRect` IS read (`Main.Harness.cs:319`) |
| `LastClockJitterMs` | written `Main.Options.cs:416`, read nowhere |
| `UiKit.Panel` / `UiTokens.Slow` / `HitRecorder.Histogram/ColumnStats/ToJson` / `DuoChart.KeyCounts` / `DuoSession.GapForLevel` / `Main.Results.ColKeys` | all **0 references** across `client/src` **and** `tests` |
| `charter/o2jam_formats.py` OMC header | reads bits at `off+42`, chunk at `off+52`… no — at `off+48`. C# `OjmParser.ParseOmc` puts bitsPerSample at **+46** and chunkSize at **+52**. Confirmed wrong |

---

## Survivors, by impact

### HIGH

**1 · `core` — `client/src/Core/JudgeEngine.cs:153` — notes queued behind a held LN cannot MISS on time**
`Sweep`'s `Holding` branch checks only the LN tail then `break`s (line 141-154). `NextNote` returns
the held note, so every note behind it in that column is invisible to the sweep for the life of the
hold. open2jam runs `check_judgment` over every entity per frame. The pattern is real and preserved
(`OjnConverter.cs:90-96` warns "tap inside open LN"); it survives only at 7 keys because
`DuoChart.ToLanes` (`DuoChart.cs:107`) drops notes landing inside an active hold at 3-6.
*Fix:* in the `Holding` branch, before `break`, scan forward from `_cursor[col]+1`; for each
`NotJudged` note whose `CalculateHit` is `Missed`, `Apply(Miss)`, set `Done`/`HeadTier`, emit a
non-tail `JudgeEvent` with `DeltaMs = NaN`; stop at the first not-yet-missed note. Leave `NextNote`
alone so `Press` still refuses while held. Test: LN 1000→3000 col 2 + tap at 2000 col 2, press the
head, `Sweep(2300)` yields exactly one non-tail MISS.

**2 · `main-duo` — `client/src/Game/Main.Duo.cs:266` — race log and duo solo-history are the same file**
`DuoHistoryPath` = `user://history_duo.jsonl`, which is exactly what `Main.cs:547` mints for the duo
profile. Verified on Tom's disk: the two real races load as `RunSummary` with `chartKey='%5|EX|7K'` /
`'%E - XT [O2 HDMIX]|HX|7K'`, totalJudged 0, acc 0.0%, grade D. `LoadBests`, `OpenStats` (bound to an
ungated `T`), the kid star total and `PreviousBest` all read them.
*Fix:* `DuoHistoryPath => GlobalizePath("user://races_duo.jsonl")` + a one-shot `MigrateDuoHistory()`
from `_Ready` doing `File.Move` when the new name is absent (the old file can only hold races). Add a
`"kind":"run"`/`"kind":"race"` discriminator; each loader skips lines whose `kind` is present and
wrong (old lines have none and stay readable). Tests: `History_IgnoresDuoRaceLines`,
`DuoHistory_IgnoresSoloRunLines`, `Assert.NotEqual(HistoryPathFor("duo"), DuoHistoryPath)`.

**3 · `main-duo` — `client/src/Game/Main.Duo.cs:323` — race append has no torn-write guard**
Bare `File.AppendAllText`, unlike `PlayHistory.Append` (`PlayLog.cs:191`) which terminates a partial
final line first. A crash mid-write leaves a stump and the next race's JSON concatenates onto it, so
both lines become unparseable — two races lost instead of one.
*Fix:* add `Core/DuoHistory.cs` beside `PlayHistory` (`Append(path, race)` / `LoadAll(path)`), make
`PlayHistory.LastByteIsNotNewline` internal and reuse it. `Main.Duo.cs:311-327` calls
`DuoHistory.Append`; `LoadDuoRaces` becomes `DuoHistory.LoadAll`. Test:
`DuoHistory_RecoversFromTornFinalLine`, a copy of the existing `PlayLogTests` case whose absence on
the duo side is why the guard was never added.

**4 · `main-core` — `client/src/Game/Main.cs:1457` — one arrow key on the picker strips Mia's kid defaults**
`SetKeysForProfile` creates `new Settings()` when the profile has no file. `Settings.Load:280` applies
`ApplyMiaDefaults` **only** when the file did not exist, so the file this creates permanently loses
practice gauge (she can now FAIL), Unicorn Sparkle, combo scale 1.3, opacity 0.9. There is no reset
anywhere. The picker's own legend advertises ↑↓.
*Fix:* add `Settings.CreateFor(string profileId)` (`new Settings()`, then `ApplyMiaDefaults()` for
`"mia"`/`"duo"`), and use it in both branches at `Main.cs:1455-1457`. Route `Settings.Load`'s
first-run branch through it too so there is one definition of "new profile".

**5 · `session` — `client/src/Game/GameSession.cs:173` — the audio offset cancels out on every O2Jam song**
`AudioOffsetMs` is subtracted from the clock before use for judgement (`Main.cs:1269`) *and* for sound
scheduling (`GameSession.cs:173`, `DuoSession.cs:255`). On MonoClock songs — every .ojn and .bms, i.e.
the whole library — a perfect hit lands at wall time `T + offset` and the sound is emitted at
`T + offset`, so the offset appears on both sides and does nothing. The wizard measures a real number,
saves it machine-wide, flashes APPLIED, and changes nothing. The residual is hardware output latency.
*Fix:* add `public double AudioLeadMs { get; init; }` to `GameSession` and `DuoSession`, set from
`_settings.AudioOffsetMs` in `Main.BeginSession` (`Main.cs:367-390`), and compare the two scheduler
loops against `judgedTimeMs + AudioLeadMs` (`GameSession.cs:173`, `DuoSession.cs:255`). Leave
press-time `PlayKeysound` untouched. Re-word `Main.Options.cs:453` and delete the stale claim in the
comment at `Main.Options.cs:434-435` that MonoClock songs "never had the problem".

**6 · `duo` — `client/src/Game/DuoSession.cs:258` — every duo sound is forced through the 16-voice BGM pool**
`_schedule` (`DuoSession.cs:85`) is a flat `(t, sample, vol)` list of note keysounds **and** BGM
slices, and line 258 fires all of them with `bgm: true`. The 48-voice keysound pool is never touched.
This is exactly the failure the two-pool split exists to prevent (`KeysoundBank.cs:181-185`), in the
mode Tom and Mia actually play together.
*Fix:* widen `_schedule` to `List<(double t, int sample, float vol, bool bgm)>`, add note keysounds
with `false` and `BgmEvent`s with `true` (`DuoSession.cs:188-193`), destructure the flag in `Update`
and call `_bank?.Play(sample, vol, bgm)`.

**7 · `audio` — `client/src/Game/KeysoundBank.cs:13` — BGM pool of 16 is too small for the channel carrying the music**
O2Jam BGM is a stream of overlapping multi-second slices, and three paths pile note keysounds on top:
`Main.RekeyAudio` demotes every lane-fold casualty (`Main.cs:413-417`), `ChartRemixer.ThinNotes`
demotes every thinned note (`ChartRemixer.cs:89`), and duo sends everything there. `DuoChart.ToLanes`
at 3 lanes merges 0+1, 2+3+4, 5+6 and drops notes inside holds, so Mia's 3-key play is the worst case.
*Fix:* `BgmPoolSize` 16 → 48, `PoolSize` 48 → 64 (`KeysoundBank.cs:12-13`). ~112 `AudioStreamPlayer`
nodes is nothing beside a 1000 fps draw loop. Do **not** take the `AudioStreamPolyphonic` rewrite
suggested in the source finding — that is a redesign of the pool for the same result.

**8 · `audio` — `client/project.godot:36` — `driver/output_latency` never set**
The `[audio]` block sets only `driver/mix_rate=44100`, so latency sits at Godot's 15 ms default plus
whatever WASAPI adds. That is the largest controllable term in the keypress → `_UnhandledInput` →
`Press` → `Bank.Play` → speaker chain, and it dwarfs the sub-1 ms quantisation `Engine.MaxFps = 1000`
(`Main.cs:95`) was set up to remove. It also sizes the visual/audio desync, since `AudioClock.RawMs()`
subtracts `AudioServer.GetOutputLatency()`.
*Fix:* add `driver/output_latency=10` with a comment noting 15 is the default and to raise it back
toward 15-20 if a dense chart crackles. Afterwards check the M0 `DriftStdDevMs` readout has not
worsened and re-run the wizard (the measured number should fall by roughly the same amount).

**9 · `main-core` — `client/src/Game/Main.cs:95` — menus burn 65% of a core doing nothing**
Menus/results/stats/picker are pinned to `MaxFps = 240` with vsync off, and `_Process` calls
`QueueRedraw()` unconditionally (`Main.cs:765`). Measured on the real binary: 20 s idle on the song
list = 12.94 s CPU (65% of a core), 597 MB working set; 15 s idle on the profile picker = 38%.
Nothing in these states is timing-critical.
*Fix:* in the `_state` setter, `Engine.MaxFps = value is State.Playing or State.Wizard ? 1000 : 60;`
(keep Wizard at 1000 — it samples input timing). Then make the redraw conditional at `Main.cs:765`:
`QueueRedraw()` only for Playing/Wizard/Loading or while a motion anchor is live (`_flashUntil`,
`_menuAnimStart`, `_resultsShownAt`, `_endlessRestartAt`). The hover path already covers itself
(`Main.cs:775`). The `MaxFps` half alone is most of the win and carries no repaint risk.

**10 · `main-results` — `client/src/Game/Main.Results.cs:403` — `T` opens every replay ever recorded**
`OpenStats` reads the whole history then fully deserialises EVERY run's replay, holding all records at
once, synchronously in the key handler, with no loading state and no cache. Measured against Tom's
real 171-191 KB replays: 500 runs = 797 ms + 99 MB; 1000 = 1.31 s + 203 MB; 4000 = 5.87 s + 755 MB —
and optimistic, since the benchmark re-read hot files from page cache.
*Fix:* `foreach (RunSummary run in runs.TakeLast(200))` and label the screen "last 200 runs". The
per-column/LN/chord/density/cascade analysis is about current technique, not lifetime archaeology.
The chart table, trend and grade counts keep using the full `runs` list, which is cheap.

**11 · `main-core` — `client/src/Game/Main.cs:1376` — replays are written forever and never pruned**
One full replay JSON per completed run, nothing ever deletes one. Measured from Tom's own files: a
real O2Jam run is 171-191 KB, so ~167 MB per 1000 runs. Endless writes one per loop — an evening of a
2.5-minute song is ~190 files. Same folder that fuels finding 10.
*Fix:* inside the existing `try` in `SaveRunArtifacts`, after a successful write:
`foreach (string old in Directory.EnumerateFiles(dir, "*.json").OrderByDescending(f => f).Skip(400)) File.Delete(old);`
— filenames are `yyyyMMdd-HHmmss` so name order is time order. `history.jsonl` stays the permanent
record at ~330 bytes a run.

**12 · `duo` — `client/src/Game/DuoSession.cs:215` — the printed numpad legend is rotated at 4-7 keys**
`NumpadHints` disagrees with `Main.DuoRightLayouts`, the array the input handler actually indexes. At
4 keys the real lane order is `1 4 5 6`; the legend says `4 5 6 1`. Only the 3-key case is right,
which is why it survived. `Main` already computes the correct string (`NumpadText`/`LayoutText`) and
the constructor already has `leftKeyHint`/`rightKeyHint` parameters — `Main` never passes them. The
table's own comment cites `Main.DuoRightKeyPool`, which does not exist.
*Fix:* at `Main.cs:375-377` pass `leftKeyHint: LayoutText(_settings.Keys)` and
`rightKeyHint: NumpadText(Math.Clamp(_settings.DuoPlayer2Keys, 3, 7))`; delete `LeftHints`,
`NumpadHints` and `KeyHintFor` (`DuoSession.cs:203-226`) and make both hint parameters required so
the tables can never drift again.

**13 · `duo` — `client/src/Game/DuoSession.cs:536` — Mia's in-play legend renders at Tom's sizes**
Duo runs on the shared `duo` profile, so `Settings.IsMia` is false and `MicroFor`/`MutedFor` collapse
to Tom's values. Her "NUMPAD 4 5 6" and accuracy readout draw at `UiTokens.Micro` (10 px) in
`UiTokens.Muted` — 3.26:1 contrast. The correct pattern already exists 350 lines earlier in the same
feature (`Main.Duo.cs:176-179`) with a comment naming this exact trap.
*Fix:* `Side` already carries `s.Pink`. At lines 536-537 and 552-553 use
`int sMicro = s.Pink ? UiTokens.MicroKid : UiTokens.Micro; int sData = s.Pink ? 16 : UiTokens.Data;
Color sMuted = s.Pink ? UiTokens.MutedKid : UiTokens.Muted;`. Only the pink half changes.

**14 · `session` — `client/src/Game/GameSession.cs:284` — the life gauge's healthy→warning step has no luminance signal**
`GaugeGood #57E389` and `GaugeWarn #F5C211` have relative luminance 0.587 and 0.581 — **1.01:1**
against each other. The transition is a pure hue change that deuteranopia collapses. The only
redundant cue is fill height on a 28-segment bar 14 px wide (`GaugeW`, line 42) at the extreme right.
*Fix:* `GaugeW` 14f → 20f; `GaugeGood` → `new("2FA85E")` (L 0.26, recessive when safe); keep
`GaugeWarn` and `GaugeCritical`. Draw two 1 px `UiTokens.Rule` ticks across the gauge at the 50% and
25% marks inside the gauge block (~line 361). Gauge stays right of the field per LOCKED.

**15 · `visual` — `client/src/Game/UiTokens.cs:161` — low difficulty numbers fail AA**
`DifficultyColor`'s floor `lum = 0.45f + 0.55f * t` gives **2.67:1** at level 5 and 3.97:1 at level 15
against void at 13 px (computed, not asserted). Levels below ~20 are more than half the 718-song
library and all of Mia's range; `menu.png` shows the EX column as a dim brown.
*Fix:* `float lum = 0.72f + 0.28f * t;` → 5.66:1 at level 5, 10.7:1 at level 45, same dim→bright
ordering across the scale.

**16 · `main-options` — `client/src/Game/Settings.cs:40` — the default combo opacity makes digits vanish behind white notes**
`ComboOpacity = 0.40` measures 3.07:1 on black — the large-text floor exactly. But the combo draws at
15-30% height *inside* the notechart, and `SkinAssets.ClassColors[0]` is near-white on four of seven
lanes. A 40%-alpha `#DDE3EA` glyph over a white note is ~1.02:1: the digit does not dim, it
disappears and reappears. `game_default.png` catches a white note landing beside the 5 of 52. Mia
already ships 0.9, so only Tom is affected.
*Fix:* `ComboOpacity = 0.72` (6.0:1 on black, still see-through). Then lift the slider floor so the
failure mode is unreachable: `Main.Options.cs:355` `(p.ComboOpacity - 0.10) / 0.90` →
`(p.ComboOpacity - 0.35) / 0.65`, with the matching clamp in `StudioAdjust`.

**17 · `charter` — `charter/o2jam_formats.py:198` — OMC/OJM WAV chunk header read at the wrong offsets**
`bits` is taken from `off + 42` and chunk size from `off + 48`. `OjmParser.ParseOmc` (the C# reference,
lines 152-168) puts bitsPerSample at **+46** and chunkSize at **+52** — verified by walking the
header field by field. `chunk` therefore reads 0 on every header, the loop walks 56 bytes at a time
through raw audio, and the OGG loop never runs either. `render_mix` finds nothing decodable and the
song is silently skipped — which is why `reports/similarity.json` holds 694 of 714 songs and all 20
missing ones are the OMC/OJM-container songs.
*Fix:* `off + 42` → `off + 46` and `off + 48` → `off + 52`. Delete the dead line 191
(`ogg_start, filesize = …`) that line 193 immediately overwrites. Mirror `OjmParser.cs:125` by raising
on an unknown M30 encryption flag instead of passing the data through. Then delete
`reports/fingerprints/` and re-run `build_similarity_index.py`.

**18 · `charter` — `charter/generate_from_audio.py:115` — the easiest difficulty is a one-key jackhammer**
Measured on `library/testsong/`: EX has **53 of 87 transitions (61%) as immediate same-column
repeats**, and the sequence opens `0,0,0,0,1,1,1,1,2,2,2,2`. Cause: every drum onset in an 8-measure
section is forced to a single column (`col = 0 if drum_flip == 0 else 6`, so only 0 and 6 are ever
anchors); the "no jacks" rule at line 126 guards **only column 3**; the density brake
`last_cols[-16:].count(col) >= 4` permits exactly four consecutive presses. Column 5 is never used in
EX or HX. `make_test_chart.py:111` documents "no jacks (same column twice in a row)" as a hard
constraint, so the two chart producers disagree. EX is what Mia plays.
*Fix:* in `build_chart`'s repair loop replace the `col == 3` special case with a universal
`elif last_cols and last_cols[-1] == col: ok = False`; tighten the density rule to `>= 3`; give drums
a hand-alternating anchor pair per section, `pair = [(0,6),(1,5),(2,4)][sec % 3]` alternating
`pair[0]`/`pair[1]` on successive drum onsets. Delete the dead LN-clipping pass at lines 148-158 —
the repair loop already guarantees `b.t >= a.t + a.d + MIN_GAP_MS` (verified).

**19 · `charter` — `charter/generate_from_audio.py:142` — self-made charts open with free misses**
Notes are written at raw librosa onset times and `shutil.copy2` copies the audio verbatim, so chart
time equals audio position from sample zero. `docs/o2jam-behaviour.md §6` specifies a fixed 1500 ms
`DELAY_TIME`; `OjnConverter.cs:28,49` and `Bms/BmsParser.cs:181` both honour it (covered by
`OjnTests.cs:42` and `BmsTests.cs:35`). The field's lead distance is `_judgeY/(130 × HiSpeed)` beats
(~2.4 s at 120 BPM, HiSpeed 1.0) and solo never gets a countdown (`Main.cs:938`), so any onset inside
that window spawns already below the top of the field. `build_chart`'s `first_beat_ms` parameter
(line 93) is accepted and — verified — never referenced in the body.
*Fix:* `LEAD_IN_MS = 1500.0`, and as the first statement of the per-onset loop
`if o.time_ms < LEAD_IN_MS: continue`. No sync risk, because the audio is not shifted. Delete the dead
`first_beat_ms` parameter and its caller argument (line 197). Regenerate the library.

**20 · `charter` — `charter/analyze_history.py:29` — the drill generator never sees Mia**
`load_history` opens only `history.jsonl`; `Main.cs:546-547` writes `user://history_<profile>.jsonl`
for everyone else, and her profile already exists on this machine. `--user-dir` changes the directory,
not the filename, so there is no way to analyse her — the script prints "play some songs first".
Two related defects: `KEY_NAMES` is hardcoded to the 7-key row while `HitRecord` carries no width and
`RunSummary.keys` is never read, so a 3-key run's lane 0 (Mia's numpad 4) is reported as "S" and
pooled with 7-key runs — and `worst_columns` feeds that wrong answer straight into `drill_columns`;
with no data every column ties at 0.0 so `worst_columns` silently picks 6 and 5.
*Fix:* add a `history_files(user_dir)` helper returning `('tom', history.jsonl)` plus every
`history_*.jsonl` except the duo race log (different schema), and run report + drills once per
profile. Filter records to the modal `run['keys']` width and index labels off a Python copy of
`KeyLayout.LabelsFor` (7: S D F Space J K L · 6: S D F J K L · 5: S D Space J K · 4: D F J K ·
3: J K L). Write `drill_columns_<profile>.o2t.json` **flat** in `client/charts/training/` with the
profile in `meta.title` — `Main.Menu.cs:157` uses `DirAccess.GetFilesAt`, which does not recurse.
Make `worst_columns` skip columns with `total == 0`. Also update `HOW_TO_TEST.md:65`.

**21 · `charter` — `charter/make_skins.py:121` — half the theme packs name the wrong combo style**
`SKIN_DEFS` hardcodes integer indices into `ComboStyles.All`, but `BuildGallery()` builds that list
dynamically and adding "Unicorn Sparkle" shifted every generated index by one. Verified directly:
`minimal` claims index 0 = "Archivo white" but 0 is `000 Gold Dynasty` (Georgia gold italic);
`neon` claims 16 = "Impact magenta" but 16 is `016 Slime Clash` (lime/purple Consolas). The script's
own docstring calls combo typography "the loudest visual element".
*Fix (durable, and the one to do):* emit `"comboStyleName": "Impact · magenta"` alongside the int, and
next to the `comboStyle` read at `SkinAssets.cs:329-331` prefer it —
`int byName = ComboStyles.All.FindIndex(s => s.Name.EndsWith(want, StringComparison.OrdinalIgnoreCase));
if (byName >= 0) comboStyle = byName;`. Names survive gallery reordering; indices do not.
*Immediate:* the replacement indices in the source finding (o2classic 0, neon 41, glass 97, minimal 25)
match my own reconstruction for 0/25/41 but **confirm 97 against a printed gallery** (`--shots-styles`)
before committing an integer.

**22 · `docs` — `HOW_TO_TEST.md` — the player guide describes a different game**
Six verified defects in one file, all with replacement text already prepared in
`reports/audit/a-docs.md` (F1, F2, F3, F5, F6, F8):
- opens at "## Song select" (line 9) but every interactive launch lands on the profile picker
  (`Main.cs:613-625`); the "WHO'S PLAYING?" screen and its ↑↓ key-count control are unmentioned;
- in-song table: `N | hot-swap theme` is **dead** (0 hits for `Key.N`); `Esc | menu` is **wrong**
  (`Main.cs:1173-1183` makes the first Esc a pause, so following the doc costs a run); `[`/`]` live
  style cycling and numpad `−/+` for player 2's speed are missing; the columns row lists only the
  7-key layout;
- Theme Studio section (27-39) lists 14 rows and six packs recolouring lanes/backgrounds; the real
  studio is 11 rows (`Main.cs:915-921`) over a hardcoded base UI;
- 2-player mode is entirely absent — entry, the pre-match per-player screen, numpad-only P2 at every
  width, the head-to-head record, the fold-then-thin;
- no key-widths section at all, and `Core/KeyLayout.cs:11-15` ships five layouts that are not
  prefixes of each other;
- line 68 says songs live in "settings `songDirs`", but that moved to the machine-wide
  `o2tom_library.json` and `Settings.Load:282-283` unconditionally overwrites the per-profile value —
  editing the file the doc names does nothing and is erased on the next save.

**23 · `docs` — `docs/visual-direction.md:65` — §6 calls itself the acceptance test and contradicts five LOCKED rules**
Verified in the file: "Pure `#000000` or pure `#FFFFFF`" vs the pitch-black playfield
(`GameSession.cs:341` draws `Colors.Black`); "Skeuomorphic meters, LEDs, dials, or knobs" vs the 14 px
segmented gauge; "More than one accent hue outside the judgement palette" vs the hue-cycling accent
plus Mia's pink; "Text with a different colour per character or a gradient fill" vs the shipped
`Scheme.RainbowDigits`; plus the left-edge 3 px gauge and per-hand note colouring the finding cites.
This is the combo-ruling failure mode with a checklist attached.
*Fix:* add a STATUS box under the title scoping the file to the chrome (menus, settings, results,
stats, picker) and listing the LOCKED playfield rules that override it, ending with an explicit
"Reviewers: do not fix these — same precedent as o2jam-behaviour.md §3.1". Retitle §6 "PROHIBITIONS —
for the chrome" and strike the skeuomorphic-meters and one-accent-hue bullets. Keep §2 (tokens/type/
spacing/motion) — `client/tokens.json` matches it exactly. Text in `a-docs.md` F4.

**24 · `docs` — `docs/o2jam-behaviour.md:270` — the fidelity contract has no key-width row**
§7 is the table of every deviation from open2jam, and the largest deviation in the game is missing.
`DuoChart.ToLanes` drops chord members collapsing onto one lane and any note inside an active hold;
`DuoChart.Thin` removes notes for Mia; the folds are hand-tuned per width (`Fold6 = {0,1,2,2,3,4,5}`).
A reviewer holding §7 sees a chart losing notes and files it as a fold bug.
*Fix:* add a §7 row — "Key widths | 7K only | 3-7 supported. Charts fold 7→N per hand-tuned map
(`DuoChart.Fold4/5/6`). A chord collapsing onto one lane keeps the first arrival; a note inside an
active hold on its lane is dropped. Deterministic. Judgement, gauge, score and jam untouched — only
the note set changes." Then add §8 "o2Tom-only mechanics": the fold and per-width bests, kid thinning,
2-player (two `JudgeEngine`s, one clock, numpad-only P2, both show the FULL combo), Mia's Practice
default, and beat-scroll scaled to field height. Also correct the "Rate mods vs windows" row, which
reads as implemented behaviour but is unimplementable — o2Tom has no rate mods at all. Text in
`a-docs.md` F10.

**25 · `docs` — `docs/brief-v3.md:19` — the governing brief governs a different game**
Verified in the file: `:19` cuts "alternative key modes — 7K only" (widths 3-7 shipped); `:17` cuts
multiplayer (local 2-player shipped); `:236` defers additional key modes; §5.2 (`:155-168`) promises
both xMod and cMod with "fixed pixels-per-second… Essential", while the shipped model is beat-scroll
scaled to field height (`GameSession.cs:40`) — a third thing, and LOCKED. §5.1's mods and the rate
modifier are unimplemented (no such code outside a BMS `#RANDOM` parser warning). `:255` requires
`mypy --strict` and **no** `mypy.ini` / `setup.cfg` / `pyproject.toml` exists anywhere.
*Fix:* add a "## 0.1 Amendments — owner rulings after v3 was written" block after §0 stating that
where v3 disagrees, the block wins: widths 3-7 shipped; local 2-player shipped (networked still cut);
two players and three profiles; scroll is beat-relative scaled to field height and must NOT become
pixels-per-second; mods and rate mod not built; base playfield hardcoded. Either add a `mypy.ini` or
delete the `mypy --strict` clause. Text in `a-docs.md` F11.

---

### MEDIUM

**26 · `core` — `client/src/Core/JudgeEngine.cs:92` — a late press can charge a full MISS**
`Accept` rejects only too-early presses; anything later than the BAD edge passes and `Judge` returns
`Miss`, charging −1440 life and −10 score. Doc §1.4 says pressing outside the BAD window does nothing.
The two clocks differ by design: `Sweep` runs at `_clock.CurrentMs` (`Main.cs:730`) while a press is
judged at `_clock.NowMs` (`Main.cs:1269`), and `NowMs ≥` the last swept time always
(`AudioClock.cs:173-174`; `MonoClock.NowMs == CurrentMs`, both live). In that band the press lands
past the edge before the sweep has retired the note. Second-order: unlike a sweep MISS this one
carries a finite `DeltaMs`, so it is clamped to −60 ms and folded into the rolling TIMING mean
(`GameSession.cs:220-226`), dragging the readout used to set the audio offset.
*Fix:* in `Press`, immediately after the `Accept` check, `if (_judge.Missed(hit)) return null;` with a
comment citing §1.4. The note stays queued and the next `Sweep` retires it with `DeltaMs = NaN`. The
`tier != JudgementTier.Miss` guard at line 97 then becomes dead. Do not change the `NowMs`/`CurrentMs`
relationship.

**27 · `core` — `client/src/Core/PlayLog.cs:75` — saved jam counts are near-meaningless**
`Jams = score.JamCount`, and `JamCount` correctly zeroes on an unpilled BAD or a MISS
(`ScoreState.cs:91,100` — authentic, §3.2). Nothing records how many jams were actually earned, so a
run with 14 jams that misses one note in the last bar is recorded permanently as 0. `MaxCombo` already
shows the right pattern: a high-water field beside the resettable one. `Main.Results.cs:121` prints it
and the lifetime line at `:447` sums it.
*Fix:* `public int TotalJams { get; private set; }` on `ScoreState`, incremented beside `JamCount++`
(`ScoreState.cs:112`), never reset. Point `PlayLog.cs:75` and `Main.Results.cs:121` at it. Leave
`GameSession.cs:656` (`_jamText`) on `JamCount` so the in-song HUD stays authentic, and leave the
score formula reading the live value. Test: 25 COOLs, one MISS, 25 COOLs → `JamCount == 1`,
`TotalJams == 2`.

**28 · `session` — `client/src/Game/GameSession.cs:200` — keys go dead once a lane runs out of notes**
`Press` plays a keysound only when `PeekNext(col)` returns a `NotJudged` note. open2jam always makes a
noise: when `nextNoteKey(c)` is null it replays the column's last sample as an extra
(`Render.java:970-974`). The too-early case is already right here (the sound plays before the accept
gate, and pooled voices layer rather than cut), but an exhausted column is silent for the rest of the
song — so Mia mashes and hears nothing back.
*Fix:* add `private readonly KeysoundRef?[] _lastSound = new KeysoundRef?[JudgeEngine.Columns];`, set
it inside `PlayKeysound` whenever a sample resolves, and extend `Press`: when the upcoming note is
null or not `NotJudged`, `if (_lastSound[col] is { } echo) _ojnAudio?.Bank.Play(echo.SampleId, echo.Volume);`.
Leave `DuoSession` alone — its keysounds deliberately come off the master schedule.

**29 · `session` — `client/src/Game/GameSession.cs:173` — a stall fires every missed sound at once**
Both schedulers are unbounded catch-up loops (`GameSession.cs:173`, `DuoSession.cs:255`, and the same
shape in `Main.Menu.cs:585`). Any GC pause, cover decode or OS swap means every event that came due
starts in the same frame — a gunshot that also instantly exhausts the voice pool it lands in.
*Fix:* skip stale events instead of firing them: `const double StaleMs = 150;` and inside each loop
`if (judgedTimeMs - e.TimeMs > StaleMs) continue;` before the `Play`. 150 ms is well past the MISS
window, so nothing musically meaningful is discarded. Apply the same shape in `DuoSession.Update`
(`:255-260`) and `PreviewTick` (`Main.Menu.cs:585`).

**30 · `session` — `client/src/Game/GameSession.cs:510` — Mia's own HUD labels use Tom's sizes**
Inside the `if (Settings.IsMia)` branch — where `MicroFor` returns 15 and `MutedFor` returns
`MutedKid` — the code uses raw `UiTokens.Muted` and `szMicro` (= `Micro * hs`). `GameSession.cs`
references `MicroFor`/`MutedFor` exactly once in the whole file (line 463). "HITS" and "STREAK", the
two words that label her entire solo HUD, are the most affected.
*Fix:* `int szMicro = (int)(UiTokens.MicroFor * hs);` (line 510) and swap the `UiTokens.Muted`
literals inside the `IsMia` branch (lines 538, 550) for `UiTokens.MutedFor`. Tom's else-branch is
unchanged because both are identities for him.

**31 · `session` — `client/src/Game/GameSession.cs:517` — the right HUD block overlaps the life gauge at high HUD scale**
The field is window-centred but the composition is asymmetric — gauge and rail eat 22 px on the right
only, and `RightBlockW` (240) is twice `LeftStripW` (120). So
`rightX = Math.Min(fieldRight + GaugeW + 8 + Gutter, _w - blockW - 8)` resolves to the window-edge
term. At the guaranteed 1280 logical width with 7 keys at 80 px lanes, field+gauge+rail ends at 942:
`HudScale` 1.6 gives `rightX` 888 (54 px overlap), 1.4 gives 936 (6 px). SCORE, JAM and the density
waveform all draw from `rightX` onto the rail, the gauge and Mia's unicorn. The slider goes to 1.6 and
Tom pushes it up.
*Fix:* keep the field window-centred, floor the block at the gauge, and size both strips to the room
that exists — `float leftEdge = _fieldLeft - Gutter; float rightEdge = _fieldLeft + fieldW + GaugeW + 8 + Gutter;
stripW = Math.Min(LeftStripW*hs, Math.Max(96f, leftEdge - 8));
blockW = Math.Min(RightBlockW*hs, Math.Max(160f, _w - 8 - rightEdge));
float leftX = leftEdge - stripW; float rightX = rightEdge;`

**32 · `session` — `client/src/Game/GameSession.cs:524` — AUTOPLAY reads as the fourth field of a debug string**
AUTOPLAY means the run is not real and will not be recorded, but in-song it is `UiTokens.Micro`
(10 px) on the same `y = 20` baseline as `fps 1000 drift −0.5ms σ 3.97ms`. `DuoSession.DrawSpine`
already gets this right (lines 625-627: `bodyPx`, centred, in signal).
*Fix:* match duo — `c.DrawString(data, new Vector2(_fieldLeft, 40), "AUTOPLAY", HorizontalAlignment.Center,
(int)fieldW, UiTokens.Body, UiTokens.Signal);`. The top of the field is dead space (notes are ~800 px
below) and it vanishes the moment autoplay is off.

**33 · `session` — `client/src/Game/GameSession.cs:315` — finished-migration shim still carried**
`Draw(CanvasItem, Font)` is a pass-through whose own doc says "Delete once Main stops passing it" —
one caller, `Main.cs:1545`.
*Fix:* change `Main.cs:1545` to `_session?.Draw(this)` and delete the two-arg overload. Compiler-verified.

**34 · `duo` — `client/src/Game/DuoSession.cs:355` — player 1's hue band reaches Mia's pink under CVD**
`h = 0.30f + 0.45f * …` spans 108°-270°. The comment claims it "can never reach magenta" (300°) — true
by 30°, but violet `#9F61FF` and Mia's `#FF9ED9` both lose their long-wavelength component under
deuteranopia/protanopia and simulate to neighbouring pale blues. For roughly the last 1.8 s of every
8 s cycle both players' rails, hit lines, name plates and both ends of the tug-of-war bar are the same
family — in the one mode whose whole job is "which half is mine".
*Fix:* `float h = 0.30f + 0.32f * (Time.GetTicksMsec() % 8000 / 8000f);` — 108°-223°, green through
blue, 80° clear of pink in every simulation. Still a hue cycle, so LOCKED is preserved. Mirror the
same constant in `Main.Duo.cs:341`, which duplicates the band.

**35 · `duo` — `client/src/Game/DuoSession.cs:594` — the spine's speed rows are the faintest thing on screen**
`micro` is already `Micro * fit` with an 8 px floor, and the colour on lines 683 and 688 is
`UiTokens.Muted with { A = 0.7f }`, which blends to 2.17:1 — below even the 3:1 non-text floor.
`duo_play.png` shows "−/= · numpad −/+" and "LEVEL 20 · 3" as barely present. These are the rows that
teach both players how to change scroll speed mid-song.
*Fix:* `int micro = Math.Max(11, (int)(UiTokens.Micro * fit));` (line 594) and drop the
`with { A = 0.7f }` on both rows — plain `UiTokens.Muted`. 3.26:1 at 11 px: still recessive, above the
graphic floor.

**36 · `duo` — `client/src/Game/DuoSession.cs:59` — `Side.Recorder` is write-only**
Filled by `Register` (line 331) on every judgement for both players, and never read: `Standings`
exposes `ScoreState` only, and `Main.SaveDuoRun` builds its `DuoRunSummary` purely from scores. Each
race allocates roughly one `HitRecord` per note per side (~4,000 on a 2,000-note chart) and holds them
until `ResultsToMenu` drops the session, on a machine Tom's own notes call commit-limited.
*Fix:* delete the property and the `s.Recorder.Add(e)` line — 2 lines, zero behaviour change. (The
alternative in the source finding, surfacing `MeanMs`/`StdDevMs` on the duo results card, is a
feature; do not conflate it with the cleanup.)

**37 · `main-duo` — `client/src/Game/Main.Duo.cs:304` — a damaged race line can win for both players**
The tally counts by name equality (`r.Winner == r.P1Name`, also `:442-443`). A draw is stored as
`Winner == ""`, safe only because names happen to be non-empty. Any line where they are not — a hand
edit, a zeroed record, or the cross-read in finding 2 — satisfies **both** predicates; feeding one
solo run line through the tally yields `p1Wins = 1` **and** `p2Wins = 1`.
*Fix:* put the rule in Core where it is testable — `public bool WonBy(string name) => Winner.Length > 0 && Winner == name;`
on `DuoRunSummary` — and use `races.Count(r => r.WonBy(r.P1Name))` in both places. Tests:
`DuoTally_ADrawIsNotAWinForEitherSide`, `DuoTally_ARecordWithNoNamesCountsForNobody`.

**38 · `main-duo` — `client/src/Game/Main.Duo.cs:409` — Mia's well-done line on the duo card is 10 px**
The colour uplift was applied (`UiTokens.MutedKid`) but the size was not (`UiTokens.Micro`). Same
half-fix as finding 13. `duo_results.png` shows AMAZING! at 22 px and the stars at 34 px while the
only prose written for an early reader in the whole game is 10 px.
*Fix:* `UiTokens.Micro` → `UiTokens.MicroKid` in that one `DrawString`.

**39 · `main-core` — `client/src/Game/Main.cs:1377` — a failed replay write loses the whole run**
`SaveRunArtifacts` sets `_runSaved = true` (line 1361) then a single `try` does replay-write (1376)
then history-append (1377). Any failure writing the replay — disk full, a scanner holding the file,
path-length blowout on a long EUC-KR title, or a difficulty name that is not filename-safe (`title`
is `Sanitize`d at line 1368, `difficulty` is **not**) — skips the append entirely, so score, accuracy
and personal best are never recorded, and `_runSaved` makes it unretryable. Only a `GD.PushWarning`.
Unlikely with today's difficulty names (EX/NX/HX/BMS/C12/TR), so robustness rather than live.
*Fix:* sanitize the difficulty too and cap the filename
(`$"{stamp}-{Sanitize(title)}-{Sanitize(difficulty)}.json"`, truncate over ~120 chars), then split
into two `try` blocks: the replay catch sets `_replayPath = ""` and `summary.ReplayFile = ""`, and
`PlayHistory.Append` runs unconditionally in its own `try`.

**40 · `main-core` — `client/src/Game/Main.cs:1073` — a song with undecodable keysounds plays in total silence**
`KeysoundBank.FromSamples` swallows every per-sample failure into `bank.Warnings`; `ToStream` returns
null for unsupported WAV format/bit depth (`KeysoundBank.cs:170-171`) and
`AudioStreamOggVorbis.LoadFromBuffer` returns null on corrupt data — exactly what a wrongly-decrypted
M30 payload looks like. `Play` then silently returns on the missing id. The warnings only reach
`GD.PushWarning`, i.e. a console a windowed session does not have. Full notechart, correct scrolling,
correct judgement, no sound, no hint. The BGM schedule still drains because every `Play` is a no-op,
so the song "completes" normally.
*Fix:* right after the bank is built (`Main.cs:1071-1073`), compare `data.Samples.Count` against
`_keysoundBank.SampleCount` and surface it:
`if (got == 0) Flash("NO KEYSOUNDS DECODED — THIS SONG WILL BE SILENT"); else if (got < wanted * 0.9) Flash($"{wanted - got} OF {wanted} KEYSOUNDS FAILED — EXPECT GAPS");`
Do the same in `StartBmsSession` (`Main.cs:1113-1116`).

**41 · `main-core` — `client/src/Core/PlayLog.cs:204` — the history file is re-parsed four times per song**
`PlayHistory.LoadAll` reads and parses the whole file at run start (`CaptureHistoryBaseline` →
`PreviousBest` → `ForChart`, `Main.cs:1152`), at run end (`LoadBests`, `Main.Menu.cs:335`), on every
`BuildMenu`/F5 (`Main.Menu.cs:150`), and for Mia's star total from inside the draw call
(`Main.Results.cs:381`). Measured: 33 ms at 1000 lines, 157 ms at 20000, 339 ms at 50000.
*Fix:* cache it with the shape `_duoRaces`/`_duoRecord`/`_profileKeys` already use — `List<RunSummary>? _history;`
plus `History() => _history ??= PlayHistory.LoadAll(HistoryPath)`. In `SaveRunArtifacts`, append the
just-built `summary` to that list right after `PlayHistory.Append` succeeds so file and list agree
without a re-read. Point `LoadBests`, `CaptureHistoryBaseline` (via a
`PreviousBest(IEnumerable<RunSummary>, string key)` overload) and the kid star total at it. Null it in
`SelectProfile` (beside the existing `InvalidateDuoHistory()`, `Main.Options.cs:12-50`) and in
`BuildMenu`.

**42 · `main-core` — `client/src/Game/Main.cs:747` — endless mode writes a replay and re-parses history every loop**
`_endless` calls `SaveRunArtifacts()` (a 171-191 KB replay, measured) and `LoadBests()` (a full
`LoadAll`) before restarting. Endless is precisely the mode designed to be left running: an evening of
a 2.5-minute song is ~190 replay files (~32 MB) and ~190 full re-parses.
*Fix:* in `SaveRunArtifacts` (`Main.cs:1358-1388`), when `_endless` keep the history line (it feeds
the played marker, bests and the stats table) but set `_replayPath = ""` and skip the
`File.WriteAllText` — the results screen already handles an empty `_replayPath`
(`Main.Results.cs:236`). In the endless branch replace `LoadBests()` with an in-memory update of the
single `_bests[summary.ChartKey]` entry, which finding 41's cache makes trivial.

**43 · `main-results` — `client/src/Game/Main.Results.cs:223` — mean/σ re-derived from every judgement, every frame**
`HitRecorder.MeanMs` is `Deltas.Any()` + `Deltas.Average()` (two full LINQ passes) and `StdDevMs` is
`Deltas.ToList()` (a fresh ~12 KB list) + `Average()` + `Sum()` — `HitRecorder.cs:37-50`. Everything
else on this screen was correctly moved behind the `ResultsDerived` cache
(`Main.Results.cs:69-123`); this one line was missed and is now the most expensive thing left.
Measured on a real 1548-record replay at the 240 fps cap: 32.0 ms CPU and 7.72 MB allocated per
second, for two numbers frozen the moment the song ends.
*Fix:* add `public string Timing = "";` to `ResultsDerived` and set it once inside
`BuildResultsDerived` (line 87 — it already receives the `HitRecorder`):
`d.Timing = $"mean {r.MeanMs:+0.0;-0.0} ms   σ {r.StdDevMs:F1} ms";`. Draw `d.Timing` at line 223.
The `ReferenceEquals` guard that protects it already exists.

**44 · `main-results` — `client/src/Game/Main.Results.cs:293` — the PER COLUMN bars are unreadable**
Drawn in `UiTokens.Muted with { A = 0.55f }` — 1.77:1 against void on a 6 px bar — with no track
behind them, so a 60% bar and a 100% bar cannot be compared against any reference. In `results.png`
the seven bars read as one grey smear. This is the only readout in the game that tells you which
finger is failing.
*Fix:* add the track and put the fill in the profile accent —
`DrawRect(new Rect2(rightX + 40, ry - 7, barW, 6), Fade(UiTokens.Rule, a3));` then
`DrawRect(new Rect2(rightX + 40, ry - 7, barW * (float)colAcc, 6), Fade(UiTokens.ProfileSignal, a3));`

**45 · `main-results` — `client/src/Game/Main.Results.cs:339` — the star loader is inlined twice on the same screen**
`DrawKidResults` re-inlines the exact loader that `MiaStar()` provides two functions above it
(`:303-311`), so Mia's results screen has two code paths populating `_kidStar`.
*Fix:* delete lines 339-343 and call `MiaStar()`. (The broader three-cache consolidation with
`GameSession._miaArt` and `DuoSession.ArtCache` is real but cross-lane and lower value — leave it.)

**46 · `core` — `client/src/Core/StatsAggregator.cs:110` — the accuracy trend draws one line per run into a 400 px graph**
`StatsAggregate.AccuracyTrend` gains one entry per run and `DrawStats` walks all of it every frame:
`Min()`, `Max()`, then one `DrawLine` per point. At 100 runs that is 23,760 draw calls/second at the
240 fps cap; at 1000 runs 239,760; at 4000 runs 959,760. Past ~400 runs every extra segment is
sub-pixel.
*Fix:* downsample once where the aggregate is built. In `StatsAggregate.Build`, after the per-run
loop, if `AccuracyTrend.Count > 400` replace it with 400 bucket means
(`int stride = (Count + 399) / 400;`). The curve keeps its shape, the work is bounded, and Min/Max
then run over 400 values.

**47 · `main-menu` — `client/src/Game/Main.Menu.cs:867` — `T` is the only menu exit that leaves the preview running**
`case Key.T: OpenStats(); return;` — compare `Key.F1` on the very next line, `Key.P` at `:941`, the
settings zone at `:55` and the profile chip at `:96`, all of which call `StopPreview()`. `PreviewTick`
is gated on `_state == State.Menu` (`Main.cs:696`) but `_previewClock` is a `MonoClock` reading the
wall tick counter and is never paused, so the bank stays alive (64 players plus every decoded sample)
and the schedule falls behind. On Esc back to the menu the loop at `:585` fires every event that came
due during the visit back-to-back in one frame.
*Fix:* `case Key.T: StopPreview(); OpenStats(); return;` — one call, matching every sibling. Finding
29's stale-event skip covers the backlog belt-and-braces.

**48 · `main-menu` — `client/src/Game/Main.Menu.cs:1083` — the song list does file I/O inside the draw call**
`GetDensityCurve` is called from `DrawMenu` (line 1394) and on a cache miss runs
`OjnConverter.Convert`, which **opens and reads the .ojn file** (`OjnParser.cs:155-161`). Measured
over 12 songs: avg 3.1 ms, max 8.9 ms per selection change against a 4.2 ms frame budget — one arrow
press can drop two frames. The cache is a 16-entry FIFO (line 1089), so paging down 17 songs and back
re-does every one.
*Fix:* call `GetDensityCurve(RowSlot(_menuIndex))` once from `ResetPreviewDwell()`
(`Main.Menu.cs:517-522`, which already fires on every selection change) and have `DrawMenu` read
`_curveCache` only, drawing nothing when the key is absent. Raise the cap to 64 curves (~24 KB total)
and touch-on-hit like `CacheOjn` does.

**49 · `main-menu` — `client/src/Game/Main.Menu.cs:1530` — cover cache is FIFO and holds full-size textures**
`GetCover` keeps the full decoded cover (the code's own note: "~1.9 MB each", 800×600), up to 48 of
them ≈ 91 MB resident, and evicts FIFO (`_coverOrder.RemoveAt(0)`), not LRU. Worst for Mia: her
profile draws a 36 px thumbnail on every visible row (`:1306-1312`), so a 1.9 MB texture fills a 36 px
box, and scrolling past 48 and back re-decodes every cover — a synchronous JPEG decode plus texture
upload on the draw path, per row.
*Fix:* (a) LRU — on a cache hit `_coverOrder.Remove(path); _coverOrder.Add(path);` before returning,
the exact touch `CacheOjn` already performs (`Main.cs:301-306`). (b) after `LoadJpgFromBuffer`
succeeds, `img.Resize(320, 240, Image.Interpolation.Bilinear)` — still sharp at the 240 px detail-pane
size — taking resident cost from ~91 MB to ~15 MB.

**50 · `main-menu` — `client/src/Game/Main.Menu.cs:543` — the preview rebuilds every Godot audio object on every hover**
`BuildOjnPreview` calls `KeysoundBank.FromSamples` on every 0.7 s dwell, constructing one
`AudioStream` per sample plus 64 fresh `AudioStreamPlayer` nodes (`KeysoundBank.cs:50-64`), then
`StopPreview` `QueueFree`s the lot on the next arrow press. Measured sample counts in Tom's library:
126, 161, 169, 596, 999 per song. This happens on an OJN cache **hit** too — `_ojnCache` caches only
the parse, so `HOW_TO_TEST`'s promise that "the last 4 songs are cached for instant re-hover" is not
what happens; the expensive half is redone every time.
*Fix (the cheap, certain step):* keep ONE long-lived preview `KeysoundBank` child, create its 64
players once in `_Ready`, and add `SetStreams(Dictionary<int, AudioStream>)` that swaps `_streams`.
That alone removes 64 node create/destroy cycles per hover. (Do **not** take the "decode 24 samples
per frame incrementally" variant — that is a rewrite of the preview loader.)

**51 · `main-options` — `client/src/Game/Settings.cs:193` — a corrupt shared library file silently degrades both other profiles**
`LoadShared` wraps read, seed and repair in one `try`; the catch only logs, so a corrupt
`o2tom_library.json` never reaches the seed path (line 184) and is never quarantined or rewritten.
Two permanent consequences until somebody happens to save a setting: `s.SongDirs = shared.SongDirs`
falls back to the profile's own list — **verified on disk, `o2tom_settings_mia.json` has
`"songDirs": []`**, so her song list is empty — and `AudioOffsetMs` falls back to the per-profile
copy, and those have already diverged: **shared 33.30, tom 33.30, mia 33.30, duo 69.13 (+35.83 ms,
larger than the COOL window), sitting on disk right now**.
*Fix:* treat a corrupt shared file like a missing one — wrap only the `Deserialize` in its own catch
that does `File.Move(SharedPath, SharedPath + ".bad", overwrite: true)` and sets `existed = false` so
control falls into the existing `SeedShared` path. Separately, after the shared value is resolved in
`Settings.Load`, have the profile file only ever hold the value the shared file just handed it. Also
move `SaveShared`'s empty-song-list guard so a **failed** read of the on-disk file (the silent catch
at `:243`) blocks the write. Tests: `SharedLibrary_CorruptFile_ReSeedsFromProfiles`,
`SharedLibrary_EmptyListNeverOverwritesAPopulatedOne`.

**52 · `main-options` — `client/src/Game/Settings.cs:270` — one bad character resets the whole settings file, silently**
`Settings.Load` deserializes as a unit, so any single type mismatch throws, the handler renames the
file to `.bad` and returns factory defaults. For Tom that is his 3 favourites, hiSpeed 4.00, the
ez2red menu theme, the tuned game theme (comboStyle 86, hudScale 1.4, judgeY 190) and his lane width —
replaced by defaults and announced only by a `GD.PushWarning` that never reaches the screen.
*Fix:* (1) `File.Copy(path, path + ".bak", true)` immediately before the `File.Move` in `Save()`, and
on a load failure try the `.bak` before falling back to defaults. (2) have `Load` set a static
`Settings.LastLoadError` and `_Ready` call
`Flash("SETTINGS RESET — previous file kept as o2tom_settings.json.bad")` when it is set.

**53 · `main-options` — `client/src/Game/Settings.cs:318` — theme migration drops the background pack, one-way**
`MigrateLegacy` rebuilds the mix field by field and omits `Background`, which `ThemeMix` has had all
along (verified: it copies Notes, Sidebar, Effects, Judgement, Combo, Hud only). `Save()` then clears
`LegacySkin`, so the old value is erased from the file on the very next write.
*Fix:* replace the hand-written block with `profile.Mix = LegacyMix.Clone();` — `ThemeMix.Clone()`
already exists and copies all seven, and cloning per profile keeps menu and game independent. Test:
`MigrateLegacy_CarriesEveryComponentOfTheOldMix` with all seven set to distinct values — a
field-by-field assertion would have failed the day `Background` was added.

**54 · `main-options` — `client/src/Game/Settings.cs:279` — downgrading destroys theme preset slots**
`Load` normalises the preset list by padding **and truncating**:
`if (s.Presets.Count > 3) s.Presets.RemoveRange(3, s.Presets.Count - 3);`. A file written by a newer
build with 5 presets loads all 5, is cut to 3, and the next `Save()` writes 3 — slots 4 and 5 gone.
That is exactly the "file from a future version read by this build" case.
*Fix:* pad, never truncate — `s.Presets ??= new(); while (s.Presets.Count < PresetSlots) s.Presets.Add(null);`
with the `RemoveRange` deleted — and clamp at the point of use, having the Theme Studio iterate
`Math.Min(PresetSlots, Presets.Count)`.

**55 · `audio` — `client/src/Game/AudioClock.cs:156` — a 50 ms clock snap is invisible and pollutes the jitter statistic**
`if (Math.Abs(drift) > 50.0) _smoothedMs = raw;` moves song time instantly by 50+ ms in either
direction. `Sweep` survives it (`NextNote` only advances past `Done`), but the player does not: a
mid-pattern jump larger than the entire COOL window turns a clean run into an unexplained burst of
BAD/MISS, and that run is written to history as if it were played that way. Worse for the M0 gate, the
snapped sample is folded into the same Welford accumulator (lines 151-154), so a session with three
violent resyncs and one with none can report a similar `DriftStdDevMs` — and nothing counts snaps.
*Fix:* add `public int SnapCount { get; private set; }`, increment it in the snap branch, and move the
Welford update into the `else`. Expose `SnapCount` on `IClock` beside `DriftStdDevMs` (`MonoClock`
returns 0) and print it in the in-song M0 readout and on results when non-zero, e.g.
"audio resync ×3 — timing may be unreliable".

**56 · `audio` — `client/src/Game/KeysoundBank.cs:186` — per-note stereo pan is decoded and thrown away**
Pan is decoded from the OJN volume/pan nibble (`OjnParser.cs:191-193`), carried in `KeysoundRef` and
`BgmEvent`, and carefully preserved across lane folds (`Main.cs:416`) and remixes
(`ChartRemixer.cs:89,143`) — then never read. `Play` uses plain `AudioStreamPlayer`, which has no pan
in Godot 4, so every O2Jam song is collapsed to dead centre. `DuoSession` does not even keep the field
on its schedule.
*Fix:* build five fixed pan buses once in `CreatePools` (−1, −0.5, 0, +0.5, +1, each an
`AudioEffectPanner` sending to Master), widen the signature to
`Play(int sampleId, float volume, float pan, bool bgm = false)`, pick the nearest step and set
`player.Bus` before `player.Play()`. Thread the value through at `GameSession.cs:175` and `:193` and
restore the pan field in `DuoSession`'s schedule tuple.
**Sequencing:** land finding 6 (duo bgm flag) and finding 7 (pool sizes) first — this shares the same
tuple and the same `Play` signature.

**57 · `visual` — `client/src/Game/SkinAssets.cs:180` — two thirds of the skin loader has zero consumers**
Verified by grep across `client/src` and `tests`: only `NoteFor`, `LnBodyFor` and `HitBurst` (plus
`DefaultComboStyle`, used solely by the screenshot tour) are ever read.
`Rail`/`RailFlipped`, `KeyBeam`, `Judgement`/`JudgementVariants`, `ComboDigits`/`ComboLabel`,
`Grades`, `Logo`, `PanelTex`, `Background`, `BgColor`, `TierColors`, `JudgeLineColor`, `ComboAccent`,
`HudAccent`, the whole `Hue*`/`Rainbow` family and `LaneColors`/`LaneLive`/`LaneLiveFor` are loaded,
composed and cached with **0 consumers** — the LOCKED "base UI is hardcoded" rule removed every one.
`SampleColor` alone forces seven `Texture2D.GetImage()` GPU readbacks per pack load to fill an array
nothing reads.
*Fix:* delete each unread field with its `Compose` assignment, its `LoadFromDir` parse branch and any
generator (`MakeRailTexture`, `MakeBeamTexture`, `LoadJudgementSet`, `SampleColor`, `RailFlipped`).
Keep `NoteByCol`/`LnBodyByCol`/`ColByWidth`/`ColClass`/`HitBurst`/`DefaultComboStyle`. ~250 lines go
and the notechart stays pixel-identical — verify with `--shots` and a diff of `game_*.png`.
**Land this when no other visual work is in flight.**

**58 · `main-options` — `client/src/Game/Settings.cs:8` — `ThemeMix` has no writer anywhere**
Verified: zero assignments to `Mix.Notes/Sidebar/Effects/Judgement/Combo/Hud/Background` in
`client/src` or `tests`. The only writes to `Mix` are `new ThemeMix()` in `Main.Harness.cs:581` and
`MigrateLegacy`. `ComponentSkin(x)` therefore provably returns `Skin` for every component, and
`SkinAssets.Compose`'s seven `GetNamed` calls all resolve to the same cached pack.
*Fix:* delete `ThemeMix`, `ThemeProfile.Mix`, `ComponentSkin`, the `Mix` handling in
`Clone`/`CopyFrom`/`MigrateLegacy` and `PresetLabel`'s "(mixed)" suffix; collapse
`SkinAssets.Compose` (`:180-189`) to a single `GetNamed(profile.Skin, skinsDir)`. ~60 lines, no
behaviour change.
**Conflicts with finding 53** (which fixes `MigrateLegacy`'s Mix copy) — if both land, do 53 first, or
do 58 and drop 53 as moot.

**59 · `visual` — `client/src/Game/UiKit.cs:14` — three finished migrations still carry their shims**
`UiKit.Panel` has **zero callers** and three parameters documented as legacy no-ops.
`KeyCap`/`KeyRow`/`KeyRowWidth` accept a `Font` they discard (`_ = font;` at `:32` and `:56`) and
hardcode `UiTokens.Data_`, while 20 call sites dutifully pass a font — several passing
`UiTokens.Data_` into a function that ignores it and uses `UiTokens.Data_`.
*Fix:* delete `UiKit.Panel`; drop the `Font` parameter from `KeyCap`/`KeyRow`/`KeyRowWidth` and the
call-site arguments. All compiler-verified.

**60 · `core` — `client/src/Core/HitRecorder.cs:53` — dead API bundle**
Verified unreferenced across `client/src` **and** `tests`: `HitRecorder.Histogram` (`:53`),
`HitRecorder.ColumnStats` (`:65`), `HitRecorder.ToJson` (`:71`), `DuoChart.KeyCounts`
(`Core/DuoChart.cs:16`), `DuoSession.GapForLevel` (`DuoSession.cs:130` — the 1-5 handicap it served
was replaced by the 1-60 level screen), `Main.Results.ColKeys` (`Main.Results.cs:129` — dead **and** a
stale duplicate of `KeyLayout.LabelsFor(7)`, which `:284` already uses), `UiTokens.Slow`
(`UiTokens.cs:45`). Plus `DuoRunSummary`'s schema-1 `Build` overload (`Core/PlayLog.cs:158-165`),
whose doc says it exists "only so the Godot layer still compiles until it passes the real per-player
levels and widths" — `Main.Duo.cs:318-321` now passes all four, and its only remaining reference is
`tests/PlayLogTests.cs:215`, the test of the shim itself.
*Fix:* delete all eight symbols and, for the overload, the single test exercising it. Reading old
schema-1 history lines is unaffected (handled by `HandicapKnown`, not the writer). Run `dotnet test`
after each deletion.

**61 · `charter` — `charter/generate_from_audio.py:167` — the tempo guess silently doubles or halves every timing window**
Judgement is beat-relative by default (`Judgement.cs:32-57`), so the single `bpmMap` value decides how
forgiving a generated chart is: COOL is ±0.1328 beats, BAD ±0.5312. The octave guard is
`while bpm < 90: bpm *= 2` / `while bpm > 220: bpm /= 2` — a band spanning **more than a factor of
two** (90 × 2 = 180 < 220), so for any true tempo in 90-110 both the correct value and its double sit
inside it and the guard never fires, which is exactly where librosa doubles most often. And
`library/testsong/*.o2t.json` currently carries **bpm 60.0927** (measured) — predating the guard —
so those three charts judge COOL at ±132.6 ms and only sweep a MISS at ±531 ms. Nothing downstream
notices, because notes are placed at raw onset times and never quantised.
*Fix:* make the band exactly one octave and surface the result: `LO = 95.0`, then
`while bpm < LO: bpm *= 2` and `while bpm >= LO * 2: bpm /= 2`. Include the final BPM **and** the
resulting COOL/BAD window in ms in the per-difficulty print (line 207) so a bad guess is visible at
generation time. Regenerate `library/testsong/`, which is stale relative to the current script.
(The tighter 120-190 fold and beat-period cross-check in the source finding are a second, unvalidated
heuristic — do not take them in the same change.)

**62 · `charter` — `charter/make_skin_sheet.py:36` — the theme comparison sheet crashes and cannot be regenerated**
`FileNotFoundError` on `skins/neon/note_yellow.png`: the script guesses `note_{cls}.png` for
white/blue/yellow, but `make_skins.py:164` writes `note_gold.png`/`body_gold.png` — the manifest maps
class `yellow` → `note_gold.png` and the sheet ignores the manifest. Verified: `skins/neon/` contains
`note_gold.png`, no `note_yellow.png`. Line 59 then opens `{tier}.png` for cool/good/bad/miss, which
no pack has shipped since the instrument-direction rewrite. `reports/skin_samples.png` is dated
**2 Aug 09:49** while `make_skins.py` is **3 Aug 21:36** — the only comparison sheet shows a design
generation that no longer exists.
*Fix:* read `skin.json` and index it instead of guessing — `manifest['notes'][cls]` and
`manifest['lnBody'][cls]`. Delete the judgement-art row and replace it with four filled swatches from
`manifest['tiers']` plus a `judgeColor` chip. Derive `NAMES` from
`sorted(p.name for p in SKINS.iterdir() if p.is_dir())` — the hardcoded list has 6 of the 8 packs
(missing `default` and `o2classic`).

**63 · `charter` — `charter/make_skins.py:1` — the generator writes 24 dead PNGs and a misleading docstring**
The docstring promises a pack contributes "notes, lnBody, keyBeam, hitBurst, rail, flat background,
signal hue, judgement tier palette". Verified: only `NoteFor`/`LnBodyFor` and `HitBurst` are ever
drawn; `Rail`, `RailFlipped`, `Background`, `BgColor` and `KeyBeam` have zero consumers (correct and
deliberate under LOCKED — the generator was never told). Every run writes 24 dead PNGs (8 packs ×
beam/rail/bg) and 3 dead manifest keys.
*Fix:* delete `beam()`, `rail()` and `background()` and the `keyBeam`/`rail`/`background`/`bgColor`
manifest keys; rewrite the docstring to the truth — note art, LN body art, hit burst, `judgeColor`,
`tiers`, `comboStyle`, `animatedHue`. Leave `SkinAssets` alone (it falls back cleanly on missing
keys). Add a comment there noting `judgement`/`judgementVariants`/`grades`/`logo`/`panel`/
`comboDigits`/`comboLabel` are read but produced by no pack.
**Complements finding 57** (which deletes the consumer side) — order does not matter.

**64 · `charter` — `charter/make_skins.py:177` — re-running the skin tool while the game is open can wipe the themes**
`main()` does `shutil.rmtree(target)` then `build_skin(name, spec)` — delete-then-rebuild with no
atomicity. On Windows the realistic trigger is the game holding a handle on a PNG
(`Image.LoadFromFile`, `SkinAssets.cs:413`) while Tom re-runs the script from another terminal:
`rmtree` raises `PermissionError`, the loop dies partway, and the packs already deleted are gone.
`SkinAssets.GetNamed` then falls back to runtime-generated art with nothing announcing it.
*Fix:* the file set is fixed, so simply drop the `rmtree` and overwrite in place. (The temp-dir-swap
alternative is fine but unnecessary here.)

**65 · `charter` — `charter/o2t_format.py:44` — a chart can be written broken and then just not appear**
`ChartFile.validate` is materially weaker than the game's `Chart.Validate` (`ChartModel.cs:33-71`),
which rejects non-positive first/last BPM, negative or non-finite BPM, and non-finite `timeMs`/`t`/`d`.
Python checks none of those (verified — it checks only first-entry-at-0, sort order, column range and
non-negative duration). And `write()` calls `json.dumps` with the default `allow_nan=True`, which
emits bare `NaN`/`Infinity` — not valid JSON, and `System.Text.Json` throws on it. Reachable path:
`bpm = float(np.atleast_1d(tempo)[0])`; the `if bpm <= 0` guard does not catch NaN (`NaN <= 0` is
False) and neither octave `while` terminates on NaN, so it flows straight to disk. The parse failure
is swallowed at `Main.Menu.cs:210` into a one-line `_menuError` and the song simply is not listed.
*Fix:* mirror the C# validator — raise unless `bpm_map[0].bpm > 0` and `bpm_map[-1].bpm > 0`; raise for
any point where `bpm < 0` or `not math.isfinite(bpm)` or `not math.isfinite(time_ms)`; raise for any
note where `not math.isfinite(n.t)` or `not math.isfinite(n.d)`. Add `allow_nan=False` to the
`json.dumps` in `write()` as the belt-and-braces stop.

**66 · `charter` — `charter/build_similarity_index.py:109` — the fingerprint cache has no version or identity stamp**
`cache = FP_DIR / (ojn_path.stem + ".npy")` — a bare filename stem in one flat folder. Two song packs
both containing `o2ma100.ojn` silently share one fingerprint. Nothing records which version of
`fingerprint()` produced a vector, so changing `n_mfcc` mixes vector lengths and `np.stack` (line 150)
raises after re-rendering every uncached song — hours of work, no output. There is also no negative
caching, so the 20 songs that finding 17 currently makes fail are fully re-rendered every run.
*Fix:* `FP_VERSION = 2` (bump whenever `fingerprint()` changes);
`key = hashlib.sha1(str(ojn_path.resolve()).encode()).hexdigest()[:12]`;
`cache = FP_DIR / f'{ojn_path.stem}.{key}.v{FP_VERSION}.npy'`. Skip or reject vectors whose shape
does not match the first before `np.stack`. Write a zero-length marker for songs that fail so they are
skipped on re-runs. Change `index[str(ojn)]` (line 165) to `index[str(ojn.resolve())]` — the game does
`Path.GetFullPath(k)` (`Main.Menu.cs:429`) relative to its own working directory, so a relative root
produces an index that matches nothing.

**67 · `charter` — `charter/analyze_history.py:155` — every song appears twice, split across today's schema change**
`report` groups by the RAW stored `chartKey`, so schema-1 lines (`"Gargoyle|HX"`) and schema-2 lines
(`"Gargoyle|HX|7K"`) become two sections — the progress-over-time view is broken exactly across the
boundary. The C# side already solves this in `PlayHistory.LoadAll`, which recomposes the key from
title+difficulty+keys; Python does not.
*Fix:* add a `chart_key(run)` helper mirroring `RunSummary.KeyOf` — take `run.get("keys") or 7`
(schema 1 predates widths and was all 7-key) and append `"|{keys}K"` unless the stored key already
ends in digit+K — and group on that at line 155. Test (charter has none): add
`charter/tests/test_analyze_history.py` with a two-line fixture (one schema-1, one schema-2 of the
same song) asserting `len(by_chart) == 1`.
**Land with finding 20** — same file, same function family.

**68 · `docs` — `HOW_TO_TEST.md:73` + `README.md:35` — the test counts are 35 and 49 short**
`HOW_TO_TEST` claims 83 tests and `README:35` claims "69/69". The real number is **118**. The section
also omits `--autotest-duo`, `--autotest-input`, `--shots`, `--shots-duo`, `--shots-styles`,
`--profile=NAME`, the bare `--` separator Godot requires, and the DUPLICATE-frame rule that decides
whether a screenshot run counts as evidence.
*Fix:* replace `HOW_TO_TEST.md:71-74` with `dotnet test tests/o2Tom.Core.Tests.csproj  # 118 tests`,
all six Godot self-test flags written with the leading `--`, the three screenshot tours with their
output directories, and a line saying a tour printing DUPLICATE proved nothing. Update
`README.md:35-36` to "118/118 unit tests, headless smoke PASS, `--autotest-duo` and `--autotest-input`
PASS". Text in `a-docs.md` F7.

---

### LOW

**69 · `main-core` — `client/src/Game/Main.cs:1405` — doc comments attached to the wrong members**
Verified: the "Stars earned by one run: 1 at 60%, 2 at 80%, 3 at 95% accuracy" summary sits on
`ProfileSettingsPath`, while `StarsFor` (`Main.Results.cs:313`) is undocumented. `Main.Menu.cs:667-671`
leaves `SlotFor`'s three-line doc orphaned onto `private const int CustomTab = 3`, which now carries
two `<summary>` blocks while `SlotFor` (`:689`) has none.
*Not reproduced:* the claim that the `---- wizard ----` banner at `:1396` heads constants belonging to
`Main.Options.cs` — it heads `_wizardReturn`, a genuine wizard field. Ignore that part.
*Fix:* move the stars doc to `StarsFor` and the `SlotFor` doc to `SlotFor`. (The stale
`Main.DuoRightKeyPool` reference at `DuoSession.cs:214` is fixed by finding 12, which deletes the table.)

**70 · `main-core` — `client/src/Game/Main.cs:192` — three menu-geometry fields are written every frame and read nowhere**
Verified: `_rowHeight`, `_rowFirst` and `_tabRects` are assigned in `DrawMenu`
(`Main.Menu.cs:1165, 1170, 1261, 1262`) and read nowhere — the Zone/HitZone system replaced the
geometry hit test. The comment above them still says "recorded while drawing so the hit test can never
drift from the pixels". `_listRect` in the same block **is** still read, by the headless click test
(`Main.Harness.cs:319`).
*Fix:* delete the three fields, their assignments, and the tab-rect clear loop at
`Main.Menu.cs:1170`; reword the surviving comment to cover `_listRect` alone.

**71 · `main-menu` — `client/src/Game/Main.Menu.cs:463` — favourites have two sources of truth**
`_favKeys` is a `HashSet` rebuilt by `RefreshFavourites` (`:369-370`) whose own comment says the
persisted list is an O(n) scan — but `ApplyFilter` still performs exactly that scan
(`_settings.Favorites.Contains(FavKey(s))`). The draw loop reads the set (`:1293`) and the filter
reads the list, kept in step only because `RefreshFavourites` happens to be called at both current
mutation points; a third would make the star and the favourites view disagree silently. `FavKey`
(`:365`) is a static wrapper returning `entry.FavouriteKey` and nothing else.
*Fix:* `view.Where(s => _favKeys.Contains(s.FavouriteKey))` and delete the `FavKey` wrapper and its
three call sites.

**72 · `main-results` — `client/src/Game/Main.Results.cs:408` — a replay filename is trusted as a path**
`Path.Combine(dir, run.ReplayFile)` with the name taken verbatim from the history line. .NET's
`Path.Combine` discards `dir` entirely when the second argument is rooted, and does not reject `..`.
Not a security concern on a two-person machine, but the field is a FILENAME and nothing enforces it.
*Fix:* `string path = Path.Combine(dir, Path.GetFileName(run.ReplayFile));`, skipping when the result
is empty or equals `dir`. Mirror it in `charter/analyze_history.py:89` with
`user_dir / "replays" / Path(run.get("replayFile", "")).name`.

**73 · `main-options` — `client/src/Game/Main.Options.cs:363` — the Theme Studio slider track is a guessed offset**
The track starts at a hardcoded `cx + 140`, described in the comment as "past the longest label" but
never measured. "Judgement position" is 18 chars; IBM Plex Mono advances 0.6 em, so at `Data` (13 px)
it measures 18 × 7.8 = 140.4 px and overruns the track by 0.4 px. `studio.png` confirms it: that one
row's label touches the slider while every other row has clear air.
*Fix:* measure once —
`float labelW = 0; foreach (string r in StudioRows) labelW = Math.Max(labelW, UiTokens.Data_.GetStringSize(r, HorizontalAlignment.Left, -1, UiTokens.Data).X);
float trackX = cx + labelW + 12; var track = new Rect2(trackX, ry + 4, cx + cw - 56 - trackX, rowH - 8);`
— which also survives any future row label or font-metric change.

**74 · `main-options` — `client/src/Game/Settings.cs:102` — four dead persisted fields plus one measurement nobody sees**
Verified: `LastClockJitterMs` is written once (`Main.Options.cs:416`) and read nowhere. The
pre-profile migration is finished: `LegacySkin`/`LegacyMix`/`LegacyComboScale`/`LegacyComboOpacity`
(`:144-147`) are read only by `MigrateLegacy`, which fires only when `LegacySkin.Length > 0` —
impossible for any file `Save()` has touched since the profile era (`Save` clears both at `:348-349`).
`ThemeProfile.JudgementVariant` (`:48`) is persisted, adjustable by nothing, and selects judgement art
that is never drawn.
*Fix:* delete the four legacy JSON properties, `MigrateLegacy`, its two clearing lines in `Save`, and
`JudgementVariant` (plus its `SkinAssets.Compose` read at `:192-193`). Then either surface
`LastClockJitterMs` beside the wizard's "TAP σ" block (`Main.Options.cs:472` already draws the live
value) or delete the field. Unmapped JSON members are ignored on load, so any old file still opens.
**Supersedes findings 53 and 58** if taken in full — pick one plan, not three.

**75 · `core` — `client/src/Core/Ojn/OjmParser.cs:173` — every payload read allocates exactly what the file claims**
`r.ReadBytes(size)` at `:119` (ParseM30), `r.ReadBytes(chunkSize)` at `:173` (OMC WAV loop) and
`r.ReadBytes(size)` at `:201` (OGG loop) are all unvalidated. `ParseM30` guards only the 52-byte
header (`:108`); `ParseOmc` has no guard at all, and its `oggStart`/`fileSize` (`:149-150`) are
likewise trusted. A truncated or corrupt `.ojm` — the kind that turns up in a downloaded song pack —
requests an arbitrary allocation up to `int.MaxValue`. It runs inside `Task.Run`, so the best case is
a faulted task and a menu error, but on a commit-limited machine an OOM is not worth leaving to chance.
*Fix:* `int Remaining() => (int)Math.Min(int.MaxValue, r.BaseStream.Length - r.BaseStream.Position);`
then `if (size < 0 || size > Remaining()) throw new InvalidDataException($"sample {i}: bad chunk size {size}");`
before each `ReadBytes`. Validate `oggStart` and `fileSize` against `r.BaseStream.Length`. Core is the
tested assembly — cover it with a truncated fixture.

**76 · `core` — `tests/ScoreStateTests.cs` — three documented rules have no assertion**
Verified against the existing 12 test names: (1) the life bar clamps at the **top** (§3.4) — line 143
clamps to `[0, MaxLife]` but no test heals above full (`Life_GoodHealsNothing…` covers the zero end
only); (2) MISS resets the consecutive-COOL counter (§3.3) — GOOD is covered by
`GoodResetsCoolStreak_…`, BAD is implicit, MISS is never asserted; (3) a plain GOOD scores +100 (§4) —
only the pill-converted GOOD asserts 100.
*Fix:* three assertions — `new ScoreState(Rank.Easy)` + 5 COOLs → `Life == 24000`; 14 COOLs + MISS +
15 COOLs → `Pills == 1` not 2; `s.Apply(Good)` → `Score == 100`. (The autoplay-at-exactly-0 harness
assertion and the §7 "Rate mods" doc row from the source finding are handled in
`main-harness`-adjacent work and finding 24 respectively.)

**77 · `charter` — `charter/analyze_history.py:291` — saving the report to a file produces nothing at all**
The report contains `σ` (U+03C3) on every run line and `⚠` in the bias line, and `print(text)` runs
**before** `out.write_text(...)` and before `write_drills`. In the PowerShell console
`sys.stdout.encoding` is utf-8 and it works, but under git-bash — and in any redirect or pipe, where
Python falls back to the locale encoding — it is cp1252 and raises `UnicodeEncodeError`. So
`python charter\analyze_history.py > analysis.txt` produces an empty file, no saved report and no
drills, with a traceback that looks like a code bug. This also violates the project's stated
crash-safety rule (write output to disk first, return it second).
*Fix:* move `out.write_text(text, encoding='utf-8')` **above** `print(text)`, and add
`sys.stdout.reconfigure(encoding='utf-8', errors='replace')` at the top of `main()`. Apply the same
reconfigure to `build_similarity_index.py`, which prints song titles decoded from EUC-KR.

**78 · `docs` — `README.md:13` — the front page understates the project and claims a gate that does not exist**
`charter/` is described as "Offline chart generation" only; it now also holds the similarity index,
skin generation, Mia's art generator, OJN/OJM reading and history analysis, and it has no tests and no
mypy config. The layout block omits `tests/`, `reports/`, `songs/` and `library/`. The milestone table
(`:23-33`) predates profiles, 2-player, key widths, the 100-style gallery, the stats screen and mouse
support, with M4 still reading "playable: 7K".
*Fix:* add `tests/` (118 xunit tests over `client/src/Core`), `reports/` (audits + `shots/`), `songs/`
and `library/` to the layout block; relabel charter as "Python, untested — chart generation, OJN/OJM,
similarity index, skins, history analysis"; change M4 to "shipped: widths 3-7, profiles
(Tom/Mia/2-player), local 2-player, mouse, 100-style judgement gallery, stats screen, self-test +
screenshot harness". The `mypy --strict` clause is handled by finding 25.

---

## Killed

| # | Finding | Reason |
|---|---|---|
| K1 | `timing` / `Settings.cs:97` — add `DisplayOffsetMs` | Adds a new user-facing setting + wizard row for a monitor-lag scenario with **no evidence** it exists on this machine. Spec-completionism; the doc clause is aspirational. Risk med for zero demonstrated symptom. Finding 5 is the offset defect that is real. |
| K2 | `chart-generation` / `generate_from_audio.py:169` — octave guard | **Duplicate** of the better-evidenced `:167` finding (which carries the measured 60.09 BPM). Merged into survivor 61, taking the simpler one-octave fold rather than the unvalidated 120-190 + beat-period heuristic. |
| K3 | `docs` / `charter/analyze_history.py:71` — `--profile` argument | **Duplicate** of survivor 20, which is strictly better specified (multi-profile loop, per-width labels, flat drill output path, `worst_columns` tie). Its HOW_TO_TEST half is folded into 20. |
| K4 | `preview` / `Main.Menu.cs:543` — incremental bank construction (decode 24 samples/frame, ordered by first-use time, half-built-bank guard) | **Fix is a rewrite** of the preview loader, on the main thread, for a hitch. Survivor 50 fixes the same hitch with one long-lived bank + `SetStreams`. |
| K5 | `memory` / `Main.cs:309` — drop `Samples` after bank build | The primary fix changes what the OJN cache is *for* and risks the instant-restart property the cache exists to provide; the alternative ("subtract the live song's bytes from the budget") is cosmetic accounting, not a memory saving. Low impact, unestablished benefit. |
| K6 | `file structure` / `Main.cs:428` — move partial-owned state out of `Main.cs` | Impact low, risk med, and the finding itself says "land it when nothing else is in flight". With many lanes running concurrently this is the single most collision-prone change in the set, for zero user-visible gain. |
| K7 | `replay format` / `HitRecorder.cs:32` — `Tier` string → enum | Risk med (touches the replay schema and four `StatsAggregator` predicates and a test helper) against impact low, and the author concedes it "costs nothing during play". **Risk > impact.** |
| K8 | `test coverage` / `tests/o2Tom.Core.Tests.csproj:14` — extract persistence into Core | The fix is three new Core files (`SettingsModel.cs`, `SettingsStore.cs`, `DuoHistory.cs`) plus shrinking `Settings.cs` to path resolution — **a refactor, not a change**. The one piece worth doing (`Core/DuoHistory`) is already the fix in survivor 3. |
| K9 | `voice pool` / `KeysoundBank.cs:13` — `AudioStreamPolyphonic` alternative | The 2-line pool-size raise (survivor 7) delivers the fix. The polyphonic rewrite replaces the entire voice-search mechanism for the same result. Kept the change, killed the rewrite. |
| K10 | `comments` / `Main.cs:1396` — "`---- wizard ----` banner heads three constants whose implementation is in `Main.Options.cs`" | **Not reproduced.** The banner heads `_wizardReturn` at `:1398`, a genuine wizard field. The rest of that finding survives as 69. |
| K11 | `asset loading` / `Main.Results.cs:339` — unify all three Mia-art caches into `MiaArt.Get` | Cross-lane (GameSession + DuoSession + Main + Main.Results) for "one shared copy of two small PNGs". The certain, zero-risk part — deleting the inline duplicate on the same screen as `MiaStar()` — survives as 45. |
| K12 | `tests` §7 "Rate mods vs windows" row + autoplay harness assertion | Split out: the doc row is folded into survivor 24, the three certain `ScoreState` assertions survive as 76. The harness assertion is left out — it asserts a property (`AUTOPLAY_THRESHOLD = 0`) that no change is plausibly going to break. |

---

## Sequencing hazards (read before dispatching lanes)

1. **Findings 53 · 58 · 74 all touch `Settings.cs`'s legacy/theme block and partly contradict each
   other.** 74 (delete `MigrateLegacy` outright) makes 53 (fix `MigrateLegacy`) moot, and 58 (delete
   `ThemeMix`) overlaps both. Pick **one** plan. Recommended: 74 (delete), which subsumes the other two.
2. **Findings 6 · 7 · 56 all touch `KeysoundBank.Play` / `DuoSession._schedule`.** Order: 7 (pool
   sizes, 2 lines) → 6 (bgm flag on the duo tuple) → 56 (pan), which extends the same tuple and
   signature. Do not run them as independent lanes.
3. **Findings 41 · 42** — 42's second half depends on 41's history cache. Land 41 first.
4. **Findings 20 · 67** — same file, same function family in `analyze_history.py`. One lane, one pass.
5. **Findings 17 · 66** — fixing the OMC offsets (17) makes the 20 previously-failing songs render;
   66's negative caching should land with or after it, not before.
6. **Findings 57 · 63** — complementary (consumer / producer of the dead skin art). Either order.
7. **Finding 5** is the only change that alters when sound is emitted relative to the notechart.
   Land it alone and confirm by ear before anything else in the audio lane.
