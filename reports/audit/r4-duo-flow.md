# r4 — duo-flow audit (2-player end-to-end)

Reviewed: `client/src/Game/DuoSession.cs`, the duo paths in `client/src/Game/Main.cs`
(BeginSession / BuildDuoCharts / OpenDuoLevels / DuoLevelInput / DrawDuoLevels / PlayingInput /
DrawDuoResults / SaveDuoRun), `client/src/Core/DuoChart.cs`, `client/src/Core/PlayLog.cs`,
`client/src/Core/Ojn/ChartRemixer.cs`, `client/src/Game/Settings.cs`, and the pixels in
`reports/shots/duo_play.png` + `reports/shots/duo_results.png`.

Nothing below asks for a change to O2Jam judgement semantics, the hardcoded base UI, the full
combo count, classic note colours, the life gauge, FPS targets, the exact 3–7 key layouts, the
numpad-only player 2, the height-scaled scroll rate, the hit structure, or the denylist.

Headline: the **new per-player level+keys screen shipped, but four downstream screens still speak
the OLD duo vocabulary** ("player 1 is 7 or 3 keys, player 2 is 3 keys at handicap 1–5"). The
in-song key legend, the countdown card, the results header, the pause card, the spine hint row,
two in-song hotkeys and the saved history all still describe that dead model. Two people sitting
down cold are told the wrong keys and shown a scoreline that does not describe the race they
just played.

---

## 1. The key legend under each field is wrong at 4, 5 and 6 keys — HIGH

`DuoSession.cs:453`

```csharp
string hint = s.Pink ? "NUMPAD  4 5 6"
    : s.Lanes == JudgeEngine.Columns ? "S  D  F  SPACE  J  K  L" : "S   D   F";
```

Three hardcoded strings for five supported widths. Player 1 at 5 keys is told **"S D F"** when
the real layout is `S D Space J K`; at 4 keys and 6 keys, likewise wrong. Player 2 is always told
**"NUMPAD 4 5 6"** even when `DuoPlayer2Keys` is 5 or 7 (`DuoRightKeysFor` hands her
`4 5 6 + . 0 1 2`-style pool entries).

`Main.cs:4435` — the 3-2-1 countdown card, i.e. the one moment in the whole mode designed to tell
two cold players which keys are theirs — has the same defect:

```csharp
? $"TOM: {KeyList(ColumnKeys)}  ·  MIA: NUMPAD {KeyList(DuoRightKeysNumpad)}"
```

`ColumnKeys` is correct for player 1, but `DuoRightKeysNumpad` is the frozen 3-key array. The
level screen at `Main.cs:675` already derives both correctly — the play screens just don't use it.

**Fix.** Compute both legend strings once in `BeginSession` from the same helpers the level
screen uses (`KeyList(LayoutFor(_settings.Keys))` and `"NUMPAD " + KeyList(DuoRightKeysFor(
_settings.DuoPlayer2Keys))`), pass them into `DuoSession` as two constructor strings, store them
on `Side` as `KeyHint`, and draw `s.KeyHint` at `DuoSession.cs:455`. Use the same two strings for
the countdown card instead of `ColumnKeys`/`DuoRightKeysNumpad`.

## 2. F3 and F4 are dead controls that claim a restart will apply them — HIGH

`Main.cs:3354` and `Main.cs:3361`

F3 cycles `_settings.DuoPlayer2Level` (1–5) and flashes `"PLAYER 2 LEVEL n — R restarts"`.
F4 flips `_settings.DuoPlayer1SevenKey` and flashes `"PLAYER 1 7 KEYS — R restarts"`.

