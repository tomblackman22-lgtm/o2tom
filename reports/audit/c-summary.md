# What changed — deep dive, round C

Everything below is built, tested and committed. 136 core unit tests, five headless suites
(`--smoke`, `--autotest`, `--autotest-ojn`, `--autotest-duo`, `--autotest-input`) and both
screenshot tours are green.

---

## The big ones

### Practice rate — 0.60× to 1.50×, on `,` and `.`
`Shift+,` jumps to 0.75×, `Shift+.` back to 1.00×. Solo only.

The stats screen has been telling you to slow charts down for weeks with no way to do it — your
only lever was `C` (custom level), which *deletes notes*, the opposite of grooving a rhythm you
cannot yet read. The reason this was never built ("audio must be time-stretched, pitch preserved")
turned out not to apply: your library is `.ojn`/`.ojm` with no backing track, so the music is a
schedule of keysounds. Scaling the clock and every voice by the same factor is an exact tape
slowdown — no gaps, no stretching library, pitch drops like every other practice tool.

A run at any rate other than 1.00× is logged but can never take a personal best, and the results
screen says "practice, not a record". Calibration always measures at 1.00×.

### Section loop (A–B) — `L` on the pause overlay
Pause where a passage is costing you the chart. `L` marks the start, `L` again marks the end and
the laps begin. `Shift+L` clears. Each lap enters two bars early, plays only the notes in the
window, and the rest of the song still *sounds* underneath. Laps write no history and no replay.

Gargoyle HX: a 110-second attempt cycle becomes about six. Nothing else on the list changes
practice throughput by that much.

### The 2-player start is no longer blind
Two plates, one per player, each lighting from that player's own keys — no countdown until both
of you are actually there, with a 20-second failsafe. The first bar of a race used to be thrown
away while somebody found the numpad.

---

## Smaller, but you will notice them

- **The song list opens on the song you last played**, and on the tab that plays that chart.
- **The boot picker opens on whoever played last** and says when. Enter no longer drops a
  six-year-old into 7 keys and a gauge she can fail.
- **FULL COMBO exists.** The no-miss clear is the achievement in this genre and nothing in the
  game said it had happened. It shows on the results hero and as `· FC` on a chart's best row.
- **NEW BEST says by how much:** `NEW BEST · +25.8 pp · +48,360 score · −6 miss · beat 74.2% from
  2026-07-29`. When you fall short it shows the gap instead. Previously it was 13 px in a corner
  and left the subtraction to your eye.
- **The 2-player result has a reveal order** — cards, scores, rows, stars, then the headline.
- **Profile cards say which keys you press**, not just how many, and how many drills you own.
- **The list stops re-staggering** its 24-row animation on every character you type.
- **Mia's list is hers:** no dev charts, and songs she has played (or starred) sit at the top.

---

## Three bugs found while auditing

1. **The boot gate could eat your settings.** `_settings` is a placeholder until you pick a
   profile, but `Settings.ActiveProfile` was still the static default `"tom"` — and both the key
   readers special-case "the active profile". So your card always claimed 7 keys, and ↑/↓ on it
   **saved the placeholder over your real settings file and pushed `audioOffsetMs: 0` into the
   machine-wide calibration every profile shares.** Fixed, and the harness now asserts the gate
   reads each profile's width from its own file.
2. **The Theme Studio was still writing to nothing** — your original complaint, by a different
   route. Opened from the song list it edited `MenuTheme`, but combo position, judgement position,
   judgement size and HUD scale are only ever read from `GameTheme`. The numbers moved; the game
   did not. It now always edits the in-song theme, and the specimen band previews the position and
   size rows so you can see them work.
3. **The duo profile offered Gauge mode and Endless mode**, both of which a race ignores.

---

## What I did NOT build (ranked, for you to pick from)

From the design round, still on the table:

1. **Beat your ghost** — the replays already hold every judged note; play against your own best.
2. **"Drill this song" from the results screen** — one key from a bad run to the loop over the bars
   you actually dropped.
3. **A session card** — "what to work on tonight", off the history you already have.
4. **Suggest the handicap from race history** — the level boxes could open on numbers that made the
   last race close.
5. **Mia's sticker shelf** — the thing that remembers her between sittings.
6. **Record what the chart WAS** (level, note count, hi-speed) on each history line, so progress can
   be difficulty-controlled rather than pooled.
7. **The count-in is measured in seconds** in a game measured in beats.

Say which and I'll build them.
