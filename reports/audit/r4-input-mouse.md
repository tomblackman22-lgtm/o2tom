# r4 — input completeness audit (mouse + key legends)

Reviewer: `input-mouse`. Date: 2026-08-04.
Scope read: `client/src/Game/Main.cs` (4571 lines), `UiKit.cs`, `Settings.cs`, `DuoSession.cs`,
`reports/shots/menu.png`, `reports/shots/profile.png`, `client/project.godot`.

Nothing proposed here touches judgement semantics, the hardcoded base UI, classic note colours,
the combo ruling, the key-width layouts, duo routing, or the height-scaled scroll rate.

---

## 0. Map of what exists today

**The only mouse handler in the codebase** is `Main._UnhandledInput` lines 2018–2062:

| input | condition | effect |
|---|---|---|
| wheel up/down | `_state == State.Menu && !_studioOpen && !_duoLevelOpen && _filtered.Count > 0` | `MoveSelection(∓1)` |
| left click | `_state == State.Menu && !_studioOpen && !_duoLevelOpen` | settings btn / profile chip / calibrate btn / search box / difficulty tab / song row |

Everything else falls through to `if (@event is not InputEventKey key || key.Echo) return;`.

`grep -n "MouseMotion\|GetLocalMousePosition\|CursorShape"` over `client/src` → **no matches**.
There is no hover state, no cursor shape change, and no motion handler of any kind.

### Screens with no mouse path at all

| screen | drawn affordances a player would click | code |
|---|---|---|
| Profile picker | 3 Netflix-style cards, 220×250 px, with avatars and a selection rule | `DrawProfile` 300, `ProfileInput` 129 |
| Duo level screen | 2 boxes, 260×258 px, big level + key numbers | `DrawDuoLevels` 622, `DuoLevelInput` 574 |
| Theme Studio | 11 rows, **6 of them drawn as sliders** (`UiKit.Slider`, 3006) | `DrawStudio` 2961, `StudioInput` 2862 |
| Settings | 11 rows with a `Raise` fill + signal rule on the selected one | `DrawOptions` 4151, `OptionsInput` 4102 |
| Results (solo / kid / duo) | footer legends "play again" / "pick a song" | `ResultsInput` 3607 |
| Stats | a chart table truncated at `Take(8)` with no way to reach row 9 | `DrawStats` 4217 |
| Pause overlay | key legend only, no drawn buttons | `DrawPauseOverlay` 4421 |
| Wizard / Loading | "Esc cancel" text only | 3560 / 4373 |

The three that matter most are the profile picker (it is literally a "who's watching" tile grid —
the one screen a six-year-old meets before she knows any keys), the duo level screen (a pre-match
config screen a guest sits down to), and results (the moment both hands leave the home row).

---

## Findings

### F1 — Six screens are keyboard-only; the ones that look most clickable are the ones you cannot click
`Main.cs:2026` gates every click on `_state == State.Menu`. The profile cards, the duo level boxes
and the studio sliders are drawn as interactive objects and are inert.

**Fix.** The menu already uses the right pattern — record the rect while drawing so the hit test
cannot drift (comment at `Main.cs:204`). Generalise it instead of repeating it seven times:

```csharp
// Main.cs, near _profileChipRect
private readonly List<(Rect2 rect, Action act)> _zones = new();
private void Zone(Rect2 r, Action a) => _zones.Add((r, a));
// every Draw* clears _zones at its top and calls Zone(...) as it draws
private bool ClickZones(Vector2 p)
{
    for (int i = _zones.Count - 1; i >= 0; i--)   // reverse = topmost drawn wins (see F3)
        if (_zones[i].rect.HasPoint(p)) { _zones[i].act(); return true; }
    return false;
}
```

Then, per screen (all one-liners at the existing draw sites):

