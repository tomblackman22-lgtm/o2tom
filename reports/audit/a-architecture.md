# Architecture audit — dead code and coherence after the split

Reviewer: `architecture`. Scope: `client/src/Game/**`, `client/src/Core/**` at HEAD `801d778`
(Main.cs split into partials, build 28). Baseline verified: `dotnet build` = **0 warnings, 0 errors**,
so nothing below is something the compiler would have told you.

Method: every symbol proposed for deletion was grepped across `client/src` **and** `tests/`
before it was written down. Where a symbol survives only because a test exercises it, that is
stated explicitly.

Headline: the split was a clean move, but it moved **methods, not state**, and it moved code
away from several comments that stayed behind. Separately, the "base UI is hardcoded" decision
(correct, and locked) has orphaned roughly two thirds of `SkinAssets` and the whole `ThemeMix`
system — flagged in `reports/audit/architecture.md` §1–§3 and §5 in an earlier round and **not
yet actioned**, so they are restated here with current line numbers.

One of these is a live defect a player will notice: **#1**.

---

## 1. The duo key legend under player 2's field names the wrong keys at 4–7 keys

`client/src/Game/DuoSession.cs:215-222` keeps its own copy of the numpad layout:

```csharp
private static readonly string[] NumpadHints =
{
    "NUMPAD  4  5  6",
    "NUMPAD  4  5  6  1",          // ← width 4
    "NUMPAD  4  5  6  1  2",       // ← width 5
    ...
```

The array the input handler actually indexes is `Main.DuoRightLayouts` (`Main.cs:51-58`):

| width | real lane order (`DuoRightLayouts`) | printed under her field |
|---|---|---|
| 3 | 4 5 6 | 4 5 6 ✅ |
| 4 | **1** 4 5 6 | 4 5 6 1 ❌ |
| 5 | **1 2** 4 5 6 | 4 5 6 1 2 ❌ |
| 6 | **1 2 3** 4 5 6 | 4 5 6 1 2 3 ❌ |
| 7 | **0 1 2 3** 4 5 6 | 4 5 6 1 2 3 0 ❌ |

