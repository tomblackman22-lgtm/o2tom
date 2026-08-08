using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace O2Tom.Game;

/// <summary>Which skin pack each visual component draws from ("" = the profile's base skin).</summary>
public sealed class ThemeMix
{
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("sidebar")] public string Sidebar { get; set; } = "";
    [JsonPropertyName("effects")] public string Effects { get; set; } = "";
    [JsonPropertyName("judgement")] public string Judgement { get; set; } = "";
    [JsonPropertyName("combo")] public string Combo { get; set; } = "";
    [JsonPropertyName("hud")] public string Hud { get; set; } = "";
    [JsonPropertyName("background")] public string Background { get; set; } = "";

    public bool Any() => Notes.Length + Sidebar.Length + Effects.Length + Judgement.Length
        + Combo.Length + Hud.Length + Background.Length > 0;

    public ThemeMix Clone() => new()
    {
        Notes = Notes, Sidebar = Sidebar, Effects = Effects, Judgement = Judgement,
        Combo = Combo, Hud = Hud, Background = Background,
    };
}

/// <summary>
/// A complete theme configuration for one context. The game keeps two: one for the
/// menu/dashboard screens and one for in-song — the Theme Studio edits whichever context
/// it was opened from.
/// </summary>
public sealed class ThemeProfile
{
    // fresh installs start on the RGB base pack (Tom's chosen default); saved settings
    // carry their own explicit value, so existing installs are untouched
    [JsonPropertyName("skin")] public string Skin { get; set; } = "rgb";
    [JsonPropertyName("mix")] public ThemeMix Mix { get; set; } = new();
    [JsonPropertyName("comboScale")] public double ComboScale { get; set; } = 1.0;
    /// <summary>Combo alpha. 0.72 reads 6.0:1 on a black lane and is still see-through; the old
    /// 0.40 measured 3.07:1 against the LANE but ~1.0:1 against a passing WHITE note, and the
    /// combo draws inside the notechart — so the digits vanished and reappeared as the chart
    /// scrolled past them. The Theme Studio floor (0.35) keeps that out of reach.</summary>
    [JsonPropertyName("comboOpacity")] public double ComboOpacity { get; set; } = 0.72;
    /// <summary>Vertical offset (px) for the combo display, −300..300.</summary>
    [JsonPropertyName("comboY")] public double ComboY { get; set; }
    /// <summary>Vertical offset (px) for the judgement flash, −300..300.</summary>
    [JsonPropertyName("judgeY")] public double JudgeY { get; set; }
    /// <summary>Judgement text scale, 0.5–2.0 (mirrors ComboScale for the word).</summary>
    [JsonPropertyName("judgeScale")] public double JudgeScale { get; set; } = 1.0;
    /// <summary>Which judgement art variant of the chosen pack (0 bold / 1 outline / 2 slim).</summary>
    [JsonPropertyName("judgementVariant")] public int JudgementVariant { get; set; }
    /// <summary>HUD cards scale, 0.7–1.6.</summary>
    [JsonPropertyName("hudScale")] public double HudScale { get; set; } = 1.0;
    /// <summary>Combo style gallery index (0–99), see ComboStyles.All.</summary>
    [JsonPropertyName("comboStyle")] public int ComboStyle { get; set; }

    public string ComponentSkin(string component)
    {
        string v = component switch
        {
            "notes" => Mix.Notes,
            "sidebar" => Mix.Sidebar,
            "effects" => Mix.Effects,
            "judgement" => Mix.Judgement,
            "combo" => Mix.Combo,
            "hud" => Mix.Hud,
            "background" => Mix.Background,
            _ => "",
        };
        return v.Length > 0 ? v : Skin;
    }

    /// <summary>Deep copy — Theme Studio preset slots store an independent snapshot.</summary>
    public ThemeProfile Clone() => new()
    {
        Skin = Skin, Mix = Mix.Clone(), ComboScale = ComboScale, ComboOpacity = ComboOpacity,
        ComboY = ComboY, JudgeY = JudgeY, JudgeScale = JudgeScale, JudgementVariant = JudgementVariant,
        HudScale = HudScale, ComboStyle = ComboStyle,
    };