* `DrawProfile` 325: `Zone(new Rect2(cx, y0, cardW, cardH), () => { if (_profileSel == i) { SelectProfile(Profiles[i].id); _profileChosen = true; } else _profileSel = i; });` — same select-then-confirm rule the song list already uses (`Main.cs:2052`).
* `DrawDuoLevels` 646: a zone per box that sets `_duoLevelSide = i`; zones on the level number and the keys number that set `_duoLevelField`; small ◄ ► zones either side of each number driving the same code path as `DuoLevelInput`'s `Key.Left/Right`; a zone on the "this song is written at level N" footer area → Enter.
* `DrawStudio` 2989: a zone per row rect `new Rect2(x, ry, w, rowH)` setting `_studioRow`; on the six slider rows, a click inside the slider rect maps x→frac and writes the same clamped value `StudioAdjust` writes (drag = handle `InputEventMouseMotion` while `_studioDragRow >= 0`).
* `DrawOptions` 4168: a zone per row setting `_optionsRow`, plus ◄ ► zones calling `OptionAdjust(±1)`.
* Results: zones under the two legend entries calling exactly what `ResultsInput` does for `Enter`/`Esc`.
* Pause overlay: zones under the `CentredKeyRow` entries at 4460–4464.

`_zones.Clear()` at the top of each `Draw*` keeps stale rects impossible, and the reverse-order scan
makes the modal/overlay drawn last win automatically.

---

### F2 — There is no hover feedback anywhere in the game
No `InputEventMouseMotion` handler exists (`grep` above). Nothing lights up under the cursor, and
the cursor stays an arrow over CALIBRATE, SETTINGS, the profile chip, the search field and 20+
song rows. A player who has just learned the header is clickable has no way to learn anything
else is, and cannot tell a hit target's edges.

**Fix.** Cheap, and entirely inside the existing flat token language (no borders/gradients — §6):

```csharp
private Vector2 _mouse = new(-1, -1);
// in _UnhandledInput, before the button branch:
if (@event is InputEventMouseMotion mm) { _mouse = mm.Position; QueueRedraw(); return; }
```

Then in the draw code, where the selected row already draws `UiTokens.Raise`, draw
`UiTokens.Raise with { A = 0.5f }` for the hovered-but-not-selected row/button, and set
`Input.SetDefaultCursorShape(hit ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow)`
once per frame from whether `_mouse` lands in any `_zones` entry. That is one extra fill per
frame and no new visual vocabulary.

---

### F3 — At small window sizes the header hit targets sit under the wrong pixels
`_Ready` clamps the window only to a **720 px minimum** (`Main.cs:864`), and the window is freely
resizable (`project.godot` sets no min size). The header is anchored from both edges at once:
CALIBRATE/SETTINGS/chip grow leftwards from `_w - 48` (`Main.cs:2471-2473`) while the tabs start at
`margin + 176` and the search box ends at `listRight = 48 + 0.60·(_w − 144)` (`Main.cs:2493-2496`).
At 720 logical px the search box spans ≈154–394 and the CALIBRATE rect spans ≈234–384 — they
overlap, and so do CALIBRATE and the EX/NX/HX/CUSTOM tabs.

Two things then go wrong at once:

1. **Draw order and hit order disagree.** Draw order is chip → settings → calibrate → tabs →
   search (2471→2496). Hit order is settings → profile → calibrate → search → tabs (2030–2044).
   So in any overlap the *visually underneath* control wins the click: the pixels say "search"
   or "NX", the click runs `StartWizard()` — which stops the preview music and drops the player
   into the calibration screen.
2. Nothing prevents the overlap in the first place.

**Fix (both halves).**
* Scan hit zones in **reverse draw order** (the `for (int i = _zones.Count - 1; …)` in F1) so the
  topmost drawn control always wins — this is the invariant that makes the record-while-drawing
  pattern actually correct.
* Make the header non-overlapping by construction: after `DrawCalibrateButton` records
  `_calibrateBtnRect`, clamp the field —
  `float searchW = Mathf.Clamp(_calibrateBtnRect.Position.X - 12 - searchXFloor, 96, 240); float searchX = Math.Min(listRight - searchW, _calibrateBtnRect.Position.X - 12 - searchW);`
  and below a threshold (say `_w < 1000`) draw the two buttons label-less (gear/metronome + key
  only), which is a ~110 px saving and keeps them clickable.

Add a `--shots=720x480` pass to the photo tour so this class of collision is visible in
`reports/shots_720/` rather than only in arithmetic.

---

