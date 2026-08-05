# b — kid delight (design round, for Mia)

**Brief:** propose things that do not exist yet, for a six-year-old who plays 3 keys, gets stars,
cannot fail. Small and certain over large and speculative. Nothing that can make her feel she failed.

**What I read.** `reports/shots/*.png` re-captured under `--profile=mia --shots` (menu, profile,
results, in-song, all eight themes); `Main.Menu.cs` (list build, filter, row draw, kid footer),
`Main.Results.cs` (`DrawKidResults`, `StarsFor`), `Main.Duo.cs` (her card on the race results),
`Main.Options.cs` (`DrawProfile`, her settings rows), `GameSession.cs` (her HUD strip, the unicorn,
the sparkle bursts), `Settings.cs` (`ApplyMiaDefaults`, per-profile files), `Core/PlayLog.cs`
(history + `PreviousBest`), `charter/make_mia_art.py`. Her real state on disk:
`o2tom_settings_mia.json` (3 keys, practice gauge, hi-speed 3.25, Unicorn Sparkle combo, **empty
favourites**), and **no `history_mia.jsonl` at all** — she has never had a recorded run.

---

## What already exists (checked, so I am not proposing it again)

| Already there | Where |
|---|---|
| Cover thumbnails in her song rows (36 px, kid profiles only) | `Main.Menu.cs:1341` |
| Plain-English EASY / NORMAL / HARD tabs, CUSTOM tab removed | `Main.Menu.cs:702`, `TabCount` |
| Stars 0–3 per run, all three slots always drawn, "N more good hits for the next star" | `Main.Results.cs:353`, `377` |
| Lifetime "N stars collected" | `Main.Results.cs:388` |
| A real PLAY AGAIN button, not a footer hint | `Main.Results.cs:392` |
| Practice gauge — she cannot fail | `Settings.ApplyMiaDefaults` |
| Unicorn on the gauge, pink sparkle-star hit bursts, big pink combo | `GameSession.cs:424`, `519` |
| Her own words on the settings screen | `Main.cs:1610` `KidOptionRows` |
| Stars + cheer on her side of a 2-player race, win or lose | `Main.Duo.cs:441` |
| Bigger type and higher contrast for her (`MicroKid`, `MutedKid`) | `UiTokens.cs:37`, `149` |
| Kid-proof denylist A B E G V | `Main.Menu.cs:867` |

**Dropped after checking:** a cover-grid "picture wall" song browser (she already gets a 240 px cover
in the detail pane for whatever row she is on, and a grid would fork the whole list/hit-test code);
a "favourites view" key (V is denied on purpose — proposal 1 solves the same need without a key).

---

## The seven gaps

### 1. Her library is not hers, and she cannot get back to last night's song

**Problem.** Her list is 722 rows, and the first four are *Tom's* analyser output —
`[TRAINING] Drill: Chords (tom)`, `Drill: Keys Space+K (tom)`, `Drill: LN releases (tom)`,
`Drill: Precision (tom)`. They have no cover, level 0, and they are the first four things she lands
on. Below them the library is sorted by level ascending, so the song she loved yesterday is
somewhere in 722 alphabetically-unrelated rows reachable only by holding ↓. She *can* press F to
favourite (F is not denied) but V — the only way to see favourites — **is** denied, so the star she
sets goes nowhere. The `●` "you have played this" marker exists but is a 10 px grey dot.

**Proposal.** For her profile only, the list opens on **her own songs first**: everything she has
played or starred, most-recently-played at the top, then the whole library underneath. Tom's
training drills and the built-in test charts drop out of her view entirely.

**Why it matters.** This is the single biggest thing standing between "I want to play" and playing.
A six-year-old does not navigate 722 rows; she wants the one from last time. It also finally makes
her ★ do something, and it turns "I played this" into visible progress with no reading. Tom's list
is untouched.

