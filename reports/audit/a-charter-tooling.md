# Audit — `charter/` Python tooling

Reviewer: charter-tooling. Scope: every script in `C:/Users/you/o2tom/charter/`, cross-checked
against the current C# game (`OjnParser`, `OjmParser`, `OjnConverter`, `ChartModel`, `SkinAssets`,
`ComboStyles`, `Judgement`, `Main.Menu`, `GameSession`) and `format/chart-format.md`.

Nine scripts, ~1,600 lines, zero tests, never reviewed. Everything below was **verified by
execution or by reading the exact consuming C# code**, not inferred.

Files:

| file | verdict |
|---|---|
| `o2jam_formats.py` | 1 confirmed data-loss bug (OMC/OJM), otherwise a faithful port |
| `o2t_format.py` | weaker validator than the game's; can emit invalid JSON |
| `generate_from_audio.py` | produces charts with 4-note jacks on the easiest difficulty |
| `analyze_history.py` | blind to Mia's profile; mislabels columns; crashes on redirect |
| `build_similarity_index.py` | cache is unnamespaced and unversioned |
| `make_skins.py` | 4 of 8 theme→typography pairings wrong; 3 dead textures per pack |
| `make_skin_sheet.py` | **crashes** — expects filenames and files that no longer exist |
| `make_test_chart.py` | correct; only nit is a stale constraint claim in the docstring |
| `make_mia_art.py` | correct; art matches what `GameSession`/`Main` load |

---

## 1. `parse_ojm` reads the wrong OMC/OJM header offsets — every legacy song is silently dropped

`charter/o2jam_formats.py:198-199`

```python
bits  = struct.unpack_from("<h", data, off + 42)[0]   # should be off + 46
chunk = struct.unpack_from("<i", data, off + 48)[0]   # should be off + 52
```

The open2jam WAV chunk header (which `client/src/Core/Ojn/OjmParser.cs:159-167` ports correctly)
is: name 32 · audioFormat 2 · channels 2 · sampleRate 4 · bitRate 4 · blockAlign 2 ·
**bitsPerSample 2 (offset 46)** · "data" 4 · **chunkSize 4 (offset 52)** = 56 bytes.

Python reads `bits` out of the middle of `bitRate` and `chunk` out of the `data` field.

**Verified on `C:/Users/you/Downloads/Music/o2ma1006.ojm`:**

- current code returns **1 sample**, `kind = "wav-pcm:2139127680:32640:32639"`, 28 MB of garbage;
- `chunk` reads as `0` on every header, so the loop `sid += 1; continue`s and walks 56 bytes at a
  time through raw audio until it passes `ogg_start` — the OGG loop then never runs either;
- with the two offsets corrected, the same file yields **181 real 22050 Hz / 2 ch / 8-bit samples**.

**Blast radius, measured:** `reports/similarity.json` holds 694 of the 714 songs. All **20** missing
songs are exactly the OMC/OJM-container ones (`o2ma1006`, `o2ma161`, `o2ma224`, `o2ma2730-2742`, …);
every M30 song is present. `render_mix` finds no decodable samples → `peak < 1e-4` → `return None` →
the song is skipped with no message. The game's `[S]` similar-song mode (`Main.Menu.cs:476`) therefore
never offers those songs, and never offers anything *as* similar to them.

**Fix:** change `42` → `46` and `48` → `52`, then delete `reports/fingerprints/` and re-run
`build_similarity_index.py` so the 20 songs get indexed. Also drop the dead line
`o2jam_formats.py:191` (`ogg_start, filesize = ...`), which is immediately overwritten by the
correct unpack on line 193 and only makes the offsets harder to check.

While there: `parse_ojm` silently passes through an unknown M30 `encryption` flag, where
`OjmParser.cs:125` throws. Mirror the throw so a mis-decoded pack fails loudly instead of
fingerprinting noise.

---

## 2. Generated EX charts are 4-note jacks on a single key — the difficulty Mia plays

`charter/generate_from_audio.py:114-136`

Two problems compound:

- every drum onset in an 8-measure section is forced to a **single column** —
  `col = 0 if drum_flip == 0 else 6` (line 115), and `drum_flip = sec % 2`, so only columns 0 and 6
  are ever used as anchors;