`PlayingInput` resolves a lane with `Array.IndexOf(DuoRightKeysFor(keys), keycode)`, so at 4 keys
lane 0 is **Kp1** — but the legend tells her lane 0 is **4**. The legend is read left-to-right
under the leftmost lane, so every key she is told is shifted. Only the 3-key case (Mia's default)
is correct, which is why it has survived.

Main already computes the right string (`NumpadText`/`LayoutText`, `Main.cs:79-80`), and
`DuoSession`'s constructor already has `leftKeyHint`/`rightKeyHint` parameters documented with
*"pass the caller's own layout text (it owns the Key arrays)"* — Main just never passes them.

**Fix (deletes more than it adds):**
- `Main.cs:375-377` — pass `leftKeyHint: LayoutText(_settings.Keys)`,
  `rightKeyHint: NumpadText(Math.Clamp(_settings.DuoPlayer2Keys, 3, 7))`.
- Delete `DuoSession.LeftHints`, `NumpadHints`, `KeyHintFor` (`DuoSession.cs:203-226`) and make
  the two hint parameters required.

The stale comment on `NumpadHints` — *"Main.DuoRightKeyPool order"* — names a member that has not
existed for several builds, which is exactly how the tables drifted apart unnoticed.

---

## 2. `SkinAssets`: only 3 of its ~20 outputs are ever read (carry-over, still open)

Every member access on a composed skin, across the whole game:

```
GameSession.cs:404  _skin.NoteFor      DuoSession.cs:447  skin.NoteFor
GameSession.cs:419  _skin.LnBodyFor    DuoSession.cs:463  skin.LnBodyFor
GameSession.cs:490  _skin.HitBurst     DuoSession.cs:500  skin.HitBurst
Main.Harness.cs:582 SkinAssets.GetNamed(...).DefaultComboStyle   (screenshot tour only)
```

That is the entire consumer set. Everything else in the 488-line file is loaded, composed, cached
and thrown away, because the locked rule ("base UI hardcoded; a theme changes only the combo number
and judgement words") removed every consumer:

| Never read | Where it is still built |
|---|---|
| `Rail`, `RailFlipped` (+ full `Image.FlipX`), `MakeRailTexture` | 249-262, 74-87 |
| `KeyBeam`, `MakeBeamTexture` | 456-470 — the code even says *"key beams REMOVED"* (`GameSession.cs:382`) |
| `Judgement`, `JudgementVariants`, `LoadJudgementSet` | 280-303 |
| `ComboDigits`, `ComboLabel` | 342-348 |
| `Grades`, `Logo`, `PanelTex`, `Background`, `BgColor` | 307-315, 365-371 |
| `TierColors`, `JudgeLineColor`, `ComboAccent`, `HudAccent` and the `*Live` properties | 28-71 |
| `HueAccents/HueLanes/HueJudgeLine/HueCombo/AnimatedHue`, `Rainbow` | 55-72 |
| `LaneColors`, `LaneLive`, `LaneLiveFor`, `SampleColor` | 89-102, 317-319 |

`SampleColor` is not free: it calls `Texture2D.GetImage()` seven times per pack load (a GPU→CPU
readback each), plus one more for the rail flip, to produce a `LaneColors` array nothing reads.

Related, and worth Tom knowing: **`ThemeProfile.Skin` has no UI writer at all.** The Theme Studio
rows are combo style / five sliders / reset / presets (`Main.cs:915-921`) — none of them touch
`Skin`. The only writers are `Main.Harness.ApplyShotTheme` and preset recall. So the eight packs in
`skins/` are unreachable from the game; in a real session `Skin` is `"rgb"` forever.

**Fix:** delete the rows in the table above (field, its `Compose` assignment, its `LoadFromDir`
parse and any generator). Keep `NoteByCol`/`LnBodyByCol`/`ColByWidth`/`ColClass`/`HitBurst`/
`DefaultComboStyle` — those are drawn, and the rgb pack's note PNGs are what Tom actually sees, so
this must not become "delete the pack loader". ~250 lines go; the notechart is pixel-identical.

---

## 3. `ThemeMix` / `ComponentSkin` — an abstraction with zero writers (carry-over, still open)

`Settings.cs:8-26` defines a seven-field per-component skin mix; `ThemeProfile.ComponentSkin`
(54-68) resolves it; `SkinAssets.Compose` (180-189) calls `GetNamed` seven times through it.

Grep for a write to any component: **none**. `Mix.Notes = …` etc. appear nowhere in the repo. The
only assignments to `Mix` are `new ThemeMix()` (`Main.Harness.cs:581`) and `MigrateLegacy`. So
`ComponentSkin(x)` provably returns `Skin` for every `x`, on every call, forever, and the seven
`GetNamed` calls resolve to one cached pack.

**Fix:** delete `ThemeMix`, `ThemeProfile.Mix`, `ComponentSkin`, the `Mix` handling in
`Clone`/`CopyFrom`/`MigrateLegacy`, and `PresetLabel`'s `(mixed)` suffix. `Compose` collapses to
one `GetNamed(profile.Skin, skinsDir)`. ~60 lines, no behaviour change.

---

## 4. Write-only mouse geometry from the pre-`Zone` hit test

`Main.cs:190-194`:

```csharp
// list + tab geometry, recorded while drawing so the hit test can never drift from the pixels
private Rect2 _listRect;
private float _rowHeight;
private int _rowFirst;
private Rect2[] _tabRects = new Rect2[4];
```

The `Zone`/`HitZone` system (`Main.cs:159-178`) replaced that hit test — clicks now run the closure
recorded next to the pixels. Grep:

- `_rowHeight` — assigned `Main.Menu.cs:1261`, **read nowhere**.
- `_rowFirst` — assigned `Main.Menu.cs:1262`, **read nowhere**.
- `_tabRects` — assigned `Main.Menu.cs:1165` and cleared in a loop at `1170`, **read nowhere**.
- `_listRect` — genuinely read, but only by the harness (`Main.Harness.cs:319`). Keep.

The comment above them describes a hit test that no longer exists, which is the most expensive kind
of dead code: it tells the next reader these fields matter.

**Fix:** delete the three fields, the three assignments, the clear-loop at `Main.Menu.cs:1170`, and
reword the comment to cover `_listRect` alone ("recorded for the headless click test").

---

## 5. Unused-parameter shims whose migration is finished

- `GameSession.cs:312-315`:
  ```csharp
  /// <summary>Call-site compatibility only: the font argument was never used …
  /// Delete once Main stops passing it.</summary>
  public void Draw(CanvasItem c, Font font) => Draw(c);
  ```
  One caller: `Main.cs:1545` `_session?.Draw(this, _font);`. Change it to `Draw(this)` and delete
  the overload. The comment has been asking for this for several builds.
- `UiKit.KeyCap` / `KeyRow` / `KeyRowWidth` take a `Font font` they discard (`_ = font;`,
  `UiKit.cs:32,58`) and then hardcode `UiTokens.Data_`. Seventeen call sites across five files pass
  a font that does nothing — including `Main.Duo.cs:238` and `Main.Options.cs:159`, which pass
  `UiTokens.Data_` back into a function that ignores it and uses `UiTokens.Data_`.
- `UiKit.Panel` (`UiKit.cs:13-19`) — **zero callers**, and three of its four parameters are
  documented as "legacy no-ops".

**Fix:** delete `Panel` outright; drop the `Font` parameter from the three `KeyRow*` helpers and the
17 call-site arguments; delete the `Draw(c, font)` overload. Mechanical, compiler-verified.

---

## 6. Dead public API in `Core` and the Game layer (deletion bundle)

Each verified unreferenced across `client/src` and `tests/`:

| Symbol | File:line | Note |
|---|---|---|
| `HitRecorder.Histogram` | `Core/HitRecorder.cs:53` | no callers anywhere |
| `HitRecorder.ColumnStats` | `Core/HitRecorder.cs:65` | no callers anywhere |
| `HitRecorder.ToJson` | `Core/HitRecorder.cs:71` | replays serialise via `ReplayFileModel` |
| `DuoChart.KeyCounts` | `Core/DuoChart.cs:16` | no callers anywhere |
| `DuoSession.GapForLevel` | `DuoSession.cs:130` | the 1–5 handicap it serves was replaced by the 1–60 level screen |
| `Main.Results.ColKeys` | `Main.Results.cs:129` | dead **and** a stale duplicate of `KeyLayout.LabelsFor(7)` — the exact table the per-column labels were migrated to at `Main.Results.cs:284` |
| `UiTokens.Slow` | `UiTokens.cs:45` | the other three motion tokens are used |
| `DuoRunSummary.Build(…, int p2Level, bool p1SevenKey)` | `Core/PlayLog.cs:158-165` | its own doc says *"kept only so the Godot layer still compiles until it passes the real per-player levels and widths"* — `Main.Duo.cs:318` now passes them. Referenced **only** by `tests/PlayLogTests.cs:215`, i.e. a test whose sole subject is the shim; delete both. Reading schema-1 history is unaffected (`HandicapKnown`). |
| `DuoChart.ToThreeLanes` | `Core/DuoChart.cs:73` | production calls `ToLanes(chart, keys)`; used by 7 test assertions only. Keep or fold into the tests — but it is not product code. |

---

## 7. Every duo race allocates a full hit log that nothing reads

`DuoSession.Side.Recorder` (`DuoSession.cs:59`) is filled by `Register` (`:331`) and **never read** —
`Standings` exposes `ScoreState` only, and `Main.SaveDuoRun` writes a `DuoRunSummary` built purely
from scores. So each race boxes one `HitRecord` object per judgement per side and keeps them alive
until `ResultsToMenu` drops the session.

On a 2,000-note chart that is ~4,000 records of pure garbage per race, on a machine Tom's own notes
call commit-limited.

**Fix:** either delete the property and the `s.Recorder.Add(e)` line (2 lines, zero behaviour
change), or — better for the family — use it: `HitRecorder.MeanMs`/`StdDevMs` would let the duo
results screen show each side's timing, which is the one number that screen currently cannot show.
Do not leave it as-is.

---

## 8. `Settings`: one write-only field, plus a migration that finished several builds ago

- `LastClockJitterMs` (`Settings.cs:102`) — written once, at `Main.Options.cs:416`, and **read
  nowhere**. The wizard measures clock σ, persists it, and no screen ever shows it. Either surface
  it next to `TAP σ` on the wizard (`Main.Options.cs:472` already draws the live value) or delete
  the field.
- Legacy migration (`Settings.cs:143-147`, `MigrateLegacy` 308-326, and the `LegacySkin = ""` /
  `LegacyMix = null` lines in `Save` 348-349): four JSON properties read only by `MigrateLegacy`,
  which only fires when `LegacySkin.Length > 0` — impossible for any file `Save()` has touched since
  the profile era began (build ~13). `git log` puts that six months of builds ago on a machine with
  three settings files, all long since rewritten.
- `ThemeProfile.JudgementVariant` (`Settings.cs:48`) is persisted and adjustable-by-nothing, and its
  only consumer selects judgement art that §2 shows is never drawn.

**Fix:** delete the four legacy properties, `MigrateLegacy`, its two clearing lines in `Save`, and
`JudgementVariant`. Unknown JSON members are ignored on load, so any old file still opens.

---

## 9. Four independent loaders/caches for the same two PNGs

`assets/mia/star.png` and `unicorn.png` are each decoded and cached in three different places:

| Cache | File | Loads |
|---|---|---|
| `GameSession._miaArt` + `MiaTex` | `GameSession.cs:292-306` | star, unicorn |
| `DuoSession.ArtCache` + `Art` | `DuoSession.cs:363-377` | star, unicorn |
| `Main._kidStar` / `MiaStar()` | `Main.Results.cs:303-311` | star |
| `Main._profileUnicorn` | `Main.cs:114-124` | unicorn |

`MiaTex` and `Art` are line-for-line the same function with a different dictionary. Worse,
`DrawKidResults` (`Main.Results.cs:339-343`) **re-inlines the loader it already has** —
five lines that duplicate `MiaStar()` two functions above them, so Mia's results screen has two
code paths that populate `_kidStar`.

**Fix:** one `static class MiaArt { static Texture2D? Get(string file) }` (negative-caching, as both
copies already do); `MiaStar()`, `MiaTex`, `Art`, `_miaArt`, `ArtCache` and the inline loader all
call it. `Main.Teardown` then disposes one cache instead of hunting three.

---

## 10. Comments left behind by the split, and docs attached to the wrong member

These are the "comment describes code that no longer exists" class, all introduced or exposed by
the partial-class move:

1. `Main.cs:1405-1407` — `/// <summary>Stars earned by one run: 1 at 60%, 2 at 80%, 3 at 95%
   accuracy.</summary>` is attached to **`ProfileSettingsPath`**. The method it documents
   (`StarsFor`) moved to `Main.Results.cs:313`, where it has no doc. Hovering
   `ProfileSettingsPath` in the IDE today tells you about stars.
2. `Main.Menu.cs:667-671` — `SlotFor`'s three-line doc is orphaned onto `private const int
   CustomTab = 3`, which then has **two** `<summary>` blocks. `SlotFor` (`:689`) is undocumented.
3. `Main.cs:1400` — the section banner `// ---- kid results: same ScoreState, read as a reward … ----`
   now sits above `_kidStar` and the profile-settings path helpers; the kid results screen is in
   `Main.Results.cs`.
4. `DuoSession.cs:214` — *"Main.DuoRightKeyPool order"*: no such member (see §1).
5. `Main.cs:1396` — `// ---- wizard ----` heads three constants whose entire implementation
   (`StartWizard`, `WizardInput`, `DrawWizard`) is in `Main.Options.cs`.

**Fix:** move each doc comment to the member it describes (1, 2), delete or re-point the section
banners (3, 5), correct the name (4). Zero risk, and these are the signposts the next reviewer
navigates by.

---

## 11. The split moved methods but not state — `Main.cs` is still the field bag for all six files

`Main.cs` is 1,745 lines and roughly half of it is fields that only one *other* partial touches:

| Field group | Declared | Used by |
|---|---|---|
| `_duoLevelOpen/_duoLevelSide/_duoLevelField/_duoPendingSlot/_duoLevelSeededFor/_duoLevelsUnavailable/_duoLevelSnapshot` | `Main.cs:428-441` | `Main.Duo.cs` only |
| `_shotsTimer/_shotsStep/_shotsDir/ShotThemes/_duoShotTimer/_duoShotStep/_styleShots*/_autotestTimer/_autotestOjn/_tourThemeSnapshot` | `Main.cs:664-686, 1729-1730` | `Main.Harness.cs` only |
| `_optionsRow/OptionRows/KidOptionRows/_taps/_wizardReturn/WizardBpm/WizardBeatMs/WizardFirstBeatMs/_studioRow/Studio*` | `Main.cs:539-543, 906-921, 1398, 1475-1486` | `Main.Options.cs` (+ one `DrawMenu` branch) |
| `_stats/_statsScroll/StatsChartRows/_kidStar/_kidStarTotal` | `Main.cs:1402-1403, 1490-1495` | `Main.Results.cs` |
| `_songs/_filtered/_bests/_menuIndex/_diffFilter/_search*/_genreFilter/_similarTo/_sortMode/_preview*/_coverCache/_curveCache` | `Main.cs:240-357` | `Main.Menu.cs` |

A partial class shares state by definition, so nothing here is *broken* — but the split's stated
goal (parallel work on separate files) is undercut when every file's state lives in the one file
everybody edits, and it is why `Main.cs` did not shrink below 1,745 lines.

**Fix (mechanical, no logic change):** move each group into the partial that uses it, leaving in
`Main.cs` only genuinely shared state (`_state`, `_settings`, `_session`, `_duo`, `_clock`,
`_zones`, `_w/_h`, `_font`, `_player`). `_tourActive` stays in `Main.cs` (read by `SaveSettings`);
`_optionsRow`/`_studioRow` stay reachable because `WheelScroll` in `Main.Menu.cs` uses them — those
two are the only real cross-file cases in the whole list.

---

## 12. Favourites exist in two representations, one of which was built to replace the other

- `_favKeys` — a `HashSet<string>`, rebuilt by `RefreshFavourites` (`Main.Menu.cs:369-370`),
  documented as *"Favourites as a SET: the row loop tests membership once per row per frame, and
  the persisted list is an O(n) scan."*
- But `ApplyFilter` (`Main.Menu.cs:463`) still does exactly that O(n) scan:
  `view.Where(s => _settings.Favorites.Contains(FavKey(s)))`.

So the set is used by the draw loop and the list by the filter — two sources of truth for "is this
a favourite", kept in step only because `RefreshFavourites` happens to be called at both mutation
points (`BuildMenu`, and `Key.F` at `:914`). Add a third mutation point and they diverge silently:
the star and the favourites view would disagree.

`FavKey(entry)` (`:365`) is also a `static` wrapper that returns `entry.FavouriteKey` and nothing
else — three call sites, zero value.

**Fix:** `ApplyFilter` reads `_favKeys.Contains(s.FavouriteKey)`; delete `FavKey`. Two lines
changed, one method deleted, one class of future bug removed.

---

## Suggested order

1. **#1** (defect a player hits), **#5**, **#4**, **#12**, **#10** — small, mechanical, compiler-checked.
2. **#6**, **#7**, **#8** — pure deletion; run `dotnet test` (118) after each.
3. **#3** then **#2** — the big prune; `--shots` before/after and diff `game_*.png` to prove the
   notechart is untouched.
4. **#11** last — it touches every file, so land it when nothing else is in flight.
