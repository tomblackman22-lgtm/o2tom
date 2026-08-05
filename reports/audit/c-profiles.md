# c — profiles, settings, calibration wizard

Lane: `client/src/Game/Main.Options.cs` only. Nothing was built or run (concurrent edits in the other
lanes); every claim below was read out of the source, and where a claim is about a *reader* I name the
file and line I found it on. Those line numbers were read while the Menu/Duo/Results lanes were
editing the same tree — the symbol names are exact, the numbers may have drifted by a few dozen.

---

## 1. What changed in `Main.Options.cs`

### 1.1 §5 — the profile cards now name the keys (the brief's main ask)

`DrawProfile`'s solo blurb was `"{n} keys · arrows to change"` and nothing else. It now reads:

```
rgb · full stats                 unicorns · gentle · never lose
7 keys · arrows to change        3 keys · arrows to change
S D F SPACE J K L                NUMPAD 4 5 6
4 training drills
```

- New `ProfileLayoutText(string id, int keys)` resolves the layout the **same way `ActiveLayout`
  does** (`Main.cs:40-41` — `Settings.IsMia ? DuoRightKeysFor : LayoutFor`), off the pre-rendered
  `LayoutLabels` / `DuoRightLabels` tables, so no new per-frame string work. It prefixes `NUMPAD`,
  which `NumpadText` alone does not: a bare `4 5 6` reads as the number row, and the number row
  plays nothing.
- `ProfileInput`'s ↑/↓ flash now goes through the same helper, so the flash and the card cannot
  disagree. It previously flashed Mia a bare `4 5 6` for the same reason.
- The duo card is unchanged in content — it already said `grown-up: …` / `you: NUMPAD …`; it just
  reads its two widths from one lookup now instead of two.
- **Card height 250 → 290.** The name block is laid out *upwards* from the card's bottom edge
  (`cardH - 56 - (lines-1)*14`). At three blurb lines the 34 px name already collided with the
  bottom of the 120 px avatar; at four it was well inside it. The legend row hangs off `cardH` too
  and still clears the viewport at 600/720/1080 px tall.

### 1.2 §3 — the part that lives on my screens

The two changes the report asks for (skip other profiles' drills in `BuildMenu`; give drill entries
a `TRAINING` genre) are both in `Main.Menu.cs` — **not my lane**, described in §3 below.

What is on my screen is *ownership*, and the picker is where you pick an owner. Each solo card now
carries `N training drills` when that profile owns any, and nothing when it does not. The count comes
from `DrillsFor(id)`: one scan of `res://charts/training` — same directory and same `.o2t.json`
filter `BuildMenu` uses (`Main.Menu.cs:161`) — parsing the `_<profile>` filename suffix that
`analyze_history.py` writes (`charter/analyze_history.py:390`, `drill_chords_tom.o2t.json`). Cached in
`_drillCounts`, invalidated in `SelectProfile` (drills only change out of process, so a per-handover
re-read is as fresh as the data can be).

Today that prints `4 training drills` on Tom's card and nothing on Mia's, which is the "these are
yours" half of §3 stated once, on the screen where it is actionable.

### 1.3 A data-losing bug found on this screen — `PickerKeys` / `PickerSetKeys`

Found while making the card tell the truth about key widths. **This is the most important thing in
this report.**

At the boot gate `_Ready`'s interactive branch parks a placeholder `_settings = new Settings()`
(`Main.cs:690`) and never calls `SelectProfile`, so `Settings.ActiveProfile` is still its **static
default `"tom"`** (`Settings.cs:163`). Both profile-width helpers special-case the active profile:

- `ProfileKeys(id)` (`Main.cs:1736-1737`) returns `_settings.Keys` when `id == ActiveProfile`. So
  **Tom's card at boot always reported 7 keys**, whatever `o2tom_settings.json` says — and under §5 it
  would now print the wrong *keys* at him as well.
- `SetKeysForProfile(id, keys)` (`Main.cs:1769`) short-circuits to
  `_settings.KeyCount = keys; SaveSettings();`. So **pressing ↑ or ↓ on Tom's card at the boot gate
  saved the placeholder `Settings` over his real file**: favourites, hi-speed, lane width, judge/gauge
  mode, `lastSong` and both theme profiles back to factory. Worse, `Settings.Load()` has not run
  either, so the static `_sharedOffsetAtLoad` is still `null` and `Settings.Save()`'s
  `offsetChanged` test (`Settings.cs:454-455`) evaluates **true** — it writes `audioOffsetMs: 0` into
  `user://o2tom_library.json`, **destroying the machine calibration for all three profiles**.
  (`Save()` does leave a `.bak`, but `Load()` only consults `.bak` when the real file is *absent*, so
  the loss is effective.) The cursor starts on the remembered card, which is usually Tom's.