    /// <summary>Load another profile's values into this one, in place (preset recall).</summary>
    public void CopyFrom(ThemeProfile other)
    {
        Skin = other.Skin;
        Mix = other.Mix.Clone();
        ComboScale = other.ComboScale;
        ComboOpacity = other.ComboOpacity;
        ComboY = other.ComboY;
        JudgeY = other.JudgeY;
        JudgeScale = other.JudgeScale;
        JudgementVariant = other.JudgementVariant;
        HudScale = other.HudScale;
        ComboStyle = other.ComboStyle;
    }
}

/// <summary>Persisted player settings — user://o2tom_settings.json.</summary>
public sealed class Settings
{
    [JsonPropertyName("audioOffsetMs")] public double AudioOffsetMs { get; set; }
    [JsonPropertyName("hiSpeed")] public double HiSpeed { get; set; } = 2.0;
    [JsonPropertyName("judgeMode")] public string JudgeMode { get; set; } = "beat"; // "beat" | "ms"
    [JsonPropertyName("gaugeMode")] public string GaugeMode { get; set; } = "survival"; // classic|survival|practice
    [JsonPropertyName("lastTapJitterMs")] public double LastTapJitterMs { get; set; } = -1;
    [JsonPropertyName("lastClockJitterMs")] public double LastClockJitterMs { get; set; } = -1;
    [JsonPropertyName("songDirs")] public List<string> SongDirs { get; set; } = new();
    [JsonPropertyName("favorites")] public List<string> Favorites { get; set; } = new();

    /// <summary>The song this profile played last, as "title|difficulty" — per profile, because
    /// Mia coming back to last night's song and Tom coming back to the chart he is grinding are
    /// two different songs. The menu opens on it instead of on whatever sorts first.</summary>
    [JsonPropertyName("lastSong")] public string LastSong { get; set; } = "";
    /// <summary>60% by default: keysounds stack, and full scale is loud enough to startle
    /// someone on their first launch. Turning it up is easier than being blasted.</summary>
    [JsonPropertyName("masterVolume")] public double MasterVolume { get; set; } = 0.6;
    /// <summary>Lane width px (48-80) - playfield width is 7x this. Reading comfort is personal.</summary>
    [JsonPropertyName("laneWidth")] public double LaneWidth { get; set; } = 68;
    // duoPlayer2Level / duoPlayer1SevenKey are GONE. They were written by two in-song hotkeys that
    // never reached the chart builder, and the last thing reading either of them was a spine caption
    // advertising those same dead keys. Per-player difficulty is DuoChartLevel1/2 and per-player
    // width is KeyCount/DuoPlayer2Keys, both set on the pre-match level screen. An older settings
    // file carrying the two keys still loads: unmapped JSON members are ignored.
    /// <summary>2-player: player 1's target chart LEVEL (O2Jam 1-60), or −1 to play the song's
    /// own level. Set per match on the level screen.</summary>
    [JsonPropertyName("duoChartLevel1")] public int DuoChartLevel1 { get; set; } = -1;
    /// <summary>2-player: player 2's target chart LEVEL (O2Jam 1-60). The chart is regenerated
    /// to this difficulty, so a learner can play level 3 of the same song an expert plays at 30.</summary>
    [JsonPropertyName("duoChartLevel2")] public int DuoChartLevel2 { get; set; } = 3;
    /// <summary>How many keys this player uses: 3-7. Any song folds to any width, so a learner
    /// can start on 3 and grow toward the real 7-key layout at their own pace. −1 = profile default
    /// (7 for Tom, 3 for Mia), resolved by <see cref="Keys"/>.</summary>
    [JsonPropertyName("keyCount")] public int KeyCount { get; set; } = -1;

    /// <summary>2-player: player 2's key count (3-7), always on the numpad so it can never
    /// collide with player 1 however wide either of them plays.</summary>
    [JsonPropertyName("duoPlayer2Keys")] public int DuoPlayer2Keys { get; set; } = 3;