`BuildDuoCharts` (`Main.cs:534`) reads **neither**. It reads `DuoChartLevel1`, `DuoChartLevel2`,
`_settings.Keys` and `DuoPlayer2Keys`. Grep confirms `DuoPlayer2Level` and `DuoPlayer1SevenKey`
are now written by these two hotkeys and read only by display/history code
(`Main.cs:843`, `Main.cs:3660`, `Main.cs:3740`). So pressing F3 or F4 and then restarting changes
nothing on screen — the classic "the game is ignoring me" bug, in the mode where a grown-up is
mid-race trying to make it fairer for a child.

Both are advertised in two more places: the live spine (`DuoSession.cs:570`, visible in
`duo_play.png` as `F4 keys · F3 level 2`) and the pause card (`Main.cs:4463`).

**Fix.** Delete the two `case Key.F3/F4 when _duo is not null` blocks, the `("F3","P2 level")`
and `("F4","P1 keys")` entries in the pause `CentredKeyRow`, and the `F4 keys · F3 level` spine
row. Replace the spine row with the two live values that ARE real:
`$"LEVEL {p1Level} · {p2Level}"`, passed into `DuoSession` alongside the key hints from item 1.
Then delete `DuoPlayer2Level` and `DuoPlayer1SevenKey` from `Settings.cs` once items 3 and 4
stop reading them. (`DuoSession.GapForLevel` becomes self-test-only; keep or inline it there.)

## 3. The results header states widths that were not played, and never states the levels — HIGH

`Main.cs:3660`

```csharp
$"{_currentSlot?.SongTitle} · {(_settings.DuoPlayer1SevenKey ? 7 : 3)}K "
+ $"{_duo.NotesOf(0).Count} notes  vs  3K {_duo.NotesOf(1).Count} notes"
```

Player 1's width comes from the dead flag; player 2's is the literal `3K`. A 5-key vs 6-key race
is reported as "7K … vs 3K …". In `duo_results.png` it happens to read correctly only because
that shot ran 7 vs 3.

Worse, this line is the ONLY place the handicap is explained, and it never mentions the thing the
new screen exists to set: **the two chart levels**. "MIA WINS by 4.2% accuracy" with no statement
that Tom played level 40 and Mia level 3 is the single most misleading string in the mode.

**Fix.** Track the widths and levels actually used for the live race — store the four values on
`Main` when `BuildDuoCharts` runs (`_raceP1Keys/_raceP2Keys/_raceP1Level/_raceP2Level`) and print
`$"{title} · TOM {k1}K Lv{l1} ({n1} notes)  vs  MIA {k2}K Lv{l2} ({n2} notes)"`. Where the two
levels differ, add a second muted line under the winner: `"different difficulties — accuracy, not
notes, decides"`.

## 4. The saved race is not the race that was played — HIGH

`Main.cs:843` + `PlayLog.cs:77` + `PlayLog.cs:103`

Two separate honesty defects in one save path:

**(a) Stale fields.** `SaveDuoRun` writes `DuoRunSummary.Build(..., _settings.DuoPlayer2Level,
_settings.DuoPlayer1SevenKey)`. Both are the dead pre-screen values (defaults 2 and true). So the
history file records "p2Level: 2, p1SevenKey: true" for every race regardless of what the two
players chose, and the results screen prints that fiction back at them:
`"MIA best on this song: 91.4% (level 2)"` (`Main.cs:3740`) when she actually played level 8.
The head-to-head tally `TOM 2 — 0 MIA` therefore has **no record of the handicap** — a 60-vs-1
rout and a level-pegged race are stored identically and counted identically.

**(b) The draw epsilon does not match.** The results screen calls it a draw when
`Math.Abs(la - ra) < 0.005` (`Main.cs:3646`); `DuoRunSummary.Build` awards the win on strict
inequality (`a1 > a2 ? p1Name : a2 > a1 ? p2Name : ""`, `PlayLog.cs:103`). A race 0.3 points apart
prints **"IT'S A DRAW!"** in 64px and simultaneously increments one player's win column in the
record line two inches below it.

