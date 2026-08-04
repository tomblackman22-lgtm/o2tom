# Round 3 — adversarial judge verdict

67 findings in, **62 survivors** (after merges/splits), **8 killed**. Every survivor was checked
against the actual file/line, and against the pixels in `reports/shots/` where the finding claimed
pixel evidence. Verification notes below name what I confirmed, not what the reviewer asserted.

Lanes: `session` = GameSession.cs (+ ComboStyles.cs), `duo` = DuoSession.cs + Core/DuoChart.cs,
`main` = Main.cs + Settings.cs (+ AudioClock.cs, UiTokens.cs, UiKit.cs, SkinAssets.cs),
`core` = client/src/Core/** + tests/**.

---

## KILLED

| # | Finding | Why |
|---|---------|-----|
| K1 | **Countdown on every solo entry point + restart** (feel, Main.cs:2369) | Superseded by the duo-scoped version. Adding a mandatory 3 s to `R` — Tom's most-used key in practice — is a regression for the person who actually plays this build. The pause-veil fade half is folded into the duo countdown entry. |
| K2 | **duo performance** (feel, DuoSession.cs:293) | Exact duplicate of the duo-lane entry, which is strictly better specified (also catches the `new[]{_left,_right}` alloc at :158 and the `break` trapped in the else-branch at :322). |
| K3 | **duo results ranked on score** (profiles-kids, Main.cs:2606) | Duplicate. Merged into the duo/main split — its epsilon (0.005, matching DuoSession.cs:453) and its DuoSelfTest assertion were the better spec and were kept. |
| K4 | **both duo sides pink** (profiles-kids, Main.cs:2599) | Duplicate. Merged into the duo/main split; both root causes retained. |
| K5 | **Extract Settings behind `ISettingsStore` for xunit** (correctness, tests) | ~200 lines of refactor across the file that six other surviving fixes edit this round. Risk and collision cost far exceed the value. The BPM-change/STOP half of that finding survives on its own. |
| K6 | **Split Main.cs into partials** (architecture, Main.cs:1) | Correct in principle, wrong round. It would conflict with roughly 30 surviving main-lane edits. Revisit once this batch lands. |
| K7 | **Delete `ThemeProfile.JudgementVariant`** (architecture, Settings.cs:48) | Subsumed by the merged dead-theme-subsystem entry. |
| K8 | **Delete `_skin` field** (architecture, Main.cs:259) + **`DefaultShotSlot()` extraction** (Main.cs:440) | Subsumed — `_skin` into the dead-subsystem entry (grep confirms zero reads), `DefaultShotSlot()` into the DuoSelfTest entry, which already edits one of the five copies. |

### Downscoped rather than killed

- **Kid cover grid** (Main.cs:1601): the 3×2 tile grid + auto-seeding eight favourites into her
  profile is the largest and riskiest UI change proposed. Reduced to a cover thumbnail on the
  existing row — same "pick by picture" value, no layout rework, no writing to her settings.
- **Preview concurrency** (Main.cs:1094): the `Dictionary<string,Task>` rework breaks the in-flight
  hand-off at Main.cs:2067. Reduced to the safe half — make `_ojnCache` a real LRU and raise the cap.
- **BAD hit burst** (DuoSession.cs:199): dropped. It changes solo feel too and is taste; the
  `KeyDown` half is a clear solo/duo parity defect and survives.
- **Results waveform height** (Main.cs:2731): dropped as taste. The SESSION conditions block survives.
- **Volume ramp before `_player.Stop()`** (AudioClock finding): dropped — don't mix a polish change
  into a clock-correctness fix.

---

## VERIFIED SURVIVORS

### HIGH

1. **duo · DuoSession.cs:69** — `Standings` returns `(name, score, pink)` only. `Side.Accuracy`
   already exists at :38-39 and the spine at :435 already ranks on it, but the results screen
   cannot see it. Widen the tuple to carry `Accuracy`.
2. **main · Main.cs:2607** — `int winIdx = a.Score >= b.Score ? 0 : 1` and `by {N} points`, while
   DuoSession.cs:433-435 says in a comment the race is decided on accuracy. `duo_results.png` is
   proof: both cards read ACCURACY 100.0%, 0 MISS, and it says "TOM WINS by 800 points" — Tom had
   6 notes to Mia's 2 (1200 vs 400 = 6×200 vs 2×200).
3. **duo · DuoSession.cs:92** — Settings.cs:236 applies `ApplyMiaDefaults()` to the `duo` profile,
   which sets `GameTheme.ComboStyle` to Unicorn (Settings.cs:255-258); :92 hands player 1 exactly
   that value while :94 hands player 2 `UnicornStyle()`. Same index. Plus `Accent(false)` at :231
   sweeps the full hue circle, so ~1 s in 8 player 1 *is* Mia's pink. `duo_play.png`: both combo
   numbers pink, both name plates pink.
4. **main · Main.cs:2601** — the local `Accent` in `DrawDuoResults` mirrors the same unclamped hue
   cycle. `duo_results.png` renders "TOM WINS" in pink and both card rules pink.
5. **main · Main.cs:131** — card blurb `"SDF vs JKL · same song"`. Real routing (Main.cs:16-26,
   2350-2356): player 1 = S D F Space J K L, player 2 = **numpad** 4/5/6. J K L are Tom's keys.
   `profile_duo.png` confirms the text. DuoSession.cs:8-10 repeats the same stale claim while
   DuoSession.cs:378 correctly prints "NUMPAD 4 5 6" in-song — the game contradicts itself.
6. **main · Main.cs:2229** — `case Key.Escape:` pauses when `_pause == None`, else `AbortToMenu()`
   unconditionally. Esc inside RESTART? or the resume countdown destroys the run.
7. **main · Main.cs:1889, :1931** — `StudioAdjust` and `StudioAction` both call `SaveSettings()`
   unconditionally, and F2 is gated on `_state is State.Menu or State.Playing` (Main.cs:1229).
   Two synchronous `File.WriteAllText` + a `File.Move` on the judgement frame, on key autorepeat.
   Violates locked decision 8 and the rule `FlushSettings` documents about itself.
8. **main · Settings.cs:288** — `offsetChanged` is computed for *any* profile. Two one-keypress
   paths from Mia's card reach it (F1 → Audio offset arrows, ±1 ms and `SaveSettings()` per press;
   F1 → Offset wizard, whose own toast says "— ALL PLAYERS"). `SaveShared` (:205-212) is also a
   bare `File.WriteAllText` while `Save` 20 lines below is deliberately atomic.
9. **main · Main.cs:1331** — 20 bare unmodified letters are commands and `Settings.IsMia` is checked
   **nowhere** in Main.cs (grep: only GameSession.cs, Settings.cs, UiTokens.cs). G cycles her off
   the practice gauge, A turns on autoplay, E loops forever, C opens a modal only Esc/1-60 closes,
   F5 rescans 718 songs, F2 opens a studio whose Reset wipes her theme on one Enter, V hides
   everything.
10. **main · Main.cs:49** — `SelectProfile` reloads settings and rebuilds the menu but resets no
    session field. `_diffFilter` (:188) is `2` = HX forever, so Mia always opens on the hardest
    chart in every pack. `_autoplay`, `_endless`, `_favoritesOnly`, `_similarTo`, `_searchQuery`,
    `_sortMode` all carry across, and `_similarTo` holds a `SongEntry` reference that `BuildMenu`
    (:662) invalidates — it still drives ordering and can never be toggled off.
11. **session · GameSession.cs:381** — `if (headY < -30 || headY > _h + 60) continue;` — an unjudged
    note travels the full 96 px below `_judgeY` plus 60 more, across the key console, for the whole
    MISS window. Long bodies too (`Math.Max(4, headY - tailY)` at :374) over a field drawn full
    height (:282). **Violates locked decision 5** ("Notes vanish at the line"). DuoSession.cs:304-323
    already does it right and its comment says why.
12. **session · GameSession.cs:329** — solo draws a merged 16 px plate starting *at* `_judgeY` with a
    3 px accent line at `_judgeY - 1` and no gap, and lights the per-lane receptors inside that same
    plate. **Locked decision 5 specifies 4 px line → 6 px gap → recessed console**, which is exactly
    what DuoSession.DrawHitBar (:408-428) implements. Duo is canonical (edited 10:39 vs 10:25); solo
    is the stale copy. `_judgeY` does not move.
13. **main · AudioClock.cs:117** — `Update` never checks `_player.Playing`. Once the stream ends
    `GetPlaybackPosition()` returns 0, so `drift ≈ -songLength`, `|drift| > 50` fires the snap branch
    and the song clock jumps to ~0 every frame. `GameSession.Over` is `_songTimeMs > _finishedAt`
    (last note + 1500 ms), so a backing track that ends inside that tail — librosa "own audio"
    library charts — never satisfies it: empty, frozen playfield until Esc.
14. **core · Bms/BmsParser.cs:104** — the `#BPMxx` table is stored with **no `v > 0` guard**, unlike
    the `#BPM` header at :84 (`&& b > 0`) and the hex channel-03 path at :141 (`hexBpm > 0`). A
    `#BPM01 0` on channel 08 sets `bpm = 0` at :206; `timer += … * 60000.0 / bpm` at :196/:200 →
    Infinity → NaN. Every NaN comparison is false, so `Chart.Validate` passes, `Missed(NaN)` is
    never true, and the run can never end.
15. **core · ChartModel.cs:33** — `Validate()` checks version, bpmMap non-empty/starts-at-0/sorted,
    and note column/duration/order. It never checks a BPM *value* and never checks finiteness.
    `{"timeMs":0,"bpm":0}` validates clean, after which `BeatMap.GetBeat` is constant, every note
    judges COOL regardless of timing, and the whole chart draws stacked on the judge line. BPM 0
    must stay legal in the interior — that is how STOPs are encoded (BeatMap.cs:42).
16. **duo · DuoSession.cs:436** — `leftShare = la / (la + ra)`. 95 % vs 80 % — a crushing lead —
    moves the bar 4 % of its length; 96 % vs 92 % moves it 1 %. And it is drawn **vertically**
    (`barY = _h*0.5-90`, `barH = 180`) between two side-by-side fields, so player 1 is on top and
    player 2 on the bottom while their fields are left and right. `duo_play.png`: a meaningless
    purple/pink thermometer. Also nothing in duo ever names the song being played.
17. **session · ComboStyles.cs:296, :364** — both the combo punch and the judgement-word punch feed
    a **truncated integer point size** into `DrawString`. Three consequences: 3 integer steps across
    a 90 ms punch (2 for duo's 34 px word) so the motion visibly stairsteps at 1000 fps; a dynamic
    font rasterises per size, so sweeping 120→132 touches ~13 sizes × 10 digits and rasterises every
    unseen pair **on the frame you hit the note**; and centring recomputes from `scale = size / 100f`
    (:303-307) so digits slide sideways as the size ticks.

### MED

18. **duo · Core/DuoChart.cs:65** — `Thin()` walks `OrderBy(T).ThenBy(Col)` and keeps the first note
    in each gap window, so at every chord the survivor is **always the lowest-numbered lane**.
    `ToThreeLanes` deliberately preserves cross-lane chords (:45-51), so a level 1-3 pattern
    degenerates toward repeated numpad-4. Deterministic, so it is the same biased pattern every
    time. The hold/overlap handling at :69-71 is correct — the defect is purely lane distribution.
    `DuoChartTests.cs` has 8 tests and none of them look at lane distribution.
19. **duo · DuoSession.cs:158, :293, :322, :331** — four per-frame costs in the mode with the
    tightest budget (`Engine.MaxFps = 1000`), all four already solved in solo: `foreach (Side s in
    new[] { _left, _right })` allocates every Update; the note loop starts at index 0 for both sides
    and `continue`s past Done (GameSession.cs:355 keeps a `_drawStart` cursor); `Bursts.RemoveAll(b
    => t - b.t0 > …)` captures `t` so it allocates a closure per side per frame (GameSession.cs:389-392
    uses a prefix trim with an explicit "no closure alloc" comment); and the `headY < -30` break sits
    inside the short-note branch only, so a run of long notes scans to the end of the chart.
20. **duo · DuoSession.cs:182, :186** — `AutoplayStep` discards the `JudgeEvent?` from `Engine.Press`
    and `Engine.Release`, so `Register()` never runs — no judgement word, no burst, no combo punch,
    no recorder. Score and combo still move because `ScoreState.Apply` runs inside the engine, which
    masks it. `Press`/`Release` (:200-209) and GameSession.AutoplayStep (:212-213, :219-220) both do
    it correctly. Pixel-confirmed: `duo_play.png` shows combo 6 and 2, 100 % accuracy, and **not one
    judgement word or spark**. `--shots-duo` runs with `_autoplay = true` (Main.cs:508), so the only
    pixel-verification tour for duo can never show those elements.
21. **duo · DuoSession.cs:199, :204** — `Press` sets `KeyFlashUntil[lane] = t + 90` and `Release` sets
    nothing, while `DrawHitBar` (:424) lights a lane only while `KeyFlashUntil > t`. `Side` has no
    `KeyDown[]`; GameSession does (`_keyDown`, :49, :163, :174, :337). During a long note the duo
    lane lights for 90 ms then goes black while the player is still holding — the one moment they
    most need confirmation, and the only visual difference between holding and having dropped it.
22. **main · Main.cs:2349** — the duo key-routing branch has no autoplay guard; the solo path two
    lines below does (`|| _session.Autoplay`, :2363). During an autoplay demo — which is how
    `--shots-duo` drives the screenshots, and what you'd leave running on the telly — every keypress
    is fed to `_duo.Press`, consuming the next upcoming note at the wrong instant. `Autoplay` is
    already a public init property (DuoSession.cs:192).
23. **main · Main.cs:2006, :2033, :2141, :2186** — every start path is
    `BeginSession → _state = Playing → clock.Start()` with the song already running; the only cushion
    is a 200 ms veil at :3126-3130. Solo gets away with it because whoever pressed Enter has their
    hands on the keys — in duo the *other* player is still finding numpad 4/5/6. The machinery is
    already wired: `PauseState.Countdown` + `_countdownLeft` ticks down and calls `_clock.Resume()`
    (:1172-1181), `DrawPauseOverlay` renders the digit (:3165-3172). Gate on `_duo is not null &&
    !_autoplay` so the shots tour is unchanged. Fold in the veil fade over the final second — that
    improves the existing pause countdown without adding delay anywhere new.
24. **main · Main.cs:2437** — `SaveRunArtifacts` opens `if (_session is null || …) return;` and in duo
    `_session` is **always** null (BeginSession, Main.cs:277). No replay, no history line, nothing.
    `HistoryPath` already resolves to `user://history_duo.jsonl` (:351-352) — the slot exists and is
    never written. Dismiss the results screen and the race is gone.
25. **core · PlayLog.cs:55** — add a `DuoRunSummary` beside `RunSummary` so the duo save path
    (previous entry) has something to append through the existing `PlayHistory.Append` plumbing.
26. **main · Main.cs:438** — `DuoSelfTest` builds its session from `_settings.DuoPlayer2Level` and
    `_settings.DuoPlayer1SevenKey` **loaded off disk**, so `--autotest-duo` coverage depends on a
    settings file not in the repo. Left at level 5 → `DuoChart.Thin` is never called; left at
    `DuoPlayer1SevenKey = false` → the 7-key routing the test's own doc-comment (:434-437) says it
    exists to guard is never exercised. It also only asserts "all COOL" and never inspects the
    generated chart, so lane bias and an accidentally-empty thinned chart both sail through — and an
    empty side is not harmless: `Engine.Finished` is true immediately, so DuoSession.cs:163-164 sets
    `_finishedAt` on the first Update and the song silently ends 1.5 s in.
27. **duo · DuoSession.cs:259** — `totalW = leftField + rightField + SpineW`, `leftX = (w-totalW)/2`,
    never clamped, nothing rescales. With `LaneWidth` at its 80 max (clamped at :91) a 7-key player 1
    needs 560 + 222 + 240 = 1022 px: 1 px from clipping at 1024×768, and `leftX = -111` in a 800×600
    or 960×540 window. The spine text block runs `_h*0.5-124 … _h*0.5+198` and collides with the
    `_h-40` progress readout below ~480 px tall.
28. **main · AudioClock.cs:131** — `_smoothedMs = predicted + drift * 0.05` with a hard snap above
    50 ms. Not monotonic: the correction is up to 2.5 ms while the frame advance at 1000 fps is 1 ms,
    so one negative drift spike returns a song time *smaller* than last frame's — the notefield
    shivers and `Engine.Sweep(t)` is fed a time it already processed. And 5 % **per frame** is a
    ~20 ms time constant at 1000 fps and ~330 ms at 60 fps. Correction: the monotonic clamp must
    apply only to the gentle branch — the `|drift| > 50` snap has to stay able to move backwards or
    desync recovery breaks.
29. **main · Main.cs:2346** — Godot delivers `_unhandled_input` before `_process`, and
    `AudioClock.CurrentMs` just returns the cached `_smoothedMs` that only `Update()` advances. Every
    keypress is stamped with the previous frame boundary's clock. `MonoClock.CurrentMs` is already
    live, so OJN/BMS songs are fine — but the **calibration wizard** runs on AudioClock (:2519), so
    the measured `AudioOffsetMs` inherits the bias and then applies to every song including the
    MonoClock ones that never had it. Sub-ms at 1000 fps; grows whenever frames dip.
30. **session · GameSession.cs:452** — `DrawHud` never checks `Settings.IsMia`. Mia gets Tom's lab
    instrument verbatim: a JUDGEMENT table whose fourth row is MISS in red (`Judge[3]` #E05A6B) with
    a red share bar that visibly grows as she struggles (:456-472), a live ACCURACY %, PILLS, a
    TIMING scale with `mean +0.0ms`, SPEED, and `JAM 0/{limit}` — eleven readouts at 10-13 px, three
    of them measuring how badly she is doing. Her defaults already put her on the practice gauge so
    she cannot fail (Settings.cs:253) and the HUD never says so.
31. **main · Main.cs:2677** — `DrawResults` is a diagnostic report. Everything on it measures error:
    accuracy to two decimals, "DENSITY · HIT ERROR ±120 MS", EARLY/LATE, `mean +0.0 ms σ 0.0 ms`,
    per-column accuracy. `results.png` proves it — a flawless 100.00 % S+ run renders as a
    spreadsheet whose largest celebratory element is "S+" at 22 px, with "NEW BEST" at 13 px in a
    corner. Nothing accumulates across runs. Branch on `Settings.IsMia`; Tom's screen untouched.
32. **main · UiTokens.cs:25 (+ Main.cs:1553 draw sites)** — `Micro = 10` in `Muted` #5A6472 on `Void`
    #0A0C0F is ≈**3.3:1** (measured), below AA and far under the large-text exemption. That exact
    pair carries the profile-card blurbs (Main.cs:133), the whole 20-item menu legend (:1737-1747)
    and the in-song key hint (DuoSession.cs:381). The vocabulary is untranslated O2Jam jargon:
    `EX/NX/HX` (:1553), "gauge", "hi-speed", "σ", "endless", "autoplay", "custom level 1–60". The
    tabs array is a hardcoded literal and `SlotFor` (:1133) matches on the real `DiffName`, so
    relabelling to EASY/NORMAL/HARD moves nothing downstream.
33. **main · Main.cs:964** — `ApplyFilter` ends with `_menuIndex = Math.Clamp(…)`, so the cursor is
    thrown away on every re-filter/sort. Callers: V favourites (:1334), Tab genre (:1335), O sort
    (:1339), Esc clear (:1441). Cycling sort while sitting on a song moves you to whatever now
    occupies the old numeric index.
34. **main · Main.cs:1327** — `/`, V, Tab, O, T, F1, F5, F, S, E, A, B, G, P, C are all bare letters,
    so there is no type-to-jump and no A-Z index. 718 songs title-sorted (`menu.png` header confirms
    "718 SONGS"); reaching X costs ~70 PageDowns. Shift+letter is free — the existing shortcuts just
    need `!key.ShiftPressed` (O and Tab already use Shift for reverse, so exempt those).
35. **main · Main.cs:1133** — `SlotFor` silently falls back to `Slots[Math.Min(_diffFilter, count-1)]`
    when the wanted difficulty is missing, so on the HX tab a song with only EX/NX quietly plays NX
    and the detail pane's "level" row (:1713) prints the fallback level as if it were HX. Separately
    the badges are positioned by slot index (:1663-1670), not by difficulty, so a song missing NX
    renders HX in column 2 while its neighbours render it in column 3 — the badge grid shimmers as
    you scroll.
36. **main · Main.cs:1965, :1988, :2927, :2933, :3116, :1758, :2545 + UiKit.cs:57** —
    `UiTokens.ProfileSignal` (amber Tom / pink Mia) is honoured only on the profile screen and menu
    (:84, :1500, :1565, :1576, :1627). Every other selection accent and live indicator still uses raw
    `UiTokens.Signal`, so Mia's pink snaps back to amber the moment she leaves the menu.
37. **main · Settings.cs:229** — `existed = File.Exists(p)` is set before deserialising; when the
    parse throws, the catch quarantines the file with `File.Move(… ".bad")` but never resets
    `existed`. So `if (!existed && (IsMia || ActiveProfile == "duo")) s.ApplyMiaDefaults();` (:236) is
    skipped even though the file is now gone and this genuinely is a first run. Mia boots into
    Survival gauge with the default combo theme, and the next `Save()` writes that back as chosen.
38. **main · Main.cs:2581, :334** — `ResultsInput`'s Escape nulls `_session` but **not** `_duo`
    (unlike `AbortToMenu`, :2408-2409), so a finished duo run's two JudgeEngines, both charts and an
    `OjnAudioContext` pointing at an already-QueueFree'd bank stay reachable for the whole menu
    session. Separately `_Notification` handles only `NotificationWMCloseRequest` and only calls
    `FlushSettings` — `_player.Stream` (assigned at :2002) is never cleared and there is no teardown
    on any of the six `GetTree().Quit()` paths.
39. **session · GameSession.cs:605** — `docs/o2jam-behaviour.md` §3.1 (line 155-156) records that the
    O2Jam counter has display threshold 2 and shows `combo − 1`, and §7's decision table (line 276)
    lists it as **Replicate (cosmetic fidelity)**. The threshold is implemented (`if (Score.Combo > 1)`
    at :595) but the value is not: `_comboText = $"{_comboKey}"`. `duo_play.png` confirms — score 1200
    = 6 COOLs × 200 and the counter reads 6 where O2Jam would read 5. Display-only; `Score.Combo`,
    `MaxCombo`, the 92 tests and every saved `RunSummary` are untouched, so locked decision 1 holds.
40. **duo · DuoSession.cs:360** — same defect, `$"{s.Score.Combo}"`.
41. **core · tests/JudgeEngineTests.cs:8** — every case runs at a flat 120 BPM (the helper hardcodes
    it at :13), so no test ever drives `JudgeEngine` over a BPM change or a BPM-0 STOP. §1.2's
    headline claim — windows follow the BPM at the note "including mid-song changes" — is only proven
    with two *separate constant-BPM* maps (JudgementTests.cs:74-82). That gap is exactly why the two
    degenerate-tempo bugs above went unnoticed.
42. **main · Main.cs:1602** — the library is 718 text rows sorted by title, and this corpus is full of
    `%10`, `-1`, `0x1311` and Korean (`menu.png`). Exactly one cover is on screen at a time — the
    selected song's, in the detail pane (:1693-1694) — even though `GetCover` already caches 48
    behind FIFO eviction. A pre-reader's only usable signal is rendered once per screen, for the row
    she is already standing on.

### LOW

43. **main · Main.cs:1616** — `maxVisible` (≈12 rows at 720p, 20+ at 1440p) is computed only inside
    `DrawMenu` and never stored, while paging is hardcoded to 10 at both call sites (:1315-1316,
    :1357-1358). On a tall window a "page" is less than one screen, and there is no coarser tier.
44. **main · Main.cs:1657** — rows always draw `slot.Notes` regardless of sort mode, but there are six
    modes (:877-886). Under `sort bpm`, `sort recent` or `sort best acc` the value the list is ordered
    by appears nowhere, so the ordering looks arbitrary.
45. **main · Main.cs:1670** — nothing is drawn after the row loop; the list's right edge is bare
    (`menu.png`). The window is always centred on the cursor, so mid-list there is no sense of
    position in 718 songs — the only signal is the micro "1/718" up at :1584.
46. **main · Main.cs:2716** — `results.png` at 1280×720: the left column ends ~y=470 and the next mark
    is the footer at y=692. Roughly a third of the highest-value screen is empty, and the screen never
    states judge mode, gauge, hi-speed, offset or date — all of which decide whether a score is
    comparable, and all already in `_settings`.
47. **main · Main.cs:1087, :233-242** — `CacheOjn` is a 4-entry FIFO that never promotes on hit, so
    bouncing between five neighbours re-parses constantly.
48. **main · Main.cs:2006** — the session-start epilogue (`CaptureHistoryBaseline`; `_pause = None`;
    `_state = Playing`; `clock.Start()`; `TickSession`) is duplicated at :2006-2010, :2033-2037,
    :2141-2146, :2186-2190 and :2395-2396; the pause-entry sequence at :2234-2236, :2248-2250, :2265.
    Extracting `BeginRun`/`PauseRun` first turns the duo-countdown fix (#23) from five edits into one.
49. **main · Settings.cs:8 (+ SkinAssets.cs, Main.cs:585/1803/1847)** — the retired theme subsystem has
    no UI writer: `StudioRows` (:1819-1826) is combo theme + 6 sliders + reset + 3 presets, confirmed,
    so no user action can set a component mix. Grep confirms the whole codebase reads exactly **four**
    SkinAssets members — `NoteByCol`, `LnBodyByCol`, `HitBurst`, `DefaultComboStyle`. Dead but still
    loaded/generated: KeyBeam, Judgement, JudgementVariants, Grades, PanelTex, Background, BgColor,
    ComboDigits, ComboLabel, Logo, Rail/RailFlipped, TierColors, LaneColors, JudgeLineColor,
    ComboAccent, HudAccent, MakeBeamTexture, MakeRailTexture. `_skin` (Main.cs:259) is assigned once
    at :1803 and read zero times. `SkinAssets.Compose` still does seven per-component lookups per
    rebuild. On a commit-limited machine this is PNGs decoded and held that are never drawn.
50. **main · Main.cs:169** — grep finds **zero** `IsWizard = true` assignments anywhere, so
    `SongEntry.IsWizard` is permanently false. Unreachable: the three filter escapes (:930/:932/:934),
    the `double.MaxValue` similar-ranking case (:952), the `OrderByDescending` pin (:886), the entire
    wizard row branch in the list draw (:1631-1641), the Enter/Activate guards, the detail-pane
    guards, and the `!s.IsWizard` term in all five tour queries. (The audit's older "similar-mode
    lands on the wizard" symptom is genuinely gone — the wizard moved to Settings, BuildMenu:665.)
51. **main · Main.cs:3176** — `float hintX = _w / 2 - 120;` feeds all three pause KeyRows and the
    confirm row. Row 1 is ~380 px wide and spills right of centre while "Esc menu" (~90 px) huddles
    left, under a properly centred title. `UiKit.KeyRow` returns void; `KeyCap` already returns its
    advance, so a `KeyRowWidth` measure is a few lines.
52. **main · Main.cs:3112-3119** — the loading screen draws wordmark + spinner + "loading keysounds",
    but the router at :1249-1263 **does** support Esc during Loading (it parks the parse). No visible
    way out of a slow parse. The copy also lies: BMS has no keysound bank at that point.
53. **main · Main.cs:135, :1763, :1991, :3170, :2884-2885** — legend idiom drifts three ways: three
    legends are flat muted strings with `·`/`-` separators while every other screen uses the two-tone
    `UiKit.KeyRow`; the countdown's "resuming" is micro-size but lowercase, dodging the
    `UiTokens.MicroLabel` uppercase idiom; settings values mix register ("ON (loop + 2 s gap)" vs "off").
54. **main · Main.cs:3081, :2937** — Stats exits on Esc **or T** (:1245-1246) but its legend shows only
    "Esc back". Settings exits on Esc **or F1** (:2854), and its last row is Enter-actionable
    (:2860-2864), neither in the legend.
55. **main · Main.cs:3082** — `"regenerate drills: python charter\\analyze_history.py"` is drawn next
    to the Esc legend on the stats screen. A finished product does not ship shell invocations.
56. **main · Main.cs:3009** — the per-chart table header ends `best score` left-flush while the rows
    render `{chart.BestScore,10}` right-aligned in a mono face — the header floats a character left of
    its own numbers.
57. **main · Main.cs:2723, :2726, :3167** — the type scale is 10/13/16/22/40/120 (UiTokens.cs:25-30)
    but the literal `56` is an undocumented sixth step in two unrelated screens. UiTokens.cs:9 states
    that hardcoded sizes outside the tokens are a defect. (The audit's other half — snapping profile
    card names 34→40 — is correctly dropped: the duo card renders at 26 deliberately.)
58. **session · ComboStyles.cs:292** — `animY = -14f * MathF.Sin((1f - pulse) * MathF.PI)`. `pulse`
    runs 1→0 over 90 ms, so displacement is **0 at the instant of the hit**, peaks at pulse = 0.5
    (45 ms *after*), and returns to 0. Affects the whole Bounce family including "Unicorn Sparkle",
    which is duo's hardcoded right-hand style (DuoSession.cs:112-116).
59. **session · GameSession.cs:248** — `MiaTex` only populates its cache on the success path. If
    `star.png`/`unicorn.png` is missing, every frame does a fresh `File.Exists` — called from `Draw`
    at a 1000 fps cap. If the PNG exists but is corrupt, `Image.LoadFromFile` returns null and the
    game attempts a full decode every frame forever. (Currently latent — both assets render in the
    shots — but it is a real resource bug.)
60. **duo · DuoSession.cs:237** — the identical `Art` helper, called once per side per frame.
61. **session · GameSession.cs:262** — `Draw(CanvasItem c, Font font)`: grep shows `font` on the
    signature line and nowhere else; the body uses `UiTokens.Data_` directly. `DuoSession.Draw`
    got this right. Also the `SetSkin` doc at :45 still says "Hot-swap the visual theme mid-song
    (N key)" — there is no N binding; `[`/`]` cycle combo styles without touching the skin.
62. **main · Main.cs:3151, :580, :7-11, :2662** — four comment/naming drifts a future session will
    trust: `DrawSpeedFlash` draws *every* `Flash()` message; `ApplyShotTheme`'s doc cites a studio
    "All row" that does not exist; the class doc says `Menu → (Wizard | Loading → Playing) → Results,
    plus Stats` while the enum at :14 is `{ Profile, Menu, Wizard, Loading, Playing, Results, Stats,
    Options }` and duo play is not mentioned at all; `_resultsCurveFor` is typed `object?` but is
    always a `GameSession`.
