# a — long-session / marathon audit

**Question this audit asks:** Tom leaves o2Tom open. What grows, what degrades, and what does the
1000th song load feel like?

**Method:** every number below is measured on this machine, not asserted.

- CPU/RSS: launched the real Godot binary and sampled `TotalProcessorTime` / `WorkingSet64` over a
  fixed idle window.
- Disk/heap/time: a scratch console app compiled against the *actual* `client/src/Core/**` sources
  (same shape as `tests/o2Tom.Core.Tests.csproj`), driving the real `PlayHistory`, `ReplayFileModel`,
  `StatsAggregate`, `OjnConverter`, `OjmParser` and `ChartAnalysis` over Tom's real data: the 714-song
  library at `C:\Users\you\Downloads\Music` and the real replays in
  `%APPDATA%\Godot\app_userdata\o2Tom\replays`.
- Build was green before and after (`dotnet build … -v q`: 0 warnings, 0 errors). Nothing in the game
  was modified — this is a read-only audit.

**Reference measurements**

| thing | measured |
|---|---|
| library | 714 `.ojn` / 714 `.ojm`, 4358 MB of OJM, avg 6.25 MB, max 55 MB |
| a real O2Jam replay file | **171 KB**, ~1548 `HitRecord`s |
| a history line | ~330 bytes |
| idle on the **song list**, 20 s | **65 % of one CPU core**, 597 MB working set |
| idle on the **profile picker**, 15 s | **38 % of one CPU core** (the bare frame loop) |
| `PlayHistory.LoadAll` | 33 ms @ 1 000 lines · 157 ms @ 20 000 · **339 ms @ 50 000** |
| stats screen (`T`) end-to-end | 1 000 runs → **1.31 s + 203 MB** · 4 000 runs → **5.87 s + 755 MB** |
| density sparkline per selection | avg **3.1 ms**, max **8.9 ms** (frame budget at 240 fps = 4.2 ms) |
| samples per OJM (preview rebuild) | 126 – **999** Godot `AudioStream` objects per song |
| results screen mean/σ line | **32 ms CPU + 7.72 MB garbage per second** |

**Verdict.** There is no classic unbounded in-memory leak: the OJN cache, the cover cache, the curve
cache, the burst lists and the click-zone list are all bounded and correctly trimmed, and a 20-second
idle showed the working set *flat* (597 → 593 MB). What degrades over a marathon is different and
worse: **(a)** the app never idles — it burns two thirds of a core doing nothing; **(b)** everything
derived from play history is O(all history ever), re-read from disk, on the main thread; and **(c)**
the replay folder grows 171 KB per song forever and the stats screen reads all of it.

---

## 1. Sitting on the song list burns 65 % of a CPU core, forever — HIGH

`Main.cs:89-97` sets `Engine.MaxFps = value is State.Playing or State.Wizard ? 1000 : 240`, vsync is
off (`client/project.godot`: `window/vsync/vsync_mode=0`), and `Main.cs:765` calls `QueueRedraw()`
**unconditionally** at the end of every `_Process` — so every menu, results, stats and profile frame
is a full redraw at 240 fps whether or not a pixel changed.

Measured, on the real binary, doing absolutely nothing:

```
idle MENU            20 s : CPU 12.94 s = 65 % of one core,  WS 597 -> 593 MB
idle PROFILE PICKER  15 s : CPU  5.77 s = 38 % of one core
```

The profile picker draws three cards, so **38 points of that is the bare 240 fps loop** and the
remaining ~27 is the song list's own per-frame work (14 rows × several `DrawString`, the tab strip,
the header buttons, and ~22 freshly-allocated `Zone(...)` closures every frame — `_zones` is cleared
and rebuilt in `_Draw`, `Main.cs:1517`).

This is the single most *felt* long-session defect: this is a rhythm game the family leaves open
between songs and between sessions. Two thirds of a core, indefinitely, means a hot laptop, audible
fans and a flat battery — and it makes every other cost in this report land on an already-saturated
frame.

