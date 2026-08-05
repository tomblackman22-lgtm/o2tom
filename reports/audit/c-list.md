# c-list — song list lane

Scope: `client/src/Game/Main.Menu.cs` only. Nothing else was touched.

Implemented:
- **b-first-five-minutes §2** — land on the song you last played, and say so in one line.
- **b-craft §7** — the song list re-staggers itself on every keystroke you type.
- **b-kid-delight §1** — the parts that live in the list: her shelf, her stars, her counts line.
- **b-kid-delight §4** — nothing (see "Not done", below). It lives in `Main.Results.cs`.

---

## 1. Land on the song you last played (b-first-five-minutes §2)

**Verified first.** The report's file:line references were still accurate: `LoadBests()` at
`Main.Menu.cs:330-352`, the counts line at `:1249-1256`, `ApplyFilter` at `:454`. The one thing that
has moved since the report was written is the mechanism — the report proposed walking `_bests` for
the newest `LastPlayed` and calling a helper from `SelectProfile`. The orchestrator has since added
`Settings.LastSong`, which is a better source (it is per-profile, it is authoritative, and it names
the exact *chart* rather than the newest of several), so that is what I read.

**What I did.**

- New `SelectLastPlayed()` beside `LoadBests`. It splits `_settings.LastSong` on the first `|`,
  finds the song by matching **`slot.SongTitle`**, not `entry.Title` (a training drill's row is
  titled `[TRAINING] Precision` while the run it wrote to history is titled `Precision`), sets
  `_diffFilter` to the tab that plays that chart, calls `ApplyFilter()`, then sets `_menuIndex` and
  re-arms the preview dwell.
- Two-pass match: **title + difficulty** first, then **title alone**. A custom level (`C34`), a BMS
  row (`BMS`), or a difficulty that has since been renamed still finds its song.
- `_diffFilter` is only moved when the difficulty maps to a real tab (`Array.IndexOf(DiffNames, …)`
  in `0..TabCount-1`), so Mia never lands on a fourth tab she does not have and a BMS/library/custom
  difficulty leaves the tab where the profile put it.
- Empty `LastSong` → `ApplyFilter()` and nothing else, i.e. index 0 exactly as today. A song that is
  no longer in the library → same. A song hidden by an active filter → `IndexOf` returns −1 and the
  cursor is left where `ApplyFilter` put it. No path throws.

**Where it is called from.** I cannot edit `Main.Options.cs`, so the call is at the tail of
`BuildMenu`, which now takes `BuildMenu(bool landOnLastSong = true)`. `SelectProfile`'s existing
`BuildMenu()` therefore gets the behaviour with no edit on your side. **F5 rescan passes
`landOnLastSong: false`** — you press F5 to see a song you just added, and the cursor jumping back to
last night's would be the list moving under your hand.

**The preview question the report flagged is not a question.** It worried that landing on the last
song means the 700 ms dwell preview fires on it. It already does that on whatever row the list opens
on — `ResetPreviewDwell` is called for index 0 today and the dwell timer is identical. This is not a
behaviour change and needs no decision from Tom.

**The caption.** `LastSessionLine()` returns
`LAST SESSION · 3D AGO · GARGOYLE HX · 4 RUNS · BEST 94.2%`, built from `_bests` +
`RunSummary.KeyOf(title, diff, keys)` — so it is **per key width**, like the row `●` markers and the
detail pane. A 7-key run says nothing on the 3-key list, and the line is simply absent. Drawn at
y = 88, left, muted, clamped to `listW * 0.55` so it cannot collide with the right-aligned live-flags
line that shares y = 88. It stands down on a narrow window when the search echo owns that line.
`!Settings.IsMia`, so the duo profile gets it too (denylist, not "is this Tom").

Cached per the house pattern, but with **no per-frame key allocation**: three field comparisons
(`_lastSessionFor`, `_lastSessionKeys`, `_lastSessionBuiltAt`) rather than an interpolated key string
like `_footerModesFor`. It rebuilds when the song changes, when the width changes, after 60 s (so the
age does not freeze on a machine left running), and whenever `LoadBests()` runs (`LoadBests` sets
`_lastSessionKeys = -1` on the way out — a rescan can change every number in the line without
changing the song it names).

---

## 2. The list no longer re-staggers on every keystroke (b-craft §7)

`ApplyFilter(bool restagger = true)`; the `_menuAnimStart` reset moved behind the flag.
`restagger: false` at exactly the three sites the report named, all inside `_searchMode`:
the typed character, Backspace, and Ctrl+F-clear-and-restart. **Everything else keeps the stagger** —
`BuildMenu`, sort, direction, genre, favourites, similar, Esc-clear-all, and `StartSearch`/search-Esc
(both of those widen the list back to everything and are the end of the interaction, not a refinement
inside it).

Search, the sort modes, the sort direction and the difficulty tabs are untouched in behaviour; only
the animation anchor moved. Nothing in the ordering pipeline changed for Tom.

