# Round-3 salvage: which 3-Aug audit findings survive the current code

Re-checked 2026-08-04 against the build with duo mode, the hit bar, shared calibration and
profiles. Sources re-read line by line: `client/src/Game/Main.cs` (now **3,290** lines, was 3,009),
`SkinAssets.cs`, `Settings.cs`, `GameSession.cs`, `DuoSession.cs`, `UiKit.cs`, `UiTokens.cs`,
plus `reports/shots/menu.png` and `reports/shots/results.png` for visual confirmation.

**Result: 24 of the original 27 findings survive.** Every line number below is the CURRENT one.
Nothing here touches Core, judgement semantics, or a LOCKED DECISION.

---

## Dropped (already fixed / now wrong)

| Original | Why it's gone |
|---|---|
| library-ux #5 — "Similar-mode (S) lands the cursor on the offset wizard; wizard pollutes every filtered view" | **Fixed.** The wizard is no longer a song-list entry — `BuildMenu` (Main.cs:665) says *"the offset wizard lives in Settings now — it's a tool, not a song"*, and grep finds **zero** `IsWizard = true` assignments anywhere. With no wizard row, `_menuIndex = 0` after S now lands on the target song itself (self-similarity scores `double.MaxValue`), which is the correct anchor the finding asked for. The dead residue is re-raised below as **L5′**. |
| screens #9 (part) — "snap profile card names 34 → JudgementSize (40)" | **Now wrong.** The duo card deliberately renders at 26 (Main.cs:131, `duo ? 26 : 34`) because "TOM VS MIA" needs the room, and the card narrowed to 220 px. Card sizes are fit-driven on purpose. The *other* half of the finding (a `Hero` token for the twice-repeated literal 56) is still good and is kept below. |
| screens #10 (part a, profile-footer half) | Kept — see S10. Only the "snap to 40" sub-item above was dropped. |

---

## Architecture (9 findings, all survive)

### A1. SkinAssets: ~60% of the loader is still dead
`client/src/Game/SkinAssets.cs:19-102` (members), `:209-222` (MakeRailTexture), `:240-336` (loader
branches), `:416-430` (MakeBeamTexture).
Re-verified by grep across `client/src` **including the new DuoSession**: the entire codebase reads
exactly four members — `NoteByCol` (GameSession.cs:363, DuoSession.cs:301), `LnBodyByCol`
(GameSession.cs:373, DuoSession.cs:314), `HitBurst` (GameSession.cs:410, DuoSession.cs:349), and
`DefaultComboStyle` (Main.cs:586). Duo mode did **not** revive any of the dead members.
Dead: `KeyBeam`, `Judgement`, `JudgementVariants` (+ `LoadJudgementSet`), `Grades`, `PanelTex`,
`Background`, `BgColor`, `ComboDigits`, `ComboLabel`, `Logo`, `Rail`/`RailFlipped` (+
`MakeRailTexture`), `TierColors`, `LaneColors` (+ `SampleColor`), `JudgeLineColor`, `ComboAccent`,
`HudAccent`, and the whole animated-hue block (`HueAccents/HueLanes/HueJudgeLine/HueCombo/
AnimatedHue`, `Rainbow`, `HudAccentLive/JudgeLineLive/ComboAccentLive/LaneLive`).
**Fix:** delete them plus their loader branches and generators; keep the four live members and the
`GetNamed`/`LoadFromDir`/`Default` plumbing. ~449 → ~200 lines. Unknown `skin.json` keys are ignored
by the JSON reader, so no pack edits. Also fix the class doc (lines 7-14) which still sells the
"beams / classic pack repacking" story.
**Impact high · Risk low** (dead-by-grep, compile-checked, no Core test touches the Game layer).

