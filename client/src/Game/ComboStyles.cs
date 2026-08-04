using Godot;

namespace O2Tom.Game;

/// <summary>
/// The combo style gallery: 100 parametric, engine-rendered combo looks selectable live in the
/// Theme Studio (numbers only — no "COMBO" label, per Tom). Entries 000-023 are the
/// designer-curated set (explicit colours, per-digit alternation, custom escalation bases);
/// the rest are generated from the typeface × colour-scheme matrix plus a treatment/animation
/// showcase. Being parametric, any shortlisted style can be refined precisely later.
/// </summary>
public static class ComboStyles
{
    public enum Scheme { Text, Signal, Gold, Red, Cyan, Magenta, Green, Ice, TierEscalate, RgbCycle, RainbowDigits, Custom }
    public enum Treatment { Flat, Outline, Italic, OutlineItalic }
    public enum Anim { Punch, Bounce, Pulse, Slam }

    /// <summary>
    /// CustomA/CustomB are explicit colour overrides for curated entries: Scheme.Custom draws
    /// CustomA (alternating with CustomB per digit when set); Scheme.TierEscalate uses CustomA
    /// as its base rung (jams 0-2) when set.
    /// </summary>
    public sealed record ComboStyle(int Id, string Name, string FontKey, Scheme Colours, Treatment Look, Anim Motion,
        Color? CustomA = null, Color? CustomB = null);

    // font pool: our two families + classic Windows faces loaded straight from the system
    private static readonly (string key, string[] paths)[] FontPool =
    {
        ("archivo", new[] { "" }),                                             // UiTokens.Display
        ("plex", new[] { "" }),                                                // UiTokens.Data_
        ("impact", new[] { @"C:\Windows\Fonts\impact.ttf" }),
        ("georgia", new[] { @"C:\Windows\Fonts\georgiab.ttf", @"C:\Windows\Fonts\georgia.ttf" }),
        ("black", new[] { @"C:\Windows\Fonts\ariblk.ttf", @"C:\Windows\Fonts\arialbd.ttf" }),
        ("bahn", new[] { @"C:\Windows\Fonts\bahnschrift.ttf" }),
        ("consolas", new[] { @"C:\Windows\Fonts\consolab.ttf", @"C:\Windows\Fonts\consola.ttf" }),
        ("comic", new[] { @"C:\Windows\Fonts\comicbd.ttf", @"C:\Windows\Fonts\comic.ttf" }),
    };

    private static readonly Dictionary<string, Font> _fontCache = new();

