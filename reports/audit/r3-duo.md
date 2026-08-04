# r3 — 2-player (duo) mode deep audit

Reviewer: `duo` · 2026-08-04 · first review of this code.

Scope read in full: `client/src/Game/DuoSession.cs`, `client/src/Core/DuoChart.cs`, the duo paths
in `client/src/Game/Main.cs` (`BeginSession`, `TickSession`, `PlayingInput`, `DrawDuoResults`,
`DuoSelfTest`, `DuoShotsTick`, `ResultsInput`, `SaveRunArtifacts`), plus `Settings.Load` /
`ApplyMiaDefaults`, `JudgeEngine`, `ScoreState`, and `GameSession` for A/B comparison.
Pixel evidence: `reports/shots/duo_play.png`, `reports/shots/duo_results.png`.

Nothing here proposes touching judgement semantics, the hardcoded base UI, the hit structure,
the note colours, or the profile/key layout — all LOCKED.

**Headline:** the mode is structurally sound (per-side engines are genuinely independent, the
fixed sound schedule is the right call, practice gauge is the right call for a family), but the
two biggest player-facing promises are broken: **Mia cannot win**, and **the two players are the
same colour**. Both are visible in the two duo screenshots as they stand.

---

## D1 — The results screen crowns the winner on raw SCORE, so player 2 can never win  (HIGH)

`Main.cs:2606-2617` · `DuoSession.cs:433-436`

```csharp
bool draw   = a.Score == b.Score;
int  winIdx = a.Score >= b.Score ? 0 : 1;
...
$"by {Math.Abs(a.Score - b.Score)} points"
```

The in-song spine is explicit about the yardstick, and it is correct:

> `DuoSession.cs:433` — "the sides can be playing different charts (7-key vs 3-key), so the race
> is decided on ACCURACY, not raw score — otherwise the bigger chart always 'wins'"

The results screen then decides it on `ScoreState.Score`, which is `200 + JamCount*10` **per
judged note** (`ScoreState.cs:71`). Player 1 plays the full 7-key chart; player 2 plays a chart
thinned to level 1-4. The note counts differ by 3-10×, so the score gap is a note-count gap.

This is not theoretical — `reports/shots/duo_results.png` is the proof. Both sides finished
**100.0 % accuracy, 0 MISS**. That is a dead-level tie on the advertised yardstick. The screen
says **"TOM WINS — by 800 points"**, purely because Tom's chart had 6 notes and Mia's had 2.

**Fix (concrete).** In `DrawDuoResults`, compute the same accuracy the spine uses and rank on it:

```csharp
double Acc(ScoreState s) => s.TotalJudged == 0 ? 0
    : (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged;
double aa = Acc(a), ba = Acc(b);
bool draw   = Math.Abs(aa - ba) < 0.0005 && a.MaxCombo == b.MaxCombo;   // tie-break on combo
int  winIdx = aa > ba || (Math.Abs(aa - ba) < 0.0005 && a.MaxCombo >= b.MaxCombo) ? 0 : 1;
```

and change the sub-line from `by N points` to `by {Math.Abs(aa-ba)*100:F1}% accuracy`. Better still,
expose `DuoSession.Standings` as `(name, score, pink, accuracy)` so the two screens can never drift
apart again — the accuracy expression is already implemented once at `DuoSession.cs:38-39` and is
currently duplicated by hand at `Main.cs:2638-2640`.

While in there: the cards show no song title, no difficulty, and no handicap. Add a line under the
headline — `"{title} {diff} · TOM 7K {n} notes · MIA level {lvl}, {m} notes"` — otherwise "TOM WINS"
looks unearned even when it is earned.

**Impact:** high. **Risk:** low (one screen, no engine change).
**Player value:** the winner is the player who actually played best, so Mia can win.

---

## D2 — Out of the box both players get the identical pink Unicorn theme and near-identical accents  (HIGH)

`DuoSession.cs:92-95, 224-233` · `Settings.cs:236, 251-261` · `Main.cs:2599-2604`

