# D3 — data integrity & crash-safety

**Method.** Four finder agents (write atomicity; corruption recovery; concurrent/interleaved
writers; schema drift & migration) over every persisted file. 14 deduped findings, 12 verified by
two agents each — one refuting the logic, one refuting realism on Tom's actual setup (one machine,
NTFS, crashes possible at any instant, no hand-editing). Five verifier agents died at a session
limit; the two findings they orphaned are triaged by hand below.

**The realism gate earned its keep and also revealed its limit.** It killed four findings whose
*mechanism* is genuinely in the code but whose *triggering byte pattern* no current writer can
produce (JSON literal `null` in various fields). Individually correct kills — but four kills with
the same root is a pattern: **.NET 8's `JsonSerializer` silently assigns a JSON `null` over a
non-nullable string/list initializer.** Every reader that assumes "deserialized ⇒ fields
non-null" is one future writer change (or one hand edit) from an every-frame NRE. That class is
closed wholesale below rather than re-litigated per field.

---

## Confirmed, fixed in this pass

### 1. A key-nudge on the picker factory-resets a quarantined profile over a live backup (MEDIUM)
`Main.cs` `SetKeysForProfile` vs `Settings.cs` `Load`. Load's quarantine deliberately leaves the
real file ABSENT with the good `.bak` beside it (nothing rewrites until the next save). But
`SetKeysForProfile` defines "file absent" as "new profile — write factory defaults". Corrupt
Mia's file once, let her browse without playing (nothing dirties, nothing saves), then nudge her
key width from the picker: her favourites, theme, presets and hi-speed are masked by a factory
file forever, and her next real save copies that factory file over the `.bak` — destroying the
last good copy. The two definers of "a profile with no file" disagree, and the writer beats the
rescuer. **Fix: one shared read-with-backup-rescue helper used by both.**

### 2. `--autotest` / `--autotest-ojn` write the test chart into Tom's real settings (MEDIUM)
The `_tourActive` save-gate covers only the `--shots` family. The autotest family loads Tom's
real profile, `BeginRun` records `LastSong = testsong|…` and sets `_settingsDirty`, and the quit
path flushes it to disk — so a green-guard run replaces the song Tom was grinding with the test
chart, rotates his `.bak`, and rewrites the shared library file from an unattended process (the
exact two-writers window of finding 5). Violates the harness's own stated invariant. **Fix:
`_tourActive` for the whole `--autotest*` family.**

### 3. The replay is the one non-atomic persisted write, ordered before the history line (LOW)
`File.WriteAllText` straight to the final name (no tmp+move, unlike every other writer), and the
history append runs after it. Crash mid-replay = truncated file at a live name AND a lost score.
Reversed, the worst crash outcome is a dangling `replayFile` reference, which readers already
tolerate. Also (mechanism from a killed sibling): the 400-cap deletion shares the replay write's
`try`, so a failed *deletion* disowns a *successfully written* replay. **Fix: history first,
tmp+move for the replay, cap loop in its own try.**

### 4. A transient failure of the duo-history rename strands the legacy file forever (LOW)
`MigrateDuoHistory` early-returns whenever `races_duo.jsonl` exists. If the one `File.Move` fails
transiently (file held by a backup tool), the caller then CREATES `races_duo.jsonl`, and from
then on the migration never runs again — the old races exist, are never read, and are reported
missing from the head-to-head record. **Fix: merge when both files exist.**

## Class fix: JSON `null` tolerance (mechanisms confirmed; triggers currently unreachable)

Four findings killed individually by the realism gate, closed as a class:
- `PlayHistory.LoadAll` — `playedAt`/`replayFile`/`title` etc. null → every-frame NRE in
  DrawResults / stats screen refuses to open. Normalised on load.
- `LoadDuoRaces` — null `winner`/`p1Name` → NRE in the boot picker's duo card (drawn every frame,
  no catch). Normalised on load.
- `Settings.Load` — a file containing literal `null` deserializes to null, `?? new Settings()`
  swallows it with `existed=true`: quarantine, `.bak` rescue AND `CreateFor` all skipped, and the
  next save destroys the backup. Now routed through the quarantine like any other corruption.
- `LoadShared` — `"songDirs": null` accepted as healthy → menu build NREs every boot, unhealable
  (the healer itself NREs). Null-hardened on load.

## Also fixed

### 5. `tapJitterMs` is erased from the shared file by the first save after calibration
Mechanism confirmed by both verifiers (symptom merely cosmetic today): `Settings.Save` nulls the
field whenever the offset didn't change, and `SaveShared`'s merge backfills only
`lastProfile`/`lastPlayedUtc` — so the field vanishes from disk and the re-seed never restores
it. The merge now preserves it like the other fields.

### 6. Fixed `.tmp` sidecar names collide across instances *(unverified by agents — judged by hand)*
Both verifiers died at the session limit. Judged REAL and worth fixing: the harness running while
the game is open is exactly how Tom operates (finding 2 is that scenario), and both processes
write `<file>.tmp` beside the same targets — one instance can publish the other's payload.
Per-process tmp names close it for one line per writer.

### 7. `_profileKeys` staleness *(unverified by agents — judged by hand)*
Cache is correctly maintained by in-process writers; only a second instance's writes go stale.
Marginal, but the fix is one line with no cost — the cache is cleared when the picker opens, so
every visit re-reads the disk truth.

## Rejected, agreed, no action
- **Undeletable replay file disowns future replays** — needs a manually read-only file inside
  AppData; crashes can't produce one. (The shared-`try` mechanism it rode on is fixed in 3.)
- **`OptionValue` shows "not run" for the wizard on non-Tom profiles** — unreachable: those rows
  render "set by Tom" first (verified against the current row lists).
