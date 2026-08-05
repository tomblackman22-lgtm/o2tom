# b — the together design round (2-player, Tom + Mia)

Design proposals only. Nothing here is a bug report, nothing here asks for a change to O2Jam
judgement semantics, the full combo count, the hardcoded base UI, classic note colours, the life
gauge, the fixed 3–7 key layouts, numpad-only player 2, height-scaled scroll, the hit structure,
or the kid denylist. Everything proposed is additive.

Read first: `client/src/Game/DuoSession.cs`, `client/src/Game/Main.Duo.cs`, the duo paths in
`client/src/Game/Main.cs` (`BeginSession`, `BuildDuoCharts`, `OpenDuoLevels`, `DuoLevelInput`,
`DrawDuoLevels`, `FinishSession`, `SaveDuoRun`, the `PauseState.Countdown` block),
`client/src/Game/Main.Menu.cs` (`MenuInput`, the row draw, the footer),
`client/src/Game/Main.Results.cs` (`DrawDuoResults` lives in Main.Duo.cs; `OpenStats`/`DrawStats`
here), `client/src/Core/DuoChart.cs`, `client/src/Core/PlayLog.cs`, and the pixels in
`reports/shots/duo_play.png` + `reports/shots/duo_results.png`.

---

## What the mode is today (so nothing below duplicates it)

Confirmed present, and deliberately **not** re-proposed:

- Per-player difficulty **and** per-player key width on a pre-match level screen, with the numpad
  live on Mia's box (`DuoLevelInput` handles `Kp8/Kp2/Kp4/Kp6`).
- The race is decided on **accuracy**, consistently, in three places: the live spine, the results
  headline, and `DuoRunSummary.Build`'s winner, all sharing `DrawEpsilon = 0.005`.
- A live tug-of-war bar in the spine, ×5 amplified, with a centre notch.
- Practice gauge on both sides — neither player can be knocked out.
- A 3-second countdown before every race (duo only) naming both players' real key rows.
- Mia's reward language on her results card win or lose (cheer + stars + "you hit N in a row").
- A running head-to-head tally, the last-5 initials strip, and "Mia's best on this song" on the
  results screen; a one-line record on the 2-player profile card.
- Race history persisted per race to `user://races_duo.jsonl` (`DuoRunSummary`, schema 2, with the
  real levels and widths each side played).
- Cover thumbnails in the song list for every non-Tom profile — the duo profile already gets them.
- `R` = rematch the same song.

## The seven gaps this round is written against

1. **The handicap is guessed blind every single time.** `OpenDuoLevels` seeds player 1 at the
   song's own level and player 2 at whatever she used last, clamped. Nothing anywhere reads the
   race history to choose it. The mode's whole promise is a close race and the setup step is a
   coin flip.
2. **Mia physically cannot pick the song.** In duo the song list is driven by ↑↓←→ and Enter —
   Tom's half of the keyboard. Her hands are on the numpad, which the level screen honours and the
   song list ignores. `Kp8/Kp2/Kp4/Kp6/Kp5/Kp0` are all unbound in `MenuInput`.
3. **The moment before a race is a blind 3-2-1.** The countdown starts on Tom's Enter whether or
   not a six-year-old has found numpad 4 yet.
4. **The moment it ends has no build and no story.** `DrawDuoResults` prints the winner instantly,
   fully formed. `Seq()` — the staged reveal the solo results screen uses — is never called on this
   screen. Nothing from *during* the race survives it: the tug-of-war bar is computed live and
   thrown away.
5. **There is no reason to play a second song.** `R` replays the same one. `_endless` is
   solo-only (`Main.cs:784` is inside the `_session is not null` branch). No series exists.
6. **The record does not tell a story, and in duo the stats screen is empty.** `OpenStats` reads
   `HistoryPath`, which for the duo profile is `history_duo.jsonl` — a file the duo-history
   migration deliberately moved away. Press `T` in 2-player and you get *"no recorded runs yet"*
   over the top of a race file that may hold hundreds of races.
7. **Mia's progress is invisible because the handicap moves under her.** Accuracy at level 3 and
   accuracy at level 6 are not comparable and the mode never relates them, so "am I getting
   better?" has no answer on any screen.

