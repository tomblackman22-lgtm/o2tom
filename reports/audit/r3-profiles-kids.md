# r3 — Profiles + Mia's experience audit

Scope: profile system (`Main.cs` Profiles/SelectProfile/DrawProfile/ProfileInput/HistoryPath,
`Settings.cs` ActiveProfile/IsMia/shared state/ApplyMiaDefaults), plus every screen a 6-year-old
can reach from her card. Evidence: source read + `reports/shots/profile.png`, `profile_duo.png`,
`duo_play.png`, `duo_results.png`, `menu.png`, `results.png`.

Constraint honoured throughout: **Tom's profile stays a precision instrument.** Every fix below is
gated on `Settings.ActiveProfile` / `Settings.IsMia` and changes nothing when `ActiveProfile == "tom"`.
No judgement semantics are touched (locked decision 1). No lane/beam/accent base-UI rule is touched
(locked decision 2) — the profile-level accent swap already exists as precedent
(`UiTokens.cs:138-140`, "Profile-level, not theme-level").

The single most important structural observation: **`Settings.IsMia` is referenced in exactly four
places in the whole client** — `GameSession.cs:236, 319, 393` and `UiTokens.cs:140`. `Main.cs` — the
file that owns the menu, the settings screen, the theme studio, the custom-level dialog, the offset
wizard and the results screen — **never checks it once**. Mia gets a pink accent, a unicorn and star
bursts bolted onto Tom's instrument; every screen around the notes is unchanged.

---

## 1. HIGH — Duo winner is decided on raw score, so Mia can never win

**Where:** `client/src/Game/Main.cs:2606-2607` (`DrawDuoResults`), against
`client/src/Game/DuoSession.cs:433-435` and `DuoSession.cs:69-70`.

**Issue.** The results screen picks the winner with

```csharp
bool draw = a.Score == b.Score;
int winIdx = a.Score >= b.Score ? 0 : 1;
```

…while the live centre spine, 170 lines away in `DuoSession.DrawSpine`, does the opposite and says
so in a comment: *"the sides can be playing different charts (7-key vs 3-key), so the race is decided
on ACCURACY, not raw score — otherwise the bigger chart always 'wins'"* (`DuoSession.cs:433-435`).

Locked decision 7 says accuracy decides. Score does not: O2Jam score accrues per judged note, and
player 2's chart is a 3-lane fold *thinned* by `GapForLevel` (`DuoSession.cs:74-77, 86-89`). At the
default level 2 that is a 500 ms gap — Mia is judged on a fraction of Tom's notes, so her ceiling is a
fraction of his score. The race is decided before either player touches a key.

`Standings` (`DuoSession.cs:69-70`) only exposes `(name, ScoreState, pink)`, so the results screen
physically cannot see accuracy — that is the root cause.

**Pixel proof.** `reports/shots/duo_results.png`: headline **"TOM WINS · by 800 points"**, while the
two cards below read **ACCURACY 100.0%** and **ACCURACY 100.0%**. Both sides played perfectly; the
live spine in `duo_play.png` correctly showed **"LEVEL"**. Two screens in the same run disagree, and
the one that disagrees is the one she remembers.

**Fix.**
1. `DuoSession.cs:69-70` — widen the tuple: `public (string name, ScoreState score, bool pink, double accuracy)[] Standings => new[] { (_left.Name, _left.Score, _left.Pink, _left.Accuracy), (_right.Name, _right.Score, _right.Pink, _right.Accuracy) };`
2. `Main.cs:2606-2607` — decide on accuracy with the same dead-heat epsilon the spine uses
   (`DuoSession.cs:453`, `< 0.005`):
   `double la = sides[0].accuracy, ra = sides[1].accuracy; bool draw = Math.Abs(la - ra) < 0.005; int winIdx = la >= ra ? 0 : 1;`
3. `Main.cs:2614-2617` — restate the margin in the same unit: `$"by {Math.Abs(la - ra) * 100:F1}% accuracy"` instead of `"by N points"`.
4. Keep both raw scores on the cards (`Main.cs:2632`) — Tom still sees his real number, it just
   stops being the verdict.
5. Extend `DuoSelfTest` (`Main.cs:467-478`) with one assertion: two all-COOL sides on different-sized
   charts must report a draw. That is the regression that just shipped.

**Impact** high. **Risk** low — presentation only; no engine, no judgement, no persisted data.

---

## 2. HIGH — The 2-player card tells her the wrong keys

