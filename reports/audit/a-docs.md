# Audit — documentation currency (reviewer: `docs`)

Date: 4 Aug 2026. Scope: `HOW_TO_TEST.md`, `README.md`, `docs/brief-v3.md`,
`docs/o2jam-behaviour.md`, `docs/visual-direction.md`.

Method: every claim in each doc was checked against the current source. Verified facts used
below (all re-confirmed this session):

| Claim | Source of truth | Verified |
|---|---|---|
| 118 unit tests | `dotnet test tests/o2Tom.Core.Tests.csproj` | `Passed: 118, Failed: 0` |
| Boot goes to the profile picker | `Main.cs:614-624` | `_state = State.Profile` for interactive launches |
| Profiles are TOM / MIA / 2 PLAYER | `Main.cs:100-101` | `("tom","TOM"),("mia","MIA"),("duo","2 PLAYER")` |
| Studio has 11 rows, combo/judgement only | `Main.cs:915-923` `StudioRows` | see F3 |
| No `Key.N` handler exists anywhere | `grep -rn "Key\.N[^a-zA-Z]" client/src/Game/` | zero hits |
| Widths 3-7 with per-width fold | `Core/DuoChart.cs:26-31`, `Core/KeyLayout.cs:11-15` | Fold4/5/6 + FoldLane |
| Playfield is `Colors.Black` | `GameSession.cs:341` | pure #000, deliberate |
| Gauge is 14px, segmented, RIGHT of field | `GameSession.cs:42, 350-374` | `GaugeW = 14f` |
| Scroll scales with field height | `GameSession.cs:40` | `PxPerBeat => 130f * (_judgeY / ReferenceJudgeY)` |
| `songDirs` lives in the SHARED file | `Settings.cs:170, 283` | `user://o2tom_library.json`; `s.SongDirs = shared.SongDirs` |
| History is per profile | `Main.cs:546-547` | `history.jsonl` / `history_{profile}.jsonl` |
| 100 combo styles, 0-23 curated | `ComboStyles.cs:97-103` | "exactly 100 named styles" |
| No modifiers implemented | grep for Mirror/Random/Panic/rate | only a BMS `#RANDOM` parser warning |

Findings are ordered by how badly they mislead. F4, F10 and F11 are the "combo ruling" class:
docs that would send a future reviewer to *undo a deliberate decision*.

---

## F1 — HOW_TO_TEST never mentions the screen the game actually opens on
**File:** `HOW_TO_TEST.md:9` · **Impact: high · Risk: low**

`HOW_TO_TEST.md` opens with `## Song select`. The game does not. An interactive launch lands on
the profile picker — `Main.cs:614-624` routes everything except `--smoke`, `--scan-songs`,
`--autotest*`, `--shots*` and `--profile=` to `State.Profile`. The first thing on screen is
"WHO'S PLAYING?" with three cards, and it is also the only place outside Settings where the key
count is set (`Main.Options.cs:64-74`, ↑↓ on the highlighted card, clamped 3-7).

**Fix — insert this section immediately after the launch block, before `## Song select`:**

```markdown
## Who's playing — the opening screen

Every launch opens on the profile picker. Three cards: **TOM** · **MIA** · **2 PLAYER**.

- **←/→** choose · **Enter** play · **Esc** quit (at boot) or back (once signed in)
- **↑/↓** set that player's key count, 3-7, right on the card. The flash names the keys, not
  just the count, because widening MOVES the hands (`4 KEYS — D F J K`). The 2 PLAYER card
  refuses: those widths are set per match on the pre-match screen.
- Click a card to highlight it; click the highlighted card to play it.
- **P** from the song list reopens this screen to switch player mid-session.

Each profile has its own settings, favourites, theme and history. Audio calibration and the
song library are shared by the whole machine — one wizard run fixes everyone.
```

---