### F4 — The wheel scrolls one list out of four
`Main.cs:2018` handles the wheel only for the song list. Settings (11 rows), the Theme Studio
(11 rows) and Stats all ignore it. Stats is the worst case: `DrawStats` renders
`s.Insights.Take(7)` and `s.Charts.Take(8)` (`Main.cs:4246, 4259`), so charts 9+ are unreachable
by **any** input — there is no key for it either.

**Fix.** Lift the wheel branch above the state switch and route it:

```csharp
if (@event is InputEventMouseButton { Pressed: true } w
    && w.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
{
    int d = w.ButtonIndex == MouseButton.WheelUp ? -1 : +1;
    if (_studioOpen)          { _studioRow  = (_studioRow  + d + StudioRows.Length) % StudioRows.Length; return; }
    if (_state == State.Options) { _optionsRow = (_optionsRow + d + OptionRows.Length) % OptionRows.Length; return; }
    if (_state == State.Stats)   { _statsScroll = Math.Clamp(_statsScroll + d, 0, Math.Max(0, (_stats?.Charts.Count ?? 0) - 8)); return; }
    if (_state == State.Menu && !_duoLevelOpen && _filtered.Count > 0) { MoveSelection(d); return; }
}
```

with `_stats.Charts.Skip(_statsScroll).Take(8)` at 4259 and `↑↓ scroll` added to the Stats
legend at 4330 (which currently offers only `Esc back` / `T close`).

---

### F5 — The wizard tells every player to press keys their layout does not have
`Main.cs:3565` hardcodes the instruction:

```csharp
"tap any note key (S D F SPACE J K L) exactly on every click"
```

but `WizardInput` accepts only `ActiveLayout` (`Main.cs:3548`), which is 3–7 keys wide. On a 5-key
profile F and L are dead; on a 3-key profile only J K L work; and on **Mia's** 3-key profile
`ActiveLayout` resolves to `DuoRightKeysNumpad` (`Main.cs:38-39`), so the screen names seven keys
of which **none** work — every one of her taps is silently discarded and the wizard never reaches
its 12-tap threshold. This is the direct fallout of the 3–7 key-width work.

**Fix.** One line, using the helper that already exists (`KeyList`, `Main.cs:68`):

```csharp
DrawString(data, new Vector2(margin, 88),
    $"tap any note key ({KeyList(ActiveLayout)}) exactly on every click", …);
```

---

### F6 — The profile card advertises F1, and F1 is dead on that screen
`DrawProfile` prints `$"{KeysForProfile(id)} keys · F1 to change"` (`Main.cs:337-338`), but
`ProfileInput` (129–162) handles only ←/→/Tab/↑↓/Enter/Esc. F1 does nothing in `State.Profile`.
The footer legend on the same screen now correctly says `↑↓ keys` (354–355), so the card text is
the stale half of a pair that contradict each other in the same 250 px box.

**Fix.** `$"{KeysForProfile(id)} keys · ↑↓ to change"` on both non-duo cards. (Adding an `F1`
case would also work but sends the player to a Settings screen to change something the card
already changes in place.)

---

### F7 — CALIBRATE (button and F8) bypasses the Tom-only guard that Settings enforces
Settings treats the offset wizard as machine-wide and Tom-only: `OptionValue` shows **"set by
Tom"** for rows 6 and 10 on other profiles (`Main.cs:4085`), `OptionAdjust` refuses ←→ (4123), and
`OptionsInput` refuses Enter (4113). But the header CALIBRATE button (`Main.cs:2038`) and the menu
`Key.F8` (2213) call `StartWizard()` with **no profile check**, and they are drawn on every
profile's menu. On save the wizard flashes `"OFFSET … APPLIED — ALL PLAYERS"` (3543) while
`Settings.Save` silently drops the shared write for non-Tom (`Settings.cs:321-322`) — so the
message is false, and the value still mutates the live session and that profile's own file until
the next `Load` pulls the shared value back over it.

**Fix.** Guard the two entry points the same way the Settings screen already does:

```csharp
if (_calibrateBtnRect.HasPoint(p))
{
    if (Settings.ActiveProfile != "tom") { Flash("CALIBRATION IS SET BY TOM"); return; }
    _wizardReturn = State.Menu; StartWizard(); return;
}
// same two lines in MenuInput's `case Key.F8:`
```

