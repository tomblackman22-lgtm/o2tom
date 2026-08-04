# r3 — GAME FEEL audit (o2Tom)

Reviewer: feel / rhythm-game specialist. Date 2026-08-04.
Scope: `client/src/Game/GameSession.cs`, `DuoSession.cs`, `ComboStyles.cs`, `AudioClock.cs`,
and the `State.Playing` path in `Main.cs`.

**Respected as locked:** judgement semantics, hardcoded base UI (black lanes, no key beams,
hue-cycling accent), numbers-only combo, classic note colours, the *position* of the judge line
(`_judgeY`), the segmented gauge, profiles, FPS policy. Nothing below moves the landing point.

Ranked by how much each one changes what the player feels.

---

## F1 — `AudioClock` keeps drift-correcting after the audio stream ends; the song clock snaps to 0 and the run never finishes

**Where:** `client/src/Game/AudioClock.cs:113-136` (`RawMs`, `Update`), reached from
`Main.cs:2013 StartLibrarySession` / `Main.cs:1998 StartTestSession`.

`Update()` only bails on `!_running || _paused`. It never checks `_player.Playing`. Godot's
`AudioStreamPlayer.GetPlaybackPosition()` returns **0** once the stream has finished, so as soon as
the backing track runs out:

```
raw   = 0 + timeSinceLastMix - outputLatency   ≈ 0
drift = raw - predicted                        ≈ -songLengthMs
|drift| > 50  →  _smoothedMs = raw             ≈ 0     // snap to the start of the song
```

`GameSession.Over` is `_songTimeMs > _finishedAt`, and `_finishedAt` was set to
`lastNote + 1500` (`GameSession.cs:151-152`). If the audio ends inside that 1.5 s tail — which is
exactly the case for the librosa-generated "own audio" library charts, whose last note sits near the
end of the track — the clock is pinned near 0 every frame, `Over` never becomes true again, and the
playfield sits empty and frozen until the player hits Esc. Even when it does not hang, the last
second of the song has a clock that jumps backwards by minutes.

**Fix:** free-run the clock once the hardware has nothing left to report.

```csharp
public double Update(double frameDeltaSeconds)
{
    if (!_running || _paused) return _smoothedMs;
    double predicted = _smoothedMs + frameDeltaSeconds * 1000.0;
    if (!_player.Playing) { LastDriftMs = 0; return _smoothedMs = predicted; }  // stream ended — extrapolate
    ...
}
```

Related, same area: `FinishSession` (`Main.cs:2423-2432`) hard-cuts `_player.Stop()` on the same
frame it switches to `State.Results`. Worth a ~320 ms (`UiTokens.Slow`) volume ramp on the player
before `Stop()` so songs do not get guillotined.

**Impact:** high · **Risk:** low

---

## F2 — Every keypress is timestamped with *last frame's* clock value, so hits are judged systematically early