**Fix.** (a) Replace `p2Level`/`p1SevenKey` in `DuoRunSummary` with `p1Level`, `p2Level`,
`p1Keys`, `p2Keys` (schema 2; old lines deserialize with zeros — treat 0 as "unknown" and print
`"—"`), pass the four real values from `SaveDuoRun`, and show the record as
`"TOM 2 — 0 MIA (3 at matched levels)"` counting only races where `p1Level == p2Level`.
(b) Hoist the 0.005 epsilon into one `const double DrawEpsilon` in `DuoRunSummary` and use it in
both `Build` and `DrawDuoResults`.

## 5. On a song with no O2Jam level, both players' choices are silently ignored — HIGH

`Main.cs:539` + `Main.cs:551` + `Main.cs:636`

`BuildDuoCharts` gates every difficulty path on `songLevel > 0`:

```csharp
if (playable is not null && songLevel > 0) { ...remix... }
if (playable is null && l2 > 0 && songLevel > 0 && l2 < songLevel) { ...thin... }
```

`songLevel` is `_currentSlot.Level`, which is `chart.Meta.Difficulty.Rating` — **0** for BMS
imports and for library charts generated from audio unless the source declared a rating. When it
is 0, both branches are skipped and the two players receive the identical unmodified chart, with
no message. Meanwhile the level screen clamps the same value up to 1 (`Main.cs:636`) and prints
**"this song is written at level 1"** — a fabricated number — so every choice above 1 is labelled
"harder" while doing nothing at all.

This is the answer to "what happens when the remixer has no OJN data": nothing happens, and the
screen actively claims otherwise.

**Fix.** In `OpenDuoLevels`, detect `slot.Level <= 0 || (slot.Ojn is null && slot.BmsPath is null)`
and set a `_duoLevelsUnavailable` flag. When set: draw `"this song has no difficulty data —
both players get the same chart"` in place of the "written at level N" line, dim both difficulty
values, and skip the difficulty field in `DuoLevelInput` (leave the keys field live, since key
count still works). Do not clamp a missing level to 1.

## 6. "Level 1" is not a beginner chart when OJN data exists — HIGH

`Main.cs:551` + `ChartRemixer.cs:76`

For an OJN song (the whole main library) player 2's chart goes through `ChartRemixer.Remix` only.
Its thinning floor is:

```csharp
double keep = Math.Max(0.25, ratio);
...
if (acc >= 1.0 || note.IsLong)   // keep LNs — they define the chart's character
```

Level 1 against a level-60 source gives `ratio = 0.017` → `keep = 0.25`: **a quarter of a level-60
chart, plus 100% of its long notes, and no minimum gap between what survives**. Kept notes are
selected by a running accumulator over a time-sorted list, so surviving chords stay chords. That
is not a chart a six-year-old can play, and the level screen will cheerfully label it "easier".

The inversion is the tell: the *fallback* path — songs with no keysound data — applies
`DuoChart.Thin` with `Math.Clamp(180 + (songLevel - l2) * 45, 180, 800)` ms, i.e. up to a
comfortable 800 ms between notes. **The good-data path is harder than the no-data path.**

**Fix.** In `BuildDuoCharts`, apply the gap floor to a low-level side regardless of which path
produced it. After the remix + fold, for each side whose chosen level is well under the song's:
`chart = DuoChart.Thin(chart, Math.Clamp(180 + (songLevel - level) * 45, 0, 800))` when
`songLevel - level >= 4`, else leave it. Keep the change inside `BuildDuoCharts` — do not touch
`ChartRemixer`'s 0.25 floor, which solo custom levels depend on. Then show the resulting note
count live on the level screen (`right.Notes.Count`) so the gap is visible before Enter.

## 7. Player 1's level is sticky across songs, and Esc does not undo the screen — MED

`Main.cs:570` + `Main.cs:610`

```csharp
if (_settings.DuoChartLevel1 < 0) _settings.DuoChartLevel1 = songLevel;
```

