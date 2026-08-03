# o2Tom — player guide

Updated 2 Aug 2026. Launch:

```bash
& "$env:LOCALAPPDATA\Programs\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64.exe" --path C:\Users\you\o2tom\client
```

## Song select

- One row per song; **←/→** sets the global difficulty (EX/NX/HX) and the list re-labels.
- **Ctrl+F** (or `/`) search · **Tab** genre filter · **F** ★favourite · **V** favourites-only.
- **S** similar songs — re-sorts the list by similarity to the selected song. If the offline
  audio index exists (see Analytics) it ranks by how songs actually **sound**; otherwise by
  genre/BPM/level metadata. The header chip says which. S again clears.
- **C** custom difficulty on any O2Jam song: type a level 1–60, Enter — an on-the-fly remix
  (harder = the song's own BGM sounds promoted into playable notes; easier = notes demoted to
  auto-played music). Tracked separately in history as e.g. `Desire|C35`.
- **E** endless mode — the song loops with a 2 s countdown after it ends; every loop is
  recorded.
- **Dwell ~0.7 s** on a song to hear a preview (loads in the background — no stutter, and the
  last 4 songs are cached for instant re-hover). Cover art, BPM, length, genre in the side
  panel; ● = played, with best grade/hit-rate/combo/cool% on the selected row.
- **A** autoplay (watch mode — never recorded in stats) · **B** judge beat/ms · **G** gauge
  survival/classic/practice · **F5** rescan songs.

## Theme Studio — F2

Opens in the **menu** (edits the DASHBOARD theme) or **in-song, live** (edits the IN-SONG
theme) — the two are fully independent profiles. ↑↓ row, ←→ change:

All · Notes & bars · Sidebar & judge line · Effects · Judgement art · Judgement style
(themed/outline/slim/3D) · Combo art · HUD panels · Background · Combo size · Combo opacity ·
Combo position · Judgement position · HUD scale.

Six packs, each with its own typeface and construction: **neon** (Impact chrome + lasers),
**aurora** (serif, soft gradients), **glass** (thin type, frosted panels), **minimal** (DIN
flat, hairline rails), **ez2red** (Arial Black 3D extrusion, chevron rails, EZ2 green judge
line), **rgb** (mono type, hue-cycling everything). Note bars are strict rectangles in all.

## In-song

| Key | Action |
|---|---|
| S D F **Space** J K L | columns |
| = / − | speed (flash indicator) |
| ↑ / ↓ | master volume |
| N | hot-swap theme |
| F2 | Theme Studio (live) |
| Ctrl | pause → Ctrl again = 3-2-1 resume |
| R → Enter | restart (confirmed) |
| Enter | end song now, scored as-is |
| Esc | menu |

Shortcuts card sits bottom-right. Judge line pulses on the beat; sparks fly on hits; jam
completions pulse the combo and animate at the score card.

## Results & analytics

- Grade emblem (S+…D), tier card with your theme's judgement art, error histogram, per-column
  accuracy, and the **song timeline strip** showing where you dropped.
- **T** on the menu = stats screen: plain-English insights (weak finger, LN releases, chords,
  speed ceiling by note density, tilt/cascade detection, calibration drift), per-column bars,
  per-chart bests, accuracy trend, lifetime records.
- `python charter\analyze_history.py` — deep report + regenerates targeted `[TRAINING]` drills.
- `python charter\build_similarity_index.py "C:\Users\you\Downloads\Music"` — the audio
  similarity index (listens to every song offline; resumable; ~1 h for 700 songs).
- Songs live in `songs\` + any folder listed in settings `songDirs`. Settings/replays/history:
  `%APPDATA%\Godot\app_userdata\o2Tom\`.

## Validation (kept green continuously)

`dotnet test tests/` (83 tests) · `--smoke` · `--scan-songs` (2,145 real charts, 0 failures) ·
`--autotest` / `--autotest-ojn` windowed runs.