---

## Proposals

### 1. Give Mia the numpad in the song list, and a shelf of her own songs

**Problem.** Gap 2. The one thing a six-year-old most wants to do at the start of an evening —
choose — is the one thing she cannot reach without leaning across her dad's hands. And even
reaching it, 715 rows sorted A-Z is not a menu a new reader can use.

**Proposal.** In duo mode only, route the numpad through the song list on exactly the convention
the duo level screen already teaches: `Kp8/Kp2` move the selection, `Kp4/Kp6` change the difficulty
tab (the list's ←→), `Kp5` picks (as does `KpEnter`, already bound). `Kp0` toggles **Mia's shelf**:
her favourites (read from her own profile file) ∪ every song she has raced, ordered by her own best
accuracy, capped at 32. Mark rows she has *won* on with a small pink star so scrolling her shelf is
scrolling her trophy cabinet.

**Why it matters.** Choosing is half of what a child gets out of a shared game. This also removes
the daily friction of Tom having to drive her choice by proxy, and the won-here marker is the
cheapest possible version of "the record tells a story" — it lives where she is already looking.

**Sketch.**
- `MenuInput`, guarded on `DuoMode`, before the existing switch:
  `Kp8 → MoveSelection(-1)`, `Kp2 → MoveSelection(+1)`,
  `Kp4/Kp6 → _diffFilter` ±1 (same wrap as `Key.Left/Right`),
  `Kp5 → OpenDuoLevels(SlotFor(_filtered[_menuIndex]))`,
  `Kp0 → _miaShelf = !_miaShelf; ApplyFilter();`.
  These keys are unbound in the menu today; the only numpad keys `MenuInput` touches are
  `KpEnter` and `KpAdd/KpSubtract` (custom tab only).
- `_miaShelf` joins the filter chain in `ApplyFilter` next to `_favoritesOnly`, is cleared by
  `MenuEscape`, and shows in the live-flags strip as `MIA'S SHELF`.
- Shelf membership, built once per (race history, Mia favourites file) and cached like
  `_duoRecord`: `HashSet<string>` of `"title|artist"` from `DuoRaces()` (`r.Title` matched against
  `SongEntry.Title`) ∪ Mia's `Favorites` read via the existing cross-profile pattern
  (`ProfileSettingsPath("mia")` + deserialise, exactly as `ProfileKeys` does — do not switch
  profiles). Sort key: her best `P2Accuracy` on that title, descending.
- Won-here marker: a second `HashSet<string>` of titles where `WonBy(r, r.P2Name)`; drawn at
  `margin + 10` on the title row in `UiTokens.Pink`, next to the existing ★ favourite mark.
- Footer: in duo, add a fourth key row — `numpad 8 2` move · `4 6` difficulty · `5` play ·
  `0` Mia's shelf.

**Files.** `client/src/Game/Main.Menu.cs` (MenuInput, ApplyFilter, row draw, footer),
`client/src/Game/Main.Duo.cs` (shelf/won-set builders next to the race-history cache),
`client/src/Game/Main.cs` (`_miaShelf` field + invalidation in `InvalidateDuoHistory`),
`client/src/Game/Main.Harness.cs` (a `--autotest-input` case per new key).

**Effort.** Small. **Risk.** Low — additive keys on a screen where they currently do nothing.

---

### 2. Suggest the handicap from their own race history

**Problem.** Gap 1. Every new song restarts the guessing. Getting it wrong costs the whole song:
either a six-year-old is buried for three minutes, or the "win" is hollow because dad was on
level 3. The data to do better is already on disk — `races_duo.jsonl` records both levels, both
widths and both accuracies for every race ever played.

**Proposal.** A `DuoHandicap.Suggest(...)` in Core that reads the race history and proposes the
level for Mia's side that makes the two predicted accuracies meet. Show it as a ghost value under
her number on the level screen with a one-key accept. **Never auto-apply** — the number they chose
is always the number that runs.

**Why it matters.** The best thing this mode can produce is a six-year-old genuinely beating her
dad. That only happens when the race is close, and closeness is currently luck. It is also the one
place where "deep analytics" and "an evening with my daughter" are the same feature.

**Sketch.**
- New `client/src/Core/DuoHandicap.cs`, pure, no Godot:
  ```
  public static Suggestion Suggest(IReadOnlyList<DuoRunSummary> races, int songLevel,
                                   int p1Level, int p1Keys, int p2Keys)
  ```
  returning `(int level, Confidence conf, string reason)`.
- Model, deliberately crude and documented as such. Per side, take the last 40 races with
  `HandicapKnown`. Collect points `(level, accuracy)` at the width now being played. Least-squares
  fit `acc ≈ a0 + b·(level − L̄)`. Clamp `b` to `[-0.030, -0.002]` per level — accuracy must fall
  as level rises, and a three-point fit will happily invert. With fewer than 3 distinct levels use
  the house default `b = -0.012`. Fewer than 3 points at that width: widen to all widths and apply
  a flat `0.04` accuracy penalty per extra key, flagged in the source as an unvalidated constant to
  be replaced once there is data.
- Solve `acc₂(L₂) = acc₁(p1Level)` for `L₂`, round, clamp to `[1, songLevel]`.
- Confidence: `High` ≥8 points at width, `Low` 3–7, `None` <3 → suggest nothing and say
  *"not enough races yet"* rather than print a fabricated number.
- Level screen: under Mia's big number, `suggested 5 · H to take it` (and `numpad .` so she can take
  it herself). Plus a plain-English read of the numbers **currently** set, recomputed as they move:
  predicted gap <4pp → *"should be a close race"*; 4–12pp → *"Tom favoured"* / *"Mia favoured"*;
  >12pp → *"one-sided"*. That sentence is the part a six-year-old can act on.