Fix in my lane: `PickerKeys` / `PickerSetKeys` wrap the two helpers and, **only while
`!_profileChosen`**, set `Settings.ActiveProfile = ""` for the duration (restored in `finally`). At
the boot gate that is simply the truth — nobody has signed in — and it sends both helpers down their
file path, which is the only correct source before a profile is chosen. `SetKeysForProfile`'s file
branch already deserialises the existing file, sets only `KeyCount`, and writes atomically via
`Settings.CreateFor` for a profile that has none, so nothing else is touched. Once `_profileChosen` is
true (every automated run, and every mid-session visit via `P` or the profile chip) both helpers are
pass-throughs, so the existing harness path is byte-for-byte unchanged.

**Orchestrator: the real cure is one line in your file** — see §4.1. Once it lands, both wrappers can
collapse back to direct calls.

### 1.4 Untouched, as instructed

`StartWizard`'s `_rate = 1.0` (+ `clock.Rate = 1.0`) is intact. The calibration lock is intact:
`CalibrationRow` still name-keyed, `OptionValue` still returns `"set by Tom"`, `OptionAdjust` still
returns early, `OptionArrows` still not drawn, and `OptionsInput`'s Enter still refuses the wizard for
anyone but Tom. Nothing new is gated on "is this Tom"; the only new profile test is
`ProfileLayoutText`'s `id == "mia"`, which mirrors `Settings.IsMia` and is a *layout* fact, not a
permission.

---

## 2. Dead-row audit

Method: for every row, find the code that **reads** the thing the handler writes. "Live" below means I
have a file:line for a consumer that changes what the game does.

### 2.1 Settings screen — `OptionRows` (`Main.cs:1804`)

| Row | Writes | Reader | Verdict |
|---|---|---|---|
| Keys | `Settings.KeyCount` → `Settings.Keys` | `Main.cs:397,411` (`DuoChart.ToLanes`), `Main.cs:40` `ActiveLayout` | live |
| Judge mode | `Settings.JudgeMode` | `GameSession.cs:174`, `DuoSession.cs:237` | live |
| Gauge mode | `Settings.GaugeMode` | `GameSession.cs:175` via `ParseGaugeMode` | live for tom/mia; **dead on the `duo` profile** — see 2.3 |
| Hi-speed | `Settings.HiSpeed` | `GameSession.cs:556`, `DuoSession.cs:428` | live |
| Lane width | `Settings.LaneWidth` | `GameSession.cs:49`, `DuoSession.cs:157` | live |
| Master volume | `Settings.MasterVolume` | `Main.cs` `ApplyVolume` → `AudioServer` | live |
| Audio offset | `Settings.AudioOffsetMs` | `Main.cs:125` `OffsetMs` → `GameSession.AudioLeadMs` | live (tom only, correctly signposted) |
| Endless mode | `_endless` | `Main.cs:835`, `Main.cs:1654` | live for tom/mia; **dead on the `duo` profile** — see 2.3 |
| Autoplay | `_autoplay` | `Main.cs:405` (duo), `Main.cs:415` (solo) | live |
| Genre filter | `_genreFilter` | `Main.Menu.cs:579` `ApplyFilter` | live |
| Offset wizard | Enter → `StartWizard` | — | live (tom only) |

### 2.2 Kid settings screen — `KidOptionRows` (`Main.cs:1813`)

`How many keys` / `How fast the notes fall` / `How wide the lanes are` / `How loud` are the same four
settings as above. **All live.** No dead rows.

### 2.3 Two rows that are dead *on the `duo` profile*

Not dead in general, so I did not wire or block them — but the settings screen currently draws a value
and accepts ←/→ for both, and on the duo profile neither changes anything the game does.

