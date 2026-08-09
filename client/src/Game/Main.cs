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

    /// <summary>
    /// Key layout per width (3-7), to Tom's spec. These are not a prefix of the 7-key layout:
    /// each width keeps the hands where that width actually wants them — 6K drops the thumb,
    /// 5K keeps it as the centre of a symmetric five, 4K is two fingers per hand, and 3K moves
    /// to one hand entirely. Lane 0 is the leftmost key in each row.
    /// Static tables, indexed keys−3: PlayingInput reads a layout on every key press AND
    /// release, and these are compile-time constants — nothing on that path should allocate.
    /// </summary>
    private static readonly Key[][] Layouts =
    {
        new[] { Key.J, Key.K, Key.L },                                   // 3
        new[] { Key.D, Key.F, Key.J, Key.K },                            // 4
        new[] { Key.S, Key.D, Key.Space, Key.J, Key.K },                 // 5
        new[] { Key.S, Key.D, Key.F, Key.J, Key.K, Key.L },              // 6
        new[] { Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L },   // 7
    };

    private static Key[] LayoutFor(int keys) => Layouts[Math.Clamp(keys, 3, 7) - 3];

    /// <summary>The active player's layout. Mia plays on the NUMPAD at every width, where her
    /// hand already sits in 2-player — one place to learn, whichever mode she is in, and one
    /// set of keys that simply grows as she does.</summary>
    private Key[] ActiveLayout =>
        Settings.IsMia ? DuoRightKeysFor(_settings.Keys) : LayoutFor(_settings.Keys);

    // 2-player, one keyboard. Player 1 plays their chosen width on the letter row (LayoutFor);
    // player 2 plays their chosen width on the NUMPAD, which never collides with player 1's
    // hands however wide either of them goes.
    /// <summary>
    /// Player 2 lives entirely on the numpad, at every width — that is what keeps their keys
    /// collision-free no matter how wide player 1 goes. Each row reads left to right on the
    /// numpad and each added key is adjacent to the last, mirroring how LayoutFor grows.
    /// </summary>
    private static readonly Key[][] DuoRightLayouts =
    {
        new[] { Key.Kp4, Key.Kp5, Key.Kp6 },                                       // 3
        new[] { Key.Kp1, Key.Kp4, Key.Kp5, Key.Kp6 },                              // 4
        new[] { Key.Kp1, Key.Kp2, Key.Kp4, Key.Kp5, Key.Kp6 },                     // 5
        new[] { Key.Kp1, Key.Kp2, Key.Kp3, Key.Kp4, Key.Kp5, Key.Kp6 },            // 6
        new[] { Key.Kp0, Key.Kp1, Key.Kp2, Key.Kp3, Key.Kp4, Key.Kp5, Key.Kp6 },   // 7
    };
    private static Key[] DuoRightKeysFor(int count) => DuoRightLayouts[Math.Clamp(count, 3, 7) - 3];

    private static string KeyLabel(Key k) => k switch
    {
        Key.Space => "SPACE",
        // the whole numpad: Kp0-Kp9 are 0x400000xx, so the old char cast printed control
        // characters (BEL, backspace, tab) for everything outside 4/5/6
        >= Key.Kp0 and <= Key.Kp9 => ((char)('0' + (k - Key.Kp0))).ToString(),
        >= Key.A and <= Key.Z => ((char)(int)k).ToString(),
        _ => k.ToString().ToUpperInvariant(),
    };

    /// <summary>Key layout as readable text, built from the arrays PlayingInput actually
    /// indexes — so a menu card can never again tell a player to press the other side's keys.</summary>
    private static string KeyList(Key[] keys) => string.Join(" ", keys.Select(KeyLabel));

    // pre-rendered per width: the profile cards, the level boxes and the countdown all print
    // these every frame, and a string.Join per card per frame is pure waste
    private static readonly string[] LayoutLabels = Layouts.Select(KeyList).ToArray();
    private static readonly string[] DuoRightLabels = DuoRightLayouts.Select(KeyList).ToArray();
    private static string LayoutText(int keys) => LayoutLabels[Math.Clamp(keys, 3, 7) - 3];
    private static string NumpadText(int keys) => DuoRightLabels[Math.Clamp(keys, 3, 7) - 3];
    /// <summary>What the active player is told to press — the same resolution ActiveLayout uses.</summary>
    private string ActiveLayoutText =>
        Settings.IsMia ? NumpadText(_settings.Keys) : LayoutText(_settings.Keys);

    private State _stateRaw = State.Menu;   // _Ready routes interactive launches to State.Profile

    /// <summary>Every state change funnels through here: full frame rate only where input
    /// timing matters (play/wizard). Everything else idles at 60 — a menu redrawn 240 times a
    /// second measured 65% of a core and nothing on those screens is timing-critical (judgement
    /// comes from the clock, never from frames), while the hue cycle, the metronome swing and
    /// the row stagger are all indistinguishable at 60.</summary>
    private State _state
    {
        get => _stateRaw;
        set
        {
            // The Theme Studio dock is drawn and keyed on exactly two screens (see _Draw and
            // _UnhandledInput). Three exits used to stand it down by hand and two forgot —
            // F8 into the wizard, and the end of a song into Results — where the flag is
            // invisible AND unreachable (Results ignores F2 entirely), and then reappeared over
            // the menu, blanking the header buttons and eating the next Esc. One choke point
            // every transition already funnels through beats a fourth copy of the line.
            if (value is not (State.Menu or State.Playing)) _studioOpen = false;
            _stateRaw = value;
            ApplyFpsCap();
        }
    }

    /// <summary>The frame cap follows the state AND the pause, because pausing changes neither the
    /// state nor the screen. A paused song stayed at the in-song cap and went on redrawing the
    /// whole playfield behind the card as fast as the box would go — vsync is off by design — for
    /// as long as the pause lasted, which with a six-year-old is the length of a conversation. It
    /// pinned a core and heated the laptop to redraw an image that cannot change.
    ///
    /// The countdown counts as playing: the resume is a fraction of a second away and the player's
    /// hands are already on the keys, so the cap must be back up BEFORE _clock.Resume, never after.
    /// Nothing here can move judgement — that reads the clock, never a frame count.</summary>
    private void ApplyFpsCap() =>
        Engine.MaxFps = _stateRaw is State.Wizard
            || (_stateRaw is State.Playing && _pauseRaw is PauseState.None or PauseState.Countdown)
            ? 1000 : 60;

    // ---- player profiles (Tom / Mia) ----
    private static readonly (string id, string label)[] Profiles =
        { ("tom", "TOM"), ("mia", "MIA"), ("duo", "2 PLAYER") };
    private int _profileSel;
    private Texture2D? _profileUnicorn;

    /// <summary>True once a player has been chosen — the picker is then a switcher you can
    /// back out of, not the boot gate.</summary>
    private bool _profileChosen;
    /// <summary>When the remembered profile last played — shown on the boot gate only.</summary>
    private DateTime _lastProfileWhen = DateTime.MinValue;
    /// <summary>WHICH profile that was. The caption used to be drawn on the highlighted card, so
    /// arrowing off Tom onto Mia at the boot gate moved "LAST PLAYED 2h" onto her with it.</summary>
    private string _lastProfileId = "";

    // ---- 2-player ready gate: each side lights when that player touches one of THEIR keys ----
    private bool _readyP1, _readyP2;

    /// <summary>Practice rate (song time per real time). Deliberately NOT persisted: a rate you
    /// forgot you set is a corrupted practice session, so it survives restarts of the same song
    /// (which is when you want it) and dies with the app.</summary>
    private double _rate = 1.0;

    /// <summary>The rate this RUN counts as, latched: any non-1.00× used at any point during a run
    /// makes the whole run practice. The history line used to record `_rate` as it stood when the
    /// last note landed, so dropping to 0.75× for the hard bar and pressing Shift+. back to 1.00×
    /// before the end banked the run as a full-speed record.</summary>
    private double _runRate = 1.0;

    /// <summary>True while the live session is one lap of a section drill rather than the chart.
    /// The results screen has to know: a fifteen-second slice is not a full combo and is not
    /// measured against the whole chart's personal best.</summary>
    private bool _runWasLap;

    /// <summary>Section loop (A–B). −1 means unset. Set from the pause overlay, which is exactly
    /// where you are standing at the moment you decide a passage needs looping.</summary>
    private double _loopFrom = -1, _loopTo = -1;
    private bool _looping;
    private double _loopLapEndMs;

    /// <summary>The calibration offset is a REAL-hardware constant measured against a clock that
    /// now runs at _rate. Subtracting the raw 33.3 ms at 0.75× is a 25 ms timing error — wider
    /// than the COOL window on a fast chart — so every site that converts it uses this.</summary>
    private double OffsetMs => _settings.AudioOffsetMs * _rate;
    private ulong _readyOpenedAt;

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
    /// <summary>The SELECTED row's hit rect, kept for the same reason the header buttons keep
    /// theirs: clicking a row is one of the two ways to start a song, and the harness has to be
    /// able to press it. Keyboard/mouse divergence is this screen's recurring defect.</summary>
    private Rect2 _selectedRowRect;

    /// <summary>
    /// Every clickable region on screen, recorded WHILE drawing (the same record-as-you-draw rule
    /// the header buttons already used) and cleared once per frame in _Draw. Dispatched by a
    /// REVERSE scan so the control drawn LAST — the one the eye sees on top — wins every overlap:
    /// header buttons vs the search field, a modal vs the list underneath it.
    /// </summary>
    private readonly List<(Rect2 rect, Action act, bool pointer)> _zones = new();
    /// <summary>Last known mouse position, for hover states. Off-screen until the mouse moves.</summary>
    private Vector2 _mouse = new(-1, -1);

    private void Zone(Rect2 rect, Action act, bool pointer = true)
    {
        if (rect.Size.X > 0 && rect.Size.Y > 0) _zones.Add((rect, act, pointer));
    }

    /// <summary>A full-screen zone that swallows clicks — what makes a modal modal. Never a
    /// pointer: the whole screen is not a button.</summary>
    private void ZoneBlocker(Action? act = null) =>
        Zone(new Rect2(0, 0, _w, _h), act ?? (() => { }), pointer: false);

    private bool HitZone(Vector2 p)
    {
        for (int i = _zones.Count - 1; i >= 0; i--)
            if (_zones[i].rect.HasPoint(p)) { _zones[i].act(); return true; }
        return false;
    }

    /// <summary>True when the cursor is over something clickable (cursor shape + hover fills).</summary>
    private bool Hovering(Rect2 rect) => rect.HasPoint(_mouse);

    /// <summary>The hover state: one flat fill, drawn under the content exactly where the
    /// selection fill goes. No new visual vocabulary (§2.4 — elevation is void→raise only).</summary>
    private void HoverFill(Rect2 rect, bool onRaise = false)
    {
        if (!Hovering(rect)) return;
        DrawRect(rect, onRaise ? UiTokens.Rule with { A = 0.5f } : UiTokens.Raise with { A = 0.5f });
    }
    // The song list's rect, recorded while drawing: the headless click test aims at its centre.
    private Rect2 _listRect;
    // DEAD, pending their assignments in Main.Menu.cs going with them: these three are written
    // every frame by DrawMenu and read NOWHERE. They fed the geometry-based hit test that the
    // Zone/HitZone system replaced — clicks now dispatch against zones recorded as they draw.
    private float _rowHeight;
    private int _rowFirst;
    private Rect2[] _tabRects = new Rect2[4];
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

        // both keys are read per row per frame; every property here is init-only, so a value
        // built once can never go stale
        private string? _chartKey;
        /// <summary>Chart identity without a width — the stable part of the history key.</summary>
        public string ChartKey => _chartKey ??= $"{SongTitle}|{DiffName}";

        private int _keyedFor = -1;
        private string _keyed = "";
        /// <summary>History key for one key width: exactly what RunSummary writes. A 3-key fold
        /// is a different chart from its 7-key original and must not share a personal best.</summary>
        public string KeyAt(int keys)
        {
            if (_keyedFor != keys)
            {
                _keyed = RunSummary.KeyOf(SongTitle, DiffName, keys);
                _keyedFor = keys;
            }
            return _keyed;
        }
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
        _ojnCacheBytes += SampleBytes(data);
        // bounded by BYTES as well as entries: one keysound-heavy O2Jam song is tens of MB of
        // decoded samples, so "8 entries" was an effectively unbounded resident set on a
        // commit-limited machine. LRU order is untouched, so neighbour-hopping still hits.
        while (_ojnCacheOrder.Count > 0
               && (_ojnCacheOrder.Count > 8 || _ojnCacheBytes > OjnCacheByteBudget))
        {
            string evict = _ojnCacheOrder[0];
            if (_ojnCache.Remove(evict, out OjnData? gone)) _ojnCacheBytes -= SampleBytes(gone);
            _ojnCacheOrder.RemoveAt(0);
            if (_ojnCacheOrder.Count <= 1) break;   // always keep the song we just cached
        }
        GD.Print($"ojn cache: {_ojnCacheOrder.Count} songs, {_ojnCacheBytes / (1024 * 1024)} MB resident");
    }

    /// <summary>~256 MB of decoded keysounds, which is 8 average songs and 2-3 heavy ones.</summary>
    private const long OjnCacheByteBudget = 256L * 1024 * 1024;
    private long _ojnCacheBytes;

    private static long SampleBytes(OjnData data)
    {
        long total = 0;
        foreach (Core.Ojn.OjmSample sample in data.Samples.Values) total += sample.Data?.Length ?? 0;
        return total;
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
        _runKeys = _settings.Keys;
        if (DuoMode)
        {
            _session = null;
            double songLevel = _currentSlot?.Level ?? 0;
            (Chart left, Chart right) = BuildDuoCharts(chart, _keysoundPlayable, songLevel);
            _duo = new DuoSession(chart, left, right, _settings, "TOM", "MIA",
                _settings.Keys, Math.Clamp(_settings.DuoPlayer2Keys, 3, 7), audio,
                leftLevel: _raceP1Level, rightLevel: _raceP2Level) { Autoplay = _autoplay };
        }
        else
        {
            _duo = null;
            // fold to the player's key width (3-7); 7 returns the chart untouched
            Chart solo = DuoChart.ToLanes(chart, _settings.Keys,
                out Dictionary<ChartNote, ChartNote> origin, out List<ChartNote> dropped);
            // name the keys THIS player is on, one label per lane — Mia is on the numpad at every
            // width, so a hint built from the letter row would name keys that do nothing
            _session = new GameSession(solo, _settings, _autoplay, rank,
                RekeyAudio(audio, origin, dropped), _gameSkin, KeyList(ActiveLayout));
        }
    }

    /// <summary>Key width the live run is being played at — results and history are stamped with
    /// it, because a 3-key fold and its 7-key original are not the same chart.</summary>
    private int _runKeys = JudgeEngine.Columns;

    /// <summary>
    /// Carry an audio context across a lane fold. NoteSounds is keyed by REFERENCE and the fold
    /// hands back fresh ChartNote instances, so without re-keying every per-note lookup misses
    /// and the song plays as its BGM channel alone — the melody silent at 3-6 keys. Notes the
    /// fold could not place keep their sound too, demoted to the BGM channel, exactly as
    /// ChartRemixer.ThinNotes does with the notes it removes.
    /// </summary>
    private static OjnAudioContext? RekeyAudio(OjnAudioContext? audio,
        Dictionary<ChartNote, ChartNote> origin, List<ChartNote> dropped)
    {
        // at 7 keys ToLanes returns the source untouched and reports nothing folded
        if (audio is null || (origin.Count == 0 && dropped.Count == 0)) return audio;

        var sounds = new Dictionary<ChartNote, KeysoundRef>(ReferenceEqualityComparer.Instance);
        foreach ((ChartNote copy, ChartNote source) in origin)
            if (audio.NoteSounds.TryGetValue(source, out KeysoundRef sound)) sounds[copy] = sound;

        var bgm = new List<BgmEvent>(audio.Bgm);
        foreach (ChartNote gone in dropped)
            if (audio.NoteSounds.TryGetValue(gone, out KeysoundRef sound))
                bgm.Add(new BgmEvent(gone.T, sound.SampleId, sound.Volume, sound.Pan));
        bgm.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));   // the scheduler walks this in order

        return new OjnAudioContext { Bank = audio.Bank, NoteSounds = sounds, Bgm = bgm };
    }

    // what each side actually played — recorded where the charts are built, so no screen has to
    // guess it back from a setting
    private int _raceP1Keys = JudgeEngine.Columns, _raceP2Keys = DuoChart.Lanes;
    private int _raceP1Level, _raceP2Level;

    // ---- duo level screen: pick a difficulty per player before the match starts ----
    private bool _duoLevelOpen;
    private int _duoLevelSide;            // 0 = player 1's box, 1 = player 2's box
    /// <summary>0 = difficulty, 1 = key count — one cursor PER SIDE, indexed by _duoLevelSide.
    /// It used to be a single shared int, which quietly broke the whole point of the screen: the
    /// numpad branch sets the side to player 2 but not the field, so with the cursor left on
    /// DIFFICULTY (the value the box opens on) Mia's numpad 6 changed her difficulty instead of
    /// her key count — and because the side is shared too, Tom's very next arrow then acted on
    /// HER box. The comment beside the numpad keys promised "collision-free by construction",
    /// which was true of the keycodes and not of the state behind them.</summary>
    private readonly int[] _duoLevelField = new int[2];
    private DiffSlot? _duoPendingSlot;
    /// <summary>Which chart the boxes were seeded for. A difficulty chosen for one song must not
    /// silently follow you to the next — that made "as written" unreachable for good.</summary>
    private string _duoLevelSeededFor = "";
    /// <summary>The song carries no difficulty rating (BMS, library charts). Every difficulty
    /// path in BuildDuoCharts is gated on it, so the field is a placebo — say so, never clamp a
    /// missing level up to 1 and print it as fact.</summary>
    private bool _duoLevelsUnavailable;
    /// <summary>The four editable values as the screen opened — Escape means back, and the keys
    /// field writes straight into the profile-wide settings.</summary>
    private (int lvl1, int lvl2, int keyCount, int p2Keys) _duoLevelSnapshot;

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
    /// stray keypress can never persist tour-mangled state. Returns true when the shared
    /// machine calibration was actually written.</summary>
    private bool SaveSettings()
    {
        if (_tourActive) return false;
        return _settings.Save();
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
        _ojnCacheBytes = 0;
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
    /// <summary>Ready sits AHEAD of Countdown in 2-player: the countdown exists to get two people
    /// started together, and starting it on a timer defeats that. Both hands arrive, then 3-2-1.</summary>
    private enum PauseState { None, Paused, ConfirmRestart, Ready, Countdown }
    private PauseState _pauseRaw = PauseState.None;
    /// <summary>Every pause change funnels through here for the same reason every state change
    /// does: the frame cap is a function of both, and pausing used to leave it at the in-song
    /// 1000 while the screen sat still. See <see cref="ApplyFpsCap"/>.</summary>
    private PauseState _pause
    {
        get => _pauseRaw;
        set { _pauseRaw = value; ApplyFpsCap(); }
    }
    private double _countdownLeft;

    // ---- wizard ----
    private const double WizardBpm = 120.0;
    private const double WizardBeatMs = 60000.0 / WizardBpm;
    private const double WizardFirstBeatMs = 1000.0;   // must match make_test_chart.py
    private readonly List<double> _taps = new();
    /// <summary>Tap count the two cached readouts below were computed at, or −1 for "no cache".
    /// Reset on every wizard entry: a second run that reaches the same tap count as the first has
    /// entirely different taps in it, so the count is only a sound key WITHIN one run.</summary>
    private int _tapStatsFor = -1;
    private string _tapMedianText = "", _tapSigmaText = "";

    // per-profile history — "tom" keeps the original file so his stats are untouched
    private string HistoryPath => ProjectSettings.GlobalizePath(
        Settings.ActiveProfile == "tom" ? "user://history.jsonl" : $"user://history_{Settings.ActiveProfile}.jsonl");

    /// <summary>The play history, parsed ONCE per version of the file instead of once per query:
    /// a full LoadAll is 33 ms at 1000 lines and 157 ms at 20000, and a song cycle used to pay it
    /// several times over for data that had not changed. Keyed on path + last-write time so a
    /// profile switch (a different file) and an external edit both invalidate it on their own —
    /// no caller has to remember to.</summary>
    private List<RunSummary>? _history;
    private string _historyFor = "";
    private DateTime _historyStamp;

    private List<RunSummary> History()
    {
        string path = HistoryPath;
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_history is null || _historyFor != path || _historyStamp != stamp)
        {
            _history = PlayHistory.LoadAll(path);
            _historyFor = path;
            _historyStamp = stamp;
        }
        return _history;
    }

    /// <summary>Fold a run we have just written into the cached history and the menu's best-stats
    /// table, so both agree with the file without re-reading it.</summary>
    private void NoteHistoryAppended(RunSummary summary)
    {
        if (_history is not null && _historyFor == HistoryPath)
        {
            _history.Add(summary);
            // re-stamp so the append we just made does not read as somebody else's edit
            try { _historyStamp = File.GetLastWriteTimeUtc(_historyFor); }
            catch { _history = null; }
        }
        MergeBest(summary);
        // her star total is counted off the history, so a run that has just been written has to
        // be able to move it — otherwise the stars only ever land on the NEXT sitting
        _kidStarTotal = -1;
    }

    /// <summary>Cached head-to-head tally — the profile card redraws every frame and this
    /// reads a file. Invalidated whenever a race is written.</summary>
    private string? _duoRecord;
    /// <summary>The race history itself, cached for the same reason: the RESULTS screen used to
    /// re-read and re-deserialise the whole file on every frame it drew.</summary>
    private List<DuoRunSummary>? _duoRaces;
    /// <summary>Everything the results screen derives from that history, computed once per
    /// (history, song) rather than per frame.</summary>
    private (string song, int p1Wins, int p2Wins, string last5, DuoRunSummary? songBest)? _duoTally;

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
            // the 720/480 floor must never win against the SCREEN: on a display smaller than the
            // floor (a scaled secondary, a 640×480 projector, a remote session) the fitted size
            // came out larger than the usable area, and the centring maths then placed the window
            // off the top-left with its title bar out of reach
            var fitted = new Vector2I(
                Math.Min(Math.Clamp(want.X, 720, Math.Max(720, usable.X - 40)), usable.X),
                Math.Min(Math.Clamp(want.Y, 480, Math.Max(480, usable.Y - 60)), usable.Y));
            if (fitted != want) DisplayServer.WindowSetSize(fitted);

            Vector2I origin = DisplayServer.ScreenGetUsableRect(screen).Position;
            DisplayServer.WindowSetPosition(origin + new Vector2I(
                Math.Max(0, (usable.X - fitted.X) / 2), Math.Max(0, (usable.Y - fitted.Y) / 2)));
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
        // capped, vsync stays OFF: the _state setter raises this to 1000 for play and the offset
        // wizard, where ≤1 ms sampling quantisation is noise against the σ<10 ms gate. Boot lands
        // on a menu, and menus are idle screens — 60 is the resting rate.
        Engine.MaxFps = 60;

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
        // nobody sat down for a test run, so none of them may tell the boot picker who played
        // last. --profile=NAME on its own IS somebody sitting down, and still counts.
        _automatedRun = automated;
        // and none of them may SAVE, either. The gate used to cover only the photo tours, so an
        // --autotest run — which loads Tom's REAL profile and then plays the built-in test chart
        // — flushed LastSong = the test chart into his settings file on quit, rotated his .bak,
        // and rewrote the shared library file from an unattended process. A green-guard check
        // must leave the family's files byte-identical, every flag, no exceptions.
        _tourActive |= automated;
        if (automated || profileArg is not null)
        {
            SelectProfile(profileArg ?? "tom");
            _profileChosen = true;   // automated runs never see the picker
        }
        else
        {
            // settings placeholder until a profile is chosen (nothing user-visible reads it yet)
            _settings = new Settings();
            // open on whoever played last. Landing on TOM by default is worse than neutral for
            // Mia: the one key her UI teaches is Enter, and Enter on his card drops a six-year-old
            // into 7 keys, a gauge she can fail, and the kid-proofing off.
            (string lastWho, DateTime lastWhen) = Settings.LastPlayed();
            _lastProfileWhen = lastWhen;
            _lastProfileId = lastWho;
            int remembered = Array.FindIndex(Profiles, e => e.id == lastWho);
            if (remembered >= 0) _profileSel = remembered;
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

    // ---- --shots-duo: profile screen + a live 2-player field, for pixel verification ----
    private double _duoShotTimer = -1;
    private int _duoShotStep;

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
    /// <summary>Set for the whole of any --smoke/--autotest*/--shots* launch, from before the first
    /// profile is selected — earlier than _tourActive can be, which is why it is separate.</summary>
    private bool _automatedRun;
    private ThemeProfile? _tourThemeSnapshot;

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
                if (_state == State.Playing && _pause == PauseState.Ready)
                {
                    // a stuck ready gate must never be the reason the evening ends
                    bool timedOut = Time.GetTicksMsec() - _readyOpenedAt > 20_000;
                    if ((_readyP1 && _readyP2) || timedOut)
                    {
                        // say WHY it started without them — a gate that gives up in silence
                        // reads as the gate having been broken all along
                        if (timedOut) Flash("STARTING ANYWAY");
                        _pause = PauseState.Countdown;
                        _countdownLeft = 3.0;
                    }
                }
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
                // a lap ends at the section end (plus any long note hanging off it) and goes
                // straight round again — six seconds per attempt instead of a hundred and ten
                if (_looping && _state == State.Playing && clockMs - OffsetMs > _loopLapEndMs)
                {
                    LoopLap();
                    break;
                }
                if (_state == State.Playing && _duo is not null)
                {
                    _duo.Update(clockMs - OffsetMs);
                    if (_duo.Over) FinishSession();
                }
                else if (_state == State.Playing && _session is not null)
                {
                    _session.Update(clockMs - OffsetMs);
                    if (_session.Over)
                    {
                        if (_endless && !_session.Score.RunEnded)
                        {
                            // endless mode: bank the run, breathe 2 s, go again. No LoadBests —
                            // SaveRunArtifacts folds the lap straight into _bests, so the menu
                            // table is current without re-parsing the whole history per loop.
                            if (_endlessRestartAt == 0)
                            {
                                SaveRunArtifacts();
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
        // Hover: one recorded position. Every hover fill and the cursor shape derive from it, so
        // moving the mouse is the only thing that has to be handled here.
        if (@event is InputEventMouseMotion motion)
        {
            _mouse = motion.Position;
            QueueRedraw();
            return;
        }

        // the wheel scrolls whatever list the context has, not only the song list
        if (@event is InputEventMouseButton { Pressed: true } wheel
            && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            WheelScroll(wheel.ButtonIndex == MouseButton.WheelUp ? -1 : +1);
            return;
        }

        // Clicks are dispatched against the zones recorded while drawing, TOPMOST FIRST — so the
        // control the eye sees on top is the one that runs, whatever order it was drawn in.
        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
        {
            HitZone(click.Position);
            return;
        }

        if (@event is not InputEventKey key || key.Echo) return;

        // Theme Studio: F2 toggles in menu or in-song; its nav keys take priority while open
        if (_state is State.Menu or State.Playing)
        {
            if (key.Pressed && key.Keycode == Key.F2 && !_studioOpen && !_searchMode && !_customMode)
            {
                _studioOpen = true;
                _studioRow = 0;
                return;
            }
            // !_searchMode on the DISPATCH too, not only on the open above. An already-open dock
            // outranked everything, so opening search over it (the dock declines `/`, so it reaches
            // the menu) put the player in a visible text field whose Enter was swallowed by the
            // dock and routed to its action row — factory-resetting the theme or overwriting a
            // preset, saved to disk before the key came back up. Text entry outranks the dock.
            if (_studioOpen && !_searchMode && StudioInput(key)) return;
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
                if (!key.Pressed) break;
                if (key.Keycode is Key.Escape or Key.T) _state = State.Menu;
                // the chart table is longer than the screen — it has to be walkable
                else if (key.Keycode is Key.Up) WheelScroll(-1);
                else if (key.Keycode is Key.Down) WheelScroll(+1);
                else if (key.Keycode is Key.Pageup) WheelScroll(-StatsChartRows);
                else if (key.Keycode is Key.Pagedown) WheelScroll(+StatsChartRows);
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

    private void Activate(DiffSlot slot)
    {
        StopPreview();
        // Every song start funnels through here, so this is where the menu's own modes and
        // messages are stood down — the mouse can reach this function from states the keyboard
        // cannot (a row click while the search field is armed), and none of them belong to a run:
        //   _searchMode — the keyboard cannot leave the list with it set (every key that is not
        //     Esc or Enter is typed into the query), but the row zone, the results PLAY AGAIN
        //     zone and the duo level screen's Enter all could. It came back on the menu as an
        //     invisible text mode that ate the first Enter, and it silently disables the in-song
        //     Theme Studio, whose F2 gate requires !_searchMode.
        //   _menuError — set by eight failure sites and cleared only by BuildMenu, so one missing
        //     .ojm pinned a red banner to the song list until the next rescan or profile switch.
        //     Every failure path re-sets it after this point, so a real error still lands.
        _searchMode = false;
        _menuError = "";
        // The practice rate is documented as surviving a RESTART of the same song and dying with
        // the app. It also survived the song, so an Esc out of a chart slowed to 0.80x latched the
        // NEXT song as practice from note one — barred from the personal best by AtFullRate, with
        // nothing on the menu to say why. A different chart is a different practice decision.
        if (_currentSlot?.ChartKey != slot.ChartKey) _rate = 1.0;
        _currentSlot = slot;
        if (slot.LibraryPath is not null) { StartLibrarySession(slot); return; }
        if (slot.TestChart is not null) { StartTestSession(slot.TestChart); return; }
        if (slot.Ojn is not null || slot.BmsPath is not null) { _pendingLoad = slot; _state = State.Loading; }
    }

    private static Color Fade(Color c, float a) => c with { A = c.A * a };

    /// <summary>Flat lowercase wordmark (§4.2): `o2` in the hardcoded signal accent,
    /// `tom` in text, Display face.</summary>
    private void DrawWordmark(Vector2 pos, int size = 20)
    {
        Font disp = UiTokens.Display;
        DrawString(disp, pos, "o2", HorizontalAlignment.Left, -1, size, UiTokens.ProfileSignal);
        float w = disp.GetStringSize("o2", HorizontalAlignment.Left, -1, size).X;
        DrawString(disp, new Vector2(pos.X + w, pos.Y), "tom", HorizontalAlignment.Left, -1, size, UiTokens.Text);
    }

    /// <summary>
    /// The theme profile the Theme Studio edits — ALWAYS the in-song one.
    ///
    /// It used to be scoped by screen: open from the menu and you edited MenuTheme instead. But
    /// the menu's only theme readers are the specimen band's style, scale and opacity, so the
    /// four rows below them (combo position, judgement position, judgement size, HUD scale) wrote
    /// fields nothing on that screen read and nothing in the game read either — you adjusted them,
    /// the number moved, and the notechart was untouched, because the notechart reads GameTheme.
    /// That is the same "rows that do nothing" fault this screen has already been fixed for once.
    ///
    /// There is nothing to scope: the theme is the combo number and the judgement words (owner
    /// ruling, docs/o2jam-behaviour.md §3.1), both of which only ever appear in-song. The
    /// specimen band is a PREVIEW of that, so it previews what is being edited.
    /// </summary>
    private ThemeProfile ActiveProfile() => _settings.GameTheme;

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
        int filled = Math.Clamp((int)Math.Round(_settings.MasterVolume * 10), 0, 10);
        Flash($"VOLUME  {VolumeBars[filled]}  {_settings.MasterVolume:P0}");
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

    // ---------------------------------------------------------------- session

    /// <summary>The one place a run starts. Every start path used to repeat this five-way, which
    /// made it the likeliest home for a start-of-song timing bug. A null historyTitle skips the
    /// baseline capture (the restart path keeps the run it is comparing against).</summary>
    private void BeginRun(IClock clock, string? historyTitle, string? historyDiff)
    {
        if (historyTitle is not null)
        {
            CaptureHistoryBaseline(historyTitle, historyDiff ?? "");
            // where this profile was when it stopped, so the list opens there next time
            _settings.LastSong = $"{historyTitle}|{historyDiff ?? ""}";
            _settingsDirty = true;
            // a NEW song, so any half-set loop mark goes with the old one: a time in bar 40 of the
            // last chart is not a place in this one, and a start left dangling used to make the
            // second L in the new song hit "LOOP END IS BEFORE ITS START" forever
            _loopFrom = _loopTo = -1;
            _looping = false;
        }
        // this attempt starts clean even when the baseline is kept (R keeps the run it is
        // comparing against, but it is still a fresh attempt at a fresh rate)
        _runRate = _rate;
        _runWasLap = false;
        _pause = PauseState.None;
        _state = State.Playing;
        clock.Start();
        // a rate left on from a solo practice song must not follow two people into a race: the
        // rate keys are solo-only, so nobody in the race would have any way to put it back
        if (_duo is not null) _rate = 1.0;
        ApplyRate(clock);   // a fresh clock and a fresh voice pool start at 1.0 — re-arm them
        // 2-player: the OTHER player still has their hands off the numpad when Enter is pressed,
        // so the first bar of every race used to be thrown away. Solo never gets a countdown —
        // whoever pressed Enter already has their hands on the keys, and R is practice's most
        // used key. The existing Countdown tick resumes the clock at zero.
        if (_duo is not null && !_autoplay)
        {
            clock.Pause();
            _keysoundBank?.SetPaused(true);
            // hold until BOTH players have touched their own keys — three seconds is not long
            // enough to find numpad 4 when you are six, and the cost was the first bar
            _pause = PauseState.Ready;
            _readyP1 = _readyP2 = false;
            _readyOpenedAt = Time.GetTicksMsec();
            _countdownLeft = 3.0;
        }
        TickSession(clock.CurrentMs - OffsetMs);
    }

    /// <summary>Mark the section loop from the paused playhead: first L is A, second is B and the
    /// lap starts immediately. Only on keysound songs — the whole library — because slicing needs
    /// the notes and their samples in memory, which is exactly what a restart already reuses.</summary>
    private void MarkLoopPoint()
    {
        if (_keysoundPlayable is null || _keysoundBank is null)
        {
            Flash("SECTION LOOP NEEDS A SONG FROM THE LIBRARY");
            return;
        }
        double here = _clock.CurrentMs - OffsetMs;
        // Starting the marks over while a drill is running has the hazard ClearLoop documents:
        // LoopLap did not narrow the chart, it REPLACED the session with a ~15 s slice, and only
        // _looping keeps that slice going round. Dropping the flag without rebuilding left the
        // slice playing, so the song you thought you were back in ran out at the section boundary
        // and threw up a results screen. ClearLoop restores the real chart; both start-over
        // branches here have to do the same.
        bool wasDrilling = _looping;
        if (_loopFrom < 0 || _loopTo >= 0)      // first mark, or a third press starting over
        {
            _loopFrom = Math.Max(0, here);
            _loopTo = -1;
            _looping = false;
            Flash($"LOOP FROM {TimeLabel(_loopFrom)} — L AGAIN TO SET THE END");
            RestoreChartAfterDrill(wasDrilling);
            return;
        }
        if (here <= _loopFrom + 500)
        {
            // the message used to promise a new start and then not set one, so L pressed at a
            // playhead behind the mark hit the same refusal every time and only Shift+L — which
            // the message never mentioned — could break out of it. Do what it says instead: a
            // second mark that cannot be an end is you telling us where the section really begins.
            _loopFrom = Math.Max(0, here);
            _loopTo = -1;
            _looping = false;
            Flash($"LOOP FROM {TimeLabel(_loopFrom)} — L AGAIN TO SET THE END");
            RestoreChartAfterDrill(wasDrilling);
            return;
        }
        _loopTo = here;
        Flash($"LOOP {TimeLabel(_loopFrom)}–{TimeLabel(_loopTo)}");
        LoopLap();
    }

    /// <summary>Put the real chart back after a drill's marks are dropped. The slice is a whole
    /// separate session, so clearing the marks is not enough — and the stale bracket has to come
    /// off the density bar with it, or it goes on drawing the loop that was just abandoned.
    /// Shared by ClearLoop and by MarkLoopPoint's two start-over branches, which had the same
    /// hazard and none of the cure.</summary>
    private void RestoreChartAfterDrill(bool wasDrilling)
    {
        if (_session is not null) { _session.LoopFromMs = -1; _session.LoopToMs = -1; }
        if (wasDrilling) RestartSession();
    }

    private void ClearLoop()
    {
        bool had = _loopFrom >= 0;
        bool wasDrilling = _looping;
        _loopFrom = _loopTo = -1;
        _looping = false;
        if (had) Flash(wasDrilling ? "LOOP CLEARED — BACK TO THE WHOLE SONG" : "LOOP CLEARED");
        // A lap is not the song with a smaller window on it: LoopLap replaced the session with a
        // SLICE of the chart. Dropping the marks without rebuilding left that slice playing, so
        // the song you thought you had gone back to ended a few seconds later at the section
        // boundary and threw up a results screen. Leaving a drill has to restore the real chart —
        // which is exactly what R already does.
        RestoreChartAfterDrill(wasDrilling);
    }

    private static string TimeLabel(double ms) => $"{(int)(ms / 60000)}:{(int)(ms / 1000) % 60:00}";

    /// <summary>One lap of the section: slice the resident chart, rebuild the session from it, and
    /// start the clock two bars early. Deliberately NOT a run — laps write no history line and no
    /// replay, so an evening of drilling cannot bury the real attempts in the stats.</summary>
    private void LoopLap()
    {
        if (_keysoundPlayable is null || _keysoundBank is null || _loopFrom < 0 || _loopTo < 0) return;

        BeatMap beats = _keysoundPlayable.Chart.BuildBeatMap();
        double lead = SectionSlice.LeadInMs(beats, _loopFrom);
        OjnPlayableChart lap = SectionSlice.Slice(_keysoundPlayable, _loopFrom, _loopTo, lead);
        // the lap must outlive the MISS boundary of its own last note: below ~106 BPM the
        // beat-mode BAD window is wider than the flat grace, and a note skipped at the section
        // end was torn down un-judged — a drill that under-counts misses teaches the wrong lesson
        double badMs = _settings.JudgeMode == "ms"
            ? MsJudge.BadMs
            : BeatJudge.Normaliser * BeatJudge.BadThreshold * 60_000.0 / Math.Max(1, beats.BpmAt(_loopTo));
        _loopLapEndMs = SectionSlice.LapEndMs(lap.Chart, _loopTo, badMs);

        _keysoundBank.StopAll();
        var context = new OjnAudioContext
        { Bank = _keysoundBank, NoteSounds = lap.NoteSounds, Bgm = lap.Bgm };
        BeginSession(lap.Chart, context, _keysoundRank);
        _session!.LoopFromMs = _loopFrom;
        _session.LoopToMs = _loopTo;

        var clock = new MonoClock();
        _clock = clock;
        _pause = PauseState.None;
        _state = State.Playing;
        clock.StartAt(Math.Max(0, _loopFrom - lead));
        ApplyRate(clock);
        _looping = true;
        _runSaved = true;      // belt and braces: nothing about a lap may reach the history file
        // and if the drill ends in a fail, the results screen has to know it is reporting fifteen
        // seconds of chart — not a full combo, and not something to measure against a record
        _runWasLap = true;
        TickSession(clock.CurrentMs - OffsetMs);
    }

    /// <summary>Step the practice rate. 0.60–1.50 in 0.05 steps, which is the useful range: below
    /// 0.6 the keysounds are a growl, above 1.5 nothing is readable at any hi-speed.</summary>
    private void SetRate(double rate)
    {
        double r = Math.Clamp(Math.Round(rate * 20) / 20.0, MonoClock.MinRate, MonoClock.MaxRate);
        if (Math.Abs(r - _rate) < 1e-9) return;
        _rate = r;
        // latch, never unlatch: the run is practice from the moment it is slowed, whatever the
        // dial says by the last note
        if (Math.Abs(r - 1.0) > 1e-9) _runRate = r;
        ApplyRate(_clock);
        // Mia gets the same tool in her own words — she asks for the song to go slower, not for
        // it to go to 0.85×
        Flash(Settings.IsMia ? RateWord(r) : $"RATE {r:0.00}×");
    }

    private static string RateWord(double r) => r switch
    {
        <= 0.70 => "SUPER SLOW",
        < 0.99 => "SLOWER",
        < 1.01 => "NORMAL SPEED",
        < 1.30 => "FASTER",
        _ => "SUPER FAST",
    };

    /// <summary>Push the rate through everything that measures time: the clock, the voice pool
    /// (which IS the music on a keysound song), and the session that converts the hardware
    /// offset into song time.</summary>
    private void ApplyRate(IClock clock)
    {
        clock.Rate = _rate;
        _keysoundBank?.SetRate(_rate);
        if (_session is not null) _session.Rate = _rate;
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

    /// <summary>
    /// Say on screen when the audio did not decode. Every per-sample failure is swallowed into
    /// KeysoundBank.Warnings — a wrongly decrypted M30 payload, an unsupported WAV bit depth, a
    /// BMS file that is not where the chart says — and Play() then no-ops on the missing id. The
    /// result is a full notechart, correct scrolling, correct judgement and SILENCE, with the
    /// only explanation going to a console a windowed session does not have.
    /// </summary>
    private void WarnMissingKeysounds(int wanted, int got)
    {
        if (wanted <= 0) return;
        if (got == 0) Flash("NO KEYSOUNDS DECODED — THIS SONG WILL BE SILENT");
        else if (got < wanted * 0.9) Flash($"{wanted - got} OF {wanted} KEYSOUNDS FAILED — EXPECT GAPS");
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

            // after the remix banner, not before it: "this song will be silent" is the message
            // that has to survive when both apply
            WarnMissingKeysounds(data.Samples.Count, _keysoundBank.SampleCount);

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
            // counted the way LoadFromFolder counts: blank names skipped, case-insensitively unique
            WarnMissingKeysounds(
                files.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                bank.SampleCount);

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
        // the baseline is per WIDTH: a 3-key fold is a far easier chart than its 7-key original,
        // and pooling them let one narrow run own the personal best for good.
        // PlayHistory.BestOf, not a second hand-written copy of it, off the cached history rather
        // than a fresh parse of the whole file on the way into every song. The copy that used to
        // live here had lost the practice-rate clause, so a 0.75× run became the bar.
        try
        {
            _prevBest = PlayHistory.BestOf(History(), RunSummary.KeyOf(title, difficulty, _runKeys));
        }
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
                        // The 2-player ready gate is the one PauseState that is not an overlay
                        // over a run in progress — it sits AHEAD of the first note, and its own
                        // hint says "Esc back". Falling into the default below turned it into a
                        // normal pause on a race whose clock had never started, and the pause
                        // card's "Enter — end song" then banked a 0-0 phantom into the
                        // head-to-head record. Back means back: out to the song list.
                        case PauseState.Ready: AbortToMenu(); break;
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

                // (F3/F4 are gone, and so are the two settings they wrote: nothing that shapes a
                // race had read them since the pre-match level screen took over — they flashed a
                // confirmation and changed nothing at all. Difficulty and key width are set on
                // that screen, per player, before the match starts.)

                case Key.Up:    NudgeVolume(+0.1); return;
                case Key.Down:  NudgeVolume(-0.1); return;

                // , / . step the practice rate; with Shift they jump to the two rates anyone
                // actually uses. Solo only — two people racing at different rates is not a race.
                case Key.Comma when _duo is null:
                    SetRate(key.ShiftPressed ? 0.75 : _rate - 0.05); return;
                case Key.Period when _duo is null:
                    SetRate(key.ShiftPressed ? 1.00 : _rate + 0.05); return;

                // L is a LANE key at 6 and 7 wide, so the section loop can only be bound while
                // paused — which is where you are anyway when you decide a passage needs drilling
                case Key.L when _pause == PauseState.Paused && _duo is null && !key.ShiftPressed:
                    MarkLoopPoint(); return;
                case Key.L when _pause == PauseState.Paused && _duo is null:
                    ClearLoop(); return;
            }
        }

        // at the ready gate a lane key means "I am here", not a hit — the same resolution that
        // routes play tells us WHOSE hand arrived, and the press is consumed. This has to sit
        // ABOVE the paused early-out: the gate IS a pause, so anything below it never runs.
        if (_pause == PauseState.Ready && _duo is not null && !_duo.Autoplay)
        {
            if (!key.Pressed) return;
            if (Array.IndexOf(LayoutFor(_settings.Keys), key.Keycode) >= 0) _readyP1 = true;
            else if (Array.IndexOf(DuoRightKeysFor(_settings.DuoPlayer2Keys), key.Keycode) >= 0) _readyP2 = true;
            return;
        }

        if (_pause != PauseState.None) return;

        // NowMs, not CurrentMs: Godot delivers input BEFORE _process advances the clock, so
        // judging against the cached frame value times every hit up to a frame early
        double judged = _clock.NowMs - OffsetMs;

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
        // R means "this song, from the top". The marks survive so L drops straight back into
        // the drill, but the restart itself is the whole chart.
        _looping = false;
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
            // The other two branches re-read the baseline on the way through BeginRun's titled
            // path; this one passes nulls to keep the loop marks that line 1713 deliberately
            // preserves, and so skipped it — leaving _prevBest pointing at the row from before
            // this sitting. NoteHistoryAppended folds a finished run into _history and _bests but
            // never into _prevBest, so the SECOND retry was measured against the score from
            // before the FIRST one and a worse run printed NEW BEST. Keyed exactly as
            // SaveRunArtifacts keys the row it writes, so the two can never disagree.
            CaptureHistoryBaseline(_keysoundPlayable.Chart.Meta.Title,
                _currentSlot?.DiffName ?? _keysoundPlayable.Chart.Meta.Difficulty.Name);
            BeginRun(_clock, null, null);   // restart keeps the marks; the baseline is refreshed above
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
        // the loop belongs to the song that was on screen: carrying it into the next one would
        // slice a chart at times that mean nothing in it
        _loopFrom = _loopTo = -1;
        _looping = false;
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
        _looping = false;   // a lap that ends in a fail is the end of the drill, not a new lap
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
        // _replayPath is cleared on EVERY early return, not only the unsaved ones. A section-loop
        // lap sets _runSaved itself so no history line can escape, and the old guard then left the
        // path pointing at whatever real run came before — so failing a drill offered you a replay
        // of a different song.
        if (_session is null || _session.Autoplay || _runSaved) { _replayPath = ""; return; }
        _runSaved = true;
        string title = _session.Chart.Meta.Title;
        string difficulty = _currentSlot?.DiffName ?? _session.Chart.Meta.Difficulty.Name;
        // BOTH halves name-safe and the whole thing length-capped: the replay is optional, the
        // history line is the score — a title or difficulty the file system rejects must not be
        // able to take the record of the run down with the file nobody was going to open.
        string stem = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Sanitize(title)}-{Sanitize(difficulty)}";
        string fileName = (stem.Length > 120 ? stem[..120] : stem) + ".json";

        RunSummary summary = RunSummary.Build(title, difficulty,
            DateTime.Now.ToString("o"), _settings.JudgeMode, _settings.GaugeMode,
            _session.Score, _session.Recorder, fileName, _runKeys, _runRate);

        // Endless is the mode you leave running: one 180 KB replay per lap is an evening of
        // landfill nobody opens. The history line still lands (it feeds the played marker,
        // personal bests and the stats table) and the results screen already reads an empty
        // _replayPath as "no replay".
        if (_endless) summary.ReplayFile = "";

        // The SCORE is written first: it is the run, the replay is a bonus. The old order wrote
        // the replay first, so a crash between the two lost the score and kept the file nobody
        // would ever find — while a crash in THIS order leaves at worst a history line naming a
        // replay that never landed, which every reader already treats as "no replay".
        try
        {
            PlayHistory.Append(HistoryPath, summary);
            NoteHistoryAppended(summary);
        }
        catch (Exception e) { GD.PushWarning($"history append failed: {e.Message}"); }

        _replayPath = "";
        string dir = ProjectSettings.GlobalizePath("user://replays");
        if (!_endless)
        {
            try
            {
                Directory.CreateDirectory(dir);
                _replayPath = Path.Combine(dir, fileName);
                var replay = new ReplayFileModel { Summary = summary, Records = _session.Recorder.Records };
                // tmp+move like every other persisted write — this was the one file in the game
                // a crash could truncate AT ITS LIVE NAME. Per-process tmp: the harness and a
                // real session may both be running.
                string tmp = Path.Combine(dir, $"{fileName}.{System.Environment.ProcessId}.tmp");
                File.WriteAllText(tmp, replay.ToJson());
                File.Move(tmp, _replayPath, overwrite: true);
            }
            catch (Exception e)
            {
                GD.PushWarning($"replay save failed: {e.Message}");
                _replayPath = "";
            }
            // the cap gets its OWN try: one undeletable old file must not disown the replay
            // that was just written successfully. Names start yyyyMMdd-HHmmss, so name order
            // IS time order — keep the newest 400 (~70 MB, months of play), drop the rest.
            try
            {
                foreach (string old in Directory.EnumerateFiles(dir, "*.json")
                             .OrderByDescending(f => f).Skip(400))
                    File.Delete(old);
            }
            catch (Exception e) { GD.PushWarning($"replay cap: {e.Message}"); }
        }

        // a slowed run is a different, easier task: it is kept in the history (it is still
        // practice worth seeing) but it can neither BE a record nor be measured against one
        _newBest = summary.AtFullRate
            && (_prevBest is null
                || summary.Accuracy > _prevBest.Accuracy
                || (summary.Accuracy == _prevBest.Accuracy && summary.Score > _prevBest.Score));
    }

    /// <summary>Fold ONE run into the menu's best-stats table — the same arithmetic LoadBests
    /// does over the whole history, for a single new line. Endless laps use this instead of
    /// re-reading and re-folding the entire file between every loop.</summary>
    private void MergeBest(RunSummary run)
    {
        if (!_bests.TryGetValue(run.ChartKey, out BestStats? b)) _bests[run.ChartKey] = b = new BestStats();
        b.Plays++;
        if (DateTime.TryParse(run.PlayedAt, null, System.Globalization.DateTimeStyles.RoundtripKind,
                out DateTime playedAt) && playedAt > b.LastPlayed)
            b.LastPlayed = playedAt;
        // "you played this" counts every attempt — the played marker and the recent sort are a
        // record of the evening, practice included. "Your record" does not: a 0.75× pass is an
        // easier chart, so it may no more own the list's best accuracy, cool% or combo than it
        // may own the personal best. Only the FC line was gated before, so the three numbers
        // beside it disagreed with it about what counted.
        if (!run.AtFullRate) return;
        if (run.MaxCombo > b.BestCombo) b.BestCombo = run.MaxCombo;
        // a no-miss clear is a permanent fact about the pairing, not about the best run:
        // once it has happened it stays true even if every later attempt drops notes
        b.FullCombo |= run.TotalJudged > 0 && run.MaxCombo == run.TotalJudged;
        if (run.Accuracy >= b.BestAcc)
        {
            b.BestAcc = run.Accuracy;
            b.BestCoolPct = run.TotalJudged > 0 ? (double)run.Cool / run.TotalJudged : 0;
        }
    }

    private static string Sanitize(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Replace(' ', '_');
    }

    // ---------------------------------------------------------------- wizard

    private State _wizardReturn = State.Menu;   // where Esc/save exits to (Settings or menu)

    // ---- kid results: same ScoreState, read as a reward instead of an error report ----

    private Texture2D? _kidStar;
    private int _kidStarTotal = -1;   // cached: the draw runs every frame, the source is a file

    /// <summary>Where one profile's settings file lives — "tom" keeps the original path so his
    /// existing file is untouched, everyone else is suffixed. (The stars doc that used to sit
    /// here belongs to StarsFor, which the partial-class split moved to Main.Results.cs.)</summary>
    private static string ProfileSettingsPath(string id) => ProjectSettings.GlobalizePath(
        id == "tom" ? "user://o2tom_settings.json" : $"user://o2tom_settings_{id}.json");

    /// <summary>Cached per-profile widths — the picker redraws every frame and each non-active
    /// card used to re-read and re-deserialise that profile's settings file every one of them.
    /// Same cache-and-invalidate shape as _duoRecord.</summary>
    private readonly Dictionary<string, (int keys, int duoP2Keys)> _profileKeys = new();

    private (int keys, int duoP2Keys) ProfileKeys(string id)
    {
        if (id == Settings.ActiveProfile)
            return (_settings.Keys, Math.Clamp(_settings.DuoPlayer2Keys, 3, 7));
        if (_profileKeys.TryGetValue(id, out (int keys, int duoP2Keys) hit)) return hit;
        var value = (keys: id == "mia" ? 3 : 7, duoP2Keys: 3);
        try
        {
            string path = ProfileSettingsPath(id);
            if (File.Exists(path))
            {
                Settings s = System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))
                    ?? new Settings();
                if (s.KeyCount > 0) value.keys = Math.Clamp(s.KeyCount, 3, 7);
                value.duoP2Keys = Math.Clamp(s.DuoPlayer2Keys, 3, 7);
            }
        }
        catch { /* a profile we cannot read just shows its default */ }
        return _profileKeys[id] = value;
    }

    /// <summary>The key count a profile plays at, read without switching to it — so the picker
    /// can show each player how wide their layout currently is.</summary>
    private int KeysForProfile(string id) => ProfileKeys(id).keys;

    /// <summary>The key count a profile's PLAYER 2 uses (numpad), read without switching to it.</summary>
    private int DuoP2KeysForProfile(string id) => ProfileKeys(id).duoP2Keys;

    /// <summary>
    /// Write a key count into a profile without switching to it. Deliberately NOT routed through
    /// Settings.Save(): that always rewrites the machine-wide library/calibration file from the
    /// object it is called on, so nudging a profile that has no settings file yet would push an
    /// empty songDirs over the family's library, and the calibration guard would be evaluated as
    /// the wrong player. This writes that profile's own file and nothing else.
    /// </summary>
    private void SetKeysForProfile(string id, int keys)
    {
        if (id == Settings.ActiveProfile) { _settings.KeyCount = keys; SaveSettings(); return; }
        // the same rule SaveSettings has had all along, which this path was quietly outside of:
        // a photo tour or a self-test presses keys nobody chose, and must not leave a width
        // behind in the family's files. The in-memory cache still moves, so the screen under
        // test behaves exactly as it does for a real player.
        if (_tourActive) { _profileKeys[id] = (keys, ProfileKeys(id).duoP2Keys); return; }
        try
        {
            string path = ProfileSettingsPath(id);
            // ReadProfileFile, not a bare File.Exists→CreateFor: an absent file can be Load's
            // quarantine state (good .bak beside it), and writing factory defaults here would
            // mask the backup forever — this key nudge used to be able to erase Mia's
            // favourites, theme and presets while a one-line rescue sat on disk.
            Settings s = Settings.ReadProfileFile(id, path);
            s.KeyCount = keys;
            // atomic write beside then swap; the tmp name is per-process because the harness
            // and a live game can write beside the same file at the same time
            string tmp = $"{path}.{System.Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(s,
                new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
                }));
            File.Move(tmp, path, overwrite: true);
            _profileKeys[id] = (keys, Math.Clamp(s.DuoPlayer2Keys, 3, 7));
        }
        catch (Exception e) { GD.PushWarning($"key count write failed for {id}: {e.Message}"); }
    }

    // ---------------------------------------------------------------- options

    private int _optionsRow;
    private static readonly string[] OptionRows =
        { "Keys", "Judge mode", "Gauge mode", "Hi-speed", "Lane width", "Master volume", "Audio offset", "Endless mode", "Autoplay", "Genre filter", "Offset wizard" };

    /// <summary>
    /// Mia's settings screen, in her words. Four of the same rows, relabelled — not a new setting
    /// between them. It is also where the denylist gets its teeth: the F1 screen was handing her
    /// back every switch the menu blocks (Gauge mode two presses from "practice" to a gauge she
    /// can FAIL on, plus Judge/Endless/Autoplay), because OptionAdjust had no profile guard at all.
    /// </summary>
    private static readonly string[] KidOptionRows =
        { "How many keys", "How fast the notes fall", "How wide the lanes are", "How loud" };

    /// <summary>The 2-player profile's list: the same rows minus the two a race ignores.
    /// DuoSession always builds its sides on the PRACTICE gauge (a party mode nobody may be
    /// knocked out of early — DuoSession.cs), and _endless is only read by the solo branch of
    /// the tick. Both rows moved on this screen and changed nothing whatsoever about a race,
    /// which is the same fault as a dead Theme Studio slider: offering a switch that is not
    /// wired to anything is worse than not offering it.</summary>
    private static readonly string[] DuoOptionRows =
        { "Keys", "Judge mode", "Hi-speed", "Lane width", "Master volume", "Audio offset",
            "Autoplay", "Genre filter", "Offset wizard" };

    // ---------------------------------------------------------------- stats

    private StatsAggregate? _stats;
    /// <summary>How many chart rows the table shows at once.</summary>
    private const int StatsChartRows = 8;
    /// <summary>First chart row drawn. Without it the ninth-best chart onward was unreachable by
    /// any input at all — the key handler took Escape and T, and nothing else.</summary>
    private int _statsScroll;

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
        // click zones are rebuilt from scratch every frame, by the code that draws them: an
        // overlay's zones therefore land AFTER the screen underneath, and the reverse dispatch
        // scan gives them priority — which is what makes a modal modal
        _zones.Clear();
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

        // one cursor decision per frame, from the zones this frame actually drew — the pointer
        // stayed a plain arrow over every button in the game
        bool overSomething = false;
        for (int i = _zones.Count - 1; i >= 0 && !overSomething; i--)
            overSomething = _zones[i].pointer && _zones[i].rect.HasPoint(_mouse);
        Input.SetDefaultCursorShape(overSomething ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow);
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

    /// <summary>
    /// A key row whose hints are also CLICKABLE. Results and pause cards are read from across a
    /// sofa and their hints look like buttons; the keyboard shortcut stays exactly what it was.
    /// </summary>
    /// <summary>Scratch buffer so a per-hint draw/measure never allocates — the pause card runs
    /// at the in-song frame rate.</summary>
    private readonly (string key, string label)[] _oneHint = new (string, string)[1];

    private float HintWidth(string key, string label)
    {
        _oneHint[0] = (key, label);
        return UiKit.KeyRowWidth(_font, _oneHint);
    }

    private void ActionRow(Vector2 pos, (string key, string label, Action act)[] items)
    {
        float x = pos.X;
        foreach ((string key, string label, Action act) in items)
        {
            float w = HintWidth(key, label);
            UiKit.KeyRow(this, _font, new Vector2(x, pos.Y), _oneHint);   // still (key, label)
            var hit = new Rect2(x - 6, pos.Y - 16, w + 12, 26);
            Zone(hit, act);
            if (Hovering(hit)) UiKit.Hairline(this, x, pos.Y + 4, w, 0.8f);
            x += w + 24;
        }
    }

    private void CentredActionRow(float y, (string key, string label, Action act)[] items)
    {
        float total = 0;
        foreach ((string key, string label, Action _) in items) total += HintWidth(key, label) + 24;
        ActionRow(new Vector2(MathF.Round((_w - Math.Max(0, total - 24)) / 2), y), items);
    }

    /// <summary>Centre a key row under a centred title instead of hanging it off a guessed x.</summary>
    private void CentredKeyRow(float y, params (string key, string label)[] hints) =>
        UiKit.KeyRow(this, _font, new Vector2((_w - UiKit.KeyRowWidth(_font, hints)) / 2, y), hints);

    // The pause card redraws at the IN-SONG frame rate (Paused is still State.Playing, so the
    // countdown can resume cleanly) — every one of these used to be a fresh array, and the
    // volume line two fresh strings, a thousand times a second.
    // The rows that DO something are action rows: built once (they close over this instance),
    // drawn and hit-tested from the same array, so the card can never offer an action the click
    // does not perform.
    private (string key, string label, Action act)[]? _pauseActions, _confirmActions;
    private static readonly (string, string)[] PauseHints2 =
        { ("[ ]", "combo style"), ("−=", "speed"), (", .", "practice rate") };
    private static readonly (string, string)[] DuoPauseHints =
        { ("numpad −+", "P2 speed") };

    private (string key, string label, Action act)[] PauseActions() => _pauseActions ??= new[]
    {
        ("Ctrl", "resume", (Action)(() => { _pause = PauseState.Countdown; _countdownLeft = 3.0; })),
        ("R", "restart", () => _pause = PauseState.ConfirmRestart),
        ("Enter", "end song", FinishSession),
        ("Esc", "menu", AbortToMenu),
    };

    private (string key, string label, Action act)[] ConfirmActions() => _confirmActions ??= new[]
    {
        ("Enter", "confirm", (Action)RestartSession),
        ("R", "cancel", () => _pause = PauseState.Paused),
        ("Esc", "back", () => _pause = PauseState.Paused),
    };
    private static readonly string[] VolumeBars =
        Enumerable.Range(0, 11).Select(f => new string('▮', f) + new string('▯', 10 - f)).ToArray();

    private void DrawPauseOverlay()
    {
        if (_pause == PauseState.None) return;
        // the countdown veil fades over the last second, so the incoming pattern can be read
        // while it is still rather than appearing and starting to move on the same frame
        float veilA = _pause == PauseState.Countdown
            ? 0.72f * Math.Clamp((float)_countdownLeft, 0f, 1f) : 0.72f;
        DrawRect(new Rect2(0, 0, _w, _h), UiTokens.Void with { A = veilA });
        float midY = _h * 0.42f;

        // ---- ready gate: one plate per player, lit by that player's own keys ----
        if (_pause == PauseState.Ready)
        {
            Font rd = UiTokens.Data_;
            const float plateW = 300, plateH = 66, plateGap = 40;
            float px = MathF.Round((_w - (plateW * 2 + plateGap)) / 2f);
            float py = midY - plateH / 2;
            for (int i = 0; i < 2; i++)
            {
                bool ready = i == 0 ? _readyP1 : _readyP2;
                bool pink = i == 1;
                Color accent = pink ? UiTokens.Pink : UiTokens.Signal;
                float bx = px + i * (plateW + plateGap);
                DrawRect(new Rect2(bx, py, plateW, plateH), ready ? accent with { A = 0.22f } : UiTokens.Raise);
                DrawRect(new Rect2(bx, py + plateH - 3, plateW, 3), ready ? accent : UiTokens.Rule);
                DrawString(UiTokens.Display, new Vector2(bx, py + 28), pink ? "MIA" : "TOM",
                    HorizontalAlignment.Center, (int)plateW, 20, ready ? accent : UiTokens.MutedFor);
                string keys = i == 0
                    ? KeyList(LayoutFor(_settings.Keys))
                    : "NUMPAD " + KeyList(DuoRightKeysFor(_settings.DuoPlayer2Keys));
                DrawString(rd, new Vector2(bx, py + 50), keys, HorizontalAlignment.Center,
                    (int)plateW, UiTokens.Micro, ready ? UiTokens.Text : UiTokens.MutedFor);
            }
            DrawString(rd, new Vector2(0, py + plateH + 30), "PRESS ANY OF YOUR OWN KEYS",
                HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.MutedFor);
            CentredKeyRow(py + plateH + 56, ("Esc", "back"));
            return;
        }
        if (_pause == PauseState.Countdown)
        {
            DrawString(UiTokens.Display, new Vector2(0, midY), $"{(int)Math.Ceiling(_countdownLeft)}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Hero, UiTokens.Text);
            // the keys they are ABOUT TO PLAY — this card exists for nothing else, and it used to
            // print two frozen arrays whatever width either of them had chosen
            string sub = _duo is not null
                ? $"TOM: {LayoutText(_raceP1Keys)}  ·  MIA: NUMPAD {NumpadText(_raceP2Keys)}"
                : "resuming";
            UiTokens.MicroLabel(this, new Vector2(0, midY + 32), sub, HorizontalAlignment.Center, (int)_w);
            return;
        }
        bool confirm = _pause == PauseState.ConfirmRestart;
        DrawString(UiTokens.Display, new Vector2(0, midY), confirm ? "RESTART?" : "PAUSED",
            HorizontalAlignment.Center, (int)_w, UiTokens.JudgementSize, UiTokens.Text);
        if (confirm)
        {
            CentredActionRow(midY + 40, ConfirmActions());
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
                $"↑  {VolumeBars[Math.Clamp(filled, 0, 10)]}  ↓   {_settings.MasterVolume:P0}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Body, UiTokens.Text);
            UiKit.Hairline(this, _w * 0.34f, vy + 40, _w * 0.32f, 0.5f);

            CentredActionRow(midY + 88, PauseActions());
            CentredKeyRow(midY + 112, PauseHints2);
            if (_duo is not null) CentredKeyRow(midY + 136, DuoPauseHints);
            // the loop is bound HERE and nowhere else, so this row is the only place it can be
            // discovered — it names the next press, not the feature
            else CentredKeyRow(midY + 136, _loopFrom < 0
                ? new[] { ("L", "loop from here") }
                : _loopTo < 0
                    ? new[] { ("L", $"loop end (start {TimeLabel(_loopFrom)})"), ("Shift+L", "clear") }
                    : new[] { ("L", "new loop start"), ("Shift+L", "clear the loop") });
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

    /// <summary>Windowed self-test (--autotest / --autotest-ojn): autoplay ~20 s, then quit.</summary>
    private double _autotestTimer = -1;
    private bool _autotestOjn;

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