- the "no jacks" constraint (line 126) only guards **column 3**: `elif col == 3 and last_cols[-1] == 3`.
  There is no general "same column twice in a row" rule. The only thing that eventually breaks the
  run is the density rule `last_cols[-16:].count(col) >= 4`, which permits exactly **four**
  consecutive presses of the same key.

**Measured on the charts currently in `library/testsong/`:**

| diff | notes | nps | immediate same-column repeats | longest run | column histogram |
|---|---|---|---|---|---|
| EX | 88 | 1.11 | **53 / 87 = 61 %** | **4** | 0:20 1:20 2:20 3:11 4:6 5:0 6:11 |
| NX | 230 | 2.91 | 14 (6 %) | 2 | 5 used, 4 nearly unused |
| HX | 469 | 5.92 | 28 (6 %) | 3 | col 5 **never used** |

The EX column sequence literally begins `0,0,0,0, 1,1,1,1, 2,2,2,2, 3,4,3,4,3, 0,0,0,0, …` — 17
separate runs of exactly four hits on one finger. EX is the *beginner* difficulty. Note also that
`make_test_chart.py:111` documents "no jacks (same column twice in a row)" as a generator hard
constraint, so the two chart producers disagree about the rules.

**Fix**, all inside `build_chart`:

1. Replace the column-3 special case with a universal rule:
   `elif last_cols and last_cols[-1] == col: ok = False`.
2. Tighten density to `last_cols[-16:].count(col) >= 3`.
3. Give drums a hand-alternating anchor pair per section instead of one column, e.g.
   `pair = [(0, 6), (1, 5), (2, 4)][sec % 3]` and alternate `pair[0]`/`pair[1]` on successive drum
   onsets — that keeps the "rotate the anchor per section" intent while spreading both hands.
4. `first_beat_ms` is accepted by `build_chart` (line 93) and never referenced — either use it to
   snap onsets to the beat grid or delete the parameter so the signature stops implying it does.

The dead LN-clipping pass at lines 148-158 can also go: the repair loop already guarantees
`b.t >= a.t + a.d + MIN_GAP_MS`, so `a.t + a.d > b.t - MIN_GAP_MS` is never true.

---

## 3. `analyze_history.py` cannot see Mia — it reads one profile's history and labels every column as 7-key

`charter/analyze_history.py:29, 70-83, 38, 191-274`

`Main.cs:546-547` writes history per profile:

```csharp
private string HistoryPath => ProjectSettings.GlobalizePath(
    Settings.ActiveProfile == "tom" ? "user://history.jsonl" : $"user://history_{Settings.ActiveProfile}.jsonl");
```

`load_history` opens only `history.jsonl`. Mia's runs land in `history_mia.jsonl` and are invisible.
Her profile already exists on this machine (`o2tom_settings_mia.json` is present in the Godot user
dir) — the moment she finishes a song, `HOW_TO_TEST.md:65` tells Tom to run this script and it will
report on him and generate drills for him, silently.

Two more defects in the same area:

- `KEY_NAMES = ["S","D","F","Space","J","K","L"]` (line 38) is the 7-key row. `HitRecord` carries no
  key width, and `RunSummary.keys` (`PlayLog.cs:17`) is never consulted, so a 3-key run
  (`J K L` on lanes 0-2, numpad for Mia) is pooled with 7-key runs and column 0 is printed as "S".
  The per-column weakness table — the whole point of the report — is therefore wrong for anyone who
  changes width, and `worst_columns` feeds that wrong answer straight into `drill_columns`.
- `worst_columns` sorts `(problem_rate, col)` descending, so with **no** data every column ties at
  0.0 and it silently picks columns 6 and 5.

**Fix:**

```python
def history_files(user_dir: Path) -> list[tuple[str, Path]]:
    out = []
    if (user_dir / "history.jsonl").exists():
        out.append(("tom", user_dir / "history.jsonl"))
    for p in sorted(user_dir.glob("history_*.jsonl")):
        name = p.stem.removeprefix("history_")
        if name != "duo":                       # duo lines are DuoRunSummary, a different schema
            out.append((name, p))
    return out
```

