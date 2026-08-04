# Screens deep review — results, stats, settings, pause, wizard, loading, profile

Reviewer: 'screens' deep reviewer · 2026-08-03
Sources: reports/shots/results.png, reports/shots/profile.png, reports/shots/studio.png (footer idiom
cross-check), client/src/Game/Main.cs, UiKit.cs, UiTokens.cs, docs/visual-direction.md.
All fixes below respect the LOCKED decisions; several *enforce* them (Mia pink, base-UI hardcoding).

## Findings

1. **Main.cs:2647 (also 2653, 2336, 2836, 1600) — Mia's pink accent is missing from Settings,
   Wizard, Loading and the custom-level popup.**
   The base-UI accent is profile-scoped (`UiTokens.ProfileSignal`, amber Tom / pink Mia — LOCKED
   decision 2), and the menu honours it (Main.cs:1407/1418/1469). But DrawOptions draws the selected
   row's 2px rule and value in raw `UiTokens.Signal` (2647, 2653), the wizard's sweeping beat tick is
   `Signal` (2336), the loading spinner is `Signal` (2836), and the custom-level popup edge is
   `Signal` (1600). Mia gets a pink menu, then an amber Settings/Wizard/Loading — identity breaks the
   moment she leaves the menu.
   **Fix:** replace `UiTokens.Signal` with `UiTokens.ProfileSignal` at those five sites (selection
   accents and live indicators only; judgement/difficulty colours untouched). Optionally also the
   "NEW BEST" flash at 2434.
   **Impact: high · Risk: low** (mechanical token swap, no layout change).

