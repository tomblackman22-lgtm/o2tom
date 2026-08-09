using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

// Settings screen, the offset wizard, the live Theme Studio and the profile picker screen.
public partial class Main : Node2D
{
    /// <summary>Activate a player profile: per-profile settings + history, then the menu.
    /// Everything that is NOT persisted is reset here too — none of it belongs to the new
    /// player, and a carried favourites filter or difficulty tab is invisible but decisive.</summary>
    private void SelectProfile(string profile)
    {
        // the profile we are LEAVING was answered from _settings, never cached — and the one we
        // are joining must not be answered from a stale file read
        _profileKeys.Remove(Settings.ActiveProfile);
        Settings.ActiveProfile = profile.ToLowerInvariant();
        _profileKeys.Remove(Settings.ActiveProfile);
        _settings = Settings.Load();
        // the ONE production call to Settings.Load. A file it could not read has just been
        // quarantined and replaced by a backup or by factory defaults — say so on screen,
        // because otherwise the first sign is your favourites and hi-speed silently gone
        if (Settings.LastLoadError.Length > 0) Flash(Settings.LastLoadError);
        // remember who sat down, so the next launch opens on them (machine-wide, not per profile).
        // Nobody sat down for a screenshot tour or a self-test: those walk every profile in turn,
        // so letting them write meant the boot picker opened on whoever the tour happened to
        // finish on rather than on whoever last actually played.
        if (!_tourActive && !_automatedRun) Settings.RecordLastPlayed();

        // session state: nothing of the previous player's survives the handover
        _session = null;
        _duo = null;
        _currentSlot = null;
        _prevBest = null;
        _autoplay = false;
        _endless = false;
        _studioOpen = false;
        _customMode = false;
        _searchMode = false;
        _searchQuery = "";
        // the duo level box and everything it is holding. It was the one modal this block missed,
        // and it is the one holding a SNAPSHOT: reached through the picker with the box still open,
        // its Escape restored the DUO profile's (levels, KeyCount, DuoPlayer2Keys) into the
        // freshly-loaded settings of whoever was just selected, and the next save wrote the wrong
        // player's key width to their file.
        _duoLevelOpen = false;
        _duoPendingSlot = null;
        _duoLevelSeededFor = "";
        // the practice rate is not persisted and does not belong to the new player: a chart Tom
        // left at 0.80x used to latch Mia's next run as practice, silently barring it from her
        // records with nothing on screen to say why
        _rate = 1.0;
        _favoritesOnly = false;
        _genreFilter = "";
        _similarTo = null;
        // Tom sorts A-Z; anyone else starts on the EASIEST chart in the pack, because the tab
        // they land on says EASY and an alphabetical first row is whatever level it happens to be
        _sortDesc = false;
        _sortMode = Settings.ActiveProfile == "tom" ? 0 : Math.Max(0, Array.IndexOf(SortNames, "level"));
        _menuIndex = 0;
        _kidStarTotal = -1;
        // drills are written out of process by analyze_history.py, so the count can only change
        // between sittings — re-read it on the handover rather than per frame
        _drillCounts = null;
        InvalidateDuoHistory();
        // HX is Tom's tab; anyone else opens on the easiest chart in every pack
        _diffFilter = Settings.ActiveProfile == "tom" ? 2 : 0;

        ApplyVolume();
        RebuildSkin();
        BuildMenu();
        _state = State.Menu;
    }

    /// <summary>Both screens that can change the key count on the way out — the picker's up/down
    /// and the Settings screen's Keys row — return to a song list whose ORDER and kid shelf were
    /// computed at the old width. ApplyFilter builds them from a per-width history key, and only
    /// the picker's Enter (which goes through SelectProfile → BuildMenu) ever recomputed. The
    /// per-row played/best readouts resolve live every frame, so the list disagreed with itself:
    /// rows sorted by one width, labelled with another.</summary>
    private void LeaveKeysScreen()
    {
        _lastSessionKeys = -1;   // the landing card is keyed on the width too
        ApplyFilter();
    }

