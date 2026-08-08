# D1 — adversarial hardening of the round-C features

**Method.** Five finder agents with distinct lenses (practice rate; section loop; duo ready gate +
boot picker; theme studio + list landing; cross-cutting state/persistence) read the five round-C
commits and the code they touched. Every finding then went to two adversarial verifiers — one
told to refute the logic, one told to prove no player can reach it — with a majority-refute kill
and "default to refuted when unsure". 15 findings raised, 1 killed, 14 survived; three pairs were
the same defect found down two lenses, leaving **11 distinct defects**. Each was then re-checked
by hand in the main lane against the current source before being written here.

**Killed by the verifiers:** the claim that a mouse click on the Theme Studio's Reset/Preset rows
fires immediately without confirmation. Refuted — that is the same one-click contract every other
row on the screen has, and Reset writes a `new ThemeProfile()`, which is the documented factory
state, not a value the profile "never had".

---

## 1. A practice run becomes the personal-best bar (HIGH)
`client/src/Game/Main.cs:1404` — `CaptureHistoryBaseline`

Commit 5b7c161 added the rate guard to `PlayHistory.PreviousBest`
(`client/src/Core/PlayLog.cs:232`, `.Where(s => s.AtFullRate)`) — but **nothing under `client/`
calls that method**. Its only callers are in `tests/PlayLogTests.cs`, so the test suite passes by
exercising a function the game never runs. The running game builds `_prevBest` here off the cached
history with only a `ChartKey` filter, and the comment above it even claims "same ordering as
PlayHistory.PreviousBest" while omitting the one clause that commit added.

`_prevBest` is the sole basis for both the results verdict (`Main.Results.cs:167-177`) and the
NEW BEST test (`Main.cs:1702-1705`). The `AtFullRate` check on 1702 stops a slow run from *being*
the record; nothing stops it from *being the bar*.

**Repro.** Play a chart at 0.75× and score 96% (correctly banked as practice). Return to 1.00× and
play a genuine 88%. The results screen reads "−8.0 pp against your best 96.0%", NEW BEST is
withheld, and every future full-speed run is measured against an easier-mode score.

**Fix.** Route both the game and the tested helper through one shared query so the guard cannot
drift out of two copies again.

## 2. The song list's personal bests are folded from practice runs (HIGH)
`client/src/Game/Main.Menu.cs:351,355` — `LoadBests`, and the duplicate at
`client/src/Game/Main.cs:1718,1722` — `MergeBest`

`b.FullCombo` is gated on `run.AtFullRate` (Menu.cs:354). The `BestCombo` and `BestAcc`/
`BestCoolPct` folds sitting either side of it are not. A 0.75× run therefore owns the list's
displayed best accuracy, best cool%, best combo and the "best" sort order.

**Fix.** Gate the record folds on the same predicate, and delete the duplicate arithmetic — have
`LoadBests` fold each line through `MergeBest` so there is one copy.

## 3. Restoring 1.00× before the last note launders a slowed run (MEDIUM)
`client/src/Game/Main.cs:1662` — `SaveRunArtifacts`

The rate written into the history line is `_rate` *as it stands when the run ends*, not the rate
the run was played at. Drop to 0.75× for the hard passage, press Shift+. back to 1.00× before the
final note, and the run is banked as a full-rate record — eligible for NEW BEST and for the bar in
finding 1.

**Fix.** Latch an effective rate per run: any non-1.00× used at any point during the run makes the
whole run practice.

## 4. Clearing the loop mid-lap leaves the SLICE playing (HIGH)
`client/src/Game/Main.cs:1101` — `ClearLoop`

Shift+L drops the marks and sets `_looping = false`, but the live `_session` is still the sliced
chart built by `LoopLap`. The player is returned to what looks like the normal song, and a few
seconds later it ends at the section boundary and throws up a results screen. The rest of the
chart is simply gone.

**Fix.** A lap is a different chart, so leaving one has to rebuild the real one — clearing the
loop while `_looping` restores the whole song from the top, exactly as R already does.

## 5. A loop start marked but never closed traps the next song (MEDIUM)
`client/src/Game/Main.cs:1091` — `MarkLoopPoint`

Two faults compounding. `FinishSession` clears `_looping` but not `_loopFrom`/`_loopTo`, so a
half-set mark survives the end of the song and into the next one, where it means nothing (it is a
time in a different chart). Then in the new song the second-mark branch rejects any playhead at or
before the stale start with **"LOOP END IS BEFORE ITS START — L TO SET A NEW START"** — and L does
not set a new start, it hits the same rejection again. Only Shift+L escapes, which the message
never mentions.

