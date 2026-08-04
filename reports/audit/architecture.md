# Architecture deep review — Main.cs + SkinAssets.cs

Reviewer: architecture (code-quality deep dive). Date: 2026-08-03.
Scope: `client/src/Game/Main.cs` (3,009 lines), `client/src/Game/SkinAssets.cs` (449 lines),
with cross-checks against `GameSession.cs`, `Settings.cs`, `ComboStyles.cs`, `SmokeTest.cs`.
All findings respect the LOCKED DECISIONS (hardcoded base UI, ComboStyles-only theming,
O2Jam judgement semantics untouched — no Core file is touched by any proposed fix).

**Key evidence established by grep across the whole client:** `GameSession` reads exactly three
SkinAssets members — `NoteByCol` (GameSession.cs:346), `LnBodyByCol` (:356), `HitBurst` (:393).
`Main` reads exactly one more — `DefaultComboStyle` (Main.cs:434). Nothing else in the codebase
consumes any SkinAssets member. That single fact drives findings 1–4.

---

## 1. SkinAssets: ~60% of the loader is dead — panels, digits, judgement art, grades, logo, rail, backgrounds, key beam, hue system, colour accents

- **File/lines:** `client/src/Game/SkinAssets.cs:19-102` (members), `:209-222` (MakeRailTexture), `:240-336` (loader branches), `:416-430` (MakeBeamTexture)
- **Issue:** Since the base UI was hardcoded (locked decision 2: pitch-black lanes, no key beams,
  hardcoded accent; GameSession.cs:277-289 and :323-324 confirm rails/beams/judge-line are drawn
  from `Accent()`, not the skin), these members are loaded/generated but never read anywhere:
  `KeyBeam`, `Judgement`, `JudgementVariants` (+ local `LoadJudgementSet`), `Grades`, `PanelTex`,
  `Background`, `BgColor`, `ComboDigits`, `ComboLabel`, `Logo`, `Rail`/`RailFlipped` (+ `MakeRailTexture`),
  `TierColors`, `LaneColors` (+ `SampleColor`), `JudgeLineColor`, `ComboAccent`, `HudAccent`,
  and the entire animated-hue block (`HueAccents/HueLanes/HueJudgeLine/HueCombo/AnimatedHue`,
  `Rainbow`, `HudAccentLive/JudgeLineLive/ComboAccentLive/LaneLive`). Judgement words render via
  `ComboStyles.DrawWord` with `UiTokens.Judge` colours; grades via `GradeScale.ForAccuracy` text;
  combo digits via `ComboStyles.Draw` fonts. The loader still decodes PNGs for all of it
  (grades/digits/panels/backgrounds cost real I/O and VRAM on this commit-limited machine).
- **Fix:** Delete every member listed above plus its loader branch and generator; SkinAssets keeps
  `NoteByCol`, `LnBodyByCol`, `HitBurst`, `DefaultComboStyle` (still read at Main.cs:434), the
  `GetNamed`/`LoadFromDir`/`Default` plumbing, and the note/LN/burst texture generators. The file
  shrinks from ~449 to roughly 200 lines. Unknown manifest keys in existing `skins/*/skin.json`
  are simply ignored by the JSON reader — no pack edits needed. Compiler verifies the deletion
  (nothing references the members). Update the class doc (lines 7-14) which still sells the
  "beams / classic pack repacking" story.
- **Impact:** high (file halves, loader I/O drops, the class finally matches locked decision 2).
- **Risk:** low — dead-by-grep, compile-checked, no test touches Game-layer skins (tests are Core-only).

## 2. Retired theme-mixing system: `ThemeMix` / `ComponentSkin` / `Compose` survive with no UI writer

- **File/lines:** `client/src/Game/Settings.cs:8-26, 38, 54-68, 73, 82, 118, 219-230, 243`;
  `client/src/Game/Main.cs:433` (`p.Mix = new ThemeMix()` — the last live write path);
  `client/src/Game/Main.cs:1689` (`(p.Mix.Any() ? " (mixed)" : "")`);
  `client/src/Game/SkinAssets.cs:140-182` (`Compose` — seven per-component `GetNamed` lookups).
- **Issue:** The Theme Studio no longer has any row that edits `Mix` (StudioRows, Main.cs:1661-1667:
  combo theme + 6 sliders + reset + presets only), so no user action can ever set a component mix.
  The only writers left are the shots tour clearing it and the legacy-settings migration
  (Settings.cs:225-230) importing `themeMix` from pre-profile builds — builds that haven't written
  that key for weeks (Save() nulls `LegacyMix`, Settings.cs:243). Yet `Compose` still does seven
  cache lookups and Settings still serialises a `mix` object into every profile, preset, clone and
  copy. This is the skin-mixing remnant the base-UI hardcoding retired.