Nothing here is timing-critical. Judgement is computed from the clock, never from frames
(`AudioClock`/`MonoClock`), and the only motion in the menus is a hue cycle, a metronome swing and a
200 ms row stagger — all indistinguishable at 60 fps.

**Fix (concrete):** in the `_state` setter (`Main.cs:89-97`) use
`Engine.MaxFps = value is State.Playing or State.Wizard ? 1000 : 60;`. Then make the redraw
conditional: in `_Process` (`Main.cs:765`) only call `QueueRedraw()` when the state is
`Playing`/`Wizard`/`Loading`, when a flash/animation anchor is still live
(`_flashUntil`, `_menuAnimStart`, `_resultsShownAt`, `_endlessRestartAt`), or when input/hover
changed — `_UnhandledInput` already calls `QueueRedraw()` on mouse motion (`Main.cs:775`), so the
hover path is covered. Keep `Wizard` at 1000: the calibration screen is the one menu that samples
input timing.

---

## 2. The stats screen loads every replay ever recorded — HIGH

`OpenStats` (`Main.Results.cs:399-421`) reads the whole history, then, for **every run in it**, opens
and fully deserialises that run's replay file and holds all of the records in memory at once before
handing them to `StatsAggregate.Build`. Synchronously, inside the key handler for `T`, with no
loading state and no cache — pressing `T` twice does the whole thing twice.

Measured against Tom's real 171 KB replays:

```
runs=  500  disk=  83 MB  read= 652 ms  build= 145 ms  TOTAL=  797 ms  heap-peak=  99 MB  records=  722,000
runs= 1000  disk= 167 MB  read=1043 ms  build= 271 ms  TOTAL= 1314 ms  heap-peak= 203 MB  records=1,444,000
runs= 2000  disk= 333 MB  read=2566 ms  build= 391 ms  TOTAL= 2957 ms  heap-peak= 396 MB  records=2,888,000
runs= 4000  disk= 666 MB  read=5070 ms  build= 799 ms  TOTAL= 5869 ms  heap-peak= 755 MB  records=5,776,000
```

Perfectly linear, unbounded, and *optimistic*: the benchmark re-reads four hot files from the OS page
cache, whereas the real thing reads N distinct cold files.

**This is the answer to "what happens on the 1000th song load?"** — the load itself is fine (the OJN
cache is properly bounded), but by then `T` freezes the game for 1.3 s and adds 200 MB; by run 4 000
it is a 6-second hang and three quarters of a gigabyte on a machine Tom has flagged as
commit-limited.

**Fix (concrete):** the deep analysis (per-column, LN vs tap, chord, density band, cascade) is about
*current* technique, not lifetime archaeology — bound it. In `OpenStats`, keep passing the full
`runs` list (it is cheap, and the chart table / trend / grade counts need it) but only load replays
for the most recent N runs: `foreach (RunSummary run in runs.TakeLast(200))`. Print the window on the
screen ("last 200 runs") so it is honest. If lifetime pattern stats are wanted later, fold each
replay into a small per-run aggregate at save time (7 column counters + 5 density buckets ≈ 100 bytes)
and store it on the history line — then the stats screen never touches a replay file again.

---

## 3. `user://replays` is never pruned — 171 KB per song, forever — HIGH

`SaveRunArtifacts` (`Main.cs:1358-1388`) writes one full replay JSON per completed run
(`File.WriteAllText(_replayPath, replay.ToJson())`, line 1376) and nothing ever deletes one. Measured
from Tom's own files: a real O2Jam run is **171 KB**, so **167 MB per 1 000 runs, 666 MB per 4 000**.
Endless mode (see finding 8) writes one *per loop*, so an evening of a looping song is ~190 files.

This is also the fuel for finding 2 — capping the folder fixes both.

**Fix (concrete):** at the end of `SaveRunArtifacts`, after the successful write, prune inside the
existing `try`:

