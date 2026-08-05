# b-craft — polish proposals (timing, sequencing, emphasis)

Read: every PNG in `reports/shots/`, `Main.cs`, `Main.Results.cs`, `Main.Duo.cs`, `Main.Menu.cs`,
`GameSession.cs`, `DuoSession.cs`, `UiKit.cs`, `UiTokens.cs`, `ScoreState.cs`, `PlayLog.cs`,
`BeatMap.cs`, `docs/visual-direction.md`.

Everything below is emphasis, sequencing and timing. No new colours, no glow, no ornament, no new
type sizes outside the token scale. Each item names what exists today before proposing anything.

Checked and **dropped as already existing**: results section sequencing (`Seq`, Main.Results.cs:130);
menu row stagger (Main.Menu.cs:1074); Loading→Playing fade (Main.cs:1674); jam-bar drain animation
(GameSession.cs:727); combo scale-punch (GameSession.cs:768); judgement hold+fade+per-hit punch
(GameSession.cs:796-815); countdown veil ramp (Main.cs:1790); Mia's star scale-in cascade
(Main.Results.cs:353-368); hover fills and pointer cursor (Main.cs:188, 1700); shortcut-card fade-out
(GameSession.cs:846). None of those need redoing.

---

## 1. The count-in is measured in seconds, in a game measured in beats

**Exists today.** `BeginRun` gives a duo match `_countdownLeft = 3.0` (Main.cs:985-988) and Ctrl-resume
gives the same 3.0 (Main.cs:1267-1270). `DrawPauseOverlay` prints `Math.Ceiling(_countdownLeft)` at
`Hero` in flat `Text` (Main.cs:1794-1804) — a static digit that changes on wall-clock seconds. The
veil fades over the last second so the frozen incoming pattern is readable, but the clock is stopped,
so there is nothing on screen carrying the song's tempo.

**Problem.** Both players re-enter a moving song blind. Tom pauses and resumes constantly while
drilling a section; the first bar after every resume is guesswork because 3 wall seconds tell you
nothing about where beat 1 is. Mia gets this countdown at the start of **every** race — it is the
first thing that happens in the mode they play together, and it teaches her nothing about the pulse
she is about to play to.

**Proposal.** Make the count-in an actual count-in: N beats of the song's own tempo at the resume
position, not 3.0 seconds, and let the digit land ON the beat.

**Sketch.**
- `GameSession` / `DuoSession` expose `public double BpmAtMs(double t) => _beatMap.BpmAt(t);`
  (`BeatMap.BpmAt` already exists, BeatMap.cs:43). Duo uses the left side's map.
- One helper in Main: `double CountInSeconds()` — `beatSec = 60 / bpm` (fall back to 3.0 when bpm ≤ 0,
  i.e. inside a stop segment); `beats = 4`; while `beats * beatSec < 2.0` add 4. So 120 BPM = 4 beats
  = 2.0 s, 90 BPM = 4 beats = 2.67 s, 200 BPM = 8 beats = 2.4 s. Never shorter than 2 s, always a
  whole musical bar.
- Both assignment sites (`BeginRun`, the Ctrl-resume case, `PauseActions()[0]`) call it instead of
  writing `3.0`.
- The digit becomes beats remaining: `Math.Ceiling(_countdownLeft / beatSec)` — 4, 3, 2, 1.
- The digit gets the punch the combo already has (GameSession.cs:768): scale 1.0→1.06→1.0 over
  `UiTokens.Instant`, keyed on the integer changing. Same easing, same token, no new vocabulary.
- Optional, one line: the judgement line under the veil takes the same beat pulse the live field uses
  (`accent with A = 0.7 + 0.3 * beatPulse²`, GameSession.cs:489) driven off `_countdownLeft` — so the
  bar you are about to hit is visibly ticking in time before the clock restarts.

**Files.** `client/src/Game/Main.cs` (BeginRun, PlayingInput Ctrl case, PauseActions, DrawPauseOverlay),
`client/src/Game/GameSession.cs` + `client/src/Game/DuoSession.cs` (one accessor each).
**Effort** medium. **Risk** low — nothing here touches the clock, judgement or `_pause` transitions;
only the duration value and the drawn digit change.

