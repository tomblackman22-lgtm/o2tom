# What's better now — round 4

A plain-English list of what changed. Nothing here needs any technical knowledge to read.

---

## Playing at 3, 4, 5, 6 or 7 keys

- Every song now folds to a narrower keyboard using a proper hand-shaped layout for each width, instead of a rough squeeze that could bunch notes onto the wrong fingers.
- Notes are coloured by which finger plays them at every width, so a 4-key song looks as deliberate as a 7-key one.
- Per-note sounds now play at 3, 4, 5 and 6 keys. Before, folding a song down could silence individual note sounds; any note that gets dropped in the fold now plays as part of the backing track instead of vanishing.
- Your personal bests are kept separately for each key width, so a gentle 3-key run can no longer take the record away from a full 7-key run of the same song.
- The results screen and your stats now label the columns for the width you actually played, rather than always naming seven keys and leaving blank rows.
- Your "weakest finger" insight is hidden when the runs being compared were played at different widths, instead of quietly comparing things that aren't comparable.
- Mia's playfield now shows the keys she is really on, and only ever shows keys that do something.

## Two-player

- The centre panel used to tell you mid-song to press two keys that had been removed. It now shows the two difficulty levels the race is actually being run at — and shows nothing at all rather than inventing a level for a song that doesn't have one.
- Each side's key reminder under its own field is now built from that player's real keys, so one side can never show the other's.
- The centre panel can no longer overflow onto the playing area on a small window; it shrinks, and drops its least important lines first.
- A big combo number can no longer spill across into the other player's half. The number itself is still the full count, as agreed.
- Choosing a much easier level for one player now genuinely makes it easier. On some songs the "good data" route was accidentally producing a harder chart than the fallback route; both now respect the same breathing-room floor.
- The difficulty screen no longer offers a difficulty for songs that don't have one — it says so instead of showing a made-up "level 1".
- Backing out of the difficulty screen now undoes everything you changed on it, including the key counts.
- The results screen names each player's real key width, level and note count, and says plainly when the two difficulties differed.
- The saved race record now stores both players' real levels and widths, and a genuine draw is recorded as a draw instead of being banked as a win.

## Mouse

- The song rows, the difficulty tabs, the search box, the profile cards, the CALIBRATE / SETTINGS / profile buttons, the difficulty boxes, the results buttons and the pause buttons are all clickable.
- Things light up as you move over them and the cursor becomes a hand, so it is obvious what can be clicked.
- The scroll wheel now scrolls whatever you are actually looking at — the song list, the settings, the theme sliders, or the stats table.
- The theme studio sliders can be clicked directly at the position you want.
- Pop-up boxes now behave like real pop-ups: clicking outside closes them, and clicks meant for the box can no longer fall through and start a song by accident.

## Screens and layout

- The top bar can no longer overlap itself at any window size: the search box is boxed in between the tabs and the buttons, the buttons shrink to icons on a narrow window, and if there is genuinely no room the search box steps aside (your typed search still shows, just elsewhere).
- With the theme studio open, the buttons underneath its panel now step aside instead of being sliced through the middle of a word — and there is no longer an invisible half-button that does nothing when clicked.
- The stats table now scrolls, so charts past the eighth are reachable at last.
- The window can no longer open with its title bar off-screen on a small display.

## Mia's experience

- Her settings screen is four plain-English choices. The judgement, gauge, endless and autoplay controls are out of her reach entirely — previously she could reach them.
- She sees exactly the three difficulty tabs her on-screen help promises, not a fourth one of raw numbers.
- Her results screen always shows all three star slots so the goal is visible, tells her how many she earned, and how many more good hits earn the next one. "Play again" is now a real button.
- The machine's audio calibration is Tom's alone — it can't be moved from her profile or the shared two-player profile, and the confirmation message only claims to have changed it for everyone when it really did.
- Changing a key count on one profile no longer risks disturbing another profile's saved settings.

## Speed and smoothness

- A large amount of per-frame work was removed from the menus, the results screen, the pause card, the solo playfield and the two-player playfield — text and colours that were being rebuilt hundreds or thousands of times a second are now worked out once and reused.
- The song list no longer re-reads settings files or re-reads the whole race history while you sit on a screen.
- The song cache is now limited by memory as well as by count, so a long session browsing big songs can't quietly eat the machine.

## Safety net

- The automated test suite grew from 99 checks to 118, and the in-game self-tests now cover far more: every key width driven through the real profile picker, all 25 two-player width combinations checked for key clashes, the settings and theme screens opened and closed, the calibration lock, and the mouse.
- The two-player self-test now prepares its charts exactly the way a real match does, across 75 combinations of widths and levels, checking no note ever lands in a lane its player has no key for.
- The two problems found during final checking were each given their own permanent test, so they cannot come back unnoticed.

---

## Still waiting on you

- Watch a full song and say whether it feels right.
- Paste the ElevenLabs key if you want spoken feedback.
- Increase the Windows page file (currently 4 GB) when convenient.