- **Gauge mode.** `BeginSession` routes every song on the `duo` profile to `DuoSession`
  (`Main.cs:398` `DuoMode`), and `DuoSession.MakeSide` hardcodes `new ScoreState(Rank.Normal,
  GaugeMode.Practice)` (`DuoSession.cs:239`, "duo is a party mode"). `ParseGaugeMode()` has exactly
  one caller, `GameSession.cs:175`, which duo never constructs. The row still *changes text* — the
  menu flags line (`Main.Menu.cs:1254`) and the results footer (`Main.Results.cs:321`, `gauge
  survival`) print the stored string, so a duo player can make those two captions lie about the run
  they just played. The menu's `G` shortcut (`Main.Menu.cs:965`) is the same defect by another door.
- **Endless mode.** `_endless` is read only inside the solo branch
  (`Main.cs:830-835`, `else if (_state == State.Playing && _session is not null)`) and in
  `SaveRunArtifacts` (`Main.cs:1654`), which returns early when `_session is null`. Duo has no
  `_session`, so `E`/the row toggle a live-flag caption and nothing else.

Recommended fix (yours, not mine — it needs `OptionRows` in `Main.cs` and/or `DuoSession`): follow the
precedent already in my file. Either drop both from the duo row list, or have `OptionValue` return
`"practice — 2-player never fails"` / `"off — 2-player plays one race"` with `OptionAdjust` and
`OptionArrows` refusing, exactly as `CalibrationRow` does. If you want them in my file I can add it in
a follow-up; I left it alone because the coherent fix decides duo policy, which is `Main.Duo.cs`'s
call.

### 2.4 Theme Studio — four rows are dead whenever the dock is opened from the dashboard

This is the same class of defect as the old Theme Studio batch, and it is live today.

`ActiveProfile()` (`Main.cs:969-970`) returns `_settings.MenuTheme` unless `_state == State.Playing`.
The **entire** set of menu-side `ThemeProfile` readers is the specimen band in `DrawMenu`
(`Main.Menu.cs:1568-1577`), which reads `ComboStyle`, `ComboScale` and `ComboOpacity` — and nothing
else. Every in-song reader takes `_settings.GameTheme` (`GameSession.cs:560`, the one `ThemeProfile`
local in that file; `DuoSession.cs:160`).

So with the dock open on the dashboard — where it says `editing dashboard · live preview`:

| Studio row | Writes | Menu reader | Verdict |
|---|---|---|---|
| Judgement theme | `MenuTheme.ComboStyle` | `Main.Menu.cs:1569` | live |
| Combo size | `MenuTheme.ComboScale` | `Main.Menu.cs:1573` | live |
| Combo opacity | `MenuTheme.ComboOpacity` | `Main.Menu.cs:1575` | live |
| Combo position | `MenuTheme.ComboY` | none | **dead** |
| Judgement position | `MenuTheme.JudgeY` | none | **dead** |
| Judgement size | `MenuTheme.JudgeScale` | none | **dead** |
| HUD scale | `MenuTheme.HudScale` | none | **dead** |

Four sliders that move, four values that persist, and no reader anywhere — the notechart draws all
four out of `GameTheme`. Two knock-ons from the same root:

- `Reset` and the three `Preset` slots also operate on `ActiveProfile()`, so a preset **saved** from
  the dashboard captures `MenuTheme` and a preset **recalled** there writes `MenuTheme` — including
  those four fields and `Skin`. `StudioAction`/`StudioAdjust` then call `RebuildSkin()`, which
  composes `_settings.GameTheme` (`Main.cs:995`): recalling a preset from the dashboard cannot change
  the skin, which is the one thing that code path exists to do.
- `ThemeProfile.JudgementVariant` (`Settings.cs:52`) is persisted, cloned and copied, and **has no
  reader and no writer** anywhere in `client/src`. Dead field.

I did **not** change this. The fix is a scoping decision that belongs outside my file — either
`ActiveProfile()` (`Main.cs`) stops handing the dashboard a theme the dashboard cannot render for
those rows, or `DrawMenu`'s specimen band grows to preview them. Doing it inside `StudioAdjust` alone
would make the sliders live but leave preset save/recall reading the *other* profile, which trades one
inconsistency for a subtler one. Options, cheapest first:

1. **Retarget the four layout rows.** They describe things only the notechart draws, so make them
   always edit `GameTheme` — and make `StudioAction`'s preset save/recall do the same, so a preset is
   one coherent object. Smallest change, honest label, but presets saved on the dashboard then mix
   two sources.
