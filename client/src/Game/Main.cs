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
        // the profile we are LEAVING was answered from _settings, never cached — and the one we
        // are joining must not be answered from a stale file read
        _profileKeys.Remove(Settings.ActiveProfile);
        Settings.ActiveProfile = profile.ToLowerInvariant();
        _profileKeys.Remove(Settings.ActiveProfile);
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
        // Tom sorts A-Z; anyone else starts on the EASIEST chart in the pack, because the tab
        // they land on says EASY and an alphabetical first row is whatever level it happens to be
        _sortDesc = false;
        _sortMode = Settings.ActiveProfile == "tom" ? 0 : Math.Max(0, Array.IndexOf(SortNames, "level"));
        _menuIndex = 0;
        _kidStarTotal = -1;
        InvalidateDuoHistory();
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
                // name the keys, not just the count: growing a width MOVES the hands
                Flash($"{Profiles[_profileSel].label}: {keys} KEYS — "
                    + (id == "mia" ? NumpadText(keys) : LayoutText(keys)));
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
        Zone(_settingsBtnRect, () => { StopPreview(); _state = State.Options; _optionsRow = 0; });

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
            _profileSel = Math.Max(0, Array.FindIndex(Profiles, e => e.id == Settings.ActiveProfile));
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
            // the player you are currently signed in as gets a "you" tick
            if (id == Settings.ActiveProfile && _profileChosen)
                DrawString(data, new Vector2(cx, y0 + 20), "CURRENT", HorizontalAlignment.Center,
                    (int)cardW, UiTokens.Micro, accent);
            // the duo card states the REAL routing (player 2 is on the numpad, never J K L)
            // the duo card reads the DUO profile's own widths — opened from Mia's profile it used
            // to advertise HER 3 keys as the grown-up's layout
            string[] blurb = (duo
                ? new[] { "grown-up: " + LayoutText(KeysForProfile("duo")),
                    "you: NUMPAD " + NumpadText(DuoP2KeysForProfile("duo")), DuoRecordLine() }
                : mia ? new[] { "unicorns · gentle · never lose", $"{KeysForProfile(id)} keys · arrows to change" }
                : new[] { "rgb · full stats", $"{KeysForProfile(id)} keys · arrows to change" })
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

    // what each side actually played — recorded where the charts are built, so no screen has to
    // guess it back from a setting
    private int _raceP1Keys = JudgeEngine.Columns, _raceP2Keys = DuoChart.Lanes;
    private int _raceP1Level, _raceP2Level;

    // ---- duo level screen: pick a difficulty per player before the match starts ----
    private bool _duoLevelOpen;
    private int _duoLevelSide;            // 0 = player 1's box, 1 = player 2's box
    private int _duoLevelField;           // 0 = difficulty, 1 = key count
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

    /// <summary>Open the per-player level boxes for a duo match, seeded from the song's own level.</summary>
    private void OpenDuoLevels(DiffSlot slot)
    {
        _duoPendingSlot = slot;
        _duoLevelOpen = true;
        _duoLevelSide = 0;
        _duoLevelsUnavailable = slot.Level <= 0;
        _duoLevelField = _duoLevelsUnavailable ? 1 : 0;   // nothing to edit on the difficulty row
        int songLevel = (int)Math.Clamp(Math.Round(slot.Level), 1, 60);
        // re-seed per SONG: player 1 back to "as written", player 2 clamped into range
        if (_duoLevelSeededFor != slot.ChartKey && !_duoLevelsUnavailable)
        {
            _duoLevelSeededFor = slot.ChartKey;
            _settings.DuoChartLevel1 = songLevel;
            _settings.DuoChartLevel2 = Math.Clamp(_settings.DuoChartLevel2, 1, songLevel);
        }
        if (_settings.DuoChartLevel1 < 0) _settings.DuoChartLevel1 = songLevel;
        if (_settings.DuoChartLevel2 < 1) _settings.DuoChartLevel2 = 3;
        _duoLevelSnapshot = (_settings.DuoChartLevel1, _settings.DuoChartLevel2,
            _settings.KeyCount, _settings.DuoPlayer2Keys);
    }

    /// <summary>Move between one box's two fields; off the ends the arrows swap player.</summary>
    private void DuoLevelMoveField(int dir, bool swapSides)
    {
        if (_duoLevelsUnavailable) { _duoLevelField = 1; return; }   // keys is the only live field
        int target = dir > 0 ? 1 : 0;
        if (swapSides && _duoLevelField == target) _duoLevelSide = 1 - _duoLevelSide;
        _duoLevelField = target;
    }

    /// <summary>Change the selected box's selected field.</summary>
    private void DuoLevelAdjust(int dir)
    {
        if (_duoLevelField == 1 || _duoLevelsUnavailable)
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
                // back means back: undo every arrow press, including the profile-wide key count
                (_settings.DuoChartLevel1, _settings.DuoChartLevel2, _settings.KeyCount,
                    _settings.DuoPlayer2Keys) = _duoLevelSnapshot;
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
        ZoneBlocker();   // a modal: the song list underneath must not take clicks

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
            bool onLevel = sel && _duoLevelField == 0;
            bool onKeys = sel && _duoLevelField == 1;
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
        Zone(rect, () => { _duoLevelSide = side; _duoLevelField = field; });
        const float arrowW = 40f;
        var left = new Rect2(rect.Position.X, rect.Position.Y, arrowW, rect.Size.Y);
        var right = new Rect2(rect.End.X - arrowW, rect.Position.Y, arrowW, rect.Size.Y);
        Zone(left, () => { _duoLevelSide = side; _duoLevelField = field; DuoLevelAdjust(-1); });
        Zone(right, () => { _duoLevelSide = side; _duoLevelField = field; DuoLevelAdjust(+1); });
        float cy = rect.Position.Y + rect.Size.Y / 2 + 6;
        if (Hovering(left))
            DrawString(UiTokens.Data_, new Vector2(left.Position.X + 10, cy), "◄",
                HorizontalAlignment.Left, -1, UiTokens.Body, accent);
        if (Hovering(right))
            DrawString(UiTokens.Data_, new Vector2(right.End.X - 20, cy), "►",
                HorizontalAlignment.Left, -1, UiTokens.Body, accent);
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
    /// <summary>The race history itself, cached for the same reason: the RESULTS screen redraws
    /// at 240 fps and used to re-read and re-deserialise the whole file on every frame.</summary>
    private List<DuoRunSummary>? _duoRaces;
    /// <summary>Everything the results screen derives from that history, computed once per
    /// (history, song) rather than per frame.</summary>
    private (string song, int p1Wins, int p2Wins, string last5, DuoRunSummary? songBest)? _duoTally;

    private List<DuoRunSummary> DuoRaces() => _duoRaces ??= LoadDuoRaces();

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
                _raceP1Level, _raceP2Level, _raceP1Keys, _raceP2Keys);
            Directory.CreateDirectory(Path.GetDirectoryName(DuoHistoryPath)!);
            File.AppendAllText(DuoHistoryPath, System.Text.Json.JsonSerializer.Serialize(race) + "\n");
            InvalidateDuoHistory();   // the card tally and the results tally are now stale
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

    private static string FavKey(SongEntry entry) => entry.FavouriteKey;

    /// <summary>Favourites as a SET: the row loop tests membership once per row per frame, and
    /// the persisted list is an O(n) scan.</summary>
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

    /// <summary>
    /// One wheel notch, routed by context. The wheel used to move the song list and nothing else,
    /// which left the stats charts past the eighth unreachable by ANY input.
    /// </summary>
    private void WheelScroll(int dir)
    {
        if (_studioOpen)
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
            case Key.F8:
                // the wizard writes the MACHINE calibration; for anyone but Tom the shared write
                // is dropped, so running it would throw the taps away and claim success
                if (Settings.ActiveProfile != "tom") { Flash("TOM SETS THIS UP"); return; }
                _wizardReturn = State.Menu; StartWizard(); return;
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
            // exactly the tabs this profile HAS — Mia's ←/→ used to cycle a fourth one full of
            // raw level numbers, one press from the tab her footer calls "easy"
            case Key.Left: _diffFilter = (_diffFilter + TabCount - 1) % TabCount; ResetPreviewDwell(); break;
            case Key.Right: _diffFilter = (_diffFilter + 1) % TabCount; ResetPreviewDwell(); break;
            case Key.F:
            {
                SongEntry entry = _filtered[_menuIndex];
                string fav = FavKey(entry);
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
            UiTokens.MicroLabel(this, new Vector2(margin, 72),
                $"{_filtered.Count} songs · press Enter to play");
        }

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
                if (DuoMode) OpenDuoLevels(pick); else Activate(pick);
            });
            if (selected)
            {
                DrawRect(row, Fade(UiTokens.Raise, alpha));
                DrawRect(new Rect2(margin, top, 2, rowH), Fade(UiTokens.ProfileSignal, alpha));
            }
            else HoverFill(row);
            float titleY = top + 19, subY = top + 36;

            DiffSlot? slot = RowSlot(i);
            if (slot is null) continue;
            if (_favKeys.Contains(FavKey(entry)))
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

        // ---- custom-level input (C on an O2Jam song) ----
        if (_customMode)
        {
            const float cw = 320, ch = 88;
            float cx = MathF.Round((_w - cw) / 2), cy = MathF.Round(_h * 0.35f);
            // a modal is modal: clicking outside dismisses it, and nothing behind it takes the
            // click. The list underneath used to start a song with the box still armed.
            ZoneBlocker(() => _customMode = false);
            Zone(new Rect2(cx, cy, cw, ch), () => { });
            DrawRect(new Rect2(cx, cy, cw, ch), UiTokens.Raise);
            DrawRect(new Rect2(cx, cy, 2, ch), UiTokens.ProfileSignal);
            UiTokens.MicroLabel(this, new Vector2(cx + 16, cy + 24), "custom level 1–60");
            DrawString(data, new Vector2(cx + 16, cy + 52), $"Lv {_customInput}_", HorizontalAlignment.Left, -1,
                UiTokens.Section, UiTokens.Text);
            UiKit.KeyRow(this, data, new Vector2(cx + 16, cy + 74), CustomBoxHints);
        }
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
        ("O", "sort"), ("⇧O", "asc/desc"), ("Tab", "genre ±"), ("S", "similar"), ("−=", "custom level"),
        ("F", "fav"), ("V", "fav view"),
    };
    private static readonly (string, string)[] CustomBoxHints =
        { ("Enter", "generate"), ("Esc", "cancel") };

    private (string, string)[]? _footerModes;
    private string _footerModesFor = "";

    /// <summary>The mode row, rebuilt only when the two live captions change.</summary>
    private (string, string)[] FooterModes()
    {
        string modes = $"{_settings.JudgeMode}|{_settings.GaugeMode}";
        if (_footerModes is not null && _footerModesFor == modes) return _footerModes;
        _footerModesFor = modes;
        return _footerModes = new[]
        {
            ("A", "autoplay"), ("E", "endless"), ("B", $"judge {_settings.JudgeMode}"),
            ("G", $"gauge {_settings.GaugeMode}"), ("T", "stats"), ("P", "switch player"),
            ("F1", "settings"), ("F2", "studio"), ("F5", "rescan"), ("Esc", "quit"),
        };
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
            case 2: p.ComboOpacity = Math.Clamp(0.10 + frac * 0.90, 0.10, 1.0); break;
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
                    2 => (float)((p.ComboOpacity - 0.10) / 0.90),
                    3 => (float)((p.ComboY + 300) / 600),
                    4 => (float)((p.JudgeY + 300) / 600),
                    5 => (float)((p.JudgeScale - 0.5) / 1.5),
                    _ => (float)((p.HudScale - 0.7) / 0.9),
                };
                // track starts past the longest label and keeps only the value column on the
                // right — 116 px of travel instead of a toy-like 56
                var track = new Rect2(cx + 140, ry + 4, cw - 140 - 56, rowH - 8);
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
        // the baseline is per WIDTH: a 3-key fold is a far easier chart than its 7-key original,
        // and pooling them let one narrow run own the personal best for good
        try { _prevBest = PlayHistory.PreviousBest(HistoryPath, RunSummary.KeyOf(title, difficulty, _runKeys)); }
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

                // (F3/F4 are gone, and so are the two settings they wrote: nothing that shapes a
                // race had read them since the pre-match level screen took over — they flashed a
                // confirmation and changed nothing at all. Difficulty and key width are set on
                // that screen, per player, before the match starts.)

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
                _session.Score, _session.Recorder, fileName, _runKeys);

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

    // the results footers, built once: the same array is drawn and hit-tested, so what the screen
    // offers and what a click does cannot drift apart
    private (string key, string label, Action act)[]? _resultsActions, _duoResultsActions;

    private void PlayCurrentAgain() { if (_currentSlot is not null) Activate(_currentSlot); }

    private (string key, string label, Action act)[] ResultsActions() => _resultsActions ??= new[]
    {
        ("R", "retry", (Action)PlayCurrentAgain), ("Esc", "menu", ResultsToMenu),
    };

    private (string key, string label, Action act)[] DuoResultsActions() => _duoResultsActions ??= new[]
    {
        ("R", "rematch", (Action)PlayCurrentAgain), ("Esc", "song list", ResultsToMenu),
    };

    /// <summary>Leave the results screen for the song list, releasing everything the run held.
    /// One method so the Esc key and the clickable "menu" action can never diverge.</summary>
    private void ResultsToMenu()
    {
        FreeKeysoundBank();
        _keysoundPlayable = null;
        _session = null;
        _duo = null;     // two whole engines + charts + a freed audio context otherwise
        _state = State.Menu;
    }

    private void ResultsInput(InputEventKey key)
    {
        if (!key.Pressed) return;
        switch (key.Keycode)
        {
            case Key.Escape:
                ResultsToMenu();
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
        // the same epsilon DuoRunSummary.Build records the winner with, so the headline and the
        // running tally can never disagree about whether this race was level
        bool draw = Math.Abs(la - ra) <= DuoRunSummary.DrawEpsilon;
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
        // the song, and the terms each side actually raced on — why the raw scores differ.
        // These are the four values BuildDuoCharts used, not two settings flags nothing reads.
        string LvlOf(int lvl) => lvl > 0 ? $" Lv{lvl}" : "";
        DrawString(data, new Vector2(0, _h * 0.24f + 56),
            $"{_currentSlot?.SongTitle ?? "2-player"}  ·  {sides[0].name} {_raceP1Keys}K{LvlOf(_raceP1Level)}"
            + $" ({_duo.NotesOf(0).Count} notes)  vs  {sides[1].name} {_raceP2Keys}K{LvlOf(_raceP2Level)}"
            + $" ({_duo.NotesOf(1).Count} notes)",
            HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);
        if (_raceP1Level > 0 && _raceP2Level > 0 && _raceP1Level != _raceP2Level)
            DrawString(data, new Vector2(0, _h * 0.24f + 74),
                "different difficulties — accuracy, not notes, decides",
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

        // the running record — without it a race is forgotten the moment this screen closes.
        // Derived ONCE per (history, song): this screen redraws at 240 fps and the history grows
        // with every race the family plays.
        string song = _currentSlot?.SongTitle ?? "";
        if (_duoTally is not { } tally || tally.song != song)
        {
            List<DuoRunSummary> all = DuoRaces();
            _duoTally = tally = (song,
                all.Count(r => r.Winner == r.P1Name),
                all.Count(r => r.Winner == r.P2Name),
                string.Join(" ", all.TakeLast(5).Select(r => r.Winner.Length == 0 ? "–" : r.Winner[..1])),
                all.Where(r => r.Title == song).OrderByDescending(r => r.P2Accuracy).FirstOrDefault());
        }
        if (DuoRaces().Count > 0)
        {
            float hy = y0 + 234;
            DrawString(data, new Vector2(0, hy),
                $"{sides[0].name} {tally.p1Wins} — {tally.p2Wins} {sides[1].name}  ·  last 5: {tally.last5}",
                HorizontalAlignment.Center, (int)_w, UiTokens.Data, UiTokens.Muted);

            if (tally.songBest is { } best)
                DrawString(data, new Vector2(0, hy + 20),
                    $"{best.P2Name} best on this song: {best.P2Accuracy * 100:F1}%"
                    + (best.HandicapKnown ? $" (level {best.P2Level}, {best.P2Keys}K)" : ""),
                    HorizontalAlignment.Center, (int)_w, UiTokens.Micro, UiTokens.Muted);
        }

        ActionRow(new Vector2(64, _h - 40), DuoResultsActions());
    }

    private float[]? _resultsCurve;
    /// <summary>Identity of the session the cached curve was built for — never dereferenced.</summary>
    private GameSession? _resultsCurveFor;

    /// <summary>Height of the results density/error band. Named because the scatter marks are
    /// pre-resolved against it.</summary>
    private const float ResultsWaveH = 112;

    /// <summary>
    /// Everything DrawResults derives from a finished run. The screen is a frozen report — none of
    /// this changes once the ~1 s entry sequence ends — yet at the menu cap it re-walked every
    /// judgement three times, re-allocated the tier and score strings, and re-computed up to
    /// 4,000 scatter marks EVERY FRAME. Built under the same ReferenceEquals guard the density
    /// curve already used.
    /// </summary>
    private sealed class ResultsDerived
    {
        public double Accuracy;
        public string Acc = "", Grade = "";
        public float AccW;
        public int Early, Late;
        public int[] ColTotal = new int[JudgeEngine.Columns];
        public int[] ColOk = new int[JudgeEngine.Columns];
        /// <summary>x as a fraction of the band, y as an offset from its centre line.</summary>
        public (float xFrac, float dy, int tier, bool pinTop)[] Marks =
            Array.Empty<(float, float, int, bool)>();
        public string[] TierLabels = Array.Empty<string>();
        public string[] TierCounts = Array.Empty<string>();
        public (string label, string value)[] ScoreRows = Array.Empty<(string, string)>();
    }

    private ResultsDerived? _resultsDerived;

    private static ResultsDerived BuildResultsDerived(ScoreState s, HitRecorder r, double lastNoteMs)
    {
        var d = new ResultsDerived();
        d.Accuracy = s.TotalJudged > 0
            ? (s.CountOf(JudgementTier.Cool) + s.CountOf(JudgementTier.Good) * 0.5) / s.TotalJudged : 0;
        d.Acc = $"{d.Accuracy:P2}";
        d.Grade = GradeScale.ForAccuracy(d.Accuracy);
        d.AccW = UiTokens.Display.GetStringSize(d.Acc, HorizontalAlignment.Left, -1, UiTokens.Hero).X;

        foreach (double delta in r.Deltas) { if (delta < 0) d.Early++; else if (delta > 0) d.Late++; }
        foreach (HitRecord rec in r.Records)
        {
            if (rec.Col < 0 || rec.Col >= JudgeEngine.Columns) continue;
            d.ColTotal[rec.Col]++;
            if (TierIndex(rec.Tier) <= 1) d.ColOk[rec.Col]++;
        }

        double length = Math.Max(1, lastNoteMs);
        int stride = Math.Max(1, r.Records.Count / 4000);
        var marks = new List<(float, float, int, bool)>(r.Records.Count / stride + 1);
        for (int i = 0; i < r.Records.Count; i += stride)
        {
            HitRecord rec = r.Records[i];
            int tier = TierIndex(rec.Tier);
            bool pinTop = tier == 3 || rec.DeltaMs is null;   // a miss has no error to plot
            marks.Add(((float)Math.Clamp(rec.NoteT / length, 0, 1),
                pinTop ? 0f : (float)(Math.Clamp(rec.DeltaMs!.Value, -120, 120) / 120.0) * (ResultsWaveH / 2 - 2),
                tier, pinTop));
        }
        d.Marks = marks.ToArray();

        JudgementTier[] tiers = Enum.GetValues<JudgementTier>();
        d.TierLabels = tiers.Select(t => t.ToString().ToUpperInvariant()).ToArray();
        d.TierCounts = tiers.Select(t => $"{s.CountOf(t)}").ToArray();
        d.ScoreRows = new[] { ("SCORE", $"{s.Score}"), ("MAX COMBO", $"{s.MaxCombo}"), ("JAM", $"×{s.JamCount}") };
        return d;
    }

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
            _resultsDerived = BuildResultsDerived(s, r, _session.LastNoteTimeMs);
        }
        ResultsDerived d = _resultsDerived ??= BuildResultsDerived(s, r, _session.LastNoteTimeMs);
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
        double acc = d.Accuracy;
        const float heroY = 152;
        DrawString(data, new Vector2(margin, heroY), "ACCURACY", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a0));
        DrawString(disp, new Vector2(margin, heroY + 60), d.Acc, HorizontalAlignment.Left, -1,
            UiTokens.Hero, Fade(UiTokens.Text, a0));
        DrawString(disp, new Vector2(margin + d.AccW + 24, heroY + 60), d.Grade,
            HorizontalAlignment.Left, -1, UiTokens.Section, Fade(UiTokens.Text, a0));

        // ---- density waveform with error deltas overlaid (§3: the hero of this screen) ----
        float wy = heroY + 96;
        const float wh = ResultsWaveH;
        if (_resultsCurve is { Length: > 0 })
        {
            DrawString(data, new Vector2(margin, wy), "DENSITY · HIT ERROR ±120 MS", HorizontalAlignment.Left,
                -1, UiTokens.Micro, Fade(UiTokens.Muted, a1));
            var wrect = new Rect2(margin, wy + 8, heroW, wh);
            UiKit.Waveform(this, wrect, _resultsCurve, 0f, unplayed: Fade(UiTokens.Muted with { A = 0.35f }, a1));
            UiKit.Hairline(this, margin, wy + 8 + wh / 2, heroW, 0.8f * a1);
            // a straight walk of pre-resolved marks: no clamping, no casting, no re-deriving the
            // same 4,000 positions on every one of 240 frames a second
            float centreY = wrect.Position.Y + wh / 2;
            foreach ((float xFrac, float dy, int tier, bool pinTop) in d.Marks)
                DrawRect(new Rect2(margin + xFrac * (heroW - 2),
                        pinTop ? wrect.Position.Y : centreY + dy - 1, 2, 2),
                    Fade(UiTokens.Judge[tier], a1));
        }

        // ---- EARLY/LATE distribution + mean/σ ----
        float ey = wy + 8 + wh + 40;
        int early = d.Early, late = d.Late;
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
        for (int tier = 0; tier < d.TierLabels.Length; tier++)
        {
            ry += 28;
            DrawString(data, new Vector2(rightX, ry), d.TierLabels[tier],
                HorizontalAlignment.Left, -1, UiTokens.Data, Fade(UiTokens.Judge[tier], a2));
            DrawString(data, new Vector2(rightX, ry), d.TierCounts[tier], HorizontalAlignment.Right,
                (int)rightW, UiTokens.Body, Fade(UiTokens.Text, a2));
            UiKit.Hairline(this, rightX, ry + 8, rightW, 0.8f * a2);
        }
        ry += 44;
        foreach ((string label, string value) in d.ScoreRows)
        {
            DrawString(data, new Vector2(rightX, ry), label, HorizontalAlignment.Left, -1, UiTokens.Micro,
                Fade(UiTokens.Muted, a2));
            DrawString(data, new Vector2(rightX, ry), value, HorizontalAlignment.Right, (int)rightW,
                UiTokens.Section, Fade(UiTokens.Text, a2));
            ry += 32;
        }

        // ---- per-column accuracy: one label+bar+value row per lane THIS RUN USED ----
        ry += 16;
        DrawString(data, new Vector2(rightX, ry), "PER COLUMN", HorizontalAlignment.Left, -1, UiTokens.Micro,
            Fade(UiTokens.Muted, a3));
        int[] colTotal = d.ColTotal, colOk = d.ColOk;   // counted once with the rest of the report
        // labels from the WIDTH that was played: a 4-key run used to be labelled S D F SPC —
        // keys the player never pressed — with three rows reading "—" forever
        int runKeys = Math.Clamp(_runKeys, 3, JudgeEngine.Columns);
        string[] colLabels = KeyLayout.LabelsFor(runKeys);
        for (int col = 0; col < runKeys; col++)
        {
            ry += 20;
            double colAcc = colTotal[col] > 0 ? (double)colOk[col] / colTotal[col] : 0;
            DrawString(data, new Vector2(rightX, ry), colLabels[col].ToUpperInvariant(),
                HorizontalAlignment.Left, -1,
                UiTokens.Micro, Fade(UiTokens.Muted, a3));
            float barW = rightW - 40 - 56;
            DrawRect(new Rect2(rightX + 40, ry - 7, barW * (float)colAcc, 6),
                Fade(UiTokens.Muted with { A = 0.55f }, a3));
            DrawString(data, new Vector2(rightX, ry), colTotal[col] > 0 ? $"{colAcc:P0}" : "—",
                HorizontalAlignment.Right, (int)rightW, UiTokens.Data, Fade(UiTokens.Text, a3));
        }

        ActionRow(new Vector2(margin, _h - 24), ResultsActions());
    }

    // ---- kid results: same ScoreState, read as a reward instead of an error report ----

    private Texture2D? _kidStar;
    private int _kidStarTotal = -1;   // cached: the draw runs at 240 fps, the source is a file

    /// <summary>Stars earned by one run: 1 at 60%, 2 at 80%, 3 at 95% accuracy.</summary>
    private static string ProfileSettingsPath(string id) => ProjectSettings.GlobalizePath(
        id == "tom" ? "user://o2tom_settings.json" : $"user://o2tom_settings_{id}.json");

    /// <summary>Cached per-profile widths — the picker redraws at 240 fps and each non-active
    /// card used to re-read and re-deserialise that profile's settings file every frame.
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
        try
        {
            string path = ProfileSettingsPath(id);
            Settings s = File.Exists(path)
                ? System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings()
                : new Settings();
            s.KeyCount = keys;
            // atomic write beside then swap, exactly like Settings.Save's own per-profile write
            string tmp = path + ".tmp";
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
        // ALL THREE slots, always: the ones still to win are what brings her back. At 0 stars the
        // middle of this screen used to be empty, and at 2 there was nothing to say a third existed.
        for (int i = 0; i < 3; i++)
        {
            bool earned = i < stars;
            float grow = earned
                ? Math.Clamp((Time.GetTicksMsec() - _resultsShownAt - 200f - i * 160f) / UiTokens.Base, 0f, 1f)
                : 1f;
            if (grow <= 0f) continue;
            float size = starSize * grow;
            float sx = _w / 2 - 3 * starSize / 2f + i * starSize + (starSize - size) / 2f;
            Color tint = earned ? UiTokens.Pink with { A = grow } : UiTokens.Pink with { A = 0.14f };
            if (_kidStar is not null)
                DrawTextureRect(_kidStar, new Rect2(sx, sy + (starSize - size) / 2f, size, size), false, tint);
            else
                DrawString(UiTokens.Display, new Vector2(sx, sy + size), "★", HorizontalAlignment.Left, -1,
                    (int)size, tint);
        }
        DrawString(data, new Vector2(0, sy + starSize + 28), $"{stars} of 3 stars",
            HorizontalAlignment.Center, (int)_w, UiTokens.Section, Fade(UiTokens.Text, a1));

        float ty = sy + starSize + 66;
        DrawString(data, new Vector2(0, ty), $"you hit {s.MaxCombo} in a row!", HorizontalAlignment.Center,
            (int)_w, UiTokens.Section, Fade(UiTokens.Text, a1));

        // exactly how close the next star is, in the only unit she has: good hits
        double next = stars >= 3 ? 0 : stars == 2 ? 0.95 : stars == 1 ? 0.80 : 0.60;
        if (next > 0 && s.TotalJudged > 0)
            DrawString(data, new Vector2(0, ty + 30),
                $"{Math.Max(1, Math.Ceiling((next - acc) * s.TotalJudged))} more good hits for the next star",
                HorizontalAlignment.Center, (int)_w, UiTokens.Body, Fade(UiTokens.MutedFor, a1));

        if (_kidStarTotal < 0)
        {
            try { _kidStarTotal = PlayHistory.LoadAll(HistoryPath).Sum(run => StarsFor(run.Accuracy)); }
            catch (Exception e) { GD.PushWarning($"star total: {e.Message}"); _kidStarTotal = 0; }
        }
        DrawString(data, new Vector2(0, ty + 66), $"{_kidStarTotal} stars collected",
            HorizontalAlignment.Center, (int)_w, UiTokens.Section, Fade(UiTokens.Text, a2));

        // "play again" is the point of this screen: a real button, not a 15px footer hint
        const float playW = 260, playH = 52;
        var play = new Rect2(MathF.Round((_w - playW) / 2), _h - 118, playW, playH);
        Zone(play, () => { if (_currentSlot is not null) Activate(_currentSlot); });
        DrawRect(play, UiTokens.Pink with { A = Hovering(play) ? 0.34f : 0.22f });
        DrawString(UiTokens.Display, new Vector2(play.Position.X, play.Position.Y + 35), "PLAY AGAIN",
            HorizontalAlignment.Center, (int)playW, 22, Fade(UiTokens.Pink, a2));

        var legend = new[] { ("Enter", "play again"), ("Esc", "pick a song") };
        UiKit.KeyRow(this, data, new Vector2((_w - UiKit.KeyRowWidth(data, legend)) / 2, _h - 40), legend);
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

    /// <summary>The row set this profile sees. Every row lookup goes through here, so the two
    /// lists can never drift out of step with the handlers.</summary>
    private static string[] ActiveOptionRows => Settings.IsMia ? KidOptionRows : OptionRows;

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
            case Key.Escape or Key.F1: SaveSettings(); _state = State.Menu; return;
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

    // ---------------------------------------------------------------- stats

    private StatsAggregate? _stats;
    /// <summary>How many chart rows the table shows at once.</summary>
    private const int StatsChartRows = 8;
    /// <summary>First chart row drawn. Without it the ninth-best chart onward was unreachable by
    /// any input at all — the key handler took Escape and T, and nothing else.</summary>
    private int _statsScroll;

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
        _statsScroll = Math.Clamp(_statsScroll, 0, Math.Max(0, s.Charts.Count - StatsChartRows));
        foreach (ChartAggregate chart in s.Charts.Skip(_statsScroll).Take(StatsChartRows))
        {
            y += 24;
            string name = chart.ChartKey.Length > 33 ? chart.ChartKey[..33] : chart.ChartKey;
            DrawString(data, new Vector2(margin, y),
                $"{name,-34} {chart.Runs,4}  {chart.BestAccuracy,7:P1}  {chart.LatestAccuracy,7:P1}  {chart.BestScore,10}",
                HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Text);
        }
        if (s.Charts.Count > StatsChartRows)
            DrawString(data, new Vector2(margin, y + 24),
                $"{_statsScroll + 1}–{Math.Min(s.Charts.Count, _statsScroll + StatsChartRows)} of {s.Charts.Count}",
                HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);

        // ---- right: per-column problem bars · density bands · accuracy trend ----
        float rx = MathF.Max(margin + 640, _w - 512);
        UiTokens.MicroLabel(this, new Vector2(rx, 176), "problem rate by column");
        double maxRate = Math.Max(0.15, s.Columns.Max(c => c.ProblemRate));
        const float colW = 48, colGap = 12, colH = 96, colBase = 296;
        // s.Keys is 0 when the aggregated runs span more than one width — column 0 is then S on
        // some runs and J on others, so the bars are still true but no key name is
        int statsKeys = s.Keys > 0 ? s.Keys : JudgeEngine.Columns;
        string[] statsLabels = KeyLayout.LabelsFor(statsKeys);
        for (int col = 0; col < statsKeys; col++)
        {
            ColumnAggregate c = s.Columns[col];
            float bx = rx + col * (colW + colGap);
            float bh = (float)(colH * c.ProblemRate / maxRate);
            DrawRect(new Rect2(bx, colBase - Math.Max(2, bh), colW, Math.Max(2, bh)), UiTokens.Muted with { A = 0.55f });
            DrawString(data, new Vector2(bx, colBase + 16),
                s.Keys > 0 ? statsLabels[col].ToUpperInvariant() : $"{col + 1}",
                HorizontalAlignment.Left, -1,
                UiTokens.Micro, UiTokens.Muted);
            DrawString(data, new Vector2(bx, colBase + 32), c.Total > 0 ? $"{c.ProblemRate:P0}" : "—",
                HorizontalAlignment.Left, -1, UiTokens.Data, UiTokens.Text);
            if (c.DeltaCount > 0)
                DrawString(data, new Vector2(bx, colBase + 48), $"{c.MeanMs:+0;-0}", HorizontalAlignment.Left, -1,
                    UiTokens.Micro, UiTokens.Muted);
        }

        float dy = colBase + 80;
        if (s.Keys == 0)
            DrawString(data, new Vector2(rx, dy - 12), "columns pooled across key widths — lane numbers, not keys",
                HorizontalAlignment.Left, -1, UiTokens.Micro, UiTokens.Muted);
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
        UiKit.KeyRow(this, data, new Vector2(margin, _h - 24), new[]
        {
            ("↑↓", "scroll"), ("Esc", "back"), ("T", "close"),
        });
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
        { ("[ ]", "combo style"), ("−=", "speed") };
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