---

## 2. "Full combo" does not exist anywhere in the game

**Exists today.** Nothing. Grepped `client/src` and `docs/`: no full-combo, no no-miss concept. The
results screen prints `MISS 0` as the fourth row of a table (Main.Results.cs:261-269) at the same
weight as the other three. The song list detail pane shows `best / acc / max combo / plays`
(Main.Menu.cs:1451-1457). The stats screen counts grades. A flawless run and a run with one dropped
note are visually identical everywhere except two digits.

**Problem.** In this genre the no-miss clear is the achievement, not the accuracy percentage — and
this is the *O2Jam-fidelity* game for a player with hundreds of charts. `results.png` proves it: a
100.00% run's largest positive signal is the letter "S+" at 22px, and there is no way to look at the
song list and see which of 2,145 charts you have ever full-comboed. That is the single most
motivating fact the history file already contains and never says.

**Proposal.** Derive it — no new state, no new file format — and surface it in exactly two places.

**Sketch.**
- `RunSummary` gains `[JsonIgnore] public bool FullCombo => TotalJudged > 0 && MaxCombo == TotalJudged;`
  This is exact: `ScoreState.Apply` increments `Combo` on every effective Cool/Good (pill-converted
  BADs included, ScoreState.cs:131-135), so an unbroken run has `MaxCombo == TotalJudged`. Nothing to
  migrate — every existing history line already carries both numbers.
- **Results (Tom).** The hero row is `ACCURACY` micro-label, huge value, grade beside it
  (Main.Results.cs:187-192). Add a third element on that baseline, right of the grade, at `Data` in
  `UiTokens.Judge[0]` (cool — the tier colour that already means "clean"): `FULL COMBO`. It arrives at
  `Seq(4)`, i.e. ~320 ms after the hero, so it reads as a verdict on the numbers rather than
  competing with them. Nothing else on the screen moves.
- **Song select.** `BestStats` (Main.Menu.cs:130-137) gains `public bool FullCombo;`, set in
  `LoadBests` (Main.Menu.cs:344, `b.FullCombo |= run.FullCombo`) and in `MergeBest` (Main.cs:1502) so
  a run just finished folds in without a re-parse. The detail pane's `best` row (Main.Menu.cs:1453)
  prints `S+  ·  FC` — the `FC` in `Judge[0]`, everything else unchanged. Per key width, like every
  other best.

**Files.** `client/src/Core/PlayLog.cs`, `client/src/Game/Main.Results.cs`,
`client/src/Game/Main.Menu.cs`, `client/src/Game/Main.cs` (MergeBest).
**Effort** small. **Risk** low — one derived property, two draw sites, no persisted change.

---

## 3. The 2-player result has no reveal order — the most social screen is the least theatrical

**Exists today.** `DrawDuoResults` (Main.Duo.cs:378-511) draws the headline, the terms, both cards,
both sets of numbers, Mia's cheer and stars, and the running tally — **all on frame one**. There is
not a single `Seq()` call in the method, even though `Seq` lives in the same partial class and
`_resultsShownAt` is already stamped on entering `State.Results` (Main.cs:1635). Solo results
sequences over ~1 s; the screen two people watch together does not.

**Problem.** This is the payoff of the whole mode — two people at one keyboard, winner decided on
accuracy so a six-year-old can genuinely beat her dad. `duo_results.png` shows "IT'S A DRAW!" already
fully drawn above cards that are also already fully drawn. There is no moment. You cannot look up and
find out; the answer was on screen before you finished the song.

**Proposal.** Reverse the order. Reuse `Seq` verbatim — alpha only, no movement.

**Sketch.** Fade budget (`Seq` is 80 ms per step over `Base`):
1. `Seq(0)` — the two cards (`Raise` fill + accent rule) and both player names. Empty, waiting.
2. `Seq(1)` — each side's score.
3. `Seq(2)` — Tom's three data rows / Mia's cheer word.
4. `Seq(3)` — Mia's stars, keeping the existing per-star cascade but anchored 3 steps later.
5. `Seq(5)` — the headline `MIA WINS` / `IT'S A DRAW!` and the `by X% accuracy` line. ~400 ms after
   the cards, which is the whole point: the numbers are on screen and *then* the verdict lands.