## F2 — the in-song key table advertises a key that does nothing, and gets Esc wrong
**File:** `HOW_TO_TEST.md:41-56` · **Impact: high · Risk: low**

Three separate errors in the table Tom reads at the keyboard:

1. **`N | hot-swap theme` is dead.** There is no `Key.N` case in `PlayingInput`
   (`Main.cs:1167-1262`) or anywhere else in `client/src/Game/`. Pressing N mid-song does nothing.
2. **`Esc | menu` is wrong and costly.** `Main.cs:1174-1187`: Esc from play → **pause**; Esc from
   pause → menu; Esc from a confirm/countdown overlay → back to pause. Someone who reads the table
   and hits Esc expecting to leave gets a pause overlay, presses Esc again, and *now* loses the run.
3. **Two live bindings are missing:** `[` / `]` cycle the combo style live (`Main.cs:1243-1256`,
   works paused too), and in 2-player **numpad −/+** drives player 2's scroll speed while `−/=`
   drives player 1's (`Main.cs:1216-1236`).

**Fix — replace the whole table (`HOW_TO_TEST.md:43-53`) with:**

```markdown
| Key | Action |
|---|---|
| your key row (see Key widths) | columns |
| = / − | scroll speed — player 1 in a race |
| numpad + / − | player 2's scroll speed (2-player only) |
| [ / ] | cycle the judgement/combo theme live, 100 styles |
| ↑ / ↓ | master volume |
| F2 | Theme Studio (live) |
| Ctrl | pause → Ctrl again = 3-2-1 resume |
| Esc | pause → Esc again = menu (backs out one level, never two) |
| R → Enter | restart (confirmed) |
| Enter (paused) | end song now, scored as-is |
```

and delete the `N | hot-swap theme` row. The pause card itself already lists the true actions
(`Main.cs:1642-1655`) — the doc should agree with it.

---

## F3 — the Theme Studio section describes a system that was deliberately removed
**File:** `HOW_TO_TEST.md:27-39` · **Impact: high · Risk: low**

The doc lists 14 studio rows — "All · Notes & bars · Sidebar & judge line · Effects · Judgement
art · Judgement style · Combo art · HUD panels · Background …" — and six themed packs
(neon/aurora/glass/minimal/ez2red/rgb) that recolour notes, the sidebar, the judge line and the
background.

The real studio is `Main.cs:915-923`, with the reason written directly above it:

```csharp
// The base UI is HARDCODED — a "theme" only changes the combo number + judgement words
// (ComboStyle), so the studio is a combo-style picker + layout sliders + presets.
"Judgement theme",
"Combo size", "Combo opacity", "Combo position", "Judgement position", "Judgement size",
"HUD scale",
"Reset", "Preset 1", "Preset 2", "Preset 3",
```

This is the dangerous kind of stale. Anyone reading HOW_TO_TEST as the spec will conclude the
studio has lost nine features and go and re-add lane/background/sidebar theming — the exact
thing the hardcoded base UI exists to prevent.

**Fix — replace lines 27-39 with:**

```markdown
## Theme Studio — F2

Opens in the **menu** (edits the DASHBOARD theme) or **in-song, live** (edits the IN-SONG
theme) — two fully independent profiles. ↑↓ row, ←→ change, Enter on an action row.

**The base UI is fixed on purpose and the studio cannot touch it.** Pitch-black lanes, the
hit line, note colours, the life gauge and the panel layout are hardcoded; a "theme" changes
only the **combo number and the judgement words**. This is a decision, not a gap.

| Row | What it does |
|---|---|
| Judgement theme | the combo/judgement style — 100 of them, `[` `]` cycles the same list in-song |
| Combo size / opacity / position | the big number |
| Judgement position / size | COOL · GOOD · BAD · MISS |
| HUD scale | the side readouts |
| Reset | this theme profile back to factory |
| Preset 1-3 | Enter saves the live profile into the slot; ←→ recalls it |
```

---

