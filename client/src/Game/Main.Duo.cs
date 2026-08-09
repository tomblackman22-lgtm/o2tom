using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

// Two players on one keyboard: the pre-game duo level screen, the duo results screen and the
// duo race-record history.
public partial class Main : Node2D
{
    /// <summary>
    /// Build each duo side's chart at its own difficulty. With OJN keysound data the real chart
    /// remixer regenerates the notechart at the target level (the same engine as solo custom
    /// levels), so level 30 vs level 3 of one song is a genuine difficulty gap rather than a
    /// thinned copy. Songs with no remixable data fall back to spacing-based thinning.
    /// </summary>
    private (Chart left, Chart right) BuildDuoCharts(Chart source, OjnPlayableChart? playable, double songLevel)
    {
        int l1 = _settings.DuoChartLevel1, l2 = _settings.DuoChartLevel2;
        int p1Keys = _settings.Keys, p2Keys = Math.Clamp(_settings.DuoPlayer2Keys, 3, 7);
        Chart leftSrc = source, rightSrc = source;

        if (playable is not null && songLevel > 0)
        {
            if (l1 > 0 && Math.Abs(l1 - songLevel) >= 1)
                leftSrc = ChartRemixer.Remix(playable, songLevel, l1).Chart;
            if (l2 > 0 && Math.Abs(l2 - songLevel) >= 1)
                rightSrc = ChartRemixer.Remix(playable, songLevel, l2).Chart;
        }

        Chart left = DuoChart.ToLanes(leftSrc, p1Keys);
        Chart right = DuoChart.ToLanes(rightSrc, p2Keys);

        // A breathing-room floor, applied to whichever path produced the chart. The remixer's own
        // thinning keeps a quarter of the notes PLUS every long note, with no minimum gap — a
        // level-1 pick against a level-60 song was still a quarter of an expert chart, and the
        // no-keysound-data fallback was the EASIER of the two. ChartRemixer's 0.25 floor is left
        // alone: solo custom levels rely on it.
        left = ThinToLevel(left, l1, songLevel);
        right = ThinToLevel(right, l2, songLevel);

        // the terms this race was actually run on — the results screen and the history line get
        // these, not the two settings flags that nothing reads
        _raceP1Keys = p1Keys; _raceP2Keys = p2Keys;
        _raceP1Level = songLevel > 0 ? l1 : 0;
        _raceP2Level = songLevel > 0 ? l2 : 0;
        return (left, right);
    }

    /// <summary>Space a side's notes out when its chosen level is well below the song's own.
    /// 4 levels down is 360 ms between notes; the far end of the range is 800 ms.</summary>
    private static Chart ThinToLevel(Chart chart, int level, double songLevel)
    {
        if (level <= 0 || songLevel <= 0 || songLevel - level < 4) return chart;
        return DuoChart.Thin(chart, Math.Clamp(180 + (songLevel - level) * 45, 0, 800));
    }

    /// <summary>Open the per-player level boxes for a duo match, seeded from the song's own level.</summary>
    private void OpenDuoLevels(DiffSlot slot)
    {
        _duoPendingSlot = slot;
        _duoLevelOpen = true;
        _duoLevelSide = 0;
        _duoLevelsUnavailable = slot.Level <= 0;
        // both cursors, not one: each box opens on its own difficulty row
        _duoLevelField[0] = _duoLevelField[1] = _duoLevelsUnavailable ? 1 : 0;
        int songLevel = (int)Math.Clamp(Math.Round(slot.Level), 1, 60);
        // BEFORE the re-seed, not after. Escape restores this tuple, so a snapshot taken after the
        // clamp below made the clamp survive the cancel — and the clamp is one-way, because
        // re-opening a harder song re-seeds player 1 and leaves player 2 wherever the easy song
        // pushed her. Browsing past a level-8 chart and backing straight out permanently lowered
        // Mia's difficulty, and the next save from any source wrote it to disk.
        _duoLevelSnapshot = (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
            _settings.KeyCount, _settings.DuoPlayer2Keys);
        // re-seed per SONG: player 1 back to "as written", player 2 clamped into range
        if (_duoLevelSeededFor != slot.ChartKey && !_duoLevelsUnavailable)
        {
            _duoLevelSeededFor = slot.ChartKey;
            _settings.DuoChartLevel1 = songLevel;
            _settings.DuoChartLevel2 = Math.Clamp(_settings.DuoChartLevel2, 1, songLevel);
        }
        if (_settings.DuoChartLevel1 < 0) _settings.DuoChartLevel1 = songLevel;
        if (_settings.DuoChartLevel2 < 1) _settings.DuoChartLevel2 = 3;
    }