Two independent mechanisms collapse the two players onto the same colour.

**(a) Combo/judgement theme.** `Settings.Load()` applies `ApplyMiaDefaults()` to the **duo**
profile as well as Mia's (`Settings.cs:236`), and that sets `GameTheme.ComboStyle = Unicorn`
(`Settings.cs:255-258`). `DuoSession` then hands player 1 `settings.GameTheme.ComboStyle`
(`DuoSession.cs:92`) and player 2 `UnicornStyle()` (`DuoSession.cs:94, 112-116`). On a fresh duo
profile those are **the same index**, so both sides render the same pink Unicorn combo number and
the same pink judgement words. The class doc-comment says player 2 "gets the pink/unicorn
treatment" as her identity — she does not; both do. `duo_play.png` shows Tom's `6` and Mia's `2`
in identical pink.

**(b) Accent.** Player 1's accent is a full hue cycle, `Color.FromHsv(h, 0.62f, 1f)` with
`h = ticks%8000/8000` (`DuoSession.cs:231-232`, mirrored at `Main.cs:2602-2603`). Roughly one
eighth of that cycle is magenta/pink, i.e. Mia's `UiTokens.Pink` (`FF7ACD`). During that window
the field borders, judgement line, key flashes, name plate and results card of BOTH players are the
same colour. `duo_results.png` caught it exactly: "TOM WINS" and both card rules are pink.

**Fix (concrete).** Two small changes, neither touches the locked hue-cycling accent for solo:

1. `DuoSession` ctor — if the shared theme resolves to the unicorn style, move player 1 off it:
   `int p1Style = settings.GameTheme.ComboStyle == UnicornStyle()
        ? (UnicornStyle() + 1) % ComboStyles.All.Count : settings.GameTheme.ComboStyle;`
2. `DuoSession.Accent(false)` and the local `Accent` in `DrawDuoResults` — clamp player 1 to a cool
   band that cannot reach pink: `float h = 0.45f + 0.30f * (Time.GetTicksMsec() % 8000 / 8000f);`
   (cyan → blue → violet). Still alive, still hue-cycling, never Mia's pink.

**Impact:** high. **Risk:** low.
**Player value:** you can tell at a glance which half of the screen is yours.

---

## D3 — The VS bar barely moves, and it points the wrong way  (MED-HIGH)

`DuoSession.cs:435-442`

```csharp
float leftShare = la + ra <= 0 ? 0.5f : (float)(la / (la + ra));
```

Rhythm-game accuracies live in the 80-100 % band. A crushing 95 % vs 80 % lead maps to
`0.95/1.75 = 0.543` — the bar moves **4 % of its length**. A more typical 96 vs 92 moves it 1 %.
It is a tug-of-war that never budges, so nobody looks at it.

Second problem: the bar is **vertical** (`barY = _h*0.5-90, barH = 180`, `DuoSession.cs:438-442`)
sitting between two side-by-side fields. Player 1 is on the *left*, player 2 is on the *right*, but
their colours are stacked *top* and *bottom*. In `duo_play.png` it reads as a purple/pink
thermometer with no meaning.

**Fix (concrete).** Make it horizontal and amplify the difference:

```csharp
float lead = (float)Math.Clamp((la - ra) * 5.0, -1.0, 1.0);   // ±20 accuracy points = full swing
float split = w * (0.5f + lead * 0.5f);
c.DrawRect(new Rect2(x0,         barY, split,     14), Accent(false));  // left = player 1
c.DrawRect(new Rect2(x0 + split, barY, w - split, 14), Accent(true));   // right = player 2
```

Keep the two `%` readouts where they are; they are the precise numbers, the bar is the glance.
Free the ~180 px of reclaimed vertical spine for the song title, which the duo field currently
never shows anywhere.

**Impact:** med-high. **Risk:** low.
**Player value:** one glance at the middle tells you who is ahead and by how much.

---

## D4 — `Thin()` always keeps the lowest lane, so easy charts hammer one key  (MED)

