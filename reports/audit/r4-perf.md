# r4 — performance & resources audit (perf reviewer)

Scope: per-frame allocations and repeated work at the 1000 fps in-song cap and the 240 fps menu cap,
plus texture/audio/cache lifetime. Nothing here touches judgement semantics, the hardcoded base UI,
the combo ruling, key layouts, the duo routing, or the height-scaled scroll rate.

Context that makes all of this matter: `Main._Process` ends with an unconditional `QueueRedraw()`
(Main.cs:2011), so **every** screen re-runs its whole `_Draw` body every frame — 240×/s in menus,
1000×/s in-song and **while paused** (`_state` setter, Main.cs:80, treats Paused as Playing).

---

## 1. DuoSession's draw path allocates ~20 strings per frame at 1000 fps — solo's does not

`GameSession` has an explicit "format-once string cache" block (GameSession.cs:88-108) with a
change-key per readout, and the combo text is cached at GameSession.cs:682 with a comment warning
that the hot draw path must not allocate.

`DuoSession` has none of it. Per frame, per side:

- `DuoSession.cs:435` `$"{s.Score.Combo}"`
- `DuoSession.cs:445` `e.Tier.ToString().ToUpperInvariant()` — an **enum `ToString()`** (name lookup)
  plus a second string from `ToUpperInvariant`
- `DuoSession.cs:458` `s.Name.ToUpperInvariant()`
- `DuoSession.cs:461` `$"{s.Score.Score}"`
- `DuoSession.cs:464-466` `$"{s.Accuracy * 100:F0}%  x{s.Score.MaxCombo}"`

and once per frame in `DrawSpine`: `title.ToUpperInvariant()` (519), two `$"{la * 100:F0}%"`
(532/534), `leadText` + `ToUpperInvariant()` (552-553), the handicap line (560), the speed line
(564), the F3/F4 line (571), the progress line (578).

That is ~20 string allocations per frame ×1000 fps ≈ 20k strings/s of Gen0 garbage in the one mode
where two engines are already running. `_wordWidths` in ComboStyles still hits (string equality), so
the allocation buys nothing at all.

**Fix:** copy the solo pattern verbatim. Add to `Side`: `int ComboKey/ScoreKey/AccKey; string
ComboText/ScoreText/AccText;` and rebuild only when the source int changes. Add
`private static readonly string[] TierWords = { "COOL","GOOD","BAD","MISS" };` and index it with
`(int)e.Tier` instead of `ToString().ToUpperInvariant()` — GameSession.cs:90 already has exactly
this array. Uppercase `Name` and `Meta.Title` once in `MakeSide`/the constructor. Cache the spine's
percentage/lead/handicap/speed strings behind an int key (`(int)(la*1000)` etc.) or rebuild them at
~10 Hz off `Time.GetTicksMsec()`.

---

## 2. `KeysForProfile` does file IO + JSON deserialize from inside a draw call

`DrawProfile` (Main.cs:300) runs every frame at 240 fps. Lines 337-338 build each card's blurb with
`$"{KeysForProfile(id)} keys · F1 to change"`.

`KeysForProfile` (Main.cs:3958) returns `_settings.Keys` only for the **active** profile. For the
other two cards it runs `ProjectSettings.GlobalizePath` → `File.Exists` → `File.ReadAllText` →
`JsonSerializer.Deserialize<Settings>` (Main.cs:3963-3969). On the picker that is 2 non-active cards
× 240 fps = **480 file opens + 480 full Settings deserialisations per second**, every one of them
inside `try/catch`. A `Settings` object is not small (presets, favourites list, song dirs).

The fix is already written in the same file, twelve lines up: `DuoRecordLine` (Main.cs:820) caches
its file-derived tally in `_duoRecord` with the comment *"the profile card redraws at 240 fps and
this reads a file"*, and invalidates it on write (Main.cs:846).

**Fix:** add `private readonly Dictionary<string,int> _profileKeys = new();` — `KeysForProfile`
returns the cached value if present, otherwise does the read once and stores it.
`SetKeysForProfile` (Main.cs:3977) writes `_profileKeys[id] = keys`, and `SelectProfile`
(Main.cs:93) clears the entry for the profile it is leaving. Same cache-and-invalidate shape as
`_duoRecord`, no behaviour change.

---

## 3. `SlotFor` allocates a `DiffSlot` + a LINQ sort per visible row per frame; `ChartKey` allocates on every read

`DrawMenu` calls `SlotFor(entry)` once per visible row (Main.cs:2577) and again for the detail pane
(2668). With ~14 rows at 240 fps that is ~3,400 calls/second.

