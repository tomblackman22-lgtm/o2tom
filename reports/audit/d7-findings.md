# D7 — docs accuracy

**Method.** Three finder agents, one per doc cluster (HOW_TO_TEST + README; o2jam-behaviour;
brief-v3 + visual-direction), each told that the highest severity class here is *a doc that would
cause an agent to do the wrong thing* — because that has already happened twice on this project.
All three completed. **No verify phase, deliberately**: a docs claim is verified by reading the
one line of code it cites, which the main lane does anyway before editing, and a false positive
costs a doc edit rather than a bug. Every HIGH was checked against the code by hand before
anything was changed. 39 findings, all applied.

---

## The one that also found a defect in the code

`GameSession.cs` carried a comment stating *"Mia is on the numpad at 3 keys and on the main
keyboard at 4+"*. She is on the numpad at **every** width — `ActiveLayout` routes her through
`DuoRightKeysFor` whatever her key count. The comment sits directly above the key-hint logic, so
an agent reconciling it against `ActiveLayout` would have "fixed" the correct code and left a
six-year-old pressing dead keys. **Fixed in the code, not just the docs.** This is exactly the
failure mode the area exists to catch, and it was found by a docs audit.

## HIGH — things that would have misdirected the next agent

| Doc said | Truth |
|---|---|
| Theme Studio "edits the DASHBOARD theme" from the menu, "two fully independent profiles" | It always edits the in-song theme. Screen scoping was removed *because* it left four rows writing a theme nothing drew — the doc invited its reinstatement |
| Duo history lives in `history_duo.jsonl` | Races live in `races_duo.jsonl`. `history_duo.jsonl` is the dead legacy name whose collision made every race load a second time as a phantom 0-note solo run |
| "Mia's 3 keys are numpad 4 5 6" (implying the letter row at 4+) | Numpad at every width, growing outward to 0 1 2 3 4 5 6 at 7K |
| Results shows "grade emblem, tier card with your theme's judgement art" | No theme art on that screen at all — it is hardcoded, per the same document's own base-UI ruling |
| README: rate mod "pending" | Ships: 0.60–1.50×, solo, never a record |
| README: "looping pending" | Ships: A–B section loop, pinned by `--autotest-input` |
| behaviour doc: "Rate mods vs windows — **Not applicable**, o2Tom has no rate mods" | The row an agent consults for exactly this question told them the question does not arise. Now states the real interaction: song-time windows are identical at every rate, real-time windows scale by 1/rate **by construction**, and the calibration offset is the one term needing an explicit ×rate |
| brief-v3 M5 acceptance: "1.5× rate has no audible pitch shift" | A criterion the shipped design deliberately fails — pitch drops by design. An agent enforcing it would rebuild the feature wrongly |
| visual-direction: "Key beams: keep" | Removed by owner ruling ("remove the background animation when a note is pressed") |
| visual-direction: progress bar "2px along the playfield's bottom edge" | In the right readout block; nothing is drawn below the field |
| visual-direction: combo has a "`COMBO` micro-label above" | Digits only — owner ruling — rendered by the ComboStyles gallery |
| visual-direction: gauge "3px bar against the playfield's LEFT edge" | 28-segment bar on the RIGHT, per owner ruling |

## MEDIUM / LOW — accuracy repairs

Test counts (121 → 139) and the README's stale "build 3" validation line; the duo denylist
sentence that existed for Mia but not for the 2-player profile; Enter on the pre-match screen
opening the **ready gate** rather than starting; the played-marker's real contents (grade + FC +
accuracy + max combo + plays, at the current width); CUSTOM tab being Tom's and duo's but not
Mia's; the preview LRU size; `--shots-styles` having no DUPLICATE guard (so the "if you see it,
re-run" rule does not cover it); the loop window's real position; `skins/` being committed for
generated packs; `format/` holding the spec rather than the parsers; the palette's profile layer
(`ProfileSignal`, `MutedFor`); the studio dock's width; AUTOPLAY being a banner rather than a
header item; the JAM accent following the profile; and three behaviour-doc additions — the
combo bullet split into its **replicated** threshold-2 rule and its **not-replicated** −1 rule
(they were fused under one banner), practice rate and section loop as §8 entries beside key
widths, and duo's hard-coded practice gauge plus its audio-latency compensation.

## Standing risk this area exists to manage

Two of the three finders independently reached for the same phrase: a doc that states a rule
*without* the owner ruling that overrides it is more dangerous than a doc that is merely out of
date. The combo −1 incident is the precedent — the doc said "worth replicating" and two agents
did. Every ruling now appears **at the point of the rule**, not only in a rulings section.