`Core/DuoChart.cs:61-73`, specifically line 65

```csharp
foreach (ChartNote n in threeLane.Notes.OrderBy(n => n.T).ThenBy(n => n.Col))
{
    if (n.T - lastKept < minGapMs) continue;
```

`ToThreeLanes` deliberately preserves chords across different lanes (it only drops same-lane
collisions, `DuoChart.cs:45-51`). `Thin` then walks that list ordered by **time, then column**, and
keeps the first note it sees per gap window. At every chord the survivor is therefore **always the
lowest-numbered lane**. On a chord-heavy chart — most O2Jam charts — Mia's level 1-3 pattern
degenerates towards repeated numpad-**4**, with lane 6 appearing only where lanes 0 and 1 happen to
be empty. It is deterministic, so it is the same dull pattern every single time she plays that song.

I checked the two things that could have been worse and they are fine: no note is ever left inside
an active hold (`lastKept = Max(T, TailT - minGap)` guarantees the next kept note is at or after the
tail), and no chords survive. The defect is purely lane distribution — but that is the thing a
six-year-old feels first.

**Fix (concrete).** Break ties away from the last lane used instead of towards lane 0. Keep it
deterministic (the doc-comment promises "same chart in, same out"):

```csharp
int lastLane = -1;
foreach (IGrouping<double, ChartNote> at in threeLane.Notes.GroupBy(n => n.T).OrderBy(g => g.Key))
{
    if (at.Key - lastKept < minGapMs) continue;
    // prefer a hold (they're the fun part), else the lane furthest from the last one played
    ChartNote pick = at.OrderByDescending(n => n.IsLong)
                       .ThenByDescending(n => lastLane < 0 ? n.Col : Math.Abs(n.Col - lastLane))
                       .ThenBy(n => n.Col).First();
    notes.Add(Copy(pick, pick.Col));
    lastLane = pick.Col;
    lastKept = pick.IsLong ? Math.Max(pick.T, pick.TailT - minGapMs) : pick.T;
}
```

Add a Core unit test alongside the existing 92: thin a chord-heavy fixture at every level 1-4 and
assert all three lanes are used and no lane holds more than ~60 % of the notes.

**Impact:** med. **Risk:** low (Core, pure function, covered by tests).
**Player value:** the easy chart moves across all three keys instead of mashing one, so it feels
like playing the song rather than tapping a button.

---

## D5 — The duo frame loop allocates and re-scans the whole chart, at 1000 fps  (MED)

`DuoSession.cs:158, 293-296, 331` vs `GameSession.cs:355-356, 390-392`

Three things run every frame in the mode with the tightest frame budget in the game
(`Engine.MaxFps = 1000` while Playing, `Main.cs:38`), and solo already solved all three:

1. `DuoSession.cs:158` — `foreach (Side s in new[] { _left, _right })` allocates a fresh
   two-element array on **every `Update`**, i.e. ~1000 arrays/second, straight into the judgement
   path.
2. `DuoSession.cs:293` — the note draw loop starts at index `0` for **both** sides every frame and
   skips `Done` notes with `continue`. Three minutes into a 2000-note song that is ~4000 dead
   iterations per frame. `GameSession.cs:355` has exactly the fix already written:
   `while (_drawStart < all.Count && all[_drawStart].State == NoteState.Done) _drawStart++;`
3. `DuoSession.cs:331` — `s.Bursts.RemoveAll(b => t - b.t0 > UiTokens.Quick)` captures `t`, so it
   allocates a closure per side per frame. `GameSession.cs:390-392` already replaced this with a
   front-prefix `while` + `RemoveRange` and left a comment explaining why.

There is also a smaller one: the `break` that stops the note loop early is inside the *short-note*
branch only (`DuoSession.cs:322`), so a run of long notes scans to the end of the chart.