```csharp
foreach (string old in Directory.EnumerateFiles(dir, "*.json")
             .OrderByDescending(f => f)            // filenames are yyyyMMdd-HHmmss, so name order == time order
             .Skip(400))
    File.Delete(old);
```

400 replays ≈ 68 MB and covers months of play. `history.jsonl` stays the permanent record — it is
330 bytes a run, so a decade of play is under 10 MB.

---

## 4. The results screen recomputes mean and σ from every judgement, every frame — MED

`Main.Results.cs:223` draws
`$"mean {r.MeanMs:+0.0;-0.0} ms   σ {r.StdDevMs:F1} ms"`. Both properties re-walk the whole
`HitRecorder.Records` list through LINQ on every access (`HitRecorder.cs:37-50`): `MeanMs` is
`Deltas.Any()` + `Deltas.Average()` (two full passes), and `StdDevMs` is `Deltas.ToList()` (a fresh
~12 KB `List<double>`) + `Average()` + `Sum()` (two more).

Everything else on this screen was correctly moved behind the `ResultsDerived` cache
(`Main.Results.cs:69-123`, the fix for r4-perf §4) — **this one line was missed**, and it is the most
expensive thing left.

Measured on a real 1 548-record replay, at the 240 fps menu cap:

```
240 frames (= 1 s on the results screen): 32.0 ms CPU, 7.72 MB allocated
```

7.7 MB/s of Gen0 garbage and 32 ms of CPU **per second**, for two numbers that are frozen the moment
the song ends. Tom sits on this screen reading it.

**Fix (concrete):** add `public string Timing = "";` to `ResultsDerived`, set it once in
`BuildResultsDerived` (`Main.Results.cs:87`) — it already receives the `HitRecorder` —
`d.Timing = $"mean {r.MeanMs:+0.0;-0.0} ms   σ {r.StdDevMs:F1} ms";` — and draw `d.Timing` at line
223. One line moved; the guard that protects it already exists.

---

## 5. The play history is re-read and re-parsed from disk four times per song — MED

`PlayHistory.LoadAll` (`PlayLog.cs:204-225`) reads and JSON-parses the entire file, and it is called:

1. `CaptureHistoryBaseline` → `PreviousBest` → `ForChart` → `LoadAll` at the **start of every run**
   (`Main.cs:1152`);
2. `LoadBests` → `LoadAll` at the **end of every run** (`Main.cs:1353` → `Main.Menu.cs:335`);
3. `LoadBests` again on every `BuildMenu` / `F5` (`Main.Menu.cs:150`);
4. Mia's star total, from **inside the draw call** (`Main.Results.cs:381`), once per results screen.

Measured cost of one `LoadAll`:

```
1,000 lines (  362 KB):  33 ms
5,000 lines ( 1811 KB):  38 ms
20,000 lines( 7246 KB): 157 ms
50,000 lines(18115 KB): 339 ms
```

At 1 000 runs that is ~130 ms of disk+parse per song cycle for data that is already in memory; at
Tom's likely multi-year volume it becomes a visible stall between the last note and the results
screen, and again before the song starts.

**Fix (concrete):** cache it. Add `private List<RunSummary>? _history;` to `Main`, a
`History()` accessor that does `_history ??= PlayHistory.LoadAll(HistoryPath)`, and have
`SaveRunArtifacts` append the just-built `summary` to that list in memory right after
`PlayHistory.Append` succeeds (`Main.cs:1377`) — the file and the list then agree without a re-read.
Point `LoadBests`, `CaptureHistoryBaseline` (via a `PreviousBest(IEnumerable<RunSummary>, key)`
overload) and the star total at `History()`. Null `_history` in `SelectProfile`
(`Main.Options.cs:12-50`, beside the existing `InvalidateDuoHistory()`) and in `BuildMenu`. This is
exactly the cache-and-invalidate shape `_duoRaces` / `_duoRecord` / `_profileKeys` already use.

---

## 6. The stats trend graph draws one line segment per run ever recorded, every frame — MED