and draw the button at `A = 0.4` with the value "set by Tom" on non-Tom profiles so the pixels
match the behaviour. (Keeping calibration machine-wide is untouched — this only stops the two
paths that pretend to write it.)

---

### F8 — Clicks and the wheel pass straight through the custom-level modal
The click guard is `_state == State.Menu && !_studioOpen && !_duoLevelOpen` (`Main.cs:2027`) —
`_customMode` is missing. With the "custom level 1–60" box open (`Main.cs:2747`), a click on the
song list underneath runs `Activate(slot)` and **starts a song with the modal still armed**, and a
click on SETTINGS / CALIBRATE / the profile chip changes state while `_customMode` stays `true`,
so the box is waiting again when the player comes back. The wheel likewise moves the selection
behind the modal, which changes which song the typed level will be generated for.

**Fix.** Add `_customMode` to both guards, and make an outside click dismiss it (the standard
modal behaviour, and cheaper than teaching the player that only Esc works):

```csharp
if (_customMode)
{
    if (!_customBoxRect.HasPoint(p)) _customMode = false;   // record the rect at Main.cs:2751
    return;
}
```

---

### F9 — The menu footer legend omits every list-navigation key it has
`MenuInput` handles ↑↓ (2226-2227), PageUp/PageDown (2229-2232), **Ctrl**+PageUp/PageDown for the
10%-of-library coarse jump (`CoarseStep`, 2304), Home/End (2233-2234), Ctrl+F (2186), F8 (2213),
and −/= to nudge the level on the CUSTOM tab (2236-2244). The adult footer (`Main.cs:2730-2740`,
and confirmed in `reports/shots/menu.png`) lists none of them — it opens with `Enter play`,
`↔ difficulty`. The kid footer *does* list `↑↓ pick` (2725). So the profile with fewer features
documents its navigation and the profile with 718 songs does not; Ctrl+PgUp is a 10-press
end-to-end jump through the whole library that nothing on screen mentions.

**Fix.** The first row has room after `V fav view`; add `("↑↓", "pick")` at the head of row 1 and
`("PgUp/PgDn", "page")`, `("^PgUp/PgDn", "×10")`, `("Home/End", "ends")` to row 2, and make the
CUSTOM tab swap `("C", "custom")` for `("−=", "custom level")` when `_diffFilter == CustomTab` so
the hint is present exactly where the key is live. F8 already has a labelled button, so it does
not need a legend entry.

---

### F10 — `--autotest-input` covers neither the new key widths nor any screen but the menu
`InputSelfTest` (`Main.cs:996-1116`) is the only thing in the repo that presses a key. Gaps:

* **The key-width check is a tautology.** Lines 1061-1065 assign `_settings.KeyCount` and then
  assert the value they just assigned. No key is pressed. Deleting `ProfileInput`'s ↑↓ handler
  (129, 142-150), `OptionAdjust` case 0 (4126-4128) or `DuoLevelInput`'s key-count branch
  (594-597) leaves this check green. Widths 3–7 have **zero** input coverage.
* **No screen but Menu and Playing is ever entered.** `State.Profile`, `State.Options`,
  `State.Results`, `State.Stats`, `_studioOpen` and `_duoLevelOpen` are never set, so
  `ProfileInput`, `OptionsInput`, `ResultsInput`, `StudioInput` and `DuoLevelInput` are untested.
* **No mouse event is ever constructed.** `InputEventMouseButton` appears nowhere in the test, so
  the header buttons, the tab strip and the row hit test — all shipped this round — are unverified.

**Fix — concrete additions to `InputSelfTest`:**