**Sketch.**
- `ApplyFilter()` (`Main.Menu.cs:454`), **not** `BuildMenu` — the shots tour reads `_songs` via
  `DefaultShotSlot()`, so filtering must happen in the view or the mia tour breaks.
  After `_filtered = SortView(view.ToList())`:
  ```
  if (Settings.IsMia)
  {
      _filtered = _filtered.Where(s => !s.Title.StartsWith("[TRAINING] ")
                                    && !(s.Artist.Length == 0 && s.CoverSource is null)).ToList();
      if (_searchQuery.Length == 0 && _genreFilter.Length == 0 && _similarTo is null)
      {
          bool Hers(SongEntry s) => _favKeys.Contains(s.FavouriteKey) || BestOf(s) is not null;
          var hers = _filtered.Where(Hers)
              .OrderByDescending(s => BestOf(s)?.LastPlayed ?? DateTime.MinValue).ToList();
          _filtered = hers.Concat(_filtered.Where(s => !Hers(s))).ToList();
          _kidShelf = hers.Count;
      }
      else _kidShelf = 0;
  }
  else _kidShelf = 0;
  ```
  (`BestOf` already resolves per width — `Main.Menu.cs:406` — so her 3-key history is what counts.)
- `DrawMenu()` row loop (`Main.Menu.cs:1303`): shelf rows reuse the existing `margin + 10` gutter for
  a pink ★ (a row that is already a favourite just keeps the one it has). Where the boundary falls
  on screen, one 1 px pink hairline across the list at `listTop + (_kidShelf - first) * rowH`.
  No extra row is consumed, so `_rowHeight`/`_rowFirst` and the mouse hit test are unchanged.
- Her header line (`Main.Menu.cs:1259`) becomes
  `$"{_kidShelf} songs you've played · {_filtered.Count} songs"` when `_kidShelf > 0`.
- `_menuIndex` survives the re-partition already — `ApplyFilter`'s `keep` reference test.

**Files.** `client/src/Game/Main.Menu.cs` (`ApplyFilter`, `DrawMenu`, one new `int _kidShelf`).

**Effort:** small. **Risk:** low — one profile, one list, no new state on disk.

---

### 2. She can never beat herself

**Problem.** Tom's results screen has NEW BEST and a `prev best … · …` line. `DrawKidResults`
reads **neither** `_prevBest` nor `_newBest`, even though `SaveRunArtifacts` has already computed
both (`Main.cs:1486`). So she can play Little Star ten times, go from one star to three, and the
screen says exactly what it said the first time. On the 2-player screen her card is even blunter:
the biggest thing on it can be `TOM WINS`, and her personal history appears only as a grey 10 px
`MIA best on this song: 61.4%` at the bottom.

**Proposal.** A positive-only personal-best line. Solo: under the headline, `YOUR BEST EVER!` in
pink when she beats her own record on that chart at that width, or `FIRST TIME ON THIS SONG!` when
there is nothing to beat. Duo: the same `YOUR BEST EVER!` inside her pink card, **regardless of who
won the race**.

**Why it matters.** Beating your own record is the only form of progress a six-year-old reads
instantly, and it is the one competitive result that is always available to her — even in a race she
lost to her dad. It is also nearly free: the data is already on screen-adjacent state.

**Sketch.**
- `DrawKidResults` (`Main.Results.cs:330`), after the headline:
  ```
  if (!_session.Autoplay)
  {
      string flag = _prevBest is null ? "FIRST TIME ON THIS SONG!"
                  : _newBest        ? "YOUR BEST EVER!" : "";
      if (flag.Length > 0)
          DrawString(UiTokens.Display, new Vector2(0, _h * 0.26f + 54), flag,
              HorizontalAlignment.Center, (int)_w, UiTokens.Section, Fade(UiTokens.Pink, a0));
  }
  ```
  **Nothing at all when she did worse.** No ghost stars, no "you got 3 last time" — a shortfall must
  never appear on her screen.
- Duo (`Main.Duo.cs:441`, inside `if (sides[i].pink)`): the same line under the cheer, from a
  **pre-append** snapshot. `_duoTally.songBest` is computed from `DuoRaces()` *after*
  `SaveDuoRun()` has already appended this race, so a naive `accuracy > songBest.P2Accuracy` is
  always false. Capture it in `SaveDuoRun()` (`Main.Duo.cs:352`) before the append:
  `_raceKidPrevBest = DuoRaces().Where(r => r.Title == title).Select(r => r.P2Accuracy).DefaultIfEmpty(-1).Max();`
  then test `sides[i].accuracy > _raceKidPrevBest`. That ordering is the whole trick.