- **Fix:** Delete `ThemeMix`, `ThemeProfile.Mix`, `ComponentSkin`, `LegacyMix` + its migration
  block, the `" (mixed)"` suffix in `PresetLabel`, and the `p.Mix = new ThemeMix()` line in
  `ApplyShotTheme`. Replace `SkinAssets.Compose(profile, dir)` with `SkinAssets.GetNamed(profile.Skin, dir)`
  (after finding 1, Compose has nothing left to merge — notes/effects come from one pack).
  Old settings JSON containing `mix`/`themeMix` keys loads fine (unknown members ignored).
- **Impact:** high (kills a whole retired subsystem across two files; settings model matches reality).
- **Risk:** low — the only behavioural surface is JSON round-tripping, which tolerates removed keys;
  `--shots`/`--shots-styles` tours exercise `ApplyShotTheme` end-to-end as verification.

## 3. `ThemeProfile.JudgementVariant` is a dead persisted setting

- **File/lines:** `client/src/Game/Settings.cs:48` (property), `:74` (Clone), `:88` (CopyFrom);
  sole consumer `client/src/Game/SkinAssets.cs:151-153` (selects from `JudgementVariants`, dead per finding 1).
- **Issue:** No input path writes it (the studio's variant row was replaced by the "Judgement size"
  row, per locked decision 5), and its only read feeds judgement art selection that nothing renders —
  judgement words are text via `ComboStyles.DrawWord` (GameSession.cs:616). It persists a value that
  can never change and never shows.
- **Fix:** Delete the property and its Clone/CopyFrom/Compose references (the Compose reference
  disappears anyway under findings 1-2). Old JSON with `judgementVariant` still loads.
- **Impact:** med (removes a misleading knob from the persisted model).
- **Risk:** low.

## 4. Main.cs `_skin` (the "menu/dashboard" skin) is assigned but never read

- **File/lines:** `client/src/Game/Main.cs:237` (field), `:1645` (only assignment, in `RebuildSkin`).
- **Issue:** Grep confirms zero reads of `_skin` in Main.cs — the menu draws the hardcoded base UI
  (locked decision 2), so composing a `MenuTheme` skin every `RebuildSkin` is wasted work and the
  comment "menu/dashboard context" is actively misleading (implies menus are themed). Related:
  `StudioAdjust`/`StudioAction` call `RebuildSkin()` on every keypress (Main.cs:1731, 1774) although
  no studio row can change anything skin-derived any more (ComboStyle is read per frame,
  per the comment at Main.cs:2130-2132).
- **Fix:** Delete the `_skin` field and line 1645; `RebuildSkin` becomes
  `{ _gameSkin = ...; _session?.SetSkin(_gameSkin); }`. Drop the `RebuildSkin()` calls from
  `StudioAdjust`/`StudioAction` (keep `SaveSettings()`), or keep one call in `StudioAction` if the
  preset-recall path should stay conservative.