    /// <summary>Resolved key count for the active profile.</summary>
    [JsonIgnore] public int Keys => KeyCount > 0 ? Math.Clamp(KeyCount, 3, 7) : (IsMia ? 3 : 7);
    /// <summary>2-player: player 2's own scroll speed (numpad +/−). Reading speed is personal —
    /// a learner usually wants it slower than the expert on the other side of the keyboard.</summary>
    [JsonPropertyName("duoPlayer2HiSpeed")] public double DuoPlayer2HiSpeed { get; set; } = 1.5;

    /// <summary>Theme for the menu/dashboard/stats screens.</summary>
    [JsonPropertyName("menuTheme")] public ThemeProfile MenuTheme { get; set; } = new();
    /// <summary>Theme for in-song play (and results).</summary>
    [JsonPropertyName("gameTheme")] public ThemeProfile GameTheme { get; set; } = new();
    /// <summary>How many preset slots the Theme Studio shows. Load pads up to this and never
    /// down to it — a newer build's extra slots must survive a session on this one.</summary>
    public const int PresetSlots = 3;
    /// <summary>Theme Studio preset slots — at least PresetSlots entries; empty slots are null.</summary>
    [JsonPropertyName("themePresets")] public List<ThemeProfile?> Presets { get; set; } = new() { null, null, null };

    // ---- legacy flat fields (pre-profile builds) — read for migration, no longer written ----
    [JsonPropertyName("skin")] public string LegacySkin { get; set; } = "";
    [JsonPropertyName("themeMix")] public ThemeMix? LegacyMix { get; set; }
    [JsonPropertyName("comboScale")] public double LegacyComboScale { get; set; } = -1;
    [JsonPropertyName("comboOpacity")] public double LegacyComboOpacity { get; set; } = -1;

    // ---- player profiles: "tom" keeps the ORIGINAL file paths (his data untouched);
    // any other profile gets suffixed files. The active profile is process-wide state.
    public static string ActiveProfile { get; set; } = "tom";
    public static bool IsMia => ActiveProfile == "mia";
    /// <summary>The 2-player profile. A race is always on the practice gauge and never endless
    /// (DuoSession builds both sides that way, and _endless is read only by the solo branch of the
    /// tick), so the switches for those two are not offered anywhere this is true.</summary>
    public static bool IsDuo => ActiveProfile == "duo";

    private static string PathOnDisk => ProjectSettings.GlobalizePath(
        ActiveProfile == "tom" ? "user://o2tom_settings.json" : $"user://o2tom_settings_{ActiveProfile}.json");

    // ---- the music library is SHARED across profiles (Tom's rule): song folders live in
    // one file every profile reads. Seeded once from the main settings so Tom's existing
    // 714-song setup carries over; Tom's profile is the one that writes changes back. ----
    private sealed class SharedState
    {
        [JsonPropertyName("songDirs")] public List<string> SongDirs { get; set; } = new();
        /// <summary>Audio latency belongs to the MACHINE, not the player: one calibration is
        /// shared by every profile, so running the offset wizard once fixes it for everyone
        /// (a six-year-old is never going to tap-calibrate her own profile).</summary>
        [JsonPropertyName("audioOffsetMs")] public double? AudioOffsetMs { get; set; }
        [JsonPropertyName("tapJitterMs")] public double? TapJitterMs { get; set; }
        /// <summary>Who played last, so the boot picker opens on them. Machine-wide by nature —
        /// it is a fact about this keyboard, not about either player's settings.</summary>
        [JsonPropertyName("lastProfile")] public string? LastProfile { get; set; }
        [JsonPropertyName("lastPlayedUtc")] public string? LastPlayedUtc { get; set; }
    }

