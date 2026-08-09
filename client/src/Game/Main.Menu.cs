using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

// Song select: the song list model, its build/filter/sort/search, menu input and the menu
// screen's drawing (list, header chrome, detail pane, footer) and song preview playback.
public partial class Main : Node2D
{
    /// <summary>
    /// Calibration deserves its own button. It is the one setting that decides whether the whole
    /// game feels right, it needs re-running whenever the setup changes, and it applies to every
    /// player on this machine — burying it as the last row of a settings list was wrong.
    /// </summary>
    private void DrawCalibrateButton(float rightEdge, float y, bool compact)
    {
        Font data = UiTokens.Data_;
        const float padX = 10f, h = 42f;
        float labelW = compact ? 0
            : UiTokens.Display.GetStringSize("CALIBRATE", HorizontalAlignment.Left, -1, 14).X;
        float keyW = compact ? 0 : data.GetStringSize("F8", HorizontalAlignment.Left, -1, UiTokens.Micro).X;
        float w = compact ? padX + 16 + padX : padX + 16 + 8 + labelW + 12 + keyW + padX;
        float x = rightEdge - w;
        _calibrateBtnRect = new Rect2(x, y, w, h);
        Zone(_calibrateBtnRect, () => { _wizardReturn = State.Menu; StartWizard(); });

        DrawRect(_calibrateBtnRect, UiTokens.Raise);
        HoverFill(_calibrateBtnRect, onRaise: true);
        // a small metronome mark: a stem swinging off vertical
        var pivot = new Vector2(x + padX + 8, y + h / 2 + 7);
        float swing = MathF.Sin(Time.GetTicksMsec() / 600f) * 0.5f;
        DrawLine(pivot, pivot + new Vector2(MathF.Sin(swing), -MathF.Cos(swing)) * 14f,
            UiTokens.Text with { A = 0.85f }, 2f);
        DrawLine(pivot + new Vector2(-6, 0), pivot + new Vector2(6, 0), UiTokens.Text with { A = 0.5f }, 2f);
        if (compact) return;   // narrow window: the metronome carries it, and the label is what collides
        DrawString(UiTokens.Display, new Vector2(x + padX + 16 + 8, y + h / 2 + 5), "CALIBRATE",
            HorizontalAlignment.Left, -1, 14, UiTokens.Text);
        DrawString(data, new Vector2(x + w - padX - keyW, y + h / 2 + 4), "F8",
            HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Text with { A = 0.7f });
        DrawRect(new Rect2(x + w - padX - keyW - 3, y + h / 2 + 8, keyW + 6, 1), UiTokens.Rule);
    }

    /// <summary>A settings button that looks like one and behaves like one: gear, label, key.</summary>
    private void DrawSettingsButton(float rightEdge, float y, bool compact)
    {
        Font data = UiTokens.Data_;
        const float padX = 10f, h = 42f;
        float labelW = compact ? 0
            : UiTokens.Display.GetStringSize("SETTINGS", HorizontalAlignment.Left, -1, 14).X;
        float keyW = compact ? 0 : data.GetStringSize("F1", HorizontalAlignment.Left, -1, UiTokens.Micro).X;
        float w = compact ? padX + 18 + padX : padX + 18 + 8 + labelW + 12 + keyW + padX;
        float x = rightEdge - w;
        _settingsBtnRect = new Rect2(x, y, w, h);
        // _searchMode with it: the keyboard cannot leave the song list while the field is armed
        // (every key that is not Esc or Enter is typed into the query), so nothing downstream ever
        // learned to clear it — and the menu came back in an invisible text mode that ate the
        // first Enter. The same reason F1 stands the studio dock down two lines further on.
        Zone(_settingsBtnRect, () =>
        {
            StopPreview(); _searchMode = false; _state = State.Options; _optionsRow = 0;
        });

        DrawRect(_settingsBtnRect, UiTokens.Raise);
        HoverFill(_settingsBtnRect, onRaise: true);
        DrawGear(new Vector2(x + padX + 9, y + h / 2), 8f, UiTokens.Text with { A = 0.85f });
        if (compact) return;
        DrawString(UiTokens.Display, new Vector2(x + padX + 18 + 8, y + h / 2 + 5), "SETTINGS",
            HorizontalAlignment.Left, -1, 14, UiTokens.Text);
        DrawString(data, new Vector2(x + w - padX - keyW, y + h / 2 + 4), "F1",
            HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Text with { A = 0.7f });
        DrawRect(new Rect2(x + w - padX - keyW - 3, y + h / 2 + 8, keyW + 6, 1), UiTokens.Rule);
    }