- Results screen, one muted line: *"predicted 2.1% apart · actual 0.8%"* — the loop that makes the
  suggestion trustworthy, and free once the predictor exists.
- Tests: `tests/DuoHandicapTests.cs` — empty history returns `None`; a monotone synthetic history
  recovers the planted level within ±1; an inverted history is clamped, not obeyed; the suggestion
  never leaves `[1, songLevel]`.

**Files.** `client/src/Core/DuoHandicap.cs` (new), `client/src/Game/Main.Duo.cs` (level screen draw
+ `H` / `KpPeriod` in `DuoLevelInput`; results line), `client/src/Game/Main.cs` (cache the
suggestion beside `_duoTally`), `tests/DuoHandicapTests.cs` (new).

**Effort.** Medium. **Risk.** Medium — it is a prediction over a handful of points. Contained by
being advisory only, by the clamped slope, and by refusing to speak below 3 samples.

---

### 3. A ready gate instead of a blind 3-2-1

**Problem.** Gap 3. The countdown exists precisely because "the OTHER player still has their hands
off the numpad when Enter is pressed" (the comment at `Main.cs:978`), and then it starts on a timer
anyway. Three seconds is not long enough to find numpad 4 when you are six, and the cost is the
first bar of the race.

**Proposal.** Hold the countdown until both sides have physically touched their own keys. Two
plates on the veil — TOM with his real key row, MIA with hers — each unlit until that side presses
any of its own lane keys, then lit in that side's accent. When both are lit, the existing 3-2-1
runs unchanged.

**Why it matters.** It is the one moment in the mode designed to get two people started together,
and it currently starts without them. It also teaches: she presses a key, her plate lights, she
learns which keys are hers by doing rather than by reading a legend.

**Sketch.**
- Add `PauseState.Ready` ahead of `Countdown`. `BeginSession`'s duo branch (`Main.cs:982-988`) sets
  `_pause = PauseState.Ready` instead of `Countdown` and leaves the clock paused.
- `PlayingInput`'s duo routing already resolves a keycode to `(player, lane)` via `LayoutFor` /
  `DuoRightKeysFor` (`Main.cs:1347-1358`). In `Ready`, that same resolution sets
  `_readyP1`/`_readyP2` and consumes the press — it must not reach `_duo.Press`.