On the **CUSTOM tab** (`_diffFilter == CustomTab`), `SlotFor` (Main.cs:1909-1926) per call:
`entry.Slots.OrderByDescending(s => s.Level).First()` (OrderedEnumerable + sort buffer + delegate),
`CustomLevelFor` → `entry.Slots.Max(s => s.Level)` (another delegate + enumerator), `$"C{level}"`,
and **a whole new `DiffSlot` object**. On the normal tabs it is
`entry.Slots.FirstOrDefault(s => s.DiffName == want)` — `want` is a local, so this is a closure
allocation + delegate + enumerator per row per frame.

Compounding it, `DiffSlot.ChartKey` (Main.cs:381) is `=> $"{SongTitle}|{DiffName}"` — an
interpolated string built **on every access**. It is read at Main.cs:2582 per row per frame, at 2700
for the detail pane, and inside `BestOf` (1637) for every slot of every song it is asked about.

**Fix:** (a) memoise the row slots — `BuildMenu`/`MoveSelection`/difficulty-tab changes already know
when the view changes, so resolve `_filtered[i] → DiffSlot` once into a `DiffSlot?[] _rowSlots`
rebuilt on those events, and have `DrawMenu` index it. (b) Replace `OrderByDescending(...).First()`
with a plain max-scan loop over `entry.Slots` (they are a handful of items). (c) Turn `ChartKey`
into a lazily-cached backing field: `private string? _chartKey; public string ChartKey => _chartKey
??= $"{SongTitle}|{DiffName}";` — `DiffSlot` is init-only, so the value can never go stale.

---

## 4. The results screen re-derives every statistic and re-emits up to 4,000 `DrawRect`s per frame

`DrawResults` (Main.cs:3767) is a frozen report — nothing in it changes once the ~1 s entry sequence
(`Seq(0..3)`) has finished — yet at 240 fps it repeats, every frame:

- the hit-error scatter: `for (int i = 0; i < r.Records.Count; i += stride)` with `stride` capped so
  **up to 4,000 `DrawRect` calls per frame** (Main.cs:3831-3847) ≈ 960k canvas commands/second
- a full pass over `r.Deltas` for EARLY/LATE (3853)
- a second full pass over `r.Records` for the per-column table (3926-3933)
- `Enum.GetValues<JudgementTier>()` — allocates a fresh array every frame (3899) — with
  `tier.ToString().ToUpperInvariant()` inside the loop (3902): 8 strings/frame
- the `scoreRows` tuple array with 3 interpolated strings (3909-3912), plus `accStr`, the SESSION
  line, the prev-best line, and a `GetStringSize` measurement (3816)

The precedent for the fix is at Main.cs:3776 — `_resultsCurve` is already computed once and keyed on
`ReferenceEquals(_resultsCurveFor, _session)`.

**Fix:** extend that same guard to cover the derived numbers: on the frame where `_resultsCurveFor`
changes, compute and store `early`, `late`, `colTotal[7]`, `colOk[7]`, `accStr`, and the four
`CountOf` strings. For the scatter, precompute the mark positions once into a
`(Vector2 pos, int tier)[]` under the same guard so the per-frame work is a straight array walk with
no clamping/casting maths; if you want the draw-call count down too, draw the scatter into a child
`Node2D` that is only `QueueRedraw`n when the cache is rebuilt and fade it with the node's
`Modulate` instead of per-rect alpha — pixel-identical, drawn once.

---

## 5. `LayoutFor` / `DuoRightKeysFor` allocate a fresh array on every call, including on the key-input path

`LayoutFor` (Main.cs:27-34) returns `new[] { ... }` from every switch arm. `DuoRightKeysFor`
(Main.cs:52-53) is `DuoRightKeyPool.Take(...).ToArray()` — a LINQ iterator **plus** an array, every
call. `ActiveLayout` (Main.cs:38) is a property that calls `LayoutFor`.

Call sites that are hot or timing-critical:
- `PlayingInput`, duo branch (Main.cs:3381-3382): `LayoutFor(...)` and, when the first lookup misses,
  `DuoRightKeysFor(...)` — 1-2 arrays **per key press and per key release**, on the exact code path
  between the physical key and `_duo.Press`
- `PlayingInput`, solo (3393) and `WizardInput` (3548): one array per key event via `ActiveLayout`
- `DrawProfile` (336) and `DrawDuoLevels` (675): 2 arrays + `KeyList`'s `Select` iterator +
  `string.Join` result per card per frame at 240 fps

The seven layouts are compile-time constants (`DuoRightKeysNumpad`, `ColumnKeys` etc. right beside
them already are `static readonly`).

**Fix:** hoist them: `private static readonly Key[][] Layouts` indexed by `keys - 3` (keeping the
exact per-width rows in the doc comment), `LayoutFor(int keys) => Layouts[Math.Clamp(keys,3,7) - 3]`,
and the same for a `DuoRightLayouts` table built once from `DuoRightKeyPool`. Zero allocation, byte-
identical layouts, RECENT WORK untouched. Also pre-render the six `KeyList(...)` strings into a
static table so the card text is a lookup, not a `string.Join` per frame.