**Fix.** Marks belong to the song that was on screen, so clear them when a new song starts; and
make the guard do what its own message promises.

## 6. Ending a drill lap opens the full results screen (MEDIUM)
`client/src/Game/Main.Results.cs:114,152` and `client/src/Game/Main.cs:1650`

Fail a lap and the section — fifteen seconds of chart — is reported as a run: FULL COMBO on a
slice, and a verdict measured against the whole chart's personal best. Worse, `SaveRunArtifacts`
early-returns on `_runSaved` (which `LoopLap` deliberately sets true) and its `_replayPath` reset
is inside an `if (!_runSaved)`, so **`_replayPath` keeps pointing at an earlier, unrelated run** and
the screen offers its replay.

**Fix.** Carry "this was a lap" into the results build — no full combo, no verdict against the
chart's best — and clear the replay path unconditionally on the early return.

## 7. `Settings.Save()` erases the boot picker's memory (HIGH)
`client/src/Game/Settings.cs:456` — `Save`

`RecordLastPlayed` correctly reads the shared file and mutates it (Settings.cs:206-211). `Save()`
does not: it constructs a **fresh** `SharedState` carrying only `SongDirs`, `AudioOffsetMs` and
`TapJitterMs`, so `lastProfile`/`lastPlayedUtc` are dropped from `user://o2tom_library.json` on the
first settings write of every session — which is any favourite, hi-speed change or `FlushSettings`
on the way into a song. The feature works exactly until you touch anything.

**Fix.** Make `SaveShared` preserve the machine-wide keys it is not given, mirroring the existing
empty-`SongDirs` guard at Settings.cs:299, so no future caller can drop them either.

## 8. The duo profile is still offered two switches its race ignores (MEDIUM)
`client/src/Game/Main.Menu.cs:1102,1110` — `MenuInput`

d6057e9 removed Gauge mode and Endless mode from the duo *settings* screen because "DuoSession
always builds both sides on the PRACTICE gauge and `_endless` is only read by the solo branch of
the tick". Both are still live bare-letter shortcuts on the duo *song list*: E toggles `_endless`,
G cycles `_settings.GaugeMode`, the footer legend still advertises them, and a race ignores both.
Same dead-switch fault, one screen over.

**Fix.** Apply the commit's own rule to the song list — the keys and the legend entries go.

## 9. LAST PLAYED is an hour stale for most of the year (LOW)
`client/src/Game/Main.Menu.cs:1237` — `AgeLabel`

`lastPlayedUtc` parses back with `Kind == Utc`; `AgeLabel` subtracts it from `DateTime.Now`
(local). Under BST that reads an hour older than the truth, and "1h" for a run that just happened.
History rows are unaffected — they store local time — so the fix has to be Kind-aware.

## 10. The Theme Studio dock outlives the screen that draws it (MEDIUM)
`client/src/Game/Main.Menu.cs:920` — `WheelScroll`

`DrawStudio` is scoped to `State.Menu or State.Playing` (`Main.cs:1931`), but `_studioOpen` is only
ever cleared inside the studio itself. Open it with F2, press T for Stats, and an invisible dock
swallows the input: `WheelScroll` returns early on `_studioOpen`, and the Stats screen routes its
Up/Down arrows through `WheelScroll` too (`Main.cs:919`), so **the chart table cannot be scrolled
by any input at all**. F1 to the options screen has the same fault.

**Fix.** Close the dock when leaving the screens that draw it, and scope the `WheelScroll` branch
to those same states.

## 11. The boot gate's LAST PLAYED caption follows the cursor (MEDIUM)
`client/src/Game/Main.Options.cs:148`

The caption is drawn on `i == _profileSel` — the *highlighted* card — not on the profile the
shared file names. Arrow off Tom onto Mia at the boot gate and the caption moves with you, telling
you Mia played last. `_Ready` reads the remembered id (Main.cs:697-700) and then throws it away
after positioning the cursor.

**Fix.** Keep the remembered id and anchor the caption to it.

---

## Also noted, same defect class
`client/src/Core/StatsAggregator.cs` folds practice-rate runs into its per-chart best column
alongside the same ungated arithmetic as finding 2. Fixed here with findings 1–2 so the three
copies of "what counts as a record" agree.