- Both ready → `_pause = PauseState.Countdown; _countdownLeft = 3.0;` — no other code changes.
- Draw in `DrawPauseOverlay`, replacing the `Countdown` sub-line for this state: two plates at
  `_h*0.42f`, each `280×64`, showing name + real key row; unlit `UiTokens.Raise` with muted text,
  lit filled with that side's accent. Under them: *"press any of your keys"*. Autoplay skips the
  gate entirely (it already skips the countdown path).
- Escape from `Ready` → `AbortToMenu`, same as pause.
- 20-second failsafe: if one side never presses, fall through to the countdown with a muted
  *"starting anyway"* — a stuck ready gate must never be the reason the evening ends.
- Harness: extend the `--autotest-input` duo case to assert that a P2 lane key clears P2's ready
  flag and that `_duo.Press` recorded nothing while in `Ready`.

**Files.** `client/src/Game/Main.cs` (`PauseState`, `BeginSession`, `PlayingInput`,
`DrawPauseOverlay`), `client/src/Game/Main.Harness.cs`.

**Effort.** Small. **Risk.** Low — one new state in front of an existing one.

---

### 4. Make the finish worth watching: the lead track and a staged reveal

**Problem.** Gap 4. The tug-of-war bar is the best thing on the play screen and it is destroyed the
instant the song ends. The results screen then states the outcome flat and complete, with no build
and nothing about the *shape* of the race. When Mia loses, the biggest thing on screen is her dad's
name; there is nothing on the page that says she was ahead at the halfway point, even when she was.

**Proposal.** Record the lead every half second during the race, and make the results screen replay
it: a two-colour ribbon of who led when, drawn left to right over about a second, then the two
accuracies counting up, then the winner. Under the ribbon, the facts of the race —
*"MIA LED FOR 41% OF THE SONG · 6 LEAD CHANGES"* — and one story line chosen from the history.

**Why it matters.** This is the moment the evening is actually for. A race that was close deserves
to feel close in the retelling, and a loser who led for half the song deserves to see it. It is also
the only artefact of a race that both of them can point at.

**Sketch.**
- `DuoSession`: `readonly List<(float tFrac, float la, float ra)> _lead`, appended in `Update` when
  `_songTimeMs - _lastLeadSample >= 500`. A 3-minute song is ~360 entries — nothing. Expose
  `LeadTrack`, plus derived `P1LedFrac`, `P2LedFrac`, `LeadChanges` (sign flips of `la-ra` outside a
  `DrawEpsilon` dead-band), `MaxLeadPp`.
- `DrawDuoResults` gains a `Seq()` sequence, the same one `DrawResults` already uses off
  `_resultsShownAt`: step 0 song + terms, step 1 ribbon wipe, step 2 accuracies counting, step 3
  headline + margin, step 4 cards + tally.
- Ribbon: `640×48` centred under the headline; one 2px column per sample, coloured by whoever led,
  height ∝ `min(|gap|, 0.20)`; centre hairline for level. It reads instantly and needs no legend.
- Story line, from the cached `_duoTally` plus this race, first match wins:
  *"CLOSEST RACE YET — 0.4% APART"* · *"MIA'S 3RD WIN IN A ROW"* · *"MIA'S BEST EVER ON THIS SONG"* ·
  *"MIA'S FIRST WIN ON THIS SONG"* · *"TOM LED ALL THE WAY"* · *"THE LEAD CHANGED 9 TIMES"*.
- Persist only the four derived numbers, not the track: `DuoRunSummary` schema 3 adds
  `p1LedFrac`, `leadChanges`, `p1Judged`, `p2Judged` (the judged counts are needed by proposals 6
  and 7 and cost nothing here). Missing members deserialise to 0 on schema-2 lines, and
  `HandicapKnown` is unchanged.

**Files.** `client/src/Game/DuoSession.cs`, `client/src/Game/Main.Duo.cs` (`DrawDuoResults`,
`SaveDuoRun`), `client/src/Core/PlayLog.cs` (schema 3), `tests/PlayLogTests.cs`.

**Effort.** Medium. **Risk.** Low. The one thing to watch: the reveal must be skippable — any key
during the sequence jumps to the end state, or a rematch-happy pair will hate it by race four.

