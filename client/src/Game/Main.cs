using Godot;
using O2Tom.Core;
using O2Tom.Core.Ojn;

namespace O2Tom.Game;

/// <summary>
/// Root node and state machine: Profile → Menu → (Wizard | Loading → Playing) → Results, plus
/// Stats and Options. Playing is solo (GameSession) or, on the "duo" profile, two players on
/// one keyboard (DuoSession).
/// Song select is one row per song with a global EX/NX/HX difficulty filter (←/→), '/' search,
/// and per-song best stats from the play history.
/// </summary>
public partial class Main : Node2D
{
    private enum State { Profile, Menu, Wizard, Loading, Playing, Results, Stats, Options }

    private static readonly Key[] ColumnKeys =
        { Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L };

    /// <summary>
    /// Key layout per width (3-7), to Tom's spec. These are not a prefix of the 7-key layout:
    /// each width keeps the hands where that width actually wants them — 6K drops the thumb,
    /// 5K keeps it as the centre of a symmetric five, 4K is two fingers per hand, and 3K moves
    /// to one hand entirely. Lane 0 is the leftmost key in each row.
    /// </summary>
    private static Key[] LayoutFor(int keys) => Math.Clamp(keys, 3, 7) switch
    {
        7 => new[] { Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L },
        6 => new[] { Key.S, Key.D, Key.F, Key.J, Key.K, Key.L },
        5 => new[] { Key.S, Key.D, Key.Space, Key.J, Key.K },
        4 => new[] { Key.D, Key.F, Key.J, Key.K },
        _ => new[] { Key.J, Key.K, Key.L },
    };

    /// <summary>The active player's layout. Mia plays 3 keys on the numpad, where her hand
    /// already sits in 2-player — one place to learn, whichever mode she is in.</summary>
    private Key[] ActiveLayout =>
        Settings.IsMia && _settings.Keys == 3 ? DuoRightKeysNumpad : LayoutFor(_settings.Keys);

    // 2-player, one keyboard. Player 1 plays either the full 7-key layout (the real chart —
    // ColumnKeys, S D F Space J K L) or a 3-key fold on S/D/F. Player 2 always plays 3 keys on
    // the NUMPAD (4/5/6), which never collides with player 1's hands in either layout.
    private static readonly Key[] DuoLeftKeys3 = { Key.S, Key.D, Key.F };
    /// <summary>
    /// Player 2 lives entirely on the numpad, at every width — that is what keeps their keys
    /// collision-free no matter how wide player 1 goes. Three keys is the middle row (the natural
    /// resting position); growing past that adds the bottom row, then zero.
    /// </summary>
    private static readonly Key[] DuoRightKeyPool =
        { Key.Kp4, Key.Kp5, Key.Kp6, Key.Kp1, Key.Kp2, Key.Kp3, Key.Kp0 };
    private static Key[] DuoRightKeysFor(int count) =>
        DuoRightKeyPool.Take(Math.Clamp(count, 3, 7)).ToArray();
    private static readonly Key[] DuoRightKeysNumpad = { Key.Kp4, Key.Kp5, Key.Kp6 };
    /// <summary>Number-row 4/5/6 also drives player 2 — but only when player 1 is on 3 keys,
    /// because in 7-key mode those sit under player 1's reach.</summary>
    private static readonly Key[] DuoRightKeysRow = { Key.Key4, Key.Key5, Key.Key6 };

    private static string KeyLabel(Key k) => k switch
    {
        Key.Space => "SPACE",
        Key.Kp4 => "4", Key.Kp5 => "5", Key.Kp6 => "6",
        _ => ((char)(int)k).ToString(),
    };

    /// <summary>Key layout as readable text, built from the arrays PlayingInput actually
    /// indexes — so a menu card can never again tell a player to press the other side's keys.</summary>
    private static string KeyList(Key[] keys) => string.Join(" ", keys.Select(KeyLabel));

    private State _stateRaw = State.Menu;   // _Ready routes interactive launches to State.Profile

    /// <summary>Every state change funnels through here: full frame rate only where input
    /// timing matters (play/wizard); menus and results idle at 240 fps.</summary>
    private State _state
    {
        get => _stateRaw;
        set
        {
            _stateRaw = value;
            Engine.MaxFps = value is State.Playing or State.Wizard ? 1000 : 240;
        }
    }

    // ---- player profiles (Tom / Mia) ----
    private static readonly (string id, string label)[] Profiles =
        { ("tom", "TOM"), ("mia", "MIA"), ("duo", "2 PLAYER") };
    private int _profileSel;
    private Texture2D? _profileUnicorn;

    /// <summary>Activate a player profile: per-profile settings + history, then the menu.
    /// Everything that is NOT persisted is reset here too — none of it belongs to the new
    /// player, and a carried favourites filter or difficulty tab is invisible but decisive.</summary>
    private void SelectProfile(string profile)
    {
        Settings.ActiveProfile = profile.ToLowerInvariant();
        _settings = Settings.Load();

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
        _favoritesOnly = false;
        _genreFilter = "";
        _similarTo = null;
        _sortMode = 0; _sortDesc = false;   // A-Z on a fresh list
        _menuIndex = 0;
        _kidStarTotal = -1;
        _duoRecord = null;
        // HX is Tom's tab; anyone else opens on the easiest chart in every pack
        _diffFilter = Settings.ActiveProfile == "tom" ? 2 : 0;

        ApplyVolume();
        RebuildSkin();
        BuildMenu();
        _state = State.Menu;
    }

