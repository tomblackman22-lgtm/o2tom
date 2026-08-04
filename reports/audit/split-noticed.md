# Noticed during the Main.cs partial-class split (4 Aug)

Nothing here was touched — the split was a pure move. All of the following are PRE-EXISTING and were
confirmed identical before and after the split by running the same harness against the original file.

## 1. `--autotest-input` emits 1,314 Godot ERROR lines per run (pre-existing, cosmetic)

`InputSelfTest()` calls `_Draw()` directly from `_Ready()` to force a layout pass so the header/zone
rects are populated for hit-testing. Godot rejects every draw call made outside the draw notification:

```
ERROR: Drawing is only allowed inside this node's `_draw()`, functions connected to its `draw`
       signal, or when it receives NOTIFICATION_DRAW.
```

The test still passes (`INPUT SELFTEST OK`, exit 0) because the rects are assigned before the
rejected `DrawRect`/`DrawString` calls — but the 3.5 MB of stderr buries any real failure and makes
the run hard to read. A `QueueRedraw()` + frame wait, or a layout-only pass that computes rects
without drawing, would fix it. Count is identical pre- and post-split (1,314 before, 1,314 after).

## 2. `--autotest` leaks 2 ObjectDB instances at exit (pre-existing)

```
WARNING: 2 ObjectDB instances were leaked at exit
```

Present on the unmodified pre-split binary too. Most likely two Godot-owned resources (fonts /
textures / an AudioStream) created on a path that `Teardown()` does not cover before `GetTree().Quit()`.
Harmless at process exit, but it is the kind of thing that hides a real leak in a longer session.

## 3. No logic bugs spotted

The split was done mechanically (member boundaries computed by a brace/string-aware scanner, member
text copied verbatim, then a verifier proved the multiset of 359 member texts is byte-identical to
the original). Member bodies were not read for correctness, so this is not an audit — absence of
findings here means nothing was noticed in passing, not that the code was reviewed.