    /// <summary>The profile that played last, and when — read before any profile is chosen.</summary>
    public static (string profile, DateTime when) LastPlayed()
    {
        try
        {
            if (!File.Exists(SharedPath)) return ("", DateTime.MinValue);
            SharedState? s = JsonSerializer.Deserialize<SharedState>(File.ReadAllText(SharedPath));
            if (s?.LastProfile is not { Length: > 0 } who) return ("", DateTime.MinValue);
            DateTime.TryParse(s.LastPlayedUtc, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out DateTime when);
            return (who, when);
        }
        catch { return ("", DateTime.MinValue); }
    }

    /// <summary>Record the active profile as the one to open on next launch.</summary>
    public static void RecordLastPlayed()
    {
        try
        {
            SharedState shared = File.Exists(SharedPath)
                ? JsonSerializer.Deserialize<SharedState>(File.ReadAllText(SharedPath)) ?? new SharedState()
                : new SharedState();
            shared.LastProfile = ActiveProfile;
            shared.LastPlayedUtc = DateTime.UtcNow.ToString("o");
            SaveShared(shared);
        }
        catch (Exception e) { GD.PushWarning($"last-profile write failed: {e.Message}"); }
    }

    private static string SharedPath => ProjectSettings.GlobalizePath("user://o2tom_library.json");
    /// <summary>What the shared offset was at load — a profile only pushes a new value if the
    /// player actually changed it here, so opening an uncalibrated profile can't wipe it.</summary>
    private static double? _sharedOffsetAtLoad;

    private static SharedState LoadShared(Settings current)
    {
        var shared = new SharedState { SongDirs = current.SongDirs };
        try
        {
            bool existed = File.Exists(SharedPath);
            if (existed)
            {
                // a CORRUPT shared file must behave like a MISSING one. Wrapping the read in the
                // outer catch meant a single bad byte permanently skipped the seed path below:
                // every profile silently fell back to its own songDirs (Mia's is empty — no song
                // list at all) and its own stale AudioOffsetMs (duo's is 36 ms off the machine
                // calibration, wider than the COOL window), with nothing said on screen.
                try
                {
                    // null file and null songDirs are both corruption, not health: .NET 8
                    // assigns an explicit "songDirs": null over the initializer without
                    // throwing, and the menu build dereferences the list every boot — accepted
                    // as healthy it bricks the menu, and the healer (SaveShared) NREs on the
                    // same null before it can rewrite the file
                    shared = JsonSerializer.Deserialize<SharedState>(File.ReadAllText(SharedPath))
                        ?? throw new JsonException("shared file deserialized to null");
                    shared.SongDirs ??= new List<string>();
                }
                catch (Exception e)
                {
                    GD.PushWarning($"shared settings unreadable, re-seeding: {e.Message}");
                    try { File.Move(SharedPath, SharedPath + ".bad", overwrite: true); }
                    catch { /* best effort — the seed below rewrites it either way */ }
                    shared = new SharedState { SongDirs = current.SongDirs };
                    existed = false;
                }
            }
            // seed on first run AND when upgrading a shared file that predates calibration
            if (!existed || shared.AudioOffsetMs is null)
            {
                SharedState seed = SeedShared(current);
                shared.AudioOffsetMs ??= seed.AudioOffsetMs;
                shared.TapJitterMs ??= seed.TapJitterMs;
                if (shared.SongDirs.Count == 0) shared.SongDirs = seed.SongDirs;
                SaveShared(shared);
            }
        }
        catch (Exception e) { GD.PushWarning($"shared settings read failed: {e.Message}"); }
        return shared;
    }

    /// <summary>First run: adopt the song folders and the newest real calibration found in any
    /// existing profile, so nothing that was already set up is lost.</summary>
    private static SharedState SeedShared(Settings current)
    {
        var shared = new SharedState { SongDirs = new List<string>(current.SongDirs) };
        DateTime newest = DateTime.MinValue;
        foreach (string file in new[] { "o2tom_settings.json", "o2tom_settings_duo.json", "o2tom_settings_mia.json" })
        {
            string path = ProjectSettings.GlobalizePath("user://" + file);
            if (!File.Exists(path)) continue;
            try
            {
                Settings other = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new Settings();
                if (shared.SongDirs.Count == 0 && other.SongDirs.Count > 0)
                    shared.SongDirs = new List<string>(other.SongDirs);
                DateTime stamp = File.GetLastWriteTimeUtc(path);
                if (other.LastTapJitterMs >= 0 && stamp > newest)
                {
                    newest = stamp;
                    shared.AudioOffsetMs = other.AudioOffsetMs;
                    shared.TapJitterMs = other.LastTapJitterMs;
                }
            }
            catch { /* a broken sibling profile must not block startup */ }
        }
        return shared;   // caller persists — it owns the merge with any existing shared file
    }

