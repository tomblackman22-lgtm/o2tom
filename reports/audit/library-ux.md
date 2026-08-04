# Library UX audit — 715-song scale (deep reviewer: library-ux)

Reviewed: `client/src/Game/Main.cs` (menu/list/preview code, lines ~500–1610) + `reports/shots/menu.png` (718 songs visible, "1/718 · SORT TITLE").
All fixes respect LOCKED DECISIONS — nothing touches judgement semantics, lane rendering, themes, or profile identity.

---

## 1. No letter-jump — 718 title-sorted songs are ~72 PageDowns away
- **File:** `client/src/Game/Main.cs:1195-1204` (navigation switch), `1173-1186` (letter keys consumed by shortcuts)
- **Issue:** Every letter key is a shortcut (F fav, S similar, V fav-view, E endless, A autoplay, B/G modes, C custom, T stats, O sort, P player), so there is no type-to-jump and no A–Z index. Reaching a song starting with "X" from the top of a 718-row title-sorted list needs ~70 PageDown presses or holding Down for ~30 s. This is the single biggest daily-player friction at this scale.
- **Fix:** Add **Shift+letter = jump to next song whose title starts with that letter** (cycles on repeat press, wraps). Guard the existing letter shortcuts with `!key.ShiftPressed` (`O` already uses Shift for reverse-sort — leave `O`/`Tab` exempt). ~15 lines: in the nav switch, `if (key.ShiftPressed && CharFromKey(key) is { Length: 1 } c && char.IsLetter(c[0]))` → scan `_filtered` from `_menuIndex+1` for `Title.StartsWith(c, OrdinalIgnoreCase)`, set `_menuIndex`, `ResetPreviewDwell()`. Works under any sort mode, not just title.
- **Impact:** high · **Risk:** low

## 2. PageUp/PageDown hardcoded to ±10 rows, decoupled from the visible window
- **File:** `client/src/Game/Main.cs:1157-1158` (search mode), `1199-1200` (nav mode), `1458` (`maxVisible` computed only in draw)
- **Issue:** The visible window is `maxVisible = (_h - 104 - 64) / 44` (~12 rows at 720p, ~20+ at 1440p) but paging moves a fixed 10 — on a tall window a "page" is less than one screen, and there is no faster skip tier at all. 718 songs ÷ 10 = 72 presses end-to-end.
- **Fix:** Cache the draw-time value into a field (`_pageSize = maxVisible;` in `DrawMenu`, default 10) and use `MoveSelection(±_pageSize)` in both call sites. Add **Ctrl+PageUp/Down = ±10 % of `_filtered.Count`** as the coarse tier. Two-line change plus one field.
- **Impact:** med · **Risk:** low

## 3. No scroll-position indicator on the list itself
- **File:** `client/src/Game/Main.cs:1443-1512` (list draw — nothing after the row loop), `1426-1427` (only signal is the micro "1/718" counter top-left)
- **Issue:** The window is always centred on the cursor with no scrollbar/thumb, so mid-list the view gives zero spatial sense of where you are in 718 songs or how much is left — the micro counter is far from where the eye rests. (Confirmed in `menu.png`: list right edge is bare.)
- **Fix:** After the row loop, draw a 2 px track+thumb on the list's right edge: track `new Rect2(listRight + 4, listTop, 2, maxVisible * rowH)` in `UiTokens.Rule`; thumb offset `first / (float)_filtered.Count`, height `max(12, maxVisible / (float)_filtered.Count * trackH)` in `UiTokens.Muted`. Skip when `_filtered.Count <= maxVisible`. Pure decoration on existing draw prims — no input change.
- **Impact:** med · **Risk:** low

## 4. Cursor position is thrown away on every re-filter/sort — selection jumps to a random song
- **File:** `client/src/Game/Main.cs:812` (`ApplyFilter` just clamps `_menuIndex`), callers at `1176` (V), `1177` (Tab genre), `1181` (O sort), `1283` (Esc clear)
- **Issue:** Cycling sort with O while sitting on a song moves the cursor to whatever now occupies the old numeric index; same for Tab genre, V favourites, and Esc-clearing filters. A daily player cycling sort to "level" to see where the current song ranks instantly loses the song. At 715 songs, relocating it costs a search.
- **Fix:** In `ApplyFilter`, capture `SongEntry? keep = _filtered.ElementAtOrDefault(_menuIndex)` at entry; after rebuilding `_filtered`, `int i = keep is null ? -1 : _filtered.IndexOf(keep); _menuIndex = i >= 0 ? i : Math.Clamp(...)`. Reference equality is safe — `SongEntry` instances are stable for the app lifetime (rebuilt only by F5 `BuildMenu`).
- **Impact:** high · **Risk:** low