    /// <summary>Move between one box's two fields; off the ends the arrows swap player.</summary>
    private void DuoLevelMoveField(int dir, bool swapSides)
    {
        if (_duoLevelsUnavailable) { _duoLevelField[_duoLevelSide] = 1; return; }   // keys is the only live field
        int target = dir > 0 ? 1 : 0;
        // off the end of THIS side's fields, hand the arrows to the other player's box — and land
        // on the field that side was last left on, not on a cursor the two boxes share
        if (swapSides && _duoLevelField[_duoLevelSide] == target) _duoLevelSide = 1 - _duoLevelSide;
        _duoLevelField[_duoLevelSide] = target;
    }

    /// <summary>Change the selected box's selected field.</summary>
    private void DuoLevelAdjust(int dir)
    {
        if (_duoLevelField[_duoLevelSide] == 1 || _duoLevelsUnavailable)
        {
            // key count: player 1 anywhere 3-7, player 2 the same on the numpad
            if (_duoLevelSide == 0)
                _settings.KeyCount = Math.Clamp(_settings.Keys + Math.Sign(dir), 3, 7);
            else
                _settings.DuoPlayer2Keys = Math.Clamp(_settings.DuoPlayer2Keys + Math.Sign(dir), 3, 7);
        }
        else if (_duoLevelSide == 0)
            _settings.DuoChartLevel1 = Math.Clamp(_settings.DuoChartLevel1 + dir, 1, 60);
        else
            _settings.DuoChartLevel2 = Math.Clamp(_settings.DuoChartLevel2 + dir, 1, 60);
    }

    /// <summary>Back means back: undo every arrow press, including the profile-wide key count.
    /// One body so the keyboard's Escape and the mouse's click-outside cannot drift — the box was
    /// modal to the mouse with a blocker that ran an EMPTY action, so there was no way out of it
    /// at all without the keyboard. Clearing the seed mark matters too: the snapshot is taken
    /// before the per-song re-seed, so a cancelled visit has to let the next one seed again
    /// rather than inherit the previous song's level.</summary>
    private void CancelDuoLevels()
    {
        (_settings.DuoChartLevel1, _settings.DuoChartLevel2, _settings.KeyCount,
            _settings.DuoPlayer2Keys) = _duoLevelSnapshot;
        _duoLevelOpen = false;
        _duoPendingSlot = null;
        _duoLevelSeededFor = "";
    }

    private bool DuoLevelInput(InputEventKey key)
    {
        if (!key.Pressed) return false;
        int step = key.ShiftPressed ? 5 : 1;
        switch (key.Keycode)
        {
            case Key.Tab:
                _duoLevelSide = 1 - _duoLevelSide;
                return true;
            case Key.Up or Key.Down:
                DuoLevelMoveField(key.Keycode == Key.Down ? +1 : -1, swapSides: true);
                return true;
            case Key.Left or Key.Right:
                DuoLevelAdjust(key.Keycode == Key.Right ? step : -step);
                return true;
            // player 2 has her hands on the numpad she is about to play with: 8/2 pick her field
            // and 4/6 change it, on HER box only — collision-free with player 1's arrows by
            // construction, so both players can set themselves up at the same time
            case Key.Kp8 or Key.Kp2:
                _duoLevelSide = 1;
                DuoLevelMoveField(key.Keycode == Key.Kp2 ? +1 : -1, swapSides: false);
                return true;
            case Key.Kp4 or Key.Kp6:
                _duoLevelSide = 1;
                DuoLevelAdjust(key.Keycode == Key.Kp6 ? step : -step);
                return true;
            case Key.Backspace when !_duoLevelsUnavailable && _duoPendingSlot is not null:
                _settings.DuoChartLevel1 = (int)Math.Clamp(Math.Round(_duoPendingSlot.Level), 1, 60);
                return true;
            case Key.Enter or Key.KpEnter:
                _duoLevelOpen = false;
                SaveSettings();
                if (_duoPendingSlot is not null) Activate(_duoPendingSlot);
                return true;
            case Key.Escape:
                CancelDuoLevels();
                return true;
        }
        return false;
    }

