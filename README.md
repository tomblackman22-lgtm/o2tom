# o2Tom

A 7-key rhythm game for Windows, built in Godot 4 (C# / .NET 8) — written so that I could play
it with my six-year-old daughter, and engineered to match the judgement rules of a 2004 Korean
online game exactly rather than approximately.

If you have three minutes: the orientation below says what the thing is, [Why it
exists](#why-it-exists) says what made it a design problem, and
[`reports/audit/`](reports/audit/) is a seven-area audit I ran against my own finished code.

## What it is, for anyone who has never played one of these

Closest familiar thing: **Guitar Hero**. Spelled out, because the resemblance is the useful part
and the name alone isn't —

> Coloured markers travel down the screen toward a fixed line near the bottom. Each marker belongs
> to a column, and each column is one key on the keyboard. When a marker reaches the line you press
> that column's key. The software measures how many milliseconds early or late you were and grades
> the press on that; press well and a streak counter climbs, miss and it resets. Some markers are
> long and must be held down rather than tapped. A meter tracks how you are doing and can end the
> run early.

Guitar Hero on a keyboard, then, with seven columns instead of five and no plastic guitar. **Three
things differ from that picture, and all the interesting engineering lives in them:**

1. **There is no backing track.** In Guitar Hero a mixed song plays whatever you do, and your
   presses add sound on top. Here the music *does not exist as an audio file at all* — the song is
   a schedule of individual samples, and playing them on time is what produces the music. Get the
   timing wrong and the music itself falls apart, not just the score.
2. **The timing windows are measured in beats, not milliseconds.** So the window is a moving
   target: it tightens as the tempo rises and follows tempo changes inside a song. Most games in
   this genre use a fixed millisecond window.
3. **The number of columns is not fixed.** Any song plays on 3, 4, 5, 6 or 7 keys, and the chart
   is rearranged to fit the width you chose. That one exists entirely because of a six-year-old.

![Two players, one keyboard — the columns, the notes in flight, and the line they are travelling toward](reports/shots/duo_play.png)

**The three similar names**, since they are a character apart and all appear below: **O2Jam** is
the original 2004 game, whose rules this reproduces. **open2jam** is an open-source
reimplementation of it, whose source code I read to recover those rules. **o2Tom** is this
repository — my own engine, named for the person who plays it with Mia.

O2Jam itself was a Korean online rhythm game with a long-lived competitive community. That matters
for one reason: its rules were never published. There is no specification, and players who have
spent years on a game can feel a timing window that is 10 ms too generous. "Close enough" is a
failing grade, which turns the whole thing into a reverse-engineering problem rather than a
gameplay one.

## Why it exists

I wanted to play a rhythm game with my six-year-old daughter, Mia.

That turned out to be a design problem rather than a feature request. A six-year-old cannot play
seven keys, cannot lose repeatedly without giving up, and cannot read a timing histogram. She also
cannot wait while a grown-up reads a settings screen. Every one of those constraints pushed back
into the engineering, and most of what is interesting in this repository exists because of them:

| Because she is six… | …the system had to | why that isn't trivial |
|---|---|---|
| she cannot play seven keys | support **every width from 3 to 7 keys**, folding any chart down with hand-tuned per-width tables — a chord collapsing onto one lane keeps the first arrival, a note inside an active hold is dropped | the fold has to preserve an invariant about *hands*: no two notes may land on one key closer together than a finger can physically repeat, and nothing may be required of a finger already holding a note down. It is a constraint problem, not a lookup table — and because the notes *are* the music, a dropped note still has to sound |
| we are not the same standard | generate **a different difficulty per player** — she can play level 3 of a song while I play level 30 of it (the scale runs to 60), both charts remixed on the fly from the same source | there are no hand-authored difficulty levels to choose from. Harder promotes sounds from the song's own backing parts into notes you must play; easier demotes notes into backing parts that play themselves. Only possible *because* the music is per-note samples |
| we share one keyboard | put player 2 **entirely on the numpad** at every width, which makes key collision impossible by construction rather than by checking | a validated layout can still be mis-set; disjoint key spaces cannot collide at all, so the bug class is removed instead of guarded |
| she presses things by accident | gate her profile behind a **denylist**, never an allowlist | an allowlist silently removes every feature nobody remembers to add to it — it fails quietly and in the direction that makes her game worse over time |
| she must not simply lose | pin 2-player to the practice gauge, and decide the race on **accuracy rather than score** | their two charts have different numbers of notes, so score — which accumulates per note — is not comparable between them. Accuracy, a per-note average, is |
| she needs a moment to be ready | hold a **ready gate** until both players have touched their own keys, instead of a countdown that starts without her | |
| she cannot read an error histogram | give her **her own results screen** — stars and praise, not percentages | |

The same thinking produced the practice tools I use myself: a **practice rate** from 0.60× to
1.50×, and an **A–B section loop** that drills twelve bars instead of replaying a four-minute song
to reach them. Slowing down is an exact tape slowdown, pitch and all — every sample is pitch-scaled
by the same factor the schedule is stretched by, so the gaps and the sounds lengthen together and
no time-stretching is needed.

## A few words used below

Most of the vocabulary here is standard for the genre. These are the ones that aren't, or that mean
something specific in O2Jam. All of them are defined properly, with source references, in
[`docs/o2jam-behaviour.md`](docs/o2jam-behaviour.md) — that file is both the specification the code
is tested against **and** the place to look up any term in this repository.

| Term | Meaning |
|---|---|
| **chart** | the note data for one song at one difficulty — which note, which column, which moment |
| **lane** | one column of the playfield, and the one key that plays it (also called a column; same thing) |
| **width** | how many lanes are in play, 3 to 7 |
| **folding** | rewriting a chart for fewer lanes than it was written for |
| **keysound** | the audio sample attached to a note. Playing the note plays the sample — collectively, these *are* the music |
| **BGM** | the backing parts of a song that play themselves, as opposed to the notes you press |
| **COOL / GOOD / BAD / MISS** | the four judgement tiers, best to worst. COOL is O2Jam's name for a perfect hit |
| **combo** | consecutive successful hits; standard |
| **jam** | a second streak counter on top of combo — a 50-point bar filling at +2 per COOL and +1 per GOOD. Not a score multiplier |
| **pill** | passive insurance, not Guitar Hero's star power. Earned at 15 consecutive COOLs, held up to 5, and spent automatically to upgrade a BAD into a GOOD. The player never activates one |
| **gauge** | the life meter. Three modes: **survival** (drains, you can fail), **classic** (the original behaviour), **practice** (cannot fail — what 2-player uses) |
| **accuracy vs score** | accuracy is the per-note average of your judgements; score accumulates per note and so is larger on denser charts. Only accuracy compares two players fairly |
| **long note (LN)** | a note held down rather than tapped |
| **BMS** | a chart-and-samples format from a different rhythm-game ecosystem, which this also reads |
| **EX / NX / HX** | O2Jam's three difficulty tiers per song — effectively easy, normal, hard |

## How carefully it is built

The part I would most want a reader to look at is [`reports/audit/`](reports/audit/).

After the feature work was finished — the game working and played — I ran a seven-area audit of my
own code: clock and timing, performance, data integrity, the state machine, fidelity against the
specification, the Python tooling, and the documentation. Findings were verified adversarially
before being accepted: one pass argued the defect was real, another argued it was unreachable, and
anything both could not defend was discarded. Across that campaign's seven areas, **54 code
defects were fixed and six were confirmed and then deliberately left alone**, with the reasons
written down so they read as decisions rather than oversights, plus 40 corrections to the
documentation. The per-area arithmetic is in
[`d-CAMPAIGN.md`](reports/audit/d-CAMPAIGN.md); earlier rounds in the same directory account for
a good deal more again.

On those numbers: they are high because the audit was deliberately adversarial against code that
already worked, not because the game was broken. Almost none of the defects were visible in play —
the three below had been shipping silently for weeks. That is the point of auditing something you
believe is finished.

Three that show the flavour:

- **A practice run could quietly become your personal best.** The guard meant to keep slowed-down
  runs out of personal bests lived in a method the game never called. The unit tests passed,
  because they called it directly. The running game used an unfiltered query — so a 0.75× practice
  run became the bar every full-speed attempt was measured against.
- **Every 8-bit sound in the library was playing as full-scale distortion.** WAV stores 8-bit PCM
  unsigned; the audio engine reads it signed. Nothing crashed, nothing logged — it just sounded
  wrong. Measured before fixing: RMS 0.993 where the correct decode is 0.010, across 285 samples
  (a tenth of a percent of full scale, read as ninety-nine).
- **Pausing the game pinned a CPU core.** Pause set the pause flag but not the state, so a paused
  song kept the in-song 1000 fps cap and redrew the entire playfield indefinitely — a core burning
  to render an image that cannot change.

### Verification

| What | Where |
|---|---|
| **139 unit tests** over the judgement engine, scoring, chart parsing and history | `tests/` (xUnit) |
| **Five in-engine self-test suites** — smoke, autoplay, O2Jam songs, 2-player, and synthetic key input driven through the real input path | `--smoke`, `--autotest`, `--autotest-ojn`, `--autotest-duo`, `--autotest-input` |
| **Two screenshot tours** that photograph every screen and **detect their own stale frames** by hashing, because a screenshot that silently repeats is worse than none | `--shots`, `--shots-duo` |
| Automated runs **cannot touch the player's settings or history at all** — `SaveSettings()` no-ops for the duration of a tour, so a self-test can never overwrite a real result | `Main.cs:548` |

The 139 tests are concentrated where a bug is invisible rather than spread for coverage: most of
them pin the judgement engine and scoring against the behaviour document, case by case, because
that is the part no amount of playing will reveal as subtly wrong.

`client/src/Core/` has no Godot dependency at all. The test project compiles those files directly,
so the judgement engine is tested on a plain CI runner with no game engine installed. That
separation is deliberate, and CI exercises it on every push.

## Fidelity

The timing windows, gauge rates, combo and jam rules, pill mechanics, score formula and long-note
behaviour are ported from the [open2jam](https://github.com/open2jamorg/open2jam) source (Artistic
Licence 2.0) rather than guessed from a wiki. Every constant is written down with its source
reference in [`docs/o2jam-behaviour.md`](docs/o2jam-behaviour.md), which is the contract the
implementation is tested against. Where this game deliberately diverges from the original, the
document says so and says why. open2jam itself is not included in this repository.

## Music, and what ships here

o2Tom plays O2Jam `.ojn`/`.ojm` songs (the original game's chart and sample formats), but **none
are distributed with it**. Everything audible in this repository is generated by code in this
repository: the demo song is synthesised by `charter/make_test_chart.py` using nothing but the
Python standard library, and the OJN/OJM test fixtures are written by
`tests/fixtures/make_ojn_fixture.py`. Every screenshot in `reports/` was taken with only those bundled
test songs loaded.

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

The three documents in `docs/`: [the brief](docs/brief-v3.md) (what I set out to build),
[the O2Jam behaviour reference](docs/o2jam-behaviour.md) (the recovered rules, and the glossary for
this project), and [visual direction](docs/visual-direction.md).

## Running it

Needs [Godot 4.7 (.NET build)](https://godotengine.org/download) and the .NET 8 SDK.

```powershell
& "$env:LOCALAPPDATA\Programs\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64.exe" --path .\client
```

Run the tests — this needs only the .NET SDK, no game engine:

```powershell
dotnet test tests/o2Tom.Core.Tests.csproj
```

[`HOW_TO_TEST.md`](HOW_TO_TEST.md) is the player's guide — every key, every screen, and how the
self-test suites are run.

## Licence

[MIT](LICENSE). It is a personal project, built for the reason described above, and shared because
the engineering may be of interest.

o2Tom is an independent fan project. It is not affiliated with, or endorsed by, the makers or
publishers of O2Jam, and no O2Jam artwork, music or charts are included.
