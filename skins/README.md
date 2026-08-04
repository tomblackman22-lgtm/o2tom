# Skins

Drop each skin into its own folder here: `skins/<name>/skin.json` + PNG files.
Cycle skins with **N** on the game menu. Nothing in this directory is committed (brief §9).

## Manifest — `skin.json`

Every field is optional; anything missing falls back to the built-in generated art, so a
notes-only skin works fine.

```json
{
  "name": "My Skin",
  "notes":  { "white": "note_white.png", "blue": "note_blue.png", "yellow": "note_yellow.png" },
  "lnBody": { "white": "body_white.png", "blue": "body_blue.png", "yellow": "body_yellow.png" },
  "keyBeam": "beam.png",
  "hitBurst": "burst.png",
  "judgement": { "cool": "cool.png", "good": "good.png", "bad": "bad.png", "miss": "miss.png" }
}
```

- Lane colour classes follow O2Jam: columns 1/3/5/7 white, 2/6 blue, 4 yellow.
- Note images are stretched to lane width (default lane is 68 px wide, notes drawn 14 px tall).
- `lnBody` is tiled/stretched vertically between LN head and tail.
- `keyBeam` is drawn above the judgement line, fading upward, tinted by lane colour.
- `judgement` images replace the COOL/GOOD/BAD/MISS text flash, drawn at native size, centred.

## Classic O2Jam skins

Classic packs ship as image archives in various layouts rather than this manifest, so they need
a one-time repack: extract the pack, rename/crop the pieces to the slots above, and write the
manifest. Put a pack in this folder and ask Claude to repack it — that conversion is scriptable.