Run the whole report+drill pipeline **once per profile**, filter records to the modal
`run["keys"]` width, index labels off a Python copy of `KeyLayout.LabelsFor` (7 `S D F Space J K L`,
6 `S D F J K L`, 5 `S D Space J K`, 4 `D F J K`, 3 `J K L`), and write
`drill_columns_<profile>.o2t.json` with the profile in `meta.title` — flat in
`client/charts/training/`, because `Main.Menu.cs:157` uses `DirAccess.GetFilesAt`, which does not
recurse into subfolders. Finally, make `worst_columns` skip columns with `total == 0` so a
no-data run does not invent a weakness.

---

## 4. Four of eight skin packs pair with the wrong combo typography

`charter/make_skins.py:121-136`

`SKIN_DEFS` hardcodes numeric indices into `ComboStyles.All`, and the comments record what those
indices were *meant* to be. `ComboStyles.BuildGallery()` (`ComboStyles.cs:95-213`) builds the list
dynamically: 25 curated entries, then a font×scheme matrix sized by
`100 - curatedCount - specialSurvivors`, then the surviving specials. Adding "Unicorn Sparkle" to
the curated set shifted every generated index by one, and the deduplication pass (`LooksLikeCurated`)
moves them again whenever a curated entry changes.

I reconstructed `BuildGallery` exactly (100 styles, same order) and resolved each pack:

| pack | index | comment claims | **actually resolves to** | |
|---|---|---|---|---|
| default | 1 | — | 001 Chrome Anthem | ok |
| o2classic | 82 | "Georgia gold italic" | **082 Impact escalate outline italic** | wrong |
| neon | 16 | "Impact magenta" | **016 Slime Clash** (lime/purple Consolas) | wrong |
| aurora | 86 | "Bahnschrift cyan outline" | 086 Bahnschrift cyan outline | ok |
| glass | 59 | "Consolas cyan" | **059 Black · amber** | wrong |
| minimal | 0 | "Archivo white" | **000 Gold Dynasty** (Georgia gold italic) | wrong |
| ez2red | 84 | "Black red italic slam" | 084 Black red italic slam | ok |
| rgb | 99 | "Impact rainbow max" | 099 Impact rainbow max | ok |

The script's own docstring says applying a complete theme "also switches the combo/judgement
typography, which is the loudest visual element". Right now picking `neon` (magenta signal) gives a
lime-green combo number, and picking `minimal` gives a gold Georgia italic.

**Immediate fix** — corrected indices: `o2classic: 0` (Gold Dynasty *is* Georgia gold italic),
`neon: 41` (Impact · magenta), `glass: 97` (Consolas ice outline — matches the ice signal),
`minimal: 25` (Archivo · white). Leave 1 / 86 / 84 / 99 alone.

**Durable fix** — stop indexing a generated list by number. Emit
`"comboStyleName": "Impact · magenta"` alongside the int, and in `SkinAssets.LoadFromDir`
(next to the `comboStyle` read at `SkinAssets.cs:329-331`) prefer the name:

```csharp
if (root.TryGetProperty("comboStyleName", out JsonElement csn) && csn.GetString() is { } want)
{
    int byName = ComboStyles.All.FindIndex(s => s.Name.EndsWith(want, StringComparison.OrdinalIgnoreCase));
    if (byName >= 0) comboStyle = byName;
}
```

Names survive gallery reordering; indices do not.

---

## 5. `make_skin_sheet.py` is broken — it reads filenames the packs stopped using

`charter/make_skin_sheet.py:36, 39, 42, 59`

Ran it. It dies immediately:

```
FileNotFoundError: ...\skins\neon\note_yellow.png
```

Two independent breaks:

- it builds paths as `note_{cls}.png` for `cls in ["white","blue","yellow"]`, but `make_skins.py:164`
  writes `note_gold.png` / `body_gold.png`. The **manifest** maps class `yellow` → `note_gold.png`;
  the sheet ignores the manifest and guesses the filename.
- line 59 opens `{tier}.png` for cool/good/bad/miss. `make_skins.py` has not shipped judgement text
  art since the instrument-direction rewrite (its own docstring, line 5, says so) — those files do
  not exist in any pack.

Consequence: `reports/skin_samples.png` is dated 2 Aug 09:49 while `make_skins.py` was rewritten
3 Aug 21:36, so the contact sheet Tom would look at to compare themes shows a design generation that
no longer exists, and cannot be regenerated.

