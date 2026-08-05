# c-results — b-craft §2, §5, §3 implemented

Lane: `client/src/Game/Main.Results.cs` and `client/src/Game/Main.Duo.cs` only. Nothing was built
or run; the orchestrator compiles.

---

## §2 — Full combo now exists (solo results)

**Where the report was wrong about the code.** b-craft puts the derivation on
`RunSummary.FullCombo` in `client/src/Core/PlayLog.cs`, which is outside this lane. Implemented the
intent instead: the flag is derived from the live `ScoreState` in `ResultsDerived`, which is the
existing built-once-per-run cache on this screen.

- `ResultsDerived.FullCombo` (`Main.Results.cs`, in the nested class) — set in
  `BuildResultsDerived` as `s.TotalJudged > 0 && s.MaxCombo == s.TotalJudged`.
  Verified against `ScoreState.Apply` (`client/src/Core/ScoreState.cs:128-139`): `_tierCounts` is
  incremented with the **effective** tier and combo uses the same effective tier, so a
  pill-converted BAD counts as GOOD on both sides and the equality is exact. It is exact *because*
  we show the full combo count (`docs/o2jam-behaviour.md` §3.1, lines 159-164) — the comment on the
  field says so, so nobody "fixes" it into `TotalJudged - 1`.
- Drawn as a third element on the hero baseline, right of the grade, at `UiTokens.Data` in
  `UiTokens.Judge[0]`, at `Seq(4)`. `ResultsDerived.GradeW` was added so the x is measured, not
  guessed.

**Two guards the report did not have:**
1. **Autoplay is excluded** (`d.FullCombo && !_session.Autoplay`). A demo full-combos by
   construction; the screen two lines above already says "autoplay — not recorded in your stats",
   and a celebratory FULL COMBO on every demo would make the badge meaningless.
2. **A practice-rate run draws it in `Muted`, not `Judge[0]`.** The run genuinely dropped nothing,
   so suppressing it entirely would be a lie, but the house rule is that a run at
   `Rate != 1.0` is never celebrated as a record. Muted states the fact without wearing the
   clean-tier colour. The existing "played at 0.75× — practice, not a record" line is untouched.

**Not done (outside the lane):** the song-select half of §2 — `BestStats.FullCombo` in
`Main.Menu.cs` and the `b.FullCombo |= run.FullCombo` fold in `LoadBests` / `MergeBest`
(`Main.cs:1596`). See "For the orchestrator" below.

---

## §5 — NEW BEST moved, quantified, and always present

`ResultsDerived` gained `Verdict` (the string, built once) and `VerdictIsBest` (the colour choice).
`BuildResultsDerived` gained four arguments — `prevBest`, `newBest`, `autoplay`, `rate` — rather
than reading the instance fields, so the verdict stays a pure function of the run and the harness
can build one without a session. Both call sites in `DrawResults` pass `_prevBest`, `_newBest`,
`_session.Autoplay`, `_rate`.

The line is drawn once, under the hero at `heroY + 86`, at `Seq(5)` — last thing on the screen to
move. Four cases:

| condition | string | colour |
|---|---|---|
| autoplay | *(nothing)* | — |
| `Rate != 1.0` | `practice 0.75× — not measured against your best` | `Muted` |
| no history | `first recorded play of this chart` | `Muted` |
| new best | `NEW BEST · +1.8 pp · +3,240 score · -4 miss  ·  beat 79.4 % from 2026-07-30` | `ProfileSignal` |
| not a best | `-0.4 pp · -1,200 score · +2 miss against your best 79.4 % from 2026-07-30` | `Muted` |

Deviations from the report, deliberate:
- **Practice-rate runs get their own case rather than a delta.** b-craft says fire "on *every*
  recorded run"; but `_prevBest` is a full-rate record (`PlayHistory.PreviousBest` filters on
  `AtFullRate`, `PlayLog.cs:232-237`), so `-6.2 pp off your best` after a 0.75× drill is a false
  reading of an easier chart. The line says why there is no comparison instead.
- **`Seq(5)`, not `Seq(4)`.** `Seq(4)` is now FULL COMBO. Staging reads numbers → verdict on the
  run → verdict against history.
- The miss delta is omitted when it is zero rather than printing `0 miss`.

