# o2Tom — Visual Direction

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

**Purpose:** A single, opinionated art direction to build every screen against. Replaces "make it look modern."

## 1. The direction: instrument, not spaceship
o2Tom listens to music and writes charts from what it hears — stem separation, onset detection, BPM grids, spectral analysis. The identity is an *analysis instrument*.

Visual language comes from **audio measurement equipment** — oscilloscopes, spectrum analysers, DAW spectral views, Teenage Engineering hardware, Elektron device screens, Braun industrial control panels. Precision instruments: data-dense, hairline-ruled, tiny labels, restrained colour, one signal hue against neutral greys, no decoration whatsoever.

The register to build outward from is the existing debug readout: `drift +0.0ms σ 0.00ms`.

**Reference:** Teenage Engineering OP-1, Bitwig spectral editor, oscilloscope phosphor displays, Braun control panels, Swiss data typography.
**Avoid:** cyberpunk, neon, glassmorphism, Tron, holographic, chrome, speed lines.

## 2. Tokens (see client/tokens.json — the single source of truth)
### 2.1 Colour — six BASE values plus a profile layer; everything on every screen is one of these
- `void #0A0C0F` background (never pure #000) · `raise #12161C` elevated surface (sparingly, never with a border) · `rule #1E242D` 1px hairlines only · `signal #FFB020` phosphor amber, LIVE/SELECTED data ONLY · `text #DDE3EA` (never pure #FFF) · `muted #5A6472` labels/secondary.
- **`signal` on anything static is wrong.**
- **Profile layer:** `ProfileSignal` replaces `signal` wherever the accent is live data — amber
  for Tom, pink for Mia. `MutedFor`/`MicroFor` size and lighten the muted tokens on a kid
  profile (15px, lighter) so the contrast stays legible for a six-year-old.
- Judgement tiers (the only hue proliferation, appearing NOWHERE else): cool `#9FE8FF`, good `#A8D98C`, bad `#E0925A`, miss `#E05A6B`.
- Difficulty bands: `signal` at varying luminance — NOT the judgement palette.

### 2.2 Type — two families, game-wide
- **Display — Archivo Expanded** (client/fonts/Archivo-Variable.ttf @ wdth 125, wght 700; static instance ArchivoExpanded-Bold.ttf): combo, judgement, score, song titles.
- **Data — IBM Plex Mono** (client/fonts/IBMPlexMono-*.ttf): every number, label, readout, keybind, list field. Tabular.
- Scale: 10 micro-label (UPPERCASE, +0.12em tracking, muted) · 13 data · 16 body/row · 22 section value · 40 judgement · 120 combo.
- **Core idiom: micro-label above large value, no container.** Never letterspace lowercase.

### 2.3 Spacing — 8px baseline; scale 4·8·12·16·24·32·48·64. Grouping via whitespace and alignment, never borders/panels. Need a box? Add 24px of space instead.
### 2.4 Depth — no shadows, no blur, no glass, no glow, no bevel. Elevation = `void`→`raise` step only.

## 3. The signature: the density waveform
Note density over song duration, filled area in `muted`, played portion in `signal`.
- Song select: sparkline in the detail pane.
- Gameplay: drawn in the RIGHT readout block with a 1px playhead and the %/elapsed readout
  beneath it. Nothing is drawn on or below the playfield — the field ends at the hit line.
- Results: the hero, with error deltas overlaid.

## 4. Screen by screen
### 4.1 Gameplay — asymmetric on purpose
`[left instrument strip 120px][playfield][right readout 240px]`, docked to the playfield.
- **No panels.** Judgement counts = label-left/value-right rows separated by 1px `rule` hairlines. No borders, headers, or fills.
- Combo: **digits only — no `COMBO` label, owner ruling.** Rendered by the player-selected entry
  of the ComboStyles gallery (its own typeface, colours and treatment), scaled by the theme's
  ComboScale and clamped to the field. Scale-punch 1.0→1.06→1.0 over 90ms on increment stands.
- Judgement: Archivo Expanded 40, uppercase, flat tier colour, +0.08em tracking. Hold 140ms, fade 200ms. A state indicator, not word art. Optional: timing-deviation tick beneath (60px horizontal scale, mark showing early/late, tier-coloured).
- Gauge: segmented vertical bar (28 segments, filling bottom-up) immediately RIGHT of the
  notechart — O2Jam's own arrangement, per owner ruling. Green → amber → red by threshold, with
  hairlines at 50%/25% and a tip that pulses on the beat. In practice gauge it shows the jam bar.
- Notes: flat rectangles 20px tall, 2px cap 20% lighter than body. Hands in `text`, thumb column in `signal`. Lanes `void`, thumb lane `raise`, 1px `rule` dividers.
- Key beams: **REMOVED — owner ruling.** No lane backlight of any kind: "the note bar animation
  is fine but we want to remove the background animation when a note is pressed". The burst at
  the judge line is the only press feedback. Do not reinstate them.
- Progress: the density waveform in the right block, with a 1px playhead and the % / m:ss
  readout beneath it. Nothing along the playfield edge.
- JAM: one place — right block, `JAM ×17` Plex Mono, in the live profile accent on increment
  (hue-cycle for Tom, pink for Mia) then settling to `text`; the 3px jam bar below fills in the
  same accent over a `rule` track.
- Header 10px muted: song — artist, right-aligned. Background flat `void`. AUTOPLAY is NOT on
  this line — it is a Body-16 `signal` banner centred over the field, because on the micro line
  it read as debug output.

### 4.2 Song select — two columns (list 60% / detail 40%)
- Selection: `raise` fill + 2px `signal` rule on left edge. Nothing else.
- Rows 44px: title Archivo 16, artist beneath Plex Mono 13 `muted`, note count + badges right-aligned fixed grid. All three difficulty badges per row; EX/NX/HX tabs = "which plays on Enter."
- Detail pane: density waveform + Plex Mono data grid (BPM/LENGTH/NOTES/LEVEL, hairline, BEST/ACC/PLAYS).
- Sort & filter: level range, cleared/uncleared, favourites, recently played, BPM.
- Wordmark: flat lowercase `o2tom`, tight tracking, `text` with `o2` in `signal`, ~20px. No gradient, no glow.
- Background flat `void`; delete diagonal ornament.

### 4.3 Theme Studio — right-side OPAQUE dock 360px pushing the composition group left. Rows: name left `text`, value right Plex Mono `muted`, hairline separators, no boxes. Sliders: 1px `rule` track, 2px `signal` fill, 10px square handle. Micro-label sections. Add Reset component + Save as preset.

### 4.4 Results — the highest-value screen
ACCURACY micro-label + huge value (hero-left), density waveform with error deltas overlaid, EARLY/LATE histogram with mean/σ, judgement counts hairline rows, SCORE/MAX COMBO/JAM, per-column accuracy bars. Score deliberately not the largest element. Elements sequence in: accuracy → waveform → histogram → per-column, 80ms apart.

## 5. Motion
instant 90ms (combo punch) · quick 140ms (judgement hold, hover) · base 200ms (fades) · slow 320ms (screen transitions). ease-out `cubic-bezier(0.16,1,0.3,1)`; ease-inout `cubic-bezier(0.65,0,0.35,1)`. Nothing appears/disappears instantly. Song rows stagger in at 20ms intervals. Results sequences theatrically; everywhere else motion is functional and brief.

## 6. PROHIBITIONS — for the chrome (menus, settings, results, stats)
Check chrome output line by line. The playfield is out of scope — see the status box at the top.

**Never:**
- Outer glow, drop shadow, or bevel on text — anywhere, for any reason
- Drop shadows on panels or boxes
- Gradient-filled headers or title bars
- A border around a group of related elements — use space
- Rounded corners above 2px
- Decorative elements that carry no information
- Pure `#000000` or pure `#FFFFFF`
- Letterspacing on lowercase text
- Centre-aligned data or numbers — right-align numerics, left-align labels
- Proportional figures on any number that updates live
- Emoji or icon fonts in place of typography
- Text with a different colour per character or a gradient fill

**Always:**
- Micro-label above large value, no container
- 1px hairlines in `rule` where a division is genuinely needed
- Every number in IBM Plex Mono, tabular — except the status box's exemptions and the
  ComboStyles specimen previewed in the song-select detail pane while the studio is open, which
  carries the gallery's own fonts, per-digit colours and outlines by design
- Every spacing value on the 8px scale
- `signal` amber only on live or selected data

## 7. Sequencing
1 tokens+fonts → 2 strip prohibitions from all themes → 3 gameplay HUD §4.1 → 4 song select §4.2 → 5 density waveform shared component → 6 results §4.4 → 7 studio dock §4.3 → 8 motion §5. Steps 1–2 before 3.