---

## 6. `Accent()` parses hex colour strings and is recomputed ~8× per frame

`GameSession.Accent` (GameSession.cs:251-260) on Mia's profile executes
`new Color("FF9ED9").Lerp(new Color("F45FBE"), breathe)` — two runtime HTML-hex parses — on **every
call**. `DuoSession.Accent` (DuoSession.cs:276) does the same, and `DrawSpine` calls
`Accent(false)`/`Accent(true)` five more times per frame (532, 533-535, 545-546, 555).

In `GameSession.Draw`/`DrawHud` the accent is a pure function of `Time.GetTicksMsec()` — i.e. one
value per frame — yet it is recomputed at lines 319, 516, 567 (inside the `MaxPills` loop, so up to
5×), 583, 615, 632 and 643. At the 1000 fps in-song cap that is ~8-12 evaluations/frame, each also
re-testing `Settings.IsMia` (a static string comparison, Settings.cs:152).

The gauge colours have the same problem: `new Color("57E389")`, `new Color("F5C211")`,
`new Color("ED333B")` are constructed from strings inside the per-frame draw (GameSession.cs:339-341).

**Fix:** promote all five to `private static readonly Color MiaSoft/MiaDeep/GaugeGood/GaugeWarn/
GaugeCritical` (ComboStyles.cs:86-91 already does exactly this for its palette). Then compute the
accent **once** at the top of `Draw`, store it in a field (`_accentThisFrame`) alongside the existing
`_w/_h/_judgeY` per-frame layout fields (GameSession.cs:111), and have `DrawHud` read the field.
Visually identical — every call inside one frame already returns the same colour.

---

## 7. `DrawMenu` rebuilds its tab strip, filter lists and per-row badge lookups from scratch every frame

At 240 fps, `DrawMenu` (Main.cs:2456) allocates, per frame:

- `new[] { "EASY", "NORMAL", "HARD" }` for non-Tom profiles (2476), then
  `baseTabs.Append(customLabel).ToArray()` (2479) — a LINQ iterator plus a 4-element array — plus
  `$"CUSTOM {CustomLevelFor(...)}"` (2477-2478), which re-runs `Slots.Max(...)`
- `new List<string>()` for the live-mode flags plus `string.Join(...).ToUpperInvariant()` (2529-2536)
- the header count/sort lines (2517, 2519 with `.ToUpperInvariant()`, 2525)
- per visible row: `FavKey(entry)` → `$"{Title}|{Artist}"` then an O(n) `List.Contains` over
  `_settings.Favorites` (2579); `entry.Slots.Any(ds => ...)` (2619); and
  `entry.Slots.FirstOrDefault(d => d.DiffName == DiffNames[si])` **three times per row** with `si`
  captured, so 3 closures + 3 delegates + 3 enumerators per row (2622-2624); plus the `cell`,
  `$"{ds.Level:F0}"` and `ChartKey` strings
- two footer `KeyRow` calls whose tuple arrays are constructed inline every frame, 10 and 11 hints
  (2723-2740)

**Fix:** build `tabs` once per (profile, custom level) change into a field rather than per frame;
make the footer hint arrays `static readonly` (the two dynamic captions can be a small mutable pair
updated when `JudgeMode`/`GaugeMode` change); replace `_settings.Favorites` with a `HashSet<string>`
and cache each `SongEntry`'s fav key on the entry; and precompute the three badge slots per entry in
`BuildMenu` (`DiffSlot?[3] BadgeSlots` on `SongEntry`) so the row loop is index lookups instead of
42 LINQ closures per frame.

---

## 8. The pause overlay runs at the 1000 fps in-song cap and re-measures every key hint four times per frame

`Engine.MaxFps` is set from `_state`, and Paused is still `State.Playing` (Main.cs:74-82) — correct,
because the countdown has to resume cleanly. But `DrawPauseOverlay` (Main.cs:4421) then runs 1000×/s
and does, every frame:

- `new string('▮', filled)` + `new string('▯', 10 - filled)` + the interpolated volume line
  (Main.cs:4456) — 3 string allocations/frame
- four `CentredKeyRow` calls (4460-4464). `CentredKeyRow` (4418) calls `UiKit.KeyRowWidth` — which
  measures **both** strings of every hint (UiKit.cs:60-62) — and then `KeyRow` → `KeyCap`, which
  measures **both again** (UiKit.cs:36, 39). That is 4 `Font.GetStringSize` calls per hint; with
  ~12 hints on the duo pause card, **~48 native text-shaping calls per frame at 1000 fps**, on top
  of a fresh inline tuple array per call.