`StatsAggregate.AccuracyTrend` gains one entry per run in history (`StatsAggregator.cs:110`), and
`DrawStats` walks all of it every frame (`Main.Results.cs:526-542`): `trend.Min()`, `trend.Max()`,
then a `DrawLine` per point — into a graph that is **400 px wide**.

```
  100 runs ->    99 DrawLine/frame ->  23,760 draw calls/s at the 240 fps cap
1,000 runs ->   999 DrawLine/frame -> 239,760 draw calls/s
4,000 runs -> 3,999 DrawLine/frame -> 959,760 draw calls/s
```

Past ~400 runs every extra segment is sub-pixel: it costs frames and shows the player nothing.

**Fix (concrete):** downsample once, where the aggregate is built. In `StatsAggregate.Build`, after
the per-run loop, if `AccuracyTrend.Count > 400`, replace it with 400 bucket means (
`int stride = (Count + 399) / 400`, average each stride window). Same shape of curve, bounded work,
and `Min`/`Max` then run over 400 values instead of N. (Note: r4-perf §9 — the *constant-cost* LINQ
in `DrawStats` — is still unapplied; lines 443-448, 467, 483 and 533 all still run per frame. Worth
folding in at the same time.)

---

## 7. Every song preview rebuilds the entire Godot audio bank on the main thread — MED

Dwell 0.7 s on a song and `BuildOjnPreview` (`Main.Menu.cs:540-555`) calls
`KeysoundBank.FromSamples(data.Samples)`, which constructs **one Godot `AudioStream` per sample**
(`KeysoundBank.cs:31-48`) plus **64 fresh `AudioStreamPlayer` nodes** (`CreatePools`,
`KeysoundBank.cs:50-64`) — then `StopPreview` (`Main.Menu.cs:524-538`) `QueueFree`s the lot on the
next arrow press.

Measured sample counts in Tom's library:

```
o2ma1136.ojm   4 MB ->  169 samples      o2ma713.ojm  1 MB -> 161 samples
o2ma521.ojm   11 MB ->  999 samples      o2ma426.ojm  7 MB -> 126 samples
o2ma707.ojm    8 MB ->  596 samples
```

Up to **999 `AudioStreamOggVorbis` objects + 64 nodes created and destroyed per hover**, on the main
thread (Godot objects cannot be built off-thread), at the 240 fps menu cap. And this happens on an
OJN-cache *hit* too — `_ojnCache` only caches the parse, never the Godot side, so `HOW_TO_TEST.md`'s
promise that "the last 4 songs are cached for instant re-hover" is not what actually happens: the
expensive half is redone every time.

**Fix (concrete):** cache the built bank next to the parsed data. Extend the cache record to
`OjnData(Dictionary<int, OjmSample> Samples, OjnPlayableChart Playable, KeysoundBank? Bank)`, build
the bank once in `FinishOjnLoad`/`BuildOjnPreview` and store it, and have `CacheOjn`'s eviction path
(`Main.cs:299-322`) `QueueFree()` the evicted bank exactly as `GetCover` disposes its evicted texture.
Cheaper first step if that is too invasive: keep **one** long-lived preview `KeysoundBank` child,
create its 64 players once in `_Ready`, and give it a `SetStreams(Dictionary<int, AudioStream>)` that
swaps `_streams` — that alone removes 64 node create/destroy cycles per hover.

---

## 8. The density sparkline re-parses the OJN from disk inside `_Draw` — MED

`GetDensityCurve` (`Main.Menu.cs:1071-1095`) is called from `DrawMenu` (line 1394). On a cache miss it
runs `OjnConverter.Convert(slot.Ojn, slot.OjnDiff)`, and `OjnConverter.Convert` calls
`OjnParser.ParseEvents`, which **opens and reads the `.ojn` file** (`OjnParser.cs:155-161`). So a
selection change does file IO + a full event parse + `ChartAnalysis.DensityCurve` **inside the draw
call**.

