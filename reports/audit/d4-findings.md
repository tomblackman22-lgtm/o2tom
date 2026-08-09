# D4 — state-machine sweep: findings

**Area:** State × PauseState × keyboard × mouse; Esc ladders; modals over modals.
**Method:** 6 finders with distinct lenses (Esc ladder, modal-over-modal input leakage, mouse/key
divergence, the State×PauseState product, transition side-effect hygiene, duo + profile gate) →
2 adversarial verifiers per finding (one refuting the logic, one checking player-reachability).
64 agents, 0 died. 29 raw findings, 0 killed by the verifiers.

**A 0% kill rate is a warning sign, not a trophy** — D1 killed 1 of 15, D2 killed 3 of 15, D3
killed 4. Every finding below was therefore re-checked by hand in the main lane before anything
was written; the dedup and the severity column are mine, not the finders'. The 29 raw findings
are **20 distinct defects** — the lenses converged on the same bug from different lines often
enough that the automatic dedup key (file:line:title) missed it every time:

| distinct defect | raw findings that are the same bug |
|---|---|
| practice-rate leak | R1 (esc-ladder, Main.cs:1683) + R20 (transition-hygiene, Main.Options.cs:35) |
| duo box not modal to the keyboard | R7 + R25 + R9 |
| ready-gate Esc → phantom race | R16 (pause-product) + R29 (duo-and-profile) |
| `_studioOpen` outlives its screen | R2 + R4 + R10 |
| `_searchMode` leaks through mouse zones | R3 + R12 + R23 |
| studio blocker eats the pause card | R13 (mouse-vs-key) + R18 (pause-product) |