---

### 5. Best-of series, with Mia picking every other song

**Problem.** Gap 5. One race is a two-minute thing. An evening is six of them, and the game has no
concept of that: after every race the two of them are dropped back into a 715-row list with no
thread connecting anything. Nothing carries, nothing builds, and there is no moment where a set of
races resolves into a result.

**Proposal.** A best-of-3 or best-of-5 series set on the level screen, with the **song pick
alternating between them and Mia picking first**. Between rounds the results screen says who leads
and what it takes to win. At the end, a series result naming the three or five songs and the margin
in each.

**Why it matters.** It is the reason to sit down for twenty minutes rather than two, it removes the
"what now?" beat after every race, and alternating picks makes Mia's turn to choose a rule of the
game rather than a favour. A series she wins is a bigger thing to have won than a song.

**Sketch.**
- `DuoSeries` on `Main`: `Target (1/3/5)`, `P1Wins`, `P2Wins`, `List<DuoRunSummary> Races`,
  `PickTurn` (0 = Mia). In-memory for the evening; only the finished series is written.
- Level screen: extend `_duoLevelField` from `{0,1}` to `{0,1,2}`, where field 2 is a centre strip
  under both boxes reading `BEST OF  1 · 3 · 5`, side-agnostic, reachable by ↓ from either box's
  keys row and by `Kp2` from Mia's. `_duoLevelSnapshot` grows a member so Escape still restores it.
- Results screen, when a series is live: a strip above the headline —
  `ROUND 2 OF 3 · MIA LEADS 1–0`. Footer becomes `Enter` next round · `R` replay this song ·
  `Esc` end series (with the existing two-press Escape confirm pattern).
- "Next round" returns to the song list with a banner `MIA PICKS ROUND 2` and the numpad live
  (proposal 1). Levels persist across rounds; the suggestion (proposal 2) re-runs per song because
  the song level changes.
- Series end: `DrawDuoSeriesResult` — `MIA WINS THE SERIES 2–1`, the round table (song, both
  levels, margin, winner), and one record line. Written as one `DuoSeriesSummary` line to
  `user://series_duo.jsonl` (new Core type beside `DuoRunSummary`; per-race lines still land in
  `races_duo.jsonl` unchanged, so nothing double-counts).
- A drawn round counts for neither side and the series extends by one round, capped at
  `Target + 2` so a pair of draws cannot run forever.

**Files.** `client/src/Game/Main.Duo.cs` (level strip, series state machine, results strip, series
screen), `client/src/Game/Main.Menu.cs` (the picks-banner), `client/src/Game/Main.cs` (series field,
`FinishSession` hook), `client/src/Core/PlayLog.cs` (`DuoSeriesSummary`),
`tests/PlayLogTests.cs`, `client/src/Game/Main.Harness.cs`.

**Effort.** Medium. **Risk.** Medium — it is the first piece of state in this mode that spans more
than one song, so every exit path (Escape, profile switch, quit mid-series) has to clear it.

---

### 6. A races screen: the record between them, told properly

**Problem.** Gap 6. Press `T` in the 2-player profile and the game says *"no recorded runs yet"*
over a race file that may hold hundreds of races, because the stats screen reads the solo history
path. Everything the mode knows about their rivalry is compressed into two lines on the results
screen and one on the profile card.

**Proposal.** Route `T` in duo to a **races** screen built from `races_duo.jsonl`: the record, the
streaks, the closest race, the biggest upset, Mia's win rate by handicap gap, her accuracy trend
over the months, and a scrollable per-song table.

**Why it matters.** This is the answer to "does the record between them tell a story worth having".
Right now it is a scoreline; it should be the shelf where the evenings accumulate. Mia's win rate
by handicap gap is also the honest audit of proposal 2 — it shows whether the handicaps are
actually producing close races.