    private void ProfileInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Left:
                _profileSel = (_profileSel + Profiles.Length - 1) % Profiles.Length;
                break;
            case Key.Right or Key.Tab:
                _profileSel = (_profileSel + 1) % Profiles.Length;
                break;
            // up/down set the highlighted player's key count right here — the card shows it,
            // so this is where you expect to change it
            case Key.Up or Key.Down:
            {
                string id = Profiles[_profileSel].id;
                if (id == "duo") { Flash("2-PLAYER KEYS ARE SET PER MATCH"); return; }
                int keys = Math.Clamp(PickerKeys(id).keys + (key.Keycode == Key.Up ? 1 : -1), 3, 7);
                PickerSetKeys(id, keys);
                // name the keys, not just the count: growing a width MOVES the hands. Through
                // ProfileLayoutText, so the flash and the card can never disagree — and so the
                // numpad is called the numpad here too (it used to flash a bare "4 5 6")
                Flash($"{Profiles[_profileSel].label}: {keys} KEYS — {ProfileLayoutText(id, keys)}");
                return;
            }
            case Key.Enter or Key.KpEnter:
                SelectProfile(Profiles[_profileSel].id);
                _profileChosen = true;
                break;
            case Key.Escape:
                // opened mid-session? go back to where you were. At boot there is nowhere
                // to go back TO, so Escape still quits.
                if (_profileChosen) { LeaveKeysScreen(); _state = State.Menu; }
                else GetTree().Quit();
                break;
        }
    }

    private void DrawProfile()
    {
        DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void);
        Font data = UiTokens.Data_;
        float o2W = UiTokens.Display.GetStringSize("o2", HorizontalAlignment.Left, -1, 30).X;
        float tomW = UiTokens.Display.GetStringSize("tom", HorizontalAlignment.Left, -1, 30).X;
        float wx = _w / 2 - (o2W + tomW) / 2;
        DrawString(UiTokens.Display, new Vector2(wx, _h * 0.16f), "o2", HorizontalAlignment.Left, -1, 30,
            UiTokens.ProfileSignal);
        DrawString(UiTokens.Display, new Vector2(wx + o2W, _h * 0.16f), "tom", HorizontalAlignment.Left, -1, 30,
            UiTokens.Text);
        DrawString(data, new Vector2(0, _h * 0.16f + 40), "WHO'S PLAYING?", HorizontalAlignment.Center,
            (int)_w, UiTokens.Micro, UiTokens.Muted);

        // 290, not 250: the cards now carry a key-layout line (and Tom's a drill line), and the
        // name block is laid out UPWARDS from the bottom edge — at four blurb lines a 250 px card
        // put "TOM" at 34 px straight through the bottom of the avatar
        const float cardW = 220, cardH = 290, gap = 36;
        float span = Profiles.Length * cardW + (Profiles.Length - 1) * gap;
        float x0 = MathF.Round((_w - span) / 2f);
        float y0 = _h * 0.32f;
        for (int i = 0; i < Profiles.Length; i++)
        {
            string id = Profiles[i].id;
            bool mia = id == "mia", duo = id == "duo";
            bool sel = i == _profileSel;
            float cx = x0 + i * (cardW + gap);
            Color accent = mia ? UiTokens.Pink : UiTokens.Signal;
            var card = new Rect2(cx, y0, cardW, cardH);
            // a card that looks like a button is a button: click selects, clicking the selected
            // card confirms — exactly the rule the song list uses
            int idx = i;
            Zone(card, () =>
            {
                if (idx != _profileSel) { _profileSel = idx; return; }
                SelectProfile(Profiles[idx].id);
                _profileChosen = true;
            });
            DrawRect(card, UiTokens.Raise);
            if (!sel) HoverFill(card, onRaise: true);
            if (sel) DrawRect(new Rect2(cx, y0 + cardH - 3, cardW, 3), accent);

            // one avatar drawer for every surface — picker, menu chip, results
            DrawAvatar(id, new Rect2(cx + cardW / 2 - 60, y0 + 28, 120, 120));
            // the player you are currently signed in as gets a "you" tick; at the BOOT gate
            // nobody is signed in yet, so the same slot says who played last instead
            if (id == Settings.ActiveProfile && _profileChosen)
                DrawString(data, new Vector2(cx, y0 + 20), "CURRENT", HorizontalAlignment.Center,
                    (int)cardW, UiTokens.Micro, accent);
            // anchored to the profile the shared file NAMES, not to the card under the cursor
            else if (!_profileChosen && id == _lastProfileId && _lastProfileWhen > DateTime.MinValue)
                DrawString(data, new Vector2(cx, y0 + 20), $"LAST PLAYED {AgeLabel(_lastProfileWhen)}",
                    HorizontalAlignment.Center, (int)cardW, UiTokens.Micro, UiTokens.MutedFor);
            // the duo card states the REAL routing (player 2 is on the numpad, never J K L)
            // the duo card reads the DUO profile's own widths — opened from Mia's profile it used
            // to advertise HER 3 keys as the grown-up's layout
            (int keys, int duoP2Keys) width = PickerKeys(duo ? "duo" : id);
            int drills = duo ? 0 : DrillsFor(id);
            string[] blurb = (duo
                ? new[] { "grown-up: " + LayoutText(width.keys),
                    "you: NUMPAD " + NumpadText(width.duoP2Keys), DuoRecordLine() }
                : new[]
                {
                    mia ? "unicorns · gentle · never lose" : "rgb · full stats",
                    $"{width.keys} keys · arrows to change",
                    // WHICH keys, not just how many. Mia is on the numpad at every width — the one
                    // non-obvious thing about her setup — and the only ways to learn it were to
                    // press ↑/↓ (which CHANGES her width) or to start a song and read the hint.
                    // The duo card has stated its two layouts all along; this is the same line.
                    ProfileLayoutText(id, width.keys),
                    // drills are generated one set per profile with the owner in the filename, so
                    // the screen where you pick an owner is where "these are yours" belongs
                    drills > 0 ? $"{drills} training drill{(drills == 1 ? "" : "s")}" : "",
                })
                .Where(l => l.Length > 0).ToArray();
            // the name sits above however many blurb lines this card has
            DrawString(UiTokens.Display, new Vector2(cx, y0 + cardH - 56 - (blurb.Length - 1) * 14),
                Profiles[i].label, HorizontalAlignment.Center, (int)cardW, duo ? 26 : 34,
                sel ? accent : UiTokens.Text);
            float by = y0 + cardH - 26 - (blurb.Length - 1) * 14;
            foreach (string line in blurb)
            {
                DrawString(data, new Vector2(cx, by), line,
                    HorizontalAlignment.Center, (int)cardW, UiTokens.Micro, UiTokens.Muted);
                by += 14;
            }
        }
        // Escape means "back" once someone is signed in, and "quit" only at the boot gate
        var legend = _profileChosen
            ? new[] { ("←→", "choose"), ("↑↓", "keys"), ("Enter", "play"), ("Esc", "back") }
            : new[] { ("←→", "choose"), ("↑↓", "keys"), ("Enter", "play"), ("Esc", "quit") };
        UiKit.KeyRow(this, data, new Vector2((_w - UiKit.KeyRowWidth(data, legend)) / 2, y0 + cardH + 48), legend);
    }

    /// <summary>The keys a profile actually presses at a width — the same resolution
    /// <see cref="ActiveLayout"/> does (Mia is on the numpad at every width), so a card, a flash
    /// and the game can never name three different sets of keys. The word NUMPAD is load-bearing:
    /// "4 5 6" on its own reads as the number row, and the number row plays nothing.</summary>
    private static string ProfileLayoutText(string id, int keys) =>
        id == "mia" ? "NUMPAD " + NumpadText(keys) : LayoutText(keys);

    /// <summary>
    /// A profile's widths, read from the picker. At the BOOT gate nobody has signed in yet, but
    /// <c>Settings.ActiveProfile</c> still reads its static default "tom" while <c>_settings</c> is
    /// the placeholder <c>_Ready</c> parks there — and <c>ProfileKeys</c> answers the ACTIVE profile
    /// out of <c>_settings</c>. So Tom's card reported that placeholder's 7 keys whatever his file
    /// says, which now means printing the wrong KEYS at him as well as the wrong count.
    /// At that gate "nobody is signed in" is simply true, so say it for the duration of the lookup
    /// and let it go down its file path, which is the only correct source before anyone has chosen.
    /// </summary>
    private (int keys, int duoP2Keys) PickerKeys(string id)
    {
        if (_profileChosen) return ProfileKeys(id);
        string was = Settings.ActiveProfile;
        Settings.ActiveProfile = "";
        try { return ProfileKeys(id); }
        finally { Settings.ActiveProfile = was; }
    }

    /// <summary>
    /// Write a key count from the picker. Same boot-gate aliasing as <see cref="PickerKeys"/>, with
    /// teeth: <c>SetKeysForProfile</c> short-circuits the ACTIVE profile to
    /// <c>_settings.KeyCount = keys; SaveSettings();</c>, so ↑ on Tom's card at the gate saved the
    /// PLACEHOLDER settings over his real file — favourites, hi-speed, lane width and both themes
    /// back to factory — and, because <c>Settings.Load</c> has not run either, pushed
    /// <c>audioOffsetMs 0</c> into the family's shared calibration on the way past. Signed out, the
    /// write goes to that profile's own file through the existing atomic writer and touches
    /// nothing else. (See reports/audit/c-profiles.md: one line in <c>_Ready</c> retires both.)
    /// </summary>
    private void PickerSetKeys(string id, int keys)
    {
        if (_profileChosen) { SetKeysForProfile(id, keys); return; }
        string was = Settings.ActiveProfile;
        Settings.ActiveProfile = "";
        try { SetKeysForProfile(id, keys); }
        finally { Settings.ActiveProfile = was; }
    }

    /// <summary>Drill files per owner, or null until the picker asks. analyze_history.py writes one
    /// set per profile with the owner in the filename (drill_chords_tom.o2t.json) — nothing in the
    /// game writes them, so one scan per profile handover is as fresh as the data can be.</summary>
    private Dictionary<string, int>? _drillCounts;

    /// <summary>How many training drills belong to this profile.</summary>
    private int DrillsFor(string id)
    {
        const string ext = ".o2t.json";
        if (_drillCounts is null)
        {
            _drillCounts = new Dictionary<string, int>();
            // the same directory and the same suffix filter BuildMenu scans, so a drill that
            // reaches the song list is a drill that gets counted here
            const string dir = "res://charts/training";
            if (DirAccess.DirExistsAbsolute(dir))
            {
                foreach (string f in DirAccess.GetFilesAt(dir))
                {
                    if (!f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) continue;
                    // "<drill>_<profile>.o2t.json" — the trailing segment IS the owner
                    string stem = f[..^ext.Length];
                    int cut = stem.LastIndexOf('_');
                    if (cut < 0) continue;
                    string owner = stem[(cut + 1)..].ToLowerInvariant();
                    _drillCounts[owner] = _drillCounts.GetValueOrDefault(owner) + 1;
                }
            }
        }
        return _drillCounts.GetValueOrDefault(id);
    }

    /// <summary>Lowest combo alpha the studio will set. The slider used to bottom out at 0.10,
    /// which is not "faint" — the combo draws inside the notechart, so against the near-white
    /// note of four of the seven lanes it measures ~1:1 and the digits blink out of existence
    /// as the chart scrolls past. Both writers and the track fraction share this floor.</summary>
    private const double ComboOpacityFloor = 0.35;

    private string StudioValue(int row)
    {
        ThemeProfile p = ActiveProfile();
        return row switch
        {
            StudioComboRow => ComboStyles.Get(p.ComboStyle).Name,
            1 => $"{p.ComboScale:F1}×",
            2 => $"{p.ComboOpacity:P0}",
            3 => $"{(p.ComboY + 300) / 6:F0}%",
            4 => $"{(p.JudgeY + 300) / 6:F0}%",
            5 => $"{p.JudgeScale:F1}×",
            6 => $"{p.HudScale:F2}×",
            StudioResetRow => "defaults",
            _ => PresetLabel(row - StudioPresetFirst),
        };
    }

    private string PresetLabel(int i)
    {
        ThemeProfile? p = _settings.Presets[i];
        return p is null ? "empty" : p.Skin + (p.Mix.Any() ? " (mixed)" : "");
    }

    /// <summary>Handle a key while the studio dock is open. Returns true if consumed.</summary>
    private bool StudioInput(InputEventKey key)
    {
        if (!key.Pressed) return false;
        switch (key.Keycode)
        {
            case Key.F2 or Key.Escape:
                _studioOpen = false;
                return true;
            case Key.Up or Key.Down:
                int step = key.Keycode == Key.Up ? StudioRows.Length - 1 : 1;
                _studioRow = (_studioRow + step) % StudioRows.Length;
                return true;
            case Key.Left: StudioAdjust(-1); return true;
            case Key.Right: StudioAdjust(+1); return true;
            case Key.Enter or Key.KpEnter: StudioAction(); return true;
        }
        return false;
    }

    /// <summary>Enter on an action row: Reset returns the whole profile to factory defaults
    /// (theme + layout, nothing kept); a preset row saves a deep copy of the active
    /// profile into that slot.</summary>
    private void StudioAction()
    {
        ThemeProfile p = ActiveProfile();
        if (_studioRow == StudioResetRow)
        {
            p.CopyFrom(new ThemeProfile());
        }
        else if (_studioRow >= StudioPresetFirst)
        {
            _settings.Presets[_studioRow - StudioPresetFirst] = p.Clone();
        }
        else
        {
            return;
        }
        PersistStudio();
        RebuildSkin();   // the preset-recall path can change the skin
    }

    /// <summary>The studio is reachable in-song (F2), and Settings.Save() is two synchronous
    /// File.WriteAllText calls plus a File.Move. That must never share a frame with the
    /// judgement clock — arrow keys autorepeat. Same deferral every other in-song control uses.</summary>
    private void PersistStudio()
    {
        if (_state == State.Playing) _settingsDirty = true;
        else SaveSettings();
    }

    private void StudioAdjust(int direction)
    {
        ThemeProfile p = ActiveProfile();
        switch (_studioRow)
        {
            case StudioComboRow:
                // 100-style combo gallery — judgement text follows the same style automatically
                int count = ComboStyles.All.Count;
                p.ComboStyle = ((p.ComboStyle + direction) % count + count) % count;
                break;
            case 1:
                p.ComboScale = Math.Clamp(p.ComboScale + 0.1 * direction, 0.5, 2.0);
                break;
            case 2:
                // floor 0.35, not 0.10: the combo draws INSIDE the notechart, and below about a
                // third alpha it stops dimming against a passing white note and simply
                // disappears — see ThemeProfile.ComboOpacity
                p.ComboOpacity = Math.Clamp(p.ComboOpacity + 0.05 * direction, ComboOpacityFloor, 1.0);
                break;
            case 3:
                p.ComboY = Math.Clamp(p.ComboY + 15 * direction, -300, 300);
                break;
            case 4:
                p.JudgeY = Math.Clamp(p.JudgeY + 15 * direction, -300, 300);
                break;
            case 5:
                p.JudgeScale = Math.Clamp(p.JudgeScale + 0.1 * direction, 0.5, 2.0);
                break;
            case 6:
                p.HudScale = Math.Clamp(p.HudScale + 0.05 * direction, 0.7, 1.6);
                break;
            case StudioResetRow:
                return;   // Enter-only row
            case >= StudioPresetFirst:
            {
                // ←/→ on a preset slot recalls it (Enter saves) — the only branch here that can
                // change the skin, so the only one that needs a rebuild
                ThemeProfile? preset = _settings.Presets[_studioRow - StudioPresetFirst];
                if (preset is null) return;
                p.CopyFrom(preset);
                PersistStudio();
                RebuildSkin();
                return;
            }
        }
        // theme + layout rows change nothing skin-derived (ComboStyle is read per frame), so the
        // skin rebuild that used to run on every autorepeating arrow press is gone
        PersistStudio();
    }

    /// <summary>
    /// Set a layout row from a 0-1 fraction (a click along its slider track). Ranges live here
    /// once, next to StudioAdjust's steps, so a dragged value can never leave the range the
    /// arrow keys respect.
    /// </summary>
    private void StudioSet(int row, float frac)
    {
        ThemeProfile p = ActiveProfile();
        switch (row)
        {
            case 1: p.ComboScale = Math.Clamp(0.5 + frac * 1.5, 0.5, 2.0); break;
            case 2:
                p.ComboOpacity = Math.Clamp(ComboOpacityFloor + frac * (1.0 - ComboOpacityFloor),
                    ComboOpacityFloor, 1.0);
                break;
            case 3: p.ComboY = Math.Clamp(frac * 600 - 300, -300, 300); break;
            case 4: p.JudgeY = Math.Clamp(frac * 600 - 300, -300, 300); break;
            case 5: p.JudgeScale = Math.Clamp(0.5 + frac * 1.5, 0.5, 2.0); break;
            case 6: p.HudScale = Math.Clamp(0.7 + frac * 0.9, 0.7, 1.6); break;
            default: return;
        }
        PersistStudio();
    }

    /// <summary>§4.3: opaque right-side dock, full height — rows name-left / value-right,
    /// hairline separators, micro-label sections, sliders on the numeric rows.</summary>
    private void DrawStudio()
    {
        Font data = _font;
        ThemeProfile p = ActiveProfile();
        const float w = StudioDockW;
        float x = _w - w;
        // the dock owns the input while it is open, exactly as the key handler already assumes
        ZoneBlocker();
        DrawRect(new Rect2(x, 0, w, _h), UiTokens.Void);    // opaque underlay
        DrawRect(new Rect2(x, 0, w, _h), UiTokens.Raise);   // the dock surface

        const float pad = 24;
        float cx = x + pad, cw = w - pad * 2;
        UiTokens.MicroLabel(this, new Vector2(cx, 32), "theme studio");
        // one theme, edited from either screen — the label used to say "dashboard" here, which
        // was the whole trouble: it read as a separate look and four rows wrote one nothing drew
        DrawString(data, new Vector2(cx, 52),
            _state == State.Playing ? "editing in-song · live preview" : "editing in-song · specimen preview",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);

        float ry = 76;
        const float rowH = 28;
        // MEASURE the label column instead of guessing at it: the old hardcoded 140 px was
        // 0.4 px short of "Judgement position", so that one row's label touched its slider.
        // Measuring also survives any new row label or a font-metric change.
        float labelW = 0;
        foreach (string label in StudioRows)
            labelW = Math.Max(labelW,
                data.GetStringSize(label, HorizontalAlignment.Left, -1, UiTokens.Data).X);
        float trackX = cx + labelW + 12;
        for (int i = 0; i < StudioRows.Length; i++)
        {
            switch (i)
            {
                case StudioComboRow: UiTokens.MicroLabel(this, new Vector2(cx, ry + 12), "theme"); ry += 20; break;
                case StudioLayoutFirst: UiTokens.MicroLabel(this, new Vector2(cx, ry + 16), "layout"); ry += 24; break;
                case StudioResetRow: UiTokens.MicroLabel(this, new Vector2(cx, ry + 16), "actions"); ry += 24; break;
                case StudioPresetFirst: UiTokens.MicroLabel(this, new Vector2(cx, ry + 16), "presets"); ry += 24; break;
            }
            bool sel = i == _studioRow;
            int idx = i;
            var rowRect = new Rect2(x, ry, w, rowH);
            // Enter-only rows (Reset, the preset slots) run their action on click; the rest just
            // select, and the slider below takes the value
            Zone(rowRect, () =>
            {
                _studioRow = idx;
                if (idx >= StudioResetRow) StudioAction();
            });
            if (sel) DrawRect(new Rect2(x, ry, 2, rowH), UiTokens.ProfileSignal);
            else HoverFill(rowRect, onRaise: true);
            float baseY = ry + 18;
            DrawString(data, new Vector2(cx, baseY), StudioRows[i], HorizontalAlignment.Left, -1, UiTokens.Data,
                sel ? UiTokens.Text : UiTokens.Text with { A = 0.72f });
            if (i is >= StudioLayoutFirst and < StudioResetRow)
            {
                float frac = i switch
                {
                    1 => (float)((p.ComboScale - 0.5) / 1.5),
                    2 => (float)((p.ComboOpacity - ComboOpacityFloor) / (1.0 - ComboOpacityFloor)),
                    3 => (float)((p.ComboY + 300) / 600),
                    4 => (float)((p.JudgeY + 300) / 600),
                    5 => (float)((p.JudgeScale - 0.5) / 1.5),
                    _ => (float)((p.HudScale - 0.7) / 0.9),
                };
                // track starts past the longest label and keeps only the value column on the
                // right — the widest travel that clears both
                var track = new Rect2(trackX, ry + 4, cx + cw - 56 - trackX, rowH - 8);
                // these LOOK like sliders, so clicking one sets its value — through the same
                // clamped writer StudioAdjust uses, never a second copy of the ranges
                Zone(track, () =>
                {
                    _studioRow = idx;
                    StudioSet(idx, Math.Clamp((_mouse.X - track.Position.X) / track.Size.X, 0f, 1f));
                });
                UiKit.Slider(this, track, frac);
            }
            // combo style names are long — render at micro size so the value never collides
            // with the row label
            DrawString(data, new Vector2(cx, baseY), StudioValue(i), HorizontalAlignment.Right, (int)cw,
                i == StudioComboRow ? UiTokens.Micro : UiTokens.Data,
                sel ? UiTokens.ProfileSignal : UiTokens.Muted);
            ry += rowH;
            UiKit.Hairline(this, cx, ry, cw, 0.5f);
        }
        UiKit.KeyRow(this, data, new Vector2(cx, _h - 16), new[]
        {
            ("↑↓", "row"), ("←→", "change"), ("Enter", "action"), ("F2", "close"),
        });
    }

    private void StartWizard()
    {
        StopPreview();
        AudioStream? stream = LoadTestAudio("audio/metronome.wav");
        if (stream is null) return;
        _player.Stream = stream;
        var clock = new AudioClock(_player);
        _clock = clock;
        _taps.Clear();
        _tapStatsFor = -1;   // the cached readouts belong to the run that just ended
        _state = State.Wizard;
        // calibration measures a hardware constant against real time: a practice rate left on
        // from the last song would scale the metronome and bake the error into every profile
        _rate = 1.0;
        clock.Rate = 1.0;
        clock.Start();
    }

    private void WizardInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                _clock.Stop();
                _player.Stop();
                _state = _wizardReturn;
                return;
            case Key.Enter or Key.KpEnter when _taps.Count >= 12:
            {
                double offset = Median(_taps);
                double jitter = StdDev(_taps);
                _settings.AudioOffsetMs = offset;
                _settings.LastTapJitterMs = jitter;
                _settings.LastClockJitterMs = _clock.DriftStdDevMs;
                // "ALL PLAYERS" only when the SHARED write actually happened: Settings.Save
                // drops the machine calibration for every profile but Tom's, and saying
                // otherwise is a claim the file on disk does not support
                bool sharedWrite = SaveSettings();
                _clock.Stop();
                _player.Stop();
                _state = _wizardReturn;
                // say what was applied — it used to save in silence, so there was no way to
                // tell whether the wizard had done anything at all
                Flash($"OFFSET {offset:+0.0;-0.0;0.0} ms APPLIED (±{jitter:F0} ms)"
                    + (sharedWrite ? " — ALL PLAYERS" : " — THIS PROFILE ONLY"));
                return;
            }
        }

        if (Array.IndexOf(ActiveLayout, key.Keycode) < 0) return;

        // live clock: the measured offset must not inherit a frame of input latency and then
        // get applied to every song, including the MonoClock ones that never had the problem
        double t = _clock.NowMs;
        double beatIndex = Math.Round((t - WizardFirstBeatMs) / WizardBeatMs);
        if (beatIndex < 0) return;
        double delta = t - (WizardFirstBeatMs + beatIndex * WizardBeatMs);
        _taps.Add(delta);
    }

    /// <summary>Offset wizard: flat readout — beat-phase track, stat blocks, recent taps.</summary>
    private void DrawWizard()
    {
        Font data = _font;
        const float margin = 64;
        UiTokens.MicroLabel(this, new Vector2(margin, 56), "offset wizard");
        // name the keys THIS profile plays on: WizardInput only accepts ActiveLayout, so a fixed
        // 7-key prompt listed keys that do nothing at 3-6 keys, and none at all on the numpad
        DrawString(data, new Vector2(margin, 88), $"tap any note key ({ActiveLayoutText}) exactly on every click",
            HorizontalAlignment.Left, -1, UiTokens.Body, UiTokens.Text);
        DrawString(data, new Vector2(margin, 112), "positive offset = you hear late (audio latency)",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);
        UiKit.KeyRow(this, data, new Vector2(margin, 140), new[] { ("Enter", "save (12+ taps)"), ("Esc", "cancel") });

        // beat phase: 1px rule track, signal tick sweeping once per beat (live data)
        double t = _clock.CurrentMs;
        double phase = (t - WizardFirstBeatMs) % WizardBeatMs / WizardBeatMs;
        if (phase < 0) phase += 1;
        float trackW = MathF.Min(480, _w - margin * 2);
        const float trackY = 216;
        UiKit.Hairline(this, margin, trackY, trackW);
        DrawRect(new Rect2(margin + trackW * (float)phase - 1, trackY - 8, 2, 16), UiTokens.ProfileSignal);

        // micro-label above large value, no container (§2.2)
        const float statsY = 296;
        StatBlock(margin, statsY, "TAPS", $"{_taps.Count}");
        if (_taps.Count > 0)
        {
            // Median sorts the whole list into a fresh List<double> and StdDev walks it twice —
            // three LINQ pipelines per call, twice per frame, on the one screen besides play that
            // is pinned at 1000 fps. Burning a core inside the draw loop of the screen whose job
            // is measuring this machine's timing is worse than merely wasteful. Taps are
            // append-only within a run and the list is cleared on entry, so the count is a
            // sound key: the numbers cannot change without it changing.
            if (_tapStatsFor != _taps.Count)
            {
                _tapStatsFor = _taps.Count;
                _tapMedianText = $"{Median(_taps):+0.0;-0.0} ms";
                _tapSigmaText = $"{StdDev(_taps):F1} ms";
            }
            StatBlock(margin + 176, statsY, "MEDIAN", _tapMedianText);
            StatBlock(margin + 352, statsY, "TAP σ", _tapSigmaText);
        }
        // the saved clock σ was written by every wizard run and shown nowhere. Here it is the
        // one number that gives the live reading a meaning: is this machine behaving as it
        // did when the offset you are about to replace was measured?
        StatBlock(margin + 528, statsY,
            _settings.LastClockJitterMs >= 0 ? $"CLOCK σ (LAST {_settings.LastClockJitterMs:F2})" : "CLOCK σ",
            $"{_clock.DriftStdDevMs:F2} ms");

        float tapX = margin;
        foreach (double d in _taps.TakeLast(16))
        {
            DrawString(data, new Vector2(tapX, statsY + 88), $"{d:+0;-0}", HorizontalAlignment.Left, -1,
                UiTokens.Data, Math.Abs(d) < 50 ? UiTokens.Text : UiTokens.Muted);
            tapX += 56;
        }
    }

    private void StatBlock(float x, float y, string label, string value)
    {
        DrawString(_font, new Vector2(x, y), label, HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);
        DrawString(_font, new Vector2(x, y + 28), value, HorizontalAlignment.Left, -1, UiTokens.Section, UiTokens.Text);
    }

    /// <summary>The row set this profile sees. Every row lookup goes through here, so the two
    /// lists can never drift out of step with the handlers.</summary>
    private static string[] ActiveOptionRows => Settings.IsMia ? KidOptionRows
        : Settings.ActiveProfile == "duo" ? DuoOptionRows
        : OptionRows;

    /// <summary>The manual offset trim and the offset wizard write the MACHINE calibration that
    /// every profile shares. Only Tom's profile may change it — Settings.Save already refuses the
    /// shared write, and these rows say so rather than pretending to work.
    /// Keyed by NAME: the guard used to be a pair of row INDICES, and the list has already
    /// shifted under it once (inserting "Keys" at the front), which is how a calibration lock
    /// silently lands on hi-speed.</summary>
    private static bool CalibrationRow(int row)
    {
        string[] rows = ActiveOptionRows;
        return row >= 0 && row < rows.Length && rows[row] is "Audio offset" or "Offset wizard";
    }

    /// <summary>The wizard row, or −1 when this profile's list has no such row.</summary>
    private static int WizardRow() => Array.IndexOf(ActiveOptionRows, "Offset wizard");

    /// <summary>Speed and lane width in words — a six-year-old cannot read "2.00×".</summary>
    private static string SpeedWord(double hiSpeed) =>
        hiSpeed <= 1.25 ? "slow" : hiSpeed <= 2.25 ? "medium" : hiSpeed <= 3.5 ? "fast" : "very fast";

    private static string WidthWord(double laneWidth) =>
        laneWidth <= 56 ? "narrow" : laneWidth <= 70 ? "medium" : "wide";

    private static string VolumeBar(double volume)
    {
        int filled = (int)Math.Round(Math.Clamp(volume, 0, 1) * 10);
        return VolumeBars[Math.Clamp(filled, 0, 10)];
    }

    private string OptionValue(int row)
    {
        if (CalibrationRow(row) && Settings.ActiveProfile != "tom") return "set by Tom";
        return ActiveOptionRows[row] switch
        {
            "Keys" => $"{_settings.Keys} keys",
            "How many keys" => $"{_settings.Keys} — {ActiveLayoutText}",
            "Judge mode" => _settings.JudgeMode == "beat" ? "beat (original)" : "milliseconds",
            "Gauge mode" => _settings.GaugeMode,
            "Hi-speed" => $"{_settings.HiSpeed:F2}×",
            "How fast the notes fall" => SpeedWord(_settings.HiSpeed),
            "Lane width" => $"{_settings.LaneWidth:F0} px (field {_settings.LaneWidth * _settings.Keys:F0} px)",
            "How wide the lanes are" => WidthWord(_settings.LaneWidth),
            "Master volume" => $"{_settings.MasterVolume:P0}",
            "How loud" => VolumeBar(_settings.MasterVolume),
            "Audio offset" => $"{_settings.AudioOffsetMs:+0.0;-0.0} ms",
            "Endless mode" => _endless ? "on (loop + 2 s gap)" : "off",
            "Autoplay" => _autoplay ? "on (not recorded)" : "off",
            "Genre filter" => _genreFilter.Length > 0 ? _genreFilter : "all genres",
            _ => _settings.LastTapJitterMs >= 0
                ? $"measured (tap σ {_settings.LastTapJitterMs:F1} ms) — Enter to re-run"
                : "not run — press Enter",
        };
    }

    private void OptionsInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        int rows = ActiveOptionRows.Length;
        switch (key.Keycode)
        {
            case Key.Escape or Key.F1: SaveSettings(); LeaveKeysScreen(); _state = State.Menu; return;
            case Key.Up: _optionsRow = (_optionsRow + rows - 1) % rows; return;
            case Key.Down: _optionsRow = (_optionsRow + 1) % rows; return;
            case Key.Left: OptionAdjust(-1); return;
            case Key.Right: OptionAdjust(+1); return;
            case Key.Enter or Key.KpEnter when _optionsRow == WizardRow():
                if (Settings.ActiveProfile != "tom") return;   // shared machine calibration
                SaveSettings();
                _wizardReturn = State.Options;   // land back in Settings to verify the new value
                StartWizard();
                return;
        }
    }

    private void OptionAdjust(int direction)
    {
        if (CalibrationRow(_optionsRow) && Settings.ActiveProfile != "tom") return;
        // keyed by NAME, not by index — see CalibrationRow
        switch (ActiveOptionRows[_optionsRow])
        {
            case "Keys" or "How many keys":
                // 3-7 keys: any song folds to any width, so this is safe to change any time
                _settings.KeyCount = Math.Clamp(_settings.Keys + direction, 3, 7);
                break;
            case "Judge mode": _settings.JudgeMode = _settings.JudgeMode == "beat" ? "ms" : "beat"; break;
            case "Gauge mode":
                string[] gauges = { "survival", "classic", "practice" };
                int gi = Array.IndexOf(gauges, _settings.GaugeMode);
                _settings.GaugeMode = gauges[((gi + direction) % 3 + 3) % 3];
                break;
            case "Hi-speed" or "How fast the notes fall":
                _settings.HiSpeed = Math.Clamp(_settings.HiSpeed + 0.25 * direction, 0.5, 8.0);
                break;
            case "Lane width" or "How wide the lanes are":
                _settings.LaneWidth = Math.Clamp(_settings.LaneWidth + 2 * direction, 48, 80);
                break;
            case "Master volume" or "How loud":
                _settings.MasterVolume = Math.Clamp(_settings.MasterVolume + 0.1 * direction, 0, 1);
                ApplyVolume();
                break;
            case "Audio offset":
                _settings.AudioOffsetMs = Math.Clamp(_settings.AudioOffsetMs + 1 * direction, -200, 200);
                break;
            case "Endless mode": _endless = !_endless; break;
            case "Autoplay": _autoplay = !_autoplay; break;
            case "Genre filter": CycleGenre(direction); break;
        }
        SaveSettings();
    }

    /// <summary>Click strips at each end of a settings row: same ±1 as ←/→, arrows on hover.</summary>
    private void OptionArrows(Rect2 row, int index, float baseY)
    {
        const float arrowW = 30f;
        var left = new Rect2(row.Position.X, row.Position.Y, arrowW, row.Size.Y);
        var right = new Rect2(row.End.X - arrowW, row.Position.Y, arrowW, row.Size.Y);
        Zone(left, () => { _optionsRow = index; OptionAdjust(-1); });
        Zone(right, () => { _optionsRow = index; OptionAdjust(+1); });
        if (Hovering(left))
            DrawString(_font, new Vector2(left.Position.X + 8, baseY), "◄", HorizontalAlignment.Left, -1,
                UiTokens.Data, UiTokens.ProfileSignal);
        if (Hovering(right))
            DrawString(_font, new Vector2(right.End.X - 18, baseY), "►", HorizontalAlignment.Left, -1,
                UiTokens.Data, UiTokens.ProfileSignal);
    }

    /// <summary>Settings: flat rows on void — name left, Plex value right, hairline separators.</summary>
    private void DrawOptions()
    {
        Font data = _font;
        string[] rows = ActiveOptionRows;
        _optionsRow = Math.Clamp(_optionsRow, 0, rows.Length - 1);
        float w = MathF.Min(560, _w - 96);
        float x = MathF.Round((_w - w) / 2);
        float y = MathF.Max(48, MathF.Round((_h - (rows.Length * 40 + 128)) / 2));

        UiTokens.MicroLabel(this, new Vector2(x, y), "settings");
        // the wizard subtitle is a note to the person who runs the wizard — nobody else
        if (!Settings.IsMia)
            DrawString(data, new Vector2(x, y + 24), "wizard offsets stay measured — the manual trim fine-tunes",
                HorizontalAlignment.Left, (int)w, UiTokens.Data, UiTokens.Muted);

        float ry = y + 48;
        for (int i = 0; i < rows.Length; i++)
        {
            bool sel = i == _optionsRow;
            var row = new Rect2(x - 16, ry, w + 32, 40);
            int idx = i;
            Zone(row, () => _optionsRow = idx);
            if (sel)
            {
                DrawRect(row, UiTokens.Raise);
                DrawRect(new Rect2(x - 16, ry, 2, 40), UiTokens.ProfileSignal);
            }
            else HoverFill(row);
            float baseY = ry + 25;
            DrawString(data, new Vector2(x, baseY), rows[i], HorizontalAlignment.Left, -1, UiTokens.Body,
                sel ? UiTokens.Text : UiTokens.Text with { A = 0.72f });
            DrawString(data, new Vector2(x, baseY), OptionValue(i), HorizontalAlignment.Right, (int)w,
                UiTokens.Body, sel ? UiTokens.ProfileSignal : UiTokens.Muted);
            // the value column is where the change happens: a strip either side of it runs the
            // same ±1 the arrow keys do, and the arrows appear under the cursor
            if (!CalibrationRow(i) || Settings.ActiveProfile == "tom")
                OptionArrows(new Rect2(x - 16, ry, w + 32, 40), i, baseY);
            ry += 40;
            if (!sel) UiKit.Hairline(this, x, ry, w, 0.5f);
        }
        // every key the handler actually accepts here, including the ones that were missing
        var hints = new List<(string, string)> { ("↑↓", "setting"), ("←→", "change") };
        if (_optionsRow == WizardRow() && Settings.ActiveProfile == "tom")
            hints.Add(("Enter", "run wizard"));
        hints.Add(("Esc", "back"));
        hints.Add(("F1", "close"));
        UiKit.KeyRow(this, data, new Vector2(x, ry + 24), hints.ToArray());
    }
}