### A2. Retired theme-mixing system survives with no UI writer
`Settings.cs:8-26, 38, 54-68, 73, 82, 125, 267-268, 274-278`; `Main.cs:585` (`p.Mix = new ThemeMix()`
in `ApplyShotTheme` — the last live write), `Main.cs:1847` (`(p.Mix.Any() ? " (mixed)" : "")`),
`SkinAssets.cs:140-182` (`Compose` — seven per-component `GetNamed` lookups), called at
`Main.cs:1803-1804`.
`StudioRows` (Main.cs:1819-1826) is now confirmed to be *only* combo theme + 6 sliders + reset + 3
presets — no row can write a component mix. The remaining writers are the shots tour clearing it and
the legacy migration (`MigrateLegacy`, Settings.cs:264-282) importing a `themeMix` key that `Save()`
nulls out (Settings.cs:301).
**Fix:** delete `ThemeMix`, `ThemeProfile.Mix`, `ComponentSkin`, `LegacyMix` + its migration block,
the `" (mixed)"` suffix, and the `p.Mix = new ThemeMix()` line; replace `SkinAssets.Compose(profile,
dir)` with `SkinAssets.GetNamed(profile.Skin, dir)`. Old JSON with `mix`/`themeMix` still loads
(unknown members ignored).
**Impact high · Risk low** — `--shots` / `--shots-styles` exercise `ApplyShotTheme` end-to-end.

### A3. `ThemeProfile.JudgementVariant` is a dead persisted setting
`Settings.cs:48` (property), `:74` (Clone), `:88` (CopyFrom); sole consumer `SkinAssets.cs:151-153`,
which selects judgement *art* that nothing renders (judgement words are text via
`ComboStyles.DrawWord`). No input path writes it — the studio's variant row is now "Judgement size"
(Main.cs:1822).
**Fix:** delete the property and its three references. Old JSON still loads.
**Impact med · Risk low.**

