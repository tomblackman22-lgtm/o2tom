# r4 — kid review: Mia's experience end to end

Reviewer: 'kid' agent, round 4. Date 2026-08-04.
Method: read the Mia code paths in `Main.cs` / `GameSession.cs` / `DuoSession.cs` / `Settings.cs` /
`DuoChart.cs`, then captured a fresh tour with
`Godot ... --path client -- --profile=mia --shots` and read the pixels.
Reference shots in `reports/shots/` were backed up and **restored byte-for-byte** afterwards; the
Mia captures live in the session scratchpad (`mia_shots/`). `--shots` sets `_tourActive`, so no
settings were written.

Build: green (0 warnings, 0 errors) before and after — this review changed no code.

Constraint honoured: nothing below touches Tom's profile behaviour. Every fix is either
Mia-only (`Settings.IsMia`) or a correction of a string/geometry that is wrong for *everyone* and
merely bites her hardest. Nothing here violates the LOCKED list (judgement semantics, hardcoded
base UI, pitch-black lanes, classic note colours, one-colour holds, gauge position, FPS) and
nothing undoes the RECENT WORK (the 3–7 layouts, the numpad-only player 2, height-scaled scroll,
the hit structure, the clickable header, the denylist, the full combo count).

---

## Summary of what actually breaks for a six-year-old

Her **3-key experience is in good shape**. It is consistent between solo and 2-player, her
playfield is legible, her results screen speaks English, and the denylist is doing its job in the
song list. The problems are concentrated in three places:

1. **The moment she grows past 3 keys** — the widths 4–7 that were just added are, for her,
   half-built: her hands get moved to a different part of the keyboard without warning, and
   nothing on screen tells her which keys she is now supposed to press.
2. **The two screens the game itself invites her into** — `F1 SETTINGS` (her own profile card says
   "F1 to change") and `CALIBRATE / F8` (a permanent button in her header). Both are unguarded;
   one silently undoes her kid-proofing, the other is a dead end that tells her a lie.
3. **The reward loop** — the star screen under-sells a good run and says nothing at all after a
   bad one, which is exactly where "shall I have another go?" is decided.

---

## 1. Growing past 3 keys silently moves her hands to the other side of the keyboard (solo ≠ duo)

**`client/src/Game/Main.cs:38-39`**

```csharp
private Key[] ActiveLayout =>
    Settings.IsMia && _settings.Keys == 3 ? DuoRightKeysNumpad : LayoutFor(_settings.Keys);
```

The numpad is bound to the literal `== 3`. So:

| width | Mia SOLO plays on | Mia in 2-PLAYER plays on |
|---|---|---|
| 3 | numpad `4 5 6` | numpad `4 5 6` |
| 4 | **`D F J K`** (letters, two hands) | numpad `4 5 6 1` |
| 5 | **`S D SPACE J K`** | numpad `4 5 6 1 2` |
| 6 | **`S D F J K L`** | numpad `4 5 6 1 2 3` |
| 7 | **`S D F SPACE J K L`** | numpad `4 5 6 1 2 3 0` |

Duo routing is `DuoRightKeysFor(_settings.DuoPlayer2Keys)` (`Main.cs:3382`) — numpad at every width,
by design and correctly. Solo is the one that defects. The answer to "is her numpad 3-key layout
consistent between solo and 2-player?" is **yes at 3, no at 4–7**, and the break is invisible: the
key count is nudged with ↑/↓ on the profile card (`Main.cs:142-150`), which flashes `MIA: 4 KEYS`
and says nothing about the hands moving from the numpad to the middle of the keyboard.

The second half of the defect is `DuoRightKeyPool` (`Main.cs:50-51`):
`{ Kp4, Kp5, Kp6, Kp1, Kp2, Kp3, Kp0 }`. Lane 3 — the *fourth lane from the left on screen* — is
`Kp1`, the **bottom-left** key. At 4 keys her on-screen lanes run left→right while her fingers run
left, middle, right, then jump back to bottom-left. A six-year-old cannot hold that.

