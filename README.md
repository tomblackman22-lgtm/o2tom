# o2Tom

A 7-key falling-note rhythm game for Windows, built in Godot 4 (C# / .NET 8). It reproduces
O2Jam's judgement model — beat-relative timing windows, its gauge, combo, jam and score rules —
and plays original O2Jam songs, BMS songs, and charts generated from ordinary audio files.

![The song list](reports/shots/menu.png)

## Why it exists

I wanted to play a rhythm game with my six-year-old daughter, Mia.

That turned out to be a design problem rather than a feature request. A six-year-old cannot play
seven keys, cannot lose repeatedly without giving up, and cannot read a timing histogram. She also
cannot wait while a grown-up reads a settings screen. Every one of those constraints pushed back
into the engineering, and most of what is interesting in this repository exists because of them:

| Because she is six… | …the system had to |
|---|---|
| she cannot play seven keys | support **every width from 3 to 7 keys**, folding any chart down with hand-tuned per-width tables — a chord collapsing onto one lane keeps the first arrival, a note inside an active hold is dropped |
| we are not the same standard | generate **a different difficulty per player** — she can play level 3 of a song while I play level 30 of it, both charts remixed on the fly from the same source |
| we share one keyboard | put player 2 **entirely on the numpad** at every width, which makes key collision impossible by construction rather than by checking |
| she presses things by accident | gate her profile behind a **denylist**, never an allowlist — an allowlist silently removes every feature nobody remembers to add to it |
| she must not simply lose | pin 2-player to the practice gauge, and decide the race on **accuracy rather than score**, because the two players are playing charts with different note counts |
| she needs a moment to be ready | hold a **ready gate** until both players have touched their own keys, instead of a countdown that starts without her |
| she cannot read an error histogram | give her **her own results screen** — stars and praise, not percentages |

![Two players, one keyboard](reports/shots/duo_play.png)

The same thinking produced the practice tools I use myself: a **practice rate** from 0.60× to
1.50×, and an **A–B section loop** that drills twelve bars instead of replaying a four-minute song
to reach them.

## How carefully it is built

The part I would most want a reader to look at is [`reports/audit/`](reports/audit/).

After the feature work was finished I ran a seven-area audit of my own code — clock and timing,
performance, data integrity, the state machine, fidelity against the specification, the Python
tooling, and the documentation. Findings were verified adversarially before being accepted: one
pass argued the defect was real, another argued it was unreachable, and anything both could not
defend was discarded. **58 defects were found and fixed. Six more were confirmed and deliberately
left alone**, with the reasons written down so they read as decisions rather than oversights.

Three that show the flavour:

- A guard meant to keep slowed practice runs out of personal bests **lived in a method the game
  never called**. The unit tests passed because they called it directly. The running game used an
  unfiltered query, so a 0.75× practice run quietly became the bar every full-speed attempt was
  measured against.
- Every 8-bit audio sample in the library was **playing as full-scale distortion**. WAV stores
  8-bit PCM unsigned; the audio engine reads it signed. Measured before fixing: RMS 0.993 where
  the correct decode is 0.010, across 285 samples.
- Pausing the game set the pause flag but not the state, so a paused song **kept the in-song
  1000 fps cap and redrew the entire playfield indefinitely** — a CPU core pinned to render an
  image that cannot change.

### Verification

| What | Where |
|---|---|
| **139 unit tests** over the judgement engine, scoring, chart parsing and history | `tests/` (xUnit) |
| **Five in-engine self-test suites** — smoke, autoplay, O2Jam songs, 2-player, and synthetic key input through the real input path | `--smoke`, `--autotest`, `--autotest-ojn`, `--autotest-duo`, `--autotest-input` |
| **Two screenshot tours** that photograph every screen and **detect their own stale frames** by hashing, because a screenshot that silently repeats is worse than none | `--shots`, `--shots-duo` |
| A check that an automated run leaves the player's settings and history **byte-identical** | part of the suites above |

`client/src/Core/` has no Godot dependency at all. The test project compiles those files directly,
so the judgement engine is tested on a plain CI runner with no game engine installed. That
separation is deliberate, and CI exercises it on every push.

## Fidelity

The timing windows, gauge rates, combo and jam rules, pill mechanics, score formula and long-note
behaviour are ported from the [open2jam](https://github.com/open2jam/open2jam) source (Artistic
Licence 2.0) rather than guessed from a wiki. Every constant is written down with its source
reference in [`docs/o2jam-behaviour.md`](docs/o2jam-behaviour.md), which is the contract the
implementation is tested against. Where this game deliberately diverges from the original, the
document says so and says why. open2jam itself is not included in this repository.

## Music, and what ships here

o2Tom plays O2Jam `.ojn`/`.ojm` songs, but **none are distributed with it**. Everything audible in
this repository is generated by code in this repository: the demo song is synthesised by
`charter/make_test_chart.py` using nothing but the Python standard library, and the OJN/OJM test
fixtures are written by `tests/fixtures/make_ojn_fixture.py`.

Nine playable charts ship, so the game is playable immediately after cloning. To play your own
music, point `songDirs` at a folder of your own songs, or generate charts from audio files with
`charter/generate_from_audio.py`.

## Layout

```
client/src/Core/   Godot-free: chart model, beat map, judges, judgement engine, scoring,
                   history/replays, stats, width folding, O2Jam + BMS readers
client/src/Game/   Godot layer: state machine, playfield, sessions, audio clock, keysounds,
                   settings, skins, the self-test harness
charter/           Python: chart generation from audio, training-drill generation, an audio
                   similarity index, skin and art generators
docs/              The brief, the O2Jam behaviour reference, visual direction
reports/audit/     The audit campaign: findings, decisions, and what was left alone
tests/             xUnit tests for Core
```

## Running it

Needs [Godot 4.7 (.NET build)](https://godotengine.org/download) and the .NET 8 SDK.

```powershell
& "$env:LOCALAPPDATA\Programs\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64.exe" --path .\client
```

Run the tests:

```powershell
dotnet test tests/o2Tom.Core.Tests.csproj
```

[`HOW_TO_TEST.md`](HOW_TO_TEST.md) is the player's guide — every key, every screen, and how the
self-test suites are run.

## Licence

[MIT](LICENSE). It is a personal project, built for the reason described above, and shared because
the engineering may be of interest.
