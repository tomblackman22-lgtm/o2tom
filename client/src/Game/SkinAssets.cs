using System.Text.Json;
using Godot;
using O2Tom.Core;

namespace O2Tom.Game;

/// <summary>
/// Visual assets for the playfield. Two sources:
///  - Default(): textures generated at runtime (gradient notes, beams, radial hit bursts) —
///    the "modern" look with zero external files.
///  - LoadFromDir(): a PNG skin pack from skins/&lt;name&gt;/skin.json (classic O2Jam packs get
///    repacked into this manifest shape — see skins/README.md). Missing pieces fall back to
///    the generated defaults, so partial skins are fine.
/// </summary>
public sealed class SkinAssets
{
    public required Texture2D[] NoteByCol { get; init; }      // 7 entries
    public required Texture2D[] LnBodyByCol { get; init; }    // 7 entries, vertically stretched
    public required Texture2D KeyBeam { get; init; }
    public required Texture2D HitBurst { get; init; }
    public Dictionary<JudgementTier, Texture2D>? Judgement { get; init; }  // null → text rendering
    /// <summary>Per-column accent colours (beams, bursts) — sampled from the note art so loaded
    /// skins tint effects to match automatically.</summary>
    public required Color[] LaneColors { get; init; }
    /// <summary>Decorative side rails flanking the playfield, stretched to full height.
    /// Rail = left side (bright edge faces the field); RailFlipped = right side.</summary>
    public Texture2D? Rail { get; init; }
    public Color JudgeLineColor { get; init; } = new(0.95f, 0.25f, 0.3f);
    /// <summary>Flat toned background fill for the play screen (null → UiTokens.Void).</summary>
    public Color? BgColor { get; init; }
    /// <summary>The pack's paired combo style (ComboStyles.All index); −1 = no opinion.
    /// Applying a complete theme also applies this, so themes read as complete.</summary>
    public int DefaultComboStyle { get; init; } = -1;
    /// <summary>Accent driving the combo colour ladder (from the combo-component skin).</summary>
    public Color ComboAccent { get; init; } = new(1f, 0.82f, 0.3f);
    /// <summary>Accent for HUD card edges (from the hud-component skin).</summary>
    public Color HudAccent { get; init; } = new(0.42f, 0.72f, 1f);
    /// <summary>COOL/GOOD/BAD/MISS colours (judgement component) — HUD text + effects tinting.</summary>
    public Color[] TierColors { get; init; } =
        { new(0.4f, 0.95f, 1f), new(0.45f, 1f, 0.5f), new(1f, 0.55f, 0.2f), new(1f, 0.25f, 0.3f) };
    /// <summary>Rounded shadow-baked card texture, 9-sliced (margin 30). Null → flat panels.</summary>
    public Texture2D? PanelTex { get; init; }
    /// <summary>Atmospheric theme background (menu full-strength, in-game ambience dim).</summary>
    public Texture2D? Background { get; init; }
    /// <summary>Pre-rendered combo digit art 0-9 (combo component). Null → font rendering.</summary>
    public Texture2D[]? ComboDigits { get; init; }
    public Texture2D? ComboLabel { get; init; }
    /// <summary>Judgement art variants (0 themed / 1 outline / 2 slim / 3 3D) from the pack.</summary>
    public List<Dictionary<JudgementTier, Texture2D>>? JudgementVariants { get; init; }
    /// <summary>Rendered o2TOM wordmark art (hud component).</summary>
    public Texture2D? Logo { get; init; }
    /// <summary>Grade emblem art S+..D (judgement component).</summary>
    public Dictionary<string, Texture2D>? Grades { get; init; }

    // ---- animated hue (the RGB theme): each accent group animates only if the pack that
    // supplies it declares "animatedHue" ----
    public bool HueAccents { get; init; }
    public bool HueLanes { get; init; }
    public bool HueJudgeLine { get; init; }
    public bool HueCombo { get; init; }
    public bool AnimatedHue { get; init; }

    private static Color Rainbow(float offset)
    {
        float h = (Time.GetTicksMsec() % 6000 / 6000f + offset) % 1f;
        return Color.FromHsv(h, 0.78f, 1f);
    }

    public Color HudAccentLive => HueAccents ? Rainbow(0f) : HudAccent;
    public Color JudgeLineLive => HueJudgeLine ? Rainbow(0.10f) : JudgeLineColor;
    public Color ComboAccentLive => HueCombo ? Rainbow(0.22f) : ComboAccent;
    public Color LaneLive(int col) => HueLanes ? Rainbow(col * 0.09f) : LaneColors[col];