## F4 — `docs/visual-direction.md` contradicts five LOCKED decisions and calls itself an acceptance test
**File:** `docs/visual-direction.md` (whole file, esp. `:16`, `:42`, `:43`, `:65-80`)
**Impact: high · Risk: low**

This is the single most misleading file in the repo, because §6 is titled
"**PROHIBITIONS — the acceptance test. Check output line by line.**" A reviewer told to check
output line by line against it will file five bugs that are all deliberate:

| visual-direction says | The game does | Where |
|---|---|---|
| `:16` "never pure `#000`" | playfield is `Colors.Black` — pitch-black uniform lanes | `GameSession.cs:341` |
| `:42` gauge = "3px vertical bar against playfield's **LEFT** edge" | 14px **segmented** bar on the **RIGHT** | `GameSession.cs:42, 350-374` |
| `:78` "never skeuomorphic meters, LEDs" | the gauge is segmented on purpose | `GameSession.cs:370-375` |
| `:43` "Hands in `text`, thumb column in `signal`" | classic O2Jam white/blue/yellow, remapped per width | `SkinAssets.cs:105-128` |
| `:73` "no more than one accent hue" | hue-cycling accent, **pink for Mia**, green/amber/red gauge | `UiTokens.cs:145-155` |
| `:80` "never text with a different colour per character" | `Scheme.RainbowDigits` is a shipped, curated style | `ComboStyles.cs:109` |
| `:12` "Avoid: neon, chrome, glassmorphism" | "Neon Verdict", "Chrome Anthem" are curated entries | `ComboStyles.cs:106-107` |

The document is not worthless — the token palette (`client/tokens.json` matches §2.1 exactly),
the type scale, the 8px spacing and the motion durations are all live and correct. It needs a
scope statement, not deletion.

**Fix — insert this immediately under the title (`visual-direction.md:2`):**

```markdown
> **STATUS — read before using this as a checklist.** This is the art direction for the
> **chrome**: menus, settings, results, stats, the profile picker. It is *not* the spec for
> the playfield, and §6 is not an acceptance test for it.
>
> The playfield is LOCKED by owner ruling and overrides everything below:
> pitch-black uniform lanes (yes, pure `#000`) · no lane backlight · hue-cycling accent, pink
> for Mia · classic O2Jam note colours by width · hold notes one continuous colour · the life
> gauge is a **segmented bar to the RIGHT of the field** · hit structure = bright 4px line,
> 6px gap, recessed console · notes vanish at the line.
>
> The judgement/combo art is a 100-style gallery (`ComboStyles.cs`) chosen by the player.
> Its glows, outlines, 3D looks and per-digit rainbow are sanctioned there and only there.
>
> *Reviewers: do not "fix" the items in this box. Same precedent as the combo ruling in
> `o2jam-behaviour.md` §3.1 — two lanes implemented that one because a doc line invited them to.*
```

Then retitle §6 to `## 6. PROHIBITIONS — for the chrome (menus, settings, results, stats)` and
strike the "Skeuomorphic meters, LEDs" and "one accent hue" bullets, which the LOCKED playfield
contradicts outright.

---

## F5 — 2-player is completely absent from the file the owner uses
**File:** `HOW_TO_TEST.md` (no section exists) · **Impact: high · Risk: low**

Half the intended audience is Mia, and the mode she plays with her dad has zero coverage: no
mention of how to enter it, the pre-match screen (`Main.Duo.cs:106-149`), the numpad routing, the
head-to-head record on the profile card (`Main.Duo.cs:266`), or that her side is auto-thinned
(`DuoChart.Thin`). Every one of those is a "how do I even start this" question.

**Fix — add a new section after `## Song select`:**