**Where:** `Main.cs:2346` (`double judged = _clock.CurrentMs - _settings.AudioOffsetMs;` in
`PlayingInput`), `Main.cs:2519` (the calibration wizard's tap), `AudioClock.cs:138`
(`CurrentMs => _smoothedMs`).

Godot delivers input in `_unhandled_input` **before** `_process` runs. `AudioClock.CurrentMs`
returns the cached `_smoothedMs`, which is only advanced inside `Update()` — called from
`_Process`. So a press is stamped with the clock as it stood at the *previous* frame boundary:
every hit is recorded 0…1 frame earlier than it happened, mean ≈ half a frame, and the error is
pure jitter frame-to-frame rather than a constant the player can learn.

At the in-song 1000 fps cap that is ~0.5 ms. But the cap is a *ceiling*, not a guarantee — a dense
chart, a window drag, or a GC pause drops the real rate, and the bias grows with it. It is also
baked into calibration: the offset wizard runs on `AudioClock` and measures taps the same way
(`Main.cs:2476-2519`), so the measured `AudioOffsetMs` inherits the bias and then applies to *every*
song, including the `MonoClock` (OJN/BMS) ones that do not have the problem themselves. This is the
textbook "engine is provably correct but it feels early" shape.

**Fix:** add a live-extrapolating accessor to `IClock` and use it for input only.

```csharp
// AudioClock
private ulong _lastUpdateUsec;
// in Update(), after computing _smoothedMs:  _lastUpdateUsec = Time.GetTicksUsec();
public double NowMs => !_running || _paused ? _smoothedMs
    : _smoothedMs + (Time.GetTicksUsec() - _lastUpdateUsec) / 1000.0;
// MonoClock: public double NowMs => CurrentMs;   // already live
```

Then `Main.cs:2346` and `Main.cs:2519` read `_clock.NowMs - _settings.AudioOffsetMs`. Drawing keeps
using `CurrentMs` so the visuals stay frame-coherent.

**Impact:** high · **Risk:** low

---

## F3 — Notes keep sliding for ~150 px *past* the judgement line in solo, dragging the eye down

**Where:** `GameSession.cs:356-384`, specifically `:381`
`if (headY < -30 || headY > _h + 60) continue;` and the LN branch at `:367-378`.

Locked rule 5 says *notes vanish at the line*. In solo they do not: an un-judged note is drawn until
`headY > _h + 60`, i.e. it travels the full 96 px below `_judgeY` (`:269`, `_judgeY = _h - 96`) plus
another 60, right across the key console, for the whole MISS window before the sweep marks it Done.
Long-note bodies do the same — `Math.Max(4, headY - tailY)` (`:374`) extends the bar below the line.
The black lane rect is drawn full height (`:282`), so there is a visible runway to fall into.

`DuoSession` already fixes exactly this and says so in its own comment (`DuoSession.cs:304-306`,
"it used to fly on over the name plates"). Solo was left behind.

Why it hurts: the eye tracks the note it is about to miss *below* the target. That is the classic
cause of creeping-late timing on the notes that follow.

**Fix:** port the duo clip verbatim into `GameSession.Draw`:

```csharp
if (note.Chart.IsLong)
{
    float tailY = BeatToY(_tailBeats[i], songBeat);
    if (tailY - 20 > _judgeY) continue;               // whole hold has crossed
    if (note.State == NoteState.Holding) headY = _judgeY;
    float bodyBottom = Math.Min(headY, _judgeY);      // clip body to the line
    if (bodyBottom > tailY)
        c.DrawTextureRect(_skin.LnBodyByCol[col], new Rect2(x, tailY, w, Math.Max(4, bodyBottom - tailY)), false);
    c.DrawTextureRect(noteTex, new Rect2(x, tailY - 20, w, 20), false);
    if (note.State != NoteState.Holding && headY - 20 <= _judgeY)
        c.DrawTextureRect(noteTex, new Rect2(x, headY - 20, w, 20), false);
}
else
{
    if (headY < -30) break;
    if (headY - 20 > _judgeY) continue;               // fully past the line → gone
    c.DrawTextureRect(noteTex, new Rect2(x, headY - 20, w, 20), false);
}
```

Optionally also end the black field at the console (`c.DrawRect(new Rect2(_fieldLeft, 0, fieldW,
_judgeY + 2), Colors.Black)`) so there is visibly nowhere below the line to look, as in duo.
`_judgeY` itself is untouched.

**Impact:** high · **Risk:** low

---

## F4 — The combo/judgement punch animates by changing the integer font size, so it steps and re-rasterises instead of gliding

**Where:** `ComboStyles.cs:296` (`int size = (int)(sizePx * animScale);`) and
`ComboStyles.cs:364` (`int size = (int)(sizePx * (1f + 0.08f * punch));`).

Both animations drive a **truncated integer point size** into `DrawString`. Three consequences:

1. **The motion steps.** The judgement word is 40 px × 1.08 = 3 integer steps across the whole 90 ms
   punch, and duo's word is 34 px (`DuoSession.cs:371`) → 2 steps. At 1000 fps you get long runs of
   identical frames with an abrupt jump between them. It reads as a stutter, not a hit.
2. **Glyph churn.** A dynamic font rasterises and caches per size. Sweeping 120→132 during a combo
   punch touches ~13 sizes × 10 digits × whichever of the 8 gallery fonts is selected; every unseen
   pair is rasterised on the frame you hit the note — a hitch precisely on impact.
3. **Horizontal shimmer.** Centring recomputes from `scale = size / 100f` (`:303-307`), so digits
   slide sideways as the size ticks, on top of the scale change.

**Fix:** render at a fixed size and apply `animScale` as a transform about the combo centre.

```csharp
const float RenderPx = ...;                 // = sizePx, unchanged, cast once
int size = (int)sizePx;                     // stable → one cached atlas entry
if (animScale != 1f)
    c.DrawSetTransformMatrix(new Transform2D(0f, new Vector2(animScale, animScale), 0f, center)
        * Transform2D.Identity.Translated(-center));
// ... existing draw ...
c.DrawSetTransformMatrix(Transform2D.Identity);
```

(The italic path already builds a `Transform2D`, so composing scale into that same matrix is the
tidiest form.) Same treatment for `DrawWord`. Bonus: `DrawWord` calls
`font.GetStringSize(...)` every frame (`:368`) — with the size now constant, cache it per
(style, text) like `DigitAdvances` already does for digits.

**Impact:** high · **Risk:** low

---

## F5 — Entering a song is a hard cut with a live clock; only pause-resume gets a countdown

**Where:** `Main.cs:2009-2010`, `:2036-2037`, `:2145-2146`, `:2190-2191` (all four entry points do
`clock.Start(); TickSession(...)` with `_pause = PauseState.None`), `Main.cs:2369-2398`
(`RestartSession`), and the countdown machinery that already exists at `Main.cs:2252-2255` /
`:1172-1181` / `:3165-3171`.

Resuming from pause gets a proper 3-2-1. Starting a song, and — worse — **restarting** one (R,
Enter: the single most-used key in practice) drop you into a running clock with zero warning. The
only cushion is a 200 ms `Void` veil (`Main.cs:3126-3130`) which *hides* live gameplay rather than
preparing you for it, and there is no lead-in: at 4× scroll the visible lookahead is under a second,
so any chart with an early first note has notes already halfway down the field on frame one.

The pause countdown also under-delivers: `DrawPauseOverlay` holds a flat 72 % veil over a frozen
field for the full 3 s and then removes it and starts motion on the same frame (`:3163-3171`). You
never get to read the incoming pattern while it is still.

**Fix (two small changes, reusing what is already there):**

```csharp
// 1. shared entry: after clock.Start(); TickSession(...)
_clock.Pause();
_keysoundBank?.SetPaused(true);
_pause = PauseState.Countdown;
_countdownLeft = 3.0;          // same path as Ctrl-resume; RestartSession inherits it
```

```csharp
// 2. DrawPauseOverlay — fade the veil out over the final second so the field is readable
//    while still frozen, then motion starts from a clear picture
float veilA = _pause == PauseState.Countdown
    ? 0.72f * Math.Clamp((float)_countdownLeft, 0f, 1f) : 0.72f;
DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void with { A = veilA });
```

**Impact:** med · **Risk:** low

---

## F6 — Duo receptors go dark while you are still holding a long note

**Where:** `DuoSession.cs:199` (`Press` sets only `KeyFlashUntil[lane] = t + 90`),
`DuoSession.cs:204-209` (`Release` sets nothing), `DuoSession.cs:422-427` (`DrawHitBar` lights a
lane only if `KeyFlashUntil[lane] > t`).

`GameSession` keeps a `_keyDown[]` array (`GameSession.cs:49, 337`) so the console stays lit for as
long as the key is physically held. `DuoSession.Side` has no equivalent, so during a hold the lane
lights for 90 ms and then goes black while the player is still pressing — the one moment they most
need confirmation that the hold is being counted. It is also the only visual difference between
"holding correctly" and "dropped the hold".

**Fix:** mirror solo.

```csharp
// Side:
public readonly bool[] KeyDown = new bool[JudgeEngine.Columns];
// Press:   s.KeyDown[lane] = true;
// Release: s.KeyDown[lane] = false;
//          s.KeyFlashUntil[lane] = Math.Max(s.KeyFlashUntil[lane], judgedTimeMs + UiTokens.Instant);
// DrawHitBar: if (!s.KeyDown[lane] && s.KeyFlashUntil[lane] <= t) continue;
```

While in there: neither session fires a hit burst for a **BAD** (`GameSession.cs:192`,
`DuoSession.cs:216` both gate on `Cool or Good`). A BAD is a real, note-consuming press, and with no
burst it feels like the key did not register. Emitting a dimmer burst for BAD costs one enum value in
the condition.

**Impact:** med · **Risk:** low

---

## F7 — `Anim.Bounce` peaks 45 ms *after* the note is hit

**Where:** `ComboStyles.cs:292` — `animY = -14f * MathF.Sin((1f - pulse) * MathF.PI);`

`pulse` runs 1 → 0 over `UiTokens.Instant` (90 ms). Substituting: at the instant of the hit
(`pulse = 1`) the displacement is `sin(0) = 0`; it reaches its maximum at `pulse = 0.5`, i.e. 45 ms
*later*, then returns to 0. The combo number therefore starts moving after the sound and the light
have already happened — the entire family of `Bounce` styles (a large slice of the 100-entry gallery,
and the default for Mia's "Unicorn Sparkle", `ComboStyles.cs:129`, used as duo's right-hand style via
`DuoSession.cs:112-116`) reads as lagging the music.

Impulse-style motion wants maximum displacement *at* the event, decaying after.

**Fix:** `case Anim.Bounce: animY = -14f * pulse * pulse; break;`
(or `-14f * MathF.Sin(pulse * MathF.PI * 0.5f)` for a softer settle). Same `pulse` contract, one
line, no other style affected.

**Impact:** med · **Risk:** low

---

## F8 — The audio clock's drift correction is frame-rate dependent and can push the clock backwards

**Where:** `AudioClock.cs:131-134`

```csharp
if (Math.Abs(drift) > 50.0) _smoothedMs = raw;
else                        _smoothedMs = predicted + drift * 0.05;
```

Two problems, both in the "engine is right but it feels wrong" class:

1. **Not monotonic.** The correction is up to `0.05 × 50 = 2.5 ms` while the frame advance at
   1000 fps is `1 ms`. A single negative drift spike (window drag, GC, audio-thread hiccup) makes
   the returned song time *smaller* than the previous frame's. Every note on screen jumps
   backwards by a millimetre or two and then catches up — the notefield shivers, and
   `Engine.Sweep(t)` is fed a time earlier than the one it already processed.
2. **Rate-dependent smoothing.** 5 % *per frame* is a ~20 ms time constant at 1000 fps and a
   ~330 ms time constant at 60 fps. The same rig behaves like a different game when the frame rate
   dips or when the display is capped — which is precisely the "1000 fps vs capped display"
   consistency question.

**Fix:** make the correction time-based and clamp it to keep the clock monotonic.

```csharp
const double Tau = 0.15;                                   // seconds
double alpha = 1.0 - Math.Exp(-frameDeltaSeconds / Tau);   // frame-rate independent
double corrected = Math.Abs(drift) > 50.0 ? raw : predicted + drift * alpha;
_smoothedMs = Math.Max(_smoothedMs, corrected);            // never regress
```

**Impact:** med · **Risk:** low

---

## F9 — Duo redraws the whole chart every frame and allocates a predicate per frame

**Where:** `DuoSession.cs:293-326` (the `for i in 0..Notes.Count` note loop) and
`DuoSession.cs:331` (`s.Bursts.RemoveAll(b => t - b.t0 > UiTokens.Quick)`).

`GameSession` deliberately keeps a `_drawStart` cursor past the leading run of `Done` notes
(`GameSession.cs:64-66, 355`) and deliberately trims bursts by prefix "no closure alloc"
(`GameSession.cs:389-392`). Duo does neither, and it runs **two** sides. Late in a 2 000-note song
each side walks thousands of `Done` entries per frame (`continue` at `:297`, the `break` at `:322`
only fires once a *tap* note is above the screen — a long note in flight defers it), and `RemoveAll`
allocates a closure over `t` on every frame of every side.

At 1000 fps that is measurable frame-time variance and steady Gen-0 pressure — GC pauses are exactly
what turns a correct clock into a stuttery-feeling one, and duo is the mode where two people notice
it at once.

**Fix:** copy the two solo idioms into `Side`.

```csharp
// Side: public int DrawStart;
while (s.DrawStart < notes.Count && s.Engine.AllNotes[s.DrawStart].State == NoteState.Done) s.DrawStart++;
for (int i = s.DrawStart; i < s.Chart.Notes.Count; i++) { ... }

int stale = 0;
while (stale < s.Bursts.Count && t - s.Bursts[stale].t0 > UiTokens.Quick) stale++;
if (stale > 0) s.Bursts.RemoveRange(0, stale);
```

**Impact:** med · **Risk:** low

---

## F10 — Solo and duo now have two different hit structures; solo still uses the old merged plate

**Where:** `GameSession.cs:329-345` vs `DuoSession.cs:408-428`.

The locked structure is *"a bright 4 px judgement line at the landing point, a 6 px gap, then a
recessed key console"*. `DuoSession.DrawHitBar` implements exactly that (4 px line at `_judgeY - 2`,
`PanelGap = 6`, `PanelH = 16` console below) and its doc comment spells out why: *"Merging them into
one thick plate drags the eye to the middle of the block and throws the timing off, which is exactly
what happened."*