    private Texture2D? _railFlipped;
    public Texture2D? RailFlipped
    {
        get
        {
            if (_railFlipped is null && Rail is not null)
            {
                Image img = Rail.GetImage();
                img.FlipX();
                _railFlipped = ImageTexture.CreateFromImage(img);
            }
            return _railFlipped;
        }
    }

    /// <summary>Representative colour of a note texture (centre-region average) for effect tints.</summary>
    private static Color SampleColor(Texture2D tex)
    {
        Image img = tex.GetImage();
        int cx = img.GetWidth() / 2, cy = img.GetHeight() / 2;
        float r = 0, g = 0, b = 0; int n = 0;
        for (int dx = -4; dx <= 4; dx += 2)
        {
            Color p = img.GetPixel(Math.Clamp(cx + dx * 3, 0, img.GetWidth() - 1), cy);
            if (p.A < 0.4f) continue;
            r += p.R; g += p.G; b += p.B; n++;
        }
        return n == 0 ? new Color(0.9f, 0.9f, 0.95f) : new Color(r / n, g / n, b / n);
    }

    // O2Jam lane colour classes: 0-indexed cols 0,2,4,6 white; 1,5 blue; 3 yellow
    private static readonly string[] ColClass = { "white", "blue", "white", "yellow", "white", "blue", "white" };

    /// <summary>
    /// Note colouring per KEY WIDTH, written as the 7-key column each width's column borrows
    /// its colour class from. The colours are what tell you which finger a note wants, so they
    /// have to follow the layout when it narrows — index straight off <see cref="ColClass"/> and
    /// the gold thumb note lands on J at 6 keys and on K at 4.
    ///   7 = S D F SPACE J K L → w b w YELLOW w b w      6 = S D F J K L → w b w w b w
    ///   5 = S D SPACE J K     → w b YELLOW b w          4 = D F J K     → w b b w
    ///   3 = J K L             → w b w
    /// 7 is the identity row, so the classic O2Jam palette is preserved EXACTLY, not changed.
    /// Borrowing a column (rather than a class name) means this works for the generated art and
    /// for loaded PNG packs alike: every note array in this type is class-mapped over ColClass,
    /// so columns 0/1/3 are always that pack's white/blue/yellow art.
    /// </summary>
    private static readonly int[][] ColByWidth =
    {
        Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(),   // 0-2: below the minimum
        new[] { 0, 1, 2 },                                            // 3
        new[] { 0, 1, 5, 6 },                                         // 4
        new[] { 0, 1, 3, 5, 6 },                                      // 5
        new[] { 0, 1, 2, 4, 5, 6 },                                   // 6
        new[] { 0, 1, 2, 3, 4, 5, 6 },                                // 7
    };

    private static int ColAtWidth(int lanes, int col)
    {
        int[] map = ColByWidth[Math.Clamp(lanes, 3, 7)];
        return col >= 0 && col < map.Length ? map[col] : Math.Clamp(col, 0, 6);
    }

    /// <summary>Note art for <paramref name="col"/> on a <paramref name="lanes"/>-wide field.
    /// At 7 lanes this is <c>NoteByCol[col]</c> exactly.</summary>
    public Texture2D NoteFor(int lanes, int col) => NoteByCol[ColAtWidth(lanes, col)];

    /// <summary>Long-note body art for <paramref name="col"/> on a <paramref name="lanes"/>-wide
    /// field — same class as <see cref="NoteFor"/>, so a hold stays one continuous colour.</summary>
    public Texture2D LnBodyFor(int lanes, int col) => LnBodyByCol[ColAtWidth(lanes, col)];

    /// <summary>Lane accent (beams, bursts) for <paramref name="col"/> at a given width.</summary>
    public Color LaneLiveFor(int lanes, int col) => LaneLive(ColAtWidth(lanes, col));

    private static readonly Color[] ClassColors =
    {
        new(0.92f, 0.92f, 0.95f),  // white
        new(0.35f, 0.55f, 1.0f),   // blue
        new(1.0f, 0.85f, 0.25f),   // yellow
    };

    private static Color ClassColor(string cls) => cls switch
    {
        "blue" => ClassColors[1],
        "yellow" => ClassColors[2],
        _ => ClassColors[0],
    };

    private static SkinAssets? _default;
    private static readonly Dictionary<string, SkinAssets> _namedCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Skin pack by name, cached. A "default" pack on disk is a real pack like any
    /// other; the generated art is only the fallback for missing/unloadable packs.</summary>
    public static SkinAssets GetNamed(string name, string skinsDir)
    {
        if (string.IsNullOrEmpty(name)) return Default();
        if (_namedCache.TryGetValue(name, out SkinAssets? cached)) return cached;
        string dir = Path.Combine(skinsDir, name);
        SkinAssets skin = (Directory.Exists(dir) ? LoadFromDir(dir) : null) ?? Default();
        _namedCache[name] = skin;
        return skin;
    }