```csharp
void Click(float x, float y) => _UnhandledInput(new InputEventMouseButton {
    Pressed = true, ButtonIndex = MouseButton.Left, Position = new Vector2(x, y) });
void Wheel(bool up) => _UnhandledInput(new InputEventMouseButton {
    Pressed = true, ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown });

// A. widths 3-7 through the REAL handlers, for every profile
for (int target = 3; target <= 7; target++)
{
    _state = State.Profile; _profileSel = Array.FindIndex(Profiles, e => e.id == profile);
    while (_settings.Keys > target) Press(Key.Down);
    while (_settings.Keys < target) Press(Key.Up);
    Check($"[{profile}] ↑↓ sets {target} keys", _settings.Keys == target);
    Check($"[{profile}] layout has {target} lanes", ActiveLayout.Length == target);
    Check($"[{profile}] layout has no duplicate key",
        ActiveLayout.Distinct().Count() == target);
}
Press(Key.Up); Press(Key.Up);                       // 7 is the ceiling
Check("keys clamp at 7", _settings.Keys == 7);

// B. duo: player 2 must stay numpad-only and collision-free at every width pair
for (int p1 = 3; p1 <= 7; p1++) for (int p2 = 3; p2 <= 7; p2++)
    Check($"duo {p1}v{p2} collision-free",
        !LayoutFor(p1).Intersect(DuoRightKeysFor(p2)).Any());

// C. the screens that had no coverage
_state = State.Options; _optionsRow = 0;
int k0 = _settings.Keys; Press(Key.Right);
Check("settings ←→ changes keys", _settings.Keys != k0);
Press(Key.Escape); Check("settings Esc returns to menu", _state == State.Menu);

_studioOpen = true; _studioRow = 1;
double sc = ActiveProfile().ComboScale; Press(Key.Right);
Check("studio ←→ moves a slider", ActiveProfile().ComboScale > sc);
Press(Key.Escape); Check("studio Esc closes", !_studioOpen);

_duoLevelOpen = true; _duoLevelSide = 0; _duoLevelField = 0;
int lv = _settings.DuoChartLevel1; Press(Key.Right);
Check("duo level ←→ changes P1 level", _settings.DuoChartLevel1 != lv);
Press(Key.Escape); Check("duo level Esc closes", !_duoLevelOpen);

// D. mouse — after one QueueRedraw/_Draw so the rects are populated
_state = State.Menu; _Draw();
Click(_settingsBtnRect.GetCenter().X, _settingsBtnRect.GetCenter().Y);
Check("SETTINGS button opens settings", _state == State.Options);
_state = State.Menu; _Draw();
Click(_profileChipRect.GetCenter().X, _profileChipRect.GetCenter().Y);
Check("profile chip opens the picker", _state == State.Profile);
_state = State.Menu; _Draw();
int idx = _menuIndex; Wheel(false);
Check("wheel scrolls the song list", _menuIndex != idx);
_customMode = true; Click(_listRect.GetCenter().X, _listRect.GetCenter().Y);
Check("a click cannot start a song through the custom modal", _state == State.Menu);

// E. every advertised key is live — the legend is the spec
foreach (Key k in new[] { Key.Up, Key.Down, Key.Pageup, Key.Pagedown, Key.Home, Key.End })
{ _state = State.Menu; int b = _menuIndex; Press(k); /* Home on row 0 legitimately no-ops */ }
```

Wire the mouse block behind the same `--autotest-input` flag (`Main.cs:919`) so it stays one
command, and assert on `ActiveLayout.Length` rather than on `_settings.Keys` alone — that is the
value the note-judging path actually reads (`Main.cs:3393`).

---

## Not findings (checked, currently correct)

* **Hit rects vs. drawn pixels, normal sizes.** `_settingsBtnRect`/`_calibrateBtnRect` are placed
  from rects recorded *earlier in the same frame* (2471→2472→2473), not from a stale frame, and
  `_listRect`/`_rowHeight`/`_rowFirst` come from the same `rowH`/`listTop`/`first` the rows draw
  from (2554-2561). At ≥1000 px the header does not overlap. Only F3's narrow case breaks it.
* **Coordinate space.** `Main` is a `Node2D` at the scene origin with no transform
  (`scenes/Main.tscn`), and `canvas_items` stretch pre-transforms event positions, so
  `click.Position` and `DrawRect` share a space. Fragile if the node is ever moved — worth a
  `MakeInputLocal` — but not currently wrong.
* **Results legends differ but nothing is dead.** Solo says `R retry / Esc menu` (3947), duo says
  `R rematch / Esc song list` (3746), kid says `Enter play again / Esc pick a song` (4068);
  `ResultsInput` accepts all three of R, Enter and Esc (3607-3623), so every advertised key works.
* **Menu Esc ladder, search-mode arrows, kid denylist.** All handlers match their legends;
  `MenuEscape`'s two-press quit is hinted by its own Flash (2352).
