# b — first five minutes: cold launch, sitting down, coming back

Designer pass on **onboarding and returning**, not tutorial. Two players, one machine. Everything below
was read in the source and, where marked MEASURED, confirmed against `reports/shots/menu.png`,
`reports/shots/profile.png`, the real user data dir, or a timed run.

Scope read: `Main.cs` (`_Ready`, state machine, profile helpers), `Main.Options.cs` (`SelectProfile`,
`ProfileInput`, `DrawProfile`, settings rows), `Main.Menu.cs` (`BuildMenu`, `SortView`, `SlotFor`,
`MenuInput`, `DrawMenu`, footers), `Main.Duo.cs` (level screen, race history), `Main.Results.cs`,
`Settings.cs`, `Core/PlayLog.cs`, `charter/analyze_history.py`.

---

## What the two cold-launch paths actually look like today

**Tom, back after a week.** Window opens on the profile picker. `_profileSel` is a plain `int` field
(`Main.cs:105`) and `_Ready`'s interactive branch (`Main.cs:663-668`) never assigns it, so the cursor is
on card 0 = TOM. Enter → `SelectProfile("tom")` → `BuildMenu()` → `_menuIndex = 0`,
`_sortMode = 0` (title), `_sortDesc = false` (`Main.Options.cs:42-44`). He is looking at row 1 of 722,
alphabetically. Nothing on the screen references anything he has ever played. The route to "what was I
working on" is `O` five times to reach the `recent` sort — and because `_sortDesc` was just set `false`,
`recent` orders **ascending**, i.e. `DateTime.MinValue` first, so all ~700 never-played songs come first
and his last session is at the very bottom (`Main.Menu.cs:394`, `SortView.Order`). So: `O O O O O` then
`Shift+O`, and only if he remembers the order of `SortNames`.

**Mia, alone.** Same picker, cursor on TOM. Her whole UI teaches one verb — her menu footer is
`↑↓ pick / ←→ easy/normal/hard / Enter play / Esc back` and her results screen's biggest control is
PLAY AGAIN. If she presses Enter at the picker she is in **Tom's** profile: 7 keys on `S D F SPACE J K L`,
survival gauge that can fail her, HX charts, the diagnostic results screen, and none of the kid-proofing.
If she gets to her own card, her library opens on the four rows in the screenshot below.