**Fix:** read `skin.json` and index it, never guess filenames —
`manifest["notes"][cls]`, `manifest["lnBody"][cls]`; drop the judgement-art row entirely and replace
it with four filled swatches drawn from `manifest["tiers"]` plus a `judgeColor` chip, which is what
a pack actually contributes now. Add `"default"` and `"o2classic"` to `NAMES` (currently only 6 of
the 8 packs are sampled) or derive `NAMES` from `sorted(p.name for p in SKINS.iterdir() if p.is_dir())`.

---

## 6. The generator writes a BPM that silently sets judgement strictness

`charter/generate_from_audio.py:167-174`

Judgement is **beat-relative** by default (`Judgement.cs:32-57`, `GameSession.cs:140` builds
`BeatJudge` from `chart.BuildBeatMap()`): COOL is ±0.1328 beats, BAD ±0.5312 beats. So the single
number in `bpmMap` decides how forgiving a generated chart is, in milliseconds:

| bpm written | COOL window | BAD window |
|---|---|---|
| 60 | ±132.8 ms | ±531 ms |
| 90 | ±88.5 ms | ±354 ms |
| 120 | ±66.4 ms | ±266 ms |
| 220 | ±36.2 ms | ±145 ms |

`library/testsong/*.o2t.json` currently carries `"bpm": 60.09265988372093` — those three charts, in
Tom's game right now, judge COOL at ±133 ms and only sweep a MISS at ±531 ms. (The true tempo is
120; librosa locked onto the half-time kick.) The octave guard on lines 171-174 was added after
those files were written and would now fold 60.09 → 120.18, which is correct *for this track* — but
the guard is a coin flip in general: a genuine 85 BPM ballad is doubled to 170 (windows halved), and
a track librosa reports at 200 when the truth is 100 is left alone (windows halved). Nothing
downstream ever notices, because the notes are placed at raw onset times and never quantised — the
BPM has **no** effect on where notes are, only on how hard they are to hit.

**Fix:**

- Narrow the fold to a musically sane band so the strictness spread is bounded:
  `while bpm < 120: bpm *= 2` / `while bpm >= 190: bpm /= 2` → COOL stays in 42-66 ms, which is the
  range real O2Jam charts live in.
- Cross-check the octave against the data you already have: compare `60000 / median(diff(beats_ms))`
  with the median onset inter-arrival, and prefer the octave whose beat period best divides the
  onset spacing.
- Print the resulting COOL/BAD window in ms in the per-difficulty summary line (line 208) so the
  consequence is visible at generation time.
- Regenerate `library/testsong/` — it is stale relative to the current script.

---

## 7. `ChartFile.validate` is weaker than the game's validator, and `write` can emit invalid JSON

`charter/o2t_format.py:44-61, 88-90`

`Chart.Validate()` in `ChartModel.cs:33-71` rejects, on load: non-positive first/last BPM, negative
or non-finite BPM, non-finite `timeMs`, non-finite `t`/`d`. The Python writer checks none of those.
Worse, `json.dumps` defaults to `allow_nan=True` and emits bare `NaN` / `Infinity`, which is **not
valid JSON** — `System.Text.Json` throws on it.

The reachable path: `bpm = float(np.atleast_1d(tempo)[0])` (`generate_from_audio.py:168`). The
`if bpm <= 0` guard does not catch NaN (`NaN <= 0` is False), and neither octave `while` loop
terminates on NaN either (both comparisons are False), so a NaN tempo flows straight into
`BpmPoint(0.0, nan)` and out to disk. A library chart that fails to parse is caught at
`Main.Menu.cs:210` and turns into a one-line `_menuError`; the song just is not in the list.

**Fix** — make the Python validator a mirror of the C# one and fail at write time:

```python
import math
if not (self.bpm_map[0].bpm > 0) or not (self.bpm_map[-1].bpm > 0):
    raise ValueError("first and last bpmMap entries must have a positive bpm")
for p in self.bpm_map:
    if p.bpm < 0 or not math.isfinite(p.bpm) or not math.isfinite(p.time_ms):
        raise ValueError(f"bad bpm point {p}")
for n in self.notes:
    if not math.isfinite(n.t) or not math.isfinite(n.d):
        raise ValueError(f"non-finite note {n}")
```

and `json.dumps(self.to_dict(), indent=1, allow_nan=False)` in `write` as the belt-and-braces stop.
One loud Python exception beats a song that quietly is not there.

---

## 8. Three of the five textures every pack generates are never drawn