---

## 3. Mia's list is hers (b-kid-delight §1)

All three pieces live in `ApplyFilter` and `DrawMenu`.

**Dev charts drop out of her view.** New `IsDevChart(SongEntry)`: the `[TRAINING] ` title prefix, or
every slot being a `TestChart` with no `LibraryPath`. Filtered **in the view, at the head of the
`view` chain in `ApplyFilter`**, never in `BuildMenu` — `DefaultShotSlot()` (`Main.Harness.cs:13-15`)
and the shots tour reach a playable chart through `_songs`, and taking these out of the model would
take those with it. I verified `_filtered` has no consumer outside `Main.Menu.cs` except the harness
wheel check.

I did **not** use the report's `Artist.Length == 0 && CoverSource is null` heuristic — that would also
drop any OJN or BMS song whose artist tag happens to be blank. `TestChart is not null &&
LibraryPath is null` identifies the repo's own charts exactly. Guarded: if dropping them would empty
her list (a checkout with no library and no songs dir), the drop is skipped and she gets them.

**The shelf.** After the similarity re-order (so `S` still wins when it is active), and only on the
plain list — no search, no genre, no similar, not favourites-only — everything she has starred or
played is hoisted to the top, most-recently-played first, and `_kidShelf` records how many. `Hers` is
`_favKeys.Contains(FavouriteKey) || BestOf(s) is not null`, and `BestOf` already resolves per key
width, so her 3-key history is what counts. `_kidShelf` is 0 for every other profile and for every
narrowed view, so nothing about Tom's list, the duo list, or any filtered list changes.

**Drawing.** Three small changes, no extra row consumed, `_rowHeight` / `_rowFirst` / the mouse hit
test all unchanged:
- Shelf rows draw the ★ in `UiTokens.ProfileSignal` (pink for her) at `MicroFor`, in the existing
  `margin + 10` gutter. Below the boundary — and in every other profile — the muted favourite star is
  exactly as it was. This is the first time her `F` does anything she can see, given `V` is denied.
- A 1 px `ProfileSignal @ 0.45` rule across the list where the boundary falls on screen.
- Her counts line becomes `12 SONGS YOU'VE PLAYED · 640 SONGS` when the shelf is non-empty, otherwise
  the old `N SONGS · PRESS ENTER TO PLAY` byte-for-byte. Cached in `KidCountsLine()` on two ints
  (`_kidShelf`, `_filtered.Count`) — no allocation per frame, where the old line built and uppercased
  a fresh string every frame.

**Denylist untouched.** No key was added to the Mia guard, none removed, and nothing new is gated on
"is this Tom" — the caption is gated on `!Settings.IsMia` (she gets the shelf count instead, and
cannot read a date), and the shelf itself is the only `IsMia`-positive branch, which is additive.

**Mouse parity.** No hit rect moved. The row `Zone`, the tab `Zone`s, the search box and the header
buttons are all untouched; the shelf only changes the *order* of `_filtered`, which the existing row
`Zone` closure already indexes correctly (`idx` is captured per row).

---

## Not done, deliberately

- **b-kid-delight §4 (stars fly into the total, chime).** Entirely `Main.Results.cs` +
  `Main.cs` + two new asset files. Nothing in it lives in the song list. Its stated prerequisite
  — `NoteHistoryAppended` (`Main.cs:579`) must set `_kidStarTotal = -1`, or the second results
  screen of a session counts up to a stale number — is a one-line change in `Main.cs`, which is
  yours. Flagging it because without it the proposal is wrong, not just incomplete.
- **b-kid-delight §1's "sticker shelf" / new-screen half, §3, §5, §7.** New screens or new persisted
  fields. Out of lane.
- **b-first-five-minutes §3 (drills belong to a place you can reach).** Removing the drills from
  Mia's view is done; giving Tom a route to them that is not `End` on 722 rows would be a new list
  mode. Not attempted.

## Needed from files I do not own

1. **`Main.Harness.cs` — REQUIRED, and the one thing likeliest to fail your build gate.** Its five
   `BuildMenu()` calls (`:94`, `:178`, `:257`, `:279`, `:324`) now land on whatever
   `Settings.LastSong` says on this machine. That is non-deterministic for a test, and one existing
   check is directly exposed: `[mia] C opens custom level` (`:106`) requires the selected row to be
   an OJN song, and Mia's last song could be a library chart. **Change all five to
   `BuildMenu(landOnLastSong: false)`**, then test the landing explicitly (below).
2. **`Main.cs:579` (`NoteHistoryAppended`)** — `_kidStarTotal = -1`, per b-kid-delight §4's
   prerequisite. Not needed by anything I shipped; needed by whoever takes §4.
3. Nothing else. `Settings.LastSong` as delivered is sufficient; I added no persisted field.

---

## Assertions to add to the self-test harness

All of these run in `InputSelfTest()` after a `BuildMenu(landOnLastSong: false)` so the starting
state is deterministic, then drive the real code path.