**Fix (concrete).** Add `private readonly Side[] _sides;` set in the ctor and iterate that; add
`public int DrawStart;` to `Side` and advance it exactly as `GameSession` does; copy the burst
prefix-trim verbatim; hoist the `headY < -30` break out of the `else` so it applies to long notes
too (guarding it with `pn.State != NoteState.Holding`, as `GameSession.cs:366-370` does).

**Impact:** med. **Risk:** low (mechanical, mirrors code already proven in solo).
**Player value:** the 2-player screen stays as smooth and as accurately timed as single-player,
right to the end of a long song.

---

## D6 — Autoplay demos accept real key presses  (MED)

`Main.cs:2348-2359` vs `Main.cs:2362-2363`

The solo path guards it:

```csharp
if (col < 0 || _session is null || _session.Autoplay) return;   // Main.cs:2363
```

The duo path does not — `Main.cs:2348-2359` routes every keypress into `_duo.Press/Release`
regardless of `_duo.Autoplay`. During an autoplay demo (which is exactly how `--shots-duo` drives
the screenshot at `Main.cs:508`, and exactly what you'd leave running on the telly), any key a
child leans on is judged. `JudgeEngine.Press` will consume the next upcoming note in that column at
the wrong instant and score it BAD, breaking the combo mid-demo. `DuoSession` even documents
autoplay as "never recorded to anyone's stats" (`DuoSession.cs:191`) — but it is not read-only.

**Fix (concrete).** First line of the duo branch: `if (_duo.Autoplay) return;`. `Autoplay` is
already a public `init` property (`DuoSession.cs:192`), so nothing else changes.

**Impact:** med. **Risk:** none.
**Player value:** nobody can spoil the demo (or the screenshots) by resting a hand on the keyboard.

---

## D7 — No fit-to-window layout: below ~1030 px wide the fields run off both edges  (MED)

`DuoSession.cs:19, 91, 259-265`

```csharp
float totalW = _left.FieldW + _right.FieldW + SpineW;   // SpineW = 240 (const)
float leftX  = MathF.Round((_w - totalW) / 2f);         // goes NEGATIVE, never clamped
```

With `LaneWidth` at its maximum 80 (`Settings.cs:107` default 68, clamped 48-80 at
`DuoSession.cs:91`), a 7-key player 1 gives `560 + 222 + 240 = 1022 px`. Nothing rescales. At
1024×768 it is 1 px from clipping; in a windowed 800×600 or 960×540 session `leftX = -111`, so
player 1's leftmost lanes are off-screen, player 2's rightmost lane is off-screen, and the spine
text (drawn with a fixed 240 px column at `DuoSession.cs:456-470`) overlaps both fields. Nothing
in the code detects or reports this — the notes are simply not there to hit.

The tall/ultrawide cases are less bad but still loose: the spine text block runs from
`_h*0.5-124` to `_h*0.5+198` (`DuoSession.cs:444-470`) and collides with the `_h-40` progress
readout below ~480 px tall; on 21:9 the whole race is a 940 px island with ~1250 px of dead black
each side.

**Fix (concrete).** One scale factor at the top of `Draw`, applied to lane width and spine:

```csharp
float rawW  = _left.FieldW + _right.FieldW + SpineW;
float fit   = MathF.Min(1f, (_w - 48f) / rawW);          // never upscale
float spine = SpineW * fit;
// pass (LaneW * fit) into DrawField and use `spine` for the gap and the spine column
```

Then move the spine's fixed offsets off `barY + barH + N` onto a running `y` clamped to
`_h - 60`, so the short-window case stacks instead of overlapping. Verify by running
`-- --shots-duo` after a `DisplayServer.WindowSetSize` to 960×540 and 3440×1440 in the tour.

**Impact:** med. **Risk:** low-med (touches layout maths only; the locked hit structure — 4 px
line, 6 px gap, 16 px console — scales with it or can be left at fixed px).
**Player value:** 2-player works on the telly and in a small window, not only at 1280×720.

---

## D8 — No "3 · 2 · 1" before the first note  (MED)

`Main.cs:2005-2010, 2032-2037, 2140-2146`

Every start path is `BeginSession(...) → _state = Playing → clock.Start()` and the song is running.
The only cushion is a 200 ms veil fade (`Main.cs:3126-3130`). Solo can get away with it — one
person pressed Enter and their hands are already on the keys. In duo, one player pressed Enter and
the *other* is still finding numpad 4/5/6, so the first bar of every race is thrown away, and the
temptation is to Esc-restart, which is a second thing to explain to a six-year-old.

The machinery already exists and is already wired into `_Process`: `PauseState.Countdown` +
`_countdownLeft` counts down and calls `_clock.Resume()` at zero (`Main.cs:1172-1181`), and
`DrawPauseOverlay` already renders the big number (`Main.cs:3165-3172`).

**Fix (concrete).** In `BeginSession`, when `DuoMode`, arm it — and have the caller pause the clock
straight after starting it:

```csharp
// after clock.Start() / _clock.Start() in StartTestSession, StartLibrarySession, FinishOjnLoad
if (_duo is not null && !_autoplay)
{
    _clock.Pause();
    _keysoundBank?.SetPaused(true);
    _pause = PauseState.Countdown;
    _countdownLeft = 3.0;
}
```

Then in `DrawPauseOverlay`'s countdown branch, when `_duo is not null`, replace `"resuming"` with
`"TOM: S D F SPACE J K L   ·   MIA: NUMPAD 4 5 6"` so the countdown doubles as the "hands on keys"
prompt. Skip it under `_autoplay` so the shots tour timing is unaffected.

While there: the pause overlay's hint rows (`Main.cs:3183-3185`) are solo-only — they advertise
`−=` for speed but say nothing about numpad `−/+` being player 2's speed, or F3/F4. Add a duo row.

**Impact:** med. **Risk:** low (reuses an existing, exercised state).
**Player value:** both players get a 3-2-1, so nobody starts the song half-ready.

---

## D9 — Duo races are never recorded anywhere: no family scoreboard  (MED)

`Main.cs:2434-2436` · `Main.cs:351-352`

```csharp
private void SaveRunArtifacts()
{
    if (_session is null || _session.Autoplay || _runSaved) { ... return; }
```

In duo `_session` is **always** null (`BeginSession`, `Main.cs:280`), so `SaveRunArtifacts` returns
on its first line, every time. No replay, no history line, nothing. `HistoryPath` already resolves
to `user://history_duo.jsonl` for the duo profile (`Main.cs:351-352`) — the slot exists and is never
written. When the results screen is dismissed, the race is gone.

Answering the question directly: **yes, a scoreboard should exist**, and it is the single feature
that turns this from a toy into something a family comes back to. Who has won the most. Whether
Mia's accuracy is climbing week to week. Which song is "ours".

**Fix (concrete).**

1. Add `DuoRunSummary` to Core next to `RunSummary` (`Core/PlayLog.cs`): `Title`, `Difficulty`,
   `PlayedAtIso`, `P1Name/P2Name`, `P1Accuracy/P2Accuracy`, `P1MaxCombo/P2MaxCombo`,
   `P1Score/P2Score`, `P2Level`, `P1SevenKey`, `Winner`.
2. Add `SaveDuoRun()` called from `FinishSession()` when `_duo is not null && !_duo.Autoplay`,
   appending one JSONL line via the existing `PlayHistory.Append(HistoryPath, ...)` plumbing, and
   guarded by `_runSaved` exactly as the solo path is.
3. On `DrawDuoResults`, under the two cards, read the last N lines and draw a compact tally:
   `TOM 7 — 4 MIA · last 5: T M T T M` plus `MIA best on this song: 94.2 % (level 3)`. Keep it to
   one line of type; it is the reason to press R.
4. On the profile card for "2 PLAYER" (`Main.cs:116-131`), show `12 races · TOM 7 – 5 MIA`.

**Impact:** med (high on repeat play). **Risk:** low — new file, new code path, nothing existing
changes; solo history/replays are untouched.
**Player value:** every race is remembered, so the family can see who's winning overall and whether
Mia is getting better.

---

## D10 — `--autotest-duo` only tests whatever settings were last saved to disk  (MED)

`Main.cs:444-447, 468-479`

```csharp
Settings.ActiveProfile = "duo";
_settings = Settings.Load();
var duo = new DuoSession(chart, _settings, "TOM", "MIA", _settings.DuoPlayer2Level,
    _settings.DuoPlayer1SevenKey);
```

The self-test's coverage is a function of `user://o2tom_settings_duo.json`. If Tom last left
`DuoPlayer2Level = 5`, `Thin()` is never called and the whole thinning path is untested. If he last
left `DuoPlayer1SevenKey = false`, the 7-key routing — the thing the test's own doc-comment says it
exists to guard (`Main.cs:434-437`) — is never exercised. The gate can go green having tested one
of ten configurations, and which one depends on a file that isn't in the repo.

It also only asserts "everything COOL". It never asserts anything about the *chart* it produced, so
D4 (lane bias) and an accidentally empty thinned chart would both sail through. Note that an empty
side is not a crash — `JudgeEngine.Finished` is true immediately and `_finishedAt` is set on the
first `Update` (`DuoSession.cs:163-164`), which means **a side with no notes silently ends the song
1.5 s in**. Worth an explicit assertion.

**Fix (concrete).** Make the test enumerate the matrix and check the charts:

```csharp
int failures = 0;
foreach (bool seven in new[] { false, true })
for (int level = 1; level <= 5; level++)
{
    var duo = new DuoSession(chart, _settings, "TOM", "MIA", level, seven);
    // ... existing all-COOL drive + assertions ...
    var p2 = duo.NotesOf(1);
    if (p2.Count == 0) { GD.PrintErr($"FAIL seven={seven} level={level}: player 2 chart is empty"); failures++; }
    double gap = DuoSession.GapForLevel(level);
    for (int i = 1; i < p2.Count; i++)
        if (gap > 0 && p2[i].T - p2[i-1].T < gap - 1) { /* FAIL: thinning gap violated */ }
    if (p2.Select(n => n.Col).Distinct().Count() < 3) { /* FAIL: lane bias (see D4) */ }
}
```

Print one line per configuration so the failing combination is obvious, and return non-zero if any
fails. Keep the run headless and under a second — the chart is already in memory.

**Impact:** med. **Risk:** none (test-only).
**Player value:** 2-player keeps working whatever settings the family last left behind.

---

## Also noted (below the bar for a numbered finding)

- `Main.cs:2579-2584` — Esc from duo results clears `_session` but not `_duo`, so the finished
  session (two charts, two beat arrays, two engines) is retained until the next duo run. Not
  reachable as a live bug (`State.Results` is only entered via `FinishSession`, which is only
  reachable via `BeginSession`), but add `_duo = null;` on the same line for symmetry with
  `AbortToMenu` (`Main.cs:2409`).
- The duo field shows the song's **progress %** but never its **title** — solo shows a meta line.
  The freed spine space from D3 is the natural home.
- Accuracy is printed twice per side: in the spine (`DuoSession.cs:448-451`) and again under each
  name plate (`DuoSession.cs:389-393`). Harmless, but the name-plate copy could become the
  per-side MISS count, which is currently only visible as a fading word.
- `Main.cs:22-26` — number-row 4/5/6 is accepted for player 2 **only** when player 1 is on 3 keys.
  Since `DuoPlayer1SevenKey` defaults to `true` (`Settings.cs:111`), 2-player is unplayable on a
  laptop with no numpad until someone finds F4. There is no actual key collision between
  `4 5 6` and `S D F SPACE J K L`; consider allowing the row keys in both modes, or at minimum
  say so in the on-field hint (`DuoSession.cs:378-379`).
- `DuoSession.cs:237-245` — `Art()` re-runs `File.Exists` every frame when a file is missing.
  Both `assets/mia/star.png` and `unicorn.png` exist today so this never fires; cache the miss
  (a `bool _triedStar`) if those assets ever become optional.