**Files.** `client/src/Game/Main.Results.cs`, `client/src/Game/Main.Duo.cs`.

**Effort:** small. **Risk:** low. The one thing to get right is the duo snapshot ordering.

---

### 3. A sticker shelf — the thing that remembers her

**Problem.** Everything she keeps between sessions is one sentence: `47 stars collected`. That is a
number, and a number does not accumulate *visibly*. She has nothing she can look at and say "that is
mine, and there is one more space in it". There is no reason to come back tomorrow specifically.

**Proposal.** Every 5 stars fills one of **12 sticker slots**. The shelf is drawn on her results
screen under the star total: earned stickers in full colour, the rest as the same art at 10% alpha,
so the empty ones are the pull. When a run crosses a multiple of five, the new sticker scales in
last and gets a line of its own. Her count also appears on her card at the "who's playing?" gate, so
the reason to come back is visible **before she has even chosen a profile**.

**Why it matters.** This is the "ask to play again tomorrow" mechanic, and it is honest: stickers
come from stars, stars come from accuracy, so nothing is handed to her. Crucially it needs **no new
save file** — the count is derived from the history she already writes, so there is no new thing that
can corrupt and lose her progress.

**Sketch.**
- `charter/make_mia_stickers.py`, the same shape as `make_mia_art.py` (PIL, 4× supersample, flat
  pastel, the palette constants already in that file): 12 × 96 px PNGs into
  `client/assets/mia/stickers/01_rainbow.png` … `12_crown.png` (rainbow, cupcake, heart, cat,
  flower, moon, butterfly, ice cream, balloon, rocket, cloud, crown).
- Rule: `int Stickers(int stars) => Math.Min(12, stars / 5);` — one line, no state.
  `_kidStarTotal` already exists (`Main.Results.cs:383`).
- `DrawKidResults`: a 12-slot row at 44 px under `N stars collected`, textures cached in the same
  `Dictionary<string, Texture2D?>` pattern `MiaTex` uses (`GameSession.cs:335`) so a missing or
  corrupt file costs one failed load, not one per frame. Locked slots at `A = 0.10`.
  Below it, at `MicroKid`: `$"{5 - stars % 5} more stars for a new sticker"`.
  When `Stickers(_kidStarTotal) > Stickers(_kidStarTotal - stars)`: `"you unlocked a new sticker!"`.
- `DrawProfile` (`Main.Options.cs:144`): her blurb array gains
  `$"★ {stars} · {stickers} stickers"`, read from `history_mia.jsonl` once and cached the way
  `_profileKeys` is (the picker redraws every frame — it must not read a file per frame).

**Files.** `charter/make_mia_stickers.py` (new), `client/assets/mia/stickers/*` (new),
`client/src/Game/Main.Results.cs`, `client/src/Game/Main.Options.cs`.

**Effort:** medium — the 12 sprites have to look like the unicorn, not clipart, and that is a real
afternoon. The code around them is small. **Risk:** low (derived data, no new persistence).

---

### 4. The stars land silently, and the total does not move

**Problem.** The stars scale in over 200 ms each and then sit there; `47 stars collected` is a static
string that was already 47 before she looked. The moment where a reward is *added to a collection* —
the entire payoff loop for a six-year-old — is not on screen. And the game makes **no UI sound at
all**: nothing in `client/src/Game` plays anything outside a song.

**Proposal.** After the three stars land, the earned ones **fly into the total**, which counts up one
per arrival, each with a short chime.

**Why it matters.** "See the thing you earned join the pile, hear it land" is the oldest reward loop
there is, and it is the difference between reading a number and feeling it. It is also entirely
draw-time — one extra int of state.

**Sketch.**
- `DrawKidResults`: `int before = _kidStarTotal - stars;` Timeline off the existing `_resultsShownAt`:
  stars grow at 200/360/520 ms (unchanged), then star *i* tweens from its slot centre to the total's
  baseline over `UiTokens.Slow` (320 ms) starting at `900 + i * 120` ms, easing with the same
  `1-(1-a)²` curve the hit bursts use (`GameSession.cs:523`). The printed total is
  `before + (number of stars that have landed)`.