    /// <summary>
    /// The level screen: one box per player showing the difficulty their notechart will be
    /// generated at. Same song, two difficulties — the point of the whole mode.
    /// </summary>
    private void DrawDuoLevels()
    {
        Font data = UiTokens.Data_;
        DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void with { A = 0.94f });
        // a modal: the song list underneath must not take clicks — and clicking away CANCELS,
        // exactly as it does on the custom-level box. The bare blocker ran an empty action, so
        // this screen was the one modal in the game with no mouse way out at all.
        ZoneBlocker(CancelDuoLevels);

        string title = _duoPendingSlot?.SongTitle ?? "";
        DrawString(UiTokens.Display, new Vector2(0, _h * 0.22f), title,
            HorizontalAlignment.Center, (int)_w, 26, UiTokens.Text);
        DrawString(data, new Vector2(0, _h * 0.22f + 26), "CHOOSE A DIFFICULTY FOR EACH PLAYER",
            HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);

        const float boxW = 260, boxH = 258, gap = 60;
        float x0 = MathF.Round((_w - (boxW * 2 + gap)) / 2f);
        float y0 = _h * 0.34f;
        int songLevel = (int)Math.Clamp(Math.Round(_duoPendingSlot?.Level ?? 0), 1, 60);

        for (int i = 0; i < 2; i++)
        {
            bool sel = i == _duoLevelSide;
            bool pink = i == 1;
            // player 2's box is Mia's: everything inside it reads at her sizes, whatever profile
            // is signed in (Settings.IsMia is false on the shared "duo" profile)
            int micro = pink ? UiTokens.MicroKid : UiTokens.Micro;
            Color muted = pink ? UiTokens.MutedKid : UiTokens.Muted;
            float bx = x0 + i * (boxW + gap);
            int level = i == 0 ? _settings.DuoChartLevel1 : _settings.DuoChartLevel2;
            Color accent = pink ? UiTokens.Pink : UiTokens.Signal;

            var box = new Rect2(bx, y0, boxW, boxH);
            int side = i;
            Zone(box, () => _duoLevelSide = side);
            DrawRect(box, UiTokens.Raise);
            if (!sel) HoverFill(box, onRaise: true);
            if (sel) DrawRect(new Rect2(bx, y0 + boxH - 3, boxW, 3), accent);

            DrawAvatar(pink ? "mia" : "tom", new Rect2(bx + boxW / 2 - 20, y0 + 14, 40, 40));
            DrawString(UiTokens.Display, new Vector2(bx, y0 + 74), pink ? "MIA" : "TOM",
                HorizontalAlignment.Center, (int)boxW, 18, accent);

            // two fields per player: difficulty, then how many keys they play it on
            bool onLevel = sel && _duoLevelField[i] == 0;
            bool onKeys = sel && _duoLevelField[i] == 1;
            int keys = i == 0 ? _settings.Keys : Math.Clamp(_settings.DuoPlayer2Keys, 3, 7);

            DrawString(data, new Vector2(bx, y0 + 100), "DIFFICULTY", HorizontalAlignment.Center,
                (int)boxW, micro, muted);
            // no rating on this song → the whole difficulty path is skipped, so the number is
            // dimmed out rather than pretending a choice is being made
            DrawString(UiTokens.Display, new Vector2(bx, y0 + 140), _duoLevelsUnavailable ? "—" : $"{level}",
                HorizontalAlignment.Center, (int)boxW, 46,
                UiTokens.Text with { A = _duoLevelsUnavailable ? 0.30f : onLevel ? 1f : 0.65f });
            string note = _duoLevelsUnavailable ? "" :
                level == songLevel ? "as written" : level < songLevel ? "easier" : "harder";
            if (note.Length > 0)
                DrawString(data, new Vector2(bx, y0 + 160), note,
                    HorizontalAlignment.Center, (int)boxW, micro, muted);
            if (onLevel && !_duoLevelsUnavailable)
                DrawString(data, new Vector2(bx, y0 + 140), "◄", HorizontalAlignment.Left, -1, UiTokens.Body, accent);
            if (!_duoLevelsUnavailable)
                DuoLevelField(new Rect2(bx, y0 + 108, boxW, 60), side, field: 0, accent);

            DrawString(data, new Vector2(bx, y0 + 182), "KEYS", HorizontalAlignment.Center,
                (int)boxW, micro, muted);
            DrawString(UiTokens.Display, new Vector2(bx, y0 + 214), $"{keys}",
                HorizontalAlignment.Center, (int)boxW, 34,
                onKeys ? UiTokens.Text : UiTokens.Text with { A = 0.65f });
            DrawString(data, new Vector2(bx, y0 + 234),
                i == 0 ? LayoutText(keys) : "numpad " + NumpadText(keys),
                HorizontalAlignment.Center, (int)boxW, micro, muted);
            if (onKeys)
                DrawString(data, new Vector2(bx, y0 + 214), "◄", HorizontalAlignment.Left, -1, UiTokens.Body, accent);
            DuoLevelField(new Rect2(bx, y0 + 190, boxW, 52), side, field: 1, accent);
        }