`charter/make_skins.py:1-16, 80-110, 146-171`

The docstring promises "A pack contributes exactly: notes · lnBody · keyBeam · hitBurst · rail ·
flat background · signal hue · judgement tier palette".

Grepping the renderers, the only skin textures reached are `NoteFor`, `LnBodyFor`
(`GameSession.cs:404, 419, 421, 426`) and `HitBurst` (`GameSession.cs:490`). `DuoSession.cs` touches
no skin texture at all. `Rail`, `RailFlipped`, `Background`, `BgColor` and `KeyBeam` are loaded by
`SkinAssets` and referenced nowhere outside `SkinAssets.cs` itself — which is correct and
deliberate, because LOCKED says pitch-black uniform lanes and no lane backlight. The generator was
simply never told.

So every `make_skins` run writes 24 dead PNGs (8 packs × `beam.png`, `rail.png`, `bg.png`) and 3
dead manifest keys, and the docstring actively misleads whoever adds the next pack about what a pack
can change.

**Fix:** delete `beam()`, `rail()`, `background()` and the `keyBeam` / `rail` / `background` /
`bgColor` manifest keys; rewrite the docstring to the truth — a pack contributes **note art, LN body
art, hit burst, `judgeColor`, `tiers`, `comboStyle`, `animatedHue`**. If Tom would rather keep the
loader tolerant, leave `SkinAssets` alone; it already falls back cleanly on missing keys. (Same pass:
`SkinAssets` also reads `judgement`, `judgementVariants`, `grades`, `logo`, `panel`, `comboDigits`,
`comboLabel` — no pack produces any of them, so those manifest branches are dead too and worth a
comment saying so.)

---

## 9. `make_skins.main()` deletes each pack before it can rebuild it

`charter/make_skins.py:177-183`

```python
for name, spec in SKIN_DEFS.items():
    target = SKINS / name
    if target.exists():
        shutil.rmtree(target)
    build_skin(name, spec)
```

`rmtree` then rebuild is not atomic. On Windows the realistic trigger is the game holding a handle
on a PNG (`Image.LoadFromFile` in `SkinAssets.cs:413`) while Tom re-runs the script from another
terminal: `rmtree` raises `PermissionError`, the loop dies partway, and the packs it already deleted
are gone. `SkinAssets.GetNamed` then falls back to the runtime-generated art
(`SkinAssets.cs:171`) — the game still starts, so nothing announces that half the themes have
quietly reverted to the generic look.

**Fix:** build into a sibling temp dir and swap:

```python
tmp = SKINS / f".{name}.tmp"
if tmp.exists(): shutil.rmtree(tmp)
build_skin_into(tmp, name, spec)
if target.exists(): shutil.rmtree(target)
tmp.rename(target)
```

or, simpler and enough here, just overwrite in place (the file set is fixed) and remove the `rmtree`.

---

## 10. The fingerprint cache is unnamespaced and unversioned

`charter/build_similarity_index.py:108-117, 149-151`

```python
cache = FP_DIR / (ojn_path.stem + ".npy")
if cache.exists():
    return np.load(cache)
```

Two failure modes:

- **collision.** The key is the bare stem in one flat folder. Two song packs both containing
  `o2ma100.ojn` (a real possibility once Tom adds a second download) silently share one
  fingerprint, so the index claims two different songs sound identical.
- **schema drift.** Nothing records which version of `fingerprint()` produced a cached vector. Change
  `n_mfcc`, add a feature, and the next run mixes 44-element and 46-element vectors; `np.stack`
  (line 150) raises `ValueError: all input arrays must have the same shape` **after** re-rendering
  every uncached song — hours of work, no output, and the fix is not obvious from the traceback.

There is also no negative caching: the 20 songs that currently fail are re-rendered in full on every
run, for nothing.

**Fix:** stamp both the identity and the schema —

```python
FP_VERSION = 2   # bump whenever fingerprint() changes
key = hashlib.sha1(str(ojn_path.resolve()).encode()).hexdigest()[:12]
cache = FP_DIR / f"{ojn_path.stem}.{key}.v{FP_VERSION}.npy"
```

and guard the stack with `if fp.shape != expected: raise` (or just skip stale-shaped vectors).
Write a zero-length marker file for songs that fail so they are skipped on re-runs.

