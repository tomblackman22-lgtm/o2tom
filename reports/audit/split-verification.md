# Split verification — Main.cs → partial classes

**Verdict: PASS.** I set out to disprove that the split was behaviour-neutral and could not. No defect
found, nothing fixed, nothing to fix. Two independent structural proofs and a pre/post differential run
of every harness agree.

Date 4 Aug 2026. Baseline commit `c0d0e63`. Files under test:

| file | lines | contents |
|---|---|---|
| `client/src/Game/Main.cs` | 1745 | state machine, fields, `_Process`, `_UnhandledInput`, `_Draw`, arg parsing |
| `client/src/Game/Main.Duo.cs` | 463 | duo level screen, duo results, race history |
| `client/src/Game/Main.Harness.cs` | 683 | `--shots*`, `--autotest*` self-tests |
| `client/src/Game/Main.Menu.cs` | 1538 | song list model, filter/sort/search, menu input + draw, preview |
| `client/src/Game/Main.Options.cs` | 669 | settings, offset wizard, Theme Studio, profile picker |
| `client/src/Game/Main.Results.cs` | 556 | solo results, kid results, stats screen |

Pre-split `Main.cs` was 5606 lines; the six files total 5654. The 48-line delta is exactly the five new
file scaffolds — proven below, not assumed.

---

## 1. Structural proof A — member multiset

A brace/string/char/comment-aware scanner extracted every top-level member of the class from
`git show HEAD:client/src/Game/Main.cs` and from the six post-split files, normalised whitespace inside
each member, and diffed the **multisets**.

```
pre members:  385   unique: 361
post members: 385   unique: 361
IN PRE BUT NOT POST:  2
IN POST BUT NOT PRE:  2
```

Both reported differences are artefacts of my own scanner, not the split. `Main.cs:1398` is

```csharp
private State _wizardReturn = State.Menu;   // where Esc/save exits to (Settings or menu)
```

The scanner splits on `;`, so the trailing comment attaches to whatever member comes *next*. Pre-split
that was `StartWizard()`; post-split `StartWizard()` moved to `Main.Options.cs` and the next member in
`Main.cs` is `_kidStar`. The comment never moved — it is still on line 1398 of `Main.cs`, on the same
line as the field it documents. Discounting that one attachment, **the multiset of 385 member texts is
identical**.

This is the check that catches a changed body, a lost `static`/`readonly`/attribute/doc comment, a
changed access modifier, or a reordering *within* a method — all of them alter the member's normalised
text. None did.

Duplicate scan: no member text appears more than once except a bare `;`, which is the scanner tokenising
the terminator of an array-initialiser field (`private static readonly string[] StudioRows = { … };`).
Same count pre and post. **No field was duplicated rather than moved.**

## 2. Structural proof B — parser-free line multiset

An independent check that does not depend on my parser being right: normalise whitespace, drop blank
lines, compare the multiset of every line in the pre-split file against the union of the six post-split
files.

```
ONLY IN PRE-SPLIT:   0 line-instances     <-- nothing was deleted and not re-added
ONLY IN POST-SPLIT: 43 line-instances, 15 distinct
pre  total non-blank lines: 5171
post total non-blank lines: 5214
```

All 43 additions are accounted for: 7 scaffold lines × 5 new files (`using Godot;`, `using O2Tom.Core;`,
`using O2Tom.Core.Ojn;`, `namespace O2Tom.Game;`, `public partial class Main : Node2D`, `{`, `}`) = 35,
plus 8 lines of new `//` file-header comments. **Zero payload lines added, zero lost.**

The `using` set is identical in all six files and identical to the pre-split file, so no extension-method
overload can resolve differently. The class XML doc comment stays on `Main.cs` alone; the other five
carry a plain `//` header, so no duplicate-documentation warning.

## 3. The one semantic hazard a text diff cannot see: initialiser order

Field initialisers run in declaration order, and across partial files that order is **compile order**.
Moving a field to another file can therefore change behaviour even when its text is byte-identical.

Two static initialisers have real dependencies:

```csharp
private static readonly string[] LayoutLabels    = Layouts.Select(KeyList).ToArray();          // :77
private static readonly string[] DuoRightLabels  = DuoRightLayouts.Select(KeyList).ToArray();  // :78
```

`Layouts` (:26), `DuoRightLayouts` (:51) and `KeyList` (:73) all remain in `Main.cs` above them — order
preserved within the file. Every other static initialiser in the tree is a literal array with no
cross-field reference, and no instance-field initialiser references another field (all are literals,
`new()`, `Array.Empty<>()` or `default!`).

Compile order was read off the actual csc invocation rather than assumed:

```
… src\Game\Main.cs src\Game\Main.Duo.cs src\Game\Main.Harness.cs
  src\Game\Main.Menu.cs src\Game\Main.Options.cs src\Game\Main.Results.cs …
```

`Main.cs` is first, so its static initialisers run before any other partial's. **Safe.** (Worth knowing
this is load-bearing: renaming `Main.cs` to sort after `Main.Menu.cs` would silently break
`LayoutLabels`.)

## 4. Differential execution — pre-split vs post-split, same machine, same session

The decisive test. I reverted the working tree to the pre-split state (`git checkout` `Main.cs`, delete
the five partials), rebuilt, ran everything, restored the split, rebuilt, ran everything again.