    /// <summary>True once a player has been chosen — the picker is then a switcher you can
    /// back out of, not the boot gate.</summary>
    private bool _profileChosen;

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
                int keys = Math.Clamp(KeysForProfile(id) + (key.Keycode == Key.Up ? 1 : -1), 3, 7);
                SetKeysForProfile(id, keys);
                Flash($"{Profiles[_profileSel].label}: {keys} KEYS");
                return;
            }
            case Key.Enter or Key.KpEnter:
                SelectProfile(Profiles[_profileSel].id);
                _profileChosen = true;
                break;
            case Key.Escape:
                // opened mid-session? go back to where you were. At boot there is nowhere
                // to go back TO, so Escape still quits.
                if (_profileChosen) _state = State.Menu;
                else GetTree().Quit();
                break;
        }
    }

    /// <summary>
    /// The avatar for a profile, drawn at any size: Mia's unicorn, Tom's hue-cycling square,
    /// or the duo versus-mark. One drawer so the picker, the menu chip and the results screen
    /// can never disagree about what a player looks like.
    /// </summary>
    private void DrawAvatar(string id, Rect2 box)
    {
        float hue = Time.GetTicksMsec() % 8000 / 8000f;
        if (id == "mia" || id == "duo")
        {
            if (_profileUnicorn is null)
            {
                string p = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", "unicorn.png");
                if (File.Exists(p) && Image.LoadFromFile(p) is { } img)
                    _profileUnicorn = ImageTexture.CreateFromImage(img);
            }
        }
        switch (id)
        {
            case "mia":
                if (_profileUnicorn is not null) DrawTextureRect(_profileUnicorn, box, false);
                break;
            case "duo":
            {
                // both players, side by side: Tom's square then Mia's unicorn
                float half = box.Size.X * 0.44f;
                DrawRect(new Rect2(box.Position.X, box.Position.Y + box.Size.Y / 2 - half / 2, half, half),
                    Color.FromHsv(hue, 0.62f, 1f));
                if (_profileUnicorn is not null)
                    DrawTextureRect(_profileUnicorn,
                        new Rect2(box.End.X - half, box.Position.Y + box.Size.Y / 2 - half / 2, half, half), false);
                break;
            }
            default:
                DrawRect(new Rect2(box.Position.X + box.Size.X * 0.18f, box.Position.Y + box.Size.Y * 0.18f,
                    box.Size.X * 0.64f, box.Size.Y * 0.64f), Color.FromHsv(hue, 0.62f, 1f));
                break;
        }
    }

    // Clickable header buttons. Their rects are recorded as they are drawn, so the hit test can
    // never drift from what is on screen.
    private Rect2 _profileChipRect, _settingsBtnRect, _searchBoxRect, _calibrateBtnRect;
    // list + tab geometry, recorded while drawing so the hit test can never drift from the pixels
    private Rect2 _listRect;
    private float _rowHeight;
    private int _rowFirst;
    private Rect2[] _tabRects = new Rect2[4];

    /// <summary>
    /// Calibration deserves its own button. It is the one setting that decides whether the whole
    /// game feels right, it needs re-running whenever the setup changes, and it applies to every
    /// player on this machine — burying it as the last row of a settings list was wrong.
    /// </summary>
    private void DrawCalibrateButton(float rightEdge, float y)
    {
        Font data = UiTokens.Data_;
        const float padX = 10f, h = 42f;
        float labelW = UiTokens.Display.GetStringSize("CALIBRATE", HorizontalAlignment.Left, -1, 14).X;
        float keyW = data.GetStringSize("F8", HorizontalAlignment.Left, -1, UiTokens.Micro).X;
        float w = padX + 16 + 8 + labelW + 12 + keyW + padX;
        float x = rightEdge - w;
        _calibrateBtnRect = new Rect2(x, y, w, h);

        DrawRect(_calibrateBtnRect, UiTokens.Raise);
        // a small metronome mark: a stem swinging off vertical
        var pivot = new Vector2(x + padX + 8, y + h / 2 + 7);
        float swing = MathF.Sin(Time.GetTicksMsec() / 600f) * 0.5f;
        DrawLine(pivot, pivot + new Vector2(MathF.Sin(swing), -MathF.Cos(swing)) * 14f,
            UiTokens.Text with { A = 0.85f }, 2f);
        DrawLine(pivot + new Vector2(-6, 0), pivot + new Vector2(6, 0), UiTokens.Text with { A = 0.5f }, 2f);
        DrawString(UiTokens.Display, new Vector2(x + padX + 16 + 8, y + h / 2 + 5), "CALIBRATE",
            HorizontalAlignment.Left, -1, 14, UiTokens.Text);
        DrawString(data, new Vector2(x + w - padX - keyW, y + h / 2 + 4), "F8",
            HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Text with { A = 0.7f });
        DrawRect(new Rect2(x + w - padX - keyW - 3, y + h / 2 + 8, keyW + 6, 1), UiTokens.Rule);
    }

    /// <summary>A settings button that looks like one and behaves like one: gear, label, key.</summary>
    private void DrawSettingsButton(float rightEdge, float y)
    {
        Font data = UiTokens.Data_;
        const float padX = 10f, h = 42f;
        float labelW = UiTokens.Display.GetStringSize("SETTINGS", HorizontalAlignment.Left, -1, 14).X;
        float keyW = data.GetStringSize("F1", HorizontalAlignment.Left, -1, UiTokens.Micro).X;
        float w = padX + 18 + 8 + labelW + 12 + keyW + padX;
        float x = rightEdge - w;
        _settingsBtnRect = new Rect2(x, y, w, h);

        DrawRect(_settingsBtnRect, UiTokens.Raise);
        DrawGear(new Vector2(x + padX + 9, y + h / 2), 8f, UiTokens.Text with { A = 0.85f });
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
        DrawRect(_profileChipRect, UiTokens.Raise);
        DrawAvatar(Settings.ActiveProfile, new Rect2(x + padX, y + 6, av, av));
        DrawString(UiTokens.Display, new Vector2(x + padX + av + 8, y + 6 + av * 0.72f), label,
            HorizontalAlignment.Left, -1, 15, UiTokens.ProfileSignal);
        // the switch key, styled as a key hint so it reads as "press this"
        DrawString(data, new Vector2(x + chipW - padX - keyW, y + 6 + av * 0.68f), "P",
            HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Text with { A = 0.75f });
        DrawRect(new Rect2(x + chipW - padX - keyW - 3, y + av - 6, keyW + 6, 1), UiTokens.Rule);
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

        const float cardW = 220, cardH = 250, gap = 36;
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
            DrawRect(new Rect2(cx, y0, cardW, cardH), UiTokens.Raise);
            if (sel) DrawRect(new Rect2(cx, y0 + cardH - 3, cardW, 3), accent);

            // one avatar drawer for every surface — picker, menu chip, results
            DrawAvatar(id, new Rect2(cx + cardW / 2 - 60, y0 + 28, 120, 120));
            // the player you are currently signed in as gets a "you" tick
            if (id == Settings.ActiveProfile && _profileChosen)
                DrawString(data, new Vector2(cx, y0 + 20), "CURRENT", HorizontalAlignment.Center,
                    (int)cardW, UiTokens.Micro, accent);
            // the duo card states the REAL routing (player 2 is on the numpad, never J K L)
            string[] blurb = (duo
                ? new[] { "grown-up: " + KeyList(LayoutFor(_settings.Keys)), "you: NUMPAD " + KeyList(DuoRightKeysFor(_settings.DuoPlayer2Keys)), DuoRecordLine() }
                : mia ? new[] { "unicorns · gentle · never lose", $"{KeysForProfile(id)} keys · F1 to change" }
                : new[] { "rgb · full stats", $"{KeysForProfile(id)} keys · F1 to change" })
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
    private Settings _settings = new();
    private Font _font = default!;
    private AudioStreamPlayer _player = default!;
    private IClock _clock = default!;

    // ---- song model ----

    /// <summary>One playable difficulty of a song, whatever its source.</summary>
    private sealed class DiffSlot
    {
        public required string SongTitle { get; init; }
        public required string DiffName { get; init; }
        public double Level { get; init; }
        public int Notes { get; init; }
        public Chart? TestChart { get; init; }
        public string? LibraryPath { get; init; }
        public OjnHeader? Ojn { get; init; }
        public int OjnDiff { get; init; } = -1;
        public string? BmsPath { get; init; }
        public double Bpm { get; init; }
        public int DurationSec { get; init; }
        /// <summary>&gt;0 → remix the chart toward this level on load (custom difficulty).</summary>
        public double CustomLevel { get; init; } = -1;
        public string ChartKey => $"{SongTitle}|{DiffName}";
    }

    private sealed class SongEntry
    {
        public required string Title { get; init; }
        public string Artist { get; init; } = "";
        public List<DiffSlot> Slots { get; } = new();
        public OjnHeader? CoverSource { get; init; }
    }

    private sealed class BestStats
    {
        public int Plays;
        public double BestAcc;
        public int BestCombo;
        public double BestCoolPct;
        public DateTime LastPlayed = DateTime.MinValue;
    }

    private readonly List<SongEntry> _songs = new();
    private List<SongEntry> _filtered = new();
    private readonly List<string> _testChartPaths = new();
    private Dictionary<string, BestStats> _bests = new();
    private int _menuIndex;
    /// <summary>Rows the list actually drew last frame — PageUp/PageDown move exactly one
    /// screenful, which is 12 rows at 720p and 20+ at 1440p, not a hardcoded 10.</summary>
    private int _pageSize = 10;
    private int _diffFilter = 2;              // 0 EX / 1 NX / 2 HX — Tom plays HX
    private bool _searchMode;
    private string _searchQuery = "";
    private bool _favoritesOnly;
    private string _genreFilter = "";         // "" = all genres (Tab cycles)
    private SongEntry? _similarTo;            // S = sort by similarity to this song
    /// <summary>Offline audio-similarity index (charter/build_similarity_index.py) —
    /// songs that actually SOUND alike. Falls back to metadata when absent.</summary>
    private Dictionary<string, List<string>>? _audioSimilar;
    private bool _similarIsAudio;
    private bool _endless;                    // E = loop the song with a 2 s gap
    private ulong _endlessRestartAt;
    private bool _runSaved;
    private int _sortMode;                    // O cycles the song ordering (SortNames)
    private static readonly string[] SortNames =
        { "title", "level", "genre", "bpm", "notes", "recent", "best acc" };
    /// <summary>Sort direction. Shift+O flips it — "level" is wanted both ways (hardest first
    /// to find a challenge, easiest first to warm up), and one fixed direction served neither.</summary>
    private bool _sortDesc = true;
    private ulong _menuAnimStart;             // §5: menu rows stagger-in anchor
    private ulong _resultsShownAt;            // §4.4: results sections sequence anchor
    private ulong _playingShownAt;            // §5: playfield fade-in anchor (Loading → Playing)
    private State _lastDrawnState = State.Menu;

    // ---- async OJN data loading (parse/decrypt off-thread; Godot objects on main thread) ----
    private sealed record OjnData(Dictionary<int, Core.Ojn.OjmSample> Samples, OjnPlayableChart Playable);
    private readonly Dictionary<string, OjnData> _ojnCache = new();
    private readonly List<string> _ojnCacheOrder = new();
    private Task<OjnData>? _loadTask;
    private DiffSlot? _loadSlot;
    private Task<OjnData>? _previewLoadTask;
    private string _previewLoadPath = "";
    // Esc during Loading parks the still-running parse here — observed and cached from _Process
    private Task<OjnData>? _abandonedLoadTask;
    private string _abandonedLoadKey = "";

    private static string OjnKey(OjnHeader header, int diff) => $"{header.SourcePath}|{diff}";

    private Task<OjnData> LoadOjnDataAsync(OjnHeader header, int diff)
    {
        string ojmPath = Path.Combine(Path.GetDirectoryName(header.SourcePath)!, header.OjmFile);
        return Task.Run(() =>
        {
            Dictionary<int, Core.Ojn.OjmSample> samples = Core.Ojn.OjmParser.ParseFile(ojmPath);
            OjnPlayableChart playable = OjnConverter.Convert(header, diff);
            return new OjnData(samples, playable);
        });
    }

    /// <summary>LRU, not FIFO: bouncing between neighbouring songs used to evict the one you
    /// were about to come back to and re-run a full OJM decrypt for it.</summary>
    private void CacheOjn(string key, OjnData data)
    {
        if (_ojnCache.ContainsKey(key))
        {
            _ojnCacheOrder.Remove(key);
            _ojnCacheOrder.Add(key);   // touch — most recently used moves to the back
            return;
        }
        _ojnCache[key] = data;
        _ojnCacheOrder.Add(key);
        while (_ojnCacheOrder.Count > 8)
        {
            _ojnCache.Remove(_ojnCacheOrder[0]);
            _ojnCacheOrder.RemoveAt(0);
        }
    }

    // ---- audio preview (dwell on a song → hear it) ----
    private KeysoundBank? _previewBank;
    private List<(double t, int sample, float vol, bool bgm)> _previewEvents = new();
    private int _previewIdx;
    private readonly MonoClock _previewClock = new();
    private double _previewSkipMs;
    private bool _previewActive;
    private bool _previewUsesPlayer;
    private ulong _selIdleSince;
    private int _previewForIndex = -1;
    private bool _autoplay;
    private string _menuError = "";
    private string _songsDir = "";
    private string _skinsDir = "";
    // the menu context never draws skin art (the base UI is hardcoded), so only the in-song
    // pack is composed — the menu SkinAssets was assigned once and read zero times
    private SkinAssets _gameSkin = default!;   // in-song context
    private readonly Dictionary<string, ImageTexture?> _coverCache = new();
    private readonly List<string> _coverOrder = new();   // FIFO eviction — covers are ~1.9 MB each
    // density-curve cache for the detail-pane sparkline (§3) — ~16 entries, keyed path|diff
    private readonly Dictionary<string, float[]> _curveCache = new();
    private readonly List<string> _curveOrder = new();

    // ---- session ----
    private GameSession? _session;

    // ---- 2-player mode (profile "duo"): one song, two 3-lane sides, one keyboard ----
    private DuoSession? _duo;
    private bool DuoMode => Settings.ActiveProfile == "duo";

    /// <summary>Create the play session for the active mode. Duo folds the chart into two
    /// identical 3-lane sides; player 2's side is thinned so a young player can keep up.</summary>
    private void BeginSession(Chart chart, OjnAudioContext? audio = null, Rank rank = Rank.Normal)
    {
        if (DuoMode)
        {
            _session = null;
            double songLevel = _currentSlot?.Level ?? 0;
            (Chart left, Chart right) = BuildDuoCharts(chart, _keysoundPlayable, songLevel);
            _duo = new DuoSession(chart, left, right, _settings, "TOM", "MIA",
                _settings.Keys, Math.Clamp(_settings.DuoPlayer2Keys, 3, 7), audio) { Autoplay = _autoplay };
        }
        else
        {
            _duo = null;
            // fold to the player's key width (3-7); 7 returns the chart untouched
            Chart solo = DuoChart.ToLanes(chart, _settings.Keys);
            _session = new GameSession(solo, _settings, _autoplay, rank, audio, _gameSkin);
        }
    }

    /// <summary>
    /// Build each duo side's chart at its own difficulty. With OJN keysound data the real chart
    /// remixer regenerates the notechart at the target level (the same engine as solo custom
    /// levels), so level 30 vs level 3 of one song is a genuine difficulty gap rather than a
    /// thinned copy. Songs with no remixable data fall back to spacing-based thinning.
    /// </summary>
    private (Chart left, Chart right) BuildDuoCharts(Chart source, OjnPlayableChart? playable, double songLevel)
    {
        int l1 = _settings.DuoChartLevel1, l2 = _settings.DuoChartLevel2;
        Chart leftSrc = source, rightSrc = source;

        if (playable is not null && songLevel > 0)
        {
            if (l1 > 0 && Math.Abs(l1 - songLevel) >= 1)
                leftSrc = ChartRemixer.Remix(playable, songLevel, l1).Chart;
            if (l2 > 0 && Math.Abs(l2 - songLevel) >= 1)
                rightSrc = ChartRemixer.Remix(playable, songLevel, l2).Chart;
        }

        Chart left = DuoChart.ToLanes(leftSrc, _settings.Keys);
        Chart right = DuoChart.ToLanes(rightSrc, Math.Clamp(_settings.DuoPlayer2Keys, 3, 7));

        // no remixable data: approximate the gap by spacing player 2's notes out
        if (playable is null && l2 > 0 && songLevel > 0 && l2 < songLevel)
            right = DuoChart.Thin(right, Math.Clamp(180 + (songLevel - l2) * 45, 180, 800));
        return (left, right);
    }

    // ---- duo level screen: pick a difficulty per player before the match starts ----
    private bool _duoLevelOpen;
    private int _duoLevelSide;            // 0 = player 1's box, 1 = player 2's box
    private int _duoLevelField;           // 0 = difficulty, 1 = key count
    private DiffSlot? _duoPendingSlot;

    /// <summary>Open the per-player level boxes for a duo match, seeded from the song's own level.</summary>
    private void OpenDuoLevels(DiffSlot slot)
    {
        _duoPendingSlot = slot;
        _duoLevelOpen = true;
        _duoLevelSide = 0;
        int songLevel = (int)Math.Clamp(Math.Round(slot.Level), 1, 60);
        // player 1 defaults to the song as written; player 2 keeps whatever they last chose
        if (_settings.DuoChartLevel1 < 0) _settings.DuoChartLevel1 = songLevel;
        if (_settings.DuoChartLevel2 < 1) _settings.DuoChartLevel2 = 3;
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
                // up/down move between the two fields, and off the ends swap player
                if (_duoLevelField == (key.Keycode == Key.Down ? 1 : 0)) _duoLevelSide = 1 - _duoLevelSide;
                _duoLevelField = key.Keycode == Key.Down ? 1 : 0;
                return true;
            case Key.Left or Key.Right:
            {
                int dir = key.Keycode == Key.Right ? step : -step;
                if (_duoLevelField == 1)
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
                return true;
            }
            case Key.Enter or Key.KpEnter:
                _duoLevelOpen = false;
                SaveSettings();
                if (_duoPendingSlot is not null) Activate(_duoPendingSlot);
                return true;
            case Key.Escape:
                _duoLevelOpen = false;
                _duoPendingSlot = null;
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
            float bx = x0 + i * (boxW + gap);
            int level = i == 0 ? _settings.DuoChartLevel1 : _settings.DuoChartLevel2;
            Color accent = pink ? UiTokens.Pink : UiTokens.Signal;

            DrawRect(new Rect2(bx, y0, boxW, boxH), UiTokens.Raise);
            if (sel) DrawRect(new Rect2(bx, y0 + boxH - 3, boxW, 3), accent);

            DrawAvatar(pink ? "mia" : "tom", new Rect2(bx + boxW / 2 - 20, y0 + 14, 40, 40));
            DrawString(UiTokens.Display, new Vector2(bx, y0 + 74), pink ? "MIA" : "TOM",
                HorizontalAlignment.Center, (int)boxW, 18, accent);

            // two fields per player: difficulty, then how many keys they play it on
            bool onLevel = sel && _duoLevelField == 0;
            bool onKeys = sel && _duoLevelField == 1;
            int keys = i == 0 ? _settings.Keys : Math.Clamp(_settings.DuoPlayer2Keys, 3, 7);

            UiTokens.MicroLabel(this, new Vector2(bx, y0 + 100), "difficulty",
                HorizontalAlignment.Center, (int)boxW);
            DrawString(UiTokens.Display, new Vector2(bx, y0 + 140), $"{level}",
                HorizontalAlignment.Center, (int)boxW, 46,
                onLevel ? UiTokens.Text : UiTokens.Text with { A = 0.65f });
            string note = level == songLevel ? "as written" : level < songLevel ? "easier" : "harder";
            DrawString(data, new Vector2(bx, y0 + 160), note,
                HorizontalAlignment.Center, (int)boxW, UiTokens.Micro, UiTokens.Muted);
            if (onLevel)
                DrawString(data, new Vector2(bx, y0 + 140), "◄", HorizontalAlignment.Left, -1, UiTokens.Body, accent);

            UiTokens.MicroLabel(this, new Vector2(bx, y0 + 182), "keys",
                HorizontalAlignment.Center, (int)boxW);
            DrawString(UiTokens.Display, new Vector2(bx, y0 + 214), $"{keys}",
                HorizontalAlignment.Center, (int)boxW, 34,
                onKeys ? UiTokens.Text : UiTokens.Text with { A = 0.65f });
            DrawString(data, new Vector2(bx, y0 + 234),
                i == 0 ? KeyList(LayoutFor(keys)) : "numpad " + KeyList(DuoRightKeysFor(keys)),
                HorizontalAlignment.Center, (int)boxW, UiTokens.Micro, UiTokens.Muted);
            if (onKeys)
                DrawString(data, new Vector2(bx, y0 + 214), "◄", HorizontalAlignment.Left, -1, UiTokens.Body, accent);
        }

        DrawString(data, new Vector2(0, y0 + boxH + 34), $"this song is written at level {songLevel}",
            HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);
        var legend = new[] { ("←→", "change"), ("↑↓", "field"), ("Tab", "player"), ("Enter", "play"), ("Esc", "back") };
        UiKit.KeyRow(this, data, new Vector2((_w - UiKit.KeyRowWidth(data, legend)) / 2, y0 + boxH + 64), legend);
    }

    /// <summary>Advance whichever session is live.</summary>
    private void TickSession(double judgedMs)
    {
        _session?.Update(judgedMs);
        _duo?.Update(judgedMs);
    }
    private KeysoundBank? _keysoundBank;
    private OjnPlayableChart? _keysoundPlayable;   // kept for fast restart
    private Rank _keysoundRank;
    private DiffSlot? _pendingLoad;
    private DiffSlot? _currentSlot;
    private RunSummary? _prevBest;
    private bool _newBest;
    private string _replayPath = "";
    private ulong _flashUntil;
    private string _flashText = "";

    private void Flash(string text)
    {
        _flashText = text;
        _flashUntil = Time.GetTicksMsec() + 900;
    }

    // ---- settings persistence ----
    private bool _settingsDirty;

    /// <summary>Every settings save funnels through here — no-op during photo tours so a
    /// stray keypress can never persist tour-mangled state.</summary>
    private void SaveSettings()
    {
        if (_tourActive) return;
        _settings.Save();
    }

    /// <summary>Deferred in-song saves (speed/volume/style) land here on leaving the run —
    /// a synchronous file write must never share a frame with the judgement clock.</summary>
    private void FlushSettings()
    {
        if (!_settingsDirty) return;
        _settingsDirty = false;
        SaveSettings();
    }

    public override void _Notification(int what)
    {
        if (what != (int)NotificationWMCloseRequest && what != (int)NotificationPredelete) return;
        // freeing child nodes is only safe while we are still in the tree (a window close);
        // during predelete the engine is already tearing the tree down around us
        if (IsInsideTree() && !_tornDown) { StopPreview(); FreeKeysoundBank(); }
        Teardown();
    }

    private bool _tornDown;

    /// <summary>Release everything the process is holding. Quitting used to leave the keysound
    /// bank, the test-chart stream, the decoded OJN charts and up to 48 ~1.9 MB cover textures
    /// live until the OS reclaimed them — this machine is commit-limited. Deliberately does NOT
    /// mutate the scene tree (the child audio nodes are freed with us).</summary>
    private void Teardown()
    {
        if (_tornDown) return;
        _tornDown = true;
        FlushSettings();   // quitting mid-song still persists
        try
        {
            _previewBank?.StopAll();
            _keysoundBank?.StopAll();
            _player.Stop();
            _player.Stream = null;
        }
        catch (Exception e) { GD.PushWarning($"teardown: {e.Message}"); }
        _previewActive = false;
        _previewEvents.Clear();
        _session = null;
        _duo = null;
        _keysoundPlayable = null;
        _ojnCache.Clear();
        _ojnCacheOrder.Clear();
        foreach (ImageTexture? tex in _coverCache.Values) tex?.Dispose();
        _coverCache.Clear();
        _coverOrder.Clear();
        _curveCache.Clear();
        _curveOrder.Clear();
        _profileUnicorn?.Dispose();
        _profileUnicorn = null;
        _kidStar?.Dispose();
        _kidStar = null;
    }

    // ---- pause / restart ----
    private enum PauseState { None, Paused, ConfirmRestart, Countdown }
    private PauseState _pause = PauseState.None;
    private double _countdownLeft;

    // ---- wizard ----
    private const double WizardBpm = 120.0;
    private const double WizardBeatMs = 60000.0 / WizardBpm;
    private const double WizardFirstBeatMs = 1000.0;   // must match make_test_chart.py
    private readonly List<double> _taps = new();

    // per-profile history — "tom" keeps the original file so his stats are untouched
    private string HistoryPath => ProjectSettings.GlobalizePath(
        Settings.ActiveProfile == "tom" ? "user://history.jsonl" : $"user://history_{Settings.ActiveProfile}.jsonl");

    // ---- 2-player history: races, not solo runs. One Core DuoRunSummary per race, JSONL.
    // Named explicitly (not via HistoryPath) because the profile card shows the running tally
    // before the duo profile has been selected. ----
    private static string DuoHistoryPath => ProjectSettings.GlobalizePath("user://history_duo.jsonl");

    private static List<DuoRunSummary> LoadDuoRaces()
    {
        var races = new List<DuoRunSummary>();
        try
        {
            if (!File.Exists(DuoHistoryPath)) return races;
            foreach (string line in File.ReadLines(DuoHistoryPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (System.Text.Json.JsonSerializer.Deserialize<DuoRunSummary>(line) is { } r) races.Add(r);
                }
                catch (System.Text.Json.JsonException) { /* skip corrupt lines, keep the rest */ }
            }
        }
        catch (Exception e) { GD.PushWarning($"duo history: {e.Message}"); }
        return races;
    }

    /// <summary>Cached head-to-head tally — the profile card redraws at 240 fps and this
    /// reads a file. Invalidated whenever a race is written.</summary>
    private string? _duoRecord;

    private string DuoRecordLine()
    {
        if (_duoRecord is not null) return _duoRecord;
        List<DuoRunSummary> races = LoadDuoRaces();
        if (races.Count == 0) return _duoRecord = "";
        DuoRunSummary last = races[^1];
        int p1 = races.Count(r => r.Winner == r.P1Name);
        int p2 = races.Count(r => r.Winner == r.P2Name);
        return _duoRecord = $"{races.Count} races · {last.P1Name} {p1} – {p2} {last.P2Name}";
    }

    /// <summary>Append one race. Autoplay demos are never recorded — SaveRunArtifacts cannot do
    /// this job: in duo _session is always null, so it returns on its own first line.</summary>
    private void SaveDuoRun()
    {
        if (_duo is null || _duo.Autoplay || _runSaved) return;
        _runSaved = true;
        try
        {
            var sides = _duo.Standings;
            DuoRunSummary race = DuoRunSummary.Build(
                _currentSlot?.SongTitle ?? "2-player", _currentSlot?.DiffName ?? "", DateTime.Now.ToString("o"),
                sides[0].name, sides[0].score, sides[1].name, sides[1].score,
                _settings.DuoPlayer2Level, _settings.DuoPlayer1SevenKey);
            Directory.CreateDirectory(Path.GetDirectoryName(DuoHistoryPath)!);
            File.AppendAllText(DuoHistoryPath, System.Text.Json.JsonSerializer.Serialize(race) + "\n");
            _duoRecord = null;   // the profile card's cached tally is now stale
        }
        catch (Exception e) { GD.PushWarning($"duo run save failed: {e.Message}"); }
    }

    /// <summary>
    /// Keep the opening window inside the screen and centred. The project asks for a tall window
    /// (taller = more notechart under "expand" scaling), which would otherwise hang off the bottom
    /// of a shorter display — including the ultrawide, where 1080 is all the height there is.
    /// </summary>
    private static void FitWindowToScreen()
    {
        try
        {
            int screen = DisplayServer.WindowGetCurrentScreen();
            Vector2I usable = DisplayServer.ScreenGetUsableRect(screen).Size;
            Vector2I want = DisplayServer.WindowGetSize();
            var fitted = new Vector2I(
                Math.Clamp(want.X, 720, Math.Max(720, usable.X - 40)),
                Math.Clamp(want.Y, 480, Math.Max(480, usable.Y - 60)));
            if (fitted != want) DisplayServer.WindowSetSize(fitted);

            Vector2I origin = DisplayServer.ScreenGetUsableRect(screen).Position;
            DisplayServer.WindowSetPosition(origin + (usable - fitted) / 2);
        }
        catch (Exception e) { GD.PushWarning($"window fit skipped: {e.Message}"); }
    }

    public override void _Ready()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        UiTokens.Load();
        _font = UiTokens.Data_;
        _player = new AudioStreamPlayer();
        AddChild(_player);
        _clock = new AudioClock(_player);
        // capped, vsync stays OFF: 1000 fps while playing adds ≤1 ms sampling quantisation
        // (noise against the σ<10 ms gate); the _state setter drops menus to 240
        Engine.MaxFps = 240;

        FitWindowToScreen();

        _songsDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "songs"));
        _skinsDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "skins"));
        try { Directory.CreateDirectory(_songsDir); }
        catch (Exception e) { GD.PushWarning($"songs dir: {e.Message}"); }

        string[] args = OS.GetCmdlineUserArgs();

        // profile boot: interactive launches choose a player first; automated runs (tests,
        // tours) select immediately — --profile=NAME overrides, default "tom"
        string? profileArg = args.FirstOrDefault(a => a.StartsWith("--profile="))?["--profile=".Length..];
        // prefix matching, not equality: every --autotest*/--shots* variant must boot straight
        // into a built library (an exact-match list silently skipped new flags)
        bool automated = args.Any(a => a is "--smoke" or "--scan-songs"
            || a.StartsWith("--autotest") || a.StartsWith("--shots"));
        if (automated || profileArg is not null)
        {
            SelectProfile(profileArg ?? "tom");
            _profileChosen = true;   // automated runs never see the picker
        }
        else
        {
            // settings placeholder until a profile is chosen (nothing user-visible reads it yet)
            _settings = new Settings();
            _state = State.Profile;
        }

        if (args.Contains("--smoke")) { GetTree().Quit(SmokeTest.Run(_testChartPaths.ToList())); return; }
        if (args.Contains("--scan-songs")) { GetTree().Quit(ScanAllSongs()); return; }
        if (args.Contains("--autotest")) _autotestTimer = 0;
        if (args.Contains("--autotest-ojn")) { _autotestTimer = 0; _autotestOjn = true; }
        if (args.Contains("--autotest-duo")) { GetTree().Quit(DuoSelfTest()); return; }
        if (args.Contains("--autotest-input")) { GetTree().Quit(InputSelfTest()); return; }
        if (args.Contains("--shots"))
        {
            _shotsDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "reports", "shots"));
            Directory.CreateDirectory(_shotsDir);
            _shotsTimer = 0;
        }
        if (args.Contains("--shots-duo"))
        {
            _shotsDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "reports", "shots"));
            Directory.CreateDirectory(_shotsDir);
            _tourActive = true;
            _duoShotTimer = 0;
        }
        string? styleArg = args.FirstOrDefault(a => a == "--shots-styles" || a.StartsWith("--shots-styles="));
        if (styleArg is not null)
        {
            _styleShotsDir = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "reports", "style_shots"));
            Directory.CreateDirectory(_styleShotsDir);
            int eq = styleArg.IndexOf('=');
            _styleShotsList = ParseStyleList(eq >= 0 ? styleArg[(eq + 1)..] : "");
            _styleShotsTimer = 0;
        }
        if (_shotsTimer >= 0 || _styleShotsTimer >= 0)
        {
            _tourActive = true;                                // SaveSettings() no-ops for the whole tour
            _tourThemeSnapshot = _settings.GameTheme.Clone();  // restored before quitting
        }
    }

    // ---- --shots: scripted photo tour (windowed) — saves PNGs of every screen and theme so
    // the visuals can be verified from actual pixels instead of guesswork ----
    private double _shotsTimer = -1;
    private int _shotsStep;
    private string _shotsDir = "";
    private static readonly string[] ShotThemes =
        { "o2classic", "neon", "aurora", "glass", "minimal", "ez2red", "rgb", "default" };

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
    /// Runs ALL TEN configurations (3-key/7-key player 1 × player-2 level 1-5) rather than
    /// whatever happened to be in the settings file: the file is not in the repo, so the gate
    /// could go green having exercised one configuration and never touched DuoChart.Thin.
    /// </summary>
    private int DuoSelfTest()
    {
        Chart? chart = DefaultShotSlot()?.TestChart;
        if (chart is null) { GD.PrintErr("DUO SELFTEST FAIL: no test chart"); return 1; }

        Settings.ActiveProfile = "duo";
        _settings = Settings.Load();

        int failures = 0;
        foreach (bool seven in new[] { false, true })
            for (int level = 1; level <= 5; level++)
                failures += DuoSelfTestOne(chart, seven, level);
        failures += DuoAutoplaySelfTest(chart);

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

            // the key-count setting must be reachable and must actually take
            int before = _settings.Keys;
            _settings.KeyCount = Math.Clamp(before + 1, 3, 7);
            Check($"[{profile}] key count is adjustable ({before} → {_settings.Keys})",
                _settings.Keys == Math.Clamp(before + 1, 3, 7));
            _settings.KeyCount = -1;
        }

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

            _pause = PauseState.None;
            Press(Key.Ctrl);
            Check("Ctrl pauses", _pause == PauseState.Paused);
            Press(Key.Down);
            Check("volume still adjustable while paused", _settings.MasterVolume < 0.2 + 0.001);
            _pause = PauseState.None;
            _session = null; _duo = null; _state = State.Menu;
        }

        Settings.ActiveProfile = "tom";
        _settings = Settings.Load();
        GD.Print(failures == 0 ? "INPUT SELFTEST OK" : $"INPUT SELFTEST: {failures} failure(s)");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>One duo configuration: chart shape assertions, then a full played-through race.</summary>
    private int DuoSelfTestOne(Chart chart, bool seven, int level)
    {
        // the self-test drives the same preparation the real match uses
        Chart folded = DuoChart.ToThreeLanes(chart);
        double thinGap = DuoSession.GapForLevel(level);
        var duo = new DuoSession(chart, seven ? chart : folded,
            thinGap > 0 ? DuoChart.Thin(folded, thinGap) : folded,
            _settings, "TOM", "MIA", seven ? JudgeEngine.Columns : DuoChart.Lanes, DuoChart.Lanes);
        string tag = $"{(seven ? "7K" : "3K")}/L{level}";
        int failures = 0;

        // --- player 2's generated chart. An EMPTY side is not harmless: JudgeEngine.Finished
        // is true on the first Update, so the song would silently end 1.5 s in.
        IReadOnlyList<ChartNote> p2 = duo.NotesOf(1);
        if (p2.Count == 0)
        {
            GD.PrintErr($"  FAIL {tag}: player 2 chart is EMPTY");
            failures++;
        }
        int lanes = p2.Select(n => n.Col).Distinct().Count();
        if (p2.Count >= 12 && lanes != 3)
        {
            GD.PrintErr($"  FAIL {tag}: player 2 uses {lanes} lane(s) over {p2.Count} notes, not 3");
            failures++;
        }
        double gap = DuoSession.GapForLevel(level);
        if (gap > 0)
            for (int i = 1; i < p2.Count; i++)
            {
                // mirrors DuoChart.Thin's own anchor: a hold may be followed one gap before its tail
                ChartNote prev = p2[i - 1];
                double anchor = prev.IsLong ? Math.Max(prev.T, prev.TailT - gap) : prev.T;
                if (p2[i].T - anchor >= gap - 1) continue;
                GD.PrintErr($"  FAIL {tag}: notes at {anchor:F0}/{p2[i].T:F0} ms are closer than {gap:F0} ms");
                failures++;
                break;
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
        Chart autoFolded = DuoChart.ToThreeLanes(chart);
        var duo = new DuoSession(chart, chart, DuoChart.Thin(autoFolded, DuoSession.GapForLevel(2)),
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

    // ---- --shots-duo: profile screen + a live 2-player field, for pixel verification ----
    private double _duoShotTimer = -1;
    private int _duoShotStep;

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

    private void SaveShot(string name)
    {
        Image img = GetViewport().GetTexture().GetImage();
        img.SavePng(Path.Combine(_shotsDir, name + ".png"));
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

    // ---- --shots-styles[=LIST]: scripted combo-style tour — boot, start the last test chart
    // with autoplay, then every 1.6 s save style_NNN.png and step to the next style in the
    // list (comma values and A-B ranges; default 0-23). Settings are NEVER saved in this
    // mode — the original theme is restored before quitting. ----
    private double _styleShotsTimer = -1;
    private bool _styleShotsStarted;
    private int _styleShotsStep;
    private string _styleShotsDir = "";
    private List<int> _styleShotsList = new();
    // photo tours must never touch the player's real theme: SaveSettings() is gated off and
    // the whole GameTheme is restored before quitting (a stray keypress can't persist anything)
    private bool _tourActive;
    private ThemeProfile? _tourThemeSnapshot;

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

    // ------------------------------------------------------------- menu build

    private void BuildMenu()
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

        ApplyFilter();
    }

    private void LoadBests()
    {
        _bests = new Dictionary<string, BestStats>();
        try
        {
            foreach (RunSummary run in PlayHistory.LoadAll(HistoryPath))
            {
                if (!_bests.TryGetValue(run.ChartKey, out BestStats? b))
                    _bests[run.ChartKey] = b = new BestStats();
                b.Plays++;
                if (DateTime.TryParse(run.PlayedAt, null, System.Globalization.DateTimeStyles.RoundtripKind,
                        out DateTime playedAt) && playedAt > b.LastPlayed)
                    b.LastPlayed = playedAt;
                if (run.MaxCombo > b.BestCombo) b.BestCombo = run.MaxCombo;
                if (run.Accuracy >= b.BestAcc)
                {
                    b.BestAcc = run.Accuracy;
                    b.BestCoolPct = run.TotalJudged > 0 ? (double)run.Cool / run.TotalJudged : 0;
                }
            }
        }
        catch (Exception e) { GD.PushWarning($"history read: {e.Message}"); }
    }

    /// <summary>
    /// Open the search box on a CLEAN query. Re-opening it with the previous text still in the
    /// field meant the next keystroke appended to the old search, so a second Ctrl+F looked like
    /// it had stopped working.
    /// </summary>
    private void StartSearch()
    {
        _searchMode = true;
        if (_searchQuery.Length > 0) { _searchQuery = ""; ApplyFilter(); }
    }

    private static string FavKey(SongEntry entry) => $"{entry.Title}|{entry.Artist}";

    /// <summary>Order the visible library by the active sort mode (O cycles SortNames).</summary>
    private List<SongEntry> SortView(List<SongEntry> view)
    {
        double Level(SongEntry s) => s.Slots.Count > 0 ? s.Slots.Max(d => d.Level) : 0;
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
        foreach (DiffSlot slot in s.Slots)
            if (_bests.TryGetValue(slot.ChartKey, out BestStats? b)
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

    private void ApplyFilter()
    {
        // the song under the cursor is what the player is looking at — a re-sort or a filter
        // toggle must not shuffle the list out from under them and land on a numeric index
        SongEntry? keep = _filtered.ElementAtOrDefault(_menuIndex);

        IEnumerable<SongEntry> view = _songs;
        if (_favoritesOnly)
            view = view.Where(s => _settings.Favorites.Contains(FavKey(s)));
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
        // reference equality is safe: SongEntry instances are stable until BuildMenu rebuilds them
        int kept = keep is null ? -1 : _filtered.IndexOf(keep);
        _menuIndex = kept >= 0 ? kept : Math.Clamp(_menuIndex, 0, Math.Max(0, _filtered.Count - 1));
        ResetPreviewDwell();
        _menuAnimStart = Time.GetTicksMsec();   // §5: rows stagger back in after every re-filter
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
        StopPreview();
        _selIdleSince = Time.GetTicksMsec();
        _previewForIndex = -1;
    }

    private void StopPreview()
    {
        if (_previewUsesPlayer && _state == State.Menu) _player.Stop();
        _previewUsesPlayer = false;
        _previewActive = false;
        _previewClock.Stop();
        _previewEvents.Clear();
        if (_previewBank is not null)
        {
            _previewBank.StopAll();
            RemoveChild(_previewBank);
            _previewBank.QueueFree();
            _previewBank = null;
        }
    }

    private void BuildOjnPreview(OjnData data, DiffSlot slot)
    {
        OjnPlayableChart p = data.Playable;
        _previewBank = KeysoundBank.FromSamples(data.Samples);
        AddChild(_previewBank);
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
                (_, int sample, float vol, bool bgm) = _previewEvents[_previewIdx];
                _previewBank?.Play(sample, vol * 0.8f, bgm);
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
        if (slot is null || slot.BmsPath is not null) return;   // BMS preview: not yet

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
            // does — the tab is just a persistent, visible way to ask for the same thing
            DiffSlot bas = entry.Slots.OrderByDescending(s => s.Level).First();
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
        return entry.Slots.FirstOrDefault(s => s.DiffName == want)
            ?? entry.Slots[Math.Min(_diffFilter, entry.Slots.Count - 1)];
    }

    // ---------------------------------------------------------------- process

    public override void _Process(double delta)
    {
        if (_autotestTimer >= 0) AutotestTick(delta);
        if (_shotsTimer >= 0) ShotsTick(delta);
        if (_duoShotTimer >= 0) DuoShotsTick(delta);
        if (_styleShotsTimer >= 0) StyleShotsTick(delta);
        if (_state == State.Menu && _autotestTimer < 0 && _shotsTimer < 0 && _styleShotsTimer < 0) PreviewTick();

        // a load abandoned via Esc lands here: observe the fault (no silent unobserved
        // TaskException) or bank the result so the next Enter on the song is instant
        if (_abandonedLoadTask is { IsCompleted: true })
        {
            if (_abandonedLoadTask.IsFaulted)
                GD.PushWarning($"abandoned load failed: {_abandonedLoadTask.Exception?.GetBaseException().Message}");
            else
                CacheOjn(_abandonedLoadKey, _abandonedLoadTask.Result);
            _abandonedLoadTask = null;
            _abandonedLoadKey = "";
        }

        switch (_state)
        {
            case State.Loading:
                LoadingTick();
                break;

            case State.Playing or State.Wizard:
            {
                if (_state == State.Playing && _pause == PauseState.Countdown)
                {
                    _countdownLeft -= delta;
                    if (_countdownLeft <= 0)
                    {
                        _clock.Resume();
                        _keysoundBank?.SetPaused(false);
                        _pause = PauseState.None;
                    }
                }
                if (_state == State.Playing && _pause != PauseState.None) break;

                double clockMs = _clock.Update(delta);
                if (_state == State.Playing && _duo is not null)
                {
                    _duo.Update(clockMs - _settings.AudioOffsetMs);
                    if (_duo.Over) FinishSession();
                }
                else if (_state == State.Playing && _session is not null)
                {
                    _session.Update(clockMs - _settings.AudioOffsetMs);
                    if (_session.Over)
                    {
                        if (_endless && !_session.Score.RunEnded)
                        {
                            // endless mode: bank the run, breathe 2 s, go again
                            if (_endlessRestartAt == 0)
                            {
                                SaveRunArtifacts();
                                LoadBests();
                                _endlessRestartAt = Time.GetTicksMsec() + 2000;
                            }
                            else if (Time.GetTicksMsec() >= _endlessRestartAt)
                            {
                                _endlessRestartAt = 0;
                                RestartSession();
                            }
                        }
                        else
                        {
                            FinishSession();
                        }
                    }
                }
                break;
            }
        }
        QueueRedraw();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // Header controls are real buttons: if it looks clickable it has to BE clickable.
        // wheel scrolls the song list, like any list in any application
        if (@event is InputEventMouseButton { Pressed: true } wheel && _state == State.Menu
            && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown
            && !_studioOpen && !_duoLevelOpen && _filtered.Count > 0)
        {
            MoveSelection(wheel.ButtonIndex == MouseButton.WheelUp ? -1 : +1);
            return;
        }

        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click
            && _state == State.Menu && !_studioOpen && !_duoLevelOpen)
        {
            Vector2 p = click.Position;
            if (_settingsBtnRect.HasPoint(p)) { StopPreview(); _state = State.Options; _optionsRow = 0; return; }
            if (_profileChipRect.HasPoint(p))
            {
                StopPreview();
                _profileSel = Math.Max(0, Array.FindIndex(Profiles, e => e.id == Settings.ActiveProfile));
                _state = State.Profile;
                return;
            }
            if (_calibrateBtnRect.HasPoint(p)) { _wizardReturn = State.Menu; StartWizard(); return; }
            if (_searchBoxRect.HasPoint(p)) { StartSearch(); return; }

            // difficulty tabs
            for (int i = 0; i < _tabRects.Length; i++)
                if (_tabRects[i].Size.X > 0 && _tabRects[i].HasPoint(p))
                { _diffFilter = i; ResetPreviewDwell(); return; }

            // song rows: click selects, clicking the selected row plays it
            if (_rowHeight > 0 && _listRect.HasPoint(p) && _filtered.Count > 0)
            {
                int idx = _rowFirst + (int)((p.Y - _listRect.Position.Y) / _rowHeight);
                if (idx >= 0 && idx < _filtered.Count)
                {
                    if (idx == _menuIndex)
                    {
                        DiffSlot? slot = SlotFor(_filtered[idx]);
                        if (slot is not null) { if (DuoMode) OpenDuoLevels(slot); else Activate(slot); }
                    }
                    else { _menuIndex = idx; ResetPreviewDwell(); }
                }
                return;
            }
            return;
        }

        if (@event is not InputEventKey key || key.Echo) return;

        // Theme Studio: F2 toggles in menu or in-song; its nav keys take priority while open
        if (_state is State.Menu or State.Playing)
        {
            if (key.Pressed && key.Keycode == Key.F2 && !_studioOpen && !_searchMode)
            {
                _studioOpen = true;
                _studioRow = 0;
                return;
            }
            if (_studioOpen && StudioInput(key)) return;
            if (_duoLevelOpen && DuoLevelInput(key)) return;
        }

        switch (_state)
        {
            case State.Profile: ProfileInput(key); break;
            case State.Menu: MenuInput(key); break;
            case State.Wizard: WizardInput(key); break;
            case State.Playing: PlayingInput(key); break;
            case State.Results: ResultsInput(key); break;
            case State.Stats:
                if (key.Pressed && key.Keycode is Key.Escape or Key.T) _state = State.Menu;
                break;
            case State.Options: OptionsInput(key); break;
            case State.Loading:
                if (key.Pressed && key.Keycode == Key.Escape)
                {
                    if (_loadTask is not null && _loadSlot?.Ojn is not null)
                    {
                        // park, don't drop: the parse keeps running — _Process observes the
                        // fault or banks the result so re-entering the song is a cache hit
                        _abandonedLoadKey = OjnKey(_loadSlot.Ojn, _loadSlot.OjnDiff);
                        _abandonedLoadTask = _loadTask;
                    }
                    _loadTask = null;
                    _loadSlot = null;
                    _pendingLoad = null;
                    _state = State.Menu;
                }
                break;
        }
    }

    // ------------------------------------------------------------------ menu

    // custom-level input (C on an O2Jam song)
    private bool _customMode;
    private string _customInput = "";

    private void MenuInput(InputEventKey key)
    {
        // NOTE: the empty-list guard must NOT sit up here — when a search narrows to zero
        // results it would swallow Backspace/Escape and lock the user out of the query
        if (!key.Pressed) return;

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
                // Ctrl+F while already searching = start over, same as opening it fresh
                case Key.F when key.CtrlPressed:
                    _searchQuery = ""; ApplyFilter(); return;
                case Key.Escape:
                    _searchMode = false; _searchQuery = ""; ApplyFilter(); return;
                case Key.Enter or Key.KpEnter:
                    _searchMode = false; return;    // keep the filter, back to navigation
                // arrows never conflict with text entry — move the selection while typing
                case Key.Up: MoveSelection(-1); return;
                case Key.Down: MoveSelection(+1); return;
                case Key.Pageup: MoveSelection(-_pageSize); return;
                case Key.Pagedown: MoveSelection(+_pageSize); return;
                case Key.Backspace:
                    if (_searchQuery.Length > 0) { _searchQuery = _searchQuery[..^1]; ApplyFilter(); }
                    return;
                default:
                    string ch = CharFromKey(key);
                    if (ch.Length > 0) { _searchQuery += ch; ApplyFilter(); }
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
        if (Settings.IsMia && !key.CtrlPressed
            && key.Keycode is Key.A or Key.B or Key.E or Key.G or Key.V)
            return;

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
            case Key.T: OpenStats(); return;
            case Key.F1: StopPreview(); _state = State.Options; _optionsRow = 0; return;
            case Key.F8: _wizardReturn = State.Menu; StartWizard(); return;
            case Key.F5: BuildMenu(); return;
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
            case Key.Left: _diffFilter = (_diffFilter + 3) % 4; ResetPreviewDwell(); break;
            case Key.Right: _diffFilter = (_diffFilter + 1) % 4; ResetPreviewDwell(); break;
            case Key.F:
            {
                SongEntry entry = _filtered[_menuIndex];
                string fav = FavKey(entry);
                if (!_settings.Favorites.Remove(fav)) _settings.Favorites.Add(fav);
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
                SaveSettings();
                _profileSel = Settings.ActiveProfile == "tom" ? 1 : 0;
                _state = State.Profile;
                break;
            case Key.C:
            {
                DiffSlot? slot = SlotFor(_filtered[_menuIndex]);
                if (slot?.Ojn is not null) { _customMode = true; _customInput = ""; }
                else Flash("custom level — O2Jam songs only");
                break;
            }
            case Key.Enter or Key.KpEnter:
            {
                DiffSlot? slot = SlotFor(_filtered[_menuIndex]);
                if (slot is null) break;
                // 2-player: choose a difficulty per player before the match starts
                if (DuoMode) OpenDuoLevels(slot);
                else Activate(slot);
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

    private void Activate(DiffSlot slot)
    {
        StopPreview();
        _currentSlot = slot;
        if (slot.LibraryPath is not null) { StartLibrarySession(slot); return; }
        if (slot.TestChart is not null) { StartTestSession(slot.TestChart); return; }
        if (slot.Ojn is not null || slot.BmsPath is not null) { _pendingLoad = slot; _state = State.Loading; }
    }

    private static Color Fade(Color c, float a) => c with { A = c.A * a };

    /// <summary>§5: menu rows fade in with a ~20 ms per-row stagger over Base ms (alpha only).</summary>
    private float MenuRowAlpha(int visibleRow) =>
        Math.Clamp((Time.GetTicksMsec() - _menuAnimStart - visibleRow * 20f) / UiTokens.Base, 0f, 1f);

    /// <summary>Flat lowercase wordmark (§4.2): `o2` in the hardcoded signal accent,
    /// `tom` in text, Display face.</summary>
    private void DrawWordmark(Vector2 pos, int size = 20)
    {
        Font disp = UiTokens.Display;
        DrawString(disp, pos, "o2", HorizontalAlignment.Left, -1, size, UiTokens.ProfileSignal);
        float w = disp.GetStringSize("o2", HorizontalAlignment.Left, -1, size).X;
        DrawString(disp, new Vector2(pos.X + w, pos.Y), "tom", HorizontalAlignment.Left, -1, size, UiTokens.Text);
    }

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
            return cached.Length > 0 ? cached : null;
        float[] curve = Array.Empty<float>();
        try
        {
            Chart? chart = slot.TestChart ?? (slot.Ojn is not null ? OjnConverter.Convert(slot.Ojn, slot.OjnDiff).Chart : null);
            if (chart is not null) curve = ChartAnalysis.DensityCurve(chart);
        }
        catch (Exception e) { GD.PushWarning($"density curve: {e.Message}"); }
        _curveCache[key] = curve;                    // empty = negative cache (don't retry per frame)
        _curveOrder.Add(key);
        while (_curveOrder.Count > 16)
        {
            _curveCache.Remove(_curveOrder[0]);
            _curveOrder.RemoveAt(0);
        }
        return curve.Length > 0 ? curve : null;
    }

    /// <summary>Song select (§4.2): list 60% / detail 40%, separated by whitespace, flat void.</summary>
    private void DrawMenu()
    {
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

        // who's playing + settings — pinned top-right, always visible and clickable
        DrawProfileChip(_w - margin, headBase - 26);
        DrawSettingsButton(_profileChipRect.Position.X - 12, headBase - 26);
        DrawCalibrateButton(_settingsBtnRect.Position.X - 12, headBase - 26);

        // O2Jam's own EX/NX/HX for Tom; plain English for a reader who has never seen the game
        string[] baseTabs = Settings.ActiveProfile == "tom" ? DiffNames : new[] { "EASY", "NORMAL", "HARD" };
        string customLabel = _filtered.Count > 0
            ? $"CUSTOM {CustomLevelFor(_filtered[_menuIndex])}" : "CUSTOM";
        string[] tabs = baseTabs.Append(customLabel).ToArray();
        float tx = margin + 176;
        for (int i = 0; i < tabs.Length; i++)
        {
            bool on = i == _diffFilter;
            DrawString(data, new Vector2(tx, headBase), tabs[i], HorizontalAlignment.Left, -1, UiTokens.Data,
                on ? UiTokens.Text : UiTokens.Muted);
            float tw = data.GetStringSize(tabs[i], HorizontalAlignment.Left, -1, UiTokens.Data).X;
            // active tab = selected element, hardcoded signal accent (base UI never themes)
            if (on) DrawRect(new Rect2(tx, headBase + 8, tw, 2), UiTokens.ProfileSignal);
            if (i < _tabRects.Length) _tabRects[i] = new Rect2(tx - 6, headBase - 16, tw + 12, 26);
            tx += tw + 24;
        }

        const float searchW = 240;
        float searchX = listRight - searchW;
        // a real field: a surface you can click, not a hint floating in space
        _searchBoxRect = new Rect2(searchX, headBase - 20, searchW, 30);
        DrawRect(_searchBoxRect, UiTokens.Raise);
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
            UiTokens.MicroLabel(this, new Vector2(margin, 72),
                $"{_filtered.Count} songs · press Enter to play");
        }

        // live mode flags — the one place amber belongs in this header (§2.1: live data only)
        var live = new List<string>();
        if (_endless) live.Add("endless");
        if (_autoplay) live.Add("autoplay");
        if (_favoritesOnly) live.Add("favourites");
        if (_genreFilter.Length > 0) live.Add($"genre {_genreFilter}");
        if (_similarTo is not null) live.Add($"similar{(_similarIsAudio ? " (sound)" : "")} → {_similarTo.Title}");
        if (live.Count > 0)
            DrawString(data, new Vector2(margin, 88), string.Join(" · ", live).ToUpperInvariant(),
                HorizontalAlignment.Right, (int)listW, UiTokens.Micro, UiTokens.Signal);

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
        for (int i = first; i < Math.Min(_filtered.Count, first + maxVisible); i++)
        {
            SongEntry entry = _filtered[i];
            float top = listTop + (i - first) * rowH;
            float alpha = MenuRowAlpha(i - first);
            bool selected = i == _menuIndex;
            if (selected)
            {
                DrawRect(new Rect2(margin, top, listW, rowH), Fade(UiTokens.Raise, alpha));
                DrawRect(new Rect2(margin, top, 2, rowH), Fade(UiTokens.ProfileSignal, alpha));
            }
            float titleY = top + 19, subY = top + 36;

            DiffSlot? slot = SlotFor(entry);
            if (slot is null) continue;
            if (_settings.Favorites.Contains(FavKey(entry)))
                DrawString(data, new Vector2(margin + 10, titleY), "★", HorizontalAlignment.Left, -1,
                    UiTokens.Micro, Fade(UiTokens.Muted, alpha));
            if (_bests.ContainsKey(slot.ChartKey))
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
            bool named = entry.Slots.Any(ds => Array.IndexOf(DiffNames, ds.DiffName) >= 0);
            for (int si = 0; si < 3; si++)
            {
                DiffSlot? ds = named
                    ? entry.Slots.FirstOrDefault(d => d.DiffName == DiffNames[si])
                    : si < entry.Slots.Count ? entry.Slots[si] : null;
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
            ComboStyles.Draw(this, spec, "234", new Vector2(bandCx, _h * 0.34f),
                specSize, (float)prof.ComboOpacity, 1, 0f, 0f);
            ComboStyles.DrawWord(this, spec, "COOL", new Vector2(bandCx, _h * 0.34f + specSize * 0.9f),
                UiTokens.JudgementSize, ComboStyles.WordColor(spec, 1, JudgementTier.Cool));
        }
        else if (_filtered.Count > 0)
        {
            SongEntry sel = _filtered[_menuIndex];
            DiffSlot? infoSlot = SlotFor(sel);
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
                if (_bests.TryGetValue(infoSlot.ChartKey, out BestStats? best))
                {
                    dy = DetailRow(detailX, dy, detailW, "best", GradeScale.ForAccuracy(best.BestAcc));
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

        // ---- footer: plain muted key legend, no fills, no rules (§4.2) ----
        if (_studioOpen) return;   // the dock owns the right edge; a clipped legend reads as broken
        float fy = _h - 40;
        if (kid)
        {
            // exactly the four keys MenuInput still accepts on a kid profile
            UiKit.KeyRow(this, data, new Vector2(margin, fy), new[]
            {
                ("↑↓", "pick"), ("←→", "easy/normal/hard"), ("Enter", "play"), ("Esc", "back"),
            });
        }
        else
        {
            UiKit.KeyRow(this, data, new Vector2(margin, fy), new[]
            {
                ("Enter", "play"), ("←→", "difficulty"), ("/", "search"), ("O", "sort"), ("⇧O", "asc/desc"), ("Tab", "genre ±"),
                ("S", "similar"), ("C", "custom"), ("F", "fav"), ("V", "fav view"),
            });
            UiKit.KeyRow(this, data, new Vector2(margin, fy + 18), new[]
            {
                ("A", "autoplay"), ("B", $"judge {_settings.JudgeMode}"), ("G", $"gauge {_settings.GaugeMode}"),
                ("E", "endless"), ("⇧A-Z", "jump"), ("T", "stats"), ("P", "switch player"), ("F1", "settings"),
                ("F2", "studio"), ("F5", "rescan"), ("Esc", "quit"),
            });
        }
        if (_menuError.Length > 0)
            DrawString(data, new Vector2(margin, fy - 20), $"load error: {_menuError}", HorizontalAlignment.Left,
                (int)(_w - margin * 2), UiTokens.Micro, UiTokens.Text);

        // ---- custom-level input (C on an O2Jam song) ----
        if (_customMode)
        {
            const float cw = 320, ch = 88;
            float cx = MathF.Round((_w - cw) / 2), cy = MathF.Round(_h * 0.35f);
            DrawRect(new Rect2(cx, cy, cw, ch), UiTokens.Raise);
            DrawRect(new Rect2(cx, cy, 2, ch), UiTokens.ProfileSignal);
            UiTokens.MicroLabel(this, new Vector2(cx + 16, cy + 24), "custom level 1–60");
            DrawString(data, new Vector2(cx + 16, cy + 52), $"Lv {_customInput}_", HorizontalAlignment.Left, -1,
                UiTokens.Section, UiTokens.Text);
            UiKit.KeyRow(this, data, new Vector2(cx + 16, cy + 74),
                new[] { ("Enter", "generate"), ("Esc", "cancel") });
        }
    }

    private ImageTexture? GetCover(OjnHeader header)
    {
        if (_coverCache.TryGetValue(header.SourcePath, out ImageTexture? cached)) return cached;
        ImageTexture? tex = null;
        try
        {
            byte[]? bytes = OjnParser.ReadCover(header);
            if (bytes is not null)
            {
                var img = new Image();
                if (img.LoadJpgFromBuffer(bytes) != Error.Ok && img.LoadPngFromBuffer(bytes) != Error.Ok)
                    img = null!;
                if (img is not null) tex = ImageTexture.CreateFromImage(img);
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

    /// <summary>The theme profile the current context edits (Theme Studio scoping).</summary>
    private ThemeProfile ActiveProfile() =>
        _state == State.Playing ? _settings.GameTheme : _settings.MenuTheme;

    /// <summary>
    /// Master volume. The slider is squared before conversion: a linear 0-1 mapped straight to dB
    /// is nearly silent for most of its travel and imperceptible near the top (0.95 is −0.4 dB),
    /// which is why turning it down "did nothing". Squared, 50% lands at −12 dB — an obvious halving.
    /// </summary>
    private void ApplyVolume()
    {
        double v = Math.Clamp(_settings.MasterVolume, 0, 1);
        AudioServer.SetBusVolumeDb(0, v <= 0.001 ? -60f : Mathf.LinearToDb((float)(v * v)));
    }

    /// <summary>Volume change: apply, persist, and show a bar you can actually read.</summary>
    private void NudgeVolume(double delta)
    {
        _settings.MasterVolume = Math.Clamp(_settings.MasterVolume + delta, 0, 1);
        ApplyVolume();
        _settingsDirty = true;
        int filled = (int)Math.Round(_settings.MasterVolume * 10);
        Flash($"VOLUME  {new string('▮', filled)}{new string('▯', 10 - filled)}  {_settings.MasterVolume:P0}");
    }

    private void RebuildSkin()
    {
        _gameSkin = SkinAssets.Compose(_settings.GameTheme, _skinsDir);
        _session?.SetSkin(_gameSkin);
    }

    // ------------------------------------------------------------ theme studio (§4.3)

    private bool _studioOpen;
    private int _studioRow;
    private const float StudioDockW = 360;   // dock width — DrawMenu's specimen band hangs off it too
    private const int StudioComboRow = 0;
    private const int StudioLayoutFirst = 1;
    private const int StudioResetRow = 7;
    private const int StudioPresetFirst = 8;
    // The base UI is HARDCODED — a "theme" only changes the combo number + judgement words
    // (ComboStyle), so the studio is a combo-style picker + layout sliders + presets.
    private static readonly string[] StudioRows =
    {
        "Judgement theme",
        "Combo size", "Combo opacity", "Combo position", "Judgement position", "Judgement size",
        "HUD scale",
        "Reset", "Preset 1", "Preset 2", "Preset 3",
    };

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
                p.ComboOpacity = Math.Clamp(p.ComboOpacity + 0.05 * direction, 0.10, 1.0);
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

    /// <summary>§4.3: opaque right-side dock, full height — rows name-left / value-right,
    /// hairline separators, micro-label sections, sliders on the numeric rows.</summary>
    private void DrawStudio()
    {
        Font data = _font;
        ThemeProfile p = ActiveProfile();
        const float w = StudioDockW;
        float x = _w - w;
        DrawRect(new Rect2(x, 0, w, _h), UiTokens.Void);    // opaque underlay
        DrawRect(new Rect2(x, 0, w, _h), UiTokens.Raise);   // the dock surface

        const float pad = 24;
        float cx = x + pad, cw = w - pad * 2;
        UiTokens.MicroLabel(this, new Vector2(cx, 32), "theme studio");
        DrawString(data, new Vector2(cx, 52),
            _state == State.Playing ? "editing in-song · live preview" : "editing dashboard · live preview",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);

        float ry = 76;
        const float rowH = 28;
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
            if (sel) DrawRect(new Rect2(x, ry, 2, rowH), UiTokens.ProfileSignal);
            float baseY = ry + 18;
            DrawString(data, new Vector2(cx, baseY), StudioRows[i], HorizontalAlignment.Left, -1, UiTokens.Data,
                sel ? UiTokens.Text : UiTokens.Text with { A = 0.72f });
            if (i is >= StudioLayoutFirst and < StudioResetRow)
            {
                float frac = i switch
                {
                    1 => (float)((p.ComboScale - 0.5) / 1.5),
                    2 => (float)((p.ComboOpacity - 0.10) / 0.90),
                    3 => (float)((p.ComboY + 300) / 600),
                    4 => (float)((p.JudgeY + 300) / 600),
                    5 => (float)((p.JudgeScale - 0.5) / 1.5),
                    _ => (float)((p.HudScale - 0.7) / 0.9),
                };
                // track starts past the longest label and keeps only the value column on the
                // right — 116 px of travel instead of a toy-like 56
                UiKit.Slider(this, new Rect2(cx + 140, ry + 4, cw - 140 - 56, rowH - 8), frac);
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

    // ---------------------------------------------------------------- session

    /// <summary>The one place a run starts. Every start path used to repeat this five-way, which
    /// made it the likeliest home for a start-of-song timing bug. A null historyTitle skips the
    /// baseline capture (the restart path keeps the run it is comparing against).</summary>
    private void BeginRun(IClock clock, string? historyTitle, string? historyDiff)
    {
        if (historyTitle is not null) CaptureHistoryBaseline(historyTitle, historyDiff ?? "");
        _pause = PauseState.None;
        _state = State.Playing;
        clock.Start();
        // 2-player: the OTHER player still has their hands off the numpad when Enter is pressed,
        // so the first bar of every race used to be thrown away. Solo never gets a countdown —
        // whoever pressed Enter already has their hands on the keys, and R is practice's most
        // used key. The existing Countdown tick resumes the clock at zero.
        if (_duo is not null && !_autoplay)
        {
            clock.Pause();
            _keysoundBank?.SetPaused(true);
            _pause = PauseState.Countdown;
            _countdownLeft = 3.0;
        }
        TickSession(clock.CurrentMs - _settings.AudioOffsetMs);
    }

    /// <summary>The one place a run pauses.</summary>
    private void PauseRun()
    {
        _clock.Pause();
        _keysoundBank?.SetPaused(true);
        _pause = PauseState.Paused;
    }

    private void StartTestSession(Chart chart)
    {
        AudioStream? stream = LoadTestAudio(chart.Meta.AudioFile);
        if (stream is null) return;
        _player.Stream = stream;
        var clock = new AudioClock(_player);
        _clock = clock;
        BeginSession(chart);
        BeginRun(clock, chart.Meta.Title, chart.Meta.Difficulty.Name);
    }

    private void StartLibrarySession(DiffSlot slot)
    {
        try
        {
            Chart chart = slot.TestChart!;
            string folder = Path.GetDirectoryName(slot.LibraryPath!)!;
            string audioPath = Path.Combine(folder, chart.Meta.AudioFile);
            var warnings = new List<string>();
            AudioStream? stream = KeysoundBank.StreamFromFile(audioPath, warnings);
            foreach (string w in warnings) GD.PushWarning($"library audio: {w}");
            if (stream is null)
            {
                _menuError = $"audio not loadable: {audioPath}";
                _state = State.Menu;
                return;
            }
            _player.Stream = stream;
            var clock = new AudioClock(_player);
            _clock = clock;
            BeginSession(chart);
            BeginRun(clock, chart.Meta.Title, chart.Meta.Difficulty.Name);
        }
        catch (Exception e)
        {
            GD.PushError($"library session failed: {e}");
            _menuError = e.Message;
            _state = State.Menu;
        }
    }

    /// <summary>Loading state: kick the background parse once, poll it, finish on main thread.
    /// The spinner stays alive because nothing blocks the frame loop.</summary>
    private void LoadingTick()
    {
        if (_pendingLoad is not null)
        {
            DiffSlot slot = _pendingLoad;
            _pendingLoad = null;
            if (slot.BmsPath is not null) { StartBmsSession(slot); return; }
            if (slot.Ojn is null) { _state = State.Menu; return; }

            _loadSlot = slot;
            string key = OjnKey(slot.Ojn, slot.OjnDiff);
            if (_ojnCache.TryGetValue(key, out OjnData? cached))
            {
                FinishOjnLoad(slot, cached);
                return;
            }
            // an in-flight parse of this exact chart (dwell preview, or a load abandoned via
            // Esc) is adopted instead of racing a second full OJM decrypt against it
            if (_previewLoadTask is not null && _previewLoadPath == key)
            {
                _loadTask = _previewLoadTask;
                _previewLoadTask = null;
                _previewLoadPath = "";
                return;
            }
            if (_abandonedLoadTask is not null && _abandonedLoadKey == key)
            {
                _loadTask = _abandonedLoadTask;
                _abandonedLoadTask = null;
                _abandonedLoadKey = "";
                return;
            }
            string ojmPath = Path.Combine(Path.GetDirectoryName(slot.Ojn.SourcePath)!, slot.Ojn.OjmFile);
            if (!File.Exists(ojmPath))
            {
                _menuError = $"missing keysound bank {slot.Ojn.OjmFile}";
                _state = State.Menu;
                return;
            }
            _loadTask = LoadOjnDataAsync(slot.Ojn, slot.OjnDiff);
            return;
        }

        if (_loadTask is null || _loadSlot is null)
        {
            if (_loadTask is null) _state = State.Menu;
            return;
        }
        if (!_loadTask.IsCompleted) return;

        Task<OjnData> task = _loadTask;
        DiffSlot doneSlot = _loadSlot;
        _loadTask = null;
        _loadSlot = null;
        if (task.IsFaulted)
        {
            GD.PushError($"OJN load failed: {task.Exception?.GetBaseException()}");
            _menuError = task.Exception?.GetBaseException().Message ?? "load failed";
            _state = State.Menu;
            return;
        }
        CacheOjn(OjnKey(doneSlot.Ojn!, doneSlot.OjnDiff), task.Result);
        FinishOjnLoad(doneSlot, task.Result);
    }

    private void FinishOjnLoad(DiffSlot slot, OjnData data)
    {
        OjnHeader header = slot.Ojn!;
        try
        {
            StopPreview();
            FreeKeysoundBank();
            _keysoundBank = KeysoundBank.FromSamples(data.Samples);
            AddChild(_keysoundBank);
            foreach (string w in _keysoundBank.Warnings.Take(10)) GD.PushWarning($"ojm: {w}");

            OjnPlayableChart playable = data.Playable;
            foreach (string w in playable.Warnings.Take(10)) GD.PushWarning($"ojn: {w}");

            if (slot.CustomLevel > 0)
            {
                double srcLevel = Math.Max(1, (int)header.Charts[slot.OjnDiff].Level);
                playable = ChartRemixer.Remix(playable, srcLevel, slot.CustomLevel);
                foreach (string w in playable.Warnings.Where(w => w.StartsWith("remix"))) GD.Print(w);
                Flash($"CUSTOM Lv{slot.CustomLevel:F0} — {playable.Chart.Notes.Count} notes");
            }

            var context = new OjnAudioContext
            { Bank = _keysoundBank, NoteSounds = playable.NoteSounds, Bgm = playable.Bgm };
            _keysoundPlayable = playable;
            _keysoundRank = (Rank)slot.OjnDiff;
            BeginSession(playable.Chart, context, _keysoundRank);
            _clock = new MonoClock();
            BeginRun(_clock, header.Title, slot.DiffName);
        }
        catch (Exception e)
        {
            GD.PushError($"OJN session failed: {e}");
            _menuError = e.Message;
            FreeKeysoundBank();
            _state = State.Menu;
        }
    }

    private void StartBmsSession(DiffSlot slot)
    {
        try
        {
            Core.Bms.BmsSong song = Core.Bms.BmsParser.Parse(slot.BmsPath!);
            foreach (string w in song.Warnings.Take(10)) GD.PushWarning($"bms: {w}");

            string folder = Path.GetDirectoryName(slot.BmsPath!)!;
            IEnumerable<string> files = song.NoteSounds.Values.Concat(song.Bgm.Select(b => b.File));
            FreeKeysoundBank();
            (KeysoundBank bank, Dictionary<string, int> ids) = KeysoundBank.LoadFromFolder(folder, files);
            _keysoundBank = bank;
            AddChild(bank);
            foreach (string w in bank.Warnings.Take(10)) GD.PushWarning($"bms audio: {w}");

            var noteSounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
            foreach ((ChartNote note, string file) in song.NoteSounds)
                if (ids.TryGetValue(file, out int id))
                    noteSounds[note] = new KeysoundRef(id, 1f, 0f);
            var bgm = song.Bgm
                .Where(b => ids.ContainsKey(b.File))
                .Select(b => new BgmEvent(b.TimeMs, ids[b.File], 1f, 0f))
                .ToList();

            _keysoundPlayable = new OjnPlayableChart
            { Chart = song.Chart, NoteSounds = noteSounds, Bgm = bgm, Warnings = song.Warnings };
            _keysoundRank = Rank.Normal;
            var context = new OjnAudioContext { Bank = bank, NoteSounds = noteSounds, Bgm = bgm };
            BeginSession(song.Chart, context, _keysoundRank);
            _clock = new MonoClock();
            BeginRun(_clock, song.Chart.Meta.Title, "BMS");
        }
        catch (Exception e)
        {
            GD.PushError($"BMS session failed: {e}");
            _menuError = e.Message;
            FreeKeysoundBank();
            _state = State.Menu;
        }
    }

    private void CaptureHistoryBaseline(string title, string difficulty)
    {
        _prevBest = null;
        _newBest = false;
        _runSaved = false;
        _endlessRestartAt = 0;
        try { _prevBest = PlayHistory.PreviousBest(HistoryPath, $"{title}|{difficulty}"); }
        catch (Exception e) { GD.PushWarning($"history read: {e.Message}"); }
    }

    private AudioStream? LoadTestAudio(string relPath)
    {
        string resPath = $"res://charts/{relPath}";
        if (!ResourceLoader.Exists(resPath))
        {
            _menuError = $"audio not found: {resPath}";
            return null;
        }
        return GD.Load<AudioStream>(resPath);
    }

    private void PlayingInput(InputEventKey key)
    {
        if (key.Pressed)
        {
            switch (key.Keycode)
            {
                case Key.Escape:
                    // Esc backs out ONE level, exactly as it does everywhere else in the game:
                    // playing → paused, a confirm/countdown overlay → paused, paused → menu.
                    // A reflexive Esc on "RESTART?" used to throw the whole run away.
                    switch (_pause)
                    {
                        case PauseState.None: PauseRun(); break;
                        case PauseState.Paused: AbortToMenu(); break;
                        default: _pause = PauseState.Paused; break;
                    }
                    return;

                case Key.Ctrl:
                    switch (_pause)
                    {
                        case PauseState.None:
                            PauseRun();
                            break;
                        case PauseState.Paused:
                            _pause = PauseState.Countdown;
                            _countdownLeft = 3.0;
                            break;
                        case PauseState.ConfirmRestart:
                        case PauseState.Countdown:
                            _pause = PauseState.Paused;
                            break;
                    }
                    return;

                case Key.R:
                    if (_pause == PauseState.ConfirmRestart) { _pause = PauseState.Paused; return; }
                    if (_pause == PauseState.None) PauseRun();
                    _pause = PauseState.ConfirmRestart;
                    return;

                case Key.Enter or Key.KpEnter when _pause == PauseState.ConfirmRestart:
                    RestartSession();
                    return;

                case Key.Enter or Key.KpEnter when _pause == PauseState.Paused:
                    FinishSession();   // end the song now, scored as it stands (hinted on the overlay)
                    return;

                // in 2-player the numpad belongs to player 2 (they already play 4/5/6 there),
                // so numpad +/− drives THEIR scroll speed and the main +/− drives player 1's
                case Key.KpSubtract when _duo is not null:
                    _settings.DuoPlayer2HiSpeed = Math.Max(0.5, _settings.DuoPlayer2HiSpeed - 0.25);
                    _settingsDirty = true;
                    Flash($"P2 SPEED ×{_settings.DuoPlayer2HiSpeed:F2}");
                    return;
                case Key.KpAdd when _duo is not null:
                    _settings.DuoPlayer2HiSpeed = Math.Min(8.0, _settings.DuoPlayer2HiSpeed + 0.25);
                    _settingsDirty = true;
                    Flash($"P2 SPEED ×{_settings.DuoPlayer2HiSpeed:F2}");
                    return;

                case Key.Minus or Key.KpSubtract:
                    _settings.HiSpeed = Math.Max(0.5, _settings.HiSpeed - 0.25);
                    _settingsDirty = true;   // flushed on leaving the run — no disk writes mid-song
                    Flash($"{(_duo is not null ? "P1 " : "")}SPEED ×{_settings.HiSpeed:F2}");
                    return;
                case Key.Equal or Key.KpAdd:
                    _settings.HiSpeed = Math.Min(8.0, _settings.HiSpeed + 0.25);
                    _settingsDirty = true;
                    Flash($"{(_duo is not null ? "P1 " : "")}SPEED ×{_settings.HiSpeed:F2}");
                    return;

                // [ / ] — live combo-style cycling mid-song (ComboStyle is read per frame,
                // so no skin rebuild is needed); works paused too (the overlay hints it and
                // style changes are harmless while the clock is stopped) — studio owns them
                case Key.Bracketleft or Key.Bracketright
                    when (_pause is PauseState.None or PauseState.Paused) && !_studioOpen:
                {
                    int count = ComboStyles.All.Count;
                    int dir = key.Keycode == Key.Bracketright ? 1 : -1;
                    ThemeProfile p = _settings.GameTheme;
                    p.ComboStyle = ((p.ComboStyle + dir) % count + count) % count;
                    _settingsDirty = true;
                    Flash(ComboStyles.Get(p.ComboStyle).Name);
                    return;
                }

                // F3 — player 2's difficulty (1 easiest … 5 = the same chart player 1 gets).
                // 1-5 can't be used here: 4/5/6 are player 2's lane keys.
                case Key.F3 when _duo is not null:
                    _settings.DuoPlayer2Level = _settings.DuoPlayer2Level % 5 + 1;
                    _settingsDirty = true;
                    Flash($"PLAYER 2 LEVEL {_settings.DuoPlayer2Level} — R restarts");
                    return;

                // F4 — player 1's layout: the real 7-key chart, or an even 3-key race
                case Key.F4 when _duo is not null:
                    _settings.DuoPlayer1SevenKey = !_settings.DuoPlayer1SevenKey;
                    _settingsDirty = true;
                    Flash($"PLAYER 1 {(_settings.DuoPlayer1SevenKey ? "7 KEYS" : "3 KEYS")} — R restarts");
                    return;

                case Key.Up:    NudgeVolume(+0.1); return;
                case Key.Down:  NudgeVolume(-0.1); return;
            }
        }

        if (_pause != PauseState.None) return;

        // NowMs, not CurrentMs: Godot delivers input BEFORE _process advances the clock, so
        // judging against the cached frame value times every hit up to a frame early
        double judged = _clock.NowMs - _settings.AudioOffsetMs;

        if (_duo is not null)
        {
            if (_duo.Autoplay) return;   // a resting hand must not be able to spoil the demo
            int left = Array.IndexOf(LayoutFor(_settings.Keys), key.Keycode);
            int right = left >= 0 ? -1 : Array.IndexOf(DuoRightKeysFor(_settings.DuoPlayer2Keys), key.Keycode);
            // player 2 is numpad-only, at every width — that is what guarantees no collision
            // with player 1's layout however wide either of them plays
            if (left < 0 && right < 0) return;
            int player = left >= 0 ? 0 : 1;
            int lane = left >= 0 ? left : right;
            if (key.Pressed) _duo.Press(player, lane, judged);
            else _duo.Release(player, lane, judged);
            return;
        }

        int col = Array.IndexOf(ActiveLayout, key.Keycode);
        if (col < 0 || _session is null || _session.Autoplay) return;

        if (key.Pressed) _session.Press(col, judged);
        else _session.Release(col, judged);
    }

    private void RestartSession()
    {
        FlushSettings();
        _pause = PauseState.None;
        _runSaved = false;
        _endlessRestartAt = 0;
        _player.Stop();
        if (_currentSlot?.LibraryPath is not null)
        {
            StartLibrarySession(_currentSlot);
        }
        else if (_currentSlot?.TestChart is not null)
        {
            StartTestSession(_currentSlot.TestChart);
        }
        else if (_keysoundPlayable is not null && _keysoundBank is not null)
        {
            _keysoundBank.StopAll();
            var context = new OjnAudioContext
            {
                Bank = _keysoundBank,
                NoteSounds = _keysoundPlayable.NoteSounds,
                Bgm = _keysoundPlayable.Bgm,
            };
            BeginSession(_keysoundPlayable.Chart, context, _keysoundRank);
            _clock = new MonoClock();
            BeginRun(_clock, null, null);   // restart keeps the baseline it is already comparing to
        }
    }

    private void AbortToMenu()
    {
        FlushSettings();
        _clock.Stop();
        _player.Stop();
        FreeKeysoundBank();
        _keysoundPlayable = null;
        _session = null;
        _duo = null;
        _pause = PauseState.None;
        _state = State.Menu;
    }

    private void FreeKeysoundBank()
    {
        if (_keysoundBank is null) return;
        _keysoundBank.StopAll();
        RemoveChild(_keysoundBank);
        _keysoundBank.QueueFree();
        _keysoundBank = null;
    }

    private void FinishSession()
    {
        FlushSettings();
        _clock.Stop();
        _player.Stop();
        _keysoundBank?.StopAll();
        SaveRunArtifacts();
        SaveDuoRun();      // duo has no _session, so SaveRunArtifacts cannot record the race
        LoadBests();       // menu stats refresh
        _kidStarTotal = -1;
        _state = State.Results;
    }

    private void SaveRunArtifacts()
    {
        if (_session is null || _session.Autoplay || _runSaved) { if (!_runSaved) _replayPath = ""; return; }
        _runSaved = true;
        try
        {
            string dir = ProjectSettings.GlobalizePath("user://replays");
            Directory.CreateDirectory(dir);
            string title = _session.Chart.Meta.Title;
            string difficulty = _currentSlot?.DiffName ?? _session.Chart.Meta.Difficulty.Name;
            string fileName = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Sanitize(title)}-{difficulty}.json";
            _replayPath = Path.Combine(dir, fileName);

            RunSummary summary = RunSummary.Build(title, difficulty,
                DateTime.Now.ToString("o"), _settings.JudgeMode, _settings.GaugeMode,
                _session.Score, _session.Recorder, fileName);

            var replay = new ReplayFileModel { Summary = summary, Records = _session.Recorder.Records };
            File.WriteAllText(_replayPath, replay.ToJson());
            PlayHistory.Append(HistoryPath, summary);

            _newBest = _prevBest is null
                || summary.Accuracy > _prevBest.Accuracy
                || (summary.Accuracy == _prevBest.Accuracy && summary.Score > _prevBest.Score);
        }
        catch (Exception e)
        {
            GD.PushWarning($"run save failed: {e.Message}");
            _replayPath = "";
        }
    }

    private static string Sanitize(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Replace(' ', '_');
    }

    // ---------------------------------------------------------------- wizard

    private State _wizardReturn = State.Menu;   // where Esc/save exits to (Settings or menu)

    private void StartWizard()
    {
        StopPreview();
        AudioStream? stream = LoadTestAudio("audio/metronome.wav");
        if (stream is null) return;
        _player.Stream = stream;
        var clock = new AudioClock(_player);
        _clock = clock;
        _taps.Clear();
        _state = State.Wizard;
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
                SaveSettings();
                _clock.Stop();
                _player.Stop();
                _state = _wizardReturn;
                // say what was applied — it used to save in silence, so there was no way to
                // tell whether the wizard had done anything at all
                Flash($"OFFSET {offset:+0.0;-0.0;0.0} ms APPLIED (±{jitter:F0} ms) — ALL PLAYERS");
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
        DrawString(data, new Vector2(margin, 88), "tap any note key (S D F SPACE J K L) exactly on every click",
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
            StatBlock(margin + 176, statsY, "MEDIAN", $"{Median(_taps):+0.0;-0.0} ms");
            StatBlock(margin + 352, statsY, "TAP σ", $"{StdDev(_taps):F1} ms");
        }
        StatBlock(margin + 528, statsY, "CLOCK σ", $"{_clock.DriftStdDevMs:F2} ms");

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

    // ---------------------------------------------------------------- results

    private void ResultsInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                FreeKeysoundBank();
                _keysoundPlayable = null;
                _session = null;
                _duo = null;     // two whole engines + charts + a freed audio context otherwise
                _state = State.Menu;
                break;
            // Enter = the same "go again" the kid results screen puts on its footer
            case Key.R or Key.Enter or Key.KpEnter when _currentSlot is not null:
                Activate(_currentSlot);
                break;
        }
    }

    /// <summary>2-player results: who won, by how much, and each side's numbers. Built to be
    /// read across a sofa — the winner's name is the biggest thing on screen.</summary>
    private void DrawDuoResults()
    {
        Font data = _font;
        var sides = _duo!.Standings;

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
        bool draw = Math.Abs(la - ra) < 0.005;
        int winIdx = la >= ra ? 0 : 1;
        Color winCol = Accent(sides[winIdx].pink);

        UiTokens.MicroLabel(this, new Vector2(64, 48), "2-player result");
        DrawString(UiTokens.Display, new Vector2(0, _h * 0.24f),
            draw ? "IT'S A DRAW!" : $"{sides[winIdx].name} WINS",
            HorizontalAlignment.Center, (int)_w, 64, draw ? UiTokens.Text : winCol);
        if (!draw)
            DrawString(data, new Vector2(0, _h * 0.24f + 34),
                $"by {Math.Abs(la - ra) * 100:F1}% accuracy",
                HorizontalAlignment.Center, (int)_w, UiTokens.Body, UiTokens.Muted);
        // the song, and the handicap each side actually played — why the raw scores differ
        DrawString(data, new Vector2(0, _h * 0.24f + 56),
            $"{_currentSlot?.SongTitle ?? "2-player"}  ·  {(_settings.DuoPlayer1SevenKey ? 7 : 3)}K "
            + $"{_duo.NotesOf(0).Count} notes  vs  3K {_duo.NotesOf(1).Count} notes",
            HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);

        // side-by-side score cards
        const float cardW = 300, gap = 64;
        float x0 = MathF.Round((_w - (cardW * 2 + gap)) / 2f);
        float y0 = _h * 0.40f;
        for (int i = 0; i < 2; i++)
        {
            ScoreState sc = sides[i].score;
            float cx = x0 + i * (cardW + gap);
            Color accent = Accent(sides[i].pink);
            DrawRect(new Rect2(cx, y0, cardW, 210), UiTokens.Raise);
            DrawRect(new Rect2(cx, y0, cardW, 3), accent);
            DrawString(UiTokens.Display, new Vector2(cx, y0 + 38), sides[i].name,
                HorizontalAlignment.Center, (int)cardW, 28, accent);
            DrawString(data, new Vector2(cx, y0 + 84), $"{sc.Score}",
                HorizontalAlignment.Center, (int)cardW, 36, UiTokens.Text);

            // Mia's side gets her reward language and stars, win or lose — the kid results
            // screen only fired in her SOLO profile, so a 2-player match praised nobody
            if (sides[i].pink)
            {
                double kidAcc = sides[i].accuracy;
                string cheer = kidAcc >= 0.95 ? "AMAZING!" : kidAcc >= 0.80 ? "BRILLIANT!"
                    : kidAcc >= 0.60 ? "GREAT TRY!" : "WELL PLAYED!";
                DrawString(UiTokens.Display, new Vector2(cx, y0 + 118), cheer,
                    HorizontalAlignment.Center, (int)cardW, 22, UiTokens.Pink);
                int kidStars = StarsFor(kidAcc);
                const float starSize = 34f;
                float sx0 = cx + cardW / 2 - kidStars * starSize / 2f;
                for (int s = 0; s < kidStars; s++)
                    if (MiaStar() is { } starTex)
                        DrawTextureRect(starTex,
                            new Rect2(sx0 + s * starSize, y0 + 130, starSize - 4, starSize - 4), false,
                            UiTokens.Pink);
                DrawString(data, new Vector2(cx, y0 + 190), $"you hit {sc.MaxCombo} in a row!",
                    HorizontalAlignment.Center, (int)cardW, UiTokens.Micro, UiTokens.MutedKid);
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
                    UiTokens.Micro, UiTokens.Muted);
                DrawString(data, new Vector2(cx, ry), value, HorizontalAlignment.Right,
                    (int)cardW - 20, UiTokens.Data, UiTokens.Text);
                UiKit.Hairline(this, cx + 20, ry + 8, cardW - 40, 0.6f);
                ry += 28;
            }
        }

        // the running record — without it a race is forgotten the moment this screen closes
        List<DuoRunSummary> races = LoadDuoRaces();
        if (races.Count > 0)
        {
            float hy = y0 + 234;
            int p1w = races.Count(r => r.Winner == r.P1Name);
            int p2w = races.Count(r => r.Winner == r.P2Name);
            string last5 = string.Join(" ", races.TakeLast(5)
                .Select(r => r.Winner.Length == 0 ? "–" : r.Winner[..1]));
            DrawString(data, new Vector2(0, hy),
                $"{sides[0].name} {p1w} — {p2w} {sides[1].name}  ·  last 5: {last5}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Data, UiTokens.Muted);

            string song = _currentSlot?.SongTitle ?? "";
            DuoRunSummary? best = races.Where(r => r.Title == song)
                .OrderByDescending(r => r.P2Accuracy).FirstOrDefault();
            if (best is not null)
                DrawString(data, new Vector2(0, hy + 20),
                    $"{best.P2Name} best on this song: {best.P2Accuracy * 100:F1}% (level {best.P2Level})",
                    HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);
        }

        UiKit.KeyRow(this, data, new Vector2(64, _h - 40), new[]
        {
            ("R", "rematch"), ("Esc", "song list"),
        });
    }

    private float[]? _resultsCurve;
    /// <summary>Identity of the session the cached curve was built for — never dereferenced.</summary>
    private GameSession? _resultsCurveFor;

    /// <summary>§4.4 entry sequencing: alpha of section `step`, ~80 ms offsets, Base-length fades.</summary>
    private float Seq(int step) =>
        Math.Clamp((Time.GetTicksMsec() - _resultsShownAt - step * 80f) / UiTokens.Base, 0f, 1f);

    private static readonly string[] ColKeys = { "S", "D", "F", "SPC", "J", "K", "L" };

    private static int TierIndex(string tier) => tier switch
    {
        "Cool" => 0, "Good" => 1, "Bad" => 2, _ => 3,
    };

    /// <summary>Results (§4.4): accuracy hero + density waveform with error deltas on the left,
    /// judgement counts / score block / per-column accuracy on the right. Score is small on purpose.</summary>
    private void DrawResults()
    {
        if (_duo is not null) { DrawDuoResults(); return; }
        if (_session is null) return;
        if (Settings.IsMia) { DrawKidResults(); return; }
        Font data = _font;
        Font disp = UiTokens.Display;
        ScoreState s = _session.Score;
        HitRecorder r = _session.Recorder;
        if (!ReferenceEquals(_resultsCurveFor, _session))
        {
            _resultsCurve = ChartAnalysis.DensityCurve(_session.Chart);
            _resultsCurveFor = _session;
        }
        float a0 = Seq(0), a1 = Seq(1), a2 = Seq(2), a3 = Seq(3);

        const float margin = 64;
        float heroW = MathF.Round((_w - margin * 2 - 48) * 0.58f);
        float rightX = margin + heroW + 48;
        float rightW = _w - margin - rightX;

        string diffName = _currentSlot?.DiffName ?? _session.Chart.Meta.Difficulty.Name;
        UiTokens.MicroLabel(this, new Vector2(margin, 40), "results");
        DrawString(disp, new Vector2(margin, 72), $"{_session.Chart.Meta.Title}  {diffName}",
            HorizontalAlignment.Left, (int)(_w - margin * 2), UiTokens.Section, Fade(UiTokens.Text, a0));
        float noteY = 94;
        if (s.Failed)
        {
            DrawString(data, new Vector2(margin, noteY),
                s.RunEnded ? "failed — classic gauge" : "gauge hit zero — survival run completed",
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Muted, a0));
            noteY += 18;
        }
        if (_session.Autoplay)
            DrawString(data, new Vector2(margin, noteY), "autoplay — not recorded in your stats",
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Muted, a0));
        if (_newBest && !_session.Autoplay)
            DrawString(data, new Vector2(rightX, 40), "NEW BEST", HorizontalAlignment.Right, (int)rightW,
                UiTokens.Data, Fade(UiTokens.ProfileSignal, a0));   // live: it just happened

        // ---- hero: ACCURACY micro-label + huge value, grade as flat type beside it ----
        double acc = s.TotalJudged > 0
            ? (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged : 0;
        const float heroY = 152;
        DrawString(data, new Vector2(margin, heroY), "ACCURACY", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a0));
        string accStr = $"{acc:P2}";
        DrawString(disp, new Vector2(margin, heroY + 60), accStr, HorizontalAlignment.Left, -1,
            UiTokens.Hero, Fade(UiTokens.Text, a0));
        float accW = disp.GetStringSize(accStr, HorizontalAlignment.Left, -1, UiTokens.Hero).X;
        DrawString(disp, new Vector2(margin + accW + 24, heroY + 60), GradeScale.ForAccuracy(acc),
            HorizontalAlignment.Left, -1, UiTokens.Section, Fade(UiTokens.Text, a0));

        // ---- density waveform with error deltas overlaid (§3: the hero of this screen) ----
        float wy = heroY + 96;
        const float wh = 112;
        if (_resultsCurve is { Length: > 0 })
        {
            DrawString(data, new Vector2(margin, wy), "DENSITY · HIT ERROR ±120 MS", HorizontalAlignment.Left,
                -1, UiTokens.Micro, Fade(UiTokens.Muted, a1));
            var wrect = new Rect2(margin, wy + 8, heroW, wh);
            UiKit.Waveform(this, wrect, _resultsCurve, 0f, unplayed: Fade(UiTokens.Muted with { A = 0.35f }, a1));
            UiKit.Hairline(this, margin, wy + 8 + wh / 2, heroW, 0.8f * a1);
            double length = Math.Max(1, _session.LastNoteTimeMs);
            int stride = Math.Max(1, r.Records.Count / 4000);
            for (int i = 0; i < r.Records.Count; i += stride)
            {
                HitRecord rec = r.Records[i];
                float mx = margin + (float)Math.Clamp(rec.NoteT / length, 0, 1) * (heroW - 2);
                int tier = TierIndex(rec.Tier);
                Color mark = Fade(UiTokens.Judge[tier], a1);
                if (tier == 3 || rec.DeltaMs is null)
                {
                    DrawRect(new Rect2(mx, wrect.Position.Y, 2, 2), mark);   // miss: pinned to the top edge
                }
                else
                {
                    float dy = (float)(Math.Clamp(rec.DeltaMs.Value, -120, 120) / 120.0) * (wh / 2 - 2);
                    DrawRect(new Rect2(mx, wrect.Position.Y + wh / 2 + dy - 1, 2, 2), mark);
                }
            }
        }

        // ---- EARLY/LATE distribution + mean/σ ----
        float ey = wy + 8 + wh + 40;
        int early = 0, late = 0;
        foreach (double d in r.Deltas) { if (d < 0) early++; else if (d > 0) late++; }
        int maxSide = Math.Max(1, Math.Max(early, late));
        float distX = margin + 64;
        float distW = heroW - 64 - 72;
        DrawString(data, new Vector2(margin, ey), "EARLY", HorizontalAlignment.Left, -1, UiTokens.Micro, Fade(UiTokens.Muted, a2));
        DrawRect(new Rect2(distX, ey - 8, distW * early / maxSide, 8), Fade(UiTokens.Muted with { A = 0.55f }, a2));
        DrawString(data, new Vector2(margin, ey), $"{early}", HorizontalAlignment.Right, (int)heroW, UiTokens.Data, Fade(UiTokens.Text, a2));
        ey += 24;
        DrawString(data, new Vector2(margin, ey), "LATE", HorizontalAlignment.Left, -1, UiTokens.Micro, Fade(UiTokens.Muted, a2));
        DrawRect(new Rect2(distX, ey - 8, distW * late / maxSide, 8), Fade(UiTokens.Muted with { A = 0.55f }, a2));
        DrawString(data, new Vector2(margin, ey), $"{late}", HorizontalAlignment.Right, (int)heroW, UiTokens.Data, Fade(UiTokens.Text, a2));
        ey += 32;
        DrawString(data, new Vector2(margin, ey), $"mean {r.MeanMs:+0.0;-0.0} ms   σ {r.StdDevMs:F1} ms",
            HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Text, a2));

        ey += 40;
        if (!_session.Autoplay)
        {
            string prev = _prevBest is not null
                ? $"prev best {_prevBest.Score} · {_prevBest.Accuracy:P1} · {_prevBest.Miss} miss · {_prevBest.PlayedAt[..10]}"
                : "first recorded play of this chart";
            DrawString(data, new Vector2(margin, ey), prev, HorizontalAlignment.Left, -1, UiTokens.Data,
                Fade(UiTokens.Muted, a2));
            ey += 20;
        }
        if (_replayPath.Length > 0)
        {
            DrawString(data, new Vector2(margin, ey), $"replay {_replayPath}", HorizontalAlignment.Left,
                (int)heroW, UiTokens.Micro, Fade(UiTokens.Muted, a2));
            ey += 20;
        }

        // ---- the conditions the run was played under: without them there is no way to know
        // whether this score is comparable to the last one ----
        ey += 24;
        DrawString(data, new Vector2(margin, ey), "SESSION", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a2));
        DrawString(data, new Vector2(margin, ey + 22),
            $"judge {_settings.JudgeMode} · gauge {_settings.GaugeMode} · speed {_settings.HiSpeed:F2}× · "
            + $"offset {_settings.AudioOffsetMs:+0.0;-0.0} ms · {DateTime.Now:yyyy-MM-dd}",
            HorizontalAlignment.Left, (int)heroW, UiTokens.Data, Fade(UiTokens.Text, a2));

        // ---- right column: judgement counts (hairline rows, tier-colour labels) ----
        float ry = 152;
        DrawString(data, new Vector2(rightX, ry), "JUDGEMENT", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a2));
        foreach (JudgementTier tier in Enum.GetValues<JudgementTier>())
        {
            ry += 28;
            DrawString(data, new Vector2(rightX, ry), tier.ToString().ToUpperInvariant(),
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Judge[(int)tier], a2));
            DrawString(data, new Vector2(rightX, ry), $"{s.CountOf(tier)}", HorizontalAlignment.Right,
                (int)rightW, UiTokens.Body, Fade(UiTokens.Text, a2));
            UiKit.Hairline(this, rightX, ry + 8, rightW, 0.8f * a2);
        }
        ry += 44;
        (string label, string value)[] scoreRows =
        {
            ("SCORE", $"{s.Score}"), ("MAX COMBO", $"{s.MaxCombo}"), ("JAM", $"×{s.JamCount}"),
        };
        foreach ((string label, string value) in scoreRows)
        {
            DrawString(data, new Vector2(rightX, ry), label, HorizontalAlignment.Left, -1, UiTokens.Micro,
                Fade(UiTokens.Muted, a2));
            DrawString(data, new Vector2(rightX, ry), value, HorizontalAlignment.Right, (int)rightW,
                UiTokens.Section, Fade(UiTokens.Text, a2));
            ry += 32;
        }

        // ---- per-column accuracy: 7 tiny label+bar+value rows ----
        ry += 16;
        DrawString(data, new Vector2(rightX, ry), "PER COLUMN", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a3));
        var colTotal = new int[7];
        var colOk = new int[7];
        foreach (HitRecord rec in r.Records)
        {
            if (rec.Col is < 0 or > 6) continue;
            colTotal[rec.Col]++;
            if (TierIndex(rec.Tier) <= 1) colOk[rec.Col]++;
        }
        for (int col = 0; col < 7; col++)
        {
            ry += 20;
            double colAcc = colTotal[col] > 0 ? (double)colOk[col] / colTotal[col] : 0;
            DrawString(data, new Vector2(rightX, ry), ColKeys[col], HorizontalAlignment.Left, -1,
                UiTokens.Micro, Fade(UiTokens.Muted, a3));
            float barW = rightW - 40 - 56;
            DrawRect(new Rect2(rightX + 40, ry - 7, barW * (float)colAcc, 6),
                Fade(UiTokens.Muted with { A = 0.55f }, a3));
            DrawString(data, new Vector2(rightX, ry), colTotal[col] > 0 ? $"{colAcc:P0}" : "—",
                HorizontalAlignment.Right, (int)rightW, UiTokens.Data, Fade(UiTokens.Text, a3));
        }

        UiKit.KeyRow(this, data, new Vector2(margin, _h - 24), new[] { ("R", "retry"), ("Esc", "menu") });
    }

    // ---- kid results: same ScoreState, read as a reward instead of an error report ----

    private Texture2D? _kidStar;
    private int _kidStarTotal = -1;   // cached: the draw runs at 240 fps, the source is a file

    /// <summary>Stars earned by one run: 1 at 60%, 2 at 80%, 3 at 95% accuracy.</summary>
    /// <summary>The key count a profile plays at, read without switching to it — so the picker
    /// can show each player how wide their layout currently is.</summary>
    private int KeysForProfile(string id)
    {
        if (id == Settings.ActiveProfile) return _settings.Keys;
        try
        {
            string path = ProjectSettings.GlobalizePath(
                id == "tom" ? "user://o2tom_settings.json" : $"user://o2tom_settings_{id}.json");
            if (File.Exists(path))
            {
                Settings s = System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))
                    ?? new Settings();
                if (s.KeyCount > 0) return Math.Clamp(s.KeyCount, 3, 7);
            }
        }
        catch { /* a profile we cannot read just shows its default */ }
        return id == "mia" ? 3 : 7;
    }

    /// <summary>Write a key count into a profile without switching to it.</summary>
    private void SetKeysForProfile(string id, int keys)
    {
        if (id == Settings.ActiveProfile) { _settings.KeyCount = keys; SaveSettings(); return; }
        try
        {
            string path = ProjectSettings.GlobalizePath(
                id == "tom" ? "user://o2tom_settings.json" : $"user://o2tom_settings_{id}.json");
            Settings s = File.Exists(path)
                ? System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings()
                : new Settings();
            s.KeyCount = keys;
            // write through that profile's own save path so shared state stays consistent
            string was = Settings.ActiveProfile;
            Settings.ActiveProfile = id;
            s.Save();
            Settings.ActiveProfile = was;
        }
        catch (Exception e) { GD.PushWarning($"key count write failed for {id}: {e.Message}"); }
    }

    /// <summary>Mia's star texture, loaded once — shared by her solo results and her duo card.</summary>
    private Texture2D? MiaStar()
    {
        if (_kidStar is null)
        {
            string p = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", "star.png");
            if (File.Exists(p) && Image.LoadFromFile(p) is { } img) _kidStar = ImageTexture.CreateFromImage(img);
        }
        return _kidStar;
    }

    private static int StarsFor(double accuracy) =>
        accuracy >= 0.95 ? 3 : accuracy >= 0.80 ? 2 : accuracy >= 0.60 ? 1 : 0;

    /// <summary>
    /// Mia's results screen. Tom's DrawResults is a diagnostic report — accuracy to two decimals,
    /// hit error in ms, EARLY/LATE, per-column tables — and its only positive marker is a 13px
    /// "NEW BEST". This one is a reward: a big well done, stars that accumulate, and an obvious
    /// way to go again. Nothing about judgement, scoring or recording differs.
    /// </summary>
    private void DrawKidResults()
    {
        if (_session is null) return;
        Font data = _font;
        ScoreState s = _session.Score;
        double acc = s.TotalJudged > 0
            ? (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged : 0;
        float a0 = Seq(0), a1 = Seq(1), a2 = Seq(2);

        string headline = acc >= 0.95 ? "AMAZING!" : acc >= 0.80 ? "BRILLIANT!"
            : acc >= 0.60 ? "GREAT GOING!" : "GOOD TRY!";
        DrawString(UiTokens.Display, new Vector2(0, _h * 0.26f), headline, HorizontalAlignment.Center,
            (int)_w, UiTokens.Hero + 8, Fade(UiTokens.Pink, a0));
        DrawString(data, new Vector2(0, _h * 0.26f + 30), _session.Chart.Meta.Title,
            HorizontalAlignment.Center, (int)_w, UiTokens.Body, Fade(UiTokens.MutedFor, a0));

        // stars earned, scaling in one after the other
        if (_kidStar is null)
        {
            string p = Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "mia", "star.png");
            if (File.Exists(p) && Image.LoadFromFile(p) is { } img) _kidStar = ImageTexture.CreateFromImage(img);
        }
        int stars = StarsFor(acc);
        const float starSize = 88;
        float sy = _h * 0.42f;
        for (int i = 0; i < stars; i++)
        {
            float grow = Math.Clamp((Time.GetTicksMsec() - _resultsShownAt - 200f - i * 160f) / UiTokens.Base, 0f, 1f);
            if (grow <= 0f) continue;
            float size = starSize * grow;
            float sx = _w / 2 - (stars * starSize) / 2f + i * starSize + (starSize - size) / 2f;
            if (_kidStar is not null)
                DrawTextureRect(_kidStar, new Rect2(sx, sy + (starSize - size) / 2f, size, size), false,
                    UiTokens.Pink with { A = grow });
            else
                DrawString(UiTokens.Display, new Vector2(sx, sy + size), "★", HorizontalAlignment.Left, -1,
                    (int)size, UiTokens.Pink with { A = grow });
        }

        float ty = sy + starSize + 44;
        DrawString(data, new Vector2(0, ty), $"you hit {s.MaxCombo} in a row!", HorizontalAlignment.Center,
            (int)_w, UiTokens.Section, Fade(UiTokens.Text, a1));

        if (_kidStarTotal < 0)
        {
            try { _kidStarTotal = PlayHistory.LoadAll(HistoryPath).Sum(run => StarsFor(run.Accuracy)); }
            catch (Exception e) { GD.PushWarning($"star total: {e.Message}"); _kidStarTotal = 0; }
        }
        DrawString(data, new Vector2(0, ty + 36), $"{_kidStarTotal} stars collected",
            HorizontalAlignment.Center, (int)_w, UiTokens.Body, Fade(UiTokens.MutedFor, a2));

        var legend = new[] { ("Enter", "play again"), ("Esc", "pick a song") };
        UiKit.KeyRow(this, data, new Vector2((_w - UiKit.KeyRowWidth(data, legend)) / 2, _h - 40), legend);
    }

    // ---------------------------------------------------------------- options

    private int _optionsRow;
    private static readonly string[] OptionRows =
        { "Keys", "Judge mode", "Gauge mode", "Hi-speed", "Lane width", "Master volume", "Audio offset", "Endless mode", "Autoplay", "Genre filter", "Offset wizard" };

    /// <summary>Rows 5 (manual offset trim) and 9 (offset wizard) write the MACHINE calibration
    /// that every profile shares. Only Tom's profile may change it — Settings.Save already
    /// refuses the shared write, and these rows say so rather than pretending to work.</summary>
    private static bool CalibrationRow(int row) => row is 6 or 10;

    private string OptionValue(int row)
    {
        if (CalibrationRow(row) && Settings.ActiveProfile != "tom") return "set by Tom";
        return row switch
        {
            0 => $"{_settings.Keys} keys",
            1 => _settings.JudgeMode == "beat" ? "beat (original)" : "milliseconds",
            2 => _settings.GaugeMode,
            3 => $"{_settings.HiSpeed:F2}×",
            4 => $"{_settings.LaneWidth:F0} px (field {_settings.LaneWidth * _settings.Keys:F0} px)",
            5 => $"{_settings.MasterVolume:P0}",
            6 => $"{_settings.AudioOffsetMs:+0.0;-0.0} ms",
            7 => _endless ? "on (loop + 2 s gap)" : "off",
            8 => _autoplay ? "on (not recorded)" : "off",
            9 => _genreFilter.Length > 0 ? _genreFilter : "all genres",
            _ => _settings.LastTapJitterMs >= 0 ? $"measured (tap σ {_settings.LastTapJitterMs:F1} ms) — Enter to re-run" : "not run — press Enter",
        };
    }

    private void OptionsInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Escape or Key.F1: SaveSettings(); _state = State.Menu; return;
            case Key.Up: _optionsRow = (_optionsRow + OptionRows.Length - 1) % OptionRows.Length; return;
            case Key.Down: _optionsRow = (_optionsRow + 1) % OptionRows.Length; return;
            case Key.Left: OptionAdjust(-1); return;
            case Key.Right: OptionAdjust(+1); return;
            case Key.Enter or Key.KpEnter when _optionsRow == OptionRows.Length - 1:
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
        switch (_optionsRow)
        {
            case 0:
                // 3-7 keys: any song folds to any width, so this is safe to change any time
                _settings.KeyCount = Math.Clamp(_settings.Keys + direction, 3, 7);
                break;
            case 1: _settings.JudgeMode = _settings.JudgeMode == "beat" ? "ms" : "beat"; break;
            case 2:
                string[] gauges = { "survival", "classic", "practice" };
                int gi = Array.IndexOf(gauges, _settings.GaugeMode);
                _settings.GaugeMode = gauges[((gi + direction) % 3 + 3) % 3];
                break;
            case 3: _settings.HiSpeed = Math.Clamp(_settings.HiSpeed + 0.25 * direction, 0.5, 8.0); break;
            case 4: _settings.LaneWidth = Math.Clamp(_settings.LaneWidth + 2 * direction, 48, 80); break;
            case 5:
                _settings.MasterVolume = Math.Clamp(_settings.MasterVolume + 0.1 * direction, 0, 1);
                ApplyVolume();
                break;
            case 6: _settings.AudioOffsetMs = Math.Clamp(_settings.AudioOffsetMs + 1 * direction, -200, 200); break;
            case 7: _endless = !_endless; break;
            case 8: _autoplay = !_autoplay; break;
            case 9: CycleGenre(direction); break;
        }
        SaveSettings();
    }

    /// <summary>Settings: flat rows on void — name left, Plex value right, hairline separators.</summary>
    private void DrawOptions()
    {
        Font data = _font;
        float w = MathF.Min(560, _w - 96);
        float x = MathF.Round((_w - w) / 2);
        float y = MathF.Max(48, MathF.Round((_h - (OptionRows.Length * 40 + 128)) / 2));

        UiTokens.MicroLabel(this, new Vector2(x, y), "settings");
        DrawString(data, new Vector2(x, y + 24), "wizard offsets stay measured — the manual trim fine-tunes",
            HorizontalAlignment.Left, (int)w, UiTokens.Data, UiTokens.Muted);

        float ry = y + 48;
        for (int i = 0; i < OptionRows.Length; i++)
        {
            bool sel = i == _optionsRow;
            if (sel)
            {
                DrawRect(new Rect2(x - 16, ry, w + 32, 40), UiTokens.Raise);
                DrawRect(new Rect2(x - 16, ry, 2, 40), UiTokens.ProfileSignal);
            }
            float baseY = ry + 25;
            DrawString(data, new Vector2(x, baseY), OptionRows[i], HorizontalAlignment.Left, -1, UiTokens.Body,
                sel ? UiTokens.Text : UiTokens.Text with { A = 0.72f });
            DrawString(data, new Vector2(x, baseY), OptionValue(i), HorizontalAlignment.Right, (int)w,
                UiTokens.Body, sel ? UiTokens.ProfileSignal : UiTokens.Muted);
            ry += 40;
            if (!sel) UiKit.Hairline(this, x, ry, w, 0.5f);
        }
        // every key the handler actually accepts here, including the ones that were missing
        var hints = new List<(string, string)> { ("↑↓", "setting"), ("←→", "change") };
        if (_optionsRow == OptionRows.Length - 1 && Settings.ActiveProfile == "tom")
            hints.Add(("Enter", "run wizard"));
        hints.Add(("Esc", "back"));
        hints.Add(("F1", "close"));
        UiKit.KeyRow(this, data, new Vector2(x, ry + 24), hints.ToArray());
    }

    // ---------------------------------------------------------------- stats

    private StatsAggregate? _stats;

    private void OpenStats()
    {
        try
        {
            List<RunSummary> runs = PlayHistory.LoadAll(HistoryPath);
            var replays = new List<IReadOnlyList<HitRecord>>();
            string dir = ProjectSettings.GlobalizePath("user://replays");
            foreach (RunSummary run in runs)
            {
                string path = Path.Combine(dir, run.ReplayFile);
                if (!File.Exists(path)) continue;
                try { replays.Add(ReplayFileModel.FromJson(File.ReadAllText(path)).Records); }
                catch (Exception) { /* skip corrupt replay */ }
            }
            _stats = StatsAggregate.Build(runs, replays);
            _state = State.Stats;
        }
        catch (Exception e)
        {
            GD.PushWarning($"stats failed: {e.Message}");
            _menuError = $"stats: {e.Message}";
        }
    }

    /// <summary>Play stats: token-flat data screen — insights, per-chart table, column bars, trend.</summary>
    private void DrawStats()
    {
        Font data = _font;
        Font disp = UiTokens.Display;
        const float margin = 64;
        UiTokens.MicroLabel(this, new Vector2(margin, 48), "play stats");
        if (_stats is null || _stats.RunCount == 0)
        {
            DrawString(data, new Vector2(margin, 88), "no recorded runs yet — play some songs (autoplay doesn't count)",
                HorizontalAlignment.Left, -1, UiTokens.Body, UiTokens.Muted);
            UiKit.KeyRow(this, data, new Vector2(margin, _h - 24), new[] { ("Esc", "back") });
            return;
        }
        StatsAggregate s = _stats;
        DrawString(disp, new Vector2(margin, 84), $"{s.RunCount} runs", HorizontalAlignment.Left, -1,
            UiTokens.Section, UiTokens.Text);
        DrawString(data, new Vector2(margin, 108),
            $"{s.RecordCount} judgements · bias {s.OverallMeanMs:+0.0;-0.0} ms · σ {s.OverallStdMs:F1} ms",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);
        var playSpan = TimeSpan.FromMilliseconds(s.TotalPlayMs);
        string grades = string.Join("  ", new[] { "S+", "S", "A", "B", "C", "D" }
            .Where(g => s.GradeCounts.ContainsKey(g)).Select(g => $"{g}×{s.GradeCounts[g]}"));
        DrawString(data, new Vector2(margin, 128),
            $"{playSpan.Hours + playSpan.Days * 24}h{playSpan.Minutes:D2}m played · {s.TotalJams} jams · best combo {s.BestComboEver} · {grades}",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);

        // ---- left: insights + per-chart table ----
        float y = 176;
        UiTokens.MicroLabel(this, new Vector2(margin, y), "insights");
        foreach (Insight insight in s.Insights.Take(7))
        {
            y += 24;
            DrawString(data, new Vector2(margin, y), (insight.Positive ? "+ " : "− ") + insight.Text,
                HorizontalAlignment.Left, 560, UiTokens.Data,
                insight.Positive ? UiTokens.Text : UiTokens.Text with { A = 0.72f });
        }
        y += 48;
        UiTokens.MicroLabel(this, new Vector2(margin, y), "charts");
        y += 24;
        DrawString(data, new Vector2(margin, y), $"{"chart",-34} {"runs",4}  {"best",7}  {"latest",7}  {"best score",10}",
            HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Muted);
        UiKit.Hairline(this, margin, y + 8, 560);
        foreach (ChartAggregate chart in s.Charts.Take(8))
        {
            y += 24;
            string name = chart.ChartKey.Length > 33 ? chart.ChartKey[..33] : chart.ChartKey;
            DrawString(data, new Vector2(margin, y),
                $"{name,-34} {chart.Runs,4}  {chart.BestAccuracy,7:P1}  {chart.LatestAccuracy,7:P1}  {chart.BestScore,10}",
                HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Text);
        }

        // ---- right: per-column problem bars · density bands · accuracy trend ----
        float rx = MathF.Max(margin + 640, _w - 512);
        UiTokens.MicroLabel(this, new Vector2(rx, 176), "problem rate by column");
        double maxRate = Math.Max(0.15, s.Columns.Max(c => c.ProblemRate));
        const float colW = 48, colGap = 12, colH = 96, colBase = 296;
        for (int col = 0; col < 7; col++)
        {
            ColumnAggregate c = s.Columns[col];
            float bx = rx + col * (colW + colGap);
            float bh = (float)(colH * c.ProblemRate / maxRate);
            DrawRect(new Rect2(bx, colBase - Math.Max(2, bh), colW, Math.Max(2, bh)), UiTokens.Muted with { A = 0.55f });
            DrawString(data, new Vector2(bx, colBase + 16), ColKeys[col], HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
            DrawString(data, new Vector2(bx, colBase + 32), c.Total > 0 ? $"{c.ProblemRate:P0}" : "—",
                HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Text);
            if (c.DeltaCount > 0)
                DrawString(data, new Vector2(bx, colBase + 48), $"{c.MeanMs:+0;-0}", HorizontalAlignment.Left, -1,
                    UiTokens.Micro, UiTokens.Muted);
        }

        float dy = colBase + 80;
        UiTokens.MicroLabel(this, new Vector2(rx, dy), "accuracy by note density");
        foreach (DensityBand band in s.DensityBands)
        {
            dy += 20;
            DrawString(data, new Vector2(rx, dy), band.Label, HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);
            if (band.Judged == 0)
            {
                DrawString(data, new Vector2(rx, dy), "—", HorizontalAlignment.Right, 400, UiTokens.Data, UiTokens.Muted);
                continue;
            }
            float bandW = 240f * (float)Math.Min(1, band.ProblemRate / 0.4);
            DrawRect(new Rect2(rx + 72, dy - 8, MathF.Max(2, bandW), 8), UiTokens.Muted with { A = 0.55f });
            DrawString(data, new Vector2(rx, dy), $"{band.ProblemRate:P0} ({band.Judged})",
                HorizontalAlignment.Right, 400, UiTokens.Data, UiTokens.Text);
        }

        if (s.AccuracyTrend.Count >= 2)
        {
            const float tw = 400, th = 96;
            float ty = MathF.Min(_h - 48, dy + 64 + th);
            UiTokens.MicroLabel(this, new Vector2(rx, ty - th - 16), "accuracy per run");
            UiKit.Hairline(this, rx, ty, tw);
            IReadOnlyList<double> trend = s.AccuracyTrend;
            double lo = Math.Max(0, trend.Min() - 0.05), hi = Math.Min(1, trend.Max() + 0.02);
            Vector2? prev = null;
            for (int i = 0; i < trend.Count; i++)
            {
                float px = rx + tw * i / Math.Max(1, trend.Count - 1);
                float py = ty - (float)(th * (trend[i] - lo) / Math.Max(0.01, hi - lo));
                var pt = new Vector2(px, py);
                if (prev.HasValue) DrawLine(prev.Value, pt, UiTokens.Text, 1);
                prev = pt;
            }
            DrawString(data, new Vector2(rx + tw + 8, ty - th + 4), $"{hi:P0}", HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
            DrawString(data, new Vector2(rx + tw + 8, ty), $"{lo:P0}", HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
        }

        // (regenerating the training drills is a developer command — it lives in docs/, not
        // next to a key legend where it reads as a broken keybind)
        UiKit.KeyRow(this, data, new Vector2(margin, _h - 24), new[] { ("Esc", "back"), ("T", "close") });
    }

    // ---------------------------------------------------------------- drawing

    // live viewport size, refreshed every draw — all layout hangs off these
    private float _w = 1280, _h = 720;

    public override void _Draw()
    {
        Vector2 vp = GetViewportRect().Size;
        _w = vp.X; _h = vp.Y;
        if (_state != _lastDrawnState)
        {
            // state-entry anchors for §5 motion (menu row stagger, results sequencing)
            if (_state == State.Menu) _menuAnimStart = Time.GetTicksMsec();
            if (_state == State.Results) _resultsShownAt = Time.GetTicksMsec();
            if (_state == State.Playing) _playingShownAt = Time.GetTicksMsec();
            _lastDrawnState = _state;
        }
        // flat fill, no art, no gradient (§4.2) — the base UI is hardcoded on Void everywhere;
        // themes only ever change the combo number + judgement words (ComboStyle)
        DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void);

        switch (_state)
        {
            case State.Profile: DrawProfile(); break;
            case State.Menu:
                DrawMenu();
                if (_duoLevelOpen) DrawDuoLevels();
                DrawFlash(); break;   // flashes (quit-arm, C hint) show in menu too
            case State.Wizard: DrawWizard(); break;
            case State.Loading:
            {
                float wmW = UiTokens.Display.GetStringSize("o2tom", HorizontalAlignment.Left, -1, 20).X;
                DrawWordmark(new Vector2(MathF.Round((_w - wmW) / 2), _h / 2 - 56));
                UiKit.Spinner(this, new Vector2(_w / 2, _h / 2 + 8), 20, UiTokens.ProfileSignal);
                // the copy used to say "keysounds" even while the time was going into the chart
                // parse (BMS has no bank at this point at all)
                DrawString(_font, new Vector2(0, _h / 2 + 64), "loading chart + keysounds",
                    HorizontalAlignment.Center, (int)_w, UiTokens.Data, UiTokens.Muted);
                // Esc HAS worked here all along (it parks the parse) — say so
                var cancel = new[] { ("Esc", "cancel") };
                UiKit.KeyRow(this, _font, new Vector2((_w - UiKit.KeyRowWidth(_font, cancel)) / 2, _h - 24), cancel);
                break;
            }
            case State.Playing:
                _session?.Draw(this, _font);
                _duo?.Draw(this, _gameSkin);
                // §5: 200 ms fade from Void on entry — Loading → Playing was the only hard
                // cut in the game; clock and judgement start instants are unchanged
                if (_pause == PauseState.None)
                {
                    float veil = 1f - Math.Clamp((Time.GetTicksMsec() - _playingShownAt) / (float)UiTokens.Base, 0f, 1f);
                    if (veil > 0f) DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void with { A = veil });
                }
                DrawDebugOverlay();
                DrawFlash();
                if (_endlessRestartAt > 0)
                {
                    float remain = Math.Max(0, (_endlessRestartAt - Time.GetTicksMsec()) / 1000f);
                    DrawString(UiTokens.Display, new Vector2(0, _h * 0.42f), "ENDLESS",
                        HorizontalAlignment.Center, (int)_w, UiTokens.JudgementSize, UiTokens.Text);
                    DrawString(_font, new Vector2(0, _h * 0.42f + 32), $"next run in {remain:F1} s — run saved",
                        HorizontalAlignment.Center, (int)_w, UiTokens.Data, UiTokens.Muted);
                }
                DrawPauseOverlay();
                break;
            case State.Results: DrawResults(); break;
            case State.Stats: DrawStats(); break;
            case State.Options: DrawOptions(); break;
        }

        if (_studioOpen && _state is State.Menu or State.Playing) DrawStudio();
    }

    /// <summary>Every Flash() message — quit-arm, custom-level hint, combo-style name, volume,
    /// P1/P2 speed, custom remix banner — not just speed.</summary>
    private void DrawFlash()
    {
        ulong now = Time.GetTicksMsec();
        if (now >= _flashUntil || _flashText.Length == 0) return;
        float alpha = Math.Min(1f, (_flashUntil - now) / (float)UiTokens.Base);
        DrawString(_font, new Vector2(0, _h * 0.2f), _flashText, HorizontalAlignment.Center, (int)_w,
            UiTokens.Section, UiTokens.ProfileSignal with { A = alpha });
    }

    /// <summary>Centre a key row under a centred title instead of hanging it off a guessed x.</summary>
    private void CentredKeyRow(float y, params (string key, string label)[] hints) =>
        UiKit.KeyRow(this, _font, new Vector2((_w - UiKit.KeyRowWidth(_font, hints)) / 2, y), hints);

    private void DrawPauseOverlay()
    {
        if (_pause == PauseState.None) return;
        // the countdown veil fades over the last second, so the incoming pattern can be read
        // while it is still rather than appearing and starting to move on the same frame
        float veilA = _pause == PauseState.Countdown
            ? 0.72f * Math.Clamp((float)_countdownLeft, 0f, 1f) : 0.72f;
        DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void with { A = veilA });
        float midY = _h * 0.42f;
        if (_pause == PauseState.Countdown)
        {
            DrawString(UiTokens.Display, new Vector2(0, midY), $"{(int)Math.Ceiling(_countdownLeft)}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Hero, UiTokens.Text);
            string sub = _duo is not null
                ? $"TOM: {KeyList(ColumnKeys)}  ·  MIA: NUMPAD {KeyList(DuoRightKeysNumpad)}"
                : "resuming";
            UiTokens.MicroLabel(this, new Vector2(0, midY + 32), sub, HorizontalAlignment.Center, (int)_w);
            return;
        }
        bool confirm = _pause == PauseState.ConfirmRestart;
        DrawString(UiTokens.Display, new Vector2(0, midY), confirm ? "RESTART?" : "PAUSED",
            HorizontalAlignment.Center, (int)_w, UiTokens.JudgementSize, UiTokens.Text);
        if (confirm)
        {
            CentredKeyRow(midY + 40, ("Enter", "confirm"), ("R", "cancel"), ("Esc", "back"));
        }
        else
        {
            // a live volume READOUT, not just a key hint: "in-game audio setting" should be a
            // thing you can see and set while paused, not a shortcut you have to remember
            float vy = midY + 40;
            int filled = (int)Math.Round(_settings.MasterVolume * 10);
            DrawString(_font, new Vector2(0, vy), "VOLUME", HorizontalAlignment.Center, (int)_w,
                UiTokens.Micro, UiTokens.Muted);
            DrawString(_font, new Vector2(0, vy + 24),
                $"↑  {new string('▮', filled)}{new string('▯', 10 - filled)}  ↓   {_settings.MasterVolume:P0}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Body, UiTokens.Text);
            UiKit.Hairline(this, _w * 0.34f, vy + 40, _w * 0.32f, 0.5f);

            CentredKeyRow(midY + 88, ("Ctrl", "resume"), ("R", "restart"), ("Enter", "end song"));
            CentredKeyRow(midY + 112, ("[ ]", "combo style"), ("−=", "speed"));
            if (_duo is not null)
                CentredKeyRow(midY + 136, ("numpad −+", "P2 speed"), ("F3", "P2 level"), ("F4", "P1 keys"));
            CentredKeyRow(_duo is not null ? midY + 160 : midY + 136, ("Esc", "menu"));
        }
    }

    private ulong _debugNextRefresh;
    private string _debugText = "";

    private void DrawDebugOverlay()
    {
        // rebuilt at ~4 Hz: kills the per-frame string allocation and makes the digits
        // legible enough to actually read as a diagnostic
        ulong now = Time.GetTicksMsec();
        if (now >= _debugNextRefresh)
        {
            _debugNextRefresh = now + 250;
            _debugText =
                $"fps {Engine.GetFramesPerSecond():F0}  drift {_clock.LastDriftMs:+0.0;-0.0}ms  σ {_clock.DriftStdDevMs:F2}ms";
        }
        // Solo keeps the top-left corner (the field starts well right of it). Duo's two fields
        // reach much further left, so up there the row prints over player 1's first lane — drop
        // it into the empty bottom margin under the fields instead.
        DrawString(_font, new Vector2(10, _duo is not null ? _h - 10 : 20), _debugText,
            HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);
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

    /// <summary>Windowed self-test (--autotest / --autotest-ojn): autoplay ~20 s, then quit.</summary>
    private double _autotestTimer = -1;
    private bool _autotestOjn;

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

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }

    private static double StdDev(List<double> values)
    {
        if (values.Count < 2) return 0;
        double mean = values.Average();
        return Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
    }
}