**Removed, folded into the above:** the top-right 13px `NEW BEST` at y=40, and the whole
`prev best …` / `first recorded play of this chart` block in the left column. `float wy` moved from
`heroY + 96` to `heroY + 116` to make room; every layout value below hangs off `wy`, so nothing
else moved, and the 20 px the removed prev-best line occupied cancels the shift for the lower half.
At the minimum `_h` of 720 the last left-column line lands at y≈608 against an action row at 696.

**Incidental fix:** the old prev-best line did `_prevBest.PlayedAt[..10]` unconditionally. A
truncated history line would throw inside `_Draw`. Now length-guarded.

---

## §3 — The duo result now has a reveal order

`DrawDuoResults` had no `Seq()` call at all; confirmed. Added the budget the report specifies,
alpha only, no movement, every colour wrapped in the existing `Fade(...)`:

| step | what |
|---|---|
| `Seq(0)` | both cards (`Raise` fill + accent rule), both names, and the song/terms context lines |
| `Seq(1)` | each side's score |
| `Seq(2)` | Tom's three data rows (+ their hairlines) / Mia's cheer word |
| `Seq(3)` | Mia's stars, cascading 160 ms apart |
| `Seq(4)` | Mia's `you hit N in a row!` |
| `Seq(5)` | the headline `MIA WINS` / `IT'S A DRAW!` and the `by X% accuracy` margin |
| `Seq(6)` | the running tally and the "best on this song" line |

Where the report was wrong: it says the duo stars keep "the existing per-star cascade". There is
no cascade on this screen — the duo stars were drawn at full size on frame one (the cascade is on
the *solo* kid screen, `DrawKidResults`). Implemented the intent: the same
`(now - _resultsShownAt - anchor - i*160) / UiTokens.Base` scale-in `DrawKidResults` uses, anchored
at `3 * 80` ms so it follows the cheer word.

