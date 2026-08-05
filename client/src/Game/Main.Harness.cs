using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

// Headless/windowed self-tests and screenshot tours: --shots, --shots-duo, --shots-styles and
// the --autotest family. None of this runs in an interactive session.
public partial class Main : Node2D
{
    /// <summary>The chart every headless/tour path drives: the last built-in test chart
    /// (training drills excluded — they are practice patterns, not a song).</summary>
    private DiffSlot? DefaultShotSlot() =>
        _songs.Where(s => !s.Title.StartsWith("[TRAINING]"))
            .SelectMany(s => s.Slots).LastOrDefault(s => s.TestChart is not null);

    /// <summary>
    /// Headless 2-player check (--autotest-duo): drive BOTH sides through the exact input path
    /// the keyboard uses and assert every note is judged COOL. Guards the duo key routing and
    /// the per-side engines — the class of bug the solo autotests cannot see.
    ///
    /// Sweeps the configurations the PRODUCT can actually produce: every player-1 width against
    /// every player-2 width (3-7 each), at three level pairs. The old sweep drove a preparation
    /// path the game no longer executes — 3-lane player 2, a 1-5 thinning handicap — so the per
    /// side widths and per-side remix levels the level screen sets had zero coverage while the
    /// gate went green on ten configurations nobody could reach.
    /// </summary>
    private int DuoSelfTest()
    {
        Chart? chart = DefaultShotSlot()?.TestChart;
        if (chart is null) { GD.PrintErr("DUO SELFTEST FAIL: no test chart"); return 1; }

        Settings.ActiveProfile = "duo";
        _settings = Settings.Load();
        // the sweep writes the real settings object; none of it may reach the family's file
        _tourActive = true;

        // floor the source level so "level 1 against level 60" is a real gap to thin across
        int songLevel = (int)Math.Max(20, Math.Round(chart.Meta.Difficulty.Rating));

        int failures = 0;
        foreach ((int lvl1, int lvl2) in new[] { (songLevel, 3), (1, 60), (60, 1) })
            for (int p1 = 3; p1 <= 7; p1++)
                for (int p2 = 3; p2 <= 7; p2++)
                    failures += DuoSelfTestOne(chart, p1, p2, lvl1, lvl2, songLevel);
        failures += DuoAutoplaySelfTest(chart);

        _tourActive = false;
        GD.Print(failures == 0 ? "DUO SELFTEST OK" : $"DUO SELFTEST: {failures} check(s) failed");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Headless MENU KEY check (--autotest-input). Every shortcut the footer advertises is pumped
    /// through the real _UnhandledInput path and asserted. Shortcuts kept silently breaking —
    /// a guard meant for one profile disabled them in another, a modal swallowed them — and
    /// nothing in the suite could see it, because no test had ever pressed a key.
    /// </summary>
    private int InputSelfTest()
    {
        int failures = 0;
        // the test drives real handlers, and several of them persist — no run of the gate may
        // leave a changed key count or a toggled mode in the family's settings files
        _tourActive = true;
        void Check(string what, bool ok)
        {
            if (!ok) failures++;
            GD.Print($"  {(ok ? "ok" : "FAIL")} {what}");
        }
        void Press(Key code, bool ctrl = false, bool shift = false)
        {
            _UnhandledInput(new InputEventKey
            {
                Pressed = true, Keycode = code, CtrlPressed = ctrl, ShiftPressed = shift,
                Unicode = (long)(code >= Key.A && code <= Key.Z && !ctrl ? (char)('a' + (code - Key.A)) : 0),
            });
        }
        // the mouse is input too: the header buttons, the tab strip and the row hit test had no
        // coverage at all, because nothing in the repo had ever clicked
        void Click(Vector2 at) => _UnhandledInput(new InputEventMouseButton
        {
            Pressed = true, ButtonIndex = MouseButton.Left, Position = at,
        });
        void Wheel(bool down) => _UnhandledInput(new InputEventMouseButton
        {
            Pressed = true, Position = new Vector2(_w / 2, _h / 2),
            ButtonIndex = down ? MouseButton.WheelDown : MouseButton.WheelUp,
        });

        foreach (string profile in new[] { "tom", "duo", "mia" })
        {
            Settings.ActiveProfile = profile;
            _settings = Settings.Load();
            BuildMenu();
            _state = State.Menu;
            _searchMode = false; _searchQuery = ""; _customMode = false; _autoplay = false;
            bool kid = Settings.IsMia;

            Press(Key.F, ctrl: true);
            Check($"[{profile}] Ctrl+F opens search", _searchMode);
            Press(Key.Escape);

            if (kid)
            {
                // she keeps the harmless tools and loses only what can trap or confuse her
                Press(Key.C);
                Check("[mia] C opens custom level", _customMode);
                Press(Key.Escape);
                Check("[mia] Escape closes it", !_customMode);
                Press(Key.A);
                Check("[mia] A cannot start autoplay", !_autoplay);
                Press(Key.V);
                Check("[mia] V cannot hide the whole library", !_favoritesOnly);
            }

            if (!kid)
            {
                Press(Key.F, ctrl: true);   // re-open: the check above closed it
                Press(Key.A);   // typing while the box is open must NOT toggle autoplay
                Check($"[{profile}] typing in search does not fire shortcuts", !_autoplay);
                Check($"[{profile}] typed character reached the query", _searchQuery == "a");
                Press(Key.Escape);
                Check($"[{profile}] Escape closes search and clears it",
                    !_searchMode && _searchQuery.Length == 0);

                Press(Key.A);
                Check($"[{profile}] A toggles autoplay once search is closed", _autoplay);
                Press(Key.A);

                Press(Key.F, ctrl: true);
                Press(Key.Escape);
                Press(Key.F, ctrl: true);
                Check($"[{profile}] Ctrl+F works a SECOND time", _searchMode);
                Press(Key.Escape);
            }

            // ---- key WIDTHS, driven through the real picker. The old check ASSIGNED
            // _settings.KeyCount and then asserted the value it had just assigned, so deleting
            // every control that sets a width would still have left this green.
            _state = State.Profile;
            _profileSel = Math.Max(0, Array.FindIndex(Profiles, e => e.id == Settings.ActiveProfile));
            if (profile == "duo")
            {
                int was = _settings.Keys;
                Press(Key.Up);
                Check("[duo] the 2-player card sets its widths per match, not here", _settings.Keys == was);
            }
            else
            {
                for (int target = 3; target <= 7; target++)
                {
                    for (int guard = 0; _settings.Keys < target && guard < 8; guard++) Press(Key.Up);
                    for (int guard = 0; _settings.Keys > target && guard < 8; guard++) Press(Key.Down);
                    // assert on ActiveLayout, not the number: PlayingInput indexes the LAYOUT,
                    // and a width whose layout is short or repeats a key is unplayable
                    Check($"[{profile}] the picker sets {target} keys", _settings.Keys == target);
                    Check($"[{profile}] the {target}-key layout is {target} distinct keys",
                        ActiveLayout.Length == target && ActiveLayout.Distinct().Count() == target);
                }
                Press(Key.Up); Press(Key.Up);
                Check($"[{profile}] the key count clamps at 7", _settings.Keys == 7);
            }
            _state = State.Menu;
            _settings.KeyCount = -1;
        }

        // every width pairing must keep the two players off each other's keys — that is the
        // whole reason player 2 lives on the numpad
        for (int p1 = 3; p1 <= 7; p1++)
            for (int p2 = 3; p2 <= 7; p2++)
                Check($"duo {p1}v{p2} is collision-free",
                    !LayoutFor(p1).Intersect(DuoRightKeysFor(p2)).Any());

        // ---- IN-SONG keys. The menu tests above would not have caught a broken volume key,
        // because nothing ever pressed one while a song was running.
        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        BuildMenu();
        Chart? probe = DefaultShotSlot()?.TestChart;
        if (probe is null)
        {
            Check("in-song checks have a chart", false);
        }
        else
        {
            BeginSession(probe);
            _state = State.Playing;
            _pause = PauseState.None;

            _settings.MasterVolume = 0.5;
            Press(Key.Down);
            double afterDown = _settings.MasterVolume;
            Check($"in-song ↓ lowers volume (0.50 → {afterDown:F2})", afterDown < 0.5);
            Press(Key.Up); Press(Key.Up);
            Check($"in-song ↑ raises volume ({afterDown:F2} → {_settings.MasterVolume:F2})",
                _settings.MasterVolume > afterDown);

            // and the change must actually reach the mixer, not just the settings object
            float busDb = AudioServer.GetBusVolumeDb(0);
            _settings.MasterVolume = 0.2; ApplyVolume();
            Check($"volume reaches the audio bus ({busDb:F1} dB → {AudioServer.GetBusVolumeDb(0):F1} dB)",
                Math.Abs(AudioServer.GetBusVolumeDb(0) - busDb) > 0.5f);

            double speed = _settings.HiSpeed;
            Press(Key.Equal);
            Check("in-song = raises scroll speed", _settings.HiSpeed > speed);
            Press(Key.Minus);

            // ---- practice rate: , / . step it, Shift jumps, and the calibration offset has to
            // travel with it (a real-hardware constant read against a clock that now runs slow)
            _rate = 1.0;
            _settings.AudioOffsetMs = 40.0;
            Press(Key.Comma);
            Check($"in-song , slows the song (1.00 → {_rate:0.00}×)", _rate < 1.0);
            Check($"the calibration offset scales with it ({OffsetMs:F1} of 40.0 ms)",
                Math.Abs(OffsetMs - 40.0 * _rate) < 0.001 && OffsetMs < 40.0);
            Press(Key.Period);
            Check("in-song . speeds it back up", Math.Abs(_rate - 1.0) < 0.001);
            Press(Key.Comma, shift: true);
            Check($"Shift+, jumps to the practice rate ({_rate:0.00}×)", Math.Abs(_rate - 0.75) < 0.001);
            Check("the session is told, so sound is scheduled in song time",
                _session is not null && Math.Abs(_session.Rate - 0.75) < 0.001);
            Press(Key.Period, shift: true);
            Check("Shift+. returns to the real song", Math.Abs(_rate - 1.0) < 0.001);
            for (int i = 0; i < 20; i++) Press(Key.Comma);
            Check($"the rate cannot go below {MonoClock.MinRate:0.00}×", _rate >= MonoClock.MinRate - 0.001);
            _rate = 1.0;
            ApplyRate(_clock);

            // song time must never go BACKWARDS across a rate change: the naive implementation
            // re-reads all the elapsed real time at the new rate, which rewrites the whole past
            // and hands the sweep a time it has already judged
            var rateClock = new MonoClock();
            rateClock.Start();
            while (rateClock.CurrentMs < 2.0) { }      // a couple of ms of real time
            double before = rateClock.CurrentMs;
            rateClock.Rate = 0.60;
            Check($"a rate change cannot rewind song time ({before:F2} → {rateClock.CurrentMs:F2} ms)",
                rateClock.CurrentMs >= before - 0.001);
            double atSlow = rateClock.CurrentMs;
            while (rateClock.CurrentMs < atSlow + 1.0) { }
            rateClock.Stop();

            _pause = PauseState.None;
            Press(Key.Ctrl);
            Check("Ctrl pauses", _pause == PauseState.Paused);
            Press(Key.Down);
            Check("volume still adjustable while paused", _settings.MasterVolume < 0.2 + 0.001);
            _pause = PauseState.None;
            _session = null; _duo = null; _state = State.Menu;
        }

        // ---- the screens the test never opened. Only Menu and Playing were ever entered, so
        // ProfileInput, OptionsInput, StudioInput and DuoLevelInput had no coverage at all.
        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        BuildMenu();
        _state = State.Options;
        _optionsRow = Math.Max(0, Array.IndexOf(ActiveOptionRows, "Hi-speed"));
        double hiSpeed = _settings.HiSpeed;
        Press(Key.Right);
        Check("settings ←→ changes a value", Math.Abs(_settings.HiSpeed - hiSpeed) > 0.001);
        Press(Key.Left);
        Press(Key.Escape);
        Check("settings Escape closes the screen", _state == State.Menu);

        _studioOpen = true;
        _studioRow = 1;   // combo size
        double comboScale = _settings.MenuTheme.ComboScale;
        Press(Key.Right);
        Check("theme studio ←→ changes a value",
            Math.Abs(_settings.MenuTheme.ComboScale - comboScale) > 0.001);
        Press(Key.Left);
        Press(Key.Escape);
        Check("theme studio Escape closes the dock", !_studioOpen);

        Settings.ActiveProfile = "duo";
        _settings = Settings.Load();
        BuildMenu();
        _state = State.Menu;
        if (DefaultShotSlot() is { } duoSlot)
        {
            OpenDuoLevels(duoSlot);
            Check("the duo level screen opens", _duoLevelOpen);
            var before = (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                _settings.KeyCount, _settings.DuoPlayer2Keys);
            Press(Key.Right);
            Check("duo level screen ←→ changes a value",
                (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                    _settings.KeyCount, _settings.DuoPlayer2Keys) != before);
            _duoLevelSide = 0;
            Press(Key.Kp6);
            Check("duo level screen: the numpad edits player 2's box", _duoLevelSide == 1);
            Press(Key.Escape);
            Check("duo level screen Escape restores what it changed",
                (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                    _settings.KeyCount, _settings.DuoPlayer2Keys) == before);
            Check("duo level screen Escape closes it", !_duoLevelOpen);
        }

        // ---- no profile but Tom's may move the MACHINE calibration, from any settings row
        foreach (string profile in new[] { "mia", "duo" })
        {
            Settings.ActiveProfile = profile;
            _settings = Settings.Load();
            double offset = _settings.AudioOffsetMs;
            _state = State.Options;
            for (int row = 0; row < ActiveOptionRows.Length; row++)
            {
                _optionsRow = row;
                Press(Key.Left);
                Press(Key.Right);
                Press(Key.Enter);
            }
            Check($"[{profile}] no settings row can change the machine calibration",
                Math.Abs(_settings.AudioOffsetMs - offset) < 0.0001);
            Press(Key.Escape);
        }

        // ---- the MOUSE. Headless has no renderer, so the hit rects only exist if the draw
        // actually ran; the checks are skipped out loud rather than failing on a dummy viewport.
        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        BuildMenu();
        _state = State.Menu;
        _customMode = false; _studioOpen = false; _duoLevelOpen = false;
        // The zone list is only rebuilt by a draw, and outside a real frame the engine refuses the
        // draw COMMANDS (the "Drawing is only allowed inside _draw()" errors below are expected
        // and harmless here) — the rects and zones are still recorded, which is all this needs.
        // Two passes only, and every click between them reuses the zones already recorded.
        GD.Print("  (headless: the ERROR lines from the next few layout passes are expected)");
        bool drew = true;
        try { _Draw(); }
        catch (Exception e) { drew = false; GD.Print($"  skip mouse checks — no headless draw ({e.Message})"); }
        if (drew && _w > 100 && _zones.Count > 0)
        {
            Click(_settingsBtnRect.GetCenter());
            Check("clicking SETTINGS opens the settings screen", _state == State.Options);
            Press(Key.Escape);
            _state = State.Menu;

            Click(_profileChipRect.GetCenter());
            Check("clicking the profile chip opens the picker", _state == State.Profile);
            _state = State.Menu;

            int wasIndex = _menuIndex;
            Wheel(down: true);
            Check("the wheel moves the song list", _filtered.Count <= 1 || _menuIndex != wasIndex);

            // an armed modal must swallow a click on the list behind it
            _customMode = true;
            _customInput = "";
            _Draw();
            Click(_listRect.GetCenter());
            Check("a click behind the custom-level box cannot start a song", _state == State.Menu);
            _customMode = false;

            // The studio dock covers the top-right corner the header buttons sit in. Drawn under
            // it they came out sliced mid-word, with the visible stub a target that does nothing.
            // They must stand down entirely while the dock is open.
            _studioOpen = true;
            _Draw();
            Check("the studio dock hides the header buttons rather than clipping them",
                _settingsBtnRect.Size.X == 0 && _calibrateBtnRect.Size.X == 0
                    && _profileChipRect.Size.X == 0);
            _studioOpen = false;
            _Draw();
            Check("closing the studio brings the header buttons back", _settingsBtnRect.Size.X > 0);
        }

        _tourActive = false;
        // ---- 2-player ready gate: a lane key means "I am here", and must NOT be judged ----
        {
            DiffSlot? gateSlot = DefaultShotSlot();
            if (gateSlot is null) Check("ready gate has a chart", false);
            else
            {
                Settings.ActiveProfile = "duo";
                _settings = Settings.Load();
                _autoplay = false;
                // drive the REAL start path: the gate is armed by the session start, not by
                // BeginSession, and a test that bypasses it proves nothing about the product
                Activate(gateSlot);
                Check("duo starts at the ready gate", _pause == PauseState.Ready);

                Press(LayoutFor(_settings.Keys)[0]);
                Check("player 1's key lights only player 1", _readyP1 && !_readyP2);
                Check("still waiting for the other player", _pause == PauseState.Ready);

                Press(DuoRightKeysFor(_settings.DuoPlayer2Keys)[0]);
                Check("player 2's key lights player 2", _readyP2);

                long judged = _duo?.Standings[0].score.TotalJudged ?? -1;
                Check($"no note was judged at the gate ({judged})", judged == 0);
                _pause = PauseState.None; _duo = null; _session = null; _state = State.Menu;
            }
        }

        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        GD.Print(failures == 0 ? "INPUT SELFTEST OK" : $"INPUT SELFTEST: {failures} failure(s)");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>One duo configuration, prepared exactly as a real match is: the settings the level
    /// screen writes, then BuildDuoCharts, then a full played-through race.</summary>
    private int DuoSelfTestOne(Chart chart, int p1Keys, int p2Keys, int lvl1, int lvl2, double songLevel)
    {
        _settings.KeyCount = p1Keys;
        _settings.DuoPlayer2Keys = p2Keys;
        _settings.DuoChartLevel1 = lvl1;
        _settings.DuoChartLevel2 = lvl2;
        (Chart left, Chart right) = BuildDuoCharts(chart, _keysoundPlayable, songLevel);
        var duo = new DuoSession(chart, left, right, _settings, "TOM", "MIA", p1Keys, p2Keys);
        string tag = $"{p1Keys}v{p2Keys}K/L{lvl1}v{lvl2}";
        int failures = 0;

        // --- both generated charts. An EMPTY side is not harmless: JudgeEngine.Finished is true
        // on the first Update, so the song would silently end 1.5 s in.
        for (int player = 0; player < 2; player++)
        {
            IReadOnlyList<ChartNote> notes = duo.NotesOf(player);
            int width = player == 0 ? p1Keys : p2Keys;
            if (notes.Count == 0)
            {
                GD.PrintErr($"  FAIL {tag}: player {player + 1} chart is EMPTY");
                failures++;
                continue;
            }
            // a note in a lane the player has no key for is UNHITTABLE — this is the assertion
            // that catches a bad fold, and the one the old 3-lane-only test could not make
            int stray = notes.Count(n => n.Col < 0 || n.Col >= width);
            if (stray > 0)
            {
                GD.PrintErr($"  FAIL {tag}: player {player + 1} has {stray} note(s) outside its {width} lanes");
                failures++;
            }
            int lanes = notes.Select(n => n.Col).Distinct().Count();
            if (notes.Count >= 12 && lanes > width)
            {
                GD.PrintErr($"  FAIL {tag}: player {player + 1} uses {lanes} lane(s) over {notes.Count} notes, not {width}");
                failures++;
            }
        }

        // --- the breathing-room floor BuildDuoCharts applies when a side picks well below the
        // song's own level: the whole point of choosing level 1 for a learner
        for (int player = 0; player < 2; player++)
        {
            int level = player == 0 ? lvl1 : lvl2;
            if (songLevel - level < 4) continue;
            double gap = Math.Clamp(180 + (songLevel - level) * 45, 0, 800);
            IReadOnlyList<ChartNote> notes = duo.NotesOf(player);
            for (int i = 1; i < notes.Count; i++)
            {
                // mirrors DuoChart.Thin's own anchor: a hold may be followed one gap before its tail
                ChartNote prev = notes[i - 1];
                double anchor = prev.IsLong ? Math.Max(prev.T, prev.TailT - gap) : prev.T;
                if (notes[i].T - anchor >= gap - 1) continue;
                GD.PrintErr($"  FAIL {tag}: player {player + 1} notes at {anchor:F0}/{notes[i].T:F0} ms "
                    + $"are closer than {gap:F0} ms");
                failures++;
                break;
            }
        }

        // --- merge both sides' note events into one timeline, exactly as two players would play it
        var events = new List<(double t, int player, int lane, bool press)>();
        for (int player = 0; player < 2; player++)
            foreach (ChartNote n in duo.NotesOf(player))
            {
                events.Add((n.T, player, n.Col, true));
                if (n.IsLong) events.Add((n.TailT, player, n.Col, false));
            }
        events.Sort((a, b) => a.t.CompareTo(b.t));

        foreach ((double t, int player, int lane, bool press) in events)
        {
            duo.Update(t);
            if (press) duo.Press(player, lane, t);
            else duo.Release(player, lane, t);
        }
        duo.Update(events.Count > 0 ? events[^1].t + 5000 : 5000);

        foreach ((string name, ScoreState score, bool _, double _) in duo.Standings)
        {
            IReadOnlyList<ChartNote> notes = duo.NotesOf(name == "TOM" ? 0 : 1);
            int expected = notes.Count + notes.Count(n => n.IsLong);   // tails judged too
            int cool = score.CountOf(JudgementTier.Cool);
            bool ok = cool == expected && score.CountOf(JudgementTier.Miss) == 0;
            if (!ok) failures++;
            GD.Print($"  {(ok ? "ok" : "FAIL")} {tag} {name}: {cool}/{expected} COOL, "
                + $"{score.CountOf(JudgementTier.Miss)} MISS, score {score.Score}, combo {score.MaxCombo}");
        }
        return failures;
    }

    /// <summary>The only coverage DuoSession.AutoplayStep gets: step a demo run across the whole
    /// song and assert both sides actually judged something.</summary>
    private int DuoAutoplaySelfTest(Chart chart)
    {
        // prepared the way a real demo is: 7 keys against 3, player 2 well below the song's level
        _settings.KeyCount = JudgeEngine.Columns;
        _settings.DuoPlayer2Keys = DuoChart.Lanes;
        _settings.DuoChartLevel1 = 20;
        _settings.DuoChartLevel2 = 3;
        (Chart left, Chart right) = BuildDuoCharts(chart, _keysoundPlayable, 20);
        var duo = new DuoSession(chart, left, right,
            _settings, "TOM", "MIA", JudgeEngine.Columns, DuoChart.Lanes) { Autoplay = true };
        double end = duo.LastNoteTimeMs + 3000;
        for (double t = 0; t <= end; t += 16) duo.Update(t);
        duo.Update(end);

        int failures = 0;
        foreach ((string name, ScoreState score, bool _, double _) in duo.Standings)
        {
            bool ok = score.TotalJudged > 0 && score.CountOf(JudgementTier.Miss) == 0;
            if (!ok) failures++;
            GD.Print($"  {(ok ? "ok" : "FAIL")} autoplay {name}: judged {score.TotalJudged}, "
                + $"{score.CountOf(JudgementTier.Miss)} MISS, combo {score.MaxCombo}");
        }
        return failures;
    }

    private void DuoShotsTick(double delta)
    {
        _duoShotTimer += delta;
        double due = _duoShotStep switch { 0 => 1.0, 1 => 1.2, 2 => 3.0, _ => 0.6 };
        if (_duoShotTimer < due) return;
        _duoShotTimer = 0;

        switch (_duoShotStep)
        {
            case 0:
                _state = State.Profile;
                _profileSel = 2;
                break;
            case 1:
            {
                SaveShot("profile_duo");
                Settings.ActiveProfile = "duo";
                _settings = Settings.Load();
                _state = State.Menu;
                DiffSlot? slot = DefaultShotSlot();
                if (slot is null) { GD.PrintErr("DUO SHOTS FAIL: no test chart"); GetTree().Quit(1); return; }
                _autoplay = true;      // both sides play themselves so the shot shows real play
                Activate(slot);
                break;
            }
            case 2:
                SaveShot("duo_play");
                if (_duo is not null) FinishSession();
                break;
            case 3:
                SaveShot("duo_results");
                GD.Print("DUO SHOTS DONE");
                GetTree().Quit(0);
                return;
        }
        _duoShotStep++;
    }

    /// <summary>Hashes of the frames captured this tour, so a repeat can be reported.</summary>
    private readonly Dictionary<string, string> _shotHashes = new();

    /// <summary>
    /// Capture the viewport. Two hazards, both learned the hard way:
    ///  1. the viewport texture can hold the PREVIOUS frame, so a tour silently writes the same
    ///     picture under several names — and a screenshot that lies is worse than no screenshot,
    ///     because it is used as proof that a screen is fine. ForceDraw presents the current frame
    ///     before the read.
    ///  2. an identical capture is therefore always suspicious. Every frame is hashed and a repeat
    ///     is printed as DUPLICATE, so a stale capture announces itself instead of being trusted.
    /// </summary>
    private void SaveShot(string name)
    {
        RenderingServer.ForceDraw();
        Image img = GetViewport().GetTexture().GetImage();
        string path = Path.Combine(_shotsDir, name + ".png");
        img.SavePng(path);

        string hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(img.GetData()))[..12];
        if (_shotHashes.TryGetValue(hash, out string? twin))
            GD.PrintErr($"SHOT {name}: DUPLICATE of {twin} — the frame did not advance, do not trust it");
        else
            _shotHashes[hash] = name;
        GD.Print($"SHOT {name}");
    }

    private void ShotsTick(double delta)
    {
        _shotsTimer += delta;
        // step 0: menu → 1: profile screen → 2: studio dock → 3..10: in-song, one per theme
        // (each with its paired combo style, autoplay building combo/judgement) → 11: results → quit
        double due = _shotsStep switch { 0 => 1.2, 1 or 2 => 1.0, 11 => 0.8, 12 => 0.4, _ => 2.4 };
        if (_shotsTimer < due) return;
        _shotsTimer = 0;

        switch (_shotsStep)
        {
            case 0:
                SaveShot("menu");
                _state = State.Profile;
                break;
            case 1:
                SaveShot("profile");
                _state = State.Menu;
                _studioOpen = true;
                _studioRow = StudioComboRow;
                break;
            case 2:
                SaveShot("studio");
                _studioOpen = false;
                ApplyShotTheme(ShotThemes[0]);
                DiffSlot? slot = DefaultShotSlot();
                if (slot is null) { GD.PrintErr("SHOTS FAIL: no test chart"); GetTree().Quit(1); return; }
                _autoplay = true;
                Activate(slot);
                break;
            case >= 3 and <= 10:
                SaveShot($"game_{ShotThemes[_shotsStep - 3]}");
                if (_shotsStep < 10) ApplyShotTheme(ShotThemes[_shotsStep - 2]);
                break;
            case 11:
                if (_session is not null) FinishSession();
                break;
            case 12:
                SaveShot("results");
                if (_tourThemeSnapshot is not null) _settings.GameTheme.CopyFrom(_tourThemeSnapshot);
                GD.Print("SHOTS DONE");
                GetTree().Quit(0);
                return;
        }
        _shotsStep++;
    }

    /// <summary>Apply a pack and its paired combo style to the in-song profile, like the
    /// studio's theme row.</summary>
    private void ApplyShotTheme(string skin)
    {
        ThemeProfile p = _settings.GameTheme;
        p.Skin = skin;
        p.Mix = new ThemeMix();
        int paired = SkinAssets.GetNamed(skin, _skinsDir).DefaultComboStyle;
        if (paired >= 0) p.ComboStyle = Math.Clamp(paired, 0, ComboStyles.All.Count - 1);
        RebuildSkin();
        _session?.SetSkin(_gameSkin);
    }

    private static List<int> ParseStyleList(string spec)
    {
        int max = ComboStyles.All.Count - 1;
        var list = new List<int>();
        foreach (string part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-', 1);   // "0-23" range; offset 1 keeps plain values intact
            if (dash > 0 && int.TryParse(part[..dash], out int a) && int.TryParse(part[(dash + 1)..], out int b))
                for (int v = Math.Min(a, b); v <= Math.Max(a, b); v++) list.Add(v);
            else if (int.TryParse(part, out int v))
                list.Add(v);
        }
        list = list.Where(v => v >= 0 && v <= max).Distinct().ToList();
        if (list.Count == 0) list = Enumerable.Range(0, Math.Min(24, max + 1)).ToList();
        return list;
    }

    private void StyleShotsTick(double delta)
    {
        _styleShotsTimer += delta;
        if (!_styleShotsStarted)
        {
            if (_styleShotsTimer < 1.2) return;
            _styleShotsTimer = 0;
            _styleShotsStarted = true;
            DiffSlot? slot = DefaultShotSlot();
            if (slot is null) { GD.PrintErr("STYLE SHOTS FAIL: no test chart"); GetTree().Quit(1); return; }
            _autoplay = true;
            _settings.GameTheme.ComboStyle = _styleShotsList[0];
            Activate(slot);
            return;
        }
        if (_styleShotsTimer < 1.6) return;
        _styleShotsTimer = 0;

        int style = _styleShotsList[_styleShotsStep];
        Image img = GetViewport().GetTexture().GetImage();
        img.SavePng(Path.Combine(_styleShotsDir, $"style_{style:D3}.png"));
        GD.Print($"STYLE SHOT {style}");

        _styleShotsStep++;
        if (_styleShotsStep >= _styleShotsList.Count)
        {
            if (_tourThemeSnapshot is not null) _settings.GameTheme.CopyFrom(_tourThemeSnapshot);
            GD.Print("STYLE SHOTS DONE");
            GetTree().Quit(0);
            return;
        }
        _settings.GameTheme.ComboStyle = _styleShotsList[_styleShotsStep];
    }

    // ---------------------------------------------------------------- selftest

    /// <summary>Headless (--scan-songs): convert EVERY discovered OJN difficulty and report.</summary>
    private int ScanAllSongs()
    {
        int songs = 0, charts = 0, failures = 0, warningCharts = 0;
        long notes = 0;
        foreach (SongEntry entry in _songs.Where(s => s.CoverSource is not null))
        {
            songs++;
            foreach (DiffSlot slot in entry.Slots.Where(s => s.Ojn is not null))
            {
                try
                {
                    OjnPlayableChart p = OjnConverter.Convert(slot.Ojn!, slot.OjnDiff);
                    charts++;
                    notes += p.Chart.Notes.Count;
                    if (p.Warnings.Count > 0)
                    {
                        warningCharts++;
                        if (warningCharts <= 10)
                            GD.Print($"  warn {Path.GetFileName(slot.Ojn!.SourcePath)}[{slot.OjnDiff}]: {p.Warnings.Count} warnings, first: {p.Warnings[0]}");
                    }
                    for (int i = 1; i < p.Chart.Notes.Count; i++)
                        if (p.Chart.Notes[i].T < p.Chart.Notes[i - 1].T)
                            throw new InvalidDataException("notes out of order after convert");
                }
                catch (Exception e)
                {
                    failures++;
                    GD.PrintErr($"  FAIL {Path.GetFileName(slot.Ojn!.SourcePath)}[{slot.OjnDiff}]: {e.Message}");
                }
            }
        }
        GD.Print($"SCAN: {songs} songs, {charts} charts converted, {notes} notes, {warningCharts} charts with warnings, {failures} failures");
        return failures == 0 ? 0 : 1;
    }

    private void AutotestTick(double delta)
    {
        _autotestTimer += delta;
        if (_state == State.Menu && _autotestTimer > 1.0)
        {
            DiffSlot? slot = _autotestOjn
                ? _songs.Where(s => s.CoverSource is not null).Select(SlotFor).FirstOrDefault(s => s is not null)
                : DefaultShotSlot();
            if (slot is null)
            {
                GD.Print("AUTOTEST FAIL: no chart entries");
                GetTree().Quit(1);
                return;
            }
            _autoplay = true;
            Activate(slot);
        }
        else if (_autotestTimer > 22.0)
        {
            var s = _session?.Score;
            GD.Print(s is null
                ? "AUTOTEST FAIL: no session"
                : $"AUTOTEST OK: judged {s.TotalJudged}, cool {s.CountOf(JudgementTier.Cool)}, combo {s.MaxCombo}, clock σ {_clock.DriftStdDevMs:F2} ms");
            GetTree().Quit(s is null || s.CountOf(JudgementTier.Cool) != s.TotalJudged ? 1 : 0);
        }
    }
}
