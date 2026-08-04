# a-audio — audio pipeline audit (round 5)

Scope: `KeysoundBank.cs`, `AudioClock.cs`, `Core/Ojn/OjmParser.cs`, `Core/Ojn/OjnParser.cs`,
`Core/Ojn/OjnConverter.cs`, `Core/Ojn/ChartRemixer.cs`, `GameSession.cs`, `DuoSession.cs`,
`Main.cs` (`_Process`, `ApplyVolume`, `BeginRun`, `PauseRun`, `RestartSession`, `FinishOjnLoad`,
`RekeyAudio`), `Main.Menu.cs` (preview), `Main.Options.cs` (offset wizard), `client/project.godot`.

Verified clean (no finding raised):
- Master volume **is** applied consistently. `ApplyVolume` (Main.cs:882) squares the slider and
  writes bus 0; every voice — keysound pool, BGM pool, backing-track `_player`, metronome, preview
  — is on `"Master"` (bus 0), so one curve governs everything. `SelectProfile` (Main.Options.cs:46)
  calls it on every boot path, so the persisted value is live before the menu draws.
- `JudgeEngine.Sweep` is safe against a backwards clock (the `AudioClock` desync snap). `NextNote`
  only ever advances past `Done`, and a smaller `songTimeMs` simply fails `Missed()`. No
  double-judge, no cursor corruption.
- `AudioClock`'s `Math.Max` monotonic clamp is inert in practice: with `Tau = 0.15`,
  `drift * alpha ≈ drift * dt/0.15`, which only exceeds a whole frame step at `|drift| > 150 ms` —
  well past the 50 ms snap threshold. It cannot freeze the clock.
- `MonoClock` pause/resume is correct (epoch shift), and `KeysoundBank.SetPaused` / `StopAll`
  correctly clear `StreamPaused`, so no voice can come back from a pause stuck silent.
- Every menu exit except one calls `StopPreview()` before changing `_state` (see finding 5).

---

## 1. [HIGH] The audio offset cancels out completely on O2Jam and BMS songs — calibration is a placebo there, and the music is permanently late against the notes

`Main.cs:733,738` feed the session `clockMs - _settings.AudioOffsetMs`, and `Main.cs:1269` judges
presses at `_clock.NowMs - _settings.AudioOffsetMs`. For `MonoClock` songs (every `.ojn` and `.bms`
— i.e. essentially the whole library) **the same shifted value also drives sound scheduling**,
because `GameSession.Update` (GameSession.cs:173) and `DuoSession.Update` (DuoSession.cs:255)
compare the BGM/keysound schedule against that same `judgedTimeMs`.

Work it through with wall time `W`, offset `off`, chart time `T`, hardware output latency `L`:

| quantity | wall time |
|---|---|
| note reaches the judge line (drawn from `_songTimeMs`) | `T + off` |
| scheduled sound **emitted** (`Bank.Play`) | `T + off` |
| scheduled sound **heard** | `T + off + L` |
| press judged `delta = 0` requires | `W = T + off` |

`off` appears on both sides of every row, so it divides out. Consequences:

- The Offset Wizard (`Main.Options.cs:387-441`) measures a real number against the metronome on an
  `AudioClock`, saves it machine-wide, flashes "OFFSET +34.0 ms APPLIED" — and it changes **nothing
  whatsoever** on O2Jam songs. It only works for library/test charts (backing-track `AudioClock`).
  The comment at Main.Options.cs:434-435 asserts MonoClock songs "never had the problem"; they do.