`DuoChartLevel1` defaults to −1 meaning "play the song as written". The first time the screen
opens, that −1 is overwritten with a concrete number — and never re-seeded. Pick a level-5 song
once and every later song, including a level-45 one, opens pre-set to 5 and gets remixed down to
it. **"As written" becomes unreachable for the rest of the profile's life**, and the "as written"
caption only appears on the one song whose level happens to match.

Separately, `DuoLevelInput` mutates `_settings` in place as the arrows are pressed, so `Esc`
("back") keeps every change — including `_settings.KeyCount`, which is the profile-wide key count.

**Fix.** Store the slot the levels were seeded for (`_duoLevelSeededFor`); when
`OpenDuoLevels` gets a different `slot.ChartKey`, re-seed `DuoChartLevel1 = songLevel` and clamp
`DuoChartLevel2` to `Math.Min(DuoChartLevel2, songLevel)`. Snapshot
`(DuoChartLevel1, DuoChartLevel2, KeyCount, DuoPlayer2Keys)` on open and restore it on `Esc`.
Add a `"Backspace  as written"` legend entry that sets player 1's box back to `songLevel`.

## 8. The spine overflows into both playfields at small windows — MED

`DuoSession.cs:317-329` scales lanes and the spine by
`fit = Clamp((_w - 48) / rawW, 0.25, 1)`, but every string and the tug-of-war bar drawn in
`DrawSpine` (`:506-580`) uses fixed `UiTokens.Micro` (10px) / `UiTokens.Data` (13px) and the
scaled `w`.

At 7-vs-7 with the default lane width, `rawW ≈ 1192`, so `fit` falls below 0.6 at about 760px of
window width and the spine is ~130px wide. The rows drawn into it — `"7K 1830  ·  5K 940 notes"`
(~24 chars ≈ 144px at Plex Mono 10px) and `"SPEED  ×5.25  ·  ×2.50"` (~132px) — are drawn
`HorizontalAlignment.Center` into that width, which in Godot centres on the given width without
trimming: the text hangs out of **both** sides of the spine and prints grey characters over the
bottom of both players' lanes, exactly where notes are being read. The two `%` readouts
(`:532-535`) are Left/Right aligned into `barW = w - 20` and collide with each other at the same
sizes.

**Fix.** Give `DrawSpine` the `fit` factor and derive its sizes from it —
`int micro = Math.Max(8, (int)(UiTokens.Micro * fit))`, same for the Data rows and the 14px bar
height — and drop the two lowest-value rows (`SPEED` and the `−/=` legend) when
`fit < 0.7`. Also floor the spine itself: `float spineW = MathF.Max(150f, SpineW * fit);` and take
the difference out of the lane scale, so the centre column never gets narrower than its own text.

## 9. The pre-match screen can only be driven by player 1, and Mia's half is 10px grey — MED

`Main.cs:574` (`DuoLevelInput`), `Main.cs:2027` (mouse guard), `Main.cs:675` (her key legend)

The screen is a two-player screen that only one player can touch. `DuoLevelInput` accepts
`Tab / ↑↓ / ←→ / Enter / Esc` only — all on player 1's side of the keyboard. Player 2 sits with her
hands on the numpad she is about to play with and cannot change her own difficulty. Mouse clicks
are explicitly excluded (`&& !_duoLevelOpen` in the click handler at `Main.cs:2027`), so the boxes
that look like cards are not clickable, against the header/menu rule that anything that looks
clickable must be.

Legibility: `Settings.IsMia` is `ActiveProfile == "mia"`, so in the **"duo"** profile every kid
accommodation is off. `UiTokens.MicroFor` resolves to 10px and `MutedFor` to the documented 3.3:1
grey — including the `"numpad 4 5 6"` legend inside Mia's own box (`Main.cs:675`) and the key
legend under her field in play (`DuoSession.cs:455`). The duo *results* screen already knows
better and uses `UiTokens.MutedKid` for her card (`Main.cs:3698`); the other two screens don't.