    /// <summary>
    /// Compose the active look from a theme profile — each visual component may come from a
    /// different pack, with the profile's judgement-variant selection applied.
    /// </summary>
    public static SkinAssets Compose(ThemeProfile profile, string skinsDir)
    {
        SkinAssets notes = GetNamed(profile.ComponentSkin("notes"), skinsDir);
        SkinAssets sidebar = GetNamed(profile.ComponentSkin("sidebar"), skinsDir);
        SkinAssets effects = GetNamed(profile.ComponentSkin("effects"), skinsDir);
        SkinAssets judgement = GetNamed(profile.ComponentSkin("judgement"), skinsDir);
        // combo always matches the judgement component (Tom's rule) — one source of truth
        SkinAssets combo = judgement;
        SkinAssets hud = GetNamed(profile.ComponentSkin("hud"), skinsDir);
        SkinAssets background = GetNamed(profile.ComponentSkin("background"), skinsDir);

        Dictionary<JudgementTier, Texture2D>? judgementSet = judgement.Judgement;
        if (judgement.JudgementVariants is { Count: > 0 } variants)
            judgementSet = variants[Math.Clamp(profile.JudgementVariant, 0, variants.Count - 1)];

        return new SkinAssets
        {
            NoteByCol = notes.NoteByCol,
            LnBodyByCol = notes.LnBodyByCol,
            LaneColors = notes.LaneColors,
            HueLanes = notes.AnimatedHue,
            Rail = sidebar.Rail,
            JudgeLineColor = sidebar.JudgeLineColor,
            HueJudgeLine = sidebar.AnimatedHue,
            KeyBeam = effects.KeyBeam,
            HitBurst = effects.HitBurst,
            Judgement = judgementSet,
            JudgementVariants = judgement.JudgementVariants,
            TierColors = judgement.TierColors,
            DefaultComboStyle = judgement.DefaultComboStyle,
            BgColor = background.BgColor,
            ComboAccent = combo.JudgeLineColor,
            ComboDigits = combo.ComboDigits,
            ComboLabel = combo.ComboLabel,
            HueCombo = combo.AnimatedHue,
            HudAccent = hud.JudgeLineColor,
            PanelTex = hud.PanelTex,
            HueAccents = hud.AnimatedHue,
            Logo = hud.Logo,
            Grades = judgement.Grades,
            Background = background.Background,
        };
    }

    public static SkinAssets Default()
    {
        if (_default is not null) return _default;
        var notes = new Texture2D[7];
        var bodies = new Texture2D[7];
        for (int col = 0; col < 7; col++)
        {
            Color c = ClassColor(ColClass[col]);
            notes[col] = MakeNoteTexture(c);
            bodies[col] = MakeLnBodyTexture(c);
        }
        var laneColors = new Color[7];
        for (int col = 0; col < 7; col++) laneColors[col] = ClassColor(ColClass[col]);
        _default = new SkinAssets
        {
            NoteByCol = notes,
            LnBodyByCol = bodies,
            KeyBeam = MakeBeamTexture(),
            HitBurst = MakeBurstTexture(),
            LaneColors = laneColors,
            Rail = MakeRailTexture(),
        };
        return _default;
    }

