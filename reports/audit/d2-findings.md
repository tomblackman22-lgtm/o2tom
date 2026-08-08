# D2 — performance & allocation

**Method.** Five finder agents with distinct lenses (playfield draw; per-frame tick and judge;
song list; results/stats/history; redraw policy and startup) traced call paths from `_Process` and
`_Draw` downward. Every finding then went to two adversarial verifiers — one told to refute that
it is on a hot path at all, one told to judge whether the proposed fix is safe and worth it, both
told to default to refuted. 15 findings raised. Applying the campaign's majority-refute rule
(both verifiers must refute to kill), **3 were killed and 12 survived**, collapsing to **7
distinct issues** once the duplicates across lenses are merged.

The verifiers earned their keep here: several fixes came back as bundles with one good part and
one part that would have introduced a stale cache. Those are trimmed below.

**Killed (both verifiers refuted):**
- Mia's results screen JSON-parsing the whole history from inside `_Draw` — the read is guarded
  and does not recur per frame.
- The menu sparkline doing a synchronous `.ojn` read per selection change — it is behind the
  density-curve LRU, and the read happens on dwell, not per frame.
- `FinishSession` re-parsing the history file — it runs once per finished run, not per frame.

---

## Fixed in this pass

### 1. A paused song keeps the 1000 fps play cap and redraws the whole playfield (HIGH)
`client/src/Game/Main.cs:98` (the `_state` setter) and `:884` (the unconditional `QueueRedraw`)

Found independently down two lenses, and neither verifier could refute either copy.

`Engine.MaxFps` is 1000 for `State.Playing` and 60 for everything else — the deliberate choice
documented at Main.cs:88-91, because input granularity during play is worth the cost. **Pausing
sets `_pause`, never `_state`**, so the cap stays at 1000. `_Process` breaks out of all real work
while paused (Main.cs:839, the clock is stopped) but the `QueueRedraw()` at line 884 sits *after*
the switch and runs anyway. `project.godot:26` has `vsync_mode=0`, so nothing else caps it either.

So a paused game redraws the entire playfield plus the pause card as fast as the box will go, for
as long as it is paused — which for a game played with a six-year-old is "the length of a
conversation". It pins a core and heats the laptop for an image that cannot change. The overlay's
own comment (Main.cs:2046-2050) already knew: *"the pause card redraws at the IN-SONG frame rate…
a thousand times a second"*. The response at the time was to de-allocate the hint arrays; the rate
itself was never addressed.

The same applies to the two-player ready gate, which sits in this state for up to its 20 s timeout
immediately before a race.

**Fix.** Derive the cap from state *and* pause together, through one helper called from both. It
must be raised again **before** `_clock.Resume()` on the Countdown→None transition, never after,
or the first notes out of a resume would be sampled at 60 Hz — which is the entire reason the 1000
cap exists. `State.Wizard` keeps 1000 unconditionally: that screen is measuring tap timing.

Judgement reads `_clock.NowMs`, never a frame count, so no timing can move.

### 2. The offset wizard re-sorts and re-reduces the tap list every frame, at 1000 fps (HIGH)
`client/src/Game/Main.Options.cs:607-608`

Found down two lenses. `Median(_taps)` is `values.OrderBy(v => v).ToList()` (Main.cs:2184) and
`StdDev` walks the list twice with `Average()` and `Sum()` (Main.cs:2191) — three LINQ pipelines
and a fresh `List<double>` per call, called twice per frame from `_Draw`, on `State.Wizard`, which
is one of the two states pinned at 1000 fps. The list only changes when a key is tapped.

This is the screen whose entire job is measuring this machine's timing, so burning a core inside
its own draw loop is worse than merely wasteful.

**Fix.** Cache the two formatted strings, re-keyed on the tap count. Taps are append-only within a
wizard run and the list is cleared on entry, so the count is a sound key.

### 3. Every key hint re-shapes its text twice a frame, on every screen (MEDIUM)
`client/src/Game/UiKit.cs:27,30,52-53`

`KeyCap` calls `Font.GetStringSize` for the key and again for the label; `KeyRowWidth` does the
same pair again for centring. The strings are almost all compile-time constants — footer legends,
pause hints, key rows. The menu footer alone is ~25 hints, so ~50 text-shaping calls per frame at
60 fps; the pause card is ~40-50 per frame at the in-song rate.

**Fix.** Memoise the advance width on `(text, size)`. `UiTokens.Data_` is loaded once at startup
behind a `_loaded` guard and never reassigned, so the font cannot change under the cache; size is
part of the key, which keeps Mia's 15 px micro size distinct from Tom's 10 px.

### 4. The results screen rebuilds frozen strings every frame — including `DateTime.Now` (MEDIUM)
`client/src/Game/Main.Results.cs:232,299,303,323-327,373,383`

`ResultsDerived` exists precisely so the screen is computed once and drawn many times, and a prior
pass moved the expensive parts into it. These were missed: the title line, the early/late counts,
the per-column label and percentage (up to 7 of each, per frame), and the SESSION line.

The SESSION line is also **wrong, not just wasteful**: it formats `DateTime.Now` every frame, so it
reports the date of the frame being drawn rather than the date of the run. Leave a results screen
open across midnight and it silently relabels the run as tomorrow's.

**Fix.** Hoist all of them into `ResultsDerived`, capturing the date once at build time.

---

## Confirmed but deliberately not changed

### 5. The Theme Studio allocates ~34 closures and re-measures 19 strings per frame
`client/src/Game/Main.Options.cs:472`

Real, and it runs at the in-song 1000 fps when the dock is open over a live chart. But the
closures are `Zone(rect, () => …)` click regions — that *is* the immediate-mode UI's design, used
identically on every other screen in the game. Removing them here means restructuring hit-testing,
which is not a change to make inside a performance pass with no way to A/B the result. The frame
rate itself is legitimate here: the song really is playing. Left for a UI pass if it ever matters.

### 6. The song list rebuilds ~4 strings and 2 closures per visible row per frame
`client/src/Game/Main.Menu.cs:1524` — same reasoning as 5, bounded to the ~25 visible rows and
running at 60 fps, so roughly a tenth the cost of the studio case. The `UiKit` memo (fix 3) takes
the measurement half of it out anyway.

### 7. `DrawStats` re-runs its LINQ chains every frame from an aggregate that never mutates
`client/src/Game/Main.Results.cs:544` — genuinely cacheable, but the stats screen is 60 fps, cold,
and reached deliberately rather than sat in. Worth doing; not worth doing in the same commit as a
frame-rate change, because the two would be impossible to tell apart if something regressed.

Items 5-7 are logged here rather than in a TODO so the next session can pick them up knowing they
were seen, verified, and consciously deferred — not missed.