Measured over 12 songs spread across the library:

```
o2ma1136.ojn  1121 notes -> 8.9 ms      o2ma435.ojn  712 notes -> 5.0 ms
o2ma491.ojn   1281 notes -> 2.2 ms      o2ma164.ojn  591 notes -> 0.6 ms
--> avg 3.1 ms, max 8.9 ms per selection change
```

The frame budget at 240 fps is 4.2 ms, so one arrow press can cost two dropped frames — and the cache
is a **16-entry FIFO** (line 1089), so paging down 17 songs and back re-does every one of them. Held
arrow-key scrolling through 714 songs is a stutter per row.

**Fix (concrete):** move it off the draw path and give it the LRU the OJN cache already has. Call
`GetDensityCurve(RowSlot(_menuIndex))` once from `ResetPreviewDwell()` (`Main.Menu.cs:517-522`) —
which already fires on every selection change — and have `DrawMenu` read `_curveCache` only, drawing
nothing when the key is absent. Raise the cap to 64 curves (a curve is 96 floats = 384 bytes; 64 of
them is 24 KB) and touch-on-hit like `CacheOjn` does, so backtracking is free. Better still: the
preview already runs `LoadOjnDataAsync` in the background for the same slot — hand the curve back
from that task.

---

## 9. Cover art is a 48-entry FIFO of full-size 800×600 textures — MED

