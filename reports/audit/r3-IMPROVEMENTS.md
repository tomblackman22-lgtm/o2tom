# What changed in o2Tom — round 3

A plain-English list of everything that is better after this round of work. Nothing you already liked
was changed: the black lanes, the note colours, the hit line and the way judging works are all exactly
as they were.

---

## 2-player (you and Mia)

- Mia's simplified chart now spreads across all three of her keys instead of dumping most of the notes
  onto the same one, so she actually uses her left, middle and right hand.
- The middle of the screen is now a tug-of-war bar that visibly leans towards whoever is ahead, instead
  of the old gauge that barely moved all song.
- The space between the two sides now tells you which song you are playing.
- Both playfields now fit properly on a smaller window, where lanes used to run off the edge of the screen.
- Your side can never come out pink any more — pink is reserved for Mia, always.
- Holding a long note keeps your lane lit for as long as you actually hold the key, instead of the light
  blinking off after a fraction of a second.
- The demo mode now shows the judgement words, hit sparkles and combo pop, so an attract screen looks
  like a real game.
- Resting your hands on the keyboard during a demo can no longer spoil it with bad hits.
- The winner is now decided on accuracy rather than points, which is the only fair way to compare when
  Mia is playing far fewer notes than you are.
- The result screen now spells out the handicap — how many notes each of you actually had to play — so a
  win is honest.
- Every 2-player game is now recorded, so the results screen and the profile card can show your running
  head-to-head record and Mia's best on that song.
- A 2-player game now starts with a 3-2-1 countdown so nobody is caught out by the first note.
- Both of your combo counters now count identically; one side used to show a number one behind the other,
  which looked broken when the two are side by side on the same screen.
- The small technical readout no longer prints across the top of your first lane during a 2-player game.

## Mia's profile

- Her in-game display now shows only her hits and her streak — no misses, no bad, no accuracy percentage,
  nothing that tells a small child she is failing.
- She gets her own results screen: a big "AMAZING!" or "BRILLIANT!", one to three stars that scale in as
  she earns them, "you hit N in a row!", and a running total of every star she has ever collected.
- Her song list now shows a picture of each song's cover art next to the title.
- Her difficulty tabs now read EASY, NORMAL and HARD instead of the original cryptic short names.
- Keys that do nothing useful for her are now ignored entirely, and the on-screen prompt lists only the
  four keys that actually work.
- Picking a profile now starts that player completely fresh, instead of quietly inheriting whatever the
  last player had selected, and her profile opens on the easy tab.
- If her settings file is ever damaged, she still gets her gentle setup rather than being dropped into the
  harsh one where you can fail a song.
- The audio calibration settings now say "set by Tom" on her profile instead of letting her change a
  machine-wide setting by accident.
- The 2-player card on the front screen now lists both players' keys and your head-to-head record, and the
  card titles no longer print on top of each other.

## How the game feels

- Notes now vanish exactly at the hit line rather than sliding past it, in the solo game as well as the
  2-player one.
- The hit line, the gap and the recessed key console below it are now built the same way everywhere, so
  both game modes look and read identically.
- The combo number and judgement word now grow and shrink smoothly when you hit a note; they used to jump
  in visible steps and shimmer sideways.
- That pop now peaks at the exact instant you hit the note instead of a moment after it, which makes hits
  feel like they connect.
- The last couple of seconds of a song no longer stall when the backing track runs out — the song ends
  cleanly.
- The music timing correction is now gentler and never steps backwards, so the notes cannot judder against
  the music.
- Your key presses are now judged against the most up-to-date time available rather than a slightly stale one.

## The song library

- The list now keeps your place on the song you were looking at when you change sort order or filter,
  instead of jumping back to the top.
- Difficulty numbers now line up in three tidy columns, with a faint dot where a song simply does not have
  that difficulty.
- There is now a slim scroll indicator so you can see where you are in 718 songs.
- Holding Shift and pressing a letter jumps to the next song starting with that letter.
- Page Up and Page Down now move exactly one screenful, and holding Ctrl with them jumps a tenth of the
  library at a time.
- The number beside each song now shows whatever you sorted the list by, so sorting by tempo shows tempo.
- Flicking between neighbouring songs is now much faster, because recently opened songs are remembered
  rather than being unpacked again every time.
- If you pick a difficulty a song does not have, the detail panel now tells you which one it gave you instead.

## Screens and controls

- Pressing Escape in a song is now a sensible ladder — it pauses first, and backing out of a confirmation
  returns you to the pause screen, so a reflexive Escape can no longer destroy a run you were in the middle of.
- Your results screen now fills its empty space with a summary of the settings that run was played on,
  plus the date.
- Enter now replays the song straight from the results screen.
- The pause overlay is properly centred, and the loading screen now tells you that Escape cancels.
- The 2-player pause screen now reminds you which keys change speed and difficulty.
- The stats screen columns line up, and a leftover developer-only instruction has been removed from it.
- Changing settings in the theme studio while a song is playing no longer writes to disk on every single
  key press, which was a small stutter risk.

## Under the hood

- A song file with a nonsensical zero tempo used to scramble the timing of every note after it; those files
  are now handled safely.
- Charts with impossible timing values are now rejected when they load, instead of being played and
  behaving strangely.
- Saving your settings and song list is now crash-proof — an interruption part way through can no longer
  leave you with a truncated file, which previously would have taken out all three profiles at once.
- Missing artwork is now looked for once rather than being searched for thousands of times a second while
  you play.
- Several pieces of housekeeping that were running on every single frame now run once, which matters at the
  1000-frames-per-second setting.
- Quitting the game now properly releases the sound and the artwork it was holding.
- The automated test suite grew from 92 checks to 99, covering the timing bugs above and the fairness of
  2-player scoring.
- The 2-player self-check now exercises all ten combinations of key layout and difficulty, plus the demo,
  every time the game is validated.