- **Prerequisite:** `_kidStarTotal` is only reset in `SelectProfile` (`Main.Options.cs:45`) and is
  **not** invalidated when a run is appended, so the second results screen of a session shows a stale
  total. `NoteHistoryAppended` (`Main.cs:579`) must set `_kidStarTotal = -1`. Without that this
  proposal counts up to the wrong number.
- Sound: `charter/make_mia_sfx.py` writes `client/assets/mia/star.wav` with python's `wave` module —
  three sine pings 660/880/1320 Hz, 120 ms, −12 dBFS, 8 ms fade-out. Load with
  `KeysoundBank.StreamFromFile` (already public, already used for library audio at `Main.cs:1019`)
  into a dedicated `AudioStreamPlayer _sfx` created in `_Ready` beside `_player`, volume tracking
  `_settings.MasterVolume`. Gated on `Settings.IsMia && !_session.Autoplay`, and **never** while
  `_state == State.Playing` — nothing may sit on top of the keysounds.

**Files.** `charter/make_mia_sfx.py` (new), `client/assets/mia/star.wav` (new),
`client/src/Game/Main.Results.cs`, `client/src/Game/Main.cs` (`_sfx`, the `_kidStarTotal` reset).

**Effort:** small. **Risk:** low. The only care needed is that the chime cannot reach an in-song frame.

---

### 5. Today's song

**Problem.** Nothing about the game is different tomorrow. Her list is the same 722 rows in the same
order, and the only thing that changes is a number going up. There is no answer to "what shall I
play?" that does not require reading 722 titles.

**Proposal.** One song is **today's song** — chosen by the date, the same for the whole day, a
different one tomorrow. It sits at the top of her shelf with a pink `TODAY` tag, and once she has
played it today the tag becomes a pink tick.

**Why it matters.** It is a small, concrete, no-reading reason for a six-year-old to open the game
today rather than not; and it quietly walks her through a 722-song library one picture at a time
instead of leaving her on the same four songs forever. It cannot punish her — if she never plays it,
tomorrow it is simply a different song.

**Sketch.**
- `Main.Menu.cs`: `SongEntry? TodaysSong()` over `_songs.Where(s => s.CoverSource is not null)`
  ordered by title, indexed by a **stable** hash of `DateTime.Today.ToString("yyyy-MM-dd")` — an FNV-1a
  over the string, *not* `string.GetHashCode()`, which is randomised per process in .NET and would
  pick a different song every launch. Cached in `(DateOnly day, SongEntry? song)`.
- `ApplyFilter`, inside the same `Settings.IsMia` block as proposal 1 and only when no search/genre
  is active: move that entry to index 0 (and count it in `_kidShelf`).
- `DrawMenu` row loop: when `Settings.IsMia && i == 0 && entry == TodaysSong()`, draw `TODAY` at
  `MicroKid` in `UiTokens.Pink` in the space the note-count cell uses, or a pink `✓` if
  `BestOf(entry)?.LastPlayed.Date == DateTime.Today`. **Row height stays 44 px** — a double-height
  hero row would have to special-case `_rowHeight`/`_rowFirst` and the mouse hit test for one row,
  and that is not worth it on the first pass.

**Files.** `client/src/Game/Main.Menu.cs`.

**Effort:** small. **Risk:** low. The one trap is the hash: `GetHashCode()` would silently reshuffle
"today's song" on every launch and quietly kill the whole point.

---

### 6. The unicorn does not care

**Problem.** Her unicorn is drawn into a fixed 44 × 44 rect at the top of the gauge
(`GameSession.cs:424`) and never moves for the whole song. She plays practice gauge, so the bar it
sits on is the jam bar — the one thing on her screen that could react to her doing well is inert.
Mid-song, the only feedback she gets is a combo number.

**Proposal.** The unicorn **hops** when her streak crosses 10, 25, 50, 100, and when a jam lands —
with three of her existing pink sparkle stars puffing off it. It reacts to nothing else: it never
droops, never changes colour, never acknowledges a miss.