```markdown
## 2 player

Pick **2 PLAYER** on the opening screen (or press **P** in the list). Choose a song, press
Enter, and the pre-match screen opens — both players set themselves up at once:

| | Player 1 (grown-up) | Player 2 |
|---|---|---|
| pick your box | Tab / ↑↓ off the end | numpad **8 / 2** |
| change the value | **←/→** (Shift = ±5) | numpad **4 / 6** |
| fields | difficulty level 1-60 · keys 3-7 | same |

**Backspace** puts player 1's level back to the chart as written · **Enter** starts ·
**Esc** cancels and undoes every change including the key counts.

In the race: **player 1 plays their own key row, player 2 is on the numpad at every width** —
that is what guarantees the two layouts can never collide. Numpad **+/−** is player 2's scroll
speed; **−/=** is player 1's. Player 2's chart is folded to their width and thinned, so a
6-year-old on 3 keys and a grown-up on 7 can race the same song fairly. The running
head-to-head record shows on the 2 PLAYER card.
```

---

## F6 — key widths 3-7 and half the menu keys are undocumented
**File:** `HOW_TO_TEST.md:9-25, 45` · **Impact: high · Risk: low**

The in-song table lists only `S D F Space J K L`. `Core/KeyLayout.cs:11-15` ships five layouts
and they are **not** prefixes of each other — at 6 keys the thumb note lands on J, at 4 on K
(`SkinAssets.cs:118-121`). A player who drops to 5 keys has no way to learn the row from the docs.

The song-select section is also missing, all verified in `Main.Menu.cs:855-960`: **O** sort /
**Shift+O** reverse · **Shift+letter** jump to title · **P** switch player · **F1** settings ·
**F8** offset wizard (Tom only — `Main.Menu.cs:869-873`) · **Home/End** · **PgUp/PgDn** ·
**Ctrl+PgUp/PgDn** = 10% of the library · a fourth **CUSTOM** tab where `−/=` nudge the level
(`Main.Menu.cs:671-676, 896-901`) · the whole UI is clickable and the wheel scrolls
(`Main.cs:768-793`). And for Mia, bare **A B E G V** do nothing at all by design
(`Main.Menu.cs:838-840`) — worth a line so it does not read as breakage.

**Fix — add after the `## Who's playing` section:**

```markdown
## Key widths

Any song plays at any width; the chart folds down to fit. Set it on the profile card (↑↓) or
in Settings (F1 → Keys). The rows are hand-tuned, not a prefix of the 7-key row — the gold
thumb note moves.

| Keys | Row |
|---|---|
| 7 | S D F **Space** J K L |
| 6 | S D F J K L |
| 5 | S D **Space** J K |
| 4 | D F J K |
| 3 | J K L |

**Mia's 3 keys are numpad 4 5 6**, and player 2 in a race is on the numpad at every width.
Folding merges columns: a chord landing on one lane keeps the first arrival, and a note inside
an active hold is dropped, so every width is physically playable. Personal bests are kept per
width — a 3-key run never overwrites a 7-key one.
```

and extend the song-select list with the keys above. Add one line to the bottom of that section:

```markdown
- Mouse works everywhere: click a row to select, click again to play; the wheel scrolls
  whichever list is on screen.
- In **Mia's** profile the bare letters **A B E G V** are deliberately inert (autoplay, judge
  mode, endless, gauge, favourites-only). Everything else — including Ctrl+F — is hers.
```

---

## F7 — every validation number in both docs is stale, and half the self-tests are unlisted
**Files:** `HOW_TO_TEST.md:71-74`, `README.md:35-36` · **Impact: med · Risk: low**

`HOW_TO_TEST.md:73` claims 83 tests; `README.md:35` claims "Validation build 3: 69/69". The real
figure is **118** (run this session, `Failed: 0`). A stale count is not cosmetic: it is the only
signal that would catch a test project that silently stopped discovering a file — "118 passed"
against a doc that says 83 reads as success either way.

The section also omits `--autotest-duo`, `--autotest-input`, `--shots`, `--shots-duo`,
`--shots-styles`, `--profile=NAME`, the `--` separator that Godot requires before any of them,
and the DUPLICATE-frame rule that decides whether a screenshot run is evidence at all.