**Fix (concrete)**
- `Main.cs:38-39`: drop the `== 3` special case — `Settings.IsMia ? DuoRightKeysFor(_settings.Keys) : LayoutFor(_settings.Keys)`. One place to learn, at every width, which is the stated intent of the existing comment on lines 36-37.
- `Main.cs:50-51`: reorder the pool so a width's lanes read left→right in physical space and each new key is adjacent to the last:
  `3 → Kp4 Kp5 Kp6`, `4 → Kp1 Kp4 Kp5 Kp6`, `5 → Kp1 Kp2 Kp4 Kp5 Kp6`, `6 → Kp1 Kp2 Kp3 Kp4 Kp5 Kp6`, `7 → Kp0 Kp1 Kp2 Kp3 Kp4 Kp5 Kp6`.
  Implement as an explicit `DuoRightKeysFor(int)` switch mirroring `LayoutFor`, not a `Take(n)` prefix. Still collision-free with player 1 at every width, so the RECENT WORK guarantee holds.
- While in there: `ProfileInput`'s flash (`Main.cs:148`) should name the keys, not just the count — `Flash($"MIA: {keys} KEYS — {KeyList(DuoRightKeysFor(keys))}")`.

**Impact** high · **Risk** low (Mia-only branch; Tom's `LayoutFor` untouched)

---

## 2. Her solo playfield never says which keys to press — the 2-player one does

**`client/src/Game/GameSession.cs:409-427`** (key console) vs **`client/src/Game/DuoSession.cs:450-456`**

In 2-player, under her console, `DuoSession` draws a hint line: the shot shows `NUMPAD  4 5 6`
beneath the pink field. In solo, `GameSession` draws the console panel and the key-down flashes and
**no label at all** — confirmed in `mia_shots/mia_game.png`.

So the mode where a grown-up is sitting next to her tells her the keys, and the mode she plays
alone does not. Combined with finding 1 this is the whole "growing to 4/5/6 keys" failure: her
hands move, and there is nothing on the field to move them back.

**Fix (concrete)** — in `GameSession.Draw`, immediately after the key console block
(`GameSession.cs:427`), draw the same one-line legend `DuoSession` already draws, gated to kid
profiles so Tom's field stays clean:

```csharp
if (Settings.IsMia && _keyHint.Length > 0)
    c.DrawString(UiTokens.Data_, new Vector2(_fieldLeft, panelY + panelH + 18), _keyHint,
        HorizontalAlignment.Center, (int)fieldW, UiTokens.MicroFor, UiTokens.MutedFor);
```

`_keyHint` is a `string` passed into the `GameSession` constructor from `Main.BeginSession`
(`Main.cs:524`) as `KeyList(ActiveLayout)` — computed by the same array `PlayingInput` indexes, so
it can never drift. This is the pattern `KeyList` was introduced for (`Main.cs:66-68`).

**Impact** high · **Risk** low

---

## 3. Three hardcoded "7K / 3K" key strings tell her to press keys she isn't using

Now that both players have a real 3–7 width, four separate strings still assume Tom=7 and Mia=3:

| where | current | wrong when |
|---|---|---|
| `Main.cs:4435` — the **3·2·1 countdown** reminder, duo | `TOM: {KeyList(ColumnKeys)} · MIA: NUMPAD {KeyList(DuoRightKeysNumpad)}` | either player is not 7 / 3 |
| `DuoSession.cs:453-454` — the legend under each console | `s.Pink ? "NUMPAD  4 5 6" : s.Lanes == 7 ? "S D F SPACE J K L" : "S   D   F"` | Mia ≠ 3, or Tom ∈ {4,5,6} (he silently gets `S D F`) |
| `Main.cs:3660` — the duo results subtitle | `{(_settings.DuoPlayer1SevenKey ? 7 : 3)}K … vs 3K …` | either player is not 7 / 3 |
| `Main.cs:336` — the **2 PLAYER card** on the picker | `KeyList(LayoutFor(_settings.Keys))` reads the *currently signed-in* profile | opened from Mia's profile it advertises "grown-up: J K L" |

The countdown one is the worst: it is the last thing on screen before the notes start, it is aimed
squarely at the learner, and at 5 keys it names three keys that do nothing.

`_settings.DuoPlayer1SevenKey` is **dead as routing** — `PlayingInput` uses
`LayoutFor(_settings.Keys)` (`Main.cs:3381`) and `BuildDuoCharts` uses `_settings.Keys`
(`Main.cs:547`). The flag now only feeds the two display strings above plus the saved race record
(`Main.cs:843`). The `F4` shortcut (`Main.cs:3361-3365`) therefore flashes
`PLAYER 1 7 KEYS — R restarts` while changing nothing at all, and `F4 keys` is still advertised on
the pause card (`Main.cs:4463`) and the duo spine (`DuoSession.cs:570-572`).

**Fix (concrete)**
- `Main.cs:4435` → `$"TOM: {KeyList(LayoutFor(_settings.Keys))}  ·  MIA: NUMPAD {KeyList(DuoRightKeysFor(_settings.DuoPlayer2Keys))}"`.
- `DuoSession`: add `public required string KeyHint` to `Side`, set it in `MakeSide` from a `Key[]` passed down by `Main.BeginSession` (`Main.cs:516`), draw it at `DuoSession.cs:455`. Same source array as input routing — this also gives finding 2 its string for free.
- `Main.cs:3660` → `{_settings.Keys}K … vs {Math.Clamp(_settings.DuoPlayer2Keys,3,7)}K …`.
- `Main.cs:336` → `KeysForProfile("duo")` for player 1 (the helper at `Main.cs:3958` reads another profile without switching) and duo's own `DuoPlayer2Keys` for player 2.
- Delete `DuoPlayer1SevenKey`, the `F4` case, the `("F4","P1 keys")` pause hint and the `F4 keys` spine text. Widths are now chosen on the pre-match level screen (`Main.cs:669-676`), which is the right place; keep `DuoRunSummary`'s field for back-compat but write `_settings.Keys == 7`.

**Impact** high · **Risk** low

---

## 4. `F1 SETTINGS` hands her back every switch the denylist blocks — and is written for an adult

**`client/src/Game/Main.cs:4075-4076` (rows) and `4121-4148` (`OptionAdjust`)**

The denylist (`Main.cs:2182-2184`) blocks `A B E G V` in the song list, for good reasons that are
documented right there: G swaps her practice gauge for one that can kill her, A makes the game play
itself, E loops a song forever, B changes the judgement model.

`OptionAdjust` then offers **exactly those four** to ←/→ with no profile guard:

```
row 1 Judge mode   → _settings.JudgeMode  (the blocked B)
row 2 Gauge mode   → _settings.GaugeMode  (the blocked G)
row 7 Endless mode → _endless             (the blocked E)
row 8 Autoplay     → _autoplay            (the blocked A)
```

Her own profile card advertises the way in — `"3 keys · F1 to change"` (`Main.cs:337`). Two presses
of ← on row 2 moves her from `practice` to `survival` and she can now fail a song, permanently, with
no message. The row set is also pure jargon for a six-year-old: *Judge mode: beat (original)*,
*Gauge mode: practice*, *Hi-speed 2.00×*, *Lane width 68 px (field 204 px)*, *Audio offset +0.0 ms*,
*Offset wizard*, plus the header line *"wizard offsets stay measured — the manual trim fine-tunes"*
(`Main.cs:4159`).

**Fix (concrete)** — one kid row set, which fixes the bypass and the jargon in the same edit. The
existing `CalibrationRow` guard (`Main.cs:4081`, `4085`, `4123`) is already the exact pattern:

```csharp
private static readonly string[] KidOptionRows =
    { "How many keys", "How fast the notes fall", "How wide the lanes are", "How loud" };
```
- `DrawOptions` / `OptionsInput` / `OptionValue` / `OptionAdjust` switch on `Settings.IsMia ? KidOptionRows : OptionRows` and map kid row 0→3→4→5 onto the existing cases (`KeyCount`, `HiSpeed`, `LaneWidth`, `MasterVolume`) — **no new settings, no behaviour change, four rows removed from her reach.**
- Kid values in plain English: keys → `"4 keys — numpad 1 4 5 6"` (reuse `KeyList`); speed → `"slow / medium / fast / very fast"` bucketed from `HiSpeed`; lanes → `"narrow / medium / wide"`; volume → the `▮▮▮▯▯` bar already used on the pause overlay (`Main.cs:4456`).
- Suppress the `"wizard offsets stay measured…"` subtitle for her.

**Impact** high · **Risk** low (additive branch; Tom's array, indices and handler are untouched)

---

## 5. Her `EASY` tab is not easy — the first song in the list is level 15

Confirmed in pixels (`mia_shots/mia_menu.png`). Her tabs correctly read `EASY NORMAL HARD`
(`Main.cs:2476`), but `EASY` only selects the **EX slot** of each song (`SlotFor`, `Main.cs:1929`),
and EX is an *absolute* per-song O2Jam level. Her list, sorted A→Z, opens with:

```
%10  → 15      -1        → 5     1812 → 3     3.4.4 → 5
%5   → 15      0x1311    → 9     1996 → 4     500K  → 8
%E-XT→ 19      100 Won…  → 4     …            86 Deg→ 11
```

So the very first row she lands on, on the tab labelled EASY, is a level 15 chart at 924 notes —
next to a level 1 chart nineteen rows further down. `SelectProfile` sets her tab to the easiest
*name* (`_diffFilter = 0`, `Main.cs:117`) but leaves the ordering at Tom's `title` ascending
(`_sortMode = 0`, `Main.cs:112`). The sort mode she needs already exists and she cannot reach it —
`O` (sort) is not on her footer.

**Fix (concrete)**
- `Main.cs:112`, inside `SelectProfile`, for non-Tom profiles:
  `_sortMode = Array.IndexOf(SortNames, "level"); _sortDesc = false;`
- `SortView`'s `Level()` (`Main.cs:1604`) uses `s.Slots.Max(d => d.Level)` — the *hardest* chart. Change it to the level of the slot the row will actually play, `SlotFor(s)?.Level ?? 0`, so the order matches the number printed in the row and the level she gets when she presses Enter.
- Her list then opens at level 1 and climbs. Two lines, no new UI, and it makes "EASY" true.

**Impact** high · **Risk** low (Tom's default `_sortMode`/`_sortDesc` unchanged)

---

## 6. The reward screen under-sells a good run and says nothing after a bad one

**`client/src/Game/Main.cs:4033-4069` (`DrawKidResults`)** — see `mia_shots/mia_results.png`.

Three problems, all on the screen where "another go?" is decided:

- **Only earned stars are drawn.** `for (int i = 0; i < stars; i++)` (`Main.cs:4042`). At 0 stars the middle of the screen is *empty*; at 2 stars she cannot see that a third existed. There is no visible goal, so there is nothing to come back for.
- **No count, no next target.** She gets the star art and nothing that says "2 stars!" or how close the next one was. `StarsFor` is 60/80/95% (`Main.cs:4008-4009`) and the accuracy is right there in `s` — the distance to the next star is a one-line computation.
- **The running total reads as a zero.** `"{_kidStarTotal} stars collected"` at `UiTokens.Body` in `MutedFor` (`Main.cs:4065`), directly under a 64px pink headline. In the captured shot it renders **"AMAZING!" … "0 stars collected"** — the two lines contradict each other on screen. (That capture was an autoplay demo, which is correctly excluded from history by `SaveRunArtifacts`, so the *number* is honest — but it demonstrates exactly how the layout reads when the total is small, which is her first several sessions.)

Below the total, roughly 40% of the screen is empty.

**Fix (concrete)** — in `DrawKidResults`:
- Always draw **three** star slots: `for (int i = 0; i < 3; i++)`, earned in `UiTokens.Pink`, unearned as the same texture at `A = 0.14f`. Keep the existing stagger for earned ones only.
- Under the stars: `$"{stars} of 3 stars"` at `UiTokens.Section` in `UiTokens.Text`.
- If `stars < 3`, one more line: `$"{Math.Ceiling((next - acc) * s.TotalJudged)} more good hits for the next star"` where `next` is the 0.60/0.80/0.95 threshold above `acc` — this is the "one more go" hook.
- Promote the total to `UiTokens.Section` in `UiTokens.Text` and lift it into the empty band, and make `"play again"` a drawn pink button rect (reusing `_settingsBtnRect`-style hit recording so a mouse click works, matching the clickable-header work) rather than a 15px footer hint.

**Impact** high · **Risk** low (draw-only; `ScoreState`, `StarsFor`, history and judgement untouched)

---

## 7. `CALIBRATE` / `F8` is a dead end on her profile — and it tells her it worked

`CALIBRATE` is a permanent header button on her menu (`Main.cs:2473`, visible in
`mia_shots/mia_menu.png`), clickable (`Main.cs:2038`) and bound to `F8` (`Main.cs:2213`), with no
profile guard on either path.

Audio calibration is deliberately **machine-wide and Tom-only**: `Settings.Save` refuses the shared
write unless `ActiveProfile == "tom"` (`Settings.cs:321-329`), and `Settings.Load` overwrites the
per-profile value from the shared file every launch (`Settings.cs:272-276`). The Options screen
already tells the truth about this — `"set by Tom"` (`Settings`-aware, `Main.cs:4085`).

The wizard does not. She taps 12+ times on her numpad, presses Enter, and gets
(`Main.cs:3543`):

> `OFFSET -3.2 ms APPLIED (+-8 ms) - ALL PLAYERS`

…which is false twice over: it is not applied to all players, and it is discarded from her own
profile on the next launch. Before that she needs **12 taps** to be allowed to press Enter
(`Main.cs:3530`), so the realistic outcome is that a six-year-old is stuck on a metronome screen
until someone tells her to press Escape.

**Fix (concrete)**
- `Main.cs:2473`: only draw `DrawCalibrateButton` when `Settings.ActiveProfile == "tom"`; set `_calibrateBtnRect = new Rect2()` otherwise so the click test at `Main.cs:2038` cannot hit a phantom rect.
- `Main.cs:2213`: `case Key.F8: if (Settings.ActiveProfile != "tom") { Flash("TOM SETS THIS UP"); return; } …`
- `Main.cs:3543`: make the flash conditional — `— ALL PLAYERS` only when the shared write actually happened. Expose the boolean `Settings.Save` already computes (`offsetChanged`, `Settings.cs:321`) as a return value rather than re-deriving it.

**Impact** medium · **Risk** low

---

## 8. One press of ← from her default tab lands on `CUSTOM 28`, which her footer says does not exist

Her footer promises three tabs (`Main.cs:2723-2726`):

> `↑↓ pick    ←→ easy/normal/hard    Enter play    Esc back`

but `←`/`→` cycle **four** (`Main.cs:2245-2246`, `(_diffFilter + 3) % 4` / `+ 1) % 4`), and the
fourth renders as `CUSTOM 28` (`Main.cs:2477-2479`) — visible in the captured menu. She starts on
`EASY` (index 0), so a single ← puts her there. On that tab every song is regenerated by
`ChartRemixer` to level 28 (`SlotFor`, `Main.cs:1913-1925`); the level is only adjustable with
`−`/`=` (`Main.cs:2236-2243`), which are not on her legend.

Two smaller things in the same block:
- The comment above the kid footer — *"exactly the four keys MenuInput still accepts on a kid profile"* (`Main.cs:2722`) — is stale. The denylist blocks five letters; everything else (`/`, `C`, `F`, `O`, `S`, `T`, `P`, `Tab`, `Ctrl+F`, `Shift+A-Z`, `F1`, `F2`, `F5`) still works for her, unadvertised. That is the correct denylist behaviour; the footer and the comment are what is wrong.
- `bool kid = Settings.ActiveProfile != "tom"` (`Main.cs:2562`, `2720`) gives the **duo** profile the same four-hint footer, but the denylist is `Settings.IsMia` only — so in 2-player every shortcut is live and none is shown.

**Fix (concrete)**
- Clamp the tab cycle for kid profiles: `int tabs = Settings.IsMia ? 3 : 4;` then `(_diffFilter + tabs - 1) % tabs` / `(_diffFilter + 1) % tabs`, and drop the CUSTOM tab from the drawn list (`Main.cs:2479`) when `Settings.IsMia`. `C` stays hers — the modal is explicit and Esc-able, and the round-3 note is right that removing it was the old allowlist mistake.
- Split the footer flag: keep `kid` (thumbnails, plain-English tab names) as `!= "tom"`, but choose the *footer* on `Settings.IsMia`. Give duo the full legend it can actually use.
- Fix the stale comment to name the five denied letters.

**Impact** medium · **Risk** low

---

## 9. Her combo number spills out of the field and over the life gauge at 3–4 keys

**`client/src/Game/GameSession.cs:675`**

```csharp
float sizePx = UiTokens.ComboSize * (float)prof.ComboScale;   // 120 × 1.3 = 156px, fixed
```

The size is independent of `Columns`, but the field is `LaneW * Columns` — 476px at 7 keys, **204px
at 3**. `ApplyMiaDefaults` sets her `ComboScale = 1.3` (`Settings.cs:290`), so her combo is drawn
~156px wide and centred on a 204px field: in `mia_shots/mia_game.png` the digits of `34` visibly
cross the right rail and sit on top of the pink life gauge and her unicorn.

This is a width regression that only shows at the *narrow* end — the widths she lives at — and it
hits the one number her HUD is built around (her left strip shows `STREAK`, not accuracy).

**Fix (concrete)** — clamp to the field, in `GameSession.cs:675` and the matching
`DuoSession.cs:436` (which hardcodes `84f` and will have the same problem the moment player 1
picks 3 or 4 keys):

```csharp
float sizePx = MathF.Min(UiTokens.ComboSize * (float)prof.ComboScale, fieldW * 0.62f);
```

Nothing about the combo *value* changes — the full count stays, per the owner ruling in
`docs/o2jam-behaviour.md §3.1`. Only the glyph size is bounded. At 7 keys `476 × 0.62 = 295 > 156`,
so **Tom's field is pixel-identical**; the clamp is inert for him at any `ComboScale ≤ 2.4`.

**Impact** medium · **Risk** low

---

## 10. `DuoChart.Thin` is hardcoded to 3 lanes, so her anti-repeat rotation dies above 3 keys

**`client/src/Core/DuoChart.cs:93-115`**

```csharp
var laneRank = new int[Lanes];                       // Lanes == 3, always
…
.ThenBy(n => laneRank[Math.Clamp(n.Col, 0, Lanes - 1)])
laneRank[Math.Clamp(pick.Col, 0, Lanes - 1)] = picked++;
```

`Thin` is now reached with charts of 3–7 lanes: `BuildDuoCharts` folds player 2's chart to
`DuoPlayer2Keys` first and *then* thins it (`Main.cs:548`, `552`). Every lane ≥ 2 shares
`laneRank[2]`, so the "least recently played lane" tie-break — added specifically to stop the easy
pattern degenerating into repeated taps on one key, per the comment on lines 83-92 — collapses, and
the `.ThenBy(n => n.Col)` fallback then always keeps the **lowest** column. At 5 keys her two
right-hand keys go nearly unused; the exact bug the comment says was fixed, reappearing at the new
widths.

(This path is the no-OJN-keysound fallback. Songs with keysound data go through `ChartRemixer`
instead, so it does not affect every song — but it affects every BMS/library song she races on.)

**Fix (concrete)** — size the rank array from the chart, not the constant:

```csharp
public static Chart Thin(Chart folded, double minGapMs = 350)
{
    int lanes = Math.Max(1, folded.Notes.Count == 0 ? Lanes : folded.Notes.Max(n => n.Col) + 1);
    var laneRank = new int[lanes];
    for (int i = 0; i < lanes; i++) laneRank[i] = -1;
    …  // replace every Math.Clamp(…, 0, Lanes - 1) with Math.Clamp(…, 0, lanes - 1)
}
```

Deterministic as before (same chart in, same out), and at 3 lanes it is **numerically identical** to
today — the existing `DuoChartTests` (`tests/DuoChartTests.cs:75-127`) all pass unchanged. Add one
test that thins a 5-lane fold and asserts every lane is used.

**Impact** medium · **Risk** low

---

## Things I checked that are FINE — do not "fix" these

- **The denylist itself** (`Main.cs:2182-2184`) is right: five letters, Mia-only, `Ctrl+F` exempt. Finding 4 is about `F1` going around it, not about the list.
- **3-key solo ↔ duo consistency** — identical (`Kp4 Kp5 Kp6` both ways). Only 4–7 diverge.
- **Her HUD's left strip** (`GameSession.cs:498-518`) — COOL/GOOD/STREAK, no MISS, no accuracy, no LIFE%. Exactly right, and display-only, so judgement semantics are untouched.
- **Practice gauge + the unicorn on the gauge** (`GameSession.cs:326-353`) — she cannot fail, and the gauge reads as a friend rather than a threat.
- **Her duo card gets the cheer and the stars** (`Main.cs:3680-3699`) — win or lose. Good call.
- **Shared library + shared calibration** (`Settings.cs:157-176`) and the Tom-only write guard — correct, and finding 7 is only that the *button* does not say so.
- **`MicroKid` / `MutedKid`** (`UiTokens.cs:37-39`, `147-151`) reach her footers, key hints and detail-pane labels through `UiKit.KeyCap` and `UiTokens.MicroLabel`. Verified legible in the capture. (43 sites in `Main.cs` still use the literal `UiTokens.Micro`/`UiTokens.Muted` — mostly Tom-only screens plus her in-song `HITS`/`STREAK` labels at `GameSession.cs:501`/`513`. Worth a sweep to `MicroFor`/`MutedFor` at some point, but nothing she needs to read is currently unreadable, so it did not make the ten.)
- **Cover thumbnails on her song rows** (`Main.cs:2590-2596`) — the single best thing on that screen for a pre-reader.
- **`P` (switch player)** works, though `Main.cs:2280` seeds `_profileSel` to Tom's card rather than the current profile. One-line nit, below the bar for this list: `_profileSel = Math.Max(0, Array.FindIndex(Profiles, p => p.id == Settings.ActiveProfile));`

---

## Suggested order

1, 2 and 3 are one sitting — they are the same bug ("the game does not tell her where her hands go")
and share `KeyList` as the fix. 5 is two lines and changes her first session more than anything
else here. 4 and 7 close the two doors the game opens for her. 6 is the one that decides whether she
asks for another go. 8, 9, 10 are polish behind those.