    private static Texture2D MakeRailTexture()
    {
        const int w = 28, h = 512;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        var edge = new Color(0.42f, 0.72f, 1f);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (x >= w - 3) { img.SetPixel(x, y, edge with { A = 0.85f }); continue; }
                float fade = 1f - x / (float)w;
                img.SetPixel(x, y, new Color(0.08f, 0.1f, 0.16f, 0.5f + 0.4f * fade));
            }
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Load a skin pack; returns null (with a warning) if the manifest is unusable.</summary>
    public static SkinAssets? LoadFromDir(string dir)
    {
        string manifestPath = Path.Combine(dir, "skin.json");
        if (!File.Exists(manifestPath)) { GD.PushWarning($"no skin.json in {dir}"); return null; }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = doc.RootElement;
            SkinAssets fallback = Default();

            Texture2D[] notes = LoadClassSet(root, dir, "notes") is { } n
                ? MapToColumns(n) : fallback.NoteByCol;
            Texture2D[] bodies = LoadClassSet(root, dir, "lnBody") is { } b
                ? MapToColumns(b) : fallback.LnBodyByCol;

            Dictionary<JudgementTier, Texture2D>? LoadJudgementSet(JsonElement el)
            {
                var set = new Dictionary<JudgementTier, Texture2D>();
                foreach ((string key, JudgementTier tier) in new[]
                    { ("cool", JudgementTier.Cool), ("good", JudgementTier.Good),
                      ("bad", JudgementTier.Bad), ("miss", JudgementTier.Miss) })
                {
                    if (el.TryGetProperty(key, out JsonElement fileEl) && LoadPng(dir, fileEl.GetString()) is { } tex)
                        set[tier] = tex;
                }
                return set.Count > 0 ? set : null;
            }

            Dictionary<JudgementTier, Texture2D>? judgement = null;
            if (root.TryGetProperty("judgement", out JsonElement j))
                judgement = LoadJudgementSet(j);

            List<Dictionary<JudgementTier, Texture2D>>? variants = null;
            if (root.TryGetProperty("judgementVariants", out JsonElement vEl) && vEl.ValueKind == JsonValueKind.Array)
            {
                variants = vEl.EnumerateArray().Select(LoadJudgementSet)
                    .Where(v => v is not null).Cast<Dictionary<JudgementTier, Texture2D>>().ToList();
                if (variants.Count == 0) variants = null;
            }

            bool animatedHue = root.TryGetProperty("animatedHue", out JsonElement ah) && ah.ValueKind == JsonValueKind.True;

            Dictionary<string, Texture2D>? grades = null;
            if (root.TryGetProperty("grades", out JsonElement gEl))
            {
                grades = new Dictionary<string, Texture2D>();
                foreach (JsonProperty prop in gEl.EnumerateObject())
                    if (LoadPng(dir, prop.Value.GetString()) is { } gt)
                        grades[prop.Name] = gt;
                if (grades.Count == 0) grades = null;
            }

            var laneColors = new Color[7];
            for (int col = 0; col < 7; col++)
                laneColors[col] = SampleColor(notes[col]);

            Color judgeColor = fallback.JudgeLineColor;
            if (root.TryGetProperty("judgeColor", out JsonElement jc) && jc.GetString() is { } html && Color.HtmlIsValid(html))
                judgeColor = Color.FromHtml(html);

            Color? bgColor = null;
            if (root.TryGetProperty("bgColor", out JsonElement bgc) && bgc.GetString() is { } bgh && Color.HtmlIsValid(bgh))
                bgColor = Color.FromHtml(bgh);

            int comboStyle = -1;
            if (root.TryGetProperty("comboStyle", out JsonElement cs) && cs.ValueKind == JsonValueKind.Number)
                comboStyle = cs.GetInt32();

            Color[] tierColors = (Color[])fallback.TierColors.Clone();
            if (root.TryGetProperty("tiers", out JsonElement tiersEl))
            {
                string[] keys = { "cool", "good", "bad", "miss" };
                for (int i = 0; i < 4; i++)
                    if (tiersEl.TryGetProperty(keys[i], out JsonElement te) && te.GetString() is { } th && Color.HtmlIsValid(th))
                        tierColors[i] = Color.FromHtml(th);
            }

            Texture2D[]? digits = null;
            if (root.TryGetProperty("comboDigits", out JsonElement digitsEl) && digitsEl.ValueKind == JsonValueKind.Array)
            {
                var list = digitsEl.EnumerateArray().Select(e => LoadPng(dir, e.GetString())).ToArray();
                if (list.Length == 10 && list.All(t => t is not null))
                    digits = list.Cast<Texture2D>().ToArray();
            }

            return new SkinAssets
            {
                NoteByCol = notes,
                LnBodyByCol = bodies,
                KeyBeam = (root.TryGetProperty("keyBeam", out JsonElement kb) ? LoadPng(dir, kb.GetString()) : null) ?? fallback.KeyBeam,
                HitBurst = (root.TryGetProperty("hitBurst", out JsonElement hb) ? LoadPng(dir, hb.GetString()) : null) ?? fallback.HitBurst,
                Judgement = judgement,
                LaneColors = laneColors,
                Rail = (root.TryGetProperty("rail", out JsonElement rl) ? LoadPng(dir, rl.GetString()) : null) ?? fallback.Rail,
                JudgeLineColor = judgeColor,
                BgColor = bgColor,
                DefaultComboStyle = comboStyle,
                ComboAccent = judgeColor,
                HudAccent = judgeColor,
                TierColors = tierColors,
                PanelTex = root.TryGetProperty("panel", out JsonElement pn) ? LoadPng(dir, pn.GetString()) : null,
                Background = root.TryGetProperty("background", out JsonElement bg) ? LoadPng(dir, bg.GetString()) : null,
                ComboDigits = digits,
                ComboLabel = root.TryGetProperty("comboLabel", out JsonElement cl) ? LoadPng(dir, cl.GetString()) : null,
                JudgementVariants = variants,
                Logo = root.TryGetProperty("logo", out JsonElement lg) ? LoadPng(dir, lg.GetString()) : null,
                Grades = grades,
                AnimatedHue = animatedHue,
                HueAccents = animatedHue,
                HueLanes = animatedHue,
                HueJudgeLine = animatedHue,
                HueCombo = animatedHue,
            };
        }
        catch (Exception e)
        {
            GD.PushWarning($"skin load failed {dir}: {e.Message}");
            return null;
        }
    }

    private static Dictionary<string, Texture2D>? LoadClassSet(JsonElement root, string dir, string prop)
    {
        if (!root.TryGetProperty(prop, out JsonElement el)) return null;
        var set = new Dictionary<string, Texture2D>();
        foreach (string cls in new[] { "white", "blue", "yellow" })
            if (el.TryGetProperty(cls, out JsonElement fileEl) && LoadPng(dir, fileEl.GetString()) is { } tex)
                set[cls] = tex;
        return set.Count > 0 ? set : null;
    }

    private static Texture2D[] MapToColumns(Dictionary<string, Texture2D> byClass)
    {
        var result = new Texture2D[7];
        for (int col = 0; col < 7; col++)
        {
            string cls = ColClass[col];
            Texture2D? tex = byClass.GetValueOrDefault(cls) ?? byClass.GetValueOrDefault("white");
            result[col] = tex ?? Default().NoteByCol[col];
        }
        return result;
    }

    private static Texture2D? LoadPng(string dir, string? file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        string path = Path.Combine(dir, file);
        if (!File.Exists(path)) { GD.PushWarning($"skin file missing: {path}"); return null; }
        Image img = Image.LoadFromFile(path);
        return img is null ? null : ImageTexture.CreateFromImage(img);
    }

    // ------------------------------------------------ generated default art

    private static Texture2D MakeNoteTexture(Color baseCol)
    {
        const int w = 64, h = 24, corner = 4;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
        {
            // bright top edge → darker bottom, glassy vertical gradient
            float f = y <= 1 ? 1.45f : 1.2f - 0.75f * y / h;
            for (int x = 0; x < w; x++)
            {
                int cx = Math.Min(x, w - 1 - x), cy = Math.Min(y, h - 1 - y);
                if (cx + cy < corner) { img.SetPixel(x, y, Colors.Transparent); continue; }
                bool border = x == 0 || x == w - 1 || y == 0 || y == h - 1 || cx + cy == corner;
                Color c = border
                    ? new Color(baseCol.R * 0.45f, baseCol.G * 0.45f, baseCol.B * 0.45f)
                    : new Color(Math.Min(1, baseCol.R * f), Math.Min(1, baseCol.G * f), Math.Min(1, baseCol.B * f));
                img.SetPixel(x, y, c);
            }
        }
        return ImageTexture.CreateFromImage(img);
    }

    private static Texture2D MakeLnBodyTexture(Color baseCol)
    {
        const int w = 64, h = 8;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int x = 0; x < w; x++)
        {
            // horizontal falloff: bright core, translucent edges
            float edge = Math.Min(x, w - 1 - x) / (w / 2f);
            float a = 0.25f + 0.45f * MathF.Min(1, edge * 2.2f);
            for (int y = 0; y < h; y++)
                img.SetPixel(x, y, new Color(baseCol.R, baseCol.G, baseCol.B, a));
        }
        return ImageTexture.CreateFromImage(img);
    }

    private static Texture2D MakeBeamTexture()
    {
        const int w = 64, h = 256;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
        {
            float a = 0.5f * y / h;              // fades in toward the judge line (bottom)
            for (int x = 0; x < w; x++)
            {
                float edge = Math.Min(x, w - 1 - x) / (w / 2f);
                img.SetPixel(x, y, new Color(1, 1, 1, a * MathF.Min(1, edge * 3f)));
            }
        }
        return ImageTexture.CreateFromImage(img);
    }

    private static Texture2D MakeBurstTexture()
    {
        const int size = 96;
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float half = size / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float r = MathF.Sqrt((x - half) * (x - half) + (y - half) * (y - half)) / half;
                // bright ring with soft interior
                float ring = MathF.Exp(-MathF.Pow((r - 0.75f) * 6f, 2));
                float core = MathF.Max(0, 1 - r) * 0.35f;
                img.SetPixel(x, y, new Color(1, 1, 1, MathF.Min(1, ring + core)));
            }
        return ImageTexture.CreateFromImage(img);
    }
}