`GetCover` (`Main.Menu.cs:1512-1537`) decodes the embedded JPEG and keeps the **full-size** texture
(the code's own note: *"covers are ~1.9 MB each"*, 800×600 per the aspect comment at line 1388), up to
48 of them — **~91 MB resident** once browsed — and evicts **FIFO**, not LRU
(`_coverOrder.RemoveAt(0)`, line 1534).

That matters most for Mia. Her profile draws a 36 px thumbnail on **every visible row**
(`Main.Menu.cs:1306-1312`), so a full 1.9 MB texture is being kept to fill a 36-px box, and scrolling
past 48 songs and back re-decodes every cover — a synchronous JPEG decode + texture upload, on the
draw path, per row. She scrolls a lot; that is where the stutter comes from.

**Fix (concrete):** two small changes in `GetCover`. (a) LRU instead of FIFO: on a cache hit, do
`_coverOrder.Remove(path); _coverOrder.Add(path);` before returning — the exact touch `CacheOjn`
already does (`Main.cs:301-306`). (b) Shrink before uploading: after `LoadJpgFromBuffer` succeeds,
`img.Resize(320, 240, Image.Interpolation.Bilinear)` — still sharp at the 240 px detail-pane size and
far more than the 36 px row needs, and it takes the resident cost from ~91 MB to ~15 MB.

---

## 10. Endless mode writes a full replay and re-reads the whole history on every loop — MED

`Main.cs:741-755`: when a run ends with `_endless` set, the game calls `SaveRunArtifacts()` (a 171 KB
replay file), then `LoadBests()` (a full `PlayHistory.LoadAll` — 33 ms at 1 000 lines), waits 2 s and
restarts. Endless is the mode designed to be left running; over an evening of a 2.5-minute song that
is ~190 replay files (~32 MB) and ~190 full history re-parses, none of which anyone will ever open.

**Fix (concrete):** two lines. In `SaveRunArtifacts` (`Main.cs:1358-1388`), skip the replay body when
looping — keep the history line (that is what feeds the ● marker, personal bests and the stats table)
but write `_replayPath = ""` and skip `File.WriteAllText` when `_endless` is true; the results screen
already handles an empty `_replayPath` (`Main.Results.cs:236`). And in the endless branch replace
`LoadBests()` with an in-memory update of the single `_bests[summary.ChartKey]` entry that just
changed — which finding 5's cached history makes trivial.

---

## 11. `HitRecord.Tier` is a string, and it multiplies every cost above — LOW (invisible, but real)

`HitRecorder.Add` writes `Tier = e.Tier.ToString()` (`HitRecorder.cs:32`) — a fresh heap string per
judgement — and every consumer then does string comparisons: `StatsAggregate.Build` tests
`r.Tier is "Bad" or "Miss"` in four separate places (`StatsAggregator.cs:154, 161, 168, 173`) and
`Main.Results.cs:131-134` maps the string back to an index with `TierIndex`.

At the 4 000-run stats build that is **5.78 M strings on the heap and ~23 M string comparisons** — a
large share of the measured 630 MB. It costs nothing during play (1 500 allocations per song), which
is why it has never shown up; it is purely the archive path that suffers.

**Fix (concrete):** change `HitRecord.Tier` to
`[JsonConverter(typeof(JsonStringEnumConverter))] public JudgementTier Tier { get; set; }`. Default
`JsonStringEnumConverter` naming emits exactly `"Cool"/"Good"/"Bad"/"Miss"`, so **existing replay
files stay readable and newly written ones are byte-identical** — no migration. Then
`Add` becomes `Tier = e.Tier`, the four `StatsAggregator` tests become
`r.Tier is JudgementTier.Bad or JudgementTier.Miss`, and `TierIndex` becomes `(int)rec.Tier`. One
test helper needs updating: `tests/GradeAndDensityTests.cs:20` builds records with a string tier.

---

## Checked and found healthy

Recorded so a future audit does not re-litigate them:

- **No in-memory leak.** 20 s idle on the song list: working set 597 → 593 MB, flat.
- **OJN cache is correctly bounded**, by entries *and* bytes, with real LRU touch-on-hit
  (`Main.cs:299-333`). With Tom's library (avg 6.25 MB of OGG samples per song) the 8-entry cap binds
  long before the 256 MB budget: ~50 MB typical resident. r4-perf §10 is properly applied.
- **`_bursts` / `Side.Bursts`** are trimmed from the front by song time on every draw
  (`GameSession.cs:470-472`, `DuoSession.cs:480-482`) — no growth across a long run, and a new
  `GameSession` per restart resets them anyway.
- **`_zones`** is cleared and rebuilt every `_Draw` (`Main.cs:1517`) — bounded, though it does churn
  ~22 closures a frame (see finding 1).
- **`JudgeEngine.Sweep`** returns a shared `Empty` list on zero-event frames (`JudgeEngine.cs:49, 168`)
  — no garbage in the judge core at 1000 fps.
- **`AudioClock` drift stats** use Welford (`AudioClock.cs:151-154`) — O(1), never a growing sample
  list, so σ stays honest for the whole run.
- **Endless restart does not reload audio**: `RestartSession` reuses `_keysoundBank` and
  `_keysoundPlayable` (`Main.cs:1308-1320`) — correct.
- **`_curveCache` / `_coverCache` / `_ojnCache` / `_profileKeys` / `_namedCache` / `ArtCache`** are all
  capped or naturally tiny; `_taps` is cleared at wizard start (`Main.Options.cs:395`).
- **Teardown** releases the banks, the OJN cache and the cover textures on quit (`Main.cs:502-532`)
  and flushes deferred settings first.
- **`SharedState`/settings writes are atomic** (write-tmp-then-`File.Move`), and `PlayHistory.Append`
  repairs a torn final line before appending (`PlayLog.cs:191`) — a crash after ten hours cannot
  corrupt two runs.

---

## Suggested order

1. **Finding 1** (frame cap) — biggest felt effect, smallest diff, and it buys headroom for
   everything else.
2. **Findings 3 + 2** (prune replays, then window the stats screen) — together they take the 1000th
   song from "6-second hang and 755 MB" to bounded, and they are the only findings that get *worse*
   with time.
3. **Findings 4 + 5** (results mean/σ, history cache) — two small, well-precedented caches.
4. **Findings 8 + 9** (density curve off the draw path, cover LRU + downscale) — the scrolling
   stutter Mia feels.
5. **Findings 6, 7, 10, 11** as time allows.