`ComboStyles` already solved exactly this for judgement words with `_wordWidths` keyed
`(Font, int, string)` (ComboStyles.cs:46, 415-422), with the comment *"the word redraws every frame
but a session only ever uses a handful of combinations, and shaping is not free"*.

**Fix:** add the same `static readonly Dictionary<(Font,int,string), float>` measurement cache to
`UiKit` and route `KeyCap`/`KeyRowWidth` through it (this also pays off in every menu footer,
finding 7). Make the pause overlay's hint arrays `static readonly`. Precompute the eleven volume-bar
strings into a `static readonly string[11]` and index it with `filled`.

---

## 9. `DrawStats` recomputes its LINQ aggregates and composite format strings every frame

`_stats` is aggregated once (good), but `DrawStats` (Main.cs:4217) then re-derives display data at
240 fps on a screen that never changes: `new[]{"S+","S","A","B","C","D"}.Where(...).Select(...)` +
`string.Join` (4237-4238), `TimeSpan.FromMilliseconds` + the summary line (4236-4240),
`s.Insights.Take(7)` and `s.Charts.Take(8)` LINQ enumerators (4246, 4259), `s.Columns.Max(c =>
c.ProblemRate)` with a delegate (4271), a `chart.ChartKey[..33]` substring per row plus a
`{name,-34} {chart.Runs,4} ...` composite format (4262-4264) — the alignment syntax forces the slow
`string.Format` path, once per row, per frame.

**Fix:** compute the whole screen's text once when `_stats` is assigned (the same place `_stats` is
built) into a small `StatsView` record — header line, grades line, insight strings, the 8 pre-
formatted chart rows, `maxRate` — and have `DrawStats` do nothing but position and draw them.

---

## 10. The OJN cache is bounded by entry count, not by bytes

`CacheOjn` (Main.cs:460-475) keeps `while (_ojnCacheOrder.Count > 8)`. Each entry is an `OjnData`
record holding `Dictionary<int, OjmSample>` — and `OjmSample.Data` is the **whole decoded/decrypted
sample payload** as `byte[]` (OjmParser.cs:8) — plus the full `OjnPlayableChart`. A keysound-heavy
O2Jam song is tens of MB of samples; eight of them is an unbounded-in-practice resident set on a box
you have flagged as commit-limited, and the eviction is a plain `Remove` with no `Dispose` (unlike
`GetCover`, Main.cs:2782, which disposes on evict *"so the native texture frees immediately
(commit-limited machine)"*).

Note the cover cache is also 48 entries × ~1.9 MB (Main.cs:495, 2779) — same shape of risk, but that
one at least disposes.

**Fix:** track bytes, not entries. Sum `Data.Length` per `OjnData` when it is cached, keep a running
`_ojnCacheBytes`, and evict LRU until both `Count <= 8` **and** `_ojnCacheBytes <= ~256 MB`. Keep the
existing LRU touch behaviour (Main.cs:462-467) so neighbour-hopping still hits. A one-line
`GD.Print` of the resident total on evict makes the ceiling observable during a long session.

---

## Checked and found healthy

- `JudgeEngine.Sweep` lazily allocates and returns a shared `Empty` list on the (overwhelmingly
  common) zero-event frame (JudgeEngine.cs:49, 135, 168) — no per-frame garbage in the judge core.
- Both note-draw loops use precomputed beat arrays + a `_drawStart` cursor and break on the first
  off-screen head (GameSession.cs:80-82, 366-378; DuoSession.cs:62-65, 359-372).
- Burst lists are trimmed with a prefix `RemoveRange`, no predicate closure (GameSession.cs:433-435,
  DuoSession.cs:401-403).
- Mia's art is behind a **negative-caching** dictionary, so a missing file costs one `File.Exists`
  per process, not per frame (GameSession.cs:266-280, DuoSession.cs:286-300).
- `SkinAssets.Compose` composes from `_namedCache`/`_default` (SkinAssets.cs:126-182), so a profile
  switch or theme change reuses the same textures — `RebuildSkin` (Main.cs:2813) allocates one small
  wrapper object and leaks no GPU memory.
- The debug overlay already rebuilds its string at 4 Hz with an explicit comment about the per-frame
  allocation (Main.cs:4471-4481) — that is the pattern findings 1, 4, 7 and 9 should follow.
- Mouse handling adds no per-event garbage: `_UnhandledInput` (Main.cs:2014-2062) hit-tests
  pre-recorded `Rect2` structs and there is no `InputEventMouseMotion` handler at all.
- Preview and keysound banks are removed from the tree and `QueueFree`d before a new one is built
  (Main.cs:1749-1763, 3443-3450), and `BuildOjnPreview` is only reachable while `!_previewActive`.