`GameSession` still draws the merged version: a 16 px `Raise` plate starting **at** `_judgeY`, the
per-lane receptors filling that same plate, and a **3 px** accent line at `_judgeY - 1`. No gap, and
the receptor flash lights the block the notes land on — the eye is pulled to the middle of a 16 px
slab instead of to a 4 px line. That is the exact failure mode duo was changed to escape, still live
in the mode that gets played most.

**Fix:** port `DrawHitBar`'s structure into `GameSession.Draw` **without moving `_judgeY`**:

```csharp
const float PanelGap = 6f, PanelH = 16f;
// 1. the line — 4px, bright, beat-pulsing, ON the landing point
c.DrawRect(new Rect2(_fieldLeft, _judgeY - 2, fieldW, 4), accent with { A = 0.8f + 0.2f * beatPulse * beatPulse });
c.DrawRect(new Rect2(_fieldLeft, _judgeY + 2, fieldW, 2), accent with { A = 0.22f });
// 2. the console — recessed, below the gap, clearly not the target
float panelY = _judgeY + PanelGap;
c.DrawRect(new Rect2(_fieldLeft, panelY, fieldW, PanelH), UiTokens.Raise);
for (int i = 1; i < Columns; i++) c.DrawRect(new Rect2(_fieldLeft + i * LaneW, panelY, 1, PanelH), UiTokens.Rule);
for (int col = 0; col < Columns; col++)
{
    if (!_keyDown[col] && _keyFlashUntil[col] <= t) continue;
    c.DrawRect(new Rect2(_fieldLeft + col * LaneW + 1, panelY + 1, LaneW - 2, PanelH - 2), accent with { A = 0.6f });
}
```