    /// <summary>A gear glyph drawn from primitives — no icon font, no texture.</summary>
    private void DrawGear(Vector2 c, float r, Color col)
    {
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.Tau / 8f;
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            DrawLine(c + dir * (r * 0.62f), c + dir * r, col, 2.5f);
        }
        DrawArc(c, r * 0.5f, 0, MathF.Tau, 20, col, 2f, antialiased: true);
    }

    /// <summary>
    /// Netflix-style "who's watching" chip, pinned top-right of the menu: the current player's
    /// avatar and name, always on screen, with the key that opens the switcher. A hint buried in
    /// a twenty-item footer legend is not an affordance.
    /// </summary>
    private void DrawProfileChip(float rightEdge, float y)
    {
        Font data = UiTokens.Data_;
        string label = Profiles.FirstOrDefault(p => p.id == Settings.ActiveProfile).label ?? "PLAYER";
        const float av = 30f, padX = 10f;
        float nameW = UiTokens.Display.GetStringSize(label, HorizontalAlignment.Left, -1, 15).X;
        float keyW = data.GetStringSize("P", HorizontalAlignment.Left, -1, UiTokens.Micro).X;
        float chipW = padX + av + 8 + nameW + 12 + keyW + padX;
        float x = rightEdge - chipW;

        _profileChipRect = new Rect2(x, y, chipW, av + 12);
        Zone(_profileChipRect, () =>
        {
            StopPreview();
            _searchMode = false;   // as on the SETTINGS button: the mode belongs to the list
            _profileSel = Math.Max(0, Array.FindIndex(Profiles, e => e.id == Settings.ActiveProfile));
            // stale-width guard: another instance (the harness beside a live game) may have
            // written a profile file since this cache was filled — every picker visit re-reads
            _profileKeys.Clear();
            _state = State.Profile;
        });
        DrawRect(_profileChipRect, UiTokens.Raise);
        HoverFill(_profileChipRect, onRaise: true);
        DrawAvatar(Settings.ActiveProfile, new Rect2(x + padX, y + 6, av, av));
        DrawString(UiTokens.Display, new Vector2(x + padX + av + 8, y + 6 + av * 0.72f), label,
            HorizontalAlignment.Left, -1, 15, UiTokens.ProfileSignal);
        // the switch key, styled as a key hint so it reads as "press this"
        DrawString(data, new Vector2(x + chipW - padX - keyW, y + 6 + av * 0.68f), "P",
            HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Text with { A = 0.75f });
        DrawRect(new Rect2(x + chipW - padX - keyW - 3, y + av - 6, keyW + 6, 1), UiTokens.Rule);
    }

    private sealed class SongEntry
    {
        public required string Title { get; init; }
        public string Artist { get; init; } = "";
        public List<DiffSlot> Slots { get; } = new();
        public OjnHeader? CoverSource { get; init; }

        // resolved once by BuildMenu: the row loop used to run an Any() plus three FirstOrDefault
        // closures per row per frame just to draw three difficulty badges
        /// <summary>True when this song names its difficulties EX/NX/HX.</summary>
        public bool NamedDiffs;
        /// <summary>The slot under each of the three badge columns (null = none).</summary>
        public DiffSlot?[] BadgeSlots { get; } = new DiffSlot?[3];
        private string? _favKey;
        public string FavouriteKey => _favKey ??= $"{Title}|{Artist}";
    }

    private sealed class BestStats
    {
        public int Plays;
        public double BestAcc;
        public int BestCombo;
        public double BestCoolPct;
        public DateTime LastPlayed = DateTime.MinValue;
        /// <summary>This chart has been cleared without dropping a note. Full-rate runs only: a
        /// full combo at 0.75× is a real fact about the lap and no claim at all about the chart.</summary>
        public bool FullCombo;
    }

    // ------------------------------------------------------------- menu build

    /// <param name="landOnLastSong">Open the list on the song this profile last played
    /// (SelectLastPlayed). A library RESCAN is not a new session — F5 keeps the cursor where it
    /// was — and the headless suites need a starting row that does not depend on whose history
    /// file happens to be on the machine, so both pass false.</param>
    private void BuildMenu(bool landOnLastSong = true)
    {
        _songs.Clear();
        _testChartPaths.Clear();
        // _similarTo points into the list we are about to throw away; a dangling reference still
        // drives the ordering and can never be toggled off (the reference test can't match)
        _similarTo = null;
        _menuError = "";
        // (the offset wizard lives in Settings now — it's a tool, not a song; audit §6.5)
        LoadBests();
        LoadAudioSimilarity();

        // built-in test charts + training drills (each file = one single-diff song)
        foreach ((string dir, string tag) in new[] { ("res://charts", ""), ("res://charts/training", "[TRAINING] ") })
        {
            if (!DirAccess.DirExistsAbsolute(dir)) continue;
            foreach (string f in DirAccess.GetFilesAt(dir).Where(f => f.EndsWith(".o2t.json")).OrderBy(f => f))
            {
                string path = $"{dir}/{f}";
                try
                {
                    Chart chart = Chart.FromJson(Godot.FileAccess.GetFileAsString(path));
                    if (tag.Length == 0) _testChartPaths.Add(path);
                    var entry = new SongEntry { Title = tag + chart.Meta.Title, Artist = chart.Meta.Artist };
                    entry.Slots.Add(new DiffSlot
                    {
                        SongTitle = chart.Meta.Title,
                        DiffName = chart.Meta.Difficulty.Name,
                        Level = chart.Meta.Difficulty.Rating,
                        Notes = chart.Notes.Count,
                        TestChart = chart,
                        Bpm = chart.Timing.BpmMap[0].Bpm,
                        DurationSec = chart.Notes.Count > 0 ? (int)(chart.Notes.Max(n => n.TailT) / 1000) : 0,
                    });
                    _songs.Add(entry);
                }
                catch (Exception e) { _menuError = $"{f}: {e.Message}"; GD.PushError($"chart load failed {f}: {e}"); }
            }
        }

        // library songs generated from own audio — group difficulties by title
        try
        {
            string libraryDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "library"));
            if (Directory.Exists(libraryDir))
            {
                var byTitle = new Dictionary<string, SongEntry>();
                foreach (string json in Directory.EnumerateFiles(libraryDir, "*.o2t.json", SearchOption.AllDirectories).OrderBy(p => p))
                {
                    try
                    {
                        Chart chart = Chart.FromJson(File.ReadAllText(json));
                        if (!byTitle.TryGetValue(chart.Meta.Title, out SongEntry? entry))
                        {
                            byTitle[chart.Meta.Title] = entry = new SongEntry
                            { Title = chart.Meta.Title, Artist = "(library)" };
                            _songs.Add(entry);
                        }
                        entry.Slots.Add(new DiffSlot
                        {
                            SongTitle = chart.Meta.Title,
                            DiffName = chart.Meta.Difficulty.Name,
                            Level = chart.Meta.Difficulty.Rating,
                            Notes = chart.Notes.Count,
                            TestChart = chart,
                            LibraryPath = json,
                            Bpm = chart.Timing.BpmMap[0].Bpm,
                            DurationSec = chart.Notes.Count > 0 ? (int)(chart.Notes.Max(n => n.TailT) / 1000) : 0,
                        });
                    }
                    catch (Exception e) { _menuError = $"{Path.GetFileName(json)}: {e.Message}"; }
                }
            }
        }
        catch (Exception e) { GD.PushWarning($"library scan: {e.Message}"); }

        // song roots: songs/ + settings songDirs, recursive for OJN + BMS
        var songRoots = new List<string> { _songsDir };
        songRoots.AddRange(_settings.SongDirs.Where(Directory.Exists));
        var ojnSongs = new List<SongEntry>();
        var bmsSongs = new List<SongEntry>();

        foreach (string root in songRoots)
        {
            // one manual stack-walk instead of two EnumerateFiles(AllDirectories) passes: the
            // lazy enumerator throws mid-iteration on the first unreadable subdirectory
            // (junction, system dir, cloud placeholder) and silently truncates every song
            // after it — fault-isolate per directory so the scan never truncates
            var ojnFiles = new List<string>();
            var bmsFiles = new List<string>();
            var walk = new Stack<string>();
            walk.Push(root);
            while (walk.Count > 0)
            {
                string dir = walk.Pop();
                try
                {
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        if (f.EndsWith(".ojn", StringComparison.OrdinalIgnoreCase)) ojnFiles.Add(f);
                        else if (f.EndsWith(".bms", StringComparison.OrdinalIgnoreCase)
                              || f.EndsWith(".bme", StringComparison.OrdinalIgnoreCase)
                              || f.EndsWith(".bml", StringComparison.OrdinalIgnoreCase)) bmsFiles.Add(f);
                    }
                }
                catch (Exception e) { GD.PushWarning($"songs scan {dir}: {e.Message}"); }
                try
                {
                    foreach (string sub in Directory.GetDirectories(dir)) walk.Push(sub);
                }
                catch (Exception e) { GD.PushWarning($"songs scan {dir}: {e.Message}"); }
            }

            foreach (string ojnPath in ojnFiles)
            {
                try
                {
                    OjnHeader header = OjnParser.ParseHeader(ojnPath);
                    var entry = new SongEntry { Title = header.Title, Artist = header.Artist, CoverSource = header };
                    for (int d = 0; d < 3; d++)
                    {
                        OjnChartInfo info = header.Charts[d];
                        if (info.NoteCount <= 0) continue;
                        entry.Slots.Add(new DiffSlot
                        {
                            SongTitle = header.Title,
                            DiffName = info.DifficultyName,
                            Level = info.Level,
                            Notes = info.NoteCount,
                            Ojn = header,
                            OjnDiff = d,
                            Bpm = header.Bpm,
                            DurationSec = info.DurationSeconds,
                        });
                    }
                    if (entry.Slots.Count > 0) ojnSongs.Add(entry);
                }
                catch (Exception e)
                {
                    _menuError = $"{Path.GetFileName(ojnPath)}: {e.Message}";
                    GD.PushError($"ojn load failed {ojnPath}: {e}");
                }
            }

            foreach (string bmsPath in bmsFiles)
            {
                try
                {
                    Core.Bms.BmsSong song = Core.Bms.BmsParser.Parse(bmsPath);
                    if (song.Chart.Notes.Count == 0) continue;
                    string title = song.Chart.Meta.Title.Length > 0 ? song.Chart.Meta.Title : Path.GetFileNameWithoutExtension(bmsPath);
                    var entry = new SongEntry { Title = title, Artist = song.Chart.Meta.Artist };
                    entry.Slots.Add(new DiffSlot
                    {
                        SongTitle = title,
                        DiffName = "BMS",
                        Level = song.Chart.Meta.Difficulty.Rating,
                        Notes = song.Chart.Notes.Count,
                        BmsPath = bmsPath,
                        Bpm = song.Chart.Timing.BpmMap[0].Bpm,
                        DurationSec = (int)(song.Chart.Notes.Max(n => n.TailT) / 1000),
                    });
                    bmsSongs.Add(entry);
                }
                catch (Exception e)
                {
                    _menuError = $"{Path.GetFileName(bmsPath)}: {e.Message}";
                    GD.PushError($"bms load failed {bmsPath}: {e}");
                }
            }
        }

        _songs.AddRange(ojnSongs.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase));
        _songs.AddRange(bmsSongs.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase));

        // per-song row data that never changes once the library is built
        foreach (SongEntry entry in _songs)
        {
            entry.NamedDiffs = entry.Slots.Any(ds => Array.IndexOf(DiffNames, ds.DiffName) >= 0);
            for (int si = 0; si < 3; si++)
                entry.BadgeSlots[si] = entry.NamedDiffs
                    ? entry.Slots.FirstOrDefault(d => d.DiffName == DiffNames[si])
                    : si < entry.Slots.Count ? entry.Slots[si] : null;
        }
        RefreshFavourites();

        if (landOnLastSong) SelectLastPlayed();
        else ApplyFilter();
    }

    private void LoadBests()
    {
        _bests = new Dictionary<string, BestStats>();
        try
        {
            // ONE copy of the arithmetic: folding the whole file is folding one line, repeated.
            // The two used to be written out separately and had already drifted — the rate guard
            // reached the FC line in both and the accuracy and combo lines in neither.
            foreach (RunSummary run in PlayHistory.LoadAll(HistoryPath)) MergeBest(run);
        }
        catch (Exception e) { GD.PushWarning($"history read: {e.Message}"); }
        // the last-session caption is built out of _bests; a rescan can change every number in
        // it without changing the song it names, so force the next draw to rebuild the string
        _lastSessionKeys = -1;
    }

    /// <summary>
    /// Open the list on the song this profile last played, on the tab that plays the same chart.
    /// The alternative is index 0 of 722 alphabetical rows with no reference to your own history:
    /// the only route back to last week was O×5 then Shift+O, because "recent" sorts ascending
    /// after a profile switch and puts every unplayed song first.
    /// An empty LastSong (first run) and a stale one (song since removed from the library) both
    /// land exactly where the list opened before — index 0 — rather than throwing.
    /// </summary>
    private void SelectLastPlayed()
    {
        string last = _settings.LastSong;
        int bar = last.IndexOf('|');
        if (bar <= 0) { ApplyFilter(); return; }
        string title = last[..bar];
        string diff = last[(bar + 1)..];

        // matched on the SLOT's title, not the row's: a training drill's row is titled
        // "[TRAINING] Precision" while the run it wrote to history is titled "Precision"
        SongEntry? Find(bool withDiff)
        {
            foreach (SongEntry entry in _songs)
                foreach (DiffSlot slot in entry.Slots)
                    if (string.Equals(slot.SongTitle, title, StringComparison.Ordinal)
                        && (!withDiff || string.Equals(slot.DiffName, diff, StringComparison.Ordinal)))
                        return entry;
            return null;
        }
        // the exact chart first, then the song on its own — a custom level ("C34") and a
        // difficulty that has since been renamed still find the song they were played on
        SongEntry? target = Find(withDiff: true) ?? Find(withDiff: false);

        // the tab decides which chart Enter hands over, so it has to be the one that was played
        // rather than the profile's default. A difficulty with no tab of its own (BMS, a library
        // chart, a custom level) leaves the tab alone.
        int tab = Array.IndexOf(DiffNames, diff);
        if (target is not null && tab >= 0 && tab < TabCount) _diffFilter = tab;

        ApplyFilter();
        if (target is null) return;
        int at = _filtered.IndexOf(target);
        if (at < 0) return;   // an active filter is hiding it — leave the cursor where it landed
        _menuIndex = at;
        ResetPreviewDwell();
    }

    // The last-session caption. The menu redraws at 240 fps and this line is five pieces of
    // formatting, so it is rebuilt only when the run behind it, the key width, or its own age
    // could have moved — not once per frame.
    private string _lastSessionText = "";
    private string _lastSessionFor = "";
    private int _lastSessionKeys = -1;
    private ulong _lastSessionBuiltAt;

    /// <summary>One muted line naming the run you walked away from — age, chart, runs, best —
    /// so the list opens with a reference point and the cursor's position is explained rather
    /// than mysterious. Empty when this profile has never played, or never played that chart at
    /// the current key width.</summary>
    private string LastSessionLine()
    {
        ulong now = Time.GetTicksMsec();
        if (_lastSessionFor == _settings.LastSong && _lastSessionKeys == _settings.Keys
            && now - _lastSessionBuiltAt < 60000)
            return _lastSessionText;
        _lastSessionFor = _settings.LastSong;
        _lastSessionKeys = _settings.Keys;
        _lastSessionBuiltAt = now;
        _lastSessionText = "";

        int bar = _lastSessionFor.IndexOf('|');
        if (bar <= 0) return _lastSessionText;
        string title = _lastSessionFor[..bar];
        string diff = _lastSessionFor[(bar + 1)..];
        // the record is per WIDTH, exactly as the row markers and the detail pane are: a 7-key
        // run has nothing to say about the 3-key fold you are now looking at
        if (!_bests.TryGetValue(RunSummary.KeyOf(title, diff, _lastSessionKeys), out BestStats? b))
            return _lastSessionText;
        return _lastSessionText =
            ($"last session · {AgeLabel(b.LastPlayed)} ago · {title} {diff} · "
             + $"{b.Plays} run{(b.Plays == 1 ? "" : "s")} · best {b.BestAcc:P1}").ToUpperInvariant();
    }

    /// <summary>
    /// Open the search box on a CLEAN query. Re-opening it with the previous text still in the
    /// field meant the next keystroke appended to the old search, so a second Ctrl+F looked like
    /// it had stopped working.
    /// </summary>
    /// <summary>Open the search field. Clearing an old query is what OPENING search means — but
    /// only when it was closed: the field is drawn as a real text input with a live caret, so
    /// clicking it while you are already typing in it is the ordinary focus gesture and used to
    /// wipe what you had typed. Every keyboard caller reaches this only when _searchMode is
    /// false (the search branch in MenuInput returns first), so the guard costs them nothing.</summary>
    private void StartSearch()
    {
        if (!_searchMode && _searchQuery.Length > 0) { _searchQuery = ""; ApplyFilter(); }
        _searchMode = true;
    }

    /// <summary>Favourites as a SET: the row loop tests membership once per row per frame, and
    /// the persisted list is an O(n) scan. It is the ONLY thing that answers "is this a
    /// favourite" — the star and the favourites view cannot disagree.</summary>
    private HashSet<string> _favKeys = new();
    private void RefreshFavourites() => _favKeys = new HashSet<string>(_settings.Favorites, StringComparer.Ordinal);

    /// <summary>Order the visible library by the active sort mode (O cycles SortNames).</summary>
    private List<SongEntry> SortView(List<SongEntry> view)
    {
        // the level the ROW will actually play (the slot the difficulty tab picks), not the
        // song's hardest chart — ordering by a number the row does not print and Enter does not
        // hand over is what made the easiest tab open on a hard chart
        double Level(SongEntry s) => SlotFor(s)?.Level ?? 0;
        double Bpm(SongEntry s) => s.Slots.Count > 0 ? s.Slots.Max(d => d.Bpm) : 0;
        int Notes(SongEntry s) => s.Slots.Count > 0 ? s.Slots.Max(d => d.Notes) : 0;
        BestStats? Best(SongEntry s) => BestOf(s);
        // one comparer per field, then the direction is applied once — so every field can be
        // read both ways instead of each having a hardcoded direction
        IOrderedEnumerable<SongEntry> Order<T>(Func<SongEntry, T> key) =>
            _sortDesc ? view.OrderByDescending(key) : view.OrderBy(key);

        IOrderedEnumerable<SongEntry> sorted = SortNames[_sortMode] switch
        {
            "level" => Order(Level),
            "genre" => _sortDesc
                ? view.OrderByDescending(GenreOf, StringComparer.OrdinalIgnoreCase)
                : view.OrderBy(GenreOf, StringComparer.OrdinalIgnoreCase),
            "bpm" => Order(Bpm),
            "notes" => Order(Notes),
            "recent" => Order(s => Best(s)?.LastPlayed ?? DateTime.MinValue),
            "best acc" => Order(s => Best(s)?.BestAcc ?? -1),
            _ => _sortDesc
                ? view.OrderByDescending(s => s.Title, StringComparer.OrdinalIgnoreCase)
                : view.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase),
        };
        // ties fall back to title so the list never reshuffles unpredictably
        return sorted.ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Best stats across a song's difficulties — shared by the sort comparators and the
    /// row's sort-key column, so the list can never order by one number and print another.</summary>
    private BestStats? BestOf(SongEntry s)
    {
        BestStats? best = null;
        int keys = _settings.Keys;
        foreach (DiffSlot slot in s.Slots)
            if (_bests.TryGetValue(slot.KeyAt(keys), out BestStats? b)
                && (best is null || b.LastPlayed > best.LastPlayed || b.BestAcc > best.BestAcc))
                best = b;
        return best;
    }

    private void LoadAudioSimilarity()
    {
        _audioSimilar = null;
        try
        {
            string path = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "reports", "similarity.json"));
            if (!File.Exists(path)) return;
            var raw = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(path));
            if (raw is null) return;
            _audioSimilar = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach ((string k, List<string> v) in raw)
                _audioSimilar[Path.GetFullPath(k)] = v;
            GD.Print($"audio similarity index: {_audioSimilar.Count} songs");
        }
        catch (Exception e) { GD.PushWarning($"similarity index: {e.Message}"); }
    }

    private static string GenreOf(SongEntry s) => s.CoverSource?.Genre ?? "";

    /// <summary>Similarity for recommendations: genre > BPM proximity > level proximity.</summary>
    private double Similarity(SongEntry candidate, SongEntry target)
    {
        if (candidate == target) return double.MaxValue;
        DiffSlot? cs = SlotFor(candidate);
        DiffSlot? ts = SlotFor(target);
        if (cs is null || ts is null) return 0;
        double score = 0;
        if (GenreOf(candidate).Length > 0 && GenreOf(candidate) == GenreOf(target)) score += 3;
        double bpmDiff = Math.Abs(cs.Bpm - ts.Bpm);
        if (bpmDiff < Math.Max(8, ts.Bpm * 0.06)) score += 2;
        else if (bpmDiff < ts.Bpm * 0.15) score += 1;
        double lvlDiff = Math.Abs(cs.Level - ts.Level);
        if (lvlDiff <= 3) score += 1.5;
        else if (lvlDiff <= 6) score += 0.5;
        return score;
    }

    /// <summary>Rows at the top of Mia's list that are HERS — played or starred, most recent
    /// first. 0 whenever the shelf is not in play (any other profile, or a list she has
    /// narrowed herself). Read by the row loop for the star, the boundary rule and the count.</summary>
    private int _kidShelf;

    /// <summary>A chart that ships with the repo rather than with the music: Tom's four analyser
    /// drills and res://charts' single-file dev charts. Every real song — OJN, BMS, and the
    /// generated library — carries a source path of its own.</summary>
    private static bool IsDevChart(SongEntry s) =>
        s.Title.StartsWith("[TRAINING] ", StringComparison.Ordinal)
        || s.Slots.All(d => d.TestChart is not null && d.LibraryPath is null);

    /// <param name="restagger">Whether the row fade-in re-anchors. See the note at the end.</param>
    private void ApplyFilter(bool restagger = true)
    {
        // the song under the cursor is what the player is looking at — a re-sort or a filter
        // toggle must not shuffle the list out from under them and land on a numeric index
        SongEntry? keep = _filtered.ElementAtOrDefault(_menuIndex);

        IEnumerable<SongEntry> view = _songs;
        // Mia's library is hers. Tom's analyser drills are rows 1-4 of a six-year-old's song
        // list — named after a diagnostic, level 0, no cover — and the repo's dev charts are no
        // more hers than they are music. Dropped in the VIEW rather than in BuildMenu: the shots
        // tour and the headless suites reach a playable chart through _songs, and taking these
        // out of the model would take those with them.
        if (Settings.IsMia)
        {
            var real = _songs.Where(s => !IsDevChart(s)).ToList();
            if (real.Count > 0) view = real;   // a checkout with nothing but dev charts still lists them
        }
        if (_favoritesOnly)
            view = view.Where(s => _favKeys.Contains(s.FavouriteKey));
        if (_genreFilter.Length > 0)
            view = view.Where(s => GenreOf(s).Equals(_genreFilter, StringComparison.OrdinalIgnoreCase));
        if (_searchQuery.Length > 0)
            view = view.Where(s =>
                s.Title.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)
                || s.Artist.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase));
        _filtered = SortView(view.ToList());
        if (_similarTo is not null)
        {
            SongEntry target = _similarTo;
            // audio index (how the songs actually SOUND) beats metadata when available
            Dictionary<string, int>? audioRank = null;
            if (_audioSimilar is not null && target.CoverSource is not null
                && _audioSimilar.TryGetValue(Path.GetFullPath(target.CoverSource.SourcePath), out List<string>? neighbours))
            {
                audioRank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < neighbours.Count; i++)
                    audioRank[Path.GetFullPath(neighbours[i])] = i;
            }
            double Score(SongEntry s)
            {
                if (audioRank is not null && s.CoverSource is not null
                    && audioRank.TryGetValue(Path.GetFullPath(s.CoverSource.SourcePath), out int rank))
                    return 10000 - rank;
                return Similarity(s, target);
            }
            _filtered = _filtered
                .OrderByDescending(Score)
                .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _similarIsAudio = audioRank is not null;
        }
        // Her shelf: everything she has played or starred, most recently played at the top, then
        // the whole library underneath. A six-year-old does not navigate 722 rows — she wants the
        // one from last time — and this is the only visible answer her ★ ever gets, because V
        // (the favourites view) is on her denylist. Only on the plain list: a search, a genre or
        // a similarity ordering is a question she asked, and re-partitioning answers a different one.
        _kidShelf = 0;
        if (Settings.IsMia && !_favoritesOnly && _searchQuery.Length == 0
            && _genreFilter.Length == 0 && _similarTo is null)
        {
            // BestOf resolves per key width, so her 3-key history is what counts as "played"
            bool Hers(SongEntry s) => _favKeys.Contains(s.FavouriteKey) || BestOf(s) is not null;
            List<SongEntry> hers = _filtered.Where(Hers)
                .OrderByDescending(s => BestOf(s)?.LastPlayed ?? DateTime.MinValue).ToList();
            if (hers.Count > 0)
            {
                _filtered = hers.Concat(_filtered.Where(s => !Hers(s))).ToList();
                _kidShelf = hers.Count;
            }
        }
        // reference equality is safe: SongEntry instances are stable until BuildMenu rebuilds them
        int kept = keep is null ? -1 : _filtered.IndexOf(keep);
        _menuIndex = kept >= 0 ? kept : Math.Clamp(_menuIndex, 0, Math.Max(0, _filtered.Count - 1));
        ResetPreviewDwell();
        // §5 motion marks ARRIVAL, not filtering. Search re-filters on every keystroke, and
        // re-anchoring there restarted a 640 ms staggered fade before it had finished — so the
        // list you are reading to decide whether to keep typing was permanently dim. Only a
        // wholesale change of view (a sort, a genre, favourites, a fresh library) stages in;
        // an incremental refinement of the same list just narrows, instantly and legibly.
        if (restagger) _menuAnimStart = Time.GetTicksMsec();
    }

    private void CycleGenre(int direction)
    {
        var genres = _songs.Select(GenreOf).Where(g => g.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g).ToList();
        if (genres.Count == 0) return;
        // the virtual "All" ("") sits at index -1; ± walks the sorted list and wraps through it
        int i = genres.FindIndex(g => g.Equals(_genreFilter, StringComparison.OrdinalIgnoreCase)) + direction;
        if (i < -1) i = genres.Count - 1;
        _genreFilter = i < 0 || i >= genres.Count ? "" : genres[i];
        ApplyFilter();
    }

    // ------------------------------------------------------------- preview

    private void ResetPreviewDwell()
    {
        StopPreview(park: true);
        _selIdleSince = Time.GetTicksMsec();
        _previewForIndex = -1;
        // the sparkline's curve costs a file read plus a full event parse on a miss; warm it HERE,
        // where the selection actually changes, so the draw call is a dictionary hit
        if (_filtered.ElementAtOrDefault(_menuIndex) is { } sel && SlotFor(sel) is { } curveSlot)
            GetDensityCurve(curveSlot);
    }

    /// <param name="park">Only the menu's own selection changes park: the silenced bank is kept
    /// so hovering straight back onto the song you just heard is free. Every other caller is
    /// leaving the menu (or the game), so it frees the bank outright.</param>
    private void StopPreview(bool park = false)
    {
        if (_previewUsesPlayer && _state == State.Menu) _player.Stop();
        _previewUsesPlayer = false;
        _previewActive = false;
        _previewClock.Stop();
        _previewEvents.Clear();
        if (_previewBank is null) return;
        _previewBank.StopAll();
        if (!park) FreeParkedBank();
    }

    /// <summary>The song the parked bank was built for (empty = no bank).</summary>
    private string _previewBankKey = "";

    private void FreeParkedBank()
    {
        if (_previewBank is null) return;
        RemoveChild(_previewBank);
        _previewBank.QueueFree();
        _previewBank = null;
        _previewBankKey = "";
    }

    private void BuildOjnPreview(OjnData data, DiffSlot slot)
    {
        OjnPlayableChart p = data.Playable;
        // The OJN cache only ever spared the PARSE: FromSamples still built one AudioStream per
        // sample (126–999 in Tom's library) and 64 fresh player nodes on every hover, including a
        // re-hover of the song just heard — which HOW_TO_TEST promises is instant. A bank parked
        // for THIS song is reused as it stands; one for any other song is freed first.
        string key = slot.Ojn is not null ? OjnKey(slot.Ojn, slot.OjnDiff) : "";
        if (_previewBank is not null && (key.Length == 0 || _previewBankKey != key)) FreeParkedBank();
        if (_previewBank is null)
        {
            _previewBank = KeysoundBank.FromSamples(data.Samples);
            _previewBankKey = key;
            AddChild(_previewBank);
        }
        _previewEvents = p.Bgm.Select(b => (b.TimeMs, b.SampleId, b.Volume, true))
            .Concat(p.Chart.Notes.Where(n => p.NoteSounds.ContainsKey(n))
                .Select(n => (n.T, p.NoteSounds[n].SampleId, p.NoteSounds[n].Volume, false)))
            .OrderBy(e => e.Item1).ToList();
        if (_previewEvents.Count == 0) { StopPreview(); return; }
        _previewSkipMs = Math.Max(0, slot.DurationSec * 1000.0 * 0.30);
        _previewIdx = _previewEvents.FindIndex(e => e.t >= _previewSkipMs);
        if (_previewIdx < 0) _previewIdx = 0;
        _previewClock.Start();
        _previewActive = true;
    }

    private void PreviewTick()
    {
        if (_state != State.Menu || _filtered.Count == 0) return;

        // background preview parse finished? cache it; play it if we're still on that song
        if (_previewLoadTask is { IsCompleted: true })
        {
            Task<OjnData> finished = _previewLoadTask;
            string key = _previewLoadPath;
            _previewLoadTask = null;
            _previewLoadPath = "";
            if (!finished.IsFaulted)
            {
                CacheOjn(key, finished.Result);
                DiffSlot? cur = SlotFor(_filtered[_menuIndex]);
                if (!_previewActive && cur?.Ojn is not null && OjnKey(cur.Ojn, cur.OjnDiff) == key)
                    BuildOjnPreview(finished.Result, cur);
            }
            else
            {
                // a corrupt OJM must not preview as silence with zero diagnostics
                GD.PushWarning($"preview parse failed: {finished.Exception?.GetBaseException().Message}");
            }
        }

        if (_previewActive)
        {
            double t = _previewClock.CurrentMs + _previewSkipMs;
            while (_previewIdx < _previewEvents.Count && _previewEvents[_previewIdx].t <= t)
            {
                (double due, int sample, float vol, bool bgm) = _previewEvents[_previewIdx];
                // the clock runs on wall time, so any frame the menu did not tick (a stall, a
                // screen opened over the top) leaves a backlog — an event this far behind is
                // skipped, not fired, so a gap never empties itself into one frame as a blast
                if (t - due < 250) _previewBank?.Play(sample, vol * 0.8f, bgm);
                _previewIdx++;
            }
            bool done = _previewClock.CurrentMs > 20000
                || (!_previewUsesPlayer && _previewIdx >= _previewEvents.Count)
                || (_previewUsesPlayer && !_player.Playing);
            if (done)
            {
                int keep = _previewForIndex;
                StopPreview();
                _previewForIndex = keep;   // don't restart for the same selection
            }
            return;
        }

        if (_previewForIndex == _menuIndex) return;
        if (Time.GetTicksMsec() - _selIdleSince < 700) return;
        StartPreview();
    }

    private void StartPreview()
    {
        _previewForIndex = _menuIndex;
        SongEntry entry = _filtered[_menuIndex];
        DiffSlot? slot = SlotFor(entry);
        // nothing that follows can use a parked keysound bank, so it stops being worth its memory
        if (slot is null || slot.BmsPath is not null) { FreeParkedBank(); return; }   // BMS preview: not yet

        try
        {
            if (slot.Ojn is not null)
            {
                string key = OjnKey(slot.Ojn, slot.OjnDiff);
                if (_ojnCache.TryGetValue(key, out OjnData? cached))
                {
                    BuildOjnPreview(cached, slot);
                    return;
                }
                string ojmPath = Path.Combine(Path.GetDirectoryName(slot.Ojn.SourcePath)!, slot.Ojn.OjmFile);
                if (!File.Exists(ojmPath)) return;
                if (_previewLoadTask is not null)
                {
                    _previewForIndex = -1;   // retry next frame once the in-flight slot frees
                    return;
                }
                _previewLoadPath = key;
                _previewLoadTask = LoadOjnDataAsync(slot.Ojn, slot.OjnDiff);
                // playback starts from PreviewTick when the parse lands — zero main-thread stall
            }
            else if (slot.TestChart is not null)
            {
                FreeParkedBank();
                AudioStream? stream;
                if (slot.LibraryPath is not null)
                {
                    var warnings = new List<string>();
                    stream = KeysoundBank.StreamFromFile(
                        Path.Combine(Path.GetDirectoryName(slot.LibraryPath)!, slot.TestChart.Meta.AudioFile), warnings);
                }
                else
                {
                    stream = LoadTestAudio(slot.TestChart.Meta.AudioFile);
                }
                if (stream is null) return;
                _player.Stream = stream;
                _player.Play((float)(stream.GetLength() * 0.3));
                _previewUsesPlayer = true;
                _previewClock.Start();
                _previewActive = true;
            }
        }
        catch (Exception e)
        {
            GD.PushWarning($"preview failed: {e.Message}");
            StopPreview();
            _previewForIndex = _menuIndex;
        }
    }

    private static readonly string[] DiffNames = { "EX", "NX", "HX" };

    /// <summary>The slot the current difficulty filter picks for a song (nearest available).
    /// A fallback is NOT silent: DrawMenu blanks the missing badge column and the detail pane
    /// stamps the real difficulty on the level row.</summary>
    /// <summary>The CUSTOM tab sits to the right of the real difficulties (index 3).</summary>
    private const int CustomTab = 3;
    /// <summary>Plain-English tab names for a reader who has never seen O2Jam's EX/NX/HX.</summary>
    private static readonly string[] KidTabs = { "EASY", "NORMAL", "HARD" };
    /// <summary>How many tabs this profile has. CUSTOM is a raw level-number picker, not a
    /// difficulty — it is not one of the three Mia's footer promises, so she does not get it.</summary>
    private static int TabCount => Settings.IsMia ? 3 : 4;
    /// <summary>Level the CUSTOM tab plays at; −1 = follow the song's hardest chart.</summary>
    private int _customTabLevel = -1;

    /// <summary>The level CUSTOM would use for a song: the player's chosen number, or the
    /// song's hardest difficulty as the starting point to move up and down from.</summary>
    private int CustomLevelFor(SongEntry entry)
    {
        if (_customTabLevel > 0) return _customTabLevel;
        double hardest = entry.Slots.Count > 0 ? entry.Slots.Max(s => s.Level) : 0;
        return (int)Math.Clamp(Math.Round(hardest), 1, 60);
    }

    private DiffSlot? SlotFor(SongEntry entry)
    {
        if (entry.Slots.Count == 0) return null;

        if (_diffFilter == CustomTab)
        {
            // remix the song's hardest chart toward the requested level, exactly as the C dialog
            // does — the tab is just a persistent, visible way to ask for the same thing.
            // Plain max-scan, not OrderByDescending().First(): this runs per row per frame.
            DiffSlot bas = entry.Slots[0];
            for (int i = 1; i < entry.Slots.Count; i++)
                if (entry.Slots[i].Level > bas.Level) bas = entry.Slots[i];
            // CustomLevel is honoured in FinishOjnLoad and nowhere else, so for a library or BMS
            // song the tab would print a level the session then ignores. Hand back the chart as
            // written instead — the C dialog already refuses these out loud.
            if (bas.Ojn is null) return bas;
            int level = CustomLevelFor(entry);
            return new DiffSlot
            {
                SongTitle = bas.SongTitle, DiffName = $"C{level}", Level = level, Notes = bas.Notes,
                TestChart = bas.TestChart, LibraryPath = bas.LibraryPath, Ojn = bas.Ojn,
                OjnDiff = bas.OjnDiff, BmsPath = bas.BmsPath, Bpm = bas.Bpm,
                DurationSec = bas.DurationSec, CustomLevel = level,
            };
        }

        // OJN songs: match by difficulty name; others: clamp index
        string want = DiffNames[Math.Clamp(_diffFilter, 0, 2)];
        foreach (DiffSlot slot in entry.Slots)
            if (slot.DiffName == want) return slot;
        return entry.Slots[Math.Min(_diffFilter, entry.Slots.Count - 1)];
    }

    // ---- the row → slot resolution, memoised. DrawMenu called SlotFor once per visible row and
    // again for the detail pane, ~14× per frame at 240 fps, and on the CUSTOM tab every one of
    // those sorted the slot list and allocated a whole DiffSlot. The view only changes when the
    // filter, the sort, the difficulty tab or the custom level changes — so resolve it there. ----
    private DiffSlot?[] _rowSlots = Array.Empty<DiffSlot?>();
    private List<SongEntry>? _rowSlotsFor;
    private int _rowSlotsDiff = -1, _rowSlotsCustom = int.MinValue;

    private void EnsureRowSlots()
    {
        if (ReferenceEquals(_rowSlotsFor, _filtered) && _rowSlotsDiff == _diffFilter
            && _rowSlotsCustom == _customTabLevel && _rowSlots.Length == _filtered.Count) return;
        _rowSlots = new DiffSlot?[_filtered.Count];
        for (int i = 0; i < _filtered.Count; i++) _rowSlots[i] = SlotFor(_filtered[i]);
        _rowSlotsFor = _filtered;
        _rowSlotsDiff = _diffFilter;
        _rowSlotsCustom = _customTabLevel;
    }

    private DiffSlot? RowSlot(int i) => (uint)i < (uint)_rowSlots.Length ? _rowSlots[i] : null;

    /// <summary>
    /// One wheel notch, routed by context. The wheel used to move the song list and nothing else,
    /// which left the stats charts past the eighth unreachable by ANY input.
    /// </summary>
    private void WheelScroll(int dir)
    {
        // scoped to the states that actually DRAW the dock (Main.cs, DrawStudio). An unscoped
        // check let an invisible dock own the wheel on the stats screen — and since stats routes
        // its arrows through here too, the chart table could not be scrolled by any input at all.
        if (_studioOpen && _state is State.Menu or State.Playing)
        {
            _studioRow = (_studioRow + dir + StudioRows.Length) % StudioRows.Length;
            return;
        }
        if (_customMode || _duoLevelOpen) return;   // a modal owns the input while it is open
        switch (_state)
        {
            case State.Options:
                int optionRows = ActiveOptionRows.Length;   // Mia's list is four rows, not eleven
                _optionsRow = (_optionsRow + dir + optionRows) % optionRows;
                break;
            case State.Stats:
                _statsScroll = Math.Clamp(_statsScroll + dir, 0,
                    Math.Max(0, (_stats?.Charts.Count ?? 0) - StatsChartRows));
                break;
            case State.Menu when _filtered.Count > 0:
                MoveSelection(dir);
                break;
        }
    }

    private void MenuInput(InputEventKey key)
    {
        // NOTE: the empty-list guard must NOT sit up here — when a search narrows to zero
        // results it would swallow Backspace/Escape and lock the user out of the query
        if (!key.Pressed) return;

        // The duo level box is modal to the MOUSE (DrawDuoLevels lays down a ZoneBlocker) and was
        // modal to the keyboard for exactly the nine keys DuoLevelInput handles — everything else
        // it declined fell straight through to the song list underneath. WheelScroll has always
        // guarded this; MenuInput never did. P was the damaging one: it opened the picker with the
        // box still armed and its snapshot still holding the DUO profile's key widths, and the
        // Escape that closed the box then wrote those widths into the new player's settings file.
        if (_duoLevelOpen) return;

        if (_customMode)
        {
            switch (key.Keycode)
            {
                case Key.Escape: _customMode = false; return;
                case Key.Enter or Key.KpEnter:
                    // only close on a valid level — a silent discard reads as a broken key
                    if (int.TryParse(_customInput, out int lvl) && lvl is >= 1 and <= 60)
                    {
                        _customMode = false;
                        // the tab keeps what you typed: its label shows the number, and −/= carry
                        // on from there rather than snapping back to the song's hardest chart
                        if (_diffFilter == CustomTab) _customTabLevel = lvl;
                        StartCustom(lvl);
                    }
                    return;
                case Key.Backspace:
                    if (_customInput.Length > 0) _customInput = _customInput[..^1];
                    return;
                default:
                    string ch = CharFromKey(key);
                    if (ch.Length == 1 && char.IsDigit(ch[0]) && _customInput.Length < 2)
                        _customInput += ch;
                    return;
            }
        }

        if (_searchMode)
        {
            switch (key.Keycode)
            {
                // Ctrl+F while already searching = start over, same as opening it fresh.
                // Still inside the typing interaction, so the rows do not stage back in.
                case Key.F when key.CtrlPressed:
                    _searchQuery = ""; ApplyFilter(restagger: false); return;
                case Key.Escape:
                    _searchMode = false; _searchQuery = ""; ApplyFilter(); return;
                case Key.Enter or Key.KpEnter:
                    _searchMode = false; return;    // keep the filter, back to navigation
                // arrows never conflict with text entry — move the selection while typing
                case Key.Up: MoveSelection(-1); return;
                case Key.Down: MoveSelection(+1); return;
                case Key.Pageup: MoveSelection(-_pageSize); return;
                case Key.Pagedown: MoveSelection(+_pageSize); return;
                // every keystroke refines the SAME list — rows already faded in stay faded in
                case Key.Backspace:
                    if (_searchQuery.Length > 0) { _searchQuery = _searchQuery[..^1]; ApplyFilter(restagger: false); }
                    return;
                default:
                    string ch = CharFromKey(key);
                    if (ch.Length > 0) { _searchQuery += ch; ApplyFilter(restagger: false); }
                    return;
            }
        }

        // Kid profiles: only the keys on their legend do anything here. Every bare letter in this
        // menu is a power shortcut — G swaps her practice gauge for one that can kill her, A makes
        // the game play itself, E loops the song forever, C and / open modals only Esc closes, V
        // hides all 718 songs behind an empty favourites list. She is allowed to bash the keyboard.
        // Kid-proofing is a DENYLIST, not an allowlist. An allowlist silently killed every
        // feature nobody thought to add to it — search, custom levels, autoplay, favourites —
        // and the loss was invisible because the footer still advertised them. Only the handful
        // of bare letters that genuinely confuse or trap a small child are blocked, and only in
        // her profile: G swaps her practice gauge for one that can kill her, A makes the game
        // play itself, E loops a song forever, V hides all 718 songs behind an empty list,
        // B changes the judgement model. Everything else — including Ctrl+F — is hers.
        // !ShiftPressed as well as !CtrlPressed, because this list blocks BARE letters and Shift
        // makes a letter something else entirely: ⇧A-Z is the type-to-jump handler twenty lines
        // below, which the footer advertises. The denylist sat above it and ate ⇧A/⇧B/⇧E/⇧G/⇧V,
        // so five letters of the alphabet silently had no jump. Nothing denied becomes reachable:
        // the blocked actions are all bare-letter shortcuts, so the shifted keys fall through to
        // JumpToLetter and not to the endless/gauge/autoplay toggles.
        if (Settings.IsMia && !key.CtrlPressed && !key.ShiftPressed
            && key.Keycode is Key.A or Key.B or Key.E or Key.G or Key.V)
            return;

        // Not kid-proofing — the other rule: never offer a switch the mode ignores. A race is
        // always on the practice gauge and never endless, so E and G are dead in the duo profile
        // exactly as they are dead on its settings screen (d6057e9), and the footer no longer
        // names them either.
        if (Settings.IsDuo && !key.CtrlPressed && !key.ShiftPressed
            && key.Keycode is Key.E or Key.G) return;

        if (key.Keycode == Key.F && key.CtrlPressed) { StartSearch(); return; }

        // Shift+letter = jump to the next title starting with that letter. Every bare letter is
        // already a shortcut, so this is the only type-to-jump the list can have; O and Tab are
        // exempt because they already use Shift for "reverse".
        if (key.ShiftPressed && key.Keycode is not (Key.O or Key.Tab)
            && key.Keycode is >= Key.A and <= Key.Z && _filtered.Count > 0)
        {
            JumpToLetter((char)(int)key.Keycode);
            return;
        }

        // filter/mode keys never index the song list — they must keep working when the
        // current filter matches nothing, or a zero-match view is unrecoverable
        switch (key.Keycode)
        {
            case Key.Slash: StartSearch(); return;
            case Key.V: _favoritesOnly = !_favoritesOnly; ApplyFilter(); return;
            case Key.Tab: CycleGenre(key.ShiftPressed ? -1 : +1); return;
            case Key.O:
                if (key.ShiftPressed) { _sortDesc = !_sortDesc; ApplyFilter(); return; }
                _sortMode = ((_sortMode + 1) % SortNames.Length + SortNames.Length)
                    % SortNames.Length;
                ApplyFilter();
                return;
            // the dock is drawn only over the menu and the song, so it closes on the way out of
            // them — a flag that outlives its screen kept swallowing the next screen's input
            case Key.T: StopPreview(); _studioOpen = false; OpenStats(); return;
            case Key.F1:
                StopPreview(); _studioOpen = false;
                _state = State.Options; _optionsRow = 0; return;
            case Key.F8:
                // the wizard writes the MACHINE calibration; for anyone but Tom the shared write
                // is dropped, so running it would throw the taps away and claim success
                if (Settings.ActiveProfile != "tom") { Flash("TOM SETS THIS UP"); return; }
                _wizardReturn = State.Menu; StartWizard(); return;
            // a rescan is not a new session: you press F5 to see a song you just added, and the
            // cursor jumping back to last night's would be the list moving under your hand
            case Key.F5: BuildMenu(landOnLastSong: false); return;
        }

        // everything below navigates/acts on the song list — needs at least one entry
        if (_filtered.Count == 0)
        {
            if (key.Keycode == Key.Escape) MenuEscape();   // clears every active list modifier
            return;
        }

        switch (key.Keycode)
        {
            case Key.Up: MoveSelection(-1); break;
            case Key.Down: MoveSelection(+1); break;
            // one page = one screenful (the drawn window), and Ctrl pages by 10% of the library
            case Key.Pageup:
                MoveSelection(key.CtrlPressed ? -CoarseStep() : -_pageSize); break;
            case Key.Pagedown:
                MoveSelection(key.CtrlPressed ? +CoarseStep() : +_pageSize); break;
            case Key.Home: _menuIndex = 0; ResetPreviewDwell(); break;
            case Key.End: _menuIndex = _filtered.Count - 1; ResetPreviewDwell(); break;
            // −/= nudge the CUSTOM level (C still types an exact number)
            case Key.Minus or Key.KpSubtract when _diffFilter == CustomTab:
            case Key.Equal or Key.KpAdd when _diffFilter == CustomTab:
            {
                int cur = CustomLevelFor(_filtered[_menuIndex]);
                int dir = key.Keycode is Key.Equal or Key.KpAdd ? 1 : -1;
                _customTabLevel = Math.Clamp(cur + dir, 1, 60);
                Flash($"CUSTOM LEVEL {_customTabLevel}");
                break;
            }
            // exactly the tabs this profile HAS — Mia's ←/→ used to cycle a fourth one full of
            // raw level numbers, one press from the tab her footer calls "easy"
            case Key.Left: _diffFilter = (_diffFilter + TabCount - 1) % TabCount; ResetPreviewDwell(); break;
            case Key.Right: _diffFilter = (_diffFilter + 1) % TabCount; ResetPreviewDwell(); break;
            case Key.F:
            {
                SongEntry entry = _filtered[_menuIndex];
                string fav = entry.FavouriteKey;
                if (!_settings.Favorites.Remove(fav)) _settings.Favorites.Add(fav);
                RefreshFavourites();
                SaveSettings();
                if (_favoritesOnly) ApplyFilter();
                break;
            }
            case Key.S:
            {
                SongEntry sel = _filtered[_menuIndex];
                _similarTo = _similarTo == sel ? null : sel;
                ApplyFilter();
                _menuIndex = 0;
                break;
            }
            case Key.E:
                _endless = !_endless;
                break;
            case Key.A: _autoplay = !_autoplay; break;
            case Key.B:
                _settings.JudgeMode = _settings.JudgeMode == "beat" ? "ms" : "beat";
                SaveSettings();
                break;
            case Key.G:
                _settings.GaugeMode = _settings.GaugeMode switch
                { "survival" => "classic", "classic" => "practice", _ => "survival" };
                SaveSettings();
                break;
            case Key.P:   // switch player (Tom ↔ Mia)
                StopPreview();
                _studioOpen = false;
                SaveSettings();
                _profileSel = Settings.ActiveProfile == "tom" ? 1 : 0;
                _profileKeys.Clear();   // same stale-width guard as the header chip
                _state = State.Profile;
                break;
            case Key.C:
            {
                DiffSlot? slot = SlotFor(_filtered[_menuIndex]);
                if (slot?.Ojn is not null) OpenCustomBox();
                else Flash("custom level — O2Jam songs only");
                break;
            }
            case Key.Enter or Key.KpEnter:
            {
                DiffSlot? slot = SlotFor(_filtered[_menuIndex]);
                if (slot is null) break;
                StartSong(slot);
                break;
            }
            case Key.Escape: MenuEscape(); break;
        }
    }

    /// <summary>Coarse paging tier: 10% of the library, so 718 songs is ~10 presses end to end.</summary>
    private int CoarseStep() => Math.Max(_pageSize + 1, _filtered.Count / 10);

    /// <summary>Move the list selection (±1 wraps, pages clamp) — shared with search mode.</summary>
    private void MoveSelection(int delta)
    {
        if (_filtered.Count == 0) return;
        _menuIndex = Math.Abs(delta) == 1
            ? (_menuIndex + delta + _filtered.Count) % _filtered.Count
            : Math.Clamp(_menuIndex + delta, 0, _filtered.Count - 1);
        ResetPreviewDwell();
    }

    /// <summary>Jump to the next song whose title starts with <paramref name="c"/>, wrapping.</summary>
    private void JumpToLetter(char c)
    {
        for (int i = 1; i <= _filtered.Count; i++)
        {
            int idx = (_menuIndex + i) % _filtered.Count;
            string title = _filtered[idx].Title;
            if (title.Length == 0 || char.ToUpperInvariant(title[0]) != c) continue;
            _menuIndex = idx;
            ResetPreviewDwell();
            return;
        }
        Flash($"NO SONG STARTS WITH {c}");
    }

    private ulong _quitArmedUntil;

    /// <summary>Menu Esc ladder: clear the active list modifiers first; quitting takes a
    /// second press within 1.5 s — one stray Esc must never kill the app.</summary>
    private void MenuEscape()
    {
        if (_similarTo is not null || _genreFilter.Length > 0 || _favoritesOnly || _searchQuery.Length > 0)
        {
            _similarTo = null;
            _genreFilter = "";
            _favoritesOnly = false;
            _searchQuery = "";
            ApplyFilter();
        }
        else if (Time.GetTicksMsec() < _quitArmedUntil)
        {
            GetTree().Quit();
        }
        else
        {
            _quitArmedUntil = Time.GetTicksMsec() + 1500;
            Flash("ESC AGAIN TO QUIT");
        }
    }

    private static string CharFromKey(InputEventKey key)
    {
        long unicode = key.Unicode;
        if (unicode is >= 32 and < 127) return ((char)unicode).ToString();
        return "";
    }

    /// <summary>
    /// The ONE way a song starts from the list, whichever device asked — Enter and a click go
    /// through here so they can never disagree about what happens next (the D4 lesson).
    ///
    /// On the CUSTOM tab that means asking for the level FIRST. The tab used to start straight
    /// away at whatever `−`/`=` had been nudged to, which for a song you had not nudged is the
    /// song's own hardest chart: you picked CUSTOM, you got HARD, and the only control that would
    /// have changed it lived in a footer hint. Choosing a level is the entire point of the tab,
    /// so the tab now asks.
    /// </summary>
    private void StartSong(DiffSlot slot)
    {
        // 2-player: choose a difficulty per player before the match starts
        if (DuoMode) { OpenDuoLevels(slot); return; }

        if (_diffFilter == CustomTab)
        {
            // only O2Jam songs can be remixed; SlotFor already hands back the chart as written
            // for the rest, so say why rather than opening a box that cannot deliver
            if (slot.Ojn is null) Flash("CUSTOM LEVEL — O2JAM SONGS ONLY, PLAYING AS WRITTEN");
            else { OpenCustomBox(); return; }
        }
        Activate(slot);
    }

    /// <summary>Open the level box, pre-filled with the level this song would otherwise play at —
    /// so Enter alone is "the default", and typing over it is the choice. That default is the
    /// song's hardest chart, which is the number to move up and down FROM.</summary>
    private void OpenCustomBox()
    {
        _customMode = true;
        _customInput = CustomLevelFor(_filtered[_menuIndex]).ToString();
    }

    private void StartCustom(int level)
    {
        DiffSlot? baseSlot = SlotFor(_filtered[_menuIndex]);
        if (baseSlot?.Ojn is null) return;
        var custom = new DiffSlot
        {
            SongTitle = baseSlot.SongTitle,
            DiffName = $"C{level}",
            Level = level,
            Notes = baseSlot.Notes,
            Ojn = baseSlot.Ojn,
            OjnDiff = baseSlot.OjnDiff,
            Bpm = baseSlot.Bpm,
            DurationSec = baseSlot.DurationSec,
            CustomLevel = level,
        };
        Activate(custom);
    }

    /// <summary>§5: menu rows fade in with a ~20 ms per-row stagger over Base ms (alpha only).</summary>
    private float MenuRowAlpha(int visibleRow) =>
        Math.Clamp((Time.GetTicksMsec() - _menuAnimStart - visibleRow * 20f) / UiTokens.Base, 0f, 1f);

    /// <summary>Detail-pane data row: micro-label left, Plex value right-aligned (§2.2 idiom).</summary>
    private float DetailRow(float x, float y, float w, string label, string value, Color? colour = null)
    {
        UiTokens.MicroLabel(this, new Vector2(x, y), label);
        DrawString(_font, new Vector2(x, y), value, HorizontalAlignment.Right, (int)w, UiTokens.Data,
            colour ?? UiTokens.Text);
        return y + 24;
    }

    /// <summary>Compact age for the "recent" sort column: 5h / 2d / 3w / 1y / — .</summary>
    private static string AgeLabel(DateTime? when)
    {
        if (when is not DateTime t || t == DateTime.MinValue) return "—";
        // history rows carry LOCAL times, the boot gate's last-played carries UTC. Subtracting a
        // UTC stamp from DateTime.Now read an hour old all through British summer — "1h" for a run
        // that had just finished — so normalise rather than assume either one.
        if (t.Kind == DateTimeKind.Utc) t = t.ToLocalTime();
        double days = (DateTime.Now - t).TotalDays;
        return days < 1 ? $"{Math.Max(1, (int)((DateTime.Now - t).TotalHours))}h"
            : days < 28 ? $"{(int)days}d"
            : days < 365 ? $"{(int)(days / 7)}w"
            : $"{(int)(days / 365)}y";
    }

    /// <summary>Density curve for the sparkline (§3) — OjnConverter.Convert is fast (no OJM
    /// decode), so curves are computed on demand behind a small LRU cache keyed path|diff.</summary>
    private float[]? GetDensityCurve(DiffSlot slot)
    {
        string? key = slot.Ojn is not null ? $"{slot.Ojn.SourcePath}|{slot.OjnDiff}"
            : slot.LibraryPath is not null ? $"{slot.LibraryPath}|lib"
            : slot.TestChart is not null ? $"{slot.ChartKey}|test"
            : null;
        if (key is null) return null;               // BMS: a full parse is not sparkline-cheap
        if (_curveCache.TryGetValue(key, out float[]? cached))
        {
            _curveOrder.Remove(key);
            _curveOrder.Add(key);                    // touch — LRU, exactly as CacheOjn does
            return cached.Length > 0 ? cached : null;
        }
        float[] curve = Array.Empty<float>();
        try
        {
            Chart? chart = slot.TestChart ?? (slot.Ojn is not null ? OjnConverter.Convert(slot.Ojn, slot.OjnDiff).Chart : null);
            if (chart is not null) curve = ChartAnalysis.DensityCurve(chart);
        }
        catch (Exception e) { GD.PushWarning($"density curve: {e.Message}"); }
        _curveCache[key] = curve;                    // empty = negative cache (don't retry per frame)
        _curveOrder.Add(key);
        // 96 floats per curve (384 bytes), so 64 of them is ~24 KB — a FIFO of 16 meant paging
        // down 17 rows and back re-read and re-parsed every OJN file on the way
        while (_curveOrder.Count > 64)
        {
            _curveCache.Remove(_curveOrder[0]);
            _curveOrder.RemoveAt(0);
        }
        return curve.Length > 0 ? curve : null;
    }

    /// <summary>Song select (§4.2): list 60% / detail 40%, separated by whitespace, flat void.</summary>
    private void DrawMenu()
    {
        EnsureRowSlots();   // one slot resolution per view, not one per row per frame
        Font data = _font;
        Font disp = UiTokens.Display;
        const float margin = 48, gap = 48;
        float listW = MathF.Round((_w - margin * 2 - gap) * 0.60f);
        float listRight = margin + listW;
        float detailX = listRight + gap;
        float detailW = _w - margin - detailX;

        // ---- header: wordmark · EX/NX/HX tabs · search · counts/sort · mode readout ----
        const float headBase = 44;
        DrawWordmark(new Vector2(margin, headBase));

        // who's playing + settings — pinned top-right, always visible and clickable. Under
        // ~1000 px the labels alone are ~270 px and the search field has nowhere left to go, so
        // both buttons drop to their icon (still full size, still clickable).
        bool compactHeader = _w < 1000;
        // The theme studio dock owns the right edge (same reason the footer legend stands down for
        // it below). These buttons live under it: drawn anyway, the dock slices CALIBRATE clean
        // through the middle of the word, and the part still showing is a target that does nothing
        // — the dock swallows the click. So while it is open they are not drawn AT ALL and their
        // hit rects are cleared, and the search field anchors to the dock edge instead.
        if (_studioOpen)
        {
            _profileChipRect = new Rect2();
            _settingsBtnRect = new Rect2();
            _calibrateBtnRect = new Rect2();
        }
        else
        {
            DrawProfileChip(_w - margin, headBase - 26);
            DrawSettingsButton(_profileChipRect.Position.X - 12, headBase - 26, compactHeader);
            // calibration is the MACHINE's, and Settings.Save drops the shared write for anyone but
            // Tom — so for anyone else the button is not drawn and its hit rect is cleared, rather
            // than trapping a player in a tapping test that throws the answer away
            if (Settings.ActiveProfile == "tom")
                DrawCalibrateButton(_settingsBtnRect.Position.X - 12, headBase - 26, compactHeader);
            else
                _calibrateBtnRect = new Rect2();
        }
        float headerLeft = _studioOpen ? _w - StudioDockW
            : _calibrateBtnRect.Size.X > 0
                ? _calibrateBtnRect.Position.X : _settingsBtnRect.Position.X;

        // O2Jam's own EX/NX/HX for Tom; plain English for a reader who has never seen the game.
        // Mia gets exactly the three her footer promises — a fourth tab of raw level numbers is
        // not "easy/normal/hard", and one ← press used to land her on it.
        string[] baseTabs = Settings.ActiveProfile == "tom" ? DiffNames : KidTabs;
        float tx = margin + 176;
        for (int i = 0; i < TabCount; i++)
        {
            bool on = i == _diffFilter;
            bool custom = i == CustomTab;
            // a custom level the session will ignore (library/BMS song) is never printed as a
            // number — the tab stays muted and says only what it is
            DiffSlot? tabSlot = custom ? RowSlot(_menuIndex) : null;
            bool customLive = custom && tabSlot?.CustomLevel > 0;
            string label = !custom ? baseTabs[i]
                : customLive ? $"CUSTOM {CustomLevelFor(_filtered[_menuIndex])}" : "CUSTOM";
            DrawString(data, new Vector2(tx, headBase), label, HorizontalAlignment.Left, -1, UiTokens.Data,
                custom && !customLive ? UiTokens.Muted : on ? UiTokens.Text : UiTokens.Muted);
            float tw = data.GetStringSize(label, HorizontalAlignment.Left, -1, UiTokens.Data).X;
            // active tab = selected element, hardcoded signal accent (base UI never themes)
            if (on) DrawRect(new Rect2(tx, headBase + 8, tw, 2), UiTokens.ProfileSignal);
            var tab = new Rect2(tx - 6, headBase - 16, tw + 12, 26);
            if (i < _tabRects.Length) _tabRects[i] = tab;
            int idx = i;
            Zone(tab, () => { _diffFilter = idx; ResetPreviewDwell(); });
            tx += tw + 24;
        }
        for (int i = TabCount; i < _tabRects.Length; i++) _tabRects[i] = new Rect2();

        // The field is anchored from BOTH sides — the right edge of the tab strip and the left
        // edge of the header buttons — so it can never grow underneath a button or across the
        // tabs. It used to be a fixed 240 px hung off the list edge, which at 720p put CALIBRATE
        // straight through it. Below its 96 px minimum the row genuinely has no space for a
        // field, so it is not drawn AT ALL (and its hit rect is cleared — no phantom target):
        // Ctrl+F and '/' still search, and the query is echoed under the counts instead.
        float searchRoom = Math.Min(listRight, headerLeft - 12) - (tx + 12);
        bool searchField = searchRoom >= 96;
        if (searchField)
        {
            float searchW = Math.Min(240, searchRoom);
            float searchX = Math.Min(listRight - searchW, headerLeft - 12 - searchW);
            // a real field: a surface you can click, not a hint floating in space
            _searchBoxRect = new Rect2(searchX, headBase - 20, searchW, 30);
            Zone(_searchBoxRect, StartSearch);
            DrawRect(_searchBoxRect, UiTokens.Raise);
            if (!_searchMode) HoverFill(_searchBoxRect, onRaise: true);
            if (_searchMode || _searchQuery.Length > 0)
            {
                DrawString(data, new Vector2(searchX + 10, headBase), _searchQuery + (_searchMode ? "_" : ""),
                    HorizontalAlignment.Left, (int)searchW - 20, UiTokens.Data,
                    _searchMode ? UiTokens.Text : UiTokens.Muted);
                DrawRect(new Rect2(searchX, headBase + 9, searchW, 2),
                    _searchMode ? UiTokens.ProfileSignal : UiTokens.Rule);
            }
            else
            {
                DrawString(data, new Vector2(searchX + 10, headBase), "search", HorizontalAlignment.Left, -1,
                    UiTokens.Data, UiTokens.Muted);
                DrawString(data, new Vector2(searchX, headBase), "Ctrl+F", HorizontalAlignment.Right,
                    (int)searchW - 10, UiTokens.Micro, UiTokens.Muted);
            }
        }
        else
        {
            _searchBoxRect = new Rect2();
            if (_searchMode || _searchQuery.Length > 0)
                DrawString(data, new Vector2(margin, 88), $"SEARCH {_searchQuery}{(_searchMode ? "_" : "")}",
                    HorizontalAlignment.Left, (int)listW, UiTokens.Micro,
                    _searchMode ? UiTokens.ProfileSignal : UiTokens.Muted);
        }

        if (Settings.ActiveProfile == "tom")
        {
            UiTokens.MicroLabel(this, new Vector2(margin, 72),
                $"{_filtered.Count} songs · {Math.Min(_menuIndex + 1, _filtered.Count)}/{Math.Max(1, _filtered.Count)} · sort {SortNames[_sortMode]} {(_sortDesc ? "↓" : "↑")}");
            DrawString(data, new Vector2(margin, 72),
                $"{_settings.GaugeMode} · {_settings.JudgeMode} judge".ToUpperInvariant(),
                HorizontalAlignment.Right, (int)listW, UiTokens.Micro, UiTokens.Muted);
        }
        else
        {
            DrawString(data, new Vector2(margin, 72), KidCountsLine(), HorizontalAlignment.Left, -1,
                UiTokens.MicroFor, UiTokens.MutedFor);
        }

        // The run you walked away from, so a 722-row list opens with a reference point and the
        // cursor's position is explained rather than mysterious. On a narrow window the search
        // echo owns this line, and the echo is the live thing — so this stands down for it.
        // Mia gets the shelf count on the line above instead; she cannot read a date anyway.
        if (!Settings.IsMia && (searchField || (!_searchMode && _searchQuery.Length == 0))
            && LastSessionLine() is { Length: > 0 } lastSession)
            DrawString(data, new Vector2(margin, 88), lastSession, HorizontalAlignment.Left,
                (int)(listW * 0.55f), UiTokens.MicroFor, UiTokens.MutedFor);

        // live mode flags — the one place amber belongs in this header (§2.1: live data only).
        // Nothing is built at all in the usual case where no flag is set.
        if (_endless || _autoplay || _favoritesOnly || _genreFilter.Length > 0 || _similarTo is not null)
        {
            var live = new List<string>();
            if (_endless) live.Add("endless");
            if (_autoplay) live.Add("autoplay");
            if (_favoritesOnly) live.Add("favourites");
            if (_genreFilter.Length > 0) live.Add($"genre {_genreFilter}");
            if (_similarTo is not null) live.Add($"similar{(_similarIsAudio ? " (sound)" : "")} → {_similarTo.Title}");
            DrawString(data, new Vector2(margin, 88), string.Join(" · ", live).ToUpperInvariant(),
                HorizontalAlignment.Right, (int)listW, UiTokens.Micro, UiTokens.Signal);
        }

        // ---- song list: 44 px rows, selection = raise fill + 2 px signal rule on the left ----
        const float rowH = 44;
        const float listTop = 104;
        const float footerH = 64;
        if (_filtered.Count == 0)
        {
            // name the filters that emptied the view so the recovery key is obvious
            var blockers = new List<string>();
            if (_searchQuery.Length > 0) blockers.Add($"search \"{_searchQuery}\"");
            if (_genreFilter.Length > 0) blockers.Add($"genre {_genreFilter}");
            if (_favoritesOnly) blockers.Add("favourites");
            string what = blockers.Count > 0 ? " " + string.Join(" · ", blockers) : "";
            DrawString(data, new Vector2(margin, listTop + 32), $"no songs match{what} — Esc clears filters",
                HorizontalAlignment.Left, -1, UiTokens.Body, UiTokens.Muted);
        }
        int maxVisible = Math.Max(4, (int)((_h - listTop - footerH) / rowH));
        _pageSize = maxVisible;   // PageUp/PageDown move exactly what the eye sees
        int first = Math.Max(0, Math.Min(_menuIndex - maxVisible / 2, _filtered.Count - maxVisible));
        // hit geometry for the mouse — taken from the same numbers that draw the rows
        _rowHeight = rowH;
        _rowFirst = first;
        _listRect = new Rect2(margin, listTop, listW,
            rowH * Math.Min(maxVisible, Math.Max(0, _filtered.Count - first)));
        bool kid = Settings.ActiveProfile != "tom";
        string sortKey = SortNames[_sortMode];
        int keys = _settings.Keys;
        for (int i = first; i < Math.Min(_filtered.Count, first + maxVisible); i++)
        {
            SongEntry entry = _filtered[i];
            float top = listTop + (i - first) * rowH;
            float alpha = MenuRowAlpha(i - first);
            bool selected = i == _menuIndex;
            var row = new Rect2(margin, top, listW, rowH);
            int idx = i;
            // click selects, clicking the selected row plays it — recorded as it is drawn
            Zone(row, () =>
            {
                if (idx != _menuIndex) { _menuIndex = idx; ResetPreviewDwell(); return; }
                if (RowSlot(idx) is not { } pick) return;
                StartSong(pick);
            });
            if (selected)
            {
                _selectedRowRect = row;
                DrawRect(row, Fade(UiTokens.Raise, alpha));
                DrawRect(new Rect2(margin, top, 2, rowH), Fade(UiTokens.ProfileSignal, alpha));
            }
            else HoverFill(row);
            float titleY = top + 19, subY = top + 36;

            DiffSlot? slot = RowSlot(i);
            if (slot is null) continue;
            // On the shelf the star is the ACCENT one (pink in her profile): a row up here is one
            // she starred or one she has played, and it is the only visible answer her ★ gets.
            // Below the boundary — and in every other profile — the favourite star is unchanged.
            if (i < _kidShelf)
                DrawString(data, new Vector2(margin + 10, titleY), "★", HorizontalAlignment.Left, -1,
                    UiTokens.MicroFor, Fade(UiTokens.ProfileSignal, alpha));
            else if (_favKeys.Contains(entry.FavouriteKey))
                DrawString(data, new Vector2(margin + 10, titleY), "★", HorizontalAlignment.Left, -1,
                    UiTokens.Micro, Fade(UiTokens.Muted, alpha));
            // the ● "you have played this" marker is per WIDTH: your 7-key history is not a
            // record of the 3-key fold, and vice versa
            if (_bests.ContainsKey(slot.KeyAt(keys)))
                DrawString(data, new Vector2(margin + 10, subY), "●", HorizontalAlignment.Left, -1,
                    UiTokens.Micro, Fade(UiTokens.Muted, alpha));

            // a pre-reader picks a song by its picture, not by 718 rows of text — same cache the
            // detail pane uses, one 36 px thumbnail per row, only for the profiles that need it.
            // The column is reserved for every row so a coverless song doesn't stagger the titles.
            float textX = margin + 32;
            if (kid)
            {
                if (entry.CoverSource is not null && GetCover(entry.CoverSource) is { } thumb)
                    DrawTextureRect(thumb, new Rect2(textX, top + 4, 36, 36), false,
                        Colors.White with { A = alpha });
                textX += 44;
            }

            const float badgeW = 40, notesW = 64;
            float badgesX = listRight - 16 - badgeW * 3;
            float notesX = badgesX - 16 - notesW;
            float titleW = notesX - textX - 16;
            DrawString(disp, new Vector2(textX, titleY), entry.Title, HorizontalAlignment.Left, (int)titleW,
                UiTokens.Body, Fade(UiTokens.Text, alpha));
            DrawString(data, new Vector2(textX, subY), entry.Artist, HorizontalAlignment.Left, (int)titleW,
                UiTokens.Data, Fade(UiTokens.Muted, alpha));
            // the data column carries whatever the list is ORDERED by — a bpm sort that shows
            // note counts looks arbitrary and makes neighbours impossible to compare
            string cell = sortKey switch
            {
                "bpm" => $"{slot.Bpm:F0}",
                "recent" => AgeLabel(BestOf(entry)?.LastPlayed),
                "best acc" => BestOf(entry) is { } acc ? $"{acc.BestAcc:P1}" : "—",
                _ => $"{slot.Notes}",
            };
            DrawString(data, new Vector2(notesX, titleY), cell, HorizontalAlignment.Right, (int)notesW,
                UiTokens.Data, Fade(UiTokens.Muted, alpha));
            // difficulty badges in FIXED columns keyed by name, so the grid stops shimmering as
            // you scroll and a blank column under the active tab exposes a silent fallback
            bool named = entry.NamedDiffs;
            for (int si = 0; si < 3; si++)
            {
                DiffSlot? ds = entry.BadgeSlots[si];
                if (ds is null)
                {
                    if (named)
                        DrawString(data, new Vector2(badgesX + si * badgeW, titleY), "·",
                            HorizontalAlignment.Right, (int)badgeW - 8, UiTokens.Data,
                            Fade(UiTokens.Muted with { A = 0.5f }, alpha));
                    continue;
                }
                Color badge = UiTokens.DifficultyColor(ds.Level) with { A = ds == slot ? 1f : 0.35f };
                DrawString(data, new Vector2(badgesX + si * badgeW, titleY), $"{ds.Level:F0}",
                    HorizontalAlignment.Right, (int)badgeW - 8, UiTokens.Data, Fade(badge, alpha));
            }
        }

        // where her songs end and the rest of the library begins. One hairline drawn ON the row
        // boundary — no row is consumed, so _rowHeight/_rowFirst and the mouse hit test are
        // exactly as they were.
        if (_kidShelf > first && _kidShelf < first + maxVisible && _kidShelf < _filtered.Count)
            DrawRect(new Rect2(margin, listTop + (_kidShelf - first) * rowH, listW, 1),
                UiTokens.ProfileSignal with { A = 0.45f });

        // where you are in 718 rows — a 2 px track on the list's right edge
        if (_filtered.Count > maxVisible)
        {
            float trackH = maxVisible * rowH;
            float thumbH = MathF.Max(12, maxVisible / (float)_filtered.Count * trackH);
            float thumbY = listTop + first / (float)_filtered.Count * trackH;
            DrawRect(new Rect2(listRight - 2, listTop, 2, trackH), UiTokens.Rule);
            DrawRect(new Rect2(listRight - 2, thumbY, 2, thumbH), UiTokens.Muted);
        }

        // ---- detail pane (§4.2): cover · density sparkline · data grid ----
        // while the studio dock is open the pane is replaced by a live specimen of the
        // style being edited — the sliders visibly move/scale/fade the exact thing they
        // edit (numbers-only combo + judgement word, so no theme rule is violated)
        if (_studioOpen)
        {
            ThemeProfile prof = ActiveProfile();
            ComboStyles.ComboStyle spec = ComboStyles.Get(prof.ComboStyle);
            float bandCx = (listRight + (_w - StudioDockW)) / 2;
            // sized to the band (not 1:1) so the whole 0.5–2.0 scale range stays visible
            float specSize = (_w - StudioDockW - listRight) * 0.3f * (float)prof.ComboScale;
            // the two POSITION rows move the specimen too, at the same ±300 → band fraction the
            // in-song HUD uses. Without this they were sliders you could watch do nothing:
            // the number in the dock changed and no pixel on the screen did.
            float bandH = _h * 0.34f;
            float comboCy = bandH + (float)prof.ComboY * (_h * 0.10f / 300f);
            float wordCy = bandH + specSize * 0.9f + (float)prof.JudgeY * (_h * 0.10f / 300f);
            ComboStyles.Draw(this, spec, "234", new Vector2(bandCx, comboCy),
                specSize, (float)prof.ComboOpacity, 1, 0f, 0f);
            ComboStyles.DrawWord(this, spec, "COOL", new Vector2(bandCx, wordCy),
                (int)MathF.Round(UiTokens.JudgementSize * (float)prof.JudgeScale),
                ComboStyles.WordColor(spec, 1, JudgementTier.Cool));
        }
        else if (_filtered.Count > 0)
        {
            SongEntry sel = _filtered[_menuIndex];
            DiffSlot? infoSlot = RowSlot(_menuIndex);
            float dy = listTop;
            if (sel.CoverSource is not null && GetCover(sel.CoverSource) is { } cover)
            {
                float coverSize = MathF.Min(detailW, 240);
                // preserve the texture aspect — O2Jam covers are 800×600, never square
                float coverH = coverSize * cover.GetHeight() / cover.GetWidth();
                DrawTextureRect(cover, new Rect2(detailX, dy, coverSize, coverH), false);
                dy += coverH + 24;
            }
            if (infoSlot is not null)
            {
                if (GetDensityCurve(infoSlot) is { } curve)
                {
                    UiTokens.MicroLabel(this, new Vector2(detailX, dy), "density");
                    UiKit.Waveform(this, new Rect2(detailX, dy + 8, detailW, 48), curve, 0f);
                    dy += 80;
                }
                dy += 16;
                dy = DetailRow(detailX, dy, detailW, "bpm", $"{infoSlot.Bpm:F0}");
                dy = DetailRow(detailX, dy, detailW, "length", $"{infoSlot.DurationSec / 60}:{infoSlot.DurationSec % 60:D2}");
                dy = DetailRow(detailX, dy, detailW, "notes", $"{infoSlot.Notes}");
                // name the difficulty whenever it is NOT the tab you are standing on: the tab
                // silently falls back, and Enter plays what this row says, not what the tab says
                bool fellBack = infoSlot.DiffName != DiffNames[Math.Clamp(_diffFilter, 0, 2)]
                    && Array.IndexOf(DiffNames, infoSlot.DiffName) >= 0;
                dy = fellBack
                    ? DetailRow(detailX, dy, detailW, "level", $"{infoSlot.Level:F0} — {infoSlot.DiffName}", UiTokens.Muted)
                    : DetailRow(detailX, dy, detailW, "level", $"{infoSlot.Level:F0}");
                if (GenreOf(sel).Length > 0) dy = DetailRow(detailX, dy, detailW, "genre", GenreOf(sel));
                UiKit.Hairline(this, detailX, dy - 8, detailW);
                dy += 8;
                // your best AT THIS WIDTH — a 3-key fold and its 7-key original are not the
                // same chart, and pooling them hid the harder record behind the easier one
                if (_bests.TryGetValue(infoSlot.KeyAt(keys), out BestStats? best))
                {
                    // the no-miss clear is the achievement in this genre, so it rides on the
                    // grade row itself rather than being one more number further down
                    dy = DetailRow(detailX, dy, detailW, "best",
                        GradeScale.ForAccuracy(best.BestAcc) + (best.FullCombo ? "  ·  FC" : ""));
                    dy = DetailRow(detailX, dy, detailW, "acc", $"{best.BestAcc:P1}");
                    dy = DetailRow(detailX, dy, detailW, "max combo", $"{best.BestCombo}");
                    dy = DetailRow(detailX, dy, detailW, "plays", $"{best.Plays}");
                }
                else
                {
                    dy = DetailRow(detailX, dy, detailW, "best", "—");
                }
                if (_previewActive)
                    DrawString(data, new Vector2(detailX, dy + 8), "PREVIEW", HorizontalAlignment.Left, -1,
                        UiTokens.Micro, UiTokens.Signal);
            }
        }

        // ---- custom-level input (C on an O2Jam song) ----
        // ABOVE the studio's early return, not below it: the box is centred and nowhere near the
        // dock's right-edge column, but it used to be drawn after the `return` — so opening the
        // dock over it left MenuInput still swallowing every keystroke into a box that was not on
        // screen, with no caret, no hints and no dismiss zone. Both orders reached that state.
        if (_customMode)
        {
            const float cw = 400, ch = 152;
            float cx = MathF.Round((_w - cw) / 2), cy = MathF.Round(_h * 0.32f);
            // a modal is modal: clicking outside dismisses it, and nothing behind it takes the
            // click. The list underneath used to start a song with the box still armed.
            ZoneBlocker(() => _customMode = false);
            Zone(new Rect2(cx, cy, cw, ch), () => { });
            DrawRect(new Rect2(cx, cy, cw, ch), UiTokens.Raise);
            DrawRect(new Rect2(cx, cy, 2, ch), UiTokens.ProfileSignal);

            SongEntry? forSong = _menuIndex >= 0 && _menuIndex < _filtered.Count ? _filtered[_menuIndex] : null;
            UiTokens.MicroLabel(this, new Vector2(cx + 20, cy + 26), "play this song at level");
            if (forSong is not null)
                DrawString(data, new Vector2(cx + 20, cy + 46), forSong.Title, HorizontalAlignment.Left,
                    (int)(cw - 40), UiTokens.Data, UiTokens.Text);

            // the number is the hero of this box — it is the one thing being asked for
            DrawString(UiTokens.Display, new Vector2(cx + 20, cy + 92), $"{_customInput}_",
                HorizontalAlignment.Left, -1, UiTokens.Section, UiTokens.ProfileSignal);
            // and the reference point beside it: what the song's own hardest chart is, so the
            // number you type means something before you have played it
            if (forSong is not null && forSong.Slots.Count > 0)
            {
                int hardest = (int)Math.Clamp(Math.Round(forSong.Slots.Max(sl => sl.Level)), 1, 60);
                DrawString(data, new Vector2(cx + 20, cy + 114),
                    $"1–60 · this song's hardest chart is {hardest}", HorizontalAlignment.Left,
                    (int)(cw - 40), UiTokens.Data, UiTokens.Muted);
            }
            UiKit.KeyRow(this, data, new Vector2(cx + 20, cy + 136), CustomBoxHints);
        }

        // ---- footer: plain muted key legend, no fills, no rules (§4.2) ----
        if (_studioOpen) return;   // the dock owns the right edge; a clipped legend reads as broken
        // the FOOTER is chosen on the denylist, not on "not Tom": the duo profile keeps every
        // shortcut MenuInput accepts, so it gets the legend that names them. Only Mia's five
        // denied letters (A B E G V) are actually gone.
        if (Settings.IsMia)
        {
            UiKit.KeyRow(this, data, new Vector2(margin, _h - 40), KidFooter);
        }
        else
        {
            float fy = _h - 58;
            UiKit.KeyRow(this, data, new Vector2(margin, fy), FooterNav);
            // the CUSTOM tab's level is nudged with −/=; that hint belongs where the key is live
            UiKit.KeyRow(this, data, new Vector2(margin, fy + 18),
                _diffFilter == CustomTab ? FooterListCustom : FooterList);
            UiKit.KeyRow(this, data, new Vector2(margin, fy + 36), FooterModes());
        }
        if (_menuError.Length > 0)
            DrawString(data, new Vector2(margin, _h - 78), $"load error: {_menuError}", HorizontalAlignment.Left,
                (int)(_w - margin * 2), UiTokens.Micro, UiTokens.Text);

    }

    // Static footer legends: the menu redraws at 240 fps and only the judge/gauge captions carry
    // a live value. Every key here is one MenuInput actually accepts.
    private static readonly (string, string)[] KidFooter =
        { ("↑↓", "pick"), ("←→", "easy/normal/hard"), ("Enter", "play"), ("Esc", "back") };
    private static readonly (string, string)[] FooterNav =
    {
        ("↑↓", "pick"), ("Enter", "play"), ("←→", "difficulty"), ("PgUp/PgDn", "page"),
        ("^PgUp/PgDn", "×10"), ("Home/End", "ends"), ("/", "search"), ("⇧A-Z", "jump"),
    };
    private static readonly (string, string)[] FooterList =
    {
        ("O", "sort"), ("⇧O", "asc/desc"), ("Tab", "genre ±"), ("S", "similar"), ("C", "custom"),
        ("F", "fav"), ("V", "fav view"),
    };
    private static readonly (string, string)[] FooterListCustom =
    {
        ("Enter", "pick a level"), ("−=", "nudge it"), ("O", "sort"), ("Tab", "genre ±"), ("S", "similar"),
        ("F", "fav"), ("V", "fav view"),
    };
    private static readonly (string, string)[] CustomBoxHints =
        { ("0-9", "type"), ("Enter", "play"), ("Esc", "back") };

    private string _kidCountsText = "";
    private int _kidCountsShelf = -1, _kidCountsTotal = -1;

    /// <summary>The counts line for the profiles that do not get Tom's sort readout. When the
    /// shelf is in play it names it — "12 songs you've played" is progress a pre-reader can see
    /// go up, and it says out loud why the top of the list is not alphabetical.</summary>
    private string KidCountsLine()
    {
        if (_kidCountsShelf == _kidShelf && _kidCountsTotal == _filtered.Count) return _kidCountsText;
        _kidCountsShelf = _kidShelf;
        _kidCountsTotal = _filtered.Count;
        return _kidCountsText = (_kidShelf > 0
            ? $"{_kidShelf} songs you've played · {_filtered.Count} songs"
            : $"{_filtered.Count} songs · press Enter to play").ToUpperInvariant();
    }

    private (string, string)[]? _footerModes;
    private string _footerModesFor = "";

    /// <summary>The mode row, rebuilt only when the two live captions change.</summary>
    private (string, string)[] FooterModes()
    {
        string modes = $"{_settings.JudgeMode}|{_settings.GaugeMode}|{Settings.ActiveProfile}";
        if (_footerModes is not null && _footerModesFor == modes) return _footerModes;
        _footerModesFor = modes;
        // the duo profile's settings screen already drops the two rows a race ignores (d6057e9);
        // the legend may not go on naming their keys here, because a legend that advertises a key
        // that changes nothing is the same dead switch one screen over
        var rows = new List<(string, string)> { ("A", "autoplay") };
        if (!Settings.IsDuo) rows.Add(("E", "endless"));
        rows.Add(("B", $"judge {_settings.JudgeMode}"));
        if (!Settings.IsDuo) rows.Add(("G", $"gauge {_settings.GaugeMode}"));
        rows.AddRange(new (string, string)[]
        {
            ("T", "stats"), ("P", "switch player"),
            ("F1", "settings"), ("F2", "studio"), ("F5", "rescan"), ("Esc", "quit"),
        });
        return _footerModes = rows.ToArray();
    }

    /// <summary>Widest a cover is ever drawn (the detail pane caps at 240; Mia's rows are 36).</summary>
    private const int CoverMaxWidth = 320;

    private ImageTexture? GetCover(OjnHeader header)
    {
        if (_coverCache.TryGetValue(header.SourcePath, out ImageTexture? cached))
        {
            _coverOrder.Remove(header.SourcePath);
            _coverOrder.Add(header.SourcePath);   // touch — LRU, exactly as CacheOjn does
            return cached;
        }
        ImageTexture? tex = null;
        try
        {
            byte[]? bytes = OjnParser.ReadCover(header);
            if (bytes is not null)
            {
                var img = new Image();
                if (img.LoadJpgFromBuffer(bytes) != Error.Ok && img.LoadPngFromBuffer(bytes) != Error.Ok)
                    img = null!;
                if (img is not null)
                {
                    // shrink BEFORE uploading (never enlarge): an 800×600 decode is ~1.9 MB of
                    // texture held to fill a 240 px pane and a 36 px row. The aspect is kept —
                    // the pane reads the drawn height back off the texture.
                    if (img.GetWidth() > CoverMaxWidth)
                        img.Resize(CoverMaxWidth,
                            Math.Max(1, img.GetHeight() * CoverMaxWidth / img.GetWidth()),
                            Image.Interpolation.Bilinear);
                    tex = ImageTexture.CreateFromImage(img);
                }
            }
        }
        catch (Exception e) { GD.PushWarning($"cover load: {e.Message}"); }
        _coverCache[header.SourcePath] = tex;
        _coverOrder.Add(header.SourcePath);
        while (_coverOrder.Count > 48)
        {
            // dispose on evict so the native texture frees immediately (commit-limited machine)
            if (_coverCache.Remove(_coverOrder[0], out ImageTexture? old)) old?.Dispose();
            _coverOrder.RemoveAt(0);
        }
        return tex;
    }
}