6. `Seq(6)` — the running tally and the "best on this song" line.
Every string already exists; each `DrawString` colour is wrapped in the `Fade(...)` helper that
Main.Results.cs already uses (Main.cs:905).

**Files.** `client/src/Game/Main.Duo.cs` only.
**Effort** small. **Risk** low — presentation-only, no data, no layout change.

---

## 4. The song ends without a full stop, and the results screen cuts in

**Exists today.** When the last note is judged, `Engine.Finished` goes true and `_finishedAt` is set
to `t + 3000` (GameSession.cs:216-218; DuoSession.cs:278-279 uses 2500). For those 1.5–3 seconds the
field keeps running with nothing in it: the rails keep hue-cycling, the judge line keeps pulsing to
the beat, and the combo number sits frozen at its final value over empty lanes (GameSession.cs:765).
Then `FinishSession` flips to `State.Results` and the playfield **vanishes in one frame** — `_Draw`
case `State.Results` (Main.cs:1691) has no veil, unlike the Loading→Playing entry which does
(Main.cs:1674-1678, comment: *"the only hard cut in the game"* — it is not; this is the other one).

**Problem.** Every single run of every session ends this way, for both of them. Three seconds of dead
field, then a hard cut. §5 of the visual direction says *"Nothing appears/disappears instantly"* and
gives screen transitions 320 ms; this transition gets 0. The dead tail is also the natural place for
the run's verdict, and it is empty.

**Proposal.** Use the tail as an outro, and cross-fade out of it.

**Sketch.**
- **Settle.** When `Engine.Finished` (expose `public bool Finished => Engine.Finished;`), over
  `UiTokens.Slow`: the judge-line pulse holds flat at its 0.7 floor instead of beating, and the key
  console + lane dividers fade to `Rule` at 40%. The field stops asking for input, visibly.
- **Verdict.** One word in the base UI's own type — Display at `JudgementSize`, centred on the field,
  in the vertical band the judgement word occupies. `FULL COMBO` (`Judge[0]`, see proposal 2) /
  `CLEAR` (`Text`) / `FAILED` (`Judge[3]`). Fades in over `Base`, holds for the tail. Explicitly **not**
  themed and not routed through `ComboStyles` — this is base UI, which is hardcoded by owner rule.
  On Mia's profile the word is `WELL DONE!` in `Pink` and `FAILED` can never occur (Practice gauge).
- **Cross-fade.** In `_Draw`, `case State.Results`: for the first `UiTokens.Slow` after
  `_resultsShownAt`, draw `_session?.Draw(this)` / `_duo?.Draw(this, _gameSkin)` first, then a `Void`
  veil ramping 0→1, then the results content with `Seq` offset by `Slow`. The session is still alive
  at this point (`ResultsToMenu` is what releases it, Main.Results.cs:30) so this is safe.

**Files.** `client/src/Game/GameSession.cs`, `client/src/Game/DuoSession.cs`,
`client/src/Game/Main.cs` (`_Draw`), `client/src/Game/Main.Results.cs` (`Seq` offset).
**Effort** medium. **Risk** low-med — `_finishedAt` timing, judgement and scoring are untouched; the
only real care is that `Seq` is offset consistently so the sequenced sections do not start behind the veil.

---

## 5. NEW BEST arrives first, in 13px, and never says by how much

**Exists today.** `if (_newBest && !_session.Autoplay)` draws the literal string `NEW BEST` at
`UiTokens.Data` (13px), right-aligned at y=40 in the right column, at `Seq(0)` alpha — the same
instant as the 56px accuracy hero (Main.Results.cs:180-182). Separately, ~350 px away in the left
column, a muted line reads `prev best 1234 · 79.4% · 12 miss · 2026-07-30` (Main.Results.cs:232-239).
Both are true; neither is a comparison.

