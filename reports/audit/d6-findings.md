# D6 — charter / Python tooling

**Method.** Four finder agents (analyzer parity with the C# engine; format-port parity; drill
generation; robustness), then two verifiers per finding — one refuting the parity break, one
judging whether it corrupts an output Tom actually uses. 16 deduped findings. **The first launch
lost all four finders to a session limit and returned an empty result — recorded here because an
empty audit result is not a clean bill, and the campaign nearly took it as one.** The re-run
completed its finders; 16 verifier agents then died on usage credits, stranding six findings
UNVERIFIED. Those were hand-judged rather than dropped (the D3 lesson), and are marked below.

**The theme: the Python side mirrors C# logic that has since moved.** Every parity break here is
a copy that was right when it was written. The C# reader normalises JSON nulls (D3 added that);
the Python mirror does not. The C# stats screen groups chords per replay; the Python pools them.
The C# rate rule gates *bests* only; the Python drops practice runs from *everything*.

---

## Confirmed and fixed

### 1. Chord detection pooled every run together (HIGH)
`analyze_history.py` — one `by_time` bucket over the concatenated records of every replay, so a
record counts as "chord" whenever its rounded note time appears more than once. `StatsAggregator`
builds those buckets **per replay**, because a chord is simultaneity within one run. Play the same
chart twice — the normal case for anyone grinding — and every note of it appears twice, so 100% of
its records classify as chords; the report's chord-vs-single comparison converges to noise.
Generated drills make it worse: they share the same `1000 + n×250 ms` grid, so notes from
*different* drills merge into phantom chords. Now grouped per run.

### 2. Practice runs vanished from the per-chart progress list (MEDIUM)
The full-rate filter was applied before *all* analysis, so a chart worked on exclusively at 0.75×
had no section in the report at all. The C# rule is the opposite for history views — every attempt
counts toward "what you did", `AtFullRate` gates only "your best" — and the Python comment claimed
parity with a rule it had over-applied. Timing and column stats stay full-rate-only (a slowed run
biases the early/late mean); the progress list now shows every attempt, practice runs flagged.

### 3. `RELEASE` events on BGM channels were dropped (MEDIUM)
The port applies the skip-type-3 rule to every channel ≥ 2, but `OjnConverter` honours the release
flag only on *playable* channels 2–8; on autoplay/BGM channels ≥ 9 its default branch schedules
the event regardless. The index was fingerprinting a song quieter than the one the game plays.

### 4. The analyser died on one corrupt byte (MEDIUM)
`read_text(encoding='utf-8-sig')` with no error handling, and the record loader catching only
`JSONDecodeError`/`OSError` — `UnicodeDecodeError` is a `ValueError`, so it escaped both. .NET's
decoder substitutes U+FFFD and skips the line. Now decoded with `errors='replace'` to match.

### 5. `similarity.json` written non-atomically under a live reader (MEDIUM)
`write_text` truncates in place, and the game reads that exact file — a kill mid-write destroys
the previous good index and S-mode silently degrades to metadata matching. Now temp+`os.replace`.
The `.npy` fingerprint caches had the same shape *plus* a poisoning bug: a partial file passes the
`size > 0` check and then raises on every future run. Written atomically, and a corrupt cache is
now deleted and re-rendered instead of being fatal.

### 6. Mia's drills were generated where her profile can never see them (MEDIUM)
Drills are written for every profile with history, including hers — but the kid view strips every
`[TRAINING]` row from her song list (there is a harness assertion pinning exactly that), while her
picker card advertises "N training drills" via a counter that reads the files. The card promised
practice she cannot reach. Her drills are no longer generated, and the report says why.

### 7. 8-bit PCM: the game and the index disagree — **FIXED after measurement** (was MEDIUM, is worse)
The index decodes 8-bit WAV data as unsigned (the WAV spec). The client hands the same bytes to
Godot as `Format8Bits`, which Godot reads as **signed** — so in-game every 8-bit keysound plays
with its sign bit scrambled while the index fingerprints the clean waveform. The parity break is
real and the *client* is the wrong side. Held back from the D6 commit pending evidence — then
measured, and fixed in `bfbb4c7`.

**The measurement** (a real sample, o2ma1006.ojm, 88,280 bytes): what the game played had
mean +0.295 and **RMS 0.993** — full-scale noise — where the correct decode is mean −0.005,
**RMS 0.010**. Not a subtle level error: a wall of distortion. And not rare — **285 eight-bit
samples in the first 40 of the 714 songs**. Both client paths now convert (OJM keysounds and the
RIFF path used by BMS packs), to a copy rather than in place, since a second pass would undo the
first. The index was right all along, which is exactly how the disagreement surfaced.

## Hand-judged (verifiers died on credits — judged in the main lane)

- **`parse_ojm` infinite-loops on a negative chunk size** (HIGH claim). Real: the C# parser has a
  `CheckSize` guard on every file-claimed length; the port has none, and a negative size makes the
  scan loop net-zero. **Fixed** — size validation ported.
- **Explicit JSON nulls crash the analyser** (LOW claim, judged higher). This is D3's class,
  Python side: `dict.get(key, default)` does not substitute for an explicit `null`, so one such
  line kills the whole run. **Fixed** — normalised on load, mirroring `PlayHistory.LoadAll`.
- **`chart_key` trusts the stored key** where C# always recomposes it. **Fixed** (cheap, exact).
- **Modal width voted on by runs the analysis then discards** — can pick a width with zero usable
  runs. **Fixed** — the vote and the analysed population are now the same set.
- **Truncated OJM payloads silently sliced** where C# throws. **Fixed** — bounds checked, so a
  song the game cannot play no longer enters the index as if it could.
- **Non-PCM chunks fingerprinted as PCM garbage** while the client refuses them and plays silence.
  **Fixed** — format is carried through and non-PCM returns nothing.

## Rejected (agreed)
- *Drills are baked for the profile's historical modal width* — refuted: the drill charts are
  regenerated per run from the current modal width, and the width is part of the chart key.
