using System.Text.Json;
using Godot;

namespace O2Tom.Game;

/// <summary>
/// The design tokens (docs/visual-direction.md §2), loaded from res://tokens.json, plus the two
/// game-wide font families. Every screen draws exclusively through these — hardcoded colours,
/// sizes, or fonts anywhere else are a defect.
/// </summary>
public static class UiTokens
{
    // colour — six values + judgement tiers (§2.1)
    public static Color Void { get; private set; } = new("0A0C0F");
    public static Color Raise { get; private set; } = new("12161C");
    public static Color Rule { get; private set; } = new("1E242D");
    public static Color Signal { get; private set; } = new("FFB020");
    public static Color Text { get; private set; } = new("DDE3EA");
    public static Color Muted { get; private set; } = new("5A6472");
    /// <summary>cool, good, bad, miss — indexed by (int)JudgementTier. Appears NOWHERE else.</summary>
    public static Color[] Judge { get; private set; } =
        { new("9FE8FF"), new("A8D98C"), new("E0925A"), new("E05A6B") };

    // type scale (§2.2)
    public const int Micro = 10;
    public const int Data = 13;
    public const int Body = 16;
    public const int Section = 22;
    /// <summary>§4.4 hero step — the results accuracy number and the pause countdown digit.</summary>
    public const int Hero = 56;
    public const int JudgementSize = 40;
    public const int ComboSize = 120;

    /// <summary>Micro size for a kid profile. 10px in `muted` on `void` measures 3.3:1 — under
    /// the 4.5:1 AA floor at a size nowhere near the large-text exemption, and micro carries
    /// exactly the strings a six-year-old most needs (key legends, profile blurbs, key hints).</summary>
    public const int MicroKid = 15;
    /// <summary>Micro size for the ACTIVE profile — Tom's value is unchanged by definition.</summary>
    public static int MicroFor => Settings.IsMia ? MicroKid : Micro;

    // motion (§5), ms
    public const int Instant = 90;
    public const int Quick = 140;
    public const int Base = 200;
    public const int Slow = 320;

    /// <summary>Archivo Expanded (wdth 125, wght 700) — combo, judgement, score, titles.</summary>
    public static Font Display { get; private set; } = default!;
    /// <summary>IBM Plex Mono — every number, label, readout, keybind, list field.</summary>
    public static Font Data_ { get; private set; } = default!;
    public static Font DataMedium { get; private set; } = default!;

    private static bool _loaded;

    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            string json = Godot.FileAccess.GetFileAsString("res://tokens.json");
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement c = doc.RootElement.GetProperty("color");
            Color P(string name, Color fallback) =>
                c.TryGetProperty(name, out JsonElement e) && e.GetString() is { } h ? new Color(h) : fallback;
            Void = P("void", Void);
            Raise = P("raise", Raise);
            Rule = P("rule", Rule);
            Signal = P("signal", Signal);
            Text = P("text", Text);
            Muted = P("muted", Muted);
            if (c.TryGetProperty("judge", out JsonElement j))
            {
                string[] keys = { "cool", "good", "bad", "miss" };
                for (int i = 0; i < 4; i++)
                    if (j.TryGetProperty(keys[i], out JsonElement je) && je.GetString() is { } jh)
                        Judge[i] = new Color(jh);
            }
        }
        catch (Exception e) { GD.PushWarning($"tokens.json: {e.Message} — using built-in defaults"); }

        Display = LoadDisplay();
        Data_ = LoadFont("res://fonts/IBMPlexMono-Regular.ttf");
        DataMedium = LoadFont("res://fonts/IBMPlexMono-Medium.ttf");
    }

    private static Font LoadDisplay()
    {
        // variable Archivo pinned to the Expanded Bold instance; runtime-loaded (no import step)
        if (LoadDynamic("res://fonts/Archivo-Variable.ttf") is { } baseFont)
        {
            return new FontVariation
            {
                BaseFont = baseFont,
                VariationOpentype = new Godot.Collections.Dictionary { { "wdth", 125 }, { "wght", 700 } },
            };
        }
        GD.PushWarning("Archivo not found — falling back to theme font");
        return ThemeDB.FallbackFont;
    }

    private static Font LoadFont(string path)
    {
        if (LoadDynamic(path) is { } f) return f;
        GD.PushWarning($"font missing: {path}");
        return ThemeDB.FallbackFont;
    }

    private static FontFile? LoadDynamic(string resPath)
    {
        string abs = resPath.StartsWith("res://") ? ProjectSettings.GlobalizePath(resPath) : resPath;
        if (!File.Exists(abs)) return null;
        var ff = new FontFile();
        if (ff.LoadDynamicFont(abs) != Error.Ok) return null;
        ff.Fallbacks = CjkFallbacks();
        return ff;
    }

    private static Godot.Collections.Array<Font>? _cjkFallbacks;

    /// <summary>System CJK fonts as fallbacks — the 714-song library is full of Korean and
    /// Japanese titles that Archivo/Plex have no glyphs for (they rendered as '?').</summary>
    private static Godot.Collections.Array<Font> CjkFallbacks()
    {
        if (_cjkFallbacks is not null) return _cjkFallbacks;
        _cjkFallbacks = new Godot.Collections.Array<Font>();
        foreach (string path in new[]
            { @"C:\Windows\Fonts\malgun.ttf", @"C:\Windows\Fonts\YuGothM.ttc", @"C:\Windows\Fonts\msyh.ttc" })
        {
            if (!File.Exists(path)) continue;
            var ff = new FontFile();
            if (ff.LoadDynamicFont(path) == Error.Ok) _cjkFallbacks.Add(ff);
        }
        return _cjkFallbacks;
    }

    /// <summary>Uppercase micro-label (10px, +0.12em tracking approximated by spaced caps, muted).</summary>
    public static void MicroLabel(CanvasItem c, Vector2 pos, string text, HorizontalAlignment align = HorizontalAlignment.Left, int width = -1)
    {
        c.DrawString(Data_, pos, text.ToUpperInvariant(), align, width, MicroFor, MutedFor);
    }

    /// <summary>Mia's pink. Used wherever her profile swaps in for the amber signal.</summary>
    public static readonly Color Pink = new("FF7ACD");

    /// <summary>`muted` lifted to ≈7:1 on `void` for a kid profile — Tom keeps the designed
    /// 3.3:1 recessive grey, which is correct for a reader who knows what the labels say.</summary>
    public static readonly Color MutedKid = new("9AA6B6");
    /// <summary>Secondary text colour for the ACTIVE profile.</summary>
    public static Color MutedFor => Settings.IsMia ? MutedKid : Muted;

    /// <summary>The accent for selected/live menu elements — amber for Tom, pink for Mia.
    /// Profile-level, not theme-level: the base UI stays hardcoded per profile.</summary>
    public static Color ProfileSignal => Settings.IsMia ? Pink : Signal;

    /// <summary>Difficulty band colour: `signal` at varying luminance (§2.1) — never the judgement palette.</summary>
    public static Color DifficultyColor(double level)
    {
        float t = (float)Math.Clamp((level - 5) / 40.0, 0, 1);      // 5..45 → dim..bright
        // floor at 0.72, not 0.45: `signal` × 0.45 on `void` is 2.67:1 at 13px, well under AA's
        // 4.5:1, and levels under ~20 are over half the library. 0.72..1.0 keeps the same
        // dim→bright ordering while reading 5.65:1 at level 5 and 10.7:1 at level 45.
        float lum = 0.72f + 0.28f * t;
        return new Color(Signal.R * lum, Signal.G * lum, Signal.B * lum, 1f);
    }
}