The song/terms lines are at `Seq(0)`, not with the headline: they are context ("what we just
played"), and leaving the 64px headline band empty for ~400 ms while the cards fill in is the
moment the section is asking for. `UiTokens.MicroLabel` and `ActionRow` are drawn unfaded — neither
takes an alpha, and solo results does the same.

`Accent()` is time-driven (hue cycles on `Time.GetTicksMsec()`), so those colours must stay
per-frame; `Fade` composes with them correctly.

---

## Things I did not do

- **§2 song-select half** — needs `Main.Menu.cs` and `Main.cs`. Not my lane.
- **A full-combo marker on Mia's screens.** Neither §2 nor §3 asks for it, and her screens are
  built around stars, not no-miss clears. Her duo card shows `you hit N in a row!` already.
- **Caching the duo screen's per-frame strings.** `DrawDuoResults` allocates ~6 interpolated
  strings every frame at 240 fps (the headline margin, the terms line, both cards' rows). That is
  pre-existing, I added none of it, and fixing it properly means a `DuoResultsDerived` cache
  keyed on the session — a bigger change than this brief. Worth a separate pass.
- `double acc = d.Accuracy;` in `DrawResults` is an unused local and was one before this change;
  left alone.

---

## For the orchestrator

**Change needed in a file I do not own** (to complete §2's second half):

1. `client/src/Game/Main.Menu.cs`, `BestStats` (~:130) — add `public bool FullCombo;`.
2. `client/src/Game/Main.Menu.cs`, `LoadBests` (~:344) — fold it in per run:
   `b.FullCombo |= run.AtFullRate && run.TotalJudged > 0 && run.MaxCombo == run.TotalJudged;`
   (the `AtFullRate` term is mine, not b-craft's: a practice-rate FC is not a claim on the chart).
3. `client/src/Game/Main.cs`, `MergeBest` (:1596-1609) — the same `|=` so a run just finished
   folds in without re-parsing the history.
4. `client/src/Game/Main.Menu.cs`, the detail pane's `best` row (~:1453) — append `  ·  FC` in
   `UiTokens.Judge[0]` when set.

If instead you want the derivation to live on `RunSummary` (b-craft's original plan,
`client/src/Core/PlayLog.cs`), add
`[JsonIgnore] public bool FullCombo => TotalJudged > 0 && MaxCombo == TotalJudged;` and I will
happily have `ResultsDerived.FullCombo` read it — but nothing in my two files needs it, and the
`ScoreState` derivation is available a frame earlier than any `RunSummary`.

---

## Harness assertions to add (`Main.Harness.cs`)

`BuildResultsDerived` and `BuildVerdict` are `private static` members of the same `Main` partial
class, so `InputSelfTest`-style checks can call them directly. Setup for all of these: build a
`ScoreState` and drive it with `Apply(...)`, plus an empty `HitRecorder`.

**Full combo (§2)**
1. *No bad, no miss → full combo.* Apply 50 × `Cool`, 10 × `Good`. Assert
   `BuildResultsDerived(s, r, 1000, null, false, false, 1.0).FullCombo` is **true**, and that
   `s.MaxCombo == s.TotalJudged` (60) — this is what proves the FULL-COMBO derivation and the
   full-count combo ruling agree.
2. *One miss breaks it.* Same run with a single `Apply(JudgementTier.Miss)` anywhere. Assert
   `FullCombo` is **false**.
3. *One unpilled BAD breaks it.* Fresh `ScoreState` (no pills earned: fewer than
   `ScoreState.PillCoolStreak` = 15 consecutive cools before it), apply 5 × `Cool` then
   `Bad`. Assert `FullCombo` is **false**.
4. *A pill-converted BAD does NOT break it.* Apply 15 × `Cool` (earns a pill), then `Bad` — the
   returned tier is `Good` — then 5 × `Cool`. Assert `FullCombo` is **true**. This is the one that
   locks the `MaxCombo == TotalJudged` identity to `ScoreState`'s effective-tier behaviour; if
   anyone changes which counter the pill path increments, this fails.
5. *Nothing judged is not a full combo.* Empty `ScoreState`. Assert `FullCombo` is **false**
   (guards `TotalJudged > 0`).

**Verdict line (§5)** — all on a clean 60-judgement run, `rate` and `prevBest` varied:
6. *Autoplay records no verdict.* `autoplay: true` → `Verdict.Length == 0` and nothing else on the
   screen claims a comparison.
7. *Practice rate never claims or denies a record.* `rate: 0.75`, `newBest: false`, a non-null
   `prevBest` → `Verdict` contains `"practice"` and does **not** contain `"NEW BEST"` or
   `"off"`/`"against your best"`. This is the house rule; assert on the string.
8. *No history.* `prevBest: null`, `rate: 1.0` → `Verdict == "first recorded play of this chart"`.
9. *New best carries a signed margin.* `prevBest` with `Accuracy = 0.794`, `Score = 1000`,
   `Miss = 6`; run at 100 %, score 5000, 0 miss; `newBest: true`. Assert `VerdictIsBest` is
   **true** and `Verdict` starts with `"NEW BEST"` and contains `"+"` (accuracy delta) and
   `"-6 miss"`. The point of the assertion is that a *delta* is printed, not two absolutes.
10. *Not a best still gets a comparison.* Same `prevBest`, a worse run, `newBest: false`. Assert
    `VerdictIsBest` is **false** and `Verdict` contains `"against your best"` and a leading `-`.
11. *Short timestamp does not throw.* `prevBest.PlayedAt = "2026"` → `BuildVerdict` returns
    without an exception (the old code sliced `[..10]` unconditionally inside `_Draw`).

**Duo reveal (§3)** — presentation-only, so assert the sequencing function rather than pixels:
12. *`Seq` is monotonic and ordered.* With `_resultsShownAt = Time.GetTicksMsec()`, assert
    `Seq(0) >= Seq(1) >= … >= Seq(6)` on the same frame and `Seq(6) == 0` immediately after entry
    — i.e. the verdict genuinely is not on screen in frame one. This is the assertion that would
    have caught the original defect.
13. *Everything is fully revealed by the time the screen settles.* Set
    `_resultsShownAt = Time.GetTicksMsec() - 2000` and assert `Seq(6) == 1f` — the reveal is a
    reveal, not a permanent dimming.
14. If `--shots-duo` gains a second capture, take it ~120 ms after entering `State.Results` as well
    as at the current 3.0 s: the existing `duo_results` shot is taken long after the sequence has
    settled and would not notice if the staging regressed. `SaveShot` already flags duplicate
    frames, so a broken sequence shows up as `duo_results_early` being a DUPLICATE of
    `duo_results`.