2. **Main.cs:2071-2084 — Esc inside the RESTART? confirm (and the resume countdown) aborts the whole
   run to menu instead of backing out one level.**
   Everywhere else Esc means "back out one step" (menu Esc ladder clears filters first, 1275-1294;
   wizard Esc cancels; loading Esc returns to menu). In `PlayingInput`, `Key.Escape` with
   `_pause != None` calls `AbortToMenu()` unconditionally — so in `ConfirmRestart` or `Countdown` a
   reflexive Esc (the universal "close this dialog" key) destroys the run. Neither overlay hints that
   Esc is live there.
   **Fix:** `case Key.Escape:` → if `None` pause; else if `Paused` AbortToMenu(); else (`ConfirmRestart`
   / `Countdown`) `_pause = PauseState.Paused;`. The hinted two-press exit path (Esc-Esc from play)
   still works unchanged.
   **Impact: high · Risk: low** (three-line branch; matches the file's own "one stray Esc must never
   destroy a run" comment at 2072).

3. **Main.cs:2895 — pause overlay hint rows are left-anchored at `_w/2 - 120`, not centred.**
   The PAUSED / RESTART? title is properly centred, but the three KeyRow lines start at a fixed
   `hintX = _w/2 - 120`. The first row ("Ctrl resume R restart Enter end song") is ~380px wide and
   spills far right of centre while "Esc menu" (~90px) huddles left — the block reads lopsided under
   the centred title, worse at wider viewports.
   **Fix:** add a `UiKit.KeyRowWidth(font, hints, size)` measure (sum of `KeyCap` advances minus the
   trailing 24) and draw each row at `(_w - rowW) / 2`; use it for all three rows (and the confirm
   row at 2898).
   **Impact: med · Risk: low.**

4. **Main.cs:2832-2839 — Loading screen: Esc cancel is handled but never hinted, and the copy lies
   for non-keysound loads.**
   The input router (1091-1106) supports Esc during Loading (parks the parse, returns to menu) but the
   screen shows only wordmark + spinner + "loading keysounds" — a user stuck on a slow OJN/BMS parse
   has no visible way out. Also the string says "loading keysounds" even when the time is going into
   chart parsing (BMS path has no keysound bank yet at that point).
   **Fix:** add a centred `UiKit.KeyRow(..., [("Esc","cancel")])` at `_h - 24` (footer position,
   matching every other screen) and change the copy to "loading chart + keysounds".
   **Impact: med · Risk: low.**

5. **Main.cs:2497-2509 — Results: bottom-left ~30% of the screen is dead space and the run's context
   is missing (occasion + density gap).**
   §4.4 calls results "the highest-value screen", yet at 1280×720 everything left-column ends at
   y≈500 (results.png: blank from below "mean/σ" to the footer at 692). Meanwhile the screen never
   states *how* the run was played: judge mode, gauge mode, hi-speed, audio offset, date — all of
   which affect comparability of the score and all of which are already in `_settings`.
   **Fix:** add a "SESSION" micro-label block (idiom: micro-label + Plex data rows) at the bottom of
   the left column: `judge beat · gauge classic · speed 2.50× · offset +12.0 ms · 2026-08-03`, faded
   in with `a2`. Optionally let the waveform breathe: `wh = Math.Clamp(_h * 0.2f, 112, 176)` instead
   of const 112.
   **Impact: med · Risk: low** (pure addition below existing rows; sequencing untouched).

6. **Main.cs:2802-2803 — Stats footer leaks a developer command into the product UI.**
   `"regenerate drills: python charter\analyze_history.py"` is drawn next to the Esc legend on the
   stats screen. A finished-2026-product screen doesn't ship shell invocations; it also reads as a
   broken keybind hint at micro size.
   **Fix:** delete the line (document the command in docs/ instead), or draw it only when the debug
   overlay is active.
   **Impact: low · Risk: low.**

7. **Main.cs:2729 — Stats per-chart table: last header cell doesn't align with its column.**
   Header is `{"chart",-34} {"runs",4}  {"best",7}  {"latest",7}  best score` but rows render
   `{chart.BestScore,10}` — the values are right-aligned in a 10-char field while the header "best
   score" is left-flush, so the header floats ~1ch left of the numbers under it in mono.
   **Fix:** `{"best score",10}` in the header format string.
   **Impact: low · Risk: low.**

8. **Main.cs:2801 (stats) and 2657-2658 (settings) — footer legends omit keys the handlers accept.**
   Stats exits on Esc *or* T (1088) but the legend shows only "Esc back"; Settings exits on Esc *or*
   F1 (2591) but shows only "Esc back"; and the Settings "Offset wizard" row is Enter-actionable
   (2596-2600) with no Enter in the legend — only the row's value text mentions it. Task contract:
   hints must match handlers.
   **Fix:** stats KeyRow → `("Esc","back"), ("T","close")`; settings KeyRow →
   `("↑↓","setting"), ("←→","change"), ("Enter","run wizard")` (appended only when
   `_optionsRow == OptionRows.Length - 1`), `("Esc","back"), ("F1","close")`.
   **Impact: low · Risk: low.**

9. **Main.cs:2443 (also 2887, 110, 73-75) — display sizes 56/34/30 bypass the §2.2 type scale.**
   The token scale is 10·13·16·22·40·120 (UiTokens.cs consts are the acceptance test), yet the
   results accuracy hero and pause countdown hardcode 56, the profile card names 34, and the profile
   wordmark 30. Every literal is a future drift point.
   **Fix:** add `public const int Hero = 56;` to UiTokens (documented as the §4.4 hero step) and use
   it at 2443 + 2887; snap profile names 34 → `UiTokens.JudgementSize` (40 — "TOM"/"MIA" still fit
   the 230px card), wordmark 30 → 22 (`Section`) or the sanctioned ~20 wordmark size from §4.2.
   **Impact: low · Risk: low** (visual nudge only; check the profile card baseline offsets).

10. **Main.cs:114 (also 1604, 2888-2889, 2580-2583) — legend/micro-label idiom drifts across
    screens: three renderings and mixed casing.**
    (a) Profile footer ("←→ choose · Enter play · Esc quit", 114) and the custom-level popup
    ("Enter generate · Esc cancel", 1604) are single flat muted strings with "·" separators, while
    results/stats/settings/wizard/pause use the two-tone `UiKit.KeyRow` idiom (key at Text·0.6,
    label muted) — same information, two visual languages (studio.png's footer shows the drift too).
    (b) The countdown's "resuming" (2888) is micro-size but lowercase, dodging the
    `UiTokens.MicroLabel` uppercase idiom used everywhere else.
    (c) Settings values mix casing: "ON (loop + 2 s gap)" / "ON (not recorded)" vs "off" (2580-2583)
    — pick one register.
    **Fix:** render both legends with centred KeyRow (reuse the measure from finding 3); "resuming"
    → `UiTokens.MicroLabel` ("RESUMING"); settings toggles → lowercase "on (...)" / "off" to match
    the screen's lowercase value register.
    **Impact: low · Risk: low.**

## Verified-clean notes (no action)
- Results footer "R retry / Esc menu" matches ResultsInput exactly (2365-2380).
- Pause overlay hint content is accurate: speed/volume/combo-style all genuinely work while paused
  (2119-2154, brackets gated correctly at 2133-2134).
- Wizard legend "Enter save (12+ taps) / Esc cancel" matches WizardInput (2287-2306), including the
  12-tap gate.
- No §6 violations found on these screens: no glows/shadows/gradients/borders-as-grouping; hairlines
  only where division is needed; numerics right-aligned in results/settings rows; judgement palette
  confined to judgement data; centre alignment used only for titles/legends, not data.