The recurring shape of this area: **the keyboard and the mouse disagree about what a modal is.**
Four of the five overlays are modal to exactly one of the two input devices. `_customMode` blocks
the keyboard (MenuInput's first branch) and the mouse (`ZoneBlocker`); `_duoLevelOpen` blocks only
the mouse; `_searchMode` blocks only the keyboard; `_studioOpen` blocks the keyboard everywhere and
the mouse *too much* (its full-screen blocker also eats the pause card underneath). Every HIGH
below is a consequence of that asymmetry.

---

## HIGH

### D4-1 — Esc out of a slowed song leaves the practice rate armed; the next song can never set a record
`Main.cs:1683` (`AbortToMenu`), `Main.Results.cs:30` (`ResultsToMenu`), `Main.Options.cs:13` (`SelectProfile`)

`_rate` is documented (Main.cs:130-133) as surviving "restarts of the same song" and dying with the
app. In fact it is reset in exactly three places in the product: `StartWizard`, the duo branch of
`BeginRun` (`if (_duo is not null) _rate = 1.0;`, Main.cs:1111) and nowhere else. `AbortToMenu`
tears down the clock, the player, the keysound bank, `_session`, `_duo` and the section loop —
under a comment explaining that the loop "belongs to the song that was on screen" — and leaves the
rate. `SelectProfile` claims "Everything that is NOT persisted is reset here too" and resets
sixteen fields; the rate is not one of them.

So `BeginRun` line 1104 latches `_runRate = _rate` on the *next* song with the old 0.80× still in
place. `_runRate` is the eligibility latch: `_newBest = summary.AtFullRate && …` (Main.cs:1795) and
`PlayHistory.BestOf` filters on `AtFullRate`, so the run is barred from the personal best and from
ever becoming the baseline. Nothing on the menu shows the rate — the live-flag strip lists
endless/autoplay/favourites/genre/similar and not rate — so the first evidence is the results
screen saying "practice, not a record" about a run the player believed was full speed.

Worse across a profile switch: Mia's run is silently disqualified by a rate Tom left on.

**Fix:** reset at the two boundaries that mean "a different chart" and "a different player" —
`if (_currentSlot?.ChartKey != slot.ChartKey) _rate = 1.0;` in `Activate`, and `_rate = 1.0;` in
`SelectProfile`. Deliberately *not* in `AbortToMenu`: that would break the documented "survives a
restart of the same song", and it is the same song you come back to when you Esc out to check the
list. R (`RestartSession`) never passes through `Activate` with a different slot.

### D4-2 — The duo level box is modal to the mouse but not the keyboard; a profile switch through it writes the duo profile's key widths into the new player's file
`Main.Menu.cs:934` (`MenuInput`), `Main.Options.cs:31` (`SelectProfile`)

`DrawDuoLevels` lays down a `ZoneBlocker` (Main.Duo.cs:159) so the song list cannot take clicks.
The keyboard has no equivalent: Main.cs:955 gives `DuoLevelInput` first refusal, but it returns
`false` for everything outside its switch, and `MenuInput` — which guards `_customMode` (940) and
`_searchMode` (964), and whose sibling `WheelScroll` explicitly guards `_duoLevelOpen` (917) —
never checks the flag. So P, T, F1, F8, C, V, O, F5, S and F all fire against the list behind the
open box.

P is the damaging one. `SelectProfile` resets `_studioOpen`, `_customMode` and `_searchMode` but
not `_duoLevelOpen`, `_duoPendingSlot`, `_duoLevelSnapshot` or `_duoLevelSeededFor`, and it
replaces the whole settings object with `Settings.Load()`. Back on the menu the duo box redraws
over the new profile's song list, still holding a snapshot of the **duo** profile's
`(DuoChartLevel1, DuoChartLevel2, KeyCount, DuoPlayer2Keys)`. Escape then executes
Main.Duo.cs:142-143 and assigns that tuple into Mia's freshly loaded settings; `Keys` derives from
`KeyCount` (Settings.cs:140) and the next `SaveSettings` from any source persists it to
`o2tom_settings_mia.json`. Enter is worse — it calls `SaveSettings()` outright and then starts a
*solo* run on a slot that was picked in 2-player mode.

**Fix:** `if (_duoLevelOpen) return;` at the top of `MenuInput`, mirroring `WheelScroll`'s guard —
`DuoLevelInput` has already had the key, so anything it declined must be dropped, not run against
the list underneath. Plus `_duoLevelOpen = false; _duoPendingSlot = null; _duoLevelSeededFor = "";`
in `SelectProfile`'s reset block, so no duo modal or snapshot outlives the profile it came from.
This also closes R9 (C opening the custom box on top of the duo box).

### D4-3 — Enter while typing in the search box fires the Theme Studio's action row, factory-resetting the theme or overwriting a preset, saved to disk immediately
`Main.cs:954`

Main.cs:948 correctly refuses to *open* the studio while text entry is live
(`… && !_studioOpen && !_searchMode`). The very next line gives an **already-open** dock priority
over everything with no `_searchMode` guard: `if (_studioOpen && StudioInput(key)) return;`.
Search's text-entry branch lives inside `MenuInput` (Main.Menu.cs:964), reached only from
Main.cs:961 — strictly after the studio has had first refusal.

Reachable in one order: F2 opens the dock, then `/` (which `StudioInput` declines) reaches
`MenuInput` and calls `StartSearch()`. The header field now draws a live caret, so the player is
visibly in a text box — but ↑/↓ move `_studioRow`, and Enter, documented at Main.Menu.cs:974-975
as "keep the filter, back to navigation", is swallowed by `StudioInput` and routed to
`StudioAction`. `StudioRows` is {theme, 6 layout rows, Reset, Preset 1-3}: row 7 runs
`p.CopyFrom(new ThemeProfile())` and rows 8-10 run `_settings.Presets[…] = p.Clone()`, both
followed by `PersistStudio()` → `SaveSettings()`, which on the menu writes straight through. A
saved theme is gone before the key comes back up.

**Fix:** mirror the guard the open-path already has, on the dispatch path:
`if (_studioOpen && !_searchMode && StudioInput(key)) return;`. Text entry must outrank the dock
exactly as it already outranks opening the dock.

### D4-4 — Esc at the duo ready gate degrades into a normal pause, and Enter there banks a 0–0 phantom race into `races_duo.jsonl`
`Main.cs:1513`

`BeginRun` arms the gate at 1117-1127: the clock is paused and `_pause = PauseState.Ready`. The
gate's own on-screen hint is `("Esc", "back")`. But `PlayingInput`'s Escape switch has three arms —
`None → PauseRun()`, `Paused → AbortToMenu()`, `default: _pause = PauseState.Paused` — and its
comment enumerates the intended cases as "playing → paused, a confirm/countdown overlay → paused,
paused → menu". `Ready` is the pre-start gate, not a confirm/countdown overlay, and falls into
`default`.

That produces `State.Playing × PauseState.Paused` on a race whose clock has never advanced and
whose `_duo.Update` has never been called. The generic PAUSED card is drawn instead of the gate,
and it offers `("Enter", "end song", FinishSession)`. `FinishSession` → `SaveDuoRun`, whose guard
is `_duo is null || _duo.Autoplay || _runSaved` — and `_runSaved` was cleared by
`CaptureHistoryBaseline` on the way in, so none of the three fires. A `DuoRunSummary` with
`TotalJudged == 0` on both sides is appended: both accuracies 0, the draw-epsilon test fails both
ways, `Winner = ""`. `LoadDuoRaces` admits it (its only filter is a non-empty name, and the names
are the hardcoded TOM/MIA), so it is counted in the head-to-head record and rendered as a "–" in
the last-5 strip.

**Fix, both halves.** (a) Give `Ready` its own arm above the `default`:
`case PauseState.Ready: AbortToMenu(); break;` — one press, out to the song list, which is what the
gate's own hint says. (b) On the write side, refuse to record a race nobody played: extend
`SaveDuoRun`'s guard with a total-judged test, so no future path can bank a phantom either.

---

## MEDIUM

### D4-5 — `_studioOpen` outlives the two screens it is scoped to, where it can be neither seen nor closed
`Main.cs:1709` (`FinishSession`), `Main.Menu.cs:1044` (F8)

Both the draw (Main.cs:2029) and the routing (Main.cs:946) scope the dock to `State.Menu or
State.Playing`. The menu exits acknowledge this — T and F1 both clear it, under a comment stating
the rule outright: "a flag that outlives its screen kept swallowing the next screen's input". Two
paths miss it: F8 → `StartWizard` (reachable with the dock open, because `StudioInput` declines
F8), and `FinishSession` → `State.Results`. In Wizard and Results the dock is invisible and
unreachable — `ResultsInput` ignores F2 entirely — and then reappears over the menu, blanking the
three header buttons, replacing the detail pane with the theme specimen, suppressing the footer,
and eating the menu's next Esc.

**Fix:** stop hand-copying the line. Clear it in the `_state` setter, the one choke point every
transition already funnels through: `if (value is not (State.Menu or State.Playing)) _studioOpen = false;`.
That subsumes the three existing hand-written copies and covers F8, `FinishSession` and anything
added later.

### D4-6 — `_searchMode` leaks out of the song list through every mouse zone; the menu comes back armed and swallows the first Enter
`Main.Menu.cs:55, 96, 1475`

`_searchMode` is cleared by two keyboard paths inside its own block (Esc, Enter) and by
`SelectProfile`. There is no keyboard way to leave `State.Menu` with the flag set — every other key
falls to `default:` and is typed into the query — which is why nothing else clears it. The mouse
has no such block: `DrawMenu` records the SETTINGS button, the profile chip, the difficulty tabs
and the song rows unconditionally, with no `_searchMode` guard and no blocker (contrast
`_customMode`, whose `ZoneBlocker(() => _customMode = false)` carries the comment "a modal is
modal … The list underneath used to start a song with the box still armed").

Coming back — Options Esc, the picker's Esc, Results Esc — the flag is still true, so `MenuInput`
re-enters the search block before any navigation key is looked at: Enter is consumed to exit search
instead of playing the highlighted song, and every bare-letter shortcut appends to the query.
Clicking a row also produces `State.Playing` with `_searchMode == true`, a state no key sequence
can reach, which silently disables the in-song Theme Studio (the F2 gate requires `!_searchMode`).

**Fix:** clear it where every song start already funnels — `_searchMode = false;` in `Activate`
beside `StopPreview()`, which covers the row click, the results "PLAY AGAIN" zone and the duo
level screen's Enter in one place — plus the two header zones that leave the list for another
screen (SETTINGS, profile chip).

### D4-7 — The custom-level box is invisible but still armed under the Theme Studio
`Main.Menu.cs:1655`

`DrawMenu` returns early for the dock at 1655 ("the dock owns the right edge") and the
custom-level box is drawn *below* that, at 1677-1691 — so with the dock open the box, its caret,
its hints and its `ZoneBlocker` are never drawn or registered. `MenuInput`'s first branch still
tests `_customMode` and swallows every key the studio declined: digits append, Backspace deletes,
Escape closes — all with nothing on screen. Both orders reach it: C then F2 (the open guard checks
`!_studioOpen && !_searchMode` but not `!_customMode`), and F2 then C (the studio declines C, so
`MenuInput` sets `_customMode = true` with no feedback at all).

**Fix:** draw the box above the dock's early return, and make the two mutually exclusive at the
entry point by adding `!_customMode` to the F2 open guard.

### D4-8 — Third L during a section drill drops `_looping` without rebuilding the chart, so the slice plays out and throws up a results screen
`Main.cs:1146`

`LoopLap` does not narrow the running chart — it *replaces* the session with a `SectionSlice` and a
fresh clock started inside the section. The only thing that makes that slice loop rather than end
is the `_looping` test in `_Process`. `ClearLoop` knows this: it captures `wasDrilling` and ends
with `if (wasDrilling) RestartSession();`, under a comment describing this exact failure verbatim
("the song you thought you had gone back to ended a few seconds later at the section boundary and
threw up a results screen").

`MarkLoopPoint` has the identical hazard and none of the cure. Its "third press starting over"
branch and its within-500 ms twin both set `_looping = false` and return, without rebuilding the
session and without clearing `_session.LoopFromMs/LoopToMs` — so the density bar goes on drawing
the bracket of the loop you just abandoned. L is only bound while paused, so nothing happens until
you resume; the moment you do, the ~15 s slice runs out and `FinishSession` fires.

**Fix:** mirror `ClearLoop` — capture `wasDrilling`, clear the stale bracket, and
`if (wasDrilling) RestartSession();` in both start-over branches.

### D4-9 — `AudioClock.Stop()` leaves the shared player's `StreamPaused` set, and `Resume()`'s early return means nothing can ever clear it
`AudioClock.cs:152`

`_player` is one `AudioStreamPlayer` shared by the menu preview and every backing-track run.
`Pause()` sets `_player.StreamPaused = true`; the only place that clears it is `Resume()`, guarded
by `if (!_paused) return`. `Stop()` clears the object's own `_paused` but never the node's
property — so after a Stop on a paused clock, `_paused == false` and a later `Resume` early-returns
and can never undo it. Both exits from `PauseState.Paused` (`AbortToMenu`, `FinishSession`) call
`Stop` on a paused clock.

The second-order consequence is the sharp one: Godot's `set_stream_paused` is change-guarded, so
the *next* `Pause()` is a no-op against a node already paused, while `AudioClock` books itself as
paused and freezes `_smoothedMs`. On resume it resyncs with `RawMs()` and the song jumps forward by
the whole length of the pause. The codebase already knows Godot behaves this way — that is why
`KeysoundBank.StopAll` writes `p.Stop(); p.StreamPaused = false;`.

**Fix:** make `Stop()` symmetric with `Pause()`, exactly as `StopAll` is — one line.

### D4-10 — Restarting an OJN song never refreshes `_prevBest`, so a second retry can falsely print "NEW BEST"
`Main.cs:1679`

`RestartSession`'s library and test-chart branches both reach `BeginRun(clock, title, …)` and
therefore `CaptureHistoryBaseline`, which re-reads `_prevBest` off a history `SaveRunArtifacts` has
just appended to. The OJN branch calls `BeginRun(_clock, null, null)` — deliberately, to keep the
loop marks the restart preserves — so the baseline is never refreshed.
`NoteHistoryAppended` folds the new run into `_history` and `_bests` but never touches `_prevBest`.
So retry 2 is measured against the score from before retry 1, and a *worse* run prints NEW BEST.

**Fix:** refresh the baseline explicitly in the OJN branch, on the same (title, difficulty) pair
`SaveRunArtifacts` keys on, so the baseline and the written row cannot disagree.

### D4-11 — `OpenDuoLevels` clamps player 2's level before taking the undo snapshot, so cancelling ratchets her difficulty down for good
`Main.Duo.cs:72`

The per-song re-seed does `DuoChartLevel2 = Math.Clamp(DuoChartLevel2, 1, songLevel)` and only
*then* takes `_duoLevelSnapshot`. Escape restores the post-clamp snapshot, so the clamp survives
the cancel. The clamp is one-way — re-opening a harder song re-seeds player 1 but leaves player 2
where the easy song pushed her — and the lowered value is written to disk by the next
`SaveSettings` from any source. Browsing past an easy song and backing out permanently lowers Mia's
difficulty.

**Fix:** take the snapshot before the re-seed, and clear `_duoLevelSeededFor` on cancel so a later
re-open of the same song re-seeds cleanly instead of inheriting a cancelled seed.

### D4-12 — `_duoLevelField` is one shared cursor, so player 2's numpad edits whichever field player 1 selected
`Main.Duo.cs:124`

There is one `_duoLevelSide` and one `_duoLevelField` for both boxes. The numpad branch sets the
*side* to 1 but never the *field*, and `DuoLevelAdjust` branches on the shared field. So with the
cursor on DIFFICULTY (the value `OpenDuoLevels` seeds), Mia pressing numpad 6 changes her
difficulty, not her key count. Symmetrically, any numpad press moves the shared side to 1, so
Tom's very next ←/→ acts on *her* box. The comment claims the opposite — "collision-free with
player 1's arrows by construction, so both players can set themselves up at the same time" — which
is true of the keycodes but not of the state they share.

**Fix:** make the cursor per-side (`_duoLevelField[2]`, indexed by side), which is what the comment
already promises.

### D4-13 — The Mia and duo denylists swallow Shift+letter, killing the ⇧A-Z jump the footer advertises
`Main.Menu.cs:1003`

The denylist is documented as blocking **bare** letters ("Only the handful of bare letters that
genuinely confuse or trap a small child are blocked"), but it tests only `!key.CtrlPressed`, and it
sits above the type-to-jump handler. So ⇧A/⇧B/⇧E/⇧G/⇧V never reach `JumpToLetter`. `FooterNav`
advertises `("⇧A-Z", "jump")` for every non-Mia profile including duo, so the duo profile shows a
legend for a key it silently drops.

**Fix:** add `!key.ShiftPressed` to both guards. This keeps kid-proofing a denylist and *narrows*
it to what it says it is — no denied action becomes reachable, because ⇧E and ⇧G fall through to
`JumpToLetter`, not to the endless/gauge toggles.

### D4-14 — Leaving the profile picker with Escape returns to the list without recomputing the width-derived ordering
`Main.Options.cs:96`

The picker's Up/Down writes the highlighted profile's key count through to `_settings.KeyCount` +
`SaveSettings()` for the active profile — that is the point of the control. But the Escape case is
`if (_profileChosen) _state = State.Menu;` and nothing else, while `_filtered`'s order and the kid
shelf are computed inside `ApplyFilter` from a per-width history key. Only the Enter case goes
through `SelectProfile` → `BuildMenu` → `ApplyFilter`. The Settings screen's Keys row has the same
hole on its Escape.

**Fix:** recompute what the width owns on both exits — `ApplyFilter()` and `_lastSessionKeys = -1`.

---

## LOW

### D4-15 — Clicking the search field while typing in it wipes the query
`Main.Menu.cs:1375` — `Zone(_searchBoxRect, StartSearch)` hands the field's own rect to
`StartSearch`, which clears the query unconditionally. The field is drawn as a real text input with
a live caret, so clicking into it is the ordinary focus gesture. The keyboard cannot lose a query
this way: while searching, the only clearing keys are Esc (which also exits) and Ctrl+F (documented
as a deliberate start-over). **Fix:** make re-clicking a focused field a no-op.

### D4-16 — `_menuError` is only ever cleared by `BuildMenu`, so one failed load pins a stale banner to the song list
`Main.cs:1338` — eight sites set it and all return to the list; the only `""` assignment in the
game is inside `BuildMenu` (boot, F5, profile switch). **Fix:** clear it in `Activate`, where a run
begins; every failure path re-sets it after that point.

### D4-17 — The duo level box is a modal with no mouse way out
`Main.Duo.cs:159` — `DrawDuoLevels` uses the no-argument `ZoneBlocker()`, so clicking outside the
boxes runs an empty action; contrast the custom-level box's `ZoneBlocker(() => _customMode = false)`.
The only zones it records select a side or nudge a number, and unlike the pause card and the duo
results screen it draws no clickable action row. **Fix:** extract the Escape body into
`CancelDuoLevels()` and pass it to the blocker, so keyboard and mouse run identical code.

---

## Confirmed, deliberately NOT changed

### The Theme Studio's full-screen blocker eats the pause card's clicks (R13 + R18)
`Main.Options.cs:435`

Real and correctly diagnosed. `DrawStudio` runs after `DrawPauseOverlay`, and its full-screen
`ZoneBlocker` is registered later, so the reverse-scan dispatch gives it every click outside the
dock — while the pause card still hover-underlines its buttons (`ActionRow` tests raw geometry via
`Hovering`, with no zone consultation) and the cursor loop still shows a hand (it skips the
`pointer: false` blocker and keeps walking down to the pause zone underneath).

**Not fixed here, because every available fix is a design decision rather than a repair.** Drawing
the dock before the pause overlay puts the pause card *over* the dock and kills in-song theme
editing while paused, which is the state you are in when you edit it. Narrowing the blocker to the
dock's own strip re-arms the song list behind the dock on the menu, which is the exact thing the
blocker was added to prevent. Making only the affordance honest (having `Hovering` and the cursor
loop consult the same reverse scan `HitZone` uses) fixes the *lie* but leaves the buttons dead.

The affordance half is the part with no downside and is worth doing on its own — but it changes
hover behaviour on every screen in the game, which is a visual change wanting the `--shots` tours
and Tom's eye, not a state-machine fix smuggled into this area. **Carried to D5/D8 as a decision
for Tom**, with the note that the keyboard does *not* diverge here: Ctrl and R still reach
`PlayingInput` and still work, so the pause card is never actually trapped.

### One click on a studio preset row overwrites it; the keyboard's recall has no mouse path (R11)
`Main.Options.cs:472`

Real. `Zone(rowRect, () => { _studioRow = idx; if (idx >= StudioResetRow) StudioAction(); })` makes
rows 7-10 select **and** commit in one click, and `PersistStudio` writes to disk immediately — the
old preset is gone before the mouse button comes back up. The keyboard splits the three gestures:
↑/↓ selects, ←/→ **recalls** a preset, only Enter commits. The mouse gets no recall at all, because
the slider strips are gated to layout rows.

**Not fixed here.** The repair is a UX change — click-to-select then click-again-to-commit, plus
new left/right strips on preset rows — that alters how a control the family already has muscle
memory for behaves, and it needs the `--shots` tour to check the new strips do not collide with the
value text. It is destructive-on-single-click today, so it is worth doing; it belongs in a UI area
with a photo tour, not in a state-machine sweep.

### The Settings screen's left decrement strip sits on the row's label (R14)
`Main.Options.cs:764`

Real: `DrawOptions` passes the whole row to `OptionArrows`, which carves 30 px off each end, and
the label is drawn left-aligned at exactly the row's left edge — so its first character or two sit
inside the decrement zone, and clicking a setting's *name* changes and saves it. The comment two
lines above says the strips belong either side of "the value column", which is where the right one
landed.

**Not fixed here** for the same reason: it is a hit-rect geometry change on a screen with a photo
tour, and the correct new rect wants to be read off a rendered shot rather than computed in the
dark. Grouped with R11 above as the Settings/Studio mouse-geometry pass.