**A. Landing on the last played song, exact chart.**
```
Settings.ActiveProfile = "tom"; _settings = Settings.Load();
BuildMenu(landOnLastSong: false);
SongEntry probe = _songs.First(s => s.Slots.Any(d => d.DiffName == "NX"));   // any real song
_settings.LastSong = $"{probe.Slots.First(d => d.DiffName == "NX").SongTitle}|NX";
_diffFilter = 2;                     // stand somewhere else first
BuildMenu();                         // the landing path
Check("the list opens on the song you last played", _filtered[_menuIndex] == probe);
Check("and on the tab that plays that chart",       _diffFilter == 1);
```
Proves both halves of §2. The tab assertion is the one that catches a regression where the row is
right but Enter hands over a different difficulty.

**B. An unknown song does not throw and does not move the cursor.**
```
_settings.LastSong = "a song that is not in the library|HX";
_menuIndex = 0;
BuildMenu();
Check("a removed song lands on index 0", _menuIndex == 0 && _filtered.Count > 0);
_settings.LastSong = "";
BuildMenu();
Check("an empty LastSong lands on index 0", _menuIndex == 0);
```
Also worth a `"|"`-less value (`_settings.LastSong = "junk"`) — the `bar <= 0` guard.

**C. F5 does not teleport the cursor.**
```
_state = State.Menu; _menuIndex = 5;
Press(Key.F5);
Check("F5 rescans without jumping to the last played song", _menuIndex == 5);
```

**D. Search no longer re-anchors the row stagger (b-craft §7).** `_menuAnimStart` is the observable.
```
_state = State.Menu; _searchMode = false; _searchQuery = "";
Press(Key.F, ctrl: true);
_menuAnimStart = 1;                       // a sentinel the code must not overwrite
Press(Key.A);                             // typed character
Check("typing in search does not restart the row stagger", _menuAnimStart == 1);
Press(Key.Backspace);
Check("Backspace does not restart the row stagger",        _menuAnimStart == 1);
Press(Key.F, ctrl: true);                 // clear-and-restart
Check("Ctrl+F restart does not re-stagger",                _menuAnimStart == 1);
Press(Key.Escape);                        // leaving search IS a wholesale change
Check("Escape out of search does re-stagger",              _menuAnimStart != 1);
```
The last line is the one that stops someone "fixing" this by deleting the anchor entirely.

**E. Search, sort and tabs still work (the two prior regressions).** Worth pinning now that
`ApplyFilter` has a parameter:
```
Press(Key.F, ctrl: true); Press(Key.A);
Check("typed character still filters the list", _filtered.All(s =>
    s.Title.Contains("a", StringComparison.OrdinalIgnoreCase)
 || s.Artist.Contains("a", StringComparison.OrdinalIgnoreCase)));
Press(Key.Escape);
int wasSort = _sortMode; Press(Key.O);
Check("O still cycles the sort", _sortMode != wasSort);
Press(Key.O, shift: true);
Check("Shift+O still flips the direction", _sortDesc);   // or capture before/after
int wasTab = _diffFilter; Press(Key.Right);
Check("→ still moves the difficulty tab", _diffFilter != wasTab);
```

**F. Mia's shelf.** Needs a history entry; the cheapest setup is to fake one into `_bests` after
`BuildMenu` and re-filter.
```
Settings.ActiveProfile = "mia"; _settings = Settings.Load();
BuildMenu(landOnLastSong: false);
Check("[mia] no training drill is in her list",
    !_filtered.Any(s => s.Title.StartsWith("[TRAINING] ", StringComparison.Ordinal)));
SongEntry pick = _filtered[_filtered.Count - 1];       // something at the BOTTOM
_bests[pick.Slots[0].KeyAt(_settings.Keys)] =
    new BestStats { Plays = 1, BestAcc = 0.9, LastPlayed = DateTime.Now };
ApplyFilter();
Check("[mia] a song she has played is at the top of her list", _filtered[0] == pick);
Check("[mia] the shelf count is 1", _kidShelf == 1);
```
And that a star alone is enough, and that the shelf stands down inside a search:
```
_settings.Favorites.Add(_filtered[_filtered.Count - 1].FavouriteKey);
RefreshFavourites(); ApplyFilter();
Check("[mia] a starred song joins the shelf", _kidShelf == 2);
_searchQuery = "a"; ApplyFilter();
Check("[mia] a search is not re-partitioned", _kidShelf == 0);
_searchQuery = ""; ApplyFilter();
```
`_tourActive` is already true through `InputSelfTest`, so the `_settings.Favorites` write never
reaches the family's file — but reset `_settings.Favorites` / `_bests` afterwards anyway, since the
suite reuses the object.

**G. Mia keeps her keys.** The existing denylist checks (`[mia] A cannot start autoplay`,
`[mia] V cannot hide the whole library`, `[mia] C opens custom level`) all still apply unchanged —
please keep them, they are the guard against someone deciding the shelf means she needs an allowlist.
