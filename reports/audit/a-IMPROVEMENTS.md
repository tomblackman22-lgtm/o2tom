# What changed overnight

Twelve reviewers went through the whole game, wrote down what they could actually prove was wrong,
and then fixed it. 77 fixes landed. 5 things were looked at and deliberately left alone, with the
reason written down.

Everything still passes: the game builds clean, all 128 automated checks pass, the timing clock is
steady, both self-playing tests get a perfect run, and fresh screenshots of every screen were taken
and checked by eye.

**Nothing you already liked has changed.** The black lanes, the full combo count, the classic note
colours, the key layouts, Mia's numpad, the life gauge on the right — all still exactly as agreed.

---

## Timing and sound

- The calibration setting finally does what it says. Before, moving it shifted the notes; now it
  moves the **music**, which is what you actually want when you're lining up sound to what you see.
- The game can now play many more sounds at once. Busy songs — especially Mia's 3-key versions,
  where seven columns of music get squeezed into three — were quietly dropping notes' sounds.
- Sound now leaves the machine a fraction sooner, which takes a small bite out of the delay between
  your finger and the speaker.
- If the game stutters, the music no longer catches up by firing a burst of skipped sounds all at
  once. It just carries on from where it should be.
- If a lane has run out of notes, pressing that key now makes its sound anyway, instead of feeling
  like a dead button.
- The timing readout used to quietly hide it when the game had to re-sync to the music. It now
  counts those separately, so the steadiness figure you see is honest.
- If a song's sounds fail to load, the game now says so **on screen** — "this song will be silent"
  — instead of only writing it to a console you can't see.

## How it plays

- A tap made while you're holding a long note is now judged at the right moment, rather than
  waiting until you let go of the hold.
- Pressing a key far too late no longer counts as a miss against you.
- The life gauge is wider, and green now means green while amber means amber — you can tell how
  close to dying you are without having to name the colour out of the corner of your eye. There are
  also two faint lines marking the halfway and quarter points.

## The song list

- Album covers use about a sixth of the memory they used to, so scrolling a 700-song list stays
  smooth for far longer.
- Hovering back onto a song you just left now reuses the preview it already had, instead of
  rebuilding the whole thing.
- The little density graph next to each song is remembered for many more songs than before.
- The star and the favourites-only view can no longer disagree about what's a favourite.

## The results and stats screens

- The stats screen used to open everything you'd ever played. It now reads your most recent 200
  runs and says so, so it opens instantly no matter how long you've been playing.
- The per-column accuracy bars are readable now — they sit on a visible track and use your profile
  colour instead of a nearly invisible grey.
- Old replay files are cleaned up automatically, keeping the newest 400.
- Endless mode no longer writes a large replay file for every single lap.

## Two-player and Mia

- The numpad hints shown to player 2 now match the keys she actually needs to press. On some widths
  they were listing them in the wrong order.
- Tom's side uses a green-to-blue colour range, so it can never be mistaken for Mia's pink by
  someone who sees colour differently.
- Mia's text on the shared strip and on her results card is bigger and higher contrast.
- The head-to-head record is now counted properly — a draw counts for nobody, where before it could
  quietly credit someone.
- Nudging the arrow keys over Mia's card on the "who's playing" screen could permanently take away
  her gentle gauge and her unicorn combo. Her settings are now created with her defaults, so that
  can't happen.
- The difficulty numbers in the song list are much easier to read at the low levels — the ones Mia
  actually plays.

## Settings, themes and safety

- Your settings file is backed up before every save. If it ever gets damaged, the game restores the
  backup and tells you it did, rather than silently resetting you to defaults.
- The shared song library is protected the same way. A damaged library file used to leave Mia with
  an empty song list and the two-player mode on a stale calibration; now it's set aside and rebuilt.
- The combo number can no longer be made so faint that it disappears behind a white note — there's
  now a floor under it.
- Theme presets saved by a future version of the game survive being opened by this one.
- Menus and idle screens now redraw at a quarter of the rate they used to, which is a real drop in
  fan noise and power for no visible difference. Anything that's actually moving still moves.

## Under the hood

- A damaged or truncated song file now reports itself as a bad file instead of trying to reserve a
  nonsense amount of memory.
- Ten new automated checks were added, each one locking down a rule that was written in the design
  document but had nothing enforcing it.

## The behind-the-scenes tools

These are the scripts that build charts, read song files and analyse your history. They had **never**
been reviewed and had no tests at all.

- They now have their first tests — nine of them.
- A bug in reading one of the older O2Jam sound formats was fixed. That single fix brought 20
  previously unreadable songs into the "find me something similar" index: 694 songs, now **714**.
- The chart generator that makes charts from your own music got a real overhaul: it no longer
  produces repeated hits on the same key, it spreads notes across all seven columns instead of
  leaving one unused, it stops putting notes before the music starts, and it now works out the
  tempo correctly instead of sometimes halving it. On the test song that halved-tempo bug had been
  making the timing windows twice as forgiving as intended.
- The history analyser now works per person and per key width, so a report for Mia talks about her
  three keys and builds practice drills that land on the lanes she's actually weak on. Before, her
  drills could put most of the work on her strongest hand.
- Progress for a song is no longer split into two separate entries because of an old file format.
- The skin builder was writing out 24 image files per run that nothing has ever read, and four of
  the eight skins were pointing at the wrong combo-number style — the classic skin in particular
  wasn't using the gold lettering it claimed to. Both fixed.
- The tools no longer crash when printing to a terminal that can't handle special characters, and
  they now save their report to disk *before* printing it, so a printing problem can't lose the work.

## Documentation

Five documents were brought back in line with what the game actually does today — the testing guide,
the two design documents, the original brief and the behaviour contract. The testing guide gained
sections that were missing entirely: the "who's playing" screen, two-player mode and the key widths.

---

## Left for next time

Seven small jobs were identified but not done, because each one needed changes in two files that
different reviewers owned and they were working at the same time. None of them affects how the game
plays today. The most user-visible is that the results screen can show a jam count of zero for a run
that ended on a miss, even though the run's record stores the right number.

They're all listed at the end of `a-validation.md` if you want them picked up first next round.