**Fix.** In `DuoLevelInput`, map `Key.Kp8/Kp2` to the field move and `Key.Kp4/Kp6` to the value
change **with `_duoLevelSide` forced to 1** (her box) — she edits hers, arrows edit his, both work
at once, no collision because the numpad is hers by construction. Add `Kp Enter` to start (already
present). In `_UnhandledInput`, handle clicks while `_duoLevelOpen`: store the two box `Rect2`s
from `DrawDuoLevels` and set `_duoLevelSide`/`_duoLevelField` from the hit. For legibility, add
`UiTokens.MicroKid`/`MutedKid` for any string drawn inside a pink box or under a pink field —
a `bool kid` parameter on the two draw sites, not a profile check.

## 10. The duo results screen re-reads and re-parses the whole history file every frame — MED

`Main.cs:3723`

```csharp
List<DuoRunSummary> races = LoadDuoRaces();
```

is inside `DrawDuoResults`, which runs every frame — 240 FPS in menus. Each frame does a
`File.Exists` + `File.ReadLines` over `history_duo.jsonl` and a `JsonSerializer.Deserialize` per
line, then a `.Where().OrderByDescending().FirstOrDefault()` and a `TakeLast(5).Select()`. The
profile card already solved this with the `_duoRecord` cache (`Main.cs:818-828`); the results
screen just didn't. It grows linearly with every race the family plays, and it is disk I/O on the
frame path.

**Fix.** Cache the parsed list the same way `_duoRecord` does: a `List<DuoRunSummary>? _duoRaces`
field, populated on first access, invalidated in `SaveDuoRun` (next to the existing
`_duoRecord = null;`) and on profile switch. Precompute `p1w`, `p2w`, `last5` and the per-song
best into a small struct when the results screen is entered, not per frame.

---

## Things that are RIGHT (do not "fix" these)

- Accuracy, not score, decides the race, and the same yardstick is used live in the spine
  (`DuoSession.cs:509`), on the results screen (`Main.cs:3645`) and in the saved summary. Correct,
  and the only defensible call when the two charts differ in size.
- Rematch on `R` (`Main.cs:3620` → `Activate(_currentSlot)`) keeps both players' levels, key
  counts and both hi-speeds, and skips the level screen. Fast and correct.
- The 3-second countdown exists only in duo and only when not autoplaying (`Main.cs:3037`) —
  precisely the right asymmetry.
- Player 2 being numpad-only at every width is what makes 7-vs-7 collision-free by construction
  (`Main.cs:3381-3387`). Do not "unify" the layouts.
- Practice gauge for both sides in duo (`DuoSession.cs:163`) — nobody gets knocked out of a race.
- Player 1's accent is clamped out of magenta so pink always means Mia
  (`DuoSession.cs:280`, mirrored at `Main.cs:3638`).
- The fit-to-window shrink (`DuoSession.cs:317`) that stopped negative `leftX` putting lanes
  off-screen. Item 8 extends it; it does not replace it.

## Stale documentation spotted in passing (not counted as findings)

- `DuoSession.cs:8-10`: "Both sides receive the SAME folded 3-lane pattern — left is played with
  S/D/F, right with J/K/L." Player 2 is numpad-only and the two sides can be different widths and
  different levels.
- `PlayLog.cs:59`: "player 2 always on 3 thinned lanes."
- `DuoChart.Thin` (`DuoChart.cs:93-115`) is documented and hardwired for 3 lanes
  (`laneRank = new int[Lanes]`, `Math.Clamp(n.Col, 0, Lanes - 1)`) but `BuildDuoCharts` now calls
  it on 4–7 lane charts. It cannot crash, but lanes 2..N-1 share one rank slot, so the
  least-recently-used lane choice degenerates and biases picks toward the low lanes. Worth a
  `lanes` parameter when item 6 touches this call.
