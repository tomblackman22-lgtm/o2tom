# o2Tom — player guide

Updated 10 Dec 2026.

> **Reading this without having played the game?** It is a reference for someone sitting at the
> keyboard, so it is dense with key names and assumes the screen is in front of you.
> [README.md](README.md) explains what the game is and defines the vocabulary — *chart*, *lane*,
> *width*, *keysound*, *jam*, *pill*, *gauge*, *BGM*, *COOL/GOOD/BAD/MISS* — and is the better
> starting point. From roughly the "Self-tests" heading onward this document is maintenance notes
> rather than a player's guide.

Launch:

```bash
& "$env:LOCALAPPDATA\Programs\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64.exe" --path .\client
```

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

## Key widths

Any song plays at any width; the chart folds down to fit. Set it on the profile card (↑↓) or
in Settings (F1 → Keys). The rows are hand-tuned, not a prefix of the 7-key row — the gold
thumb note moves. (At 7 and 5 keys the middle lane is **Space**, played with the thumb and drawn
gold to mark it out; 6, 4 and 3 keys have no thumb lane at all. So widening is not "add a key to
the end" — it moves the hands.)

| Keys | Row |
|---|---|
| 7 | S D F **Space** J K L |
| 6 | S D F J K L |
| 5 | S D **Space** J K |
| 4 | D F J K |
| 3 | J K L |

**Mia plays on the NUMPAD at every width** — 3K is numpad 4 5 6, growing outward to 0 1 2 3 4 5 6
at 7K — and so does player 2 in a race. She never moves to the letter row; the table above is
Tom's (and player 1's) layout only.
Folding merges columns: a chord landing on one lane keeps the first arrival, and a note inside
an active hold is dropped, so every width is physically playable. Personal bests are kept per
width — a 3-key run never overwrites a 7-key one.

## Song select

- One row per song; **←/→** sets the global difficulty (EX/NX/HX — O2Jam's easy, normal and hard) and the list re-labels. A
  fourth **CUSTOM** tab plays any song at a level you pick: **Enter** (or a click) on the row
  opens a box asking for the level, pre-filled with the song's own hardest chart — so Enter
  again is "same as HARD", and typing over it is the choice. It remembers what you typed, and
  **−/=** nudge it from there. Mia's list has exactly three tabs (EASY/NORMAL/HARD); the **C**
  dialog is still hers, and it opens the same pre-filled box.
- **Ctrl+F** (or `/`) search · **Tab** genre filter · **F** ★favourite · **V** favourites-only.
- **O** sort · **Shift+O** reverse · **Shift+letter** jump to the next title starting with it.
- **Home/End** ends of the list · **PgUp/PgDn** a screenful · **Ctrl+PgUp/PgDn** 10% of the library.
- **S** similar songs — re-sorts the list by similarity to the selected song. If the offline
  audio index exists (see Analytics) it ranks by how songs actually **sound**; otherwise by
  genre/BPM/level metadata. The header chip says which. S again clears.
- **C** custom difficulty on any O2Jam song: type a level 1–60, Enter — an on-the-fly remix
  (harder = sounds from the song's own BGM — the backing parts that play themselves — promoted
  into notes you must play; easier = notes demoted into those backing parts). Tracked separately in history as e.g. `Desire|C35`.
- **E** endless mode — the song loops with a 2 s countdown after it ends; every loop is
  recorded.
- **Dwell ~0.7 s** on a song to hear a preview (loads in the background — no stutter, and the
  recently hovered songs are cached for instant re-hover). Cover art, BPM, length, genre in the
  side panel; ● = played, with best grade (plus **FC**, full combo, once the chart has been cleared clean),
  accuracy, max combo and play count on the selected row — all at the current key width.
- **A** autoplay (watch mode — never recorded in stats) · **B** judge beat/ms · **G** gauge
  survival/classic/practice · **F5** rescan songs.
- **P** switch player · **T** stats · **F1** settings · **F8** offset wizard (Tom only — the
  wizard writes the machine-wide calibration, so the other profiles are told "Tom sets this up").
- Mouse works everywhere: click a row to select, click again to play; the wheel scrolls
  whichever list is on screen.
- In **Mia's** profile the bare letters **A B E G V** are deliberately inert (autoplay, judge
  mode, endless, gauge, favourites-only). Everything else — including Ctrl+F — is hers.
- In the **2 PLAYER** profile **E** (endless) and **G** (gauge) do nothing and are absent from
  Settings: a race is always on the practice gauge and never endless, so offering the switches
  would be offering a lie.

## 2 player

Pick **2 PLAYER** on the opening screen (or press **P** in the list). Choose a song, press
Enter, and the pre-match screen opens — both players set themselves up at once:

| | Player 1 (grown-up) | Player 2 |
|---|---|---|
| pick your box | Tab / ↑↓ off the end | numpad **8 / 2** |
| change the value | **←/→** (Shift = ±5) | numpad **4 / 6** |
| fields | difficulty level 1-60 · keys 3-7 | same |

**Backspace** puts player 1's level back to the chart as written · **Enter** opens the ready
gate · **Esc** cancels and undoes every change including the key counts.

At the **ready gate** each player presses any of their own keys to light their plate — nothing is
judged, and the song does not start until both plates are lit (a 20-second failsafe starts it
anyway and says so). Then the usual 3-2-1. **Esc** at the gate backs out to the song list.

In the race: **player 1 plays their own key row, player 2 is on the numpad at every width** —
that is what guarantees the two layouts can never collide. Numpad **+/−** is player 2's scroll
speed; **−/=** is player 1's. Player 2's chart is folded to their width and thinned, so a
6-year-old on 3 keys and a grown-up on 7 can race the same song fairly. The running
head-to-head record shows on the 2 PLAYER card.