        DrawString(data, new Vector2(0, y0 + boxH + 34), _duoLevelsUnavailable
                ? "this song has no difficulty data — both players get the same chart"
                : $"this song is written at level {songLevel}",
            HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);
        var legend = _duoLevelsUnavailable
            ? new[] { ("←→", "keys"), ("Tab", "player"), ("numpad 4 6", "player 2"), ("Enter", "play"), ("Esc", "back") }
            : new[] { ("←→", "change"), ("↑↓", "field"), ("Tab", "player"), ("numpad 8246", "player 2"),
                ("Backspace", "as written"), ("Enter", "play"), ("Esc", "back") };
        UiKit.KeyRow(this, data, new Vector2((_w - UiKit.KeyRowWidth(data, legend)) / 2, y0 + boxH + 64), legend);
    }

    /// <summary>
    /// Make one field of one level box clickable: the value selects it, and a strip at each end
    /// changes it by the same ±1 the arrow keys apply. The arrow glyphs appear on hover only —
    /// the selected field already has its own marker, and two sets of arrows is clutter.
    /// </summary>
    private void DuoLevelField(Rect2 rect, int side, int field, Color accent)
    {
        Zone(rect, () => { _duoLevelSide = side; _duoLevelField[side] = field; });
        const float arrowW = 40f;
        var left = new Rect2(rect.Position.X, rect.Position.Y, arrowW, rect.Size.Y);
        var right = new Rect2(rect.End.X - arrowW, rect.Position.Y, arrowW, rect.Size.Y);
        Zone(left, () => { _duoLevelSide = side; _duoLevelField[side] = field; DuoLevelAdjust(-1); });
        Zone(right, () => { _duoLevelSide = side; _duoLevelField[side] = field; DuoLevelAdjust(+1); });
        float cy = rect.Position.Y + rect.Size.Y / 2 + 6;
        if (Hovering(left))
            DrawString(UiTokens.Data_, new Vector2(left.Position.X + 10, cy), "◄",
                HorizontalAlignment.Left, -1, UiTokens.Body, accent);
        if (Hovering(right))
            DrawString(UiTokens.Data_, new Vector2(right.End.X - 20, cy), "►",
                HorizontalAlignment.Left, -1, UiTokens.Body, accent);
    }

    // ---- 2-player history: races, not solo runs. One Core DuoRunSummary per race, JSONL.
    // Named explicitly (not via HistoryPath) because the profile card shows the running tally
    // before the duo profile has been selected. The name must also be one HistoryPath can NEVER
    // mint: it used to be history_duo.jsonl, which is exactly the duo PROFILE's solo history, so
    // every race loaded a second time as a zero-note solo run — "played, best 0%" in the song
    // list, grade D in the stats. "races_" is outside that pattern, and after the migration below
    // the duo profile's solo history is a file that does not exist, i.e. empty, which is true. ----
    private static string DuoHistoryPath => ProjectSettings.GlobalizePath("user://races_duo.jsonl");
    private static string LegacyDuoHistoryPath => ProjectSettings.GlobalizePath("user://history_duo.jsonl");

    /// <summary>Move Tom's existing races off the colliding name, once. The old file can only ever
    /// have held races, so the move needs no filtering. Lazy rather than wired into _Ready: every
    /// read and the one write both go through here first.</summary>
    private static void MigrateDuoHistory()
    {
        try
        {
            if (!File.Exists(LegacyDuoHistoryPath)) return;
            if (!File.Exists(DuoHistoryPath))
            {
                File.Move(LegacyDuoHistoryPath, DuoHistoryPath);
                return;
            }
            // BOTH files exist: the one Move failed transiently once (a backup tool held the
            // file) and a race was then written to the new name — the early-return that used to
            // live here made that state permanent, with the legacy races present on disk,
            // never read, and missing from the head-to-head record forever. Merge instead:
            // the legacy file predates the new one, so its lines go FIRST, and time order in
            // the file is preserved for the tally.
            string legacy = File.ReadAllText(LegacyDuoHistoryPath);
            string current = File.ReadAllText(DuoHistoryPath);
            if (!legacy.EndsWith("\n") && legacy.Length > 0) legacy += "\n";
            string tmp = $"{DuoHistoryPath}.{System.Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, legacy + current);
            File.Move(tmp, DuoHistoryPath, overwrite: true);
            File.Delete(LegacyDuoHistoryPath);
        }
        catch (Exception e) { GD.PushWarning($"duo history migrate: {e.Message}"); }
    }

    private static List<DuoRunSummary> LoadDuoRaces()
    {
        var races = new List<DuoRunSummary>();
        try
        {
            MigrateDuoHistory();
            if (!File.Exists(DuoHistoryPath)) return races;
            foreach (string line in File.ReadLines(DuoHistoryPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    // Belt and braces on the name change: a solo run line deserialises into a
                    // DuoRunSummary with every race member at its default, so a record with no
                    // players on either side is not a race and is not tallied as one.
                    // the ??= chain is the JSON-null class fix (D3): .NET 8 assigns an explicit
                    // "winner": null OVER the "" initializer without throwing, and Winner.Length
                    // is read every frame by the boot picker's duo card — one such line and the
                    // picker dies on an NRE with no catch between it and _Draw
                    if (System.Text.Json.JsonSerializer.Deserialize<DuoRunSummary>(line) is { } r)
                    {
                        r.P1Name ??= ""; r.P2Name ??= ""; r.Winner ??= "";
                        r.Title ??= ""; r.Difficulty ??= ""; r.PlayedAt ??= "";
                        if (r.P1Name.Length > 0 || r.P2Name.Length > 0) races.Add(r);
                    }
                }
                catch (System.Text.Json.JsonException) { /* skip corrupt lines, keep the rest */ }
            }
        }
        catch (Exception e) { GD.PushWarning($"duo history: {e.Message}"); }
        return races;
    }

    private List<DuoRunSummary> DuoRaces() => _duoRaces ??= LoadDuoRaces();

    /// <summary>A copy of PlayHistory's torn-line probe (PlayLog.cs), which is private to Core.
    /// A crash mid-append leaves a final line with no terminator.</summary>
    private static bool LastByteIsNotNewline(string path)
    {
        if (!File.Exists(path)) return false;
        // System.IO.FileAccess spelled out: Godot has a FileAccess of its own
        using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length == 0) return false;
        fs.Seek(-1, SeekOrigin.End);
        return fs.ReadByte() != '\n';
    }

    /// <summary>Did this race go to that player? A draw stores "" as the winner, and a damaged
    /// record can store "" as a NAME — without the length guard one such line satisfies both
    /// sides' predicates and awards Tom and Mia the same race.</summary>
    private static bool WonBy(DuoRunSummary race, string name)
        => race.Winner.Length > 0 && race.Winner == name;

    /// <summary>Every cached view of the race history, dropped in one place.</summary>
    private void InvalidateDuoHistory()
    {
        _duoRecord = null;
        _duoRaces = null;
        _duoTally = null;
    }

    private string DuoRecordLine()
    {
        if (_duoRecord is not null) return _duoRecord;
        List<DuoRunSummary> races = DuoRaces();
        if (races.Count == 0) return _duoRecord = "";
        DuoRunSummary last = races[^1];
        int p1 = races.Count(r => WonBy(r, r.P1Name));
        int p2 = races.Count(r => WonBy(r, r.P2Name));
        return _duoRecord = $"{races.Count} races · {last.P1Name} {p1} – {p2} {last.P2Name}";
    }

    /// <summary>Append one race. Autoplay demos are never recorded — SaveRunArtifacts cannot do
    /// this job: in duo _session is always null, so it returns on its own first line.</summary>
    private void SaveDuoRun()
    {
        if (_duo is null || _duo.Autoplay || _runSaved) return;
        // A race nobody played is not a race. The ready gate holds the clock at zero until both
        // players touch their keys, so anything that ends the run from there — the Esc ladder used
        // to degrade the gate into an ordinary pause, whose card offers "Enter — end song" — banked
        // a 0-0 draw that the head-to-head record then counted forever. The Esc ladder is fixed at
        // the source; this is the second lock, so no future path can bank a phantom either.
        if (_duo.Standings[0].score.TotalJudged + _duo.Standings[1].score.TotalJudged == 0) return;
        _runSaved = true;
        try
        {
            var sides = _duo.Standings;
            DuoRunSummary race = DuoRunSummary.Build(
                _currentSlot?.SongTitle ?? "2-player", _currentSlot?.DiffName ?? "", DateTime.Now.ToString("o"),
                sides[0].name, sides[0].score, sides[1].name, sides[1].score,
                _raceP1Level, _raceP2Level, _raceP1Keys, _raceP2Keys);
            MigrateDuoHistory();   // never start a new file while the old name still holds races
            Directory.CreateDirectory(Path.GetDirectoryName(DuoHistoryPath)!);
            string payload = System.Text.Json.JsonSerializer.Serialize(race) + "\n";
            // Torn-write recovery, the same guard PlayHistory.Append gives solo runs: if a crash
            // left a partial final line, terminate it so this append cannot concatenate onto it —
            // that loses BOTH races, including this perfectly written one.
            if (LastByteIsNotNewline(DuoHistoryPath)) payload = "\n" + payload;
            File.AppendAllText(DuoHistoryPath, payload);
            InvalidateDuoHistory();   // the card tally and the results tally are now stale
        }
        catch (Exception e) { GD.PushWarning($"duo run save failed: {e.Message}"); }
    }

    /// <summary>2-player results: who won, by how much, and each side's numbers. Built to be
    /// read across a sofa — the winner's name is the biggest thing on screen.</summary>
    private void DrawDuoResults()
    {
        Font data = _font;
        var sides = _duo!.Standings;
        // §4.4 reveal order, the same Seq the solo screen uses. This screen used to draw the
        // winner, both cards and every number in frame one, so the answer was on the wall before
        // either player looked up — on the one screen two people watch together. Now the evidence
        // arrives first (cards → scores → rows → stars) and the verdict lands ~400 ms later.
        float a0 = Seq(0), a1 = Seq(1), a2 = Seq(2), a4 = Seq(4), a5 = Seq(5), a6 = Seq(6);

        Color Accent(bool pink)
        {
            if (pink) return UiTokens.Pink;
            // same clamped band as DuoSession.Accent — the unclamped full circle could put
            // player 1's headline and card rule in Mia's pink, so nobody could tell who won
            float h = 0.30f + 0.45f * (Time.GetTicksMsec() % 8000 / 8000f);
            return Color.FromHsv(h, 0.62f, 1f);
        }

        // The race is decided on ACCURACY, not raw score: score is ~200 per judged note, so the
        // 7-key side always outscores a thinned 3-lane one by the note-count ratio however well
        // the other player plays. Same epsilon as the in-song spine.
        double la = sides[0].accuracy, ra = sides[1].accuracy;
        // the same epsilon DuoRunSummary.Build records the winner with, so the headline and the
        // running tally can never disagree about whether this race was level
        bool draw = Math.Abs(la - ra) <= DuoRunSummary.DrawEpsilon;
        int winIdx = la >= ra ? 0 : 1;
        Color winCol = Accent(sides[winIdx].pink);

        UiTokens.MicroLabel(this, new Vector2(64, 48), "2-player result");
        // the verdict, held back to Seq(5): the space above the terms line sits empty for ~400 ms
        // while the cards fill in, which is the whole point — you look up and find out
        DrawString(UiTokens.Display, new Vector2(0, _h * 0.24f),
            draw ? "IT'S A DRAW!" : $"{sides[winIdx].name} WINS",
            HorizontalAlignment.Center, (int)_w, 64, Fade(draw ? UiTokens.Text : winCol, a5));
        if (!draw)
            DrawString(data, new Vector2(0, _h * 0.24f + 34),
                $"by {Math.Abs(la - ra) * 100:F1}% accuracy",
                HorizontalAlignment.Center, (int)_w, UiTokens.Body, Fade(UiTokens.Muted, a5));
        // the song, and the terms each side actually raced on — why the raw scores differ.
        // These are the four values BuildDuoCharts used, not two settings flags nothing reads.
        // Context, not verdict, so it comes up with the cards.
        string LvlOf(int lvl) => lvl > 0 ? $" Lv{lvl}" : "";
        DrawString(data, new Vector2(0, _h * 0.24f + 56),
            $"{_currentSlot?.SongTitle ?? "2-player"}  ·  {sides[0].name} {_raceP1Keys}K{LvlOf(_raceP1Level)}"
            + $" ({_duo.NotesOf(0).Count} notes)  vs  {sides[1].name} {_raceP2Keys}K{LvlOf(_raceP2Level)}"
            + $" ({_duo.NotesOf(1).Count} notes)",
            HorizontalAlignment.Center, (int)_w, UiTokens.Micro, Fade(UiTokens.Muted, a0));
        if (_raceP1Level > 0 && _raceP2Level > 0 && _raceP1Level != _raceP2Level)
            DrawString(data, new Vector2(0, _h * 0.24f + 74),
                "different difficulties — accuracy, not notes, decides",
                HorizontalAlignment.Center, (int)_w, UiTokens.Micro, Fade(UiTokens.Muted, a0));

        // side-by-side score cards
        const float cardW = 300, gap = 64;
        float x0 = MathF.Round((_w - (cardW * 2 + gap)) / 2f);
        float y0 = _h * 0.40f;
        for (int i = 0; i < 2; i++)
        {
            ScoreState sc = sides[i].score;
            float cx = x0 + i * (cardW + gap);
            Color accent = Accent(sides[i].pink);
            // the empty card + name first: two places waiting to be filled in
            DrawRect(new Rect2(cx, y0, cardW, 210), Fade(UiTokens.Raise, a0));
            DrawRect(new Rect2(cx, y0, cardW, 3), Fade(accent, a0));
            DrawString(UiTokens.Display, new Vector2(cx, y0 + 38), sides[i].name,
                HorizontalAlignment.Center, (int)cardW, 28, Fade(accent, a0));
            DrawString(data, new Vector2(cx, y0 + 84), $"{sc.Score}",
                HorizontalAlignment.Center, (int)cardW, 36, Fade(UiTokens.Text, a1));

            // Mia's side gets her reward language and stars, win or lose — the kid results
            // screen only fired in her SOLO profile, so a 2-player match praised nobody
            if (sides[i].pink)
            {
                double kidAcc = sides[i].accuracy;
                string cheer = kidAcc >= 0.95 ? "AMAZING!" : kidAcc >= 0.80 ? "BRILLIANT!"
                    : kidAcc >= 0.60 ? "GREAT TRY!" : "WELL PLAYED!";
                DrawString(UiTokens.Display, new Vector2(cx, y0 + 118), cheer,
                    HorizontalAlignment.Center, (int)cardW, 22, Fade(UiTokens.Pink, a2));
                int kidStars = StarsFor(kidAcc);
                const float starSize = 34f;
                const float starDraw = starSize - 4;
                float sx0 = cx + cardW / 2 - kidStars * starSize / 2f;
                if (MiaStar() is { } starTex)
                    for (int s = 0; s < kidStars; s++)
                    {
                        // scale in one after the other, the same 160 ms cascade her solo results
                        // screen gives the big stars — here they used to be the one thing on the
                        // whole screen that arrived with no motion at all. Anchored three Seq
                        // steps in so they follow her cheer word rather than racing it.
                        float grow = Math.Clamp(
                            (Time.GetTicksMsec() - _resultsShownAt - 3 * 80f - s * 160f) / UiTokens.Base, 0f, 1f);
                        if (grow <= 0f) continue;
                        float size = starDraw * grow;
                        DrawTextureRect(starTex,
                            new Rect2(sx0 + s * starSize + (starDraw - size) / 2f,
                                y0 + 130 + (starDraw - size) / 2f, size, size), false,
                            UiTokens.Pink with { A = grow });
                    }
                // the only prose an early reader is asked to read on this screen — her size, not
                // the 10px the rest of the layout labels use
                DrawString(data, new Vector2(cx, y0 + 190), $"you hit {sc.MaxCombo} in a row!",
                    HorizontalAlignment.Center, (int)cardW, UiTokens.MicroKid, Fade(UiTokens.MutedKid, a4));
                continue;
            }

            float ry = y0 + 116;
            (string label, string value)[] rows =
            {
                ("ACCURACY", sc.TotalJudged > 0
                    ? $"{(sc.CountOf(JudgementTier.Cool) + sc.CountOf(JudgementTier.Good) * 0.5) / sc.TotalJudged * 100:F1}%"
                    : "--"),
                ("MAX COMBO", $"{sc.MaxCombo}"),
                ("COOL / MISS", $"{sc.CountOf(JudgementTier.Cool)} / {sc.CountOf(JudgementTier.Miss)}"),
            };
            foreach ((string label, string value) in rows)
            {
                DrawString(data, new Vector2(cx + 20, ry), label, HorizontalAlignment.Left, -1,
                    UiTokens.Micro, Fade(UiTokens.Muted, a2));
                DrawString(data, new Vector2(cx, ry), value, HorizontalAlignment.Right,
                    (int)cardW - 20, UiTokens.Data, Fade(UiTokens.Text, a2));
                UiKit.Hairline(this, cx + 20, ry + 8, cardW - 40, 0.6f * a2);
                ry += 28;
            }
        }

        // the running record — without it a race is forgotten the moment this screen closes.
        // Derived ONCE per (history, song): this screen redraws at 240 fps and the history grows
        // with every race the family plays.
        string song = _currentSlot?.SongTitle ?? "";
        if (_duoTally is not { } tally || tally.song != song)
        {
            List<DuoRunSummary> all = DuoRaces();
            _duoTally = tally = (song,
                all.Count(r => WonBy(r, r.P1Name)),
                all.Count(r => WonBy(r, r.P2Name)),
                string.Join(" ", all.TakeLast(5).Select(r => r.Winner.Length == 0 ? "–" : r.Winner[..1])),
                all.Where(r => r.Title == song).OrderByDescending(r => r.P2Accuracy).FirstOrDefault());
        }
        if (DuoRaces().Count > 0)
        {
            float hy = y0 + 234;
            // last of all: this race's place in the series, once the race itself has been read
            DrawString(data, new Vector2(0, hy),
                $"{sides[0].name} {tally.p1Wins} — {tally.p2Wins} {sides[1].name}  ·  last 5: {tally.last5}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Data, Fade(UiTokens.Muted, a6));

            if (tally.songBest is { } best)
                DrawString(data, new Vector2(0, hy + 20),
                    $"{best.P2Name} best on this song: {best.P2Accuracy * 100:F1}%"
                    + (best.HandicapKnown ? $" (level {best.P2Level}, {best.P2Keys}K)" : ""),
                    HorizontalAlignment.Center, (int)_w, UiTokens.Micro, Fade(UiTokens.Muted, a6));
        }

        ActionRow(new Vector2(64, _h - 40), DuoResultsActions());
    }
}
