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

        // _tourActive stays ON: _Ready armed it for the whole --autotest family, and the quit
        // path flushes deferred saves — clearing it here is how a self-test writes to disk
        GD.Print(failures == 0 ? "DUO SELFTEST OK" : $"DUO SELFTEST: {failures} check(s) failed");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Why --autotest-input cannot run against this machine's music library, or null
    /// when it can: songDirs (o2tom_library.json) must name at least one folder, every folder
    /// must exist, and the menu built from them must hold at least one O2Jam song.</summary>
    private string? InputSelfTestLibraryProblem()
    {
        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        List<string> dirs = _settings.SongDirs;
        if (dirs.Count == 0)
            return $"music library not configured (songDirs is empty in {ProjectSettings.GlobalizePath("user://o2tom_library.json")})";
        string? absent = dirs.FirstOrDefault(d => !Directory.Exists(d));
        if (absent is not null) return $"music library not found at {absent}";
        BuildMenu(landOnLastSong: false);
        bool anySong = _songs.Any(s => s.CoverSource is OjnHeader h && dirs.Any(d =>
            Path.GetFullPath(h.SourcePath).StartsWith(Path.GetFullPath(d), StringComparison.OrdinalIgnoreCase)));
        return anySong ? null : $"music library at {string.Join(", ", dirs)} has no .ojn songs";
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
            // Unicode has to be filled for DIGITS as well as letters: CharFromKey reads it, so a
            // test that pressed 2 and 7 typed nothing at all — every numeric entry box in the game
            // (custom level, the duo level boxes) was untestable and looked untested-but-fine.
            long unicode = 0;
            if (!ctrl)
            {
                if (code >= Key.A && code <= Key.Z) unicode = 'a' + (code - Key.A);
                else if (code >= Key.Key0 && code <= Key.Key9) unicode = '0' + (code - Key.Key0);
                else if (code >= Key.Kp0 && code <= Key.Kp9) unicode = '0' + (code - Key.Kp0);
            }
            _UnhandledInput(new InputEventKey
            {
                Pressed = true, Keycode = code, CtrlPressed = ctrl, ShiftPressed = shift,
                Unicode = unicode,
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

        // ---- precondition: the music library. Several checks below (C on Mia's list, the
        // CUSTOM tab's level box) only mean something on O2Jam rows, and without the library
        // the menu is the repo's handful of charts, so "[mia] C opens custom level" failed on
        // a non-O2Jam row and looked like a broken handler. Say what is actually missing.
        string? libraryProblem = InputSelfTestLibraryProblem();
        if (libraryProblem is not null)
        {
            GD.PrintErr($"INPUT SELFTEST FAIL: {libraryProblem}: autotest-input needs it");
            return 1;
        }

        foreach (string profile in new[] { "tom", "duo", "mia" })
        {
            Settings.ActiveProfile = profile;
            _settings = Settings.Load();
            BuildMenu(landOnLastSong: false);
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
        BuildMenu(landOnLastSong: false);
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
            // ...but the RUN stays practice. Sliding back to 1.00× before the final note used to
            // launder a slowed run into a full-rate record, eligible for NEW BEST and for the bar
            // every later full-speed attempt is measured against.
            Check($"the run is still practice after the dial goes back ({_runRate:0.00}×)",
                Math.Abs(_runRate - 0.75) < 0.001);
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
            Check($"playing runs uncapped ({Engine.MaxFps} fps)", Engine.MaxFps == 1000);
            Press(Key.Ctrl);
            Check("Ctrl pauses", _pause == PauseState.Paused);
            // a paused screen cannot change, so it must not be redrawn at the in-song rate. This
            // pinned a core and heated the laptop for as long as a pause lasted.
            Check($"a paused song drops to the idle cap ({Engine.MaxFps} fps)", Engine.MaxFps == 60);
            _pause = PauseState.Countdown;
            Check($"the countdown is back at full rate before the clock resumes ({Engine.MaxFps} fps)",
                Engine.MaxFps == 1000);
            _pause = PauseState.Paused;
            Press(Key.Down);
            Check("volume still adjustable while paused", _settings.MasterVolume < 0.2 + 0.001);

            // ---- section loop (A–B). L is a LANE key at 6 and 7 wide, so the whole feature
            // hangs on it being bound ONLY while paused, and on a lap never reaching the history
            {
                var loopChart = new Chart();
                loopChart.Timing.BpmMap.Add(new BpmPoint { TimeMs = 0, Bpm = 120 });
                for (int i = 0; i < 60; i++)
                    loopChart.Notes.Add(new ChartNote { T = 1000 + i * 250, Col = i % 7 });
                FreeKeysoundBank();
                _keysoundBank = KeysoundBank.FromSamples(new Dictionary<int, OjmSample>());
                AddChild(_keysoundBank);
                _keysoundPlayable = new OjnPlayableChart
                {
                    Chart = loopChart,
                    NoteSounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance),
                    Bgm = new List<BgmEvent>(),
                    Warnings = new List<string>(),
                };
                _loopFrom = _loopTo = -1;
                _looping = false;
                _settings.AudioOffsetMs = 0;
                // no slot, so leaving a drill rebuilds from the resident keysound chart rather
                // than reaching for a file on disk — the same branch a library song takes
                _currentSlot = null;

                var playhead = new MonoClock();
                playhead.StartAt(4000);
                _clock = playhead;
                _state = State.Playing;
                _pause = PauseState.Paused;

                Press(Key.L);
                Check($"L while paused marks the loop start ({_loopFrom:F0} ms)",
                    _loopFrom > 3900 && _loopFrom < 4200 && !_looping);

                playhead.StartAt(9000);
                Press(Key.L);
                Check($"a second L closes the loop and starts a lap ({_loopFrom:F0}–{_loopTo:F0} ms)",
                    _loopTo > 8900 && _looping && _state == State.Playing && _pause == PauseState.None);
                Check("the lap enters BEFORE the section, not on top of it",
                    _clock.CurrentMs < _loopFrom && _clock.CurrentMs > _loopFrom - 6000);
                Check("the lap is not a run — nothing of it can reach the history file", _runSaved);
                int lapNotes = _session?.Engine.AllNotes.Count ?? -1;
                Check($"the lap plays only the section ({lapNotes} of 60 notes)",
                    lapNotes > 0 && lapNotes < 60);

                // the loop keys live on the pause overlay — a lap is unpaused, so clearing one
                // means pausing first, exactly as marking it did
                _pause = PauseState.Paused;
                Press(Key.L, shift: true);
                Check("Shift+L clears the loop", _loopFrom < 0 && _loopTo < 0 && !_looping);
                // and gives back the WHOLE song. Clearing used to drop the marks and leave the
                // slice playing, so the chart ended at the section boundary seconds later.
                Check($"clearing a lap restores the full chart ({_session?.Engine.AllNotes.Count ?? -1} notes)",
                    _session?.Engine.AllNotes.Count == 60);

                // a half-set mark belongs to the song it was made in: starting a new one drops it,
                // and a second L behind the start re-marks the start instead of refusing forever
                _loopFrom = _loopTo = -1;
                _pause = PauseState.Paused;
                playhead = new MonoClock();
                playhead.StartAt(9000);
                _clock = playhead;
                Press(Key.L);
                playhead.StartAt(2000);
                Press(Key.L);
                Check($"a second mark behind the start becomes the new start ({_loopFrom:F0} ms)",
                    _loopFrom > 1900 && _loopFrom < 2200 && _loopTo < 0 && !_looping);

                // and with no keysound song resident there is nothing to slice: it must say so
                // rather than half-arm a loop that can never lap
                _keysoundPlayable = null;
                _loopFrom = _loopTo = -1;
                _pause = PauseState.Paused;
                Press(Key.L);
                Check("L does nothing on a song that cannot be sliced", _loopFrom < 0);

                FreeKeysoundBank();
                _keysoundPlayable = null;
            }

            _pause = PauseState.None;
            _session = null; _duo = null; _state = State.Menu;
        }

        // ---- the practice rate does not follow you to the next song, or to the next player ----
        // It is documented as surviving a RESTART of the same song and dying with the app. In fact
        // it survived the song and the player: a chart left at 0.60× latched whatever was started
        // next as practice from note one — barred from the personal best by AtFullRate, with
        // nothing on the menu to say why, so the first evidence was the results screen calling a
        // full-speed run practice. Both resets are tested through the real code path.
        {
            _rate = 0.60;
            _currentSlot = null;    // "the chart on screen is not the one being started"
            Activate(new DiffSlot { SongTitle = "rate leak", DiffName = "HX" });
            Check($"the practice rate does not follow you into the next song ({_rate:0.00}×)",
                Math.Abs(_rate - 1.0) < 0.001);

            _rate = 0.60;
            SelectProfile(Settings.ActiveProfile);
            Check($"nor across a profile switch ({_rate:0.00}×)", Math.Abs(_rate - 1.0) < 0.001);

            _currentSlot = null;
            _session = null; _duo = null; _pause = PauseState.None; _state = State.Menu;
        }

        // ---- the song list opens where you left off, and stops re-staggering as you type ----
        {
            Settings.ActiveProfile = "tom";
            _settings = Settings.Load();
            _searchMode = false; _searchQuery = ""; _favoritesOnly = false; _genreFilter = "";
            BuildMenu(landOnLastSong: false);

            // any real chart in the library, whatever this machine happens to hold
            (SongEntry entry, DiffSlot slot)? lastSong = _songs
                .SelectMany(e => e.Slots.Select(s => (entry: e, slot: s)))
                .Where(p => Array.IndexOf(DiffNames, p.slot.DiffName) >= 0)
                .Select(p => ((SongEntry, DiffSlot)?)p)
                .FirstOrDefault();
            if (lastSong is null) Check("the last-played landing has a chart to land on", false);
            else
            {
                string diff = lastSong.Value.slot.DiffName;
                _settings.LastSong = $"{lastSong.Value.slot.SongTitle}|{diff}";
                _diffFilter = (Array.IndexOf(DiffNames, diff) + 1) % TabCount;   // stand elsewhere
                _menuIndex = 0;
                BuildMenu();
                // by title, not by reference: BuildMenu rebuilds _songs from disk, so every
                // SongEntry captured before it is a different object afterwards
                string wanted = lastSong.Value.entry.Title;
                Check($"the list opens on the song you last played ({wanted})",
                    _menuIndex >= 0 && _menuIndex < _filtered.Count && _filtered[_menuIndex].Title == wanted);
                // the tab decides which chart Enter hands over: a right row on the wrong tab
                // silently starts a different difficulty
                Check($"and on the tab that plays that chart ({diff})",
                    _diffFilter == Array.IndexOf(DiffNames, diff));

                _settings.LastSong = "a song that is not in this library|HX";
                _menuIndex = 3;
                BuildMenu();
                Check("a song that has been removed lands somewhere valid",
                    _menuIndex >= 0 && _menuIndex < Math.Max(1, _filtered.Count));
                _settings.LastSong = "junk with no bar";
                BuildMenu();
                Check("a malformed last-song entry cannot throw", _filtered.Count >= 0);
                _settings.LastSong = "";
                _menuIndex = Math.Min(4, Math.Max(0, _filtered.Count - 1));
                int parked = _menuIndex;
                BuildMenu();
                Check("with no last song the cursor is left where it was", _menuIndex == parked);

                _state = State.Menu;
                _menuIndex = Math.Min(5, Math.Max(0, _filtered.Count - 1));
                int wasAt = _menuIndex;
                Press(Key.F5);
                Check("F5 rescans without teleporting the cursor", _menuIndex == wasAt);
            }

            // the stagger anchor is the observable: re-anchoring on every keystroke restarted a
            // 24-row animation per character typed
            _state = State.Menu; _searchMode = false; _searchQuery = "";
            Press(Key.F, ctrl: true);
            _menuAnimStart = 1;
            Press(Key.A);
            Check("typing in search does not restart the row stagger", _menuAnimStart == 1);
            Press(Key.Backspace);
            Check("Backspace does not restart it either", _menuAnimStart == 1);
            Press(Key.F, ctrl: true);
            Check("nor does Ctrl+F starting the search over", _menuAnimStart == 1);
            Press(Key.Escape);
            // and the anchor must still EXIST — this is what stops the fix being "delete it"
            Check("leaving search does re-stagger, because the whole list changed",
                _menuAnimStart != 1);

            // the two regressions this list has already suffered, pinned now that ApplyFilter
            // takes a parameter
            Press(Key.F, ctrl: true); Press(Key.A);
            Check("a typed character still filters the list",
                _filtered.All(s => s.Title.Contains("a", StringComparison.OrdinalIgnoreCase)
                    || s.Artist.Contains("a", StringComparison.OrdinalIgnoreCase)));
            Press(Key.Escape);
            int wasSort = _sortMode;
            Press(Key.O);
            Check("O still cycles the sort", _sortMode != wasSort);
            int wasTab = _diffFilter;
            Press(Key.Right);
            Check("→ still moves the difficulty tab", _diffFilter != wasTab);
        }

        // ---- the CUSTOM tab ASKS for a level. It used to start straight away at whatever −/=
        // had been nudged to, which unnudged is the song's own hardest chart: you picked CUSTOM
        // and you got HARD, with the only control hidden in a footer hint ----
        {
            Settings.ActiveProfile = "tom";
            _settings = Settings.Load();
            _searchMode = false; _searchQuery = ""; _favoritesOnly = false; _genreFilter = "";
            _customMode = false; _customTabLevel = -1;
            BuildMenu(landOnLastSong: false);
            _state = State.Menu;

            // land on a song the remixer can actually work on — the tab plays the rest as written
            int ojnRow = _filtered.FindIndex(e => e.Slots.Any(sl => sl.Ojn is not null));
            if (ojnRow < 0) Check("the custom tab has an O2Jam song to ask about", false);
            else
            {
                _menuIndex = ojnRow;
                _diffFilter = CustomTab;
                int hardest = (int)Math.Round(_filtered[ojnRow].Slots.Max(sl => sl.Level));

                Press(Key.Enter);
                Check("Enter on the CUSTOM tab asks for a level instead of starting",
                    _customMode && _state == State.Menu);
                Check($"the box opens on the song's hardest chart ({_customInput} of {hardest})",
                    _customInput == hardest.ToString());

                // typing replaces it, and Enter is what starts the song
                Press(Key.Backspace); Press(Key.Backspace);
                Press(Key.Key2); Press(Key.Key7);
                Check("digits type into the box", _customInput == "27");
                Press(Key.Escape);
                Check("Escape backs out without starting", !_customMode && _state == State.Menu);

                // and the tab must not have silently kept the abandoned number
                Check("a cancelled box changes nothing", _customTabLevel == -1);

                // the MOUSE must agree with the keyboard — clicking the selected row is the
                // other way to start a song, and the two used to be one line apart
                _selectedRowRect = new Rect2();
                _Draw();
                if (_selectedRowRect.Size.X <= 0)
                    GD.Print("  (headless: no row rect, mouse half of the custom check skipped)");
                else
                {
                    Click(_selectedRowRect.GetCenter());
                    Check("clicking the selected row asks too, exactly as Enter does", _customMode);
                }
                _customMode = false;
                _diffFilter = 2;
            }
        }

        // ---- Mia's list is hers: no dev charts, and the songs she has played sit at the top ----
        {
            Settings.ActiveProfile = "mia";
            _settings = Settings.Load();
            _searchMode = false; _searchQuery = ""; _favoritesOnly = false; _genreFilter = "";
            BuildMenu(landOnLastSong: false);

            Check("[mia] no training drill is in her list",
                !_filtered.Any(s => s.Title.StartsWith("[TRAINING] ", StringComparison.Ordinal)));

            if (_filtered.Count < 2) Check("[mia] her list has songs to shelve", false);
            else
            {
                SongEntry pick = _filtered[^1];      // something at the very BOTTOM today
                _bests[pick.Slots[0].KeyAt(_settings.Keys)] =
                    new BestStats { Plays = 1, BestAcc = 0.9, LastPlayed = DateTime.Now };
                ApplyFilter();
                Check("[mia] a song she has played moves to the top of her list",
                    _filtered.Count > 0 && _filtered[0] == pick && _kidShelf == 1);

                SongEntry starred = _filtered[^1];
                _settings.Favorites.Add(starred.FavouriteKey);
                RefreshFavourites();
                ApplyFilter();
                Check("[mia] a star alone is enough to shelve a song", _kidShelf == 2);

                _searchQuery = "a";
                ApplyFilter();
                Check("[mia] a search is not re-partitioned under her", _kidShelf == 0);

                // the suite reuses this settings object — put her library back
                _searchQuery = "";
                _settings.Favorites.Remove(starred.FavouriteKey);
                RefreshFavourites();
                _bests.Remove(pick.Slots[0].KeyAt(_settings.Keys));
                ApplyFilter();
            }
        }

        // ---- the results screen's two derivations, driven directly. Both are pure functions of
        // a finished run, which is exactly why they can be asserted without a session at all ----
        {
            static ScoreState Run(int cools, int goods = 0)
            {
                var s = new ScoreState();
                for (int i = 0; i < cools; i++) s.Apply(JudgementTier.Cool);
                for (int i = 0; i < goods; i++) s.Apply(JudgementTier.Good);
                return s;
            }
            var rec = new HitRecorder();
            ResultsDerived D(ScoreState s, RunSummary? prev = null, bool best = false,
                bool auto = false, double rate = 1.0)
                => BuildResultsDerived(s, rec, 1000, prev, best, auto, rate);

            ScoreState clean = Run(50, 10);
            Check($"a clean run is a full combo ({clean.MaxCombo} of {clean.TotalJudged})",
                D(clean).FullCombo && clean.MaxCombo == clean.TotalJudged);

            ScoreState missed = Run(50, 10);
            missed.Apply(JudgementTier.Miss);
            Check("one miss ends the full combo", !D(missed).FullCombo);

            ScoreState badEarly = Run(5);          // fewer than PillCoolStreak cools = no pill yet
            badEarly.Apply(JudgementTier.Bad);
            Check("an unpilled BAD ends the full combo", !D(badEarly).FullCombo);

            // the identity MaxCombo == TotalJudged only holds because BOTH sides count the
            // EFFECTIVE tier — a pill converts a BAD to a GOOD before the combo update. If
            // anyone changes which counter the pill path increments, this is what fails.
            ScoreState pilled = Run(ScoreState.PillCoolStreak);
            JudgementTier converted = pilled.Apply(JudgementTier.Bad);
            for (int i = 0; i < 5; i++) pilled.Apply(JudgementTier.Cool);
            Check($"a pill-converted BAD ({converted}) keeps the full combo", D(pilled).FullCombo);

            Check("a run with nothing judged is not a full combo", !D(new ScoreState()).FullCombo);

            Check("autoplay claims nothing about the record", D(clean, auto: true).Verdict.Length == 0);

            var prevBest = new RunSummary
            { Title = "Song", Difficulty = "HX", Cool = 40, Good = 20, Miss = 6, Score = 1000, PlayedAt = "2026-08-01T12:00:00" };
            string practice = D(clean, prevBest, best: false, rate: 0.75).Verdict;
            Check($"a practice-rate run is not measured against the record (\"{practice}\")",
                practice.Contains("practice") && !practice.Contains("NEW BEST"));

            Check("a chart with no history says so",
                D(clean).Verdict.Contains("first", StringComparison.OrdinalIgnoreCase));

            ResultsDerived beaten = D(clean, prevBest, best: true);
            Check($"a personal best says by HOW MUCH (\"{beaten.Verdict}\")",
                beaten.VerdictIsBest && beaten.Verdict.Contains('+'));

            ScoreState worse = Run(20, 20);
            worse.Apply(JudgementTier.Miss);
            ResultsDerived shortOf = D(worse, prevBest);
            Check($"a run short of the record still gets the gap (\"{shortOf.Verdict}\")",
                !shortOf.VerdictIsBest && shortOf.Verdict.Length > 0);

            // this used to be sliced [..10] unconditionally inside _Draw, where an exception is
            // a black screen rather than a stack trace
            var truncated = new RunSummary { Title = "Song", PlayedAt = "2026", Cool = 1, Score = 1 };
            bool survived = true;
            try { D(clean, truncated); } catch { survived = false; }
            Check("a truncated timestamp in the history cannot take the screen down", survived);

            // the reveal has to BE a reveal: nothing later than the first step may be on screen
            // in the entry frame, and everything must be up once the screen has settled
            _resultsShownAt = Time.GetTicksMsec();
            Check($"the results reveal is staged, not instant (step 6 = {Seq(6):F2})",
                Seq(0) >= Seq(6) && Seq(6) == 0f);
            _resultsShownAt = Time.GetTicksMsec() - 2000;
            Check("and it finishes revealing", Seq(6) == 1f);
        }

        // ---- the screens the test never opened. Only Menu and Playing were ever entered, so
        // ProfileInput, OptionsInput, StudioInput and DuoLevelInput had no coverage at all.
        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        BuildMenu(landOnLastSong: false);
        _state = State.Options;
        _optionsRow = Math.Max(0, Array.IndexOf(ActiveOptionRows, "Hi-speed"));
        double hiSpeed = _settings.HiSpeed;
        Press(Key.Right);
        Check("settings ←→ changes a value", Math.Abs(_settings.HiSpeed - hiSpeed) > 0.001);
        Press(Key.Left);
        Press(Key.Escape);
        Check("settings Escape closes the screen", _state == State.Menu);

        // ---- every Theme Studio row must move something the GAME reads. Four of them used to
        // write MenuTheme from this screen — a field the menu barely reads and the notechart
        // never does — so the dock's number changed and nothing else in the game did ----
        _studioOpen = true;
        ThemeProfile edited = _settings.GameTheme;
        ThemeProfile untouched = _settings.MenuTheme;
        var themeWas = new ThemeProfile();
        themeWas.CopyFrom(edited);
        // (row 0 is the style list and row 7+ are actions; 1-6 are the value sliders)
        (int row, string name, Func<double> read)[] sliders =
        {
            (1, "combo size", () => edited.ComboScale),
            (2, "combo opacity", () => edited.ComboOpacity),
            (3, "combo position", () => edited.ComboY),
            (4, "judgement position", () => edited.JudgeY),
            (5, "judgement size", () => edited.JudgeScale),
            (6, "HUD scale", () => edited.HudScale),
        };
        foreach ((int row, string name, Func<double> read) in sliders)
        {
            _studioRow = row;
            double was = read();
            Press(Key.Right);
            if (Math.Abs(read() - was) < 0.0001) Press(Key.Left);   // already at the top of its range
            Check($"theme studio: {name} moves the theme the game reads",
                Math.Abs(read() - was) > 0.0001);
        }
        Check("and the menu theme is not what the studio is writing to",
            ReferenceEquals(ActiveProfile(), _settings.GameTheme)
                && !ReferenceEquals(ActiveProfile(), untouched));
        edited.CopyFrom(themeWas);   // the suite reuses this settings object
        Press(Key.Escape);
        Check("theme studio Escape closes the dock", !_studioOpen);

        // and so does walking out of the menu with it open. The dock is drawn only over the menu
        // and the song, but the flag used to survive into the stats screen, where an invisible
        // dock ate the wheel AND the arrows — the chart table could not be scrolled at all.
        _state = State.Menu;
        _studioOpen = true;
        Press(Key.T);
        Check("leaving the song list closes the studio with it", !_studioOpen && _state == State.Stats);
        // and even if the flag were somehow set on this screen, the dock branch is scoped to the
        // states that draw it — asserted directly, because the scroll itself has nothing to move
        // on a fresh profile and would pass without proving anything
        _studioOpen = true;
        int studioRowWas = _studioRow;
        WheelScroll(+1);
        Check("a dock flag on the stats screen no longer owns the wheel", _studioRow == studioRowWas);
        _studioOpen = false;
        _state = State.Menu;

        // T and F1 stood the dock down by hand; F8 into the wizard and the end of a song into
        // Results did not, and on those two screens the flag is invisible AND unreachable (Results
        // ignores F2 entirely) — so it reappeared over the menu, blanking the header buttons and
        // eating the next Esc. It is the _state setter's job now, so no future exit can forget.
        foreach (State leaves in new[] { State.Wizard, State.Results, State.Options, State.Profile })
        {
            _studioOpen = true;
            _state = leaves;
            Check($"the dock cannot outlive the menu into {leaves}", !_studioOpen);
        }
        _studioOpen = true;
        _state = State.Playing;
        Check("but it survives menu → song, which is the point of an in-song dock", _studioOpen);
        _studioOpen = false;
        _state = State.Menu;

        // Text entry outranks the dock. The dock refused to OPEN over a live search field, but an
        // already-open dock outranked everything on the dispatch — so opening search over it (the
        // dock declines `/`) put the player in a visibly focused text box whose Enter was swallowed
        // by the dock and routed to its action row: a factory reset of the theme, or a preset
        // overwritten, saved to disk before the key came back up.
        _studioOpen = true;
        _searchMode = true;
        _searchQuery = "";
        int rowBefore = _studioRow;
        Press(Key.Down);
        Press(Key.Enter);
        Check("a live search field outranks the theme studio",
            _studioRow == rowBefore && _searchQuery.Length == 0);
        _studioOpen = false;
        _searchMode = false; _searchQuery = "";
        ApplyFilter();

        Settings.ActiveProfile = "duo";
        _settings = Settings.Load();
        BuildMenu(landOnLastSong: false);
        _state = State.Menu;

        // the duo SETTINGS screen already drops the two rows a race ignores (d6057e9); the song
        // list was still offering both as bare-letter shortcuts, and the footer still named their
        // keys. A race is always practice-gauge and never endless, so both had to go here too.
        _endless = false;
        string gaugeWas = _settings.GaugeMode;
        Press(Key.E);
        Press(Key.G);
        Check("[duo] the song list drops the two switches a race ignores",
            !_endless && _settings.GaugeMode == gaugeWas);
        Check("[duo] and the footer no longer names their keys",
            !FooterModes().Any(r => r.Item1 is "E" or "G"));

        if (DefaultShotSlot() is { } duoSlot)
        {
            // captured BEFORE the open, not after: opening the box is itself a write (it re-seeds
            // player 1 from the song and CLAMPS player 2 into range), and that write has to come
            // back off on cancel too. Taking the baseline after the open is what let a cancelled
            // visit to an easy song ratchet player 2's difficulty down for good — the clamp is
            // one-way, so nothing ever put it back.
            var before = (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                _settings.KeyCount, _settings.DuoPlayer2Keys);
            OpenDuoLevels(duoSlot);
            Check("the duo level screen opens", _duoLevelOpen);
            var opened = (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                _settings.KeyCount, _settings.DuoPlayer2Keys);
            Press(Key.Right);
            Check("duo level screen ←→ changes a value",
                (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                    _settings.KeyCount, _settings.DuoPlayer2Keys) != opened);
            _duoLevelSide = 0;
            Press(Key.Kp6);
            Check("duo level screen: the numpad edits player 2's box", _duoLevelSide == 1);
            // player 2's numpad moves player 2's OWN field cursor. One shared cursor meant her
            // numpad edited whatever field player 1 had selected — with the box opening on
            // DIFFICULTY, numpad 4/6 silently changed her level instead of her key count.
            Check("duo level screen: each side keeps its own field cursor",
                _duoLevelField.Length == 2 && _duoLevelField[1] == _duoLevelField[_duoLevelSide]);
            Press(Key.Escape);
            Check("duo level screen Escape restores what it changed",
                (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
                    _settings.KeyCount, _settings.DuoPlayer2Keys) == before);
            Check("duo level screen Escape closes it", !_duoLevelOpen);
            // and a cancelled visit leaves no seed mark behind, or the next open of the same song
            // would skip the re-seed and inherit the values the cancel just undid
            Check("a cancelled duo level screen re-seeds next time", _duoLevelSeededFor.Length == 0);

            // the box is modal to the MOUSE and was modal to the keyboard for exactly the nine
            // keys DuoLevelInput handles; everything else fell through to the song list behind it.
            // P was the damaging one — it opened the picker with the box still armed, and closing
            // the box afterwards wrote the DUO profile's key widths into the selected player's file.
            OpenDuoLevels(duoSlot);
            State stateWas = _state;
            foreach (Key leak in new[] { Key.P, Key.T, Key.F1, Key.C, Key.V, Key.O, Key.F5 })
                Press(leak);
            Check("no menu hotkey leaks through the duo level box",
                _state == stateWas && _duoLevelOpen && !_customMode && !_studioOpen);
            Press(Key.Escape);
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
            // and no profile is offered a switch its own mode ignores: a race is always on the
            // practice gauge and never endless, so those two rows moved and changed nothing
            if (profile == "duo")
                Check("[duo] the settings list drops the rows a race ignores",
                    Array.IndexOf(ActiveOptionRows, "Gauge mode") < 0
                        && Array.IndexOf(ActiveOptionRows, "Endless mode") < 0);
            Press(Key.Escape);
        }

        // ---- the MOUSE. Headless has no renderer, so the hit rects only exist if the draw
        // actually ran; the checks are skipped out loud rather than failing on a dummy viewport.
        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        BuildMenu(landOnLastSong: false);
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

        // ---- the BOOT gate, where _settings is a placeholder and no profile is loaded yet.
        // ProfileKeys/SetKeysForProfile both special-case "the active profile", and at the gate
        // that is still the static default — so the card read the placeholder and ↑/↓ saved it
        // back over a real player's file, taking the shared calibration with it ----
        {
            bool wasChosen = _profileChosen;
            Settings settingsWas = _settings;
            string activeWas = Settings.ActiveProfile;

            int onDisk = 7;
            try
            {
                string p = ProfileSettingsPath("tom");
                if (File.Exists(p))
                {
                    Settings? s = System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(p));
                    if (s is not null && s.KeyCount > 0) onDisk = Math.Clamp(s.KeyCount, 3, 7);
                }
            }
            catch { /* unreadable file: the default is what the card would show anyway */ }

            _profileChosen = false;
            Settings.ActiveProfile = "tom";
            // a placeholder holding a width Tom's file does NOT have, so reading the wrong one
            // is visible rather than a coincidence
            _settings = new Settings { KeyCount = onDisk == 7 ? 3 : 7 };
            _profileKeys.Clear();
            Check($"the boot gate reads each profile's width from its own file ({onDisk} keys)",
                PickerKeys("tom").keys == onDisk);

            _profileChosen = wasChosen;
            _settings = settingsWas;
            Settings.ActiveProfile = activeWas;
            _profileKeys.Clear();
        }

        // (_tourActive stays ON here too — the gate test's Activate() records a LastSong and
        // sets _settingsDirty, and with the flag down the exit flush would write the built-in
        // test chart into Tom's real settings file. That is D3 finding 2, and it happened.)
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

                // Esc at the gate means BACK — that is what the gate's own hint says. It used to
                // fall into the Escape ladder's `default` arm and degrade the gate into an ordinary
                // pause on a race whose clock had never started; the pause card's "Enter — end
                // song" then banked a 0–0 draw into the permanent head-to-head record.
                _pause = PauseState.Ready;
                _readyP1 = _readyP2 = false;
                long racesBefore = DuoRaces().Count;
                Press(Key.Escape);
                Check("Esc at the ready gate goes back to the song list, not to a pause",
                    _state == State.Menu && _pause == PauseState.None && _duo is null);
                InvalidateDuoHistory();
                Check($"and no phantom race was recorded ({racesBefore} races)",
                    DuoRaces().Count == racesBefore);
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
        // step 3 fires ~120 ms after the run ends, while the results reveal is still staging:
        // the settled shot at step 4 cannot tell a staged screen from a static one, and a
        // duplicate hash between the two is exactly how a broken sequence announces itself
        double due = _duoShotStep switch { 0 => 1.0, 1 => 1.2, 2 => 3.0, 3 => 0.12, _ => 3.0 };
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
                SaveShot("duo_results_early");
                break;
            case 4:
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
        // step 0: menu → 1: profile screen → 2: custom-level box → 3: studio dock → 4..11: in-song,
        // one per theme (each with its paired combo style, autoplay building combo/judgement) →
        // 12: finish → 13: results → 14: hand-played results → quit. Every step needs a case:
        // a gap shifts every later label by one, and the DUPLICATE check cannot see it.
        double due = _shotsStep switch { 0 => 1.2, 1 or 2 or 3 => 1.0, 12 => 0.8, 13 => 0.4, _ => 2.4 };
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
                // the custom-level box: the only screen that asks a question, so a picture of it
                // is the only way to see that the question is legible
                _diffFilter = CustomTab;
                _menuIndex = Math.Max(0, _filtered.FindIndex(e => e.Slots.Any(sl => sl.Ojn is not null)));
                _customTabLevel = -1;
                OpenCustomBox();
                break;
            case 2:
                // the box is a modal over a live window: a real click anywhere (its full-screen
                // dismiss zone), Esc or Enter closes it, and a tour on a desktop someone is using
                // can get one. A shot named custom_level without the box in it is a lie, so
                // reopen it and give it another frame-settle interval instead of saving.
                if (!_customMode)
                {
                    GD.PrintErr("SHOT custom_level: the box was closed before capture (real input during the tour?), reopening");
                    OpenCustomBox();
                    return;
                }
                SaveShot("custom_level");
                _customMode = false;
                _diffFilter = 2;
                _studioOpen = true;
                _studioRow = StudioComboRow;
                break;
            case 3:
                SaveShot("studio");
                _studioOpen = false;
                ApplyShotTheme(ShotThemes[0]);
                DiffSlot? slot = DefaultShotSlot();
                if (slot is null) { GD.PrintErr("SHOTS FAIL: no test chart"); GetTree().Quit(1); return; }
                _autoplay = true;
                Activate(slot);
                break;
            case >= 4 and <= 11:
                SaveShot($"game_{ShotThemes[_shotsStep - 4]}");
                if (_shotsStep < 11) ApplyShotTheme(ShotThemes[_shotsStep - 3]);
                break;
            case 12:
                if (_session is not null) FinishSession();
                break;
            case 13:
                SaveShot("results");
                // the tour plays on AUTOPLAY, and a demo is deliberately shown no FULL COMBO and
                // no verdict — so the two things this screen gained were on no picture at all.
                // Play the same chart by hand, perfectly, and photograph the real thing.
                PlayedResultsShot();
                break;
            case 14:
                SaveShot("results_played");
                if (_tourThemeSnapshot is not null) _settings.GameTheme.CopyFrom(_tourThemeSnapshot);
                GD.Print("SHOTS DONE");
                GetTree().Quit(0);
                return;
        }
        _shotsStep++;
    }

    /// <summary>Drive a full, hand-played, no-miss run through the REAL judging path and park it
    /// on the results screen against a beatable previous best. Nothing here is a mock: the score
    /// comes out of JudgeEngine, so the FULL COMBO marker and the verdict line on the resulting
    /// picture are the ones a player would see.</summary>
    private void PlayedResultsShot()
    {
        DiffSlot? slot = DefaultShotSlot();
        if (slot?.TestChart is null || _session is null) return;
        _autoplay = false;
        BeginSession(slot.TestChart);
        _state = State.Playing;
        _pause = PauseState.None;
        if (_session is null) return;
        foreach (PlayNote n in _session.Engine.AllNotes)
        {
            _session.Press(n.Chart.Col, n.Chart.T);                 // dead centre = COOL
            if (n.Chart.IsLong) _session.Release(n.Chart.Col, n.Chart.TailT);
        }
        _session.Update(_session.Engine.AllNotes.Count > 0
            ? _session.LastNoteTimeMs + 5000 : 5000);               // sweep the tail
        // a best that this run beats, so the verdict has a margin to print
        _prevBest = new RunSummary
        {
            Title = slot.SongTitle, Difficulty = slot.DiffName, Cool = 40, Good = 18, Bad = 2,
            Miss = 6, MaxCombo = 22, Score = 6800, PlayedAt = "2026-07-29T20:14:00",
        };
        _newBest = true;
        _runSaved = true;                  // a photo session is not a run: nothing reaches history
        _resultsDerived = null;
        _resultsCurveFor = null;
        _resultsShownAt = Time.GetTicksMsec() - 2000;   // fully revealed, not mid-fade
        _state = State.Results;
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