| harness | pre-split | post-split | verdict |
|---|---|---|---|
| `--smoke` | SMOKE PASS, exit 0, 4/4 cases | SMOKE PASS, exit 0, 4/4 cases | identical |
| `--autotest-duo` | DUO SELFTEST OK, 155 lines | DUO SELFTEST OK, 155 lines | **stdout byte-identical** |
| `--autotest-input` | INPUT SELFTEST OK, 99 lines | INPUT SELFTEST OK, 99 lines | **stdout byte-identical** |
| `--autotest-ojn` | judged 217, cool 217, combo 217, σ 0.00 ms | same | identical |
| `--autotest` | judged 59, cool 59, combo 59 | judged 59, cool 59, combo 59 | identical |

Byte-identical stdout across 155 duo assertions and 99 input assertions is a much stronger statement
than "both passed" — every score, combo, key layout and collision check in both suites produced
character-for-character the same output.

### Clock sigma is machine noise, not a regression

`--autotest` reported σ 3.21 ms on the first run, above the 1.45 ms in the project record, so I measured
the distribution rather than the point:

```
post-split σ:  1.91  1.89  1.90  3.21  1.90   (mean 2.16)
pre-split  σ:  1.97  3.78  2.46  2.13  4.28   (mean 2.92)
```

Five runs of the *same* binary span 1.89–3.21 ms. The post-split spread sits inside the pre-split spread
and is marginally lower. σ is a wall-clock measurement on a loaded desktop; there is no signal here.

### Pre-existing noise, unchanged

`--autotest-input` emits 1,314 `ERROR: Drawing is only allowed inside this node's _draw()` lines.
**1,314 pre-split and 1,314 post-split** — the count is preserved exactly, confirming the neighbouring
note's claim. `--autotest-ojn` leaks ObjectDB instances at exit both before and after. Neither is caused
by the split; both are logged in `split-noticed.md`.

## 5. Build and tests

Full `-t:Rebuild` (not an incremental no-op), unsilenced:

```
Build succeeded.   0 Warning(s)   0 Error(s)
```

The csc line confirms all six files are in the compilation. Nullable is `enable` and warnings are clean,
so no reference-nullability annotation was lost in the move.

```
Passed! - Failed: 0, Passed: 118, Skipped: 0, Total: 118 - o2Tom.Core.Tests.dll
```

## 6. Pixel verification

`-- --shots` and `-- --shots-duo` run on both builds, back to back.

| shot | pre vs post |
|---|---|
| `results.png` | **byte-identical** |
| `studio.png` | **byte-identical** |
| all others | differ ≤ 0.6% in size; live animation / note-scroll phase |

The two fully static screens come out bit-for-bit identical across a rebuild of a differently-organised
source tree. The rest contain a scrolling note field, an animated combo and an fps/drift readout, so
byte equality was never achievable; they were compared as images instead.

Read as images, pre vs post — `menu.png`, `game_default.png`, `results.png`, `profile.png`,
`duo_play.png`:

- **menu** — identical. 718 songs, same selection, same cover art, same detail pane (BPM 130, 2:03,
  1580 notes, level 28, best C / 79.4% / 1127 / 1 play), same three-row footer.
- **game_default** — identical *game state*: COOL 52, MAX 52, 100.0%, score 10690, JAM ×2, 4/50, PILLS
  3 of 5, 24% 0:19 / 1:20. Note sprites sit ~2 px apart between the two, which is the frame the shot
  landed on.
- **results** — byte-identical file. 100.00% S+, COOL 54, score 11130, max combo 54, JAM ×2, all seven
  columns 100%.
- **profile** — identical. TOM (current, rgb, 7 keys), MIA (unicorn, 3 keys), 2 PLAYER (2 races, TOM 2 – 0 MIA).
- **duo_play** — identical. TOM 600 ×3 combo 3 on 6K, MIA 400 ×2 combo 2 on 3K, both 100%, same speeds
  (×5.25 / ×2.50), same 4% progress.

### False alarm, chased and cleared

The **first** `--shots` run produced six byte-identical PNGs — `game_default`, `game_ez2red`,
`game_glass`, `game_minimal`, `game_rgb` and `results` all with MD5 `28BD6AD6…`, all frozen at 0:07 of a
1:20 song. Six identical frames is impossible if the clock is advancing, and `results.png` matching an
in-song frame implied the results screen never drew. That looks exactly like a real regression.

It is not. Re-running the identical binary produced ten distinct shots, and the pre-split build was
equally clean. The viewport texture had stopped updating mid-tour (occluded window), so
`GetViewport().GetTexture().GetImage()` kept returning the last presented frame. Environmental, not code
— and it would have been reported as a split defect had I not re-run it.

Worth noting for whoever reads the tour output next: `SaveShot` cannot tell a stale frame from a fresh
one, so a `--shots` run should be sanity-checked for duplicate hashes before its PNGs are trusted.

---

## Scope — what this does and does not certify

Certified: the six files contain exactly the members the original contained, with byte-identical
normalised text; nothing was deleted, duplicated, or re-ordered in a way that changes initialisation;
and every harness produces the same output, twice byte-for-byte.

Not certified: whether those bodies are *correct*. This is an equivalence proof, not a code review. A
bug that existed at `c0d0e63` still exists, unchanged, in the same member.

## Pre-existing issue noticed (not introduced here, not fixed here)

`.gitignore` declares `bin/` and `obj/` ignored, but `tests/bin/**` and `tests/obj/**` are still tracked
— commit `c0d0e63` added the ignore rule without `git rm --cached`. They therefore re-dirty on every
`dotnet test`; they were already dirty before this work began. I reverted them (and the regenerated
screenshots, which differ only by animation phase) so that this commit is genuinely nothing but the
source move. Untracking them properly is a separate, one-line change for whoever wants it.