### A4. `Main._skin` is assigned but never read
`Main.cs:259` (field, comment "menu/dashboard context"), `Main.cs:1803` (the only assignment, in
`RebuildSkin`). Grep confirms **zero** reads. The menu draws the hardcoded base UI (LOCKED #2), so
composing a `MenuTheme` skin on every rebuild is wasted work and the comment is actively misleading.
Related: `StudioAdjust`/`StudioAction` call `RebuildSkin()` on every keypress (Main.cs:1889, 1932)
although no studio row changes anything skin-derived (ComboStyle is read per frame).
**Fix:** delete the field and line 1803; `RebuildSkin` becomes
`{ _gameSkin = ...; _session?.SetSkin(_gameSkin); }`. Drop the `RebuildSkin()` call from
`StudioAdjust` (keep `SaveSettings()`); keeping the one in `StudioAction` is fine if you want the
preset-recall path conservative.
**Impact med · Risk low** — `_gameSkin` (read at Main.cs:287, 589, 1805, 3123) is untouched.

### A5. `GameSession.Draw(CanvasItem c, Font font)` — `font` unused; `SetSkin` doc names a dead key
`GameSession.cs:262` (signature — grep shows `font` appears on the signature line and **nowhere else**
in the file; the body uses `UiTokens.Data_` directly), call site `Main.cs:3122`.
`GameSession.cs:45` still reads *"Hot-swap the visual theme mid-song (N key)"* — there is no N
binding; `[`/`]` cycle combo styles without touching the skin, and only the F2 studio / `RebuildSkin`
call `SetSkin`. Note the new `DuoSession.Draw(CanvasItem c, SkinAssets skin)` (DuoSession.cs:247) got
this right, which makes the solo signature the odd one out.
**Fix:** `Draw(CanvasItem c)`, update the one call site, reword the doc.
**Impact low · Risk low.**

### A6. Main.cs should be split into partial-class files along its region seams
`client/src/Game/Main.cs` — **3,290 lines, up from 3,009 since the audit**; duo mode landed inside the
same file. Banner-comment regions are still clean seams: profile (:33-140), tours + autotest +
scan-songs (:430-660, :3230-3290), menu build/preview (:660-1120), input + state machine (:1140-1490),
menu drawing (:1490-1770), theme studio (:1810-1995), session lifecycle (:1996-2420), wizard
(:2500-2570), results (:2660-2845), options (:2845-2940), stats (:2940-3085), core drawing/overlays
(:3090-3230). The class is already `partial` (Godot source generators require it), so the split is free.
**Fix:** move regions verbatim into `Main.Menu.cs`, `Main.Studio.cs`, `Main.Session.cs`,
`Main.Screens.cs`, `Main.Tours.cs`. State fields already sit next to their regions. No csproj change
(SDK-style glob).
**Impact high · Risk low** — pure mechanical move; `--smoke` / `--autotest` / `--autotest-duo` verify.

### A7. Session-start epilogue duplicated five times; pause-entry three times
Run-start tail (`CaptureHistoryBaseline(...); _pause = PauseState.None; _state = State.Playing;
_clock.Start(); _session.Update(...)`) at `Main.cs:2006-2008`, `:2033-2035`, `:2141-2145`,
`:2186-2190`, and the restart branch `:2395-2396` (which skips the baseline by design).
Pause-entry (`_clock.Pause(); _keysoundBank?.SetPaused(true); _pause = PauseState.Paused;`) at
`:2234-2236`, `:2248-2250`, `:2265`.
Five near-identical tails invite drift — a future fix to the first `Update` offset call must land five
times, and the restart copy already silently diverges (intentionally, but invisibly).
**Fix:** extract `private void BeginRun(IClock clock, string? historyTitle, string? historyDiff)`
(null title = skip baseline) and `private void PauseRun()`. Clock construction stays at the call sites.
**Impact med · Risk low** — covered by `--autotest` and `--autotest-ojn`.

### A8. "Default test chart" discovery query duplicated in FIVE harnesses (was three)
Identical `_songs.Where(s => !s.IsWizard && !s.Title.StartsWith("[TRAINING]")).SelectMany(s => s.Slots)
.LastOrDefault(s => s.TestChart is not null)` at `Main.cs:440` (autotest chart), `:505`, `:557`,
`:631` (style-shots), `:3256`. **The duo tour added copies since the audit** — the drift the finding
predicted is already happening.
**Fix:** extract `private DiffSlot? DefaultShotSlot()`; keep each harness's own null-handling
(their failure messages differ deliberately).
**Impact low-med · Risk low.**

### A9. Naming drift and misleading comments (bundle)
- `Main.cs:3151` `DrawSpeedFlash()` draws **every** `Flash()` message — quit-arm, custom-level hint,
  combo-style name, volume, P1/P2 speed, custom remix banner. Rename to `DrawFlash`.
- `Main.cs:580` — `ApplyShotTheme` doc says *"exactly like the studio's All row"*; the studio has no
  All row (rows at :1819-1826).
- `Main.cs:7-11` — class doc says "Menu → (Wizard | Loading → Playing) → Results, plus Stats" but the
  `State` enum at :14 is `{ Profile, Menu, Wizard, Loading, Playing, Results, Stats, Options }` —
  `Profile` (the boot screen) and `Options` are both missing, and duo play isn't mentioned at all.
- `Main.cs:2662` — `private object? _resultsCurveFor` is always a `GameSession`; type it `GameSession?`.
**Impact low · Risk low** — but these are exactly the comments the next session trusts and gets burned by.

---

## Library UX at 718 songs (7 survive, 1 replaced)

### L1. No letter-jump — 718 title-sorted songs are ~72 PageDowns away
`Main.cs:1327-1345` (letter keys all consumed as shortcuts: `/`, V, Tab, O, T, F1, F5, then F, S, E,
A, B, G, P, C), `:1350-1353` (nav switch). Confirmed in `menu.png`: "718 SONGS · 1/718 · SORT TITLE".
Reaching an "X" title from the top costs ~70 PageDown presses or ~30 s of held Down. Biggest daily
friction at this scale.
**Fix:** Shift+letter = jump to the next title starting with that letter (cycles, wraps). Guard the
existing letter shortcuts with `!key.ShiftPressed`; leave `O` and `Tab` exempt (they already use
Shift for reverse). ~15 lines in the nav switch; works under any sort mode.
**Impact high · Risk low.**

### L2. PageUp/PageDown hardcoded to ±10, decoupled from the visible window
`Main.cs:1313-1314` (search mode), `:1352-1353` (nav mode), `:1617` (`maxVisible = max(4, (_h - 104
- 64) / 44)` — computed only inside `DrawMenu`, never stored). ~12 rows at 720p, ~20+ at 1440p, but a
"page" always moves 10, and there is no coarse tier at all.
**Fix:** cache the draw-time value into a field (`_pageSize`, default 10) and use
`MoveSelection(±_pageSize)` at both sites. Add Ctrl+PageUp/Down = ±10 % of `_filtered.Count`.
**Impact med · Risk low.**

### L3. No scroll-position indicator on the list
`Main.cs:1617-1670` (row loop; **nothing is drawn after it**), `:1584-1585` (the only signal is the
micro counter top-left). Confirmed in `menu.png`: the list's right edge is bare. Mid-list you have no
spatial sense of position in 718 songs.
**Fix:** after the row loop draw a 2 px track + thumb on the list's right edge — track in
`UiTokens.Rule`, thumb offset `first / _filtered.Count`, height `max(12, maxVisible / _filtered.Count
* trackH)` in `UiTokens.Muted`. Skip when `_filtered.Count <= maxVisible`. Pure decoration on
existing primitives.
**Impact med · Risk low.**

### L4. Cursor position is thrown away on every re-filter/sort
`Main.cs:963` (`ApplyFilter` ends with `_menuIndex = Math.Clamp(_menuIndex, 0, ...)`), callers at
`:1334` (V favourites), `:1335` (Tab genre), `:1339` (O sort), `:1441` (Esc clear). Cycling sort to
"level" to see where the current song ranks instantly loses the song; at 718 songs relocating it costs
a search.
**Fix:** in `ApplyFilter`, capture `SongEntry? keep = _filtered.ElementAtOrDefault(_menuIndex)` at
entry; after rebuilding, `int i = keep is null ? -1 : _filtered.IndexOf(keep); _menuIndex = i >= 0 ? i
: Math.Clamp(...)`. Reference equality is safe — `SongEntry` instances are stable until F5 `BuildMenu`.
**Impact high · Risk low.**

### L5′. (replaces library-ux #5) The whole `IsWizard` machinery is now dead code
The wizard left the song list (`Main.cs:665`) and **nothing assigns `IsWizard = true` anywhere**, so
every one of these is unreachable: `SongEntry.IsWizard` (`:169`), the three `s.IsWizard ||` filter
escapes in `ApplyFilter` (`:930`, `:932`, `:934`), the `double.MaxValue` similar-ranking special case
(`:952`), the `OrderByDescending(s => s.IsWizard)` pin (`:886`), the whole wizard row branch in the
list draw (`:1631-1641`), the wizard branches in `Activate`/Enter (`:1078`, `:1366`, `:1376`, `:1410`),
the detail-pane guards (`:1691`, `:1693`), and the `!s.IsWizard` term in all five tour queries
(A8). The list-draw branch in particular renders a "offset wizard" row that can never appear.
**Fix:** delete `SongEntry.IsWizard` and every guard; the five tour queries keep only the
`[TRAINING]` filter. Compiler proves the deletion.
**Impact med · Risk low** — the wizard stays reachable from Settings (`OptionsInput`, Enter on the
last row) exactly as it is today.

### L6. Missing-HX fallback is silent, and badge columns don't line up across rows
`Main.cs:1774-1781` (`SlotFor` silently falls back to `entry.Slots[Math.Min(_diffFilter, count-1)]`),
`:1663-1670` (badges positioned by slot **index**, not difficulty), `:1713` (detail "level" row prints
the fallback level with no name). On the HX tab a song with only EX/NX silently selects NX, the detail
pane says "level 15" as if it were HX, and Enter plays NX with zero indication. Separately, OJN slots
skip empty charts, so a song missing NX renders HX in column 2 while its neighbours render HX in
column 3 — the badge grid shimmers as you scroll.
**Fix:** (a) for OJN entries render three *fixed* columns keyed by `DiffName` (EX/NX/HX) with a muted
"·" in missing columns — a blank HX column under the active HX tab makes the fallback instantly
visible; non-OJN single-slot songs keep index layout. (b) when `infoSlot.DiffName` differs from the
active tab, render the level row as `15 · NX` in `UiTokens.Muted`.
**Impact high · Risk low.**

### L7. Preview pipeline: one in-flight parse blocks the next; the cache is a 4-entry FIFO
`Main.cs:1094-1097` (`StartPreview` bails and sets `_previewForIndex = -1` to retry while any
`_previewLoadTask` runs), `:233-242` (`CacheOjn` evicts `_ojnCacheOrder[0]`, cap 4, **never bumps on
hit**), `:1087` (cache hit doesn't touch order). Scroll from song A (big OJM, 1-3 s parse) to song B
and B cannot even start until A finishes: worst case = A's remaining parse + B's full parse + the
700 ms dwell, i.e. 3-5 s of silence at exactly the moment previews matter. Bouncing between five
neighbours re-parses constantly.
**Fix:** (a) keep the stale task running (its result still banks into the cache) but allow one
*additional* concurrent load — replace the `_previewLoadTask`/`_previewLoadPath` pair with a
`Dictionary<string, Task<OjnData>>` capped at 2; `PreviewTick` reaps completed entries into the cache
and builds the preview only if the key matches the current selection. (b) make `CacheOjn` LRU (move
the key to the end of `_ojnCacheOrder` on hit) and raise the cap to 8.
**Impact high · Risk med** — reap carefully and keep the corrupt-OJM warning path (`:1042-1044`);
also keep the hand-off at `:2067-2071` where `Activate` steals an in-flight preview task.

### L8. Sorting by bpm / recent / best-acc gives a list you can't verify
`Main.cs:877-886` (six sort modes), `:1657-1658` (rows always draw `slot.Notes` in the data column).
Under `sort bpm` / `sort recent` / `sort best acc` the value the list is ordered by appears nowhere,
so the ordering looks arbitrary and comparing neighbours needs selecting each row.
**Fix:** when the active mode is `bpm`/`recent`/`best acc`, repurpose the existing notes column
(`notesX`, same width/alignment/style) for the sort key: `{Bpm:F0}`, a compact age ("2d"/"3w"/"—"),
or `{BestAcc:P1}` ("—" if unplayed) via the already-written `Best(s)` helper hoisted to a shared
method. `title`/`level`/`notes` keep the notes count. Zero new layout.
**Impact med · Risk low.**

---

## Screens (10 survive, one narrowed)

### S1. Mia's pink accent is still missing everywhere outside the menu
`UiTokens.ProfileSignal` (UiTokens.cs:140, amber Tom / pink Mia) is honoured only on the profile
screen and the menu (`Main.cs:84, 1500, 1565, 1576, 1627`). Raw `UiTokens.Signal` is still used for
selection accents and live indicators on:
`Main.cs:1758` (custom-level popup edge), `:1965` + `:1988` (Theme Studio selected row + value),
`:2545` (wizard beat tick), `:2927` + `:2933` (Settings selected-row rule + value), `:3116` (loading
spinner), and `UiKit.cs:57` (`Slider` fill, used by the studio). Optionally `Main.cs:2714` ("NEW BEST").
Mia gets a pink menu, then an amber Settings / Studio / Wizard / Loading — her identity breaks the
moment she leaves the menu.
**Fix:** swap those to `UiTokens.ProfileSignal` (selection accents and live indicators only —
judgement and difficulty colours untouched). For `UiKit.Slider`, either read `ProfileSignal` or take
an optional colour parameter.
**Impact high · Risk low** — mechanical token swap, no layout change.

### S2. Esc inside RESTART? / the resume countdown still aborts the whole run
`Main.cs:2229-2242`. `case Key.Escape:` pauses when `_pause == None`, **else calls `AbortToMenu()`
unconditionally** — so in `ConfirmRestart` or `Countdown` a reflexive Esc (the universal "close this
dialog" key) destroys the run, and neither overlay hints Esc is live there. Everywhere else Esc backs
out one level (menu Esc ladder, wizard cancel, loading cancel, and `Key.R`/`Key.Ctrl` themselves
already do `ConfirmRestart → Paused` at `:2262` and `:2255-2258`).
**Fix:** `case Key.Escape:` → `None` ⇒ pause; `Paused` ⇒ `AbortToMenu()`; else (`ConfirmRestart` /
`Countdown`) ⇒ `_pause = PauseState.Paused;`. The hinted Esc-Esc exit from play still works.
**Impact high · Risk low** — three-line branch; matches the file's own comment at `:2230-2231`
("one stray Esc must never destroy a run").

### S3. Pause overlay hint rows are left-anchored, not centred
`Main.cs:3175` — `float hintX = _w / 2 - 120;` feeds all three `KeyRow` calls (`:3178`, `:3182-3184`)
and the confirm row. The PAUSED / RESTART? title above is properly centred, but row 1
("Ctrl resume  R restart  Enter end song") is ~380 px wide and spills right of centre while
"Esc menu" (~90 px) huddles left. Reads lopsided, worse at wider viewports.
**Fix:** add `UiKit.KeyRowWidth(font, hints, size)` (sum of `KeyCap` advances minus the trailing 24)
and draw each row at `(_w - rowW) / 2`.
**Impact med · Risk low.**

### S4. Loading screen: Esc cancel is handled but never hinted, and the copy lies
`Main.cs:3112-3119` draws wordmark + spinner + "loading keysounds" only. The input router
(`:1249-1263`) **does** support Esc during Loading (parks the parse, returns to menu) — a user stuck
on a slow OJN/BMS parse has no visible way out. The string also says "loading keysounds" when the
time is going into chart parsing (the BMS path has no keysound bank at that point).
**Fix:** add a centred `UiKit.KeyRow(..., [("Esc","cancel")])` at `_h - 24` (the footer position every
other screen uses) and change the copy to "loading chart + keysounds".
**Impact med · Risk low.**

### S5. Results: bottom-left ~30 % is dead space and the run's context is missing
`Main.cs:2716-2790`, footer at `:2843`. Confirmed in `results.png`: at 1280×720 the left column ends
at y≈470 and the next mark is the footer at y=692 — a third of the screen is empty. The screen never
states *how* the run was played (judge mode, gauge mode, hi-speed, audio offset, date), all of which
decide whether the score is comparable and all of which are already in `_settings`. §4.4 calls results
"the highest-value screen".
**Fix:** add a "SESSION" micro-label block (micro-label + Plex data rows, the screen's existing
idiom) at the bottom of the left column: `judge beat · gauge classic · speed 2.50× · offset +12.0 ms ·
2026-08-04`, faded with `a2`. Optionally let the waveform breathe:
`wh = Math.Clamp(_h * 0.2f, 112, 176)` instead of `const float wh = 112` (`:2731`).
**Impact med · Risk low** — pure addition below existing rows; the reveal sequencing is untouched.

### S6. Stats footer leaks a developer command into the product UI
`Main.cs:3082` draws `"regenerate drills: python charter\analyze_history.py"` beside the Esc legend.
A finished product doesn't ship shell invocations, and at micro size it reads as a broken keybind hint.
**Fix:** delete the line (document the command in `docs/`), or draw it only under the debug overlay.
**Impact low · Risk low.**

### S7. Stats per-chart table: last header cell doesn't align with its column
`Main.cs:3009` — header is `{"chart",-34} {"runs",4}  {"best",7}  {"latest",7}  best score` while rows
render `{chart.BestScore,10}`. Values are right-aligned in a 10-char field but the header text is
left-flush, so in mono the header floats ~1 ch left of the numbers under it.
**Fix:** `{"best score",10}` in the header format string.
**Impact low · Risk low.**

### S8. Footer legends omit keys the handlers accept
Stats exits on Esc **or T** (`Main.cs:1245-1246`) but the legend (`:3081`) shows only "Esc back".
Settings exits on Esc **or F1** (`:2854`) but the legend (`:2937-2938`) shows only "Esc back", and the
"Offset wizard" row is Enter-actionable (`:2860-2864`) with no Enter in the legend — only the row's own
value text mentions it. The task contract is that hints match handlers.
**Fix:** stats `KeyRow` → `("Esc","back"), ("T","close")`; settings `KeyRow` →
`("↑↓","setting"), ("←→","change"), ("Enter","run wizard")` (appended only when
`_optionsRow == OptionRows.Length - 1`), `("Esc","back"), ("F1","close")`.
**Impact low · Risk low.**

### S9. (narrowed) The literal 56 hero size bypasses the §2.2 type scale in two places
`Main.cs:2723` + `:2726` (results accuracy hero, with the comment "§4.4 hero size") and `:3167`
(pause countdown digit). The token scale is 10·13·16·22·40·120 (`UiTokens.cs:25-30`), so 56 is an
undocumented sixth step repeated as a bare literal in two unrelated screens.
**Fix:** add `public const int Hero = 56;` to `UiTokens` (documented as the §4.4 hero step) and use it
at all three sites. *(The audit's other half — snapping profile card names 34 → 40 — is dropped: the
duo card already renders at 26 by design, so those sizes are deliberately card-fit.)*
**Impact low · Risk low.**

### S10. Legend/micro-label idiom drifts across screens
(a) Three legends are single flat muted strings with "·" separators while every other screen uses the
two-tone `UiKit.KeyRow` idiom (key at Text·0.6, label muted): the profile footer
`"←→ choose · Enter play · Esc quit"` (`Main.cs:135`), the custom-level popup
`"Enter generate · Esc cancel"` (`:1763`), and the Theme Studio footer
`"↑↓ row · ←→ change · Enter action · F2 close"` (`:1991`). Same information, two visual languages.
(b) The countdown's `"resuming"` (`:3170`) is micro-size but lowercase, dodging the
`UiTokens.MicroLabel` uppercase idiom used everywhere else.
(c) Settings values mix register: `"ON (loop + 2 s gap)"` / `"ON (not recorded)"` vs `"off"`
(`OptionValue`, `:2884-2885`).
**Fix:** render all three legends with a centred/left `KeyRow` (reusing the measure from S3);
`"resuming"` → `UiTokens.MicroLabel`; settings toggles → lowercase `"on (…)"` / `"off"` to match the
screen's lowercase value register.
**Impact low · Risk low.**

---

## Verified clean (re-confirmed, no action)
- Results footer "R retry / Esc menu" (`:2843`) matches `ResultsInput` exactly.
- Pause overlay hint *content* is accurate: speed / volume / combo-style genuinely work while paused,
  and `[`/`]` are correctly gated to `None or Paused` (`:2305`).
- Wizard legend "Enter save (12+ taps) / Esc cancel" (`:2537`) matches `WizardInput`, 12-tap gate included.
- Duo did not regress the skin contract: `DuoSession.Draw` takes the skin explicitly and reads only
  the same three live members.
- No §6 violations on these screens: no glows / shadows / gradients / borders-as-grouping; hairlines
  only where division is needed; numerics right-aligned; centre alignment confined to titles and legends.

## Suggested order
A2 → A3 → A1 → A4 (settings model first so `Compose` collapses in one pass), then L5′ (same dead-code
sweep), then S1 / S2 (the two high-impact user-facing fixes), then L4 / L1 / L6 / L7, then the
mechanical batch A5 / A7 / A8 / A9 / S3-S10, then A6 (file split last so the moves don't churn the
other diffs). Full gate after each batch: `dotnet build`, 92/92 Core tests, `--smoke`, `--autotest`,
`--autotest-ojn`, `--autotest-duo`, then `--shots` / `--shots-duo` and a pixel-diff against
`reports/shots/*.png`.