**Sketch.**
- `client/src/Core/RaceStats.cs`, pure: `RaceStats.Build(IReadOnlyList<DuoRunSummary>)` →
  totals; wins/draws per player; current and longest streak per player; closest race and biggest
  margin (with song and date); mean margin over the last 10; win rate bucketed by handicap gap
  (`P1Level − P2Level` in bands 0, 1-5, 6-15, 16+); Mia's level ladder per width (proposal 7);
  a monthly series of her mean accuracy and her mean level; per-song rows (races, wins each, her
  best accuracy, her best level).
- `client/src/Game/Main.Races.cs`: `OpenRaces()` / `DrawRaces()` / `RacesInput()`, reusing the
  stats screen's 8-row scroll window and `WheelScroll` case so nothing past row eight is
  unreachable. `Key.T` in `MenuInput` routes to `OpenRaces()` when `DuoMode`, `OpenStats()`
  otherwise. `Kp8/Kp2` scroll it so Mia can read it too.
- Headline block, in her language as well as his: *"TOM 14 — MIA 11"*, *"MIA HAS WON THE LAST 3"*,
  *"CLOSEST: 0.2% APART ON <song>"*.
- Guard: races with `HandicapKnown == false` (schema-1 lines) are counted in the totals and
  excluded from every level-based statistic, and the screen says how many were excluded rather
  than silently dropping them.
- Tests: `tests/RaceStatsTests.cs` — streaks across draws, bucket boundaries, empty history,
  schema-1 exclusion.

**Files.** `client/src/Core/RaceStats.cs` (new), `client/src/Game/Main.Races.cs` (new),
`client/src/Game/Main.Menu.cs` (`T` routing, wheel case), `client/src/Game/Main.cs` (`State.Races`),
`tests/RaceStatsTests.cs` (new).

**Effort.** Medium. **Risk.** Low — read-only over a file that already exists.

---

### 7. Mia's ladder: the one number that only goes up

**Problem.** Gap 7. The handicap moves under her, by design, so her accuracy is deliberately pinned
near 50/50 forever. Every reward she gets (stars, cheers, "best on this song") is scored against a
difficulty that was chosen to be beatable. There is no surface anywhere that answers *"am I getting
better?"* — which for a six-year-old learning an instrument-shaped skill is the whole point.

**Proposal.** One derived number per key width: **the highest chart level she has ever raced at and
still hit 80%**. It only goes up, it is immune to the handicap moving, and it is the natural prior
for proposal 2's suggestion.

**Why it matters.** It converts "dad made it easier for me" into "I can play level 7 now". It is
the single most motivating number this mode can show a learner, and it costs one pass over a file
that is already loaded and cached.

**Sketch.**
- Derived in `RaceStats` (proposal 6) or standalone: for each width `k`, the max `P2Level` over
  races where `P2Keys == k`, `P2Accuracy >= 0.80`, and `P2Judged >= 30`. The judged-count guard is
  the honest part — without it a heavily thinned 12-note chart at level 40 mints a fake ladder
  step. It needs the `p2Judged` field from proposal 4's schema-3 bump; schema-2 lines fall back to
  `P2MaxCombo >= 30`, which is a weaker but non-fabricated proxy.
- Three surfaces, no new screen:
  1. Level screen, under her number: `your best ever: level 6` — and when the chosen level is
     above it, `NEW GROUND` in pink, so she can see she is reaching.
  2. Duo results, on her card, when this race set a new step: `NEW BEST — LEVEL 7!` with the
     existing star art, win or lose. **Losing a race can still be the best thing she has done**,
     and today nothing says so.
  3. The 2-player profile card blurb, replacing or joining `DuoRecordLine`.
- Feeds proposal 2: with fewer than 3 fitted points, seed the suggestion at her ladder level for
  that width rather than at last-used.

**Files.** `client/src/Core/RaceStats.cs` (or a small `DuoLadder` helper),
`client/src/Game/Main.Duo.cs` (level screen + results card), `client/src/Game/Main.Options.cs`
(profile card blurb), `tests/RaceStatsTests.cs`.

**Effort.** Small. **Risk.** Low, provided the judged-count guard ships with it.

---

### 8. Together mode: one song, one score, split between them

**Problem.** The mode is called 2-player and every single thing in it is adversarial. Two people at
one keyboard produce two separate numbers and a winner. There is no way for a six-year-old and an
expert to make one thing together — and an asymmetric pair is exactly the pair for whom co-op is
better than versus, because her contribution can be real without being equal.