    private static void SaveShared(SharedState shared)
    {
        // atomic, exactly like the per-profile Save: this file carries the song-folder list and
        // the machine calibration for ALL THREE profiles, and it is rewritten on every Save() —
        // a crash mid-write used to be able to truncate it for the whole family
        try
        {
            // This file belongs to the MACHINE, and every writer of it only ever knows about its
            // own corner. So a write merges rather than replaces: whatever a caller did not bring,
            // the copy on disk keeps. Save() brought only the library and the calibration and so
            // erased lastProfile/lastPlayedUtc on the first settings write of every session —
            // the boot picker remembered who played last exactly until you touched anything.
            SharedState? onDisk = null;
            bool unreadable = false;
            if (File.Exists(SharedPath))
            {
                try { onDisk = JsonSerializer.Deserialize<SharedState>(File.ReadAllText(SharedPath)); }
                catch (Exception e)
                {
                    unreadable = true;
                    GD.PushWarning($"shared settings unreadable: {e.Message}");
                }
            }
            if (shared.LastProfile is null) shared.LastProfile = onDisk?.LastProfile;
            if (shared.LastPlayedUtc is null) shared.LastPlayedUtc = onDisk?.LastPlayedUtc;
            // the jitter reading rides with the calibration: Save() only carries it when the
            // wizard just ran, so every later save nulled it and WhenWritingNull then dropped
            // the field from the file for good — a merge that backfills two of the three
            // machine facts and erases the third
            if (shared.TapJitterMs is null) shared.TapJitterMs = onDisk?.TapJitterMs;

            // belt and braces: an EMPTY song list must never overwrite a library that is already
            // on disk. Nothing in the game can rebuild those 700 folders, and LoadShared only
            // re-seeds when the calibration is missing — so the loss would be permanent.
            if (shared.SongDirs.Count == 0 && File.Exists(SharedPath))
            {
                // we could NOT prove the file on disk is empty, so we must not replace it with an
                // empty list. Skipping the write costs one calibration push; guessing costs the
                // whole library, and nothing here can rebuild it.
                if (unreadable) return;
                if (onDisk is { SongDirs.Count: > 0 }) shared.SongDirs = onDisk.SongDirs;
            }
            // per-process tmp: the harness and a live game can save at the same moment, and
            // with one fixed sidecar name an instance can publish the OTHER instance's payload
            string tmp = $"{SharedPath}.{System.Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(shared, new JsonSerializerOptions
            {
                WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            }));
            File.Move(tmp, SharedPath, overwrite: true);
        }
        catch (Exception e) { GD.PushWarning($"shared settings write failed: {e.Message}"); }
    }

    /// <summary>Set by <see cref="Load"/> when the file on disk could not be read. A silent
    /// return to factory defaults is indistinguishable from sabotage — favourites, hi-speed,
    /// theme and lane width all gone with only a GD warning nobody sees — so the screen says so.
    /// </summary>
    public static string LastLoadError { get; private set; } = "";

    public static Settings Load()
    {
        LastLoadError = "";
        Settings s = new();
        bool existed = false, damaged = false, restored = false;
        string path = PathOnDisk;
        try
        {
            existed = File.Exists(path);
            if (existed)
                // a file containing the JSON literal `null` deserializes to null WITHOUT
                // throwing. Swallowing it with `?? new Settings()` kept existed=true, which
                // skipped the quarantine, the .bak rescue AND CreateFor — silent factory
                // defaults, and the next Save copied the null file over the good backup.
                // Null IS corruption: throw so it takes the same road as any other bad byte.
                s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))
                    ?? throw new JsonException("file deserialized to null");
        }
        catch (Exception e)
        {
            GD.PushWarning($"settings load failed: {e.Message}");
            // keep the corrupt file for hand-recovery instead of overwriting it on next Save
            try { File.Move(path, path + ".bad", overwrite: true); }
            catch { /* best effort */ }
            // the settings file is gone (quarantined) and this Settings is factory defaults —
            // that IS a first run, so the kid/duo profiles must still get their first-run setup
            s = new Settings();
            existed = false;
            damaged = true;
        }
        // Last-known-good rescue. Save() copies the outgoing file aside on every write, so a
        // single bad character costs one session's changes instead of favourites, hi-speed,
        // lane width and the whole theme. Deliberately runs whenever the real file is ABSENT,
        // not only when it was damaged a moment ago: nothing rewrites it until the next Save,
        // so the Load after a profile switch would otherwise land on factory defaults anyway.
        if (!existed && File.Exists(path + ".bak"))
        {
            try
            {
                s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path + ".bak"))
                    ?? throw new JsonException("backup deserialized to null");   // null = corrupt here too
                existed = restored = true;
            }
            catch (Exception e)
            {
                GD.PushWarning($"settings backup unreadable: {e.Message}");
                s = new Settings();
            }
        }
        string name = Path.GetFileName(path);
        if (restored) LastLoadError = $"SETTINGS RESTORED FROM BACKUP — {name} was missing or damaged";
        else if (damaged) LastLoadError = $"SETTINGS RESET — previous file kept as {name}.bad";
        // No file on disk means a profile that has never been set up, and the first-run defaults
        // belong to CREATING one — see CreateFor. Loading is only one of the ways a profile can
        // be born: the picker writes a key count into a profile before it is ever played.
        if (!existed) s = CreateFor(ActiveProfile);
        s.MigrateLegacy();
        // pad, NEVER truncate. A file written by a newer build with more slots used to be cut
        // back to three here, and the next Save() wrote the shortened list — a downgrade
        // silently destroyed the extra presets. Every reader indexes a fixed PresetSlots rows,
        // so surplus entries simply ride through this build untouched.
        s.Presets ??= new List<ThemeProfile?>();
        while (s.Presets.Count < PresetSlots) s.Presets.Add(null);
        // one library and ONE audio calibration for the whole family
        SharedState shared = LoadShared(s);
        s.SongDirs = shared.SongDirs;
        _sharedOffsetAtLoad = shared.AudioOffsetMs;
        if (shared.AudioOffsetMs is double off)
        {
            s.AudioOffsetMs = off;
            if (shared.TapJitterMs is double jitter) s.LastTapJitterMs = jitter;
        }
        return s;
    }

    /// <summary>
    /// Settings for a profile that has no file yet — the ONE definition of "a new profile".
    /// Anything that writes a profile's file before that profile has ever been played (the
    /// picker's key-count arrows) must come through here, or it silently creates the profile
    /// with adult defaults and Mia loses her practice gauge and unicorn combo for good.
    /// </summary>
    public static Settings CreateFor(string profileId)
    {
        Settings s = new();
        if (profileId is "mia" or "duo") s.ApplyMiaDefaults();
        return s;
    }

    /// <summary>
    /// Read a profile's file for EDITING WITHOUT SIGNING IN (the picker's key-count arrows),
    /// with the same last-known-good rescue Load performs. This exists because "the file is
    /// absent" has two owners with different ideas: Load's quarantine deliberately leaves the
    /// real file absent beside a good .bak until the next save, while a bare
    /// File.Exists→CreateFor writer reads that exact state as "brand-new profile" and writes a
    /// factory file over it — after which Load never consults the .bak again and the profile's
    /// next save destroys it. Any code that writes a profile file it did not Load must come
    /// through here.
    /// </summary>
    public static Settings ReadProfileFile(string profileId, string path)
    {
        foreach (string candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                Settings? s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(candidate));
                if (s is not null) return s;
            }
            catch { /* fall through to the backup, then to factory */ }
        }
        return CreateFor(profileId);
    }

    /// <summary>First-run defaults for Mia (age 6) and the shared 2-player profile: forgiving
    /// gauge, gentle speed, big pink bouncing combo, Unicorn Sparkle judgement theme.</summary>
    private void ApplyMiaDefaults()
    {
        GaugeMode = "practice";
        HiSpeed = 2.0;
        int unicorn = ComboStyles.All.FindIndex(st => st.Name.Contains("Unicorn"));
        foreach (ThemeProfile p in new[] { MenuTheme, GameTheme })
        {
            p.ComboStyle = unicorn >= 0 ? unicorn : 0;
            p.ComboScale = 1.3;
            p.ComboOpacity = 0.9;
        }
    }

    private void MigrateLegacy()
    {
        // "untouched" = still carrying the ThemeProfile default skin ("rgb")
        bool profilesUntouched = MenuTheme.Skin == "rgb" && !MenuTheme.Mix.Any()
            && GameTheme.Skin == "rgb" && !GameTheme.Mix.Any();
        if (!profilesUntouched || LegacySkin.Length == 0) return;
        foreach (ThemeProfile profile in new[] { MenuTheme, GameTheme })
        {
            profile.Skin = LegacySkin;
            // Clone(), not a hand-written field list: the list omitted Background, and Save()
            // clears LegacyMix on the very next write, so the old background pack was gone for
            // good. Cloning per profile also keeps the menu and game profiles independent.
            if (LegacyMix is not null) profile.Mix = LegacyMix.Clone();
            if (LegacyComboScale > 0) profile.ComboScale = LegacyComboScale;
            if (LegacyComboOpacity > 0) profile.ComboOpacity = LegacyComboOpacity;
        }
    }

    /// <summary>Persist this profile plus the shared machine state. Returns true when the shared
    /// CALIBRATION was actually written — the wizard says "all players" only when it was.</summary>
    public bool Save()
    {
        // push shared state: the library always, the calibration only when TOM changed it.
        // Every profile still READS the shared value on Load (locked decision 7 — one machine
        // calibration for the family), but a six-year-old holding an arrow on the offset row,
        // or tapping through the wizard, must not be able to overwrite the measured value.
        bool offsetChanged = ActiveProfile == "tom"
            && (_sharedOffsetAtLoad is not double prev || Math.Abs(prev - AudioOffsetMs) > 0.0001);
        var shared = new SharedState
        {
            SongDirs = SongDirs,
            AudioOffsetMs = offsetChanged ? AudioOffsetMs : _sharedOffsetAtLoad,
            TapJitterMs = offsetChanged && LastTapJitterMs >= 0 ? LastTapJitterMs : null,
        };
        if (offsetChanged) _sharedOffsetAtLoad = AudioOffsetMs;
        SaveShared(shared);
        try
        {
            LegacySkin = "";
            LegacyMix = null;
            // atomic: write beside then swap — a crash mid-write must never leave truncated
            // JSON that silently resets favourites/presets/offset on the next Load
            string path = PathOnDisk;
            // per-process tmp: two instances saving beside the same file with one fixed sidecar
            // name can publish each other's half-written payloads
            string tmp = $"{path}.{System.Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            }));
            // last-known-good: the file we are about to replace is one that LOADED, so keeping
            // a copy turns "one bad character wipes favourites, hi-speed and the whole theme"
            // into "you lose this session's changes" — see the .bak rescue in Load
            try { if (File.Exists(path)) File.Copy(path, path + ".bak", true); }
            catch { /* best effort — never block the real write */ }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e)
        {
            GD.PushWarning($"settings save failed: {e.Message}");
        }
        return offsetChanged;
    }

    public Core.GaugeMode ParseGaugeMode() => GaugeMode switch
    {
        "classic" => Core.GaugeMode.Classic,
        "practice" => Core.GaugeMode.Practice,
        _ => Core.GaugeMode.Survival,
    };
}