- The residual desync is `L` (Godot's default 15 ms + driver, see finding 4): the note is drawn at
  the line ~15-30 ms **before** you hear it. To score COOL you must press before the music. That is
  exactly the "feels slightly off and I can't fix it" symptom, and no setting in the game addresses it.

**Fix (concrete).** Split "judged time" from "audio emission time". Add
`public double AudioLeadMs { get; init; }` to `GameSession` and `DuoSession`, set it from
`_settings.AudioOffsetMs` in `BeginSession` (Main.cs:367-390), and change the two scheduler loops:

- GameSession.cs:173 → `while (_bgmIndex < bgm.Count && bgm[_bgmIndex].TimeMs <= judgedTimeMs + AudioLeadMs)`
- DuoSession.cs:255 → `while (_scheduleIndex < _schedule.Count && _schedule[_scheduleIndex].t <= judgedTimeMs + AudioLeadMs)`

Also relax the end-of-song guards that read the same indices (GameSession.cs:185, DuoSession.cs:272)
— they still work, the schedule just drains `off` ms earlier. Leave `PlayKeysound` on press alone;
it is already as early as physically possible. Then re-word the wizard's help line
(Main.Options.cs:453) since the number now genuinely lands on every song type.

Risk: med — it changes when sound comes out on every keysound song, so it wants a real play-test
with the wizard run first. The 118 Core tests do not cover this path at all (it is Godot-side).

---

## 2. [HIGH] Duo plays the entire song — every keysound included — through the 16-voice BGM pool, while the 48-voice keysound pool sits completely idle

`DuoSession` builds one flat schedule of note keysounds **and** BGM slices
(DuoSession.cs:188-193) and then fires all of it with `bgm: true`:

```csharp
_bank?.Play(sample, vol, bgm: true);        // DuoSession.cs:258
```

`KeysoundBank` sizes its two pools deliberately — `PoolSize = 48` for keysounds, `BgmPoolSize = 16`
for BGM, and the doc comment on `Play` says the split exists precisely so "a flurry of keysounds can
never steal the voice carrying the background music". Duo defeats that by construction: the whole
song is forced through the 16 voices, and the 48 are never touched. On any real HX chart that is
guaranteed, continuous voice stealing — samples cut off mid-decay, BGM slices truncated, the music
audibly stuttering. This is the mode Tom and Mia actually play together.

**Fix (concrete).** Keep the origin flag when building the schedule and pass it through:

```csharp
private readonly List<(double t, int sample, float vol, bool bgm)> _schedule = new();
...
foreach (ChartNote n in source.Notes)
    if (audio.NoteSounds.TryGetValue(n, out KeysoundRef s))
        _schedule.Add((n.T, s.SampleId, s.Volume, false));   // keysound pool
foreach (BgmEvent b in audio.Bgm)
    _schedule.Add((b.TimeMs, b.SampleId, b.Volume, true));   // BGM pool
_schedule.Sort((a, b) => a.t.CompareTo(b.t));
...
(double _, int sample, float vol, bool bgm) = _schedule[_scheduleIndex];
_bank?.Play(sample, vol, bgm);
```

Risk: low — one tuple field and one argument; nothing about judgement or layout moves.

---

## 3. [HIGH] `BgmPoolSize = 16` is undersized for the channel that carries the music, and every fold/remix path dumps *more* notes into it — Mia's 3-key play is the worst case

`KeysoundBank.cs:13`. O2Jam songs have no backing track: the BGM channel is a stream of overlapping
sample slices, often several seconds each. 16 simultaneous voices is not enough for that on its own.
Three code paths then pile note keysounds on top of it:

- `Main.RekeyAudio` (Main.cs:413-417) — every note the lane fold could not place is **demoted to BGM**.
- `ChartRemixer.ThinNotes` (ChartRemixer.cs:89) — every thinned note is demoted to BGM.
- `DuoSession` — everything (finding 2).

`DuoChart.ToLanes` at 3 lanes merges columns 0+1, 2+3+4 and 5+6 and drops anything landing inside an
active hold (DuoChart.cs:105-110), so on a chorded 7-key chart a large fraction of the notes end up
in `dropped`. Mia plays at 3K. Her songs are therefore the ones asking 16 voices to carry most of
the music — the exact configuration where dropouts are loudest, for the player least able to say
what is wrong.

**Fix (concrete), cheapest first.** Raise `BgmPoolSize` to 48 (matching `PoolSize`) and `PoolSize`
to 64; 112 `AudioStreamPlayer` nodes is trivial next to the 1000 fps draw loop this game already
runs. Structurally better, if you want it done once: replace both pools with a single
`AudioStreamPlayer` holding an `AudioStreamPolyphonic { Polyphony = 128 }` and call
`AudioStreamPlaybackPolyphonic.PlayStream(stream, 0, volumeDb)` per voice — that is what the class
exists for, it removes the `Playing`-polling voice search in `Play` entirely, and its `bus` argument
also gives you finding 8 for free.

Risk: low for the pool-size bump.

---

## 4. [HIGH] Nothing in the project sets the audio output latency, so every keypress→sound path pays Godot's 15 ms default

`client/project.godot`'s `[audio]` section sets only `driver/mix_rate=44100`. Its comment ("smaller
mix chunks = finer audio clock granularity; raise if audio crackles") reads as if buffer size were
being tuned, but `driver/output_latency` is absent — so it is Godot's default **15 ms**, on top of
whatever the WASAPI device adds. That is the single largest controllable term in the chain
keypress → `_UnhandledInput` → `GameSession.Press` → `Bank.Play` → speaker, and it dwarfs the ≤1 ms
input quantisation that `Engine.MaxFps = 1000` was set to eliminate (Main.cs:95).

It also feeds `AudioClock.RawMs()` (AudioClock.cs:123) via `AudioServer.GetOutputLatency()`, so it
sets the size of the desync in finding 1.

**Fix (concrete).** Add to `[audio]` in `client/project.godot`:

```ini
; keypress→sound latency. 15 is the Godot default; 10 is comfortably safe on WASAPI and
; takes ~5 ms off every hit. Raise back toward 15-20 if the mix crackles under a dense chart.
driver/output_latency=10
```

Then verify with the M0 readout that `DriftStdDevMs` has not worsened, and re-run the Offset Wizard
(the measured number should drop by roughly the same amount). If you want it tunable without an
editor, expose it as a Settings row that writes
`ProjectSettings.SetSetting("audio/driver/output_latency", n)` — but the project-file default is the
change that matters.

Risk: low, and instantly reversible.

---

## 5. [MED] Pressing `T` for Stats leaves the song preview running un-ticked; coming back fires the entire backlog of keysounds in a single frame

`Main.Menu.cs:867` — `case Key.T: OpenStats(); return;` is the only menu exit that does **not** call
`StopPreview()`. Compare `Key.F1` on the next line, `Key.P` at Main.Menu.cs:941, the settings zone at
Main.Menu.cs:55 and the profile chip at Main.Menu.cs:96 — all of them stop it.

`PreviewTick` is gated on `_state == State.Menu` (Main.cs:696), but `_previewClock` is a `MonoClock`
reading the wall tick counter and is never paused. So while the Stats screen is open:

- the preview bank stays alive — 64 `AudioStreamPlayer` nodes plus every decoded sample resident;
- the schedule stops advancing while `_previewClock` keeps running;
- on `Esc` back to the menu, the `while` loop at Main.Menu.cs:585 fires **every** event that came due
  during the whole visit, back to back in one frame, before the `done` check at line 591 can stop it.

Result: a burst of dozens of overlapping keysounds the moment the menu reappears.

**Fix (concrete).** `case Key.T: StopPreview(); OpenStats(); return;` — one call, matching every
sibling case. Belt and braces: also clamp the catch-up loop in `PreviewTick` the same way as
finding 7.

Risk: low.

---

## 6. [MED] A song whose keysounds fail to decode plays in total silence, and the only diagnosis is a console warning the player never sees

`KeysoundBank.FromSamples` (KeysoundBank.cs:31-48) swallows every per-sample failure into
`bank.Warnings`, and `ToStream` returns `null` for an unsupported WAV format or bit depth
(KeysoundBank.cs:170-171). `AudioStreamOggVorbis.LoadFromBuffer` also returns `null` on corrupt data
— which is exactly what wrongly-decrypted M30 payloads look like. `Play` then silently returns on
the missing id (KeysoundBank.cs:188).

`Main.cs:1073` pushes the warnings to `GD.PushWarning`, i.e. the console. In a windowed session there
is no console. The failure mode is therefore: full notechart, correct scrolling, correct judgement,
**no sound at all**, and no on-screen hint of why. The BGM schedule still drains (every `Play` is a
no-op), so `Over` still fires and the song "completes" normally.

**Fix (concrete).** In `FinishOjnLoad` (Main.cs:1071-1073), after building the bank:

```csharp
int wanted = data.Samples.Count;
int got = _keysoundBank.SampleCount;
if (got == 0)                       Flash("NO KEYSOUNDS DECODED — THIS SONG WILL BE SILENT");
else if (got < wanted * 0.9)        Flash($"{wanted - got} OF {wanted} KEYSOUNDS FAILED — EXPECT GAPS");
```

`SampleCount` already exists (KeysoundBank.cs:21). Do the same in `StartBmsSession`
(Main.cs:1113-1116). Optionally keep the count on the session and print it once on the results
screen so a partly-broken song is diagnosable after the fact.

Risk: low.

---

## 7. [MED] One frame hitch replays the whole backlog of scheduled sounds at once

Both schedulers are unbounded catch-up loops:

```csharp
while (_bgmIndex < bgm.Count && bgm[_bgmIndex].TimeMs <= judgedTimeMs)   // GameSession.cs:173
while (_scheduleIndex < _schedule.Count && _schedule[_scheduleIndex].t <= judgedTimeMs)  // DuoSession.cs:255
```

Any stall — a GC pause, a cover-texture decode, the Theme Studio rebuilding a skin mid-song, the OS
swapping — means every event that came due during it starts in the same frame, simultaneously. That
both sounds like a gunshot and instantly exhausts whichever pool it lands in (finding 3), so the
next second of real music is stolen too. The right behaviour after a hitch is to skip what is
already gone, not to play it late and all together.

**Fix (concrete).** Skip events that are already stale rather than firing them (150 ms ≈ well past
the MISS window, so nothing musically meaningful is discarded):

```csharp
const double StaleMs = 150;
while (_bgmIndex < bgm.Count && bgm[_bgmIndex].TimeMs <= judgedTimeMs)
{
    BgmEvent e = bgm[_bgmIndex++];
    if (judgedTimeMs - e.TimeMs > StaleMs) continue;   // hitch backlog — drop, don't machine-gun
    _ojnAudio.Bank.Play(e.SampleId, e.Volume, bgm: true);
}
```

Same shape in `DuoSession.Update` and in `PreviewTick` (Main.Menu.cs:585).

Risk: low-med — it changes what you hear after a hitch (by design), so worth one play-test.

---

## 8. [MED] Per-note pan is decoded, carried all the way through the pipeline, and then thrown away — every O2Jam song is collapsed to dead centre

`OjnParser.cs:191-193` decodes the pan nibble into `-1..+1`. `KeysoundRef` and `BgmEvent`
(OjnConverter.cs:3-5) both carry it. `RekeyAudio` (Main.cs:416) and `ChartRemixer` (ChartRemixer.cs:89,143)
are careful to preserve it across folds and remixes. And then `KeysoundBank.Play`
(KeysoundBank.cs:186-208) never reads it — plain `AudioStreamPlayer` has no pan in Godot 4.
`DuoSession` does not even keep the field (DuoSession.cs:85). Charters pan instruments across the
stereo field deliberately; the game plays every one of them mono-centre. On headphones that is a
clearly audible loss of the arrangement.

**Fix (concrete), cheap version.** Quantise pan to five fixed buses built once in `CreatePools`:

```csharp
// buses "pan-2".."pan+2" at pan −1, −0.5, 0, +0.5, +1, each an AudioEffectPanner sending to Master
private static readonly float[] PanSteps = { -1f, -0.5f, 0f, 0.5f, 1f };
// in Play(...): choose the nearest step and set player.Bus before player.Play()
```

Then thread the pan through: `Play(int sampleId, float volume, float pan, bool bgm = false)`,
`sound.Pan` at GameSession.cs:193, `bgm[_bgmIndex].Pan` at GameSession.cs:175, and restore the pan
field in `DuoSession._schedule`. If finding 3's polyphonic rewrite happens, `PlayStream` takes a
`bus` argument directly and this becomes a one-liner.

Risk: med — new bus plumbing, and a bus misconfiguration is silence. Verify with `--autotest-ojn`
plus a listen.

---

## 9. [MED] Every song preview decodes its whole sample bank on the main thread — a visible hitch each time the selection settles

The parse/decrypt is correctly off-thread (`LoadOjnDataAsync`, Main.cs:286-295), but
`BuildOjnPreview` (Main.Menu.cs:543) calls `KeysoundBank.FromSamples`, which must run on the main
thread and does an `AudioStreamOggVorbis.LoadFromBuffer` (or `AudioStreamWav` build) for **every**
sample in the song, plus 64 node creations, in one frame. A keysound-heavy OJN is hundreds of
samples and tens of MB. Worse, the cache-hit path (`StartPreview`, Main.Menu.cs:621) calls
`BuildOjnPreview` **synchronously** — so re-visiting a song you already previewed hitches
immediately, with no loading state to hide it.

Menus run at 240 fps; a multi-hundred-millisecond stall every 700 ms of dwell is very visible while
arrowing through a song list.

**Fix (concrete).** Make bank construction incremental for the preview path: build the pools
immediately, then decode ~24 samples per `_Process` frame from a pending queue, and start the
schedule once the samples due in the first second exist. `_previewSkipMs` already jumps 30% into the
song, so the set actually needed at start-up is small — decode those first, sorted by first-use
time, and let the rest stream in. Keep `FinishOjnLoad`'s use of `FromSamples` synchronous; that one
is behind the Loading screen and is fine.

Risk: med — the change is in Godot-object lifetime, needs care that a half-built bank can never be
handed to `Play`.

---

## 10. [MED] `AudioClock`'s 50 ms desync snap is silent, unmeasured, and larger than the entire COOL window

`AudioClock.cs:156` — `if (Math.Abs(drift) > 50.0) _smoothedMs = raw;`. A snap instantly moves song
time by up to 50+ ms in either direction. `Sweep` survives it (verified above), but the player does
not: a mid-pattern jump larger than the COOL window converts a clean run into a burst of BAD/MISS
that they cannot account for, and the run is then written to history as if they had played it.

The M0 instrumentation tracks `LastDriftMs` and `DriftStdDevMs` — but a snap is not counted
anywhere, and worse, the snapped sample is folded into the same Welford accumulator
(AudioClock.cs:151-154), so a session with three violent resyncs and one with none can report
similar σ. This is the metric the M0 clock quality gate rests on.

**Fix (concrete).** Add `public int SnapCount { get; private set; }` incremented in the snap branch,
exclude snapped samples from the drift accumulator (move the Welford update into the `else`), expose
it on `IClock` alongside `DriftStdDevMs`, and print it in the in-song M0 readout and on the results
screen when non-zero ("audio resync ×3 — timing may be unreliable"). Affects library/test charts
(the `AudioClock` songs); OJN/BMS on `MonoClock` report zero, which is correct.

Risk: low — instrumentation only, no behaviour change.

---

## 11. [LOW] The OJM reader trusts chunk sizes from the file and allocates them blind

`OjmParser.cs:119` (`r.ReadBytes(size)` in `ParseM30`), `OjmParser.cs:173`
(`r.ReadBytes(chunkSize)` in the OMC WAV loop) and `OjmParser.cs:201` (the OGG loop) all allocate a
buffer of exactly the size the file claims. `ParseM30` guards the 52-byte header read
(OjmParser.cs:108) but not the payload; `ParseOmc` has no guard at all. A truncated or corrupt
`.ojm` — the kind that turns up in a downloaded song pack — asks for an arbitrary allocation, up to
`int.MaxValue`. It runs inside `Task.Run`, so the best case is a faulted task and a menu error; on a
commit-limited machine an OOM here is not something to leave to chance.

**Fix (concrete).** Clamp every payload read to what is actually left:

```csharp
int Remaining() => (int)Math.Min(int.MaxValue, r.BaseStream.Length - r.BaseStream.Position);
...
if (size < 0 || size > Remaining()) throw new InvalidDataException($"sample {i}: bad chunk size {size}");
```

Apply at all three read sites, and validate `oggStart`/`fileSize` against `r.BaseStream.Length` at
OjmParser.cs:149-150. `Core` is the tested assembly, so this is directly coverable by a new xunit
case with a truncated fixture.

Risk: low.

---

## 12. [LOW] A loaded song is resident twice — raw sample bytes in the OJN cache and decoded streams in the live bank

`_ojnCache` keeps `OjnData.Samples` (the raw decrypted byte arrays) with a 256 MB budget
(Main.cs:325), and `KeysoundBank.FromSamples` builds `AudioStream` objects that hold their own copy
of the same payload — `AudioStreamWav.Data = s.Data` shares the array, but
`AudioStreamOggVorbis.LoadFromBuffer` re-packetises into engine-side memory. During play, the
current song's audio therefore exists in both. The eviction loop also always keeps the song just
cached (Main.cs:319), so the floor is one full extra copy of the heaviest song. `Teardown`
(Main.cs:519-521) clears the cache correctly at quit, and `FreeKeysoundBank` (Main.cs:1336-1343) is
sound, so this is footprint, not a leak.

**Fix (concrete).** Once a bank has been built from an entry, drop that entry's `Samples` payload
from the cache and keep only its `Playable` (the chart + schedule, which is what makes a restart
instant); re-parse the OJM on a genuinely new load — it is already off-thread and behind the Loading
screen. Alternatively, subtract the live song's bytes from `_ojnCacheBytes` accounting so the budget
reflects real resident memory rather than half of it.

Risk: low, but re-time a restart afterwards (`R`) — that is the case the cache exists for.