**Fix — replace `HOW_TO_TEST.md:71-74` with:**

```markdown
## Validation (kept green continuously)

    dotnet test tests/o2Tom.Core.Tests.csproj      # 118 tests, all green

Godot self-tests need a bare `--` before the flag or Godot eats it:

    Godot_..._console.exe --path client -- --smoke          # headless engine smoke
    ...                                  -- --scan-songs    # convert every OJN difficulty found
    ...                                  -- --autotest      # windowed, library chart, autoplay
    ...                                  -- --autotest-ojn  # windowed, keysound OJN song
    ...                                  -- --autotest-duo  # headless 2-player, both input paths
    ...                                  -- --autotest-input# headless: every menu key the footer claims

Screenshot tours write to `reports/shots/` (and `reports/style_shots/`):

    -- --shots            every screen and theme        -- --shots-duo   profile + live 2-player
    -- --shots-styles=0-23   the curated combo styles   -- --profile=mia --shots   Mia's build

A tour prints **DUPLICATE** if a frame did not advance. If you see it, the run proved nothing —
re-run before trusting the pixels.
```

Then fix `README.md:35-36` to `**To try it:** see HOW_TO_TEST.md. 118/118 unit tests, headless
smoke PASS, `--autotest-duo` and `--autotest-input` PASS, windowed autotests all-COOL.`

---

## F8 — the doc tells you to add your music to a file the game overwrites
**File:** `HOW_TO_TEST.md:68-69` · **Impact: high · Risk: low**

"Songs live in `songs\` + any folder listed in settings `songDirs`." That was true; it no longer
is. `songDirs` moved to the machine-wide file (`Settings.cs:170`):

```csharp
private static string SharedPath => ProjectSettings.GlobalizePath("user://o2tom_library.json");
```

and `Load()` unconditionally overwrites the per-profile value with it (`Settings.cs:282-283`):

```csharp
SharedState shared = LoadShared(s);
s.SongDirs = shared.SongDirs;
```

`SeedShared` only adopts a profile's folders on **first run**, when no shared file exists. So
following the doc today — editing `o2tom_settings.json` — silently does nothing, and the edit is
erased on the next save. This is the highest-frequency thing Tom does to this game outside
playing it, and the doc points at the wrong file.

**Fix — replace `HOW_TO_TEST.md:68-69` with:**

```markdown
- **Adding music.** Song folders are MACHINE-WIDE, shared by every profile. Add them to
  `songDirs` in `%APPDATA%\Godot\app_userdata\o2Tom\o2tom_library.json`, then **F5** in the
  song list. Editing `songDirs` in a per-profile `o2tom_settings*.json` does nothing — the
  shared file overwrites it on load.
- `o2tom_library.json` also holds the audio calibration, for the same reason: latency belongs
  to the machine, not the player. Only Tom's profile may write it (F8 / Settings → Offset
  wizard); the other profiles read it and show "set by Tom".
- Per profile: `o2tom_settings.json` (Tom), `o2tom_settings_mia.json`,
  `o2tom_settings_duo.json`; history in `history.jsonl`, `history_mia.jsonl`,
  `history_duo.jsonl`. Same folder.
```

---

## F9 — the analytics command silently only ever looks at Tom
**Files:** `HOW_TO_TEST.md:65`, `charter/analyze_history.py:71` · **Impact: med · Risk: low**

The doc says `python charter\analyze_history.py` gives a "deep report + regenerates targeted
`[TRAINING]` drills". The script hardcodes one filename (`charter/analyze_history.py:70-71`):

```python
def load_history(user_dir: Path) -> list[dict]:
    path = user_dir / "history.jsonl"
```