2. **One theme.** Drop `MenuTheme`/`GameTheme` to a single `ThemeProfile`. The dock's own subtitle
   ("editing dashboard" vs "editing in-song") is then the only thing that has to go, and every row is
   live from both entry points. This is what I would do.
3. **Say so.** Keep the split and grey the four rows out with `in-song only` when
   `_state != State.Playing`. Honest, zero risk, but the rows stay useless where they are drawn.

### 2.5 Checked and cleared

- `Settings.LastSong` — I first read it as write-only; the Menu lane landed
  `BuildMenu(landOnLastSong)` / `SelectLastPlayed` (`Main.Menu.cs:145,331,367`) while I was in the
  file. **Live.** Ignore any earlier note to the contrary.
- `Settings.LastClockJitterMs` — written by the wizard, read by the `CLOCK σ (LAST …)` stat block
  (`Main.Options.cs`, `DrawWizard`). Live. `LastTapJitterMs` likewise (`OptionValue`, `Settings.Save`).
- `Settings.Presets` — read by `PresetLabel` and `StudioAdjust`'s recall. Live (see 2.4 for the
  scoping caveat).
- `DuoChartLevel1/2`, `DuoPlayer2Keys`, `DuoPlayer2HiSpeed` — all read by `Main.Duo.cs` /
  `DuoSession.cs`. Live.

---

## 3. §3 work that is NOT in my lane

For whoever owns `Main.Menu.cs` (both are exactly as the b-report describes, and neither has landed as
of this write — `GenreOf` at `Main.Menu.cs:526` still returns `CoverSource?.Genre ?? ""`):

1. **Scope drills to their owner.** In `BuildMenu`'s training loop (`Main.Menu.cs:161-186`), parse the
   `_<profile>` suffix off the filename and `continue` when it is not `Settings.ActiveProfile`. The
   filename is authoritative and stable — `analyze_history.py:390` writes
   `TRAINING_DIR / f"{name}_{a.profile}.o2t.json"`, flat, deliberately not in a per-profile subfolder
   because `DirAccess.GetFilesAt` does not recurse. My `DrillsFor` parses the identical suffix; if you
   change the convention, change both.
2. **Give drills a genre.** `SongEntry.Genre` + `GenreOf` returning it before the `CoverSource`
   fallback, set to `TRAINING` for drill entries. Then `Tab` (`CycleGenre`) reaches them — **and so
   does the existing `Genre filter` row on my settings screen**, with no work on my side: it calls the
   same `CycleGenre` and prints `_genreFilter`. That is a second, discoverable route to "show me my
   drills" that already exists and is currently unreachable only because drills have no genre.

Nothing in §3 needed a new persisted setting.

---

## 4. What the orchestrator should add (files I do not own)

### 4.1 The boot-gate fix — one line, `Main.cs` `_Ready`, high priority

In the interactive branch (`Main.cs:687-698`), beside `_settings = new Settings();`:

```csharp
// nobody has signed in yet, and ActiveProfile's static default ("tom") is a claim the
// placeholder above cannot back: ProfileKeys/SetKeysForProfile both answer the ACTIVE profile
// out of _settings, so the picker read Tom's widths from the placeholder and ↑ on his card
// SAVED it over his real file (and pushed audioOffsetMs 0 into the shared calibration).
Settings.ActiveProfile = "";
```

`SelectProfile` sets it properly a moment later, so the empty string never survives past the gate.
With this in, `PickerKeys` / `PickerSetKeys` in my file become pass-throughs and should be deleted
(their doc comments point here). Without it, my wrappers hold the line but the underlying trap stays
armed for any future caller.

### 4.2 One rule for "which keys does this player press"

`Main.cs:82` `ActiveLayoutText` still returns a bare `4 5 6` for Mia — same ambiguity §5 is about, and
it is what `DrawWizard`'s "tap any note key (…)" prompt prints. Suggest:

```csharp
private string ActiveLayoutText => ProfileLayoutText(Settings.ActiveProfile, _settings.Keys);
```

and move `ProfileLayoutText` from `Main.Options.cs` to sit beside `LayoutText`/`NumpadText`
(`Main.cs:79-80`), where it belongs. I left it in my file rather than reach into yours.

### 4.3 Duo-inert settings rows

See 2.3. Needs `OptionRows` (`Main.cs:1804`) or a duo policy call in `Main.Duo.cs`/`DuoSession.cs`.