Separately, `index[str(ojn)]` (line 165) stores the path **exactly as typed on the command line**,
while the game does `Path.GetFullPath(k)` (`Main.Menu.cs:429`) relative to *its own* working
directory. Passing a relative root silently produces an index that matches nothing. Write
`str(ojn.resolve())`.

---

## 11. `analyze_history.py` dies before saving anything when stdout is not UTF-8

`charter/analyze_history.py:163, 181, 291`

The report contains `σ` (U+03C3) on every run line and `⚠` (U+26A0) in the bias warning, and
`print(text)` (line 291) runs **before** `out.write_text(...)` (line 294) and before `write_drills`.

Verified on this machine: in the PowerShell console `sys.stdout.encoding` is `utf-8` and it works;
in the git-bash environment — and in any redirect or pipe, where Python falls back to the locale
encoding — it is `cp1252` and it raises:

```
UnicodeEncodeError: 'charmap' codec can't encode character '\u03c3' in position 6
```

So `python charter\analyze_history.py > analysis.txt` produces an empty file, no saved report, and
no drills, with a traceback that looks like a code bug.

**Fix:** write the report to disk **first**, then print (crash-safety rule — output to disk first,
return it second), and reconfigure the stream up front:

```python
sys.stdout.reconfigure(encoding="utf-8", errors="replace")
```

Same treatment for `build_similarity_index.py`, which prints song titles decoded from EUC-KR.

---

## Smaller notes (no separate finding)

- `o2jam_formats.py:191` — dead line, immediately overwritten by line 193. Delete.
- `generate_from_audio.py:130` — comment says "no column >4 times in a 16-note window" but the code
  (`>= 4`) means "no more than 3". Align the comment or the constant.
- `make_mia_art.py:90-92` — the module writes files at import time with no `if __name__ == "__main__"`
  guard. Harmless today (nothing imports it) but it means the file cannot be imported for a test.
- No `charter/requirements.txt`, yet `HOW_TO_TEST.md:65-66` tells Tom to run two scripts that need
  `librosa`, `soundfile`, `numpy` and `Pillow`. Add one: `numpy`, `librosa`, `soundfile`, `Pillow`.
- `__pycache__/` is committed alongside the sources.

---

## Tests worth having

`charter/` has no tests. These five are cheap, need no network and no music library, and each one
pins a defect found above so it cannot come back. Suggested home: `charter/tests/`, run with
`python -m pytest charter/tests`.

1. **`test_ojm_omc_roundtrip`** — build a 2-sample OMC container in memory with known
   `bitsPerSample`/`chunkSize`, assert `parse_ojm` returns 2 samples with those exact values.
   This is finding 1, and it would have caught it the day it was written. Extend with one real fixture
   from `Downloads/Music` if Tom is happy to check in ~50 KB.
2. **`test_chart_constraints`** — feed `build_chart` a synthetic onset list (evenly spaced drum
   onsets, which is what a kick track *is*) and assert: no two consecutive notes share a column, no
   column appears more than 3 times in any 16-note window, every column 0-6 is used at least once
   over a 60 s chart. Finding 2.
3. **`test_o2t_validate_matches_csharp`** — assert `ChartFile.write` raises on `bpm = 0`,
   `bpm = float("nan")`, `t = inf`, and a negative duration, and that a valid chart's JSON parses
   with `json.loads(..., parse_constant=reject)`. Finding 7. Pair it with the existing C# chart tests
   by round-tripping one file through both.
4. **`test_skin_manifest_matches_loader`** — run `build_skin` into a tmp dir, then assert every path
   value in `skin.json` exists on disk, and that the manifest's key set is exactly what
   `SkinAssets.LoadFromDir` consumes (a small literal list in the test). Findings 5 and 8 — this
   catches "the generator and the loader drifted" in either direction.
5. **`test_history_covers_all_profiles`** — write `history.jsonl` and `history_mia.jsonl` into a tmp
   user dir plus a `history_duo.jsonl`, assert the analyser discovers both real profiles, skips duo,
   and emits one drill set per profile with the right key labels for the recorded width. Finding 3.

A sixth is worth considering once `comboStyleName` exists: a test that every `SKIN_DEFS` entry
resolves to the style its comment names, driven by a small generated fixture of `ComboStyles.All`
names exported from the C# harness. That is the only way to keep finding 4 fixed.