## Theme Studio — F2

Opens from the **menu** or **in-song** and ALWAYS edits the IN-SONG theme — from the menu the
detail pane shows a live specimen of it, in-song you see the real thing. It used to be scoped by
screen, which left four rows writing a theme nothing drew; do not re-scope it.
↑↓ row, ←→ change, Enter on an action row.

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

## In-song

| Key | Action |
|---|---|
| your key row (see Key widths) | columns |
| = / − | scroll speed — player 1 in a race |
| numpad + / − | player 2's scroll speed (2-player only) |
| [ / ] | cycle the judgement/combo theme live, 100 styles |
| , / . | practice rate −/+ 0.05 (0.60–1.50×) · **Shift+,** = 0.75× · **Shift+.** = back to 1.00× · **solo only** |
| ↑ / ↓ | master volume |
| F2 | Theme Studio (live) |
| Ctrl | pause → Ctrl again = 3-2-1 resume |
| Esc | pause → Esc again = menu (backs out one level, never two) |
| R → Enter | restart (confirmed) |
| Enter (paused) | end song now, scored as-is |
| L (paused only) | section loop: first L marks the start, a second L marks the end and drops straight into laps · **Shift+L** clears |

**Practice rate.** The library has no backing track — the music is a schedule of keysounds (see
the glossary in [README.md](README.md)) — and every voice is pitch-scaled by the same factor the
schedule is stretched by. Those two together make it an exact tape slowdown, pitch and all: each
sample lengthens exactly as much as the gap before it, so nothing drifts and no gaps open up.
Stretching the schedule alone would space the music out without lowering its pitch. The rate shows in the accent on the left
strip whenever it is not 1.00×, and a run played at any other rate is logged but can never take a
personal best (the results screen says so). Calibration always measures at 1.00×.

**Section loop.** Bound only while paused because `L` is a lane key at 6 and 7 wide. Each lap
enters two bars before the start point, plays only the notes inside the window (the rest of the
song still *sounds* — it is demoted to background music), and goes round again. Laps write no
history line and no replay: an evening of drilling cannot bury your real attempts. A long note
that started before the window is dropped rather than clipped, because a tail with no head is a
miss nobody could have avoided. The window is drawn as two verticals and a rule on the
progress bar in the right-hand readout column.

Shortcuts card sits bottom-right. Judge line pulses on the beat; sparks fly on hits; jam
completions pulse the combo and animate at the score card.

## Results & analytics

- Accuracy hero with the grade as flat type beside it, **FULL COMBO** when you dropped nothing,
  and a one-line verdict against your previous best (`NEW BEST · +1.8 pp · +3,240 score`, or the
  gap when you fall short). Then the error strip with every hit plotted at its ±120 ms error,
  EARLY/LATE counts with mean and σ, plain judgement counts, score/max combo/jam, and per-column
  accuracy for the width you played. No theme art appears here — the base UI is hardcoded.
- **T** on the menu = stats screen: plain-English insights (weak finger, long-note releases, chords,
  speed ceiling by note density, tilt/cascade detection, calibration drift), per-column bars,
  per-chart bests, accuracy trend, lifetime records.
- `python charter\analyze_history.py` — deep report + regenerates targeted `[TRAINING]` drills.
- `python charter\build_similarity_index.py "<your-music-folder>"` — the audio
  similarity index (listens to every song offline; resumable; ~1 h for 700 songs).
- **Adding music.** Song folders are MACHINE-WIDE, shared by every profile. Add them to
  `songDirs` in `%APPDATA%\Godot\app_userdata\o2Tom\o2tom_library.json`, then **F5** in the
  song list. Editing `songDirs` in a per-profile `o2tom_settings*.json` does nothing — the
  shared file overwrites it on load.
- `o2tom_library.json` also holds the audio calibration, for the same reason: latency belongs
  to the machine, not the player. Only Tom's profile may write it (F8 / Settings → Offset
  wizard); the other profiles read it and show "set by Tom".
- Per profile: `o2tom_settings.json` (Tom), `o2tom_settings_mia.json`,
  `o2tom_settings_duo.json`. Solo history is `history.jsonl` (Tom) and `history_mia.jsonl`;
  2-player races go to **`races_duo.jsonl`**, which is a different shape entirely (one line per
  race, two players, no solo run). `history_duo.jsonl` is a dead legacy name — it collided with
  what the duo profile would otherwise mint, so every race loaded a second time as a phantom
  0-note solo run. It is migrated away and deleted on first read; never write to it. Same folder.

## Validation (kept green continuously)

    dotnet test tests/o2Tom.Core.Tests.csproj      # 139 tests, all green (9 Aug 2026)

The count is the point: if it ever goes DOWN, a test file stopped being discovered — "all
passed" looks identical either way. Update the number here whenever tests are added.

Godot self-tests need a bare `--` before the flag or Godot eats it:

    Godot_..._console.exe --path client -- --smoke           # headless engine smoke
    ...                                  -- --scan-songs     # convert every OJN difficulty found
    ...                                  -- --autotest       # windowed, library chart, autoplay
    ...                                  -- --autotest-ojn   # windowed, keysound OJN song
    ...                                  -- --autotest-duo   # headless 2-player, both input paths
    ...                                  -- --autotest-input # headless: every menu key the footer claims

Screenshot tours write to `reports/shots/` (and `reports/style_shots/`):

    -- --shots               every screen and theme      -- --shots-duo   profile + live 2-player
    -- --shots-styles=0-23   the curated combo styles    -- --profile=mia --shots   Mia's build

`--shots` and `--shots-duo` force a redraw and hash every frame, printing **DUPLICATE** on a
repeat — if you see it, the run proved nothing and the pixels cannot be trusted. `--shots-styles`
does neither, so its frames carry no staleness check.