**Problem.** Two failures at once. (a) **Wrong moment** — it appears while the eye is locked on the
big number arriving in the opposite corner, so it is routinely missed entirely; by the time you look
right, it has been static for a second and reads as a label. (b) **Wrong content** — a training tool
should end every run with "better or worse, by how much", and the two numbers needed are already in
memory (`_prevBest`, and the run just built). Today you have to do the subtraction yourself, across
two columns.

**Proposal.** Move it to the end of the sequence, put the delta in it, and make it fire on *every*
recorded run — not only the good ones.

**Sketch.**
- Compute once inside `ResultsDerived` (Main.Results.cs:69-127, already built once per session):
  `dAcc = acc - _prevBest.Accuracy` in percentage points, `dScore = Score - _prevBest.Score`,
  `dMiss = Miss - _prevBest.Miss`.
- One line, drawn under the grade on the hero baseline, at `Seq(4)` — after the per-column bars have
  landed, so it is the last thing that moves on the screen:
  - new best → `NEW BEST · +1.8pp · +3,240 · −4 miss` in `ProfileSignal` (live data, §2.1 — correct
    use of amber, and it is pink for Mia by construction).
  - not a best → `−0.4pp off your best · +2 miss` in `Muted`. Same position, same size, same moment.
  - no history → the existing `first recorded play of this chart`, moved here from the left column.
- The old top-right `NEW BEST` and the stranded `prev best` line are folded into this one place, so
  the screen loses two orphans and gains a verdict.

**Files.** `client/src/Game/Main.Results.cs` only.
**Effort** small. **Risk** low.

---

## 6. Mia's star total is a number that was already there

**Exists today.** `DrawKidResults` (Main.Results.cs:330-401) does this well: the headline word, three
star slots with the earned ones cascading in at 160 ms intervals, `{stars} of 3 stars`,
`you hit N in a row!`, how many good hits the next star needs, and finally `{_kidStarTotal} stars
collected` at `Seq(2)` — drawn at its **final value**, from a cached lifetime sum
(Main.Results.cs:383-389).

**Problem.** The accumulating total is the one thing on that screen that spans sessions — it is her
progress bar for the whole game — and it arrives as a fait accompli. She has just watched three stars
scale in one by one, and then a number appears that was, as far as she can see, always going to say
that. The earning is animated; the *collecting* is not. She is six: the mechanism has to be visible.

**Proposal.** Count it up, after the stars land, and say what it is counting.

**Sketch.**
- `_kidStarTotal` is loaded from history *including* the run just written (`FinishSession` calls
  `SaveRunArtifacts` then resets `_kidStarTotal = -1`, Main.cs:1427-1430). So the previous total is
  `_kidStarTotal - StarsFor(acc)` — no extra file read.
- Starting at `_resultsShownAt + 200 + 3*160 + 200` (i.e. once the third star slot has finished),
  interpolate the printed number from previous → current over 600 ms, ease-out, integer steps.
- The label under it changes with it: while counting, `+{stars} stars!` in `Pink`; when it settles,
  the existing `{N} stars collected`.
- Nothing else on the screen changes. No sound, no particles.

**Files.** `client/src/Game/Main.Results.cs` only.
**Effort** small. **Risk** low.

---

## 7. The song list re-staggers itself on every keystroke you type

**Exists today.** `MenuRowAlpha` fades each visible row in over `Base` with a 20 ms per-row stagger
(Main.Menu.cs:1074-1076), anchored on `_menuAnimStart`. `ApplyFilter` ends by resetting that anchor
(Main.Menu.cs:499, *"rows stagger back in after every re-filter"*). `ApplyFilter` is called on **every
typed character** of a search (Main.Menu.cs:851) and on every Backspace (:847).

**Problem.** Typing at any normal speed restarts the animation before it finishes. With ~22 rows
visible at 1120px the last row needs 440 + 200 = 640 ms to reach full alpha; a 150 ms keystroke
interval means the list you are reading is permanently mid-fade and permanently dim — exactly while
you are trying to read it to decide whether to keep typing. Motion that is fighting the interaction
it is supposed to serve. Tom has 722 songs and search is how he reaches any of them.