- **Impact:** med (removes dead state + per-keypress recompose; unblocks finding 2's Compose collapse).
- **Risk:** low — `_gameSkin` paths untouched; presets only carry ComboStyle/layout after finding 2.

## 5. `GameSession.Draw(CanvasItem c, Font font)` — the `font` parameter is unused; SetSkin doc names a key that no longer exists

- **File/lines:** `client/src/Game/GameSession.cs:262` (signature; body uses `UiTokens.Data_`
  directly, e.g. :421), `client/src/Game/Main.cs:2842` (call site passes `_font`);
  `client/src/Game/GameSession.cs:45` (doc: "Hot-swap the visual theme mid-song (N key)" —
  the N binding is gone; `[`/`]` cycle combo styles without touching the skin, and only
  F2-studio/`RebuildSkin` call `SetSkin` now).
- **Issue:** Dead parameter plus a stale comment that sends a reader hunting for an N-key handler.
- **Fix:** Change signature to `Draw(CanvasItem c)`, update the one call site; reword the SetSkin
  doc to "swapped by the Theme Studio / RebuildSkin".
- **Impact:** low.
- **Risk:** low — mechanical, compile-checked.

## 6. Main.cs should be split into partial-class files along its existing region seams

- **File/lines:** `client/src/Game/Main.cs` — regions already delineated by banner comments:
  profile (:33-116), photo tours + autotest + scan-songs (:365-504, :2926-3008), menu build/preview
  (:506-988), input + state machine (:990-1330), menu drawing (:1383-1634), theme studio
  (:1650-1836), session lifecycle (:1838-2268), wizard (:2270-2361), results (:2363-2564),
  options (:2566-2659), stats (:2661-2804), core drawing/overlays (:2806-2924).
- **Issue:** 3,009 lines in one file; every build round pays a full-file navigation tax and diffs
  from parallel edits collide. The class is already `partial` (Godot source generators require it),
  so the split is free.
- **Fix:** Move regions verbatim into `Main.Menu.cs` (build/filter/preview/DrawMenu),
  `Main.Studio.cs`, `Main.Session.cs` (Activate → FinishSession/SaveRunArtifacts),
  `Main.Screens.cs` (wizard/results/options/stats drawing), `Main.Tours.cs` (--shots,
  --shots-styles, autotest, scan-songs). Keep state fields with their owning region (they are
  already declared next to their regions, e.g. `_studioOpen` at :1652, `_shotsTimer` at :367,
  which makes the move clean). No namespace/csproj changes needed (SDK-style glob include).
- **Impact:** high (navigability, safer parallel edits), zero behaviour change.
- **Risk:** low — pure mechanical move; `dotnet build` + `--smoke`/`--autotest` verify.

## 7. Session-start epilogue duplicated five times; pause-entry sequence three times

- **File/lines:** epilogue (`CaptureHistoryBaseline(...); _pause = PauseState.None;
  [_clock = ...;] _state = State.Playing; _clock.Start(); _session.Update(_clock.CurrentMs -
  _settings.AudioOffsetMs);`) at `client/src/Game/Main.cs:1848-1852` (StartTestSession),
  `:1875-1879` (StartLibrarySession), `:1983-1988` (FinishOjnLoad), `:2028-2033` (StartBmsSession),
  `:2192-2196` (RestartSession keysound branch — this copy skips CaptureHistoryBaseline by design).
  Pause-entry (`_clock.Pause(); _keysoundBank?.SetPaused(true); _pause = PauseState.Paused;`) at
  `:2076-2078`, `:2090-2092`, `:2107`.
- **Issue:** Five near-identical run-start tails invite drift — e.g. a future fix to the first
  `Update` offset call must be applied five times (the restart branch already silently diverges
  by not resetting `_prevBest`, which is intended but invisible).
- **Fix:** Extract `private void BeginRun(IClock clock, string? historyTitle, string? historyDiff)`
  (null title = skip baseline capture, used by RestartSession) and `private void PauseRun()`.
  Both are line-for-line hoists; the clock construction (`AudioClock` vs `MonoClock`) stays at
  the call sites.
- **Impact:** med (five-way duplication is the likeliest future-bug site in the file).
- **Risk:** low — behaviour-preserving extraction, covered by --autotest and --autotest-ojn.

## 8. "Default test chart" discovery query duplicated in all three automation harnesses

- **File/lines:** `client/src/Game/Main.cs:405-406` (ShotsTick), `:479-480` (StyleShotsTick),
  `:2974-2976` (AutotestTick) — identical
  `_songs.Where(s => !s.IsWizard && !s.Title.StartsWith("[TRAINING]")).SelectMany(s => s.Slots).LastOrDefault(s => s.TestChart is not null)`.
- **Issue:** Three copies of the tour-fixture selection rule; when the training-tag convention or
  slot priority changes, one copy will be missed and a tour will silently shoot the wrong chart.
- **Fix:** Extract `private DiffSlot? DefaultShotSlot()` and call it from all three; keep each
  harness's own null-handling (their failure messages differ deliberately).
- **Impact:** low-med.
- **Risk:** low.

## 9. Naming drift and misleading comments (bundle)

- **File/lines and items:**
  - `client/src/Game/Main.cs:2870` `DrawSpeedFlash()` — draws every `Flash()` message
    (quit-arm :1292, custom-level hint :1246, combo-style name :2141, volume :2148/:2153,
    custom remix banner :1975), not just speed. Rename to `DrawFlash`.
  - `client/src/Game/Main.cs:428` — `ApplyShotTheme` doc says "exactly like the studio's All
    row"; the studio has no All row any more (rows at :1661-1667). Reword to "applies a pack's
    paired combo style like the studio's theme row".
  - `client/src/Game/Main.cs:7-11` — class doc names states "Menu → (Wizard | Loading → Playing)
    → Results, plus Stats" but omits `Profile` (the boot screen since profiles landed) and
    `Options`. Update the summary to match the `State` enum at :14.
  - `client/src/Game/Main.cs:2383` — `private object? _resultsCurveFor` is always a
    `GameSession`; type it `GameSession?` so the identity-cache idiom is self-documenting.
- **Fix:** Four local edits, no behaviour change.
- **Impact:** low (but these are exactly the comments a future session trusts and gets burned by).
- **Risk:** low.

---

### Suggested order of execution
2 → 3 → 1 → 4 (settings model first so SkinAssets/Compose collapse compiles in one pass),
then 5, 7, 8, 9 as one mechanical batch, then 6 (file split last so the moves don't churn the
other diffs). Full gate after each batch: `dotnet build`, 84/84 Core tests, `--smoke`,
`--autotest`, `--autotest-ojn`, then a `--shots` tour and pixel-diff of `reports/shots/*.png`
against the current set (themes must keep pairing combo styles via `DefaultComboStyle`).