### 4.4 Theme Studio scoping

See 2.4. Needs `Main.cs:969` `ActiveProfile()` and/or `Main.Menu.cs`'s specimen band. Also
`ThemeProfile.JudgementVariant` (`Settings.cs:52`) is a dead field — delete it, or wire it to
`SkinAssets` if the judgement art variants are still wanted.

---

## 5. Self-test assertions to add (`Main.Harness.cs`)

These lock the behaviour above. All of them are cheap and headless-safe.

**The boot gate (the big one).** Nothing currently exercises `_profileChosen == false`, which is why
this bug survived. Simulate the gate: keep a copy of `user://o2tom_settings.json`, then

```csharp
_profileChosen = false;
Settings.ActiveProfile = "tom";
_settings = new Settings();            // exactly what _Ready parks there
_state = State.Profile;
_profileSel = Array.FindIndex(Profiles, e => e.id == "tom");
_settings.HiSpeed = 4.25;              // a value that only exists in the object, not on disk
Press(Key.Up);
```

- `"[boot gate] the picker reads a profile's width from its FILE, not the placeholder"` —
  `PickerKeys("tom").keys` equals the `keyCount` in `o2tom_settings.json` (write a known one first),
  **not** `7`.
- `"[boot gate] ↑ on a card cannot save the placeholder over a real profile"` — re-read
  `o2tom_settings.json` after the press and assert a field the placeholder would have flattened is
  intact (e.g. `favorites.Count` unchanged, or `hiSpeed` still the on-disk value and **not** 4.25).
- `"[boot gate] ↑ on a card cannot touch the machine calibration"` — read
  `user://o2tom_library.json` before and after; `audioOffsetMs` unchanged. This is the assertion that
  would have caught the worst of it, and it complements the existing
  "no settings row can change the machine calibration" check, which only ever runs with a profile
  signed in.
- `"[boot gate] ↑ still changes the width it is asked to change"` — `PickerKeys("tom").keys` moved by
  one, i.e. the guard did not just disable the feature.
- `"Settings.ActiveProfile is restored after a picker read/write"` — still `"tom"` after both calls
  (the wrappers must not leak the signed-out state).

**§5 — the cards name the right keys.**

- `"the card layout matches the layout the game will index"` — for every profile in
  `{tom, mia}` and every width 3-7: `ProfileLayoutText(id, keys)` ends with
  `KeyList(id == "mia" ? DuoRightKeysFor(keys) : LayoutFor(keys))`. Derives both sides from the
  arrays `PlayingInput` actually indexes, so a new layout row cannot desync the card.
- `"Mia's card says NUMPAD"` — `ProfileLayoutText("mia", 3).StartsWith("NUMPAD ")` and
  `!ProfileLayoutText("tom", 7).Contains("NUMPAD")`.
- `"the picker flash and the picker card name the same keys"` — press ↑ on Mia's card and assert
  `_flashText` contains `ProfileLayoutText("mia", _settings.Keys)`. (Needs `_flashText` visible to the
  harness; it is in `Main.cs`.)

**§3 — drill ownership.**

- `"drills are counted against the profile in their filename"` — `DrillsFor("tom") == 4` and
  `DrillsFor("mia") == 0` against the four files currently in `client/charts/training/`. Better still,
  assert `DrillsFor(p)` equals the number of `res://charts/training/*_{p}.o2t.json` files, so
  regenerating drills does not break the test.
- Once `BuildMenu` scoping lands: `"a profile never sees another profile's drills"` — build the menu
  as `mia` and assert no `_songs` title starts with `[TRAINING]`; build as `tom` and assert four do.

**Regression guards for the dead rows (whatever you decide in 2.3 / 2.4).**

- `"every settings row changes something the game reads"` — a table-driven check: for each name in
  `OptionRows`/`KidOptionRows`, snapshot the specific field/flag that row writes, press →, and assert
  it moved (skipping the two calibration rows on non-Tom profiles, which are *documented* as inert and
  say so on screen). This is the shape that would have caught the original Theme Studio batch.
- `"every theme studio row changes the profile the current context renders"` — for each of the seven
  value rows, with `_studioOpen` true and `_state == State.Menu`, press → and assert the field moved
  **on the `ThemeProfile` that something on screen reads**. This fails today for rows 3-6, which is
  the point: land it red, then fix 2.4.