## 5. Similar-mode (S) lands the cursor on the offset wizard; wizard pollutes every filtered view
- **File:** `client/src/Game/Main.cs:1215-1222` (`_menuIndex = 0` after S), `777-784` (`s.IsWizard ||` bypasses favourites/genre/search filters), `800` (wizard scores `double.MaxValue` in similar ranking)
- **Issue:** Press S on a song → wizard is pinned at index 0 of the similar-ranked view and the cursor jumps to it, so the first thing "similar songs" shows you is the offset wizard. Same pin means a search for "xepher" reports "2 songs" (wizard + 1 match), and wrapping Up from the first real song stops on the wizard in every view.
- **Fix:** (a) In the S handler replace `_menuIndex = 0` with `_menuIndex = Math.Max(0, _filtered.FindIndex(s => !s.IsWizard))` — that row is the target song itself (self-similarity is `double.MaxValue`), which is the right anchor. (b) Drop the `s.IsWizard ||` escape from the search/genre/favourites predicates so the wizard appears only in the unfiltered view — counts become honest and similar-mode starts at real music. Wizard stays reachable exactly where a daily player expects it: the default list.
- **Impact:** high · **Risk:** low

## 6. Missing-HX fallback is silent, and badge columns don't line up across rows
- **File:** `client/src/Game/Main.cs:980-988` (`SlotFor` silently clamps to nearest slot), `1505-1511` (badges positioned by slot *index*, not difficulty), `1555` (detail "level" row shows fallback level with no name)
- **Issue:** On the HX tab a song with only EX/NX silently selects NX: the detail pane says "level 15" as if it were HX, and Enter plays NX with zero indication. Separately, OJN slots skip empty charts (`Main.cs:624-627`), so a song missing NX renders its HX badge in column 2 while neighbours render HX in column 3 — the badge grid shimmers as you scroll and can't be read vertically.
- **Fix:** (a) For OJN entries render three *fixed* columns keyed by `DiffName` ("EX"/"NX"/"HX"), leaving a muted "·" in missing columns — a blank HX column under the active HX tab makes the fallback instantly visible (non-OJN single-slot songs keep index layout). (b) In the detail pane, when `infoSlot.DiffName` differs from the active tab's want, render the level row as e.g. `15 · NX` in `UiTokens.Muted` so what Enter will actually play is named.
- **Impact:** high · **Risk:** low

## 7. Preview pipeline: a stale in-flight parse blocks the next preview, and the cache is a 4-entry FIFO
- **File:** `client/src/Game/Main.cs:942-946` (`StartPreview` bails and retries while any `_previewLoadTask` is running), `211-221` (`CacheOjn`: evicts `_ojnCacheOrder[0]`, never bumps on hit — FIFO not LRU, cap 4), `935` (cache hit doesn't touch order)
- **Issue:** Only one preview parse may be in flight. Scroll from song A (big OJM, parse ~1-3 s) to song B: B's load cannot even *start* until A's finishes, so worst-case time-to-audio is A's remaining parse + B's full parse + the 700 ms dwell — easily 3-5 s of silence while browsing, the exact moment previews matter. And with a 4-entry FIFO that never promotes hits, bouncing between 5 neighbours re-parses constantly; hot favourites get evicted by transient dwells.
- **Fix:** (a) Keep the stale task running (its result still lands in cache at `884`) but allow one *additional* concurrent load: replace the single `_previewLoadTask/_previewLoadPath` pair with a small `Dictionary<string, Task<OjnData>>` capped at 2; `PreviewTick` reaps any completed entry into the cache and builds the preview iff its key matches the current selection. (b) Make `CacheOjn` LRU: on `TryGetValue` hit, move the key to the end of `_ojnCacheOrder`; raise the cap to 8 (samples are the memory cost — 8 is still bounded, and Enter-after-preview stays an instant cache hit).
- **Impact:** high · **Risk:** med (touch the task-reaping carefully; keep the corrupt-OJM warning path at `889-893`)

## 8. Sorting by bpm / recent / best-acc gives a list you can't verify — sort key invisible in rows
- **File:** `client/src/Game/Main.cs:725-733` (six sort modes), `1502-1503` (rows always show the notes count in the data column)
- **Issue:** Under `sort bpm`, `sort recent`, or `sort best acc` every row still shows only the note count — the value the list is ordered by appears nowhere, so the ordering looks arbitrary and comparing neighbours (the whole point of sorting) requires selecting each row and reading the detail pane. "SORT TITLE" in the micro header is also the only state readout, far from the list.
- **Fix:** When `SortNames[_sortMode]` is `bpm`/`recent`/`best acc`, repurpose the existing notes column (`notesX`, same width/alignment/`UiTokens.Data` style) for the active key: `{Bpm:F0}`, a compact age ("2d", "3w", "—"), or `{BestAcc:P1}` ("—" if unplayed) via the already-written `Best(s)` helper hoisted to a small shared method. `title`/`level`/`notes` modes keep the notes count. Zero new layout, one column swap.
- **Impact:** med · **Risk:** low

---

### Ranking for a daily player (feel-it-immediately order)
1. Letter-jump (#1) — turns 30 s of scrolling into 2 keys.
2. Preview concurrency + LRU (#7) — kills the silent-browse dead zone.
3. Selection preserved across sort/filter (#4) — stops losing your place.
4. Honest HX fallback + aligned badges (#6) — trust in what Enter plays.
5. Similar-mode anchor + wizard scoping (#5).
6. Sort-key column (#8), true paging (#2), scrollbar (#3).