`history.jsonl` is Tom's file only (`Main.cs:546-547`). `--user-dir` changes the *directory*, so
there is no argument that reaches `history_mia.jsonl` or `history_duo.jsonl`. Mia can play for a
month and the analyser will report she has never played, with no error — it prints "play some
songs first". `charter/` has no tests and no `mypy` config, so nothing else would catch this.

**Fix — two lines, both cheap:**

1. `charter/analyze_history.py` — add a profile argument:
   ```python
   parser.add_argument("--profile", default="tom",
                       help="tom | mia | duo — history file to read")
   ...
   name = "history.jsonl" if args.profile == "tom" else f"history_{args.profile}.jsonl"
   ```
   and thread `name` into `load_history`.
2. `HOW_TO_TEST.md:65` →
   ```markdown
   - `python charter\analyze_history.py` — deep report + regenerated `[TRAINING]` drills.
     Reads **Tom's** history by default; `--profile mia` / `--profile duo` for the others.
   ```

---

## F10 — the fidelity contract has no entry for key-width folding
**File:** `docs/o2jam-behaviour.md` §7 · **Impact: high · Risk: low**

`o2jam-behaviour.md` is explicitly "the spec the o2Tom client implements against", and §7 is the
table of every place o2Tom deviates from open2jam. Folding is the largest deviation in the game
and it is not there. What actually happens (`Core/DuoChart.cs:96-116`):

- chord members that collapse onto one lane **keep the first arrival and drop the rest**;
- a note landing inside an active hold on its lane is **dropped**;
- Mia's side is thinned again to one note at a time with a 350 ms floor (`DuoChart.Thin`);
- the folds are hand-tuned per width, not arithmetic — `Fold6 = {0,1,2,2,3,4,5}` puts the thumb
  on F rather than squeezing evenly, because the even squeeze merged columns 0 and 1 and quietly
  ate every 0+1 chord at the width closest to the real layout.

A reviewer holding §7 sees a chart losing notes and files it as a fold bug. It is the design.

**Fix — add a row to the §7 table:**

| Topic | Source behaviour | o2Tom decision |
|---|---|---|
| Key widths | 7K only | **3-7 supported.** Charts fold 7→N per hand-tuned map (`DuoChart.Fold4/5/6`). A chord collapsing onto one lane keeps the first arrival; a note inside an active hold on its lane is dropped. Deterministic. Judgement, gauge, score and jam are untouched — only the note set changes. |

**and add a §8:**

```markdown
## 8. o2Tom-only mechanics (no open2jam counterpart)

These have no fidelity question to answer — open2jam has nothing to compare against. Recorded
here so they are not mistaken for drift.

1. **Key widths 3-7.** See §7. Personal bests are keyed by (title, difficulty, width) —
   `RunSummary.KeyOf` — so a 3-key fold can never own a 7-key record.
2. **Kid thinning.** `DuoChart.Thin` reduces a folded chart to one note at a time, ≥350 ms
   apart, holds preferred, chords resolved onto the least-recently-played lane. Deterministic.
3. **2-player, one keyboard.** Two independent `JudgeEngine`s, one clock. Player 2 is
   numpad-only at every width, which is what makes collision impossible. Both sides show the
   FULL combo count — §3.1 is a *display* ruling and the two counters sit side by side.
4. **Mia's gauge defaults to Practice** (`Settings.ApplyMiaDefaults`) — she cannot fail. This
   is a profile default, not a change to the gauge rates in §3.4.
5. **Scroll rate scales with field height** — `PxPerBeat = 130 * (judgeY / referenceJudgeY)`,
   so lead TIME is constant at any window size. Not open2jam's model, and deliberately not
   pixels-per-second.
```

---

## F11 — the governing brief says three shipped features are out of scope
**File:** `docs/brief-v3.md:19, 37, 240, 160-168` · **Impact: high · Risk: low**

`README.md:6` calls brief-v3 "the governing project brief". It currently governs a different game:

- `:19` — cut list: "Course mode and alternative key modes — **7K only**". Widths 3-7 shipped.
- `:17` — cut list: "Multiplayer / room design". Local 2-player shipped.
- `:37` — "A **single-player**, offline 7-key falling-note game."
- `:240` — Deferred: "Additional key modes — keep the generator key-count-parametric".
- `:160-168` — §5.2 promises xMod *and* cMod ("fixed pixels-per-second… essential"). Neither
  exists; the shipped model is beat-scroll scaled to field height (`GameSession.cs:40`), which is
  a third thing and is LOCKED. §5.1's mod table (mirror/random/panic/no-LN/lane cover) and the
  rate modifier are entirely unimplemented — grep finds no Mirror, Random, Panic or rate code
  outside a BMS `#RANDOM` parser warning.

A reviewer handed "the governing brief" would flag key widths and 2-player as scope creep to
remove, and would "fix" hi-speed into pixels-per-second — breaking the LOCKED constant-lead-time
rule in the process.

**Fix — add a `## 0.1 What changed since v3 was written` block right after §0
(`brief-v3.md:33`):**

```markdown
## 0.1 Amendments — owner rulings after v3 was written

v3 below is kept for its reasoning. Where it disagrees with this block, this block wins.

| v3 said | Now |
|---|---|
| §0/§1/§8 — 7K only, extra key modes deferred | **Widths 3-7 shipped.** Charts fold per width; see `o2jam-behaviour.md` §7-8. |
| §0 — multiplayer cut | **Local 2-player shipped** (one keyboard, player 2 on the numpad). Networked play is still cut. |
| §1 — "single-player" | Two players, two profiles (Tom, Mia) plus a shared 2-player profile. |
| §5.2 — both xMod and cMod | **Neither.** Scroll is beat-relative, scaled to field height, so lead TIME is constant at any window size. LOCKED — do not convert it to pixels-per-second. |
| §5.1 — mirror/random/panic/no-LN/lane cover, rate mod | **Not built.** Hi-speed only. Still wanted; nothing depends on them. |
| §5.4 / visual scope | The base playfield is HARDCODED (pitch-black lanes, fixed gauge and hit line). A "theme" changes only the combo number and judgement words. See `visual-direction.md`'s status box. |

Two players, one machine, no release. Anything that makes the game harder for a six-year-old to
sit down in front of loses to anything that makes it easier.
```

---

## F12 — README's layout and milestone table describe a smaller project
**File:** `README.md:12-19, 23-36` · **Impact: low · Risk: low**

- `:13` — "charter/ Python. Offline chart generation (audio → charts)." `charter/` now also holds
  the similarity index, skin generation, Mia's art generator, the OJN/OJM format reader and the
  history analyser. It has **no tests and no `mypy` config** — `brief-v3.md:255` promises
  "Python: type hints throughout, `mypy --strict`", and there is no `mypy.ini`, `setup.cfg` or
  `pyproject.toml` anywhere in the repo.
- `:23-33` — the milestone table predates profiles, 2-player, key widths, the 100-style gallery,
  the stats screen, mouse support and the whole self-test harness. M4 still reads "playable".
- `:35` — "Validation build 3: 69/69 unit tests" (see F7).
- The layout block omits `tests/`, `reports/`, `library/`, `songs/`.

**Fix:** update the layout block to include `tests/` (118 xunit tests over `client/src/Core`),
`reports/` (audits + `shots/` screenshots), `songs/` and `library/`; annotate charter as
"Python, **untested** — chart generation, OJN/OJM, similarity index, skins, history analysis";
change M4's status to "**shipped**: widths 3-7, profiles (Tom/Mia/2-player), local 2-player,
mouse, 100-style judgement gallery, stats screen, self-test + screenshot harness"; and either
add a `mypy.ini` or strike the `mypy --strict` line from `brief-v3.md:255` so the conventions
list stops describing a gate that does not exist.