**Where:** `client/src/Game/Main.cs:131-132`; stale duplicate in `DuoSession.cs:8-10`.

**Issue.** The profile card blurb reads `"SDF vs JKL · same song"`. The actual routing
(`Main.cs:22-26, 2350-2356`) is: player 1 = `S D F SPACE J K L` (the full 7-key chart — `J K L` are
**Tom's** keys), player 2 = **numpad 4 / 5 / 6**. The number-row `4 5 6` only works in the non-default
3-key mode (`Main.cs:2353`). So the one screen Mia reads *before* the song tells her to press three
keys that belong to her dad, and pressing them scores against him.

`DuoSession`'s own class doc (`DuoSession.cs:9-10`, *"left is played with S/D/F, right with J/K/L"*)
carries the same stale claim — this is a rename that was completed in the input path and never
followed through to the two places a human reads.

**Pixel proof.** `reports/shots/profile_duo.png` — card 3 reads "SDF vs JKL · same song".
`reports/shots/duo_play.png` — the in-song hint under her field correctly reads "NUMPAD 4 5 6"
(`DuoSession.cs:378`). The game contradicts itself between the menu and the song.

**Fix.** `Main.cs:131` — make the blurb match the code and read as an instruction, not a spec:
`string blurb = duo ? "grown-up: S D F J K L  ·  you: NUMPAD 4 5 6" : ...`. Then update the
`DuoSession.cs:8-10` class doc to name the numpad. Better still, derive the blurb from the same arrays
the input path uses so it can never drift again: build it from `DuoRightKeysNumpad` /
`ColumnKeys` rather than a literal.

**Impact** high. **Risk** low — two strings.

---

## 3. HIGH — Mia can silently destroy Tom's machine-wide audio calibration

**Where:** `client/src/Game/Settings.cs:288-297` (`Save`), reachable from
`Main.cs:2850` row 5 / `Main.cs:2900`, and `Main.cs:2876-2880` → `Main.cs:2499-2513`.

**Issue.** The shared-state design is deliberate and good (`Settings.cs:143-146`: latency belongs to
the machine, one calibration for the family). But the write is ungated:

```csharp
bool offsetChanged = _sharedOffsetAtLoad is not double prev || Math.Abs(prev - AudioOffsetMs) > 0.0001;
```

**Any** profile that changes `AudioOffsetMs` by more than 0.1 µs pushes its value into
`user://o2tom_library.json` for **every** profile. There are two one-keypress paths from Mia's card:

* F1 → ↓×5 → "Audio offset" → hold ← or → : `Main.cs:2900` moves the shared calibration ±1 ms per
  press, ±200 ms of travel, saved on every press (`Main.cs:2905`).
* F1 → ↓×9 → Enter → mash any of `S D F SPACE J K L` twelve times → Enter: the wizard writes the
  median of a 6-year-old's random taps as the machine calibration
  (`Main.cs:2503-2506`). The confirmation toast even says so — *"OFFSET … APPLIED … — ALL PLAYERS"*
  (`Main.cs:2512`).

There is no undo, no backup, and nothing on screen tells Tom his σ=1.45 ms calibration was replaced.
He finds out mid-song, by feel.

Two aggravating factors in the same file:
* `SaveShared` (`Settings.cs:205-212`) uses a bare `File.WriteAllText`, while the per-profile `Save`
  20 lines below (`Settings.cs:304-311`) is carefully atomic (tmp + `File.Move`) with a comment
  explaining exactly why. A crash mid-write truncates the shared JSON and takes the **song folder
  list and the calibration for all three profiles** with it.
* `SaveShared` runs on *every* `Save()`, i.e. on every favourite toggle and every arrow press in
  Settings — so that non-atomic window is opened hundreds of times a session.

**Fix.**
1. Gate the shared calibration write to Tom in `Settings.cs:288-296`:
   `bool offsetChanged = ActiveProfile == "tom" && (_sharedOffsetAtLoad is not double prev || Math.Abs(prev - AudioOffsetMs) > 0.0001);`
   Other profiles keep *reading* the shared value (`Settings.cs:241-245`, unchanged) — the intent
   survives, the vandalism path closes.
2. Hide the two calibration rows from non-Tom profiles: build `OptionRows` (`Main.cs:2849-2850`) as a
   list and drop `"Audio offset"` and `"Offset wizard"` when `ActiveProfile != "tom"`. Calibration is
   a grown-up's tool, not a setting.
3. Make `SaveShared` atomic exactly like `Save`: write `SharedPath + ".tmp"`, then
   `File.Move(tmp, SharedPath, overwrite: true)`.

**Impact** high. **Risk** low — one boolean, one list filter, one tmp-file swap. Tom's own path is
byte-identical.

---

## 4. HIGH — Every menu shortcut is a bare unmodified letter, with no profile guard

**Where:** `client/src/Game/Main.cs:1331-1416` (`MenuInput`), `Main.cs:1229-1233` (F2),
legend at `Main.cs:1737-1747`.

**Issue.** The song list treats twenty single keypresses as commands, none behind a modifier and none
gated on profile. What a curious 6-year-old finds by pressing letters:

| Key | `Main.cs` | What happens to her |
|---|---|---|
| `G` | 1389-1393 | Cycles gauge `survival → classic → practice`. Her card's whole promise is "practice" (`Settings.cs:252`). One press and the gauge can kill her mid-song, with a "failed — classic gauge" epitaph (`Main.cs:2705`). |
| `A` | 1384 | Autoplay. The game plays itself perfectly and the run is not recorded (`Main.cs:2436`). She either thinks she is brilliant or thinks her keys broke. |
| `E` | 1381-1383 | Endless. The song restarts forever with a 2 s gap (`Main.cs:1195-1208`). The only exit is Esc→Esc mid-song. |
| `F5` | 1343 | Full rescan of a 718-song library — a long freeze with no progress indicator. |
| `F2` | 1229-1233 | Opens the Theme Studio, whose `Reset` row (`Main.cs:1876-1879`) wipes her whole theme on a single Enter, saved instantly, no confirm, no undo. |
| `C` | 1400-1405 | Modal numeric dialog "custom level 1–60" — a dead end for a non-reader; only Esc or a valid 1-60 exits (`Main.cs:1280-1301`). |
| `V` / `/` | 1334, 1333 | Favourites-only (her favourites list is empty → blank screen) / a text search box. |

Tom needs all of these. Mia needs none of them.

**Fix.** Add one guard at the top of `MenuInput`, after the `_customMode` / `_searchMode` blocks:

```csharp
// kid profiles get a five-key menu; Tom's shortcut surface is untouched
if (Settings.ActiveProfile != "tom" && key.Keycode is not (Key.Up or Key.Down or Key.Left
        or Key.Right or Key.Enter or Key.KpEnter or Key.Escape or Key.P or Key.F1))
    return;
```

and mirror it in `_UnhandledInput` for F2 (`Main.cs:1229`). Then render the second legend row
(`Main.cs:1742-1747`) only for Tom, replacing it for Mia with four items:
`↑↓ pick · ←→ easy/normal/hard · Enter play · Esc back`. Keep `P` so she can hand the keyboard back.

**Impact** high. **Risk** low — one early-return; `ActiveProfile == "tom"` takes the existing path unchanged.

---

## 5. HIGH — Switching profile carries stale global state, including "hardest difficulty"

**Where:** `client/src/Game/Main.cs:49-57` (`SelectProfile`).

**Issue.** `SelectProfile` reloads `_settings` and rebuilds the menu, but every *non-persisted* piece
of session state is a plain field on `Main` and survives the switch untouched:

* `_diffFilter` (`Main.cs:188`, initialised to **2 = HX**) — it is never reset and never persisted, so
  **Mia's profile always opens on HX, the hardest chart in every pack** (`SlotFor`, `Main.cs:1133-1140`),
  and if Tom was on HX it stays HX. This is the single biggest reason a first run feels impossible.
* `_autoplay` (`Main.cs:255`) — Tom uses it for tours and testing. If it is on when he hands over, her
  game plays itself and nothing is recorded.
* `_endless` (`Main.cs:198`) — her song never ends.
* `_searchQuery` / `_searchMode` / `_favoritesOnly` / `_genreFilter` / `_sortMode` — carried into a
  profile whose `Favorites` list is a *different* list (`Settings.cs:104`), so `V` + switch = "no songs
  match favourites" on a 718-song library.
* `_similarTo` (`Main.cs:194`) — holds a `SongEntry` reference, but `BuildMenu` clears and rebuilds
  `_songs` (`Main.cs:662`). After the switch it points at an orphaned object that is no longer in the
  list: the header still advertises "SIMILAR → <title>" (`Main.cs:1596`), the ordering is still applied
  (`Main.cs:938-962`), and pressing `S` on that song can no longer toggle it off because the
  reference-equality test at `Main.cs:1376` can never match again.
* `_duo` — `ResultsInput`'s Esc (`Main.cs:2579-2584`) nulls `_session` but **not** `_duo`, unlike
  `AbortToMenu` (`Main.cs:2408-2409`) which nulls both. A whole `DuoSession` (two charts, textures,
  sound schedule) survives into the next profile until the next `BeginSession` happens to clear it.

**Fix.** Give `SelectProfile` an explicit reset, between the `Settings.Load()` and the `BuildMenu()`:

```csharp
Settings.ActiveProfile = profile.ToLowerInvariant();
_settings = Settings.Load();
_session = null; _duo = null; _currentSlot = null; _prevBest = null;
_autoplay = false; _endless = false; _studioOpen = false; _customMode = false;
_searchMode = false; _searchQuery = ""; _favoritesOnly = false; _genreFilter = "";
_similarTo = null; _sortMode = 0; _menuIndex = 0;
_diffFilter = Settings.ActiveProfile == "tom" ? 2 : 0;   // Tom: HX. Kids start on EX.
```

Then add the same `_similarTo = null;` to `BuildMenu` (`Main.cs:662`) so `F5` cannot leave a dangling
reference either, and null `_duo` in `ResultsInput`'s Esc for symmetry with `AbortToMenu`.

**Impact** high. **Risk** low — one deterministic reset at a boundary the player already perceives as
"start again".

---

## 6. MED — In 2-player, both sides render pink, so she cannot tell which field is hers

**Where:** `Main.cs:2599-2604` (`DrawDuoResults.Accent`), `GameSession.cs:234-243`,
`DuoSession.cs:92` vs `DuoSession.cs:94-95`, `Settings.cs:251-261`.

**Issue.** Two independent collapses of the one visual cue a pre-reader uses — colour:

1. Player 1's accent is a full 8 s hue cycle, `Color.FromHsv(h, 0.62f, 1f)` with `h` sweeping 0→1
   (`Main.cs:2602-2603`, `GameSession.cs:241-242`). Roughly one sixth of every cycle sits in the
   magenta band — i.e. **Tom's side is literally Mia's pink for over a second in every eight**.
2. `ApplyMiaDefaults` is applied to the `"duo"` profile too (`Settings.cs:236`) and sets
   `GameTheme.ComboStyle` to Unicorn Sparkle (`Settings.cs:255-260`, style colour `FF7ACD` —
   `ComboStyles.cs:129`). `DuoSession` gives player 1 `settings.GameTheme.ComboStyle`
   (`DuoSession.cs:92`) and player 2 `UnicornStyle()` (`DuoSession.cs:94`) — **the same style**. Both
   combo counters are the identical pink comic numeral.

**Pixel proof.** `reports/shots/duo_play.png`: TOM's combo "6" and MIA's combo "2" are the same pink
comic numerals; both name labels are pink; both field rails are pink/violet. `duo_results.png`:
the headline "TOM WINS" is rendered **in pink** and both cards carry a pink top rule.

**Fix.** In duo only, keep player 1 out of Mia's hue band. In `DuoSession.Accent` and
`Main.cs:2599-2604`, map player 1's hue into the non-magenta half: `float h = 0.30f + 0.45f * (Time.GetTicksMsec() % 8000 / 8000f);`
(green → cyan → blue, never magenta). And in `DuoSession.cs:92`, pick player 1's combo style
explicitly rather than inheriting the duo profile's unicorn — e.g. `ComboStyles.All.FindIndex(s => s.Name.Contains("O2Jam"))`
with a `0` fallback. Solo Tom's full-spectrum cycle (`GameSession.cs:241`) is untouched — this is a
duo-only clamp.

**Impact** med. **Risk** low — colour selection only, no layout change.

---

## 7. MED — A perfect run gets no celebration; the results screen is an error report

**Where:** `client/src/Game/Main.cs:2677-2745` (`DrawResults`).

**Issue.** Everything on the screen is diagnostic: `"ACCURACY"` + a percentage to two decimals
(`Main.cs:2722-2724`), `"DENSITY · HIT ERROR ±120 MS"` (`Main.cs:2734`), `EARLY` / `LATE` counts,
`mean +0.0 ms  σ 0.0 ms`, and a per-column accuracy table. The only positive marker is the words
"NEW BEST" at 13px in the top-right corner (`Main.cs:2712-2714`). There is no sound, no animation
beyond an 80 ms-per-section alpha fade (`Main.cs:2665-2666`), and no reward that accumulates.

**Pixel proof.** `reports/shots/results.png` — a flawless 100.00% S+ run renders as a spreadsheet.
The largest celebratory element on the screen is the letter "S+" at 22px.

There is no "play again" pull. `R` retries the same song (`Main.cs:2585-2587`); nothing suggests what
to try next; duo runs are not recorded at all (`SaveRunArtifacts` returns immediately when
`_session is null`, which is always true in duo — `Main.cs:2436` + `Main.cs:280`), so 2-player play
leaves no trace whatsoever.

**Fix.** Branch `DrawResults` at the top on `Settings.IsMia` into a `DrawKidResults` that reuses the
same `ScoreState` and draws four things and nothing else:

1. A word instead of a number, in Display at 64px: `acc >= 0.95 ? "AMAZING!" : acc >= 0.80 ? "BRILLIANT!" : acc >= 0.6 ? "GREAT GOING!" : "GOOD TRY!"` — no score below 0.6 gets a negative word.
2. One to three `assets/mia/star.png` sprites, earned at 60/80/95% accuracy, scaling in on the
   `UiTokens.Base` curve — the same asset `GameSession.cs:393` already loads.
3. Her longest combo as *"you hit {MaxCombo} in a row!"* — one plain sentence, no jargon.
4. A running total across runs: read `PlayHistory.LoadAll(HistoryPath)` (already per-profile,
   `Main.cs:351-352`) and draw `"⭐ {totalStars} stars"`. That is the progress hook, and it costs no
   new file format.

Footer becomes two items: `Enter play again · Esc pick a song`. Tom's `DrawResults` is untouched.

**Impact** med (this is the "wants to play again" lever). **Risk** low — additive, gated on `IsMia`,
reads existing data.

---

## 8. MED — The in-song HUD is a lab instrument with a growing red MISS counter

**Where:** `client/src/Game/GameSession.cs:452-532` (`DrawHud`).

**Issue.** Mia's playfield surrounds her with: a `JUDGEMENT` table whose fourth row is **MISS** in red
(`Judge[3] = #E05A6B`) with a red share-bar that visibly grows as she struggles
(`GameSession.cs:456-472`); `ACCURACY` as a live percentage (`:473-484`); `PILLS`; a `TIMING` scale
with a `mean +0.0ms` readout (`:499-516`); `SPEED 2.0×`; and `JAM 0/{limit}` (`:524-532`). Eleven
labelled readouts, all in the 10-13px range, three of them measuring how badly she is doing.

Her defaults already put her on the practice gauge (`Settings.cs:252`) so she cannot fail — but the
HUD never says that, and the red column says the opposite.

**Fix.** In `DrawHud`, wrap the left strip in `if (!Settings.IsMia)` and draw a three-item strip for
her instead, using the same `Score` object:

* `COOL` count in `Judge[0]`, and `GOOD` in `Judge[1]` — **omit the BAD and MISS rows entirely**
  (the engine still counts them; locked decision 1 is untouched, this is display only).
* Her max combo as a big number.
* The unicorn already on the gauge (`GameSession.cs:319-320`) stays as the sole gauge readout —
  drop `LIFE %` / `JAM n/m` text.

Keep the score block on the right (`:534-540`) — a number going up is motivating. Everything is
inside the `Settings.IsMia` branch, so Tom's instrument is bit-identical.

**Impact** med. **Risk** low — draw-side only; no engine, no judgement, no score.

---

## 9. MED — Early-reader legibility: 10px muted grey and untranslated O2Jam jargon

**Where:** `UiTokens.cs:19, 25, 130-133`; used at `Main.cs:133-137` (profile card blurbs),
`Main.cs:1556-1566` (difficulty tabs), `Main.cs:1584-1599` (counts/mode line),
`Main.cs:1737-1747` (key legend), `DuoSession.cs:378-381` (in-song key hint).

**Issue — size and contrast.** `Micro = 10` px drawn in `Muted #5A6472` on `Void #0A0C0F` is a
contrast ratio of about **3.3:1** — below the 4.5:1 AA threshold for normal text, at a size well
under the 18.7px large-text exemption. That combination carries the three strings Mia most needs:
the card blurb that explains each profile (`Main.cs:133-134`), the whole menu key legend
(`Main.cs:1737-1747`), and her in-song key hint (`DuoSession.cs:381`).

**Issue — vocabulary.** Words a six-year-old cannot read or does not know, all on screens she must
pass through: `EX` / `NX` / `HX` (`Main.cs:1556`), `gauge` / `hi-speed` / `judge beat` / `σ` /
`bias` / `jitter` (`Main.cs:1587, 2850, 2863, 2917`), `endless`, `autoplay`, `custom level 1–60`
(`Main.cs:1759`), `similar (sound)`, `sort title`.

**Pixel proof.** `reports/shots/menu.png` — the bottom two lines carry 20 shortcuts in 10px grey;
`profile.png` — "pink · unicorns · practice" at 10px grey under her own name.

**Fix.**
1. Add one token and one helper in `UiTokens`: `public const int MicroKid = 15;` and
   `public static int MicroFor => Settings.IsMia ? MicroKid : Micro;`, plus
   `public static Color MutedFor => Settings.IsMia ? new Color("9AA6B6") : Muted;` (≈7:1 on `Void`).
   Route `MicroLabel` (`UiTokens.cs:130-133`) and `UiKit.KeyRow` through them. Tom's values are
   unchanged by definition.
2. Translate the difficulty tabs at the point of drawing, not in the data:
   `Main.cs:1556` → `string[] tabs = Settings.ActiveProfile == "tom" ? new[]{"EX","NX","HX"} : new[]{"EASY","NORMAL","HARD"};`.
   `SlotFor` (`Main.cs:1133-1140`) still matches on the real `DiffName`, so nothing downstream moves.
3. Replace the `Main.cs:1584-1599` counts/mode line for kid profiles with a single sentence:
   `"{n} songs · press Enter to play"`.
4. `Main.cs:132` — the Mia card blurb becomes readable at the new size: `"unicorns · gentle · never lose"`.

**Impact** med. **Risk** low — token indirection plus three literals.

---

## 10. MED — She cannot pick a song by its cover, which is the only thing she can read

**Where:** `client/src/Game/Main.cs:1601-1670` (list rows) and `Main.cs:1688-1700` (detail pane).

**Issue.** The library is 718 rows of title + artist text, sorted by title, and titles in this corpus
are things like `%10`, `-1`, `0x1311`, `3.4.4. Remix` and Korean text (`menu.png`). Exactly **one**
cover image is visible at a time — the selected song's, in the detail pane (`Main.cs:1693-1694`) —
and `GetCover` already caches 48 of them with FIFO eviction (`Main.cs:1767-1791`). The one piece of
information a pre-reader can actually use to choose is rendered once per screen, for the row she is
already on.

**Fix.** Add a kid list mode in `DrawMenu`, gated on `Settings.ActiveProfile != "tom"`: replace the
44px text rows (`Main.cs:1602`) with a 3×2 grid of 160px cover tiles drawn from the same
`_filtered` list and the same `GetCover` cache, selection marked by a 3px `ProfileSignal` border,
title underneath at `Body`. `↑↓←→` move within the grid, `Enter` plays — no other input changes.
Songs with no cover fall back to today's text row, so nothing is unreachable.

Pair it with a starting shortlist so she is not scrolling 718 items: when
`ActiveProfile != "tom"` and `Favorites` is empty, seed `Favorites` on first load with the eight
lowest-`Level` EX slots that have a cover, and default `_favoritesOnly = true`. She gets eight
pictures to choose from on day one; `V` (or the grown-up's profile) still opens the full library.

**Impact** med. **Risk** low-med — new draw path, but additive and behind a profile check; the
seeding writes only to her own `o2tom_settings_mia.json`.

---

## Also noted (below the fold)

* `Settings.cs:218-236` — when a profile's JSON is corrupt, `Load` moves it to `.bad` and falls back
  to defaults, but `existed` was already set `true` at `:221`, so the
  `if (!existed && (IsMia || ActiveProfile == "duo")) s.ApplyMiaDefaults();` guard never fires. One
  corrupt file silently downgrades Mia to Tom's survival gauge and default theme. Fix: set
  `existed = false;` inside the catch at `Settings.cs:225-231`, after the `File.Move`.
* `Main.cs:1394-1399` — `P` (switch player) preselects `_profileSel = ActiveProfile == "tom" ? 1 : 0`,
  so leaving the `duo` profile lands on TOM rather than on the card you came from. Harmless, but
  `_profileSel = Array.FindIndex(Profiles, p => p.id == Settings.ActiveProfile)` reads better.
* Duo runs are never written to any history (`Main.cs:2436` early-returns on `_session is null`, and
  `_session` is always null in duo — `Main.cs:280`). If finding 7's star total lands, duo should
  contribute to it, otherwise the mode she plays *with* her dad is the one that never counts.
