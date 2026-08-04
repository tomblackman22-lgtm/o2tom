using System.Text.Json;
using Godot;

namespace O2Tom.Game;

/// <summary>
/// Note art for the playfield. Two sources:
///  - Default(): textures generated at runtime (gradient notes, radial hit bursts) — the
///    "modern" look with zero external files.
///  - LoadFromDir(): a PNG skin pack from skins/&lt;name&gt;/skin.json (classic O2Jam packs get
///    repacked into this manifest shape — see skins/README.md). Missing pieces fall back to
///    the generated defaults, so partial skins are fine.
/// The base UI is hardcoded (rails, backlights, panel art, background and judgement art are all
/// ruled out by docs/visual-direction.md), so a pack contributes exactly three things: the note
/// art, the hit burst, and the combo style it pairs with.
/// </summary>
public sealed class SkinAssets
{
    public required Texture2D[] NoteByCol { get; init; }      // 7 entries
    public required Texture2D[] LnBodyByCol { get; init; }    // 7 entries, vertically stretched
    public required Texture2D HitBurst { get; init; }
    /// <summary>The pack's paired combo style (ComboStyles.All index); −1 = no opinion.
    /// Applying a complete theme also applies this, so themes read as complete.</summary>
    public int DefaultComboStyle { get; init; } = -1;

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
    /// Compose the active look from a theme profile — the note art, the burst and the combo
    /// style may each come from a different pack.
    /// </summary>
    public static SkinAssets Compose(ThemeProfile profile, string skinsDir)
    {
        SkinAssets notes = GetNamed(profile.ComponentSkin("notes"), skinsDir);
        SkinAssets effects = GetNamed(profile.ComponentSkin("effects"), skinsDir);
        // combo always matches the judgement component (Tom's rule) — one source of truth
        SkinAssets judgement = GetNamed(profile.ComponentSkin("judgement"), skinsDir);

        return new SkinAssets
        {
            NoteByCol = notes.NoteByCol,
            LnBodyByCol = notes.LnBodyByCol,
            HitBurst = effects.HitBurst,
            DefaultComboStyle = judgement.DefaultComboStyle,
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
        _default = new SkinAssets
        {
            NoteByCol = notes,
            LnBodyByCol = bodies,
            HitBurst = MakeBurstTexture(),
        };
        return _default;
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

            int comboStyle = -1;
            if (root.TryGetProperty("comboStyle", out JsonElement cs) && cs.ValueKind == JsonValueKind.Number)
                comboStyle = cs.GetInt32();

            return new SkinAssets
            {
                NoteByCol = notes,
                LnBodyByCol = bodies,
                HitBurst = (root.TryGetProperty("hitBurst", out JsonElement hb) ? LoadPng(dir, hb.GetString()) : null) ?? fallback.HitBurst,
                DefaultComboStyle = comboStyle,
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