**Caveat for Tom:** both files were edited within minutes of each other today, so if the *solo* plate
is the version that was just tuned and duo is the stale one, invert this and bring duo back to the
plate instead. Either way they should not disagree — one of the two is currently wrong. The judge
line's Y position stays exactly where it is in both.

**Impact:** med · **Risk:** med (locked-area adjacent — confirm which side is canonical first)

---

## Also noted (not raised as separate findings)

- `GameSession.AutoplayStep` uses `_keyFlashUntil[col] = t + 100` (`:214`) where the human path uses
  `+120` (`:164`) — cosmetic inconsistency in the autoplay/demo look only.
- `HiSpeed` changes mid-song teleport the whole notefield (`Main.cs:2290-2299`). A 120 ms lerp
  toward the new speed would make `+`/`-` feel like a dial rather than a jump cut. Deliberate in most
  games; listed only for completeness.
- Combo appears from 2 (`GameSession.cs:596`, `DuoSession.cs:356`). O2Jam shows it from 1.
- `_lastEventShownAt` / `_comboPopAt` are stamped from `_songTimeMs` (last `Update`) rather than the
  event's own `SongTimeMs` (`GameSession.cs:184, 196`). Sub-millisecond at 1000 fps; would matter if
  the frame rate ever dropped materially.