**MEASURED** (`reports/shots/menu.png`, Mia's profile): rows 1-4 of her 722-song library are
`[TRAINING] Drill: Chords (tom)`, `Drill: Keys Space+K (tom)`, `Drill: LN releases (tom)`,
`Drill: Precision (tom)` — no cover art, level 0, her dad's name in the title. Cause: `BuildMenu` loads
`res://charts/training/*.o2t.json` into the ordinary song list (`Main.Menu.cs:154-179`), all four are
rated 0 (verified in the JSON), and Mia's profile sorts `level` ascending (`Main.Options.cs:43`).
Zero beats every real song. The same four files sort to the **bottom** of Tom's 722-row A-Z list, because
`[` (0x5B) is above `Z` under `StringComparer.OrdinalIgnoreCase` — so the training packs Tom asked for in
the first place are the one thing in the game neither of them can find.

**Together.** Duo is in good shape by comparison: the picker card already carries
`2 races · TOM 2 – 0 MIA` (`Main.Duo.cs`, `DuoRecordLine`), and the pre-match level screen is genuinely
well built. The gap is that the handicap — the entire point of the mode — is re-derived from the song's
own rating on every new song (`OpenDuoLevels`, `Main.Duo.cs:66-75`) even though `races_duo.jsonl` already
stores `p1Level/p2Level/p1Keys/p2Keys/winner` per race.

---

## Checked and dropped (not proposed)

- **"Loading your library" state.** Suspected a multi-second freeze on `SelectProfile → BuildMenu` over
  714 OJN headers. MEASURED: full headless boot + library scan + smoke = **0.50 s**. Not a problem.
- **Letter-jump, scroll thumb, selection-preserving re-filter, sort-key column, honest HX fallback.**
  All already implemented (`Main.Menu.cs` `JumpToLetter`, list thumb, `ApplyFilter`'s `keep`, the `cell`
  switch, the `fellBack` level row). `reports/audit/library-ux.md` proposed these; they landed.
- **"Recent" data on the menu.** Already there: `recent` sort, the `AgeLabel` column, `plays` and `best`
  in the detail pane, and the `●` played-marker per width. The data is surfaced; only the *position*
  isn't — that is proposal 2, and it deliberately adds no new numbers.
- **Empty-library first run.** With no `songDirs` the menu prints `no songs match — Esc clears filters`
  with no filters set, and there is no in-game way to add a folder (`OptionRows`, `Main.cs:1601`, has no
  song-folder row). Real, but it cannot happen to these two on this machine — `o2tom_library.json` is
  populated, `SaveShared` already refuses to overwrite a non-empty list with an empty one, and nothing
  here makes an ordinary evening better. Left out on the brief's own rule.

---

## Proposals

### 1. The boot picker remembers who played last
**For:** both · **Effort:** small · **Risk:** low

The picker always opens on TOM. It has no memory of anything. For Mia that is worse than neutral: the
one key her entire UI teaches (Enter) drops her into her dad's profile — 7 keys she can't reach,
a gauge she can fail on, and the kid-proofing off. For Tom it is one extra press every launch.

Persist `lastProfile` (and the timestamp) in the **shared** family file `user://o2tom_library.json`.
That file is already loaded before any profile is chosen, already atomically written, and already the
home for machine-wide state (`Settings.SharedState`, `Settings.cs:167-175`) — so it needs no new file and
no new save path. `_Ready`'s interactive branch sets `_profileSel` from it; `SelectProfile` writes it.
On the boot gate only, print a micro line under the remembered card: `LAST PLAYED · 2 DAYS AGO`, reusing
`AgeLabel` (`Main.Menu.cs:1088`). The existing `CURRENT` tick is a mid-session marker and stays as is.

- `client/src/Game/Settings.cs` — two fields on `SharedState`, written by `SaveShared`
- `client/src/Game/Main.cs` — `_Ready` interactive branch sets `_profileSel`
- `client/src/Game/Main.Options.cs` — `SelectProfile` records it; `DrawProfile` draws the line

---

### 2. Land on the song you last played, and say so in one line
**For:** tom · **Effort:** medium · **Risk:** low

Tom's menu opens on `_menuIndex = 0` of a 722-row alphabetical list with no reference to his own history.
The only route back to last week is `O`×5 then `Shift+O`, because `recent` sorts ascending after a
profile switch and puts every unplayed song first.

`LoadBests()` already reads the whole history and computes `LastPlayed` per `title|diff|NK`
(`Main.Menu.cs:330-352`). After `BuildMenu()` in `SelectProfile`, walk `_songs`, take the slot with the
newest `LastPlayed` at the current key width, set `_diffFilter` to that slot's difficulty so the row
plays the *same chart*, `ApplyFilter()`, then `_menuIndex = _filtered.IndexOf(entry)`. No history → index
0, exactly as today. Above the list, where the counts line already lives (`Main.Menu.cs:1249-1256`),
print one muted line built from data already in `_bests`:

`LAST SESSION · 3 DAYS AGO · GARGOYLE HX · 4 RUNS · BEST 94.2%`

No new screen, no new numbers, no new key. One decision to make deliberately: the 700 ms dwell preview
will fire on that song, so the game starts humming what he was grinding. That reads as intent, but it is
a behaviour change and should be Tom's call.

- `client/src/Game/Main.Menu.cs` — a `SelectLastPlayed()` helper beside `LoadBests`; the caption in `DrawMenu`
- `client/src/Game/Main.Options.cs` — `SelectProfile` calls it after `BuildMenu()`

---

### 3. Training drills belong to the player who earned them, and to a place you can reach
**For:** both · **Effort:** small · **Risk:** low

MEASURED: the four drills are rows 1-4 of Mia's library and the last four rows of Tom's. They are named
`Drill: LN releases (tom)` — a filename, addressed to a diagnostic, in the top slot of a six-year-old's
song list. And Tom, who asked for training packs in the first place, has to press `End` on 722 rows to
find them, with nothing telling him they were regenerated.

Two small changes, both reusing machinery that exists:

1. **Scope them to their owner.** `analyze_history.py` already writes one set per profile with the
   profile in the filename (`drill_chords_tom.o2t.json`). `BuildMenu` should parse that suffix and skip
   drills belonging to another profile. Mia stops seeing Tom's drills; when she has her own, she sees
   only hers.
2. **Give them a genre.** Add a `Genre` field to `SongEntry` and have `GenreOf` (`Main.Menu.cs:434`)
   return it before falling back to `CoverSource?.Genre`. Set it to `TRAINING` for drill entries. `Tab`
   already cycles the distinct genres (`CycleGenre`, `Main.Menu.cs:504-512`) and the live-flags line
   already prints `GENRE TRAINING` in signal amber, so Tom gets a one-key "show me my drills" view and a
   one-key way out, with zero new UI and zero new keys. Mia never sees the genre because she has no
   drills to create it.

- `client/src/Game/Main.Menu.cs` — `SongEntry.Genre`, the drill loop in `BuildMenu`, `GenreOf`

---

### 4. Mia can star songs but can never see her stars
**For:** mia · **Effort:** small · **Risk:** low

`F` (favourite) passes the kid denylist and works for her — `Favorites` is per-profile, so the stars are
genuinely hers. `V` (favourites-only view) is **on** the denylist (`Main.Menu.cs:867-869`), and neither
key is on her footer (`KidFooter`, `Main.Menu.cs:1510`). So favouriting is write-only: she can mark the
song with the cat on it and then has to scroll 722 rows to find it again, forever. She has no shelf.

The stated reason `V` was denied is sound — "hides all 718 songs behind an empty favourites list". Guard
that case instead of removing the feature: in the `V` handler, if turning the filter *on* while
`_favKeys.Count == 0`, `Flash("PRESS F TO STAR A SONG FIRST")` and don't toggle. Then drop `V` from the
denylist and put both keys on her footer in her words:
`↑↓ pick · ←→ easy/normal/hard · F star · V my songs · Enter play · Esc back`.
The tab strip and the amber `FAVOURITES` flag already tell her where she is, and `Esc` already clears
every list modifier (`MenuEscape`), so she cannot get stuck.

After one evening with Dad she has five starred songs and reaches them in one key. That is the whole
"can she sit down alone" problem, solved with the machinery already built.

- `client/src/Game/Main.Menu.cs` — the denylist line, the `V` case, `KidFooter`

---

### 5. The profile cards don't say which keys you press
**For:** both · **Effort:** small · **Risk:** low

Mia's card reads `3 keys · arrows to change`. It does not say *which three*. She plays the **numpad** at
every width (`ActiveLayout`, `Main.cs:40-41`) — the one thing about her setup that is non-obvious — and
the only ways to learn it are pressing ↑/↓ (which *changes* her width to show a `Flash`) or starting a
song and reading the hint under the console. The duo card gets this right already:
`you: NUMPAD 4 5 6` (`Main.Options.cs:141-143`).

Print the same thing on the solo cards, from the same pre-rendered tables: `3 keys · NUMPAD 4 5 6` for
Mia, `7 keys · S D F SPACE J K L` for Tom. `NumpadText`/`LayoutText` already exist and are pre-computed
(`Main.cs:77-80`), and the blurb block already handles a variable number of lines. At 220 px card width
the 7-key string will need `UiTokens.Micro` and its own line — the duo card already proves the pattern.

- `client/src/Game/Main.Options.cs` — the `blurb` array in `DrawProfile`

---

### 6. The duo level screen forgets the handicap that worked last night
**For:** both · **Effort:** medium · **Risk:** low-med

2-player exists so a six-year-old can genuinely beat her dad, and the handicap — his level vs hers — is
the mechanism that makes that true. `OpenDuoLevels` re-seeds player 1 to the song's own rating on every
new song and clamps player 2 into range (`Main.Duo.cs:66-75`). So every song, they tune the handicap from
scratch, mid-evening, by arrowing two number boxes. Meanwhile `races_duo.jsonl` already stores
`P1Level`, `P2Level`, `P1Keys`, `P2Keys`, both accuracies and the winner for every race
(`Core/PlayLog.cs:88-123`), and `LoadDuoRaces()`/`DuoRaces()` already load and cache it.

When there is a previous race on **this chart key**, seed both boxes from it instead of from the rating,
and print one line under the boxes beside the existing `this song is written at level N`:

`LAST TIME · TOM 30 / MIA 5 · MIA WON 91.4% – 88.0%`

`Backspace` already means "back to as written" and stays the escape hatch. `Esc` already restores
`_duoLevelSnapshot`, so seeding must be captured **into** that snapshot, not around it — that is the one
place this can go wrong and the reason this is medium rather than small.

- `client/src/Game/Main.Duo.cs` — a `LastRaceOn(chartKey)` lookup over the cached races; seeding in
  `OpenDuoLevels`; the caption in `DrawDuoLevels`

---

### 7. The thing that makes songs playable for Mia only works when her dad is sitting next to her
**For:** mia · **Effort:** medium · **Risk:** med

In duo, Mia's notechart is **regenerated** at her own level — level 3 of a song Tom plays at 30
(`BuildDuoCharts` → `ChartRemixer.Remix`, `Main.Duo.cs:16-48`). Alone, she gets none of that. Her tabs
are EASY / NORMAL / HARD, which are O2Jam's EX / NX / HX relabelled (`KidTabs`, `Main.Menu.cs:702`), and
on a real O2Jam library "EX" routinely means level 15-20. `TabCount` is 3 for her, so she has no CUSTOM
tab. Her list is sorted level-ascending, so the *top* of her library is genuinely playable — but the
moment she picks the song with the picture she likes, "EASY" is a lie and she drowns.

The plumbing already exists and is already reachable: `C` is **not** on her denylist, so she can open the
`custom level 1–60` modal and type a number — an expert affordance, in expert words, not on her footer.
`DiffSlot.CustomLevel` is honoured on load (`Main.cs:1136-1141`) and `SlotFor`'s CUSTOM branch already
builds exactly the slot needed (`Main.Menu.cs:722-742`).

Give her a persistent setting in her own words instead. Her settings screen is already four relabelled
rows (`KidOptionRows`, `Main.cs:1610`) — add a fifth: **"How hard the songs are"**, valued `very gentle /
gentle / normal / like Daddy's`, mapping to a ceiling level. `SlotFor` then applies the same remix the
CUSTOM tab does whenever the chosen chart is an OJN above her ceiling, and leaves it alone otherwise.
Nothing about judgement, scoring or her three tabs changes; the tabs keep meaning the song's own EX/NX/HX
and the ceiling caps the result.

Honest about the risk: this changes what Enter plays for her on most of the library, it must be inert for
every other profile, and it needs a visible signal on the row or detail pane so it is never a silent
substitution (the `fellBack` level row is the existing precedent for saying so out loud).

- `client/src/Game/Main.cs` — `KidOptionRows`
- `client/src/Game/Main.Options.cs` — `OptionValue` / `OptionAdjust` cases
- `client/src/Game/Settings.cs` — one persisted int
- `client/src/Game/Main.Menu.cs` — `SlotFor` ceiling branch + the "this is remixed" signal

---

## If only two get built

**1** (picker remembers) and **4** (Mia's shelf) are the two that change an ordinary evening, and both
are small and certain. **2** is the one Tom will feel every time he comes back.