**Proposal.** A second duo mode, `TOGETHER`, where the song's notes are **partitioned** between the
two sides — every note played exactly once, by one of them — feeding one shared combo, one shared
accuracy and one shared best per song.

**Why it matters.** A shared combo is the most bonding mechanic rhythm games have. Tom cannot get
the run without her notes; she can see the number she is holding up. And the shared best on a song
is a thing they own jointly, which nothing in the game currently is.

**Sketch.**
- `DuoChart.Split(source, p1Keys, p2Keys, gapMs)` → `(Chart p1, Chart p2)`. Reuse the existing
  `Thin` selector to choose Mia's spine (it already picks holds first and rotates lanes), then
  **remove exactly those source notes** from Tom's chart before folding his side. `gapMs` comes from
  her chosen level exactly as `ThinToLevel` does today, so the level screen is unchanged.
  Coverage invariant, asserted in tests: `p1.Notes ∪ p2.Notes` maps back to every source note
  exactly once, modulo the notes `ToLanes` legitimately drops on each side.
- Floors, so a sparse song cannot starve either side: Mia's share ≥ 8% of source notes, Tom's
  ≥ 50%. Outside those, fall back to Versus with a flash saying why — a silently degraded co-op is
  worse than none.
- `DuoSession.Mode { Versus, Together }`. The two `JudgeEngine`/`ScoreState` pairs are **untouched**
  — every judgement is exactly what it is today. The shared readout is derived on top:
  - shared accuracy = `(cool₁+cool₂ + (good₁+good₂)/2) / (judged₁+judged₂)`;
  - shared combo = a `DuoSession`-owned counter, **shown as the full count** like everywhere else;
  - **the combo rule is the design call**: a hit on either side extends it; a miss on *Tom's* side
    breaks it; a miss on *Mia's* side does not. Stated on screen as *"Mia can only add"*. It keeps
    the tension for the expert and removes the "I ruined dad's combo" moment for the six-year-old.
- Spine becomes the shared HUD: one accuracy, one combo, one progress. Both fields, both accents,
  both key legends stay exactly as they are — the two halves still look like two people.
- Results: `OUR SCORE 94.2%` with a joint best per song stored in `user://coop_duo.jsonl`, plus a
  per-side breakdown underneath so each of them can still see their own hand. `NEW SHARED BEST`
  is the payoff line.
- Entry: `VS / TOGETHER` on the same centre strip as proposal 5's BEST OF.
- Self-test: extend `DuoSelfTestOne` to cover coverage, both floors, and playability at every
  width pair, plus a `--autotest-duo` autoplay pass in Together mode.

**Files.** `client/src/Core/DuoChart.cs` (`Split`), `client/src/Game/DuoSession.cs` (mode, shared
tallies, spine), `client/src/Game/Main.Duo.cs` (mode toggle, chart build, results),
`client/src/Core/PlayLog.cs` (`CoopRunSummary`), `tests/DuoChartTests.cs`,
`client/src/Game/Main.Harness.cs`.

**Effort.** Large — and it is the one speculative proposal here. **Risk.** Medium. The combo rule
is a judgement call that only play-testing with Mia can settle, and the partition needs its floors
before it goes near a real song. Worth doing **after** 1–4, not instead of them.

---

## Suggested order

1 → 3 → 2 → 4 → 7 → 5 → 6 → 8.

1 and 3 are small, certain, and change the first thirty seconds of every evening. 2 and 4 are the
two halves of "make the race worth having" and share no code. 7 is nearly free once 4's schema bump
lands. 5 and 6 are the accumulation layer. 8 is a different game, proposed honestly as one.

## Shared dependency

Proposals 4, 6 and 7 all want `DuoRunSummary` schema 3 (`p1LedFrac`, `leadChanges`, `p1Judged`,
`p2Judged`). It is a pure addition — schema-2 lines deserialise with those members at 0, and every
reader must treat 0 as *unknown* rather than as a measurement, exactly as `HandicapKnown` already
does for the schema-1 era.