**Why it matters.** A six-year-old is not reading `STREAK 27`. She is watching the unicorn. Making
the one character on screen respond to her playing well is the cheapest possible way to turn a
counter into a friend — and the asymmetry (celebrates good, ignores bad) is exactly the rule the
whole profile is built on.

**Sketch.**
- `GameSession.cs`: `private double _cheerAt = double.MinValue;` set in `Register(JudgeEvent)` when
  `Score.Combo` crosses one of `{10, 25, 50, 100}` (or on a jam). In the gauge block:
  ```
  float k = (float)Math.Clamp((t - _cheerAt) / UiTokens.Slow, 0, 1);
  float pop = MathF.Sin(k * MathF.Pi);          // 0 → 1 → 0
  float sz = 44 * (1 + 0.25f * pop), hop = 10f * pop;
  c.DrawTextureRect(uni, new Rect2(gx + GaugeW/2 - sz/2, 4 - hop, sz, sz), false);
  ```
  plus three sparkles pushed into the **existing** `_bursts` list at the cheer instant so the
  in-song frame allocates nothing new.
- Mirror it in `DuoSession.cs` (its own unicorn/star loader, ~`:376`/`:486`) so her side of a race
  gets it too.
- Locked rules check: lanes stay pitch black, no lane backlight, the gauge stays right of the field,
  the accent is untouched, judgement semantics untouched. Only the unicorn's own rect moves.

**Files.** `client/src/Game/GameSession.cs`, `client/src/Game/DuoSession.cs`.

**Effort:** small. **Risk:** low, but this is the only proposal that touches the in-song frame — it
must not allocate, hence reusing `_bursts`.

---

### 7. "One more like this" — a next song she can choose by picture

**Problem.** Her results screen offers exactly two ways out: PLAY AGAIN, or Esc back into 722 rows.
So she plays the same four songs forever. The game already knows which songs *sound like* this one —
`reports/similarity.json`, 714 songs, loaded into `_audioSimilar` at `Main.Menu.cs:417` — and that
index is currently reachable only through Tom's `S` key, which re-sorts a list rather than offering
a song.

**Proposal.** A second button under PLAY AGAIN: **ANOTHER SONG**, with the suggested song's cover
drawn beside it. One click and she is playing something new that sounds like the thing she just
enjoyed. Two buttons, two pictures, no reading required.

**Why it matters.** It is the only mechanism that grows her taste without an adult in the loop, and
it uses an asset that already exists and is currently invisible to her.

**Sketch.**
- Resolve once on entering `State.Results` (not per frame): current song's `CoverSource.SourcePath`
  → `_audioSimilar` neighbours → first that maps to a `SongEntry` with a cover and an EASY slot;
  fall back to the metadata `Similarity()` scorer (`Main.Menu.cs:437`) when the song has no
  fingerprint (library / BMS / built-in charts). Store `SongEntry? _kidNext`.
- `DrawKidResults`: a 260 × 52 button at `_h - 56` mirroring the PLAY AGAIN button
  (`Main.Results.cs:392`) with a 40 px cover to its left and the title at `MicroKid` under it.
  `Zone(rect, () => { if (SlotFor(_kidNext) is { } s) Activate(s); })`, plus `N` on the key legend.
- She plays 3 keys on the practice gauge, so a hard neighbour cannot fail her — it just yields fewer
  stars. Worth saying out loud rather than trying to level-match.

**Files.** `client/src/Game/Main.Results.cs`, `client/src/Game/Main.Menu.cs` (expose the resolve).

**Effort:** medium. **Risk:** low–medium — the resolve has to be cheap and must degrade to "no
button" rather than a dead target when nothing suitable is found.

---

## If only three land

1. **#1 her songs first** — she cannot reach the song she loves; everything else is decoration until
   she can.
2. **#2 you beat your own record** — near-zero cost, and it is the only "I won" a six-year-old can
   always have.
3. **#3 the sticker shelf** — the actual answer to "why would she ask to play again tomorrow".

`#4` is the cheapest way to make `#3` feel like a reward rather than a readout, and should ship with it.