    // draw-path caches — combo text is digits-only (locked numbers-only rule), so digit
    // strings and per-font digit advances are precomputable instead of per-frame work.
    private static readonly string[] DigitStr = { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
    private static readonly Vector2[] OutlineOffsets = { new(-2, 0), new(2, 0), new(0, -2), new(0, 2) };
    private static readonly Dictionary<Font, float[]> _digitAdvances = new();
    private static readonly Dictionary<(Font, int, string), float> _wordWidths = new();

    /// <summary>
    /// Digit advances for a font, measured once at a 100px reference size — dynamic-font
    /// advances scale linearly, and combo renders at ~48+px so rounding is sub-pixel.
    /// </summary>
    private static float[] DigitAdvances(Font font)
    {
        if (_digitAdvances.TryGetValue(font, out float[]? adv)) return adv;
        adv = new float[10];
        for (int d = 0; d < 10; d++)
            adv[d] = font.GetStringSize(DigitStr[d], HorizontalAlignment.Left, -1, 100).X;
        _digitAdvances[font] = adv;
        return adv;
    }

    public static Font ResolveFont(string key)
    {
        if (key == "archivo") return UiTokens.Display;
        if (key == "plex") return UiTokens.DataMedium;
        if (_fontCache.TryGetValue(key, out Font? cached)) return cached;
        foreach ((string k, string[] paths) in FontPool)
        {
            if (k != key) continue;
            foreach (string path in paths)
            {
                if (path.Length == 0 || !File.Exists(path)) continue;
                var ff = new FontFile();
                if (ff.LoadDynamicFont(path) == Error.Ok)
                {
                    _fontCache[key] = ff;
                    return ff;
                }
            }
        }
        _fontCache[key] = UiTokens.Display;
        return UiTokens.Display;
    }

    // NOTE: declared before All — static init order matters, BuildGallery() reads these.
    private static readonly Color Gold = new("FFC638");
    private static readonly Color Red = new("E05348");
    private static readonly Color Cyan = new("5AD0E8");
    private static readonly Color Magenta = new("E858B8");
    private static readonly Color Green = new("6FE07A");
    private static readonly Color Ice = new("C8E4F5");

    public static readonly List<ComboStyle> All = BuildGallery();

    private static List<ComboStyle> BuildGallery()
    {
        // curated set + generated matrix → exactly 100 named styles.
        var styles = new List<ComboStyle>();

        // pass 0: the designer-curated set, entries 000-023. Explicit colours (A alternating
        // with B per digit when set), sanctioned rainbow/RGB picks, and escalation variants
        // whose base rung (jams 0-2) is the curated colour rather than white/gold.
        (string name, string fk, Scheme sc, Treatment t, Anim a, string colA, string? colB)[] curated =
        {
            ("Gold Dynasty", "georgia", Scheme.Custom, Treatment.Italic, Anim.Punch, "FFC638", null),
            ("Chrome Anthem", "bahn", Scheme.Custom, Treatment.Outline, Anim.Slam, "E9F2F9", "9DB4C8"),
            ("Neon Verdict", "impact", Scheme.Custom, Treatment.OutlineItalic, Anim.Bounce, "FF3DAE", "45D9FF"),
            ("Fever Circuit", "black", Scheme.TierEscalate, Treatment.Flat, Anim.Pulse, "FFD24A", null),
            ("Prism Encore", "archivo", Scheme.RainbowDigits, Treatment.Flat, Anim.Bounce, "FFFFFF", null),
            ("Cold Cathode", "consolas", Scheme.Custom, Treatment.Outline, Anim.Pulse, "3DF2A8", null),
            ("Indigo Verdict", "bahn", Scheme.Custom, Treatment.Flat, Anim.Punch, "7F8CF5", null),
            ("Hot Caliper", "consolas", Scheme.Custom, Treatment.Outline, Anim.Pulse, "E858B8", "A63C85"),
            ("Signal Gauge", "plex", Scheme.Custom, Treatment.Flat, Anim.Punch, "FF8C1A", null),
            ("Heat Ledger", "archivo", Scheme.TierEscalate, Treatment.OutlineItalic, Anim.Pulse, "ECEFF1", null),
            ("Apex Slant", "black", Scheme.Custom, Treatment.Italic, Anim.Slam, "5AD0E8", null),
            ("Accent Drift", "impact", Scheme.RgbCycle, Treatment.Outline, Anim.Punch, "FFFFFF", null),
            ("Bubblegum Slam", "black", Scheme.Custom, Treatment.Outline, Anim.Slam, "FF3EA5", "3EF2FF"),
            ("Ember Riot", "impact", Scheme.Custom, Treatment.OutlineItalic, Anim.Bounce, "FFAE24", "F2711C"),
            ("Voltage Cycle", "archivo", Scheme.RgbCycle, Treatment.Flat, Anim.Pulse, "00FFAA", null),
            ("Citrus Bounce", "bahn", Scheme.Custom, Treatment.Italic, Anim.Bounce, "FFE23E", "FF7A1A"),
            ("Slime Clash", "consolas", Scheme.Custom, Treatment.Outline, Anim.Punch, "7CFF3E", "C77DFF"),
            ("Fever Overture", "georgia", Scheme.Custom, Treatment.OutlineItalic, Anim.Slam, "FF6A4D", "FFC24A"),
            ("Gilded Meridian", "georgia", Scheme.Custom, Treatment.Italic, Anim.Punch, "F6C445", "FFE7AE"),
            ("Verdant Caliber", "bahn", Scheme.Custom, Treatment.Flat, Anim.Pulse, "6FE07A", null),
            ("Patina Reserve", "black", Scheme.Custom, Treatment.Outline, Anim.Slam, "D6F4F0", "7FCEC6"),
            ("Rose Chronometer", "plex", Scheme.Custom, Treatment.Italic, Anim.Bounce, "F5B8A3", null),
            ("Tempered Steel", "consolas", Scheme.TierEscalate, Treatment.Outline, Anim.Punch, "F4F1EA", null),
            ("Opaline Drift", "archivo", Scheme.RgbCycle, Treatment.OutlineItalic, Anim.Pulse, "E6DFF2", null),
            // Mia's style — pink/white bouncing Comic Sans, outlined for readability
            ("Unicorn Sparkle", "comic", Scheme.Custom, Treatment.Outline, Anim.Bounce, "FF7ACD", "FFF0FA"),
        };
        int id = 0;
        foreach ((string name, string fk, Scheme sc, Treatment t, Anim a, string colA, string? colB) in curated)
        {
            styles.Add(new ComboStyle(id, $"{id:D3} {name}", fk, sc, t, a,
                new Color(colA), colB is null ? null : new Color(colB)));
            id++;
        }
        int curatedCount = id;

        (string key, string label)[] fonts =
        {
            ("archivo", "Archivo"), ("impact", "Impact"), ("georgia", "Georgia"),
            ("black", "Black"), ("bahn", "Bahnschrift"), ("consolas", "Consolas"), ("plex", "Plex"),
        };
        (Scheme s, string label)[] schemes =
        {
            (Scheme.Text, "white"), (Scheme.Signal, "amber"), (Scheme.Gold, "gold"),
            (Scheme.Red, "red"), (Scheme.Cyan, "cyan"), (Scheme.Magenta, "magenta"),
            (Scheme.Green, "green"), (Scheme.Ice, "ice"),
            (Scheme.TierEscalate, "escalate"), (Scheme.RgbCycle, "RGB"), (Scheme.RainbowDigits, "rainbow"),
        };
        // treatment/animation showcase (pass 2)
        (string fk, Scheme sc, Treatment t, Anim a, string name)[] specials =
        {
            ("archivo", Scheme.RgbCycle, Treatment.Outline, Anim.Pulse, "Archivo · RGB outline pulse"),
            ("archivo", Scheme.RainbowDigits, Treatment.Italic, Anim.Bounce, "Archivo · rainbow italic bounce"),
            ("impact", Scheme.Gold, Treatment.Italic, Anim.Slam, "Impact · gold italic slam"),
            ("impact", Scheme.RgbCycle, Treatment.Flat, Anim.Pulse, "Impact · RGB pulse"),
            ("impact", Scheme.TierEscalate, Treatment.OutlineItalic, Anim.Punch, "Impact · escalate outline italic"),
            ("georgia", Scheme.Gold, Treatment.Italic, Anim.Punch, "Georgia · classic gold italic"),
            ("georgia", Scheme.Text, Treatment.Outline, Anim.Bounce, "Georgia · white outline bounce"),
            ("black", Scheme.Red, Treatment.Italic, Anim.Slam, "Black · red italic slam"),
            ("black", Scheme.RgbCycle, Treatment.OutlineItalic, Anim.Pulse, "Black · RGB outline italic"),
            ("bahn", Scheme.Cyan, Treatment.Outline, Anim.Punch, "Bahnschrift · cyan outline"),
            ("bahn", Scheme.RainbowDigits, Treatment.Flat, Anim.Bounce, "Bahnschrift · rainbow bounce"),
            ("consolas", Scheme.Green, Treatment.Outline, Anim.Pulse, "Consolas · terminal green"),
            ("consolas", Scheme.RgbCycle, Treatment.Flat, Anim.Punch, "Consolas · RGB mono"),
            ("plex", Scheme.Signal, Treatment.Outline, Anim.Punch, "Plex · amber outline"),
            ("plex", Scheme.TierEscalate, Treatment.Flat, Anim.Pulse, "Plex · escalate pulse"),
            ("archivo", Scheme.Gold, Treatment.OutlineItalic, Anim.Slam, "Archivo · gold slam"),
            ("impact", Scheme.Cyan, Treatment.Flat, Anim.Bounce, "Impact · cyan bounce"),
            ("georgia", Scheme.RgbCycle, Treatment.Italic, Anim.Pulse, "Georgia · RGB italic"),
            ("black", Scheme.Ice, Treatment.Flat, Anim.Punch, "Black · ice"),
            ("bahn", Scheme.Magenta, Treatment.Italic, Anim.Slam, "Bahnschrift · magenta italic"),
            ("consolas", Scheme.Ice, Treatment.Outline, Anim.Bounce, "Consolas · ice outline"),
            ("archivo", Scheme.Text, Treatment.Outline, Anim.Slam, "Archivo · white outline slam"),
            ("impact", Scheme.RainbowDigits, Treatment.OutlineItalic, Anim.Pulse, "Impact · rainbow max"),
        };

        // budget pass 1 so that every non-duplicate special still fits and the total lands
        // on exactly 100 (specials visually identical to a curated entry are dropped).
        int specialSurvivors = 0;
        foreach ((string fk, Scheme sc, Treatment t, Anim a, string _) in specials)
            if (!LooksLikeCurated(styles, curatedCount, fk, sc, t, a))
                specialSurvivors++;
        int matrixBudget = 100 - curatedCount - specialSurvivors;

        // pass 1: font × scheme, flat, punch — skipping combos a curated entry already shows
        foreach ((string fk, string fl) in fonts)
        {
            if (matrixBudget == 0) break;
            foreach ((Scheme sc, string sl) in schemes)
            {
                if (matrixBudget == 0) break;
                if (LooksLikeCurated(styles, curatedCount, fk, sc, Treatment.Flat, Anim.Punch)) continue;
                styles.Add(new ComboStyle(id, $"{id:D3} {fl} · {sl}", fk, sc, Treatment.Flat, Anim.Punch));
                id++;
                matrixBudget--;
            }
        }

        // pass 2: the showcase specials, minus curated duplicates
        foreach ((string fk, Scheme sc, Treatment t, Anim a, string name) in specials)
        {
            if (id >= 100) break;
            if (LooksLikeCurated(styles, curatedCount, fk, sc, t, a)) continue;
            styles.Add(new ComboStyle(id, $"{id:D3} {name}", fk, sc, t, a));
            id++;
        }
        return styles;
    }

    /// <summary>
    /// True when a generated (font, scheme, treatment, anim) candidate would render pixel-identically
    /// to one of the curated entries: same face/treatment/motion and either the same animated scheme
    /// (RGB cycle / per-digit rainbow ignore custom colours) or a fixed scheme colour equal to the
    /// curated entry's single custom colour. Curated escalates never match — their base rung differs.
    /// </summary>
    private static bool LooksLikeCurated(List<ComboStyle> styles, int curatedCount,
        string fk, Scheme sc, Treatment t, Anim a)
    {
        Color? fixedCol = sc switch
        {
            Scheme.Text => UiTokens.Text,
            Scheme.Signal => UiTokens.Signal,
            Scheme.Gold => Gold,
            Scheme.Red => Red,
            Scheme.Cyan => Cyan,
            Scheme.Magenta => Magenta,
            Scheme.Green => Green,
            Scheme.Ice => Ice,
            _ => null,
        };
        for (int i = 0; i < curatedCount; i++)
        {
            ComboStyle cs = styles[i];
            if (cs.FontKey != fk || cs.Look != t || cs.Motion != a) continue;
            if (cs.Colours == sc && sc is Scheme.RgbCycle or Scheme.RainbowDigits) return true;
            if (fixedCol is Color f && cs.Colours == Scheme.Custom
                && cs.CustomB is null && cs.CustomA is Color ca && ca == f) return true;
        }
        return false;
    }

    public static ComboStyle Get(int index) => All[Math.Clamp(index, 0, All.Count - 1)];

    private static Color Rainbow(float offset)
    {
        float h = (Time.GetTicksMsec() % 6000 / 6000f + offset) % 1f;
        return Color.FromHsv(h, 0.78f, 1f);
    }

    public static Color BaseColor(ComboStyle style, int jamCount, int digitIndex, int digitCount) => style.Colours switch
    {
        Scheme.Text => UiTokens.Text,
        Scheme.Signal => UiTokens.Signal,
        Scheme.Gold => Gold,
        Scheme.Red => Red,
        Scheme.Cyan => Cyan,
        Scheme.Magenta => Magenta,
        Scheme.Green => Green,
        Scheme.Ice => Ice,
        Scheme.TierEscalate => jamCount switch
        {
            0 => style.CustomA ?? UiTokens.Text,
            1 or 2 => style.CustomA ?? Gold,
            3 or 4 or 5 => Red,
            _ => Magenta,
        },
        Scheme.RgbCycle => Rainbow(0f),
        Scheme.Custom => style.CustomB is Color b && digitIndex % 2 == 1
            ? b
            : style.CustomA ?? UiTokens.Text,
        _ => Rainbow(digitCount <= 1 ? 0f : digitIndex / (float)digitCount * 0.35f),   // RainbowDigits
    };

    /// <summary>
    /// Draw the combo number in the given style. Handles italic shear (transform matrix),
    /// outline (offset passes), per-digit colour, and the style's animation response.
    /// pulse ∈ [0,1] is the freshness of the last increment; jamBoost likewise for jams.
    /// </summary>
    public static void Draw(CanvasItem c, ComboStyle style, string text, Vector2 center,
        float sizePx, float alpha, int jamCount, float pulse, float jamBoost)
    {
        Font font = ResolveFont(style.FontKey);

        float animScale = 1f;
        float animY = 0f;
        switch (style.Motion)
        {
            case Anim.Punch: animScale = 1f + 0.10f * pulse * pulse; break;
            // impulse, not a swing: displacement is MAXIMAL at the hit (pulse = 1) and decays.
            // The old sin((1-pulse)·π) peaked 45ms AFTER the note, a beat behind the sound.
            case Anim.Bounce: animY = -14f * pulse * pulse; break;
            case Anim.Pulse: animScale = 1f + 0.04f * pulse * pulse + 0.05f * jamBoost; break;
            case Anim.Slam: animScale = 1f + 0.14f * pulse * pulse; animY = 4f * pulse; break;
        }
        // The kick is a TRANSFORM, never a bigger point size. A dynamic font rasterises per
        // integer size, so feeding animScale into DrawString stairstepped the motion (3 steps
        // across a 90ms punch), rasterised unseen sizes on the very frame of the hit, and slid
        // the digits sideways as the centring recomputed. Size is fixed; the matrix animates.
        int size = (int)sizePx;

        bool italic = style.Look is Treatment.Italic or Treatment.OutlineItalic;
        bool outline = style.Look is Treatment.Outline or Treatment.OutlineItalic;

        // measure per digit for centring and per-digit colour (cached advances, no shaping)
        float[] refW = DigitAdvances(font);
        float scale = size / 100f;
        float total = 0;
        for (int i = 0; i < text.Length; i++)
            total += refW[text[i] - '0'] * scale;
        float x = center.X - total / 2f;
        float baseline = center.Y + size * 0.36f + animY;

        bool scaled = animScale is < 0.999f or > 1.001f;
        if (italic || scaled)
        {
            Transform2D xf = italic
                ? new Transform2D(new Vector2(1, 0), new Vector2(-0.22f, 1), new Vector2(baseline * 0.22f, 0))
                : Transform2D.Identity;
            if (scaled) xf = ScaleAbout(center, animScale) * xf;
            c.DrawSetTransformMatrix(xf);
        }

        for (int i = 0; i < text.Length; i++)
        {
            Color col = BaseColor(style, jamCount, i, text.Length) with { A = alpha };
            var pos = new Vector2(x, baseline);
            string glyph = DigitStr[text[i] - '0'];
            if (outline)
            {
                Color oc = UiTokens.Void with { A = alpha };
                foreach (Vector2 off in OutlineOffsets)
                    c.DrawString(font, pos + off, glyph, HorizontalAlignment.Left, -1, size, oc);
            }
            c.DrawString(font, pos, glyph, HorizontalAlignment.Left, -1, size, col);
            x += refW[text[i] - '0'] * scale;
        }

        if (italic || scaled)
            c.DrawSetTransformMatrix(Transform2D.Identity);
    }

    /// <summary>Uniform scale about a pivot — the animation kick, applied to the drawing matrix
    /// so the glyphs never change rasterisation size.</summary>
    private static Transform2D ScaleAbout(Vector2 pivot, float k) =>
        new(new Vector2(k, 0), new Vector2(0, k), pivot * (1f - k));

    /// <summary>
    /// Judgement word colour for a style: the style's own scheme colour (so combo and judgement
    /// always match), stepped down for GOOD/BAD; MISS always reads as the universal danger red.
    /// </summary>
    public static Color WordColor(ComboStyle style, int jamCount, O2Tom.Core.JudgementTier tier)
    {
        if (tier == O2Tom.Core.JudgementTier.Miss) return UiTokens.Judge[3];
        Color baseCol = BaseColor(style, jamCount, 0, 1);
        return tier switch
        {
            O2Tom.Core.JudgementTier.Cool => baseCol,
            O2Tom.Core.JudgementTier.Good => baseCol.Lerp(UiTokens.Text, 0.35f),
            _ => baseCol.Lerp(new Color(0.55f, 0.55f, 0.55f), 0.55f),   // BAD: desaturated
        };
    }

    /// <summary>
    /// Draw a word (judgement text) in the style's typeface and treatment but a fixed colour —
    /// combo and judgement always share one visual family while tier colour stays informative.
    /// </summary>
    public static void DrawWord(CanvasItem c, ComboStyle style, string text, Vector2 center,
        float sizePx, Color color, float punch = 0f)
    {
        // The caller owns the fade curve (hold-then-fade — the anti-ghost intent that used to
        // live here as a >=90% opacity floor); we only skip fully-faded words. punch ∈ [0,1]
        // is the freshness of the hit — a small size kick so the word moves with the combo.
        if (color.A <= 0.02f) return;

        Font font = ResolveFont(style.FontKey);
        // fixed rasterisation size + a matrix kick, exactly as Draw does — animating the point
        // size stairstepped the word and rasterised a fresh size on the frame of the hit
        int size = (int)sizePx;
        float punchScale = 1f + 0.08f * punch;
        bool italic = style.Look is Treatment.Italic or Treatment.OutlineItalic;
        bool outline = style.Look is Treatment.Outline or Treatment.OutlineItalic;

        float w = WordWidth(font, text, size);
        var pos = new Vector2(center.X - w / 2f, center.Y + size * 0.36f);

        bool scaled = punchScale > 1.001f;
        if (italic || scaled)
        {
            Transform2D xf = italic
                ? new Transform2D(new Vector2(1, 0), new Vector2(-0.22f, 1), new Vector2(pos.Y * 0.22f, 0))
                : Transform2D.Identity;
            if (scaled) xf = ScaleAbout(center, punchScale) * xf;
            c.DrawSetTransformMatrix(xf);
        }
        if (outline)
        {
            Color oc = UiTokens.Void with { A = color.A };
            foreach (Vector2 off in OutlineOffsets)
                c.DrawString(font, pos + off, text, HorizontalAlignment.Left, -1, size, oc);
        }
        c.DrawString(font, pos, text, HorizontalAlignment.Left, -1, size, color);
        if (italic || scaled)
            c.DrawSetTransformMatrix(Transform2D.Identity);
    }

    /// <summary>
    /// Judgement-word width, measured once per (font, size, word) — the word redraws every
    /// frame but a session only ever uses a handful of combinations, and shaping is not free.
    /// Sizes are fixed per call now (the punch is a transform), so the cache actually hits.
    /// </summary>
    private static float WordWidth(Font font, string text, int size)
    {
        (Font, int, string) key = (font, size, text);
        if (_wordWidths.TryGetValue(key, out float w)) return w;
        w = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        _wordWidths[key] = w;
        return w;
    }
}