**Proposal.** Motion marks *arrival*, not filtering. Re-anchor only when the view is replaced
wholesale; never on an incremental refinement of the same list.

**Sketch.**
- `ApplyFilter(bool restagger = true)`; the anchor reset moves behind the flag.
- `restagger: false` at the three incremental call sites: typed character (:851), Backspace (:847),
  Ctrl+F clear-and-restart (:836). Everything else — entering the menu, sort (:894), direction
  (:891), genre (:511), favourites (:888/:945), similar (:952), Esc clear-all (:1035), `BuildMenu`
  (:327) — keeps the stagger, because those genuinely are a new list.
- Rows that were already at alpha 1 stay at alpha 1 while you type; a search that *narrows* the list
  therefore just narrows it, instantly and legibly.

**Files.** `client/src/Game/Main.Menu.cs` only.
**Effort** small. **Risk** low.

---

## 8. The loading screen throws away the one thing it could show: the song

**Exists today.** `State.Loading` draws the wordmark, a spinner and the words `loading chart +
keysounds`, centred, with an `Esc cancel` hint (Main.cs:1655-1667). It knows `_loadSlot` — title,
difficulty name, level, note count, BPM, the `OjnHeader`. The cover for that song is already decoded
and in `_coverCache` (the detail pane drew it one frame ago, Main.Menu.cs:1419-1424) and its density
curve is already in `_curveCache` (warmed on selection, Main.Menu.cs:523-524). None of it is used.

**Problem.** Two things, opposite ends of the duration range. On a big O2Jam song the OJM decrypt is
seconds of dead screen with no connection to what you just chose — the cover you were looking at, the
level you picked, the shape of the chart all disappear and are replaced by a spinner. And on a fast
load the whole screen appears and vanishes inside a few frames, which reads as a flicker, not a
transition. For Mia this is worse than for Tom: she picks songs *by the picture* (that is why her
rows carry 36px thumbnails, Main.Menu.cs:1341-1347), and at the moment of commitment the picture is
taken away.

**Proposal.** Carry the song through the wait, and don't show the machinery unless there is a wait.

**Sketch.**
- Cover, centred, at 240px, from `GetCover(_loadSlot.Ojn)` — a cache hit by construction.
- Under it: title in `Display`/`Section`, then one Plex Mono line `Lv {level} · {diff} · {notes} notes
  · BPM {bpm}` in `Muted`. Same idiom as the detail pane, already-formatted values.
- The density curve under that, `UiKit.Waveform(..., playedFrac: 0)` at 48px — the shape of what is
  about to happen, and the same component the detail pane and the in-song progress bar use.
- Stamp `_loadingShownAt` when `Activate` sets `State.Loading`. The spinner and the words
  `loading chart + keysounds` are drawn **only** after 150 ms; the `Esc cancel` hint likewise. Under
  150 ms the screen is just the cover fading up, which is a transition rather than a flicker.
- The cover fades in over `Base` and the Loading→Playing veil already in place (Main.cs:1676) carries
  it out, so the whole menu → song path becomes one continuous move.

**Files.** `client/src/Game/Main.cs` (`_Draw` Loading case, `Activate`), reads
`GetCover`/`GetDensityCurve` from `client/src/Game/Main.Menu.cs`.
**Effort** small-medium. **Risk** low — draw-only; the async load path is untouched.

---

### Not proposed (considered, rejected)

- **UI sound on menu movement / results.** No assets exist, and a rhythm game that clicks over its own
  keysound bank is worse, not better. The one place silence is a real defect is the pause count-in,
  and proposal 1 solves that visually.
- **A failure marker on the results density band.** Real (a Classic-gauge death at 0:41 looks like a
  clear whose marks stop early) but it is legibility of a rare state; the seven above serve more
  evenings.
- **Anything on the empty lower half of the results screen.** Filling it with content is a feature
  decision, not polish, and `charter/analyze_history.py` + the stats screen already own "what to
  practise next".
