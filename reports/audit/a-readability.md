# Readability & accessibility audit — o2Tom

Reviewer: `readability`. Date: 2026-08-04.
Method: every PNG in `reports/shots/` read as an image, then every colour traced back to the
token that produced it and the WCAG contrast ratio computed against the actual background
(`void` #0A0C0F for chrome, `Colors.Black` for anything drawn over a lane).

## Viewing model used

`project.godot` is `stretch/mode=canvas_items`, `aspect=expand`, base 1280×1120. With `expand`
the scale factor is `min(w/1280, h/1120)`, so **the logical viewport is never smaller than
1280×1120 on either axis** — a narrow window cannot squash the layout. On Tom's 5120×1440 the
scale is `min(4.0, 1.286) = 1.286`, giving a logical viewport of **3982×1120** and a device
scale of 1.286×.

That scale is what makes the small-type findings real rather than theoretical:

| logical px | device px @1.286× | x-height @109 PPI | visual angle @60 cm |
|---|---|---|---|
| 10 (`Micro`) | 12.9 | 1.56 mm | **8.9 arcmin** |
| 13 (`Data`) | 16.7 | 2.03 mm | 11.6 arcmin |
| 15 (`MicroKid`) | 19.3 | 2.34 mm | 13.4 arcmin |

Comfortable sustained reading wants ~20–25 arcmin of x-height; ~5 arcmin is the bare acuity
threshold. **10px logical on this monitor is legible only under direct fixation** — it is gone
in peripheral vision, which is the only vision available mid-song.

## Measured contrast of the shipped tokens

| pair | ratio | verdict |
|---|---|---|
| `text` #DDE3EA on `void` | 15.0:1 | fine |
| `muted` #5A6472 on `void` | **3.26:1** | fails AA (4.5:1) at every size below 18.66px bold |
| `muted` @ α0.7 on `void` | **2.17:1** | fails even the 3:1 graphic floor |
| `mutedKid` #9AA6B6 on `void` | 7.4:1 | fine — the uplift works where it is applied |
| `signal` #FFB020 on `void` | 10.7:1 | fine |
| `text` @ α0.40 on black (combo default) | **3.07:1** | large-text floor, exactly |
| `muted` @ α0.55 on `void` (results bars) | **1.77:1** | invisible |

---

## Findings

### 1. `HudScale` above ~1.35 prints the right readout over the life gauge
`client/src/Game/GameSession.cs:516-517`

```csharp
float leftX  = Math.Max(8, _fieldLeft - Gutter - stripW);
float rightX = Math.Min(_fieldLeft + fieldW + GaugeW + 8 + Gutter, _w - blockW - 8);
```

The field is centred on the window (`_fieldLeft = (_w - fieldW) / 2f`, line 326) but the
composition is **not symmetric** — the life gauge and its rail eat 22px on the right only, and
`RightBlockW` (240) is twice `LeftStripW` (120). The `Math.Min` therefore resolves to the
window-edge term long before the left `Math.Max` bites.

Worked example at the guaranteed-minimum logical width, 7 keys at the maximum lane width:

- `_w` 1280, `fieldW` 560, `_fieldLeft` 360, field+gauge+rail ends at **942**
- `hs` 1.6 → `blockW` 384 → `rightX = min(966, 888) = 888` → **54px of overlap**
- `hs` 1.4 → `blockW` 336 → `rightX = min(966, 936) = 936` → 6px of overlap
- `hs` 1.3 → clear by 18px

So the collision starts at roughly `HudScale` 1.35 and the slider goes to 1.6. The `SCORE`
micro-label, the `JAM` label and the whole density waveform are drawn *from* `rightX` at width
`blockW`, so they land on the right rail, the life gauge and Mia's unicorn. Tom's own note in
the source ("Tom: the in-song stats were far too small") says he pushes this slider up, so this
is a setting he is actively steering into.

Fix — keep the field window-centred, floor the block at the gauge, and give it the room that
actually exists instead of a fixed width:

```csharp
float leftEdge  = _fieldLeft - Gutter;
float rightEdge = _fieldLeft + fieldW + GaugeW + 8 + Gutter;
stripW = Math.Min(LeftStripW  * hs, Math.Max(96f,  leftEdge - 8));
blockW = Math.Min(RightBlockW * hs, Math.Max(160f, _w - 8 - rightEdge));
float leftX  = leftEdge - stripW;
float rightX = rightEdge;
```

### 2. Duo: Mia's key legend and accuracy render at Tom's 10px / 3.26:1
`client/src/Game/DuoSession.cs:536-537, 552-553`

```csharp
c.DrawString(data, new Vector2(x0, y), s.KeyHint,
    HorizontalAlignment.Center, (int)FieldW, UiTokens.Micro, UiTokens.Muted);
...
c.DrawString(data, new Vector2(x0, y), s.AccText,
    HorizontalAlignment.Center, (int)FieldW, UiTokens.Data, UiTokens.Muted);
```

Duo runs on the shared `"duo"` profile, so `Settings.IsMia` is **false** (`Settings.cs:152`) and
`MicroFor`/`MutedFor` both collapse to Tom's values. `NUMPAD 4 5 6` — the string that tells a
six-year-old which three keys are hers — therefore renders at 10px in `muted`, i.e. 8.9 arcmin
at 3.26:1, in the one mode where she is guaranteed to be playing.

The correct pattern already exists 350 lines earlier in the same feature, with a comment that
names this exact trap — `Main.Duo.cs:176-179`:

```csharp
// player 2's box is Mia's: everything inside it reads at her sizes, whatever profile
// is signed in (Settings.IsMia is false on the shared "duo" profile)
int micro = pink ? UiTokens.MicroKid : UiTokens.Micro;
Color muted = pink ? UiTokens.MutedKid : UiTokens.Muted;
```

`Side` already carries `s.Pink`. Fix is the same two ternaries:

```csharp
int   sMicro = s.Pink ? UiTokens.MicroKid : UiTokens.Micro;
int   sData  = s.Pink ? 16 : UiTokens.Data;
Color sMuted = s.Pink ? UiTokens.MutedKid : UiTokens.Muted;
```

Only the pink half changes; Tom's side stays byte-identical.

### 3. Solo Mia HUD: `HITS` and `STREAK` bypass the kid uplift entirely
`client/src/Game/GameSession.cs:537-538, 549-550`

Inside the `if (Settings.IsMia)` branch — where `MicroFor` would return 15 and `MutedFor` would
return `MutedKid` — the code uses the raw tokens:

```csharp
c.DrawString(data, new Vector2(leftX, 64), "HITS",
    HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);          // szMicro = Micro * hs
...
c.DrawString(data, new Vector2(leftX, MathF.Round(64 + 116 * hs)), "STREAK",
    HorizontalAlignment.Left, -1, szMicro, UiTokens.Muted);
```

`GameSession.cs` references `MutedFor`/`MicroFor` exactly **once** in the whole file (line 463,
the key hint under the console); the other ~19 micro/muted draws are raw. The two words that
label Mia's entire solo HUD are the two most affected. Fix: `szMicro = (int)(UiTokens.MicroFor * hs)`
and swap the four `UiTokens.Muted` literals in that branch for `UiTokens.MutedFor`. Tom's
`else` branch is untouched by both changes because `MicroFor`/`MutedFor` are identities for him.

### 4. Duo spine: the shortcut and level rows sit at 2.17:1 and can shrink to 8px
`client/src/Game/DuoSession.cs:594, 682-688`

```csharp
int micro = Math.Max(8, (int)(UiTokens.Micro * fit));
...
c.DrawString(data, ..., "−/=   ·   numpad −/+", ..., micro, UiTokens.Muted with { A = 0.7f });
...
c.DrawString(data, ..., _levelText, ..., micro, UiTokens.Muted with { A = 0.7f });
```

Two compounding reductions: `micro` is already `Micro * fit` with an 8px floor, and the colour
is `muted` at α0.7 — which blends to **2.17:1**, below even the 3:1 non-text floor. In
`duo_play.png` the `−/= · numpad −/+` and `LEVEL 20 · 3` rows are visibly the faintest thing on
the screen. These are the two rows that teach both players how to change their scroll speed,
i.e. the rows a new player most needs.

Fix: drop the α0.7 (the `fit` shrink is already the "this is secondary" signal) and raise the
floor to match the spine's other text:

```csharp
int micro = Math.Max(11, (int)(UiTokens.Micro * fit));
// ...and use plain UiTokens.Muted for both α0.7 rows
```

That takes them to 3.26:1 at 11px — still recessive, but above the graphic floor and readable.

### 5. Life gauge: "healthy" and "warning" are the same luminance and converge under deuteranopia
`client/src/Game/GameSession.cs:42, 284-286, 365-368`

```csharp
private const float GaugeW = 14f;
private static readonly Color GaugeGood     = new("57E389");
private static readonly Color GaugeWarn     = new("F5C211");
private static readonly Color GaugeCritical = new("ED333B");
```

Relative luminance: **Good 0.587, Warn 0.581, Critical 0.207**. Good and Warn are 1.01:1 against
each other — the healthy→warning transition carries essentially **zero luminance signal**, so it
exists purely as a hue change. Under deuteranopia #57E389 and #F5C211 both simulate to a similar
yellow, which is the classic green/amber failure. The only redundant cue is fill height on a
28-segment bar **14px wide** — 18 device px, ~0.17° at 60cm, sitting at the extreme right of the
field where it is pure periphery while you watch the hit line.

Net: the moment you cross from safe to nearly-dead is currently unreadable for a red-green
colour-blind player and hard for anyone not looking straight at it.

Fix — encode the thresholds by **geometry** (which is colour-blind-proof) and split the
luminance so the ladder reads as dark→bright→alarm:

```csharp
private const float GaugeW = 20f;                       // 14 → 20
private static readonly Color GaugeGood     = new("2FA85E");  // L 0.26 — recessive when safe
private static readonly Color GaugeWarn     = new("F5C211");  // L 0.58 — unchanged, now 2.2× Good
private static readonly Color GaugeCritical = new("ED333B");  // L 0.21, and the only red
```

and draw two 1px `rule` ticks straight across the gauge at the 50% and 25% marks, so "how close
am I to the line" is a position judgement, not a hue judgement:

```csharp
foreach (float f in stackalloc[] { 0.50f, 0.25f })
    c.DrawRect(new Rect2(gx, gh - gh * f, GaugeW, 1), UiTokens.Rule);
```

This does not touch the LOCKED rule that the gauge lives right of the field.

### 6. Menu difficulty numbers bottom out at 2.67:1 — the whole of Mia's range
`client/src/Game/UiTokens.cs:158-163`

```csharp
float t = (float)Math.Clamp((level - 5) / 40.0, 0, 1);   // 5..45 → dim..bright
float lum = 0.45f + 0.55f * t;
return new Color(Signal.R * lum, Signal.G * lum, Signal.B * lum, 1f);
```

Measured against `void`, at 13px (`Data`):

| level | lum | contrast | AA 4.5:1 |
|---|---|---|---|
| 5 | 0.45 | **2.67:1** | fail |
| 15 | 0.588 | **3.97:1** | fail |
| 25 | 0.725 | 5.7:1 | pass |
| 45 | 1.0 | 10.7:1 | pass |

`menu.png` shows this directly — the EX column (`5`, `4`, `6`, `1`, `3`…) is a dim brown that
you have to lean in to read, and it is exactly the column a 6-year-old picks from. Levels below
~20 are more than half the 718-song library.

Fix — raise the floor and keep the same dim→bright ordering:

```csharp
float lum = 0.72f + 0.28f * t;      // 5.65:1 at level 5, 10.7:1 at level 45
```

### 7. Results `PER COLUMN` bars are 1.77:1 and have no track to read against
`client/src/Game/Main.Results.cs:292-294`

```csharp
float barW = rightW - 40 - 56;
DrawRect(new Rect2(rightX + 40, ry - 7, barW * (float)colAcc, 6),
    Fade(UiTokens.Muted with { A = 0.55f }, a3));
```

`muted` at α0.55 over `void` measures **1.77:1** on a 6px-tall bar, and there is no track drawn
behind it — so a 60% bar and a 100% bar cannot be compared against anything, only against each
other by eye across a 20px row pitch. In `results.png` the seven bars read as one undifferentiated
grey smear. This is the only readout in the game that says *which finger is failing*.

Fix — add the track and put the fill in the profile accent (10.7:1 amber / bright pink):

```csharp
DrawRect(new Rect2(rightX + 40, ry - 7, barW, 6), Fade(UiTokens.Rule, a3));
DrawRect(new Rect2(rightX + 40, ry - 7, barW * (float)colAcc, 6),
    Fade(UiTokens.ProfileSignal, a3));
```

### 8. Default combo opacity 0.40 inverts against the white notes passing behind it
`client/src/Game/Settings.cs:40`

```csharp
[JsonPropertyName("comboOpacity")] public double ComboOpacity { get; set; } = 0.40;
```

Against a pitch-black lane the combo measures **3.07:1** — it clears the large-text floor by
0.07. But the combo is drawn at 15–30% height (`GameSession.cs:702`) *inside the notechart*, and
`SkinAssets.ClassColors[0]` is `(0.92, 0.92, 0.95)` — near-white — on **four of the seven lanes**
(cols 0, 2, 4, 6). Whenever a white note crosses a digit, a 40%-alpha #DDE3EA glyph over a
near-white rectangle is roughly **1.02:1**: the digit does not dim, it *disappears*, then
reappears. `game_default.png` catches this — the `5` of `52` has a white note landing immediately
to its left.

Mia's profile already ships 0.9 (`Settings.cs:304`), so only Tom is affected, and it is the
number the whole scoring loop is about.

Fix — raise the default and lift the slider's floor so the failure mode is unreachable:

```csharp
public double ComboOpacity { get; set; } = 0.72;    // 3.07:1 → 6.0:1 on black, still see-through
```
plus `Main.Options.cs:355` `(p.ComboOpacity - 0.10) / 0.90` → `(p.ComboOpacity - 0.35) / 0.65`
and the matching clamp in `StudioAdjust`. Tom keeps a translucent combo; it just can no longer
be set to a value that vanishes.

### 9. Theme Studio: "Judgement position" collides with the slider track
`client/src/Game/Main.Options.cs:348, 363`

```csharp
DrawString(data, new Vector2(cx, baseY), StudioRows[i], ..., UiTokens.Data, ...);
...
// track starts past the longest label ...
var track = new Rect2(cx + 140, ry + 4, cw - 140 - 56, rowH - 8);
```

The 140px allowance is a guess, not a measurement. `Judgement position` is 18 characters; IBM
Plex Mono advances 0.6em, so at `Data` (13px) it is `18 × 7.8 = 140.4px` — it overruns by 0.4px
and touches the track. `studio.png` confirms it: that one row's label runs into the slider while
every other row has clear air.

Fix — measure once instead of guessing:

```csharp
float labelW = 0;
foreach (string r in StudioRows)
    labelW = Math.Max(labelW, UiTokens.Data_.GetStringSize(r, HorizontalAlignment.Left, -1, UiTokens.Data).X);
float trackX = cx + labelW + 12;
var track = new Rect2(trackX, ry + 4, cx + cw - 56 - trackX, rowH - 8);
```

This also survives any future row label and any font-metric change.

### 10. Player 1's hue band reaches violet, which converges with Mia's pink for a colour-blind viewer
`client/src/Game/DuoSession.cs:353-356`

```csharp
// player 1 cycles a COOL band (green → blue → violet) that can never reach magenta, so
// the pink half of the screen is always unmistakably Mia's. Solo keeps the full circle.
float h = 0.30f + 0.45f * (Time.GetTicksMsec() % 8000 / 8000f);
return Color.FromHsv(h, 0.62f, 1f);
```

`h` runs 0.30→0.75, i.e. 108°→**270°**. Magenta is 300°, so the band stops 30° short — the
comment is literally true but the margin is thin, and the guarantee it claims does not hold
under colour vision deficiency. Violet #9F61FF and Mia's #FF9ED9 both lose their long-wavelength
component under deuteranopia/protanopia and simulate to neighbouring pale blues. For ~8% of men
(Tom is the likely player here), for roughly the last 1.8 seconds of every 8-second cycle, the
two players' rails, hit lines, name plates and both ends of the tug-of-war bar are the same
family — and this is the mode whose entire job is "which half is mine".

Fix — stop the band at pure blue, which is 80° clear of pink in *every* simulation:

```csharp
float h = 0.30f + 0.32f * (Time.GetTicksMsec() % 8000 / 8000f);   // 108° → 223°, green → blue
```

Still a hue cycle (LOCKED preserved), still cool, never adjacent to pink.

### 11. Mia's one sentence on the duo results screen is the smallest text on her card
`client/src/Game/Main.Duo.cs:409-410`

```csharp
DrawString(data, new Vector2(cx, y0 + 190), $"you hit {sc.MaxCombo} in a row!",
    HorizontalAlignment.Center, (int)cardW, UiTokens.Micro, UiTokens.MutedKid);
```

The colour uplift was applied (`MutedKid`) but the size was not (`Micro`, not `MicroKid`) — the
same half-fix, on the same screen, as finding #2. `duo_results.png` shows it: `AMAZING!` is 22px,
the stars are 34px, and the actual sentence — the only prose written for an early reader in the
whole game — is 10px. Fix: `UiTokens.Micro` → `UiTokens.MicroKid`.

### 12. `AUTOPLAY` is 10px and shares a baseline with the fps/drift debug row
`client/src/Game/GameSession.cs:520-525`

```csharp
// ---- header: one muted line at the very top (y=20 — shared baseline with the
// fps/drift debug row so the fragments read as one line) ----
if (Autoplay)
    c.DrawString(data, new Vector2(leftX, 20), "AUTOPLAY",
        HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Signal);
```

`AUTOPLAY` means *this run is not real and the score will not be recorded* — the results screen
says so in words (`autoplay — not recorded in your stats`). In-song it is 10px, tucked onto the
same 20px baseline as `fps 1000 drift -0.5ms σ 3.97ms`, so in `game_default.png` it reads as the
fourth field of a debug string. `signal` gives it 10.7:1 of contrast, but at 8.9 arcmin in the
extreme corner, contrast is not the binding constraint — size and placement are.

`DuoSession.DrawSpine` already gets this right (line 625-627): `AUTOPLAY` there is `bodyPx`,
centred in the spine, in `signal`.

Fix — match duo's treatment. Draw it at `UiTokens.Body` centred over the field, clear of the
debug row:

```csharp
if (Autoplay)
    c.DrawString(data, new Vector2(_fieldLeft, 40), "AUTOPLAY",
        HorizontalAlignment.Center, (int)fieldW, UiTokens.Body, UiTokens.Signal);
```

Top of the field is dead space (notes are 800px below) and it disappears the instant autoplay is
off, so it costs a real run nothing.

---

## Checked and found clean

- **Judgement tier colours are never the sole carrier.** `Judge[]` is red/green-adjacent
  (`good` #A8D98C, `bad` #E0925A, `miss` #E05A6B all converge under deuteranopia), but every
  place it appears is redundantly coded: the HUD tally rows and the results rows carry the
  literal words `COOL/GOOD/BAD/MISS`, the in-play judgement is itself that word at 40px, the
  share bars are position-stacked under their own labelled rows, and the timing tick encodes
  early/late by x-position. No change needed.
- **Duo spine title truncation** (`DuoSession.cs:611-619`) correctly measures against the column
  and appends `…`; the 714-song library's long Korean titles cannot overflow.
- **Results per-column labels** correctly use `KeyLayout.LabelsFor(runKeys)` so a 4-key run is
  not labelled with keys that were never pressed.
- **Duo field fitting** (`DuoSession.cs:394-402`) shrinks lanes and spine type together and
  floors the spine at 150px because its rows are text — this is the pattern finding #1 asks the
  solo HUD to adopt.
- **CJK fallback fonts** (`UiTokens.cs:124-136`) are loaded, so library titles render as glyphs
  rather than `?`.
- **Scroll rate** scales with `_judgeY / ReferenceJudgeY` — constant lead time at any window
  height, as LOCKED requires.

## Nothing here violates LOCKED

No change touches judgement semantics, the full-combo readout, the pitch-black uniform lanes,
lane backlighting, the classic per-width note palette, hold-note continuity, the life gauge's
position right of the field, any key layout, the scroll-rate/field-height relationship, the hit
structure (4px line / 6px gap / recessed console / notes vanish at the line), or the kid-proofing
denylist. Finding #10 narrows the hue-cycling accent's range; it does not remove the cycle.
Findings #2, #3 and #11 apply existing kid tokens that the codebase already defines and already
uses correctly elsewhere.
