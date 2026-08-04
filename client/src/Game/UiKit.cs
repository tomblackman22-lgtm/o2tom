using Godot;

namespace O2Tom.Game;

/// <summary>
/// Shared drawing primitives, token-driven (docs/visual-direction.md): flat raise surfaces,
/// hairline rules, text-only key hints, studio sliders, and the signature density waveform.
/// No borders, no gradients, no shadows, no textures (§6).
/// </summary>
public static class UiKit
{
    /// <summary>Flat elevated surface — a plain `raise` fill (§2.4: elevation is void→raise only).
    /// The accent/edge/texture parameters are legacy no-ops kept for call-site compatibility.</summary>
    public static void Panel(CanvasItem c, Rect2 rect, Color? accentEdge = null, bool edgeLeft = true,
        Texture2D? tex = null)
    {
        _ = accentEdge; _ = edgeLeft; _ = tex;
        c.DrawRect(rect, UiTokens.Raise);
    }

    /// <summary>1px hairline in `rule` — the only permitted division ornament (§2.3).</summary>
    public static void Hairline(CanvasItem c, float x, float y, float width, float alpha = 1f)
    {
        c.DrawRect(new Rect2(x, y, width, 1), UiTokens.Rule with { A = alpha });
    }

    /// <summary>Text-only key hint: `key  action` in Plex Mono, muted (§4.2 footer).
    /// Returns the total advance width.</summary>
    public static float KeyCap(CanvasItem c, Font font, Vector2 pos, string key, string label,
        float alpha = 1f, int size = -1)
    {
        _ = font;   // legacy parameter — key hints always render in the data face
        if (size < 0) size = UiTokens.MicroFor;   // kid profiles read these at 15px, not 10
        Font f = UiTokens.Data_;
        c.DrawString(f, pos, key, HorizontalAlignment.Left, -1, size, UiTokens.Text with { A = 0.6f * alpha });
        float keyW = f.GetStringSize(key, HorizontalAlignment.Left, -1, size).X;
        c.DrawString(f, new Vector2(pos.X + keyW + 8, pos.Y), label, HorizontalAlignment.Left, -1, size,
            UiTokens.MutedFor with { A = alpha });
        float labelW = f.GetStringSize(label, HorizontalAlignment.Left, -1, size).X;
        return keyW + 8 + labelW + 24;
    }

    /// <summary>Row of text-only key hints laid out left-to-right.</summary>
    public static void KeyRow(CanvasItem c, Font font, Vector2 pos, (string key, string label)[] hints,
        float alpha = 1f, int size = -1)
    {
        float x = pos.X;
        foreach ((string key, string label) in hints)
            x += KeyCap(c, font, new Vector2(x, pos.Y), key, label, alpha, size);
    }

    /// <summary>Total advance width of a KeyRow, minus the trailing gap — so a row can be
    /// centred under a centred title instead of being hung off a guessed left edge.</summary>
    public static float KeyRowWidth(Font font, (string key, string label)[] hints, int size = -1)
    {
        _ = font;
        if (size < 0) size = UiTokens.MicroFor;
        Font f = UiTokens.Data_;
        float w = 0;
        foreach ((string key, string label) in hints)
            w += f.GetStringSize(key, HorizontalAlignment.Left, -1, size).X + 8
               + f.GetStringSize(label, HorizontalAlignment.Left, -1, size).X + 24;
        return Math.Max(0, w - 24);
    }

    /// <summary>Studio slider (§4.3): 1px `rule` track, 2px `signal` fill, 10px square handle.</summary>
    public static void Slider(CanvasItem c, Rect2 rect, float frac, float alpha = 1f)
    {
        frac = Math.Clamp(frac, 0f, 1f);
        float midY = rect.Position.Y + rect.Size.Y / 2;
        c.DrawRect(new Rect2(rect.Position.X, midY, rect.Size.X, 1), UiTokens.Rule with { A = alpha });
        c.DrawRect(new Rect2(rect.Position.X, midY - 1, rect.Size.X * frac, 2),
            UiTokens.ProfileSignal with { A = alpha });
        c.DrawRect(new Rect2(rect.Position.X + rect.Size.X * frac - 5, midY - 5, 10, 10),
            UiTokens.Text with { A = alpha });
    }

    /// <summary>
    /// The signature density waveform (visual-direction §3): filled area in `muted`, the played
    /// portion in `signal`. Drawn as vertical slices from a normalized curve.
    /// </summary>
    public static void Waveform(CanvasItem c, Rect2 rect, float[] curve, float playedFrac,
        Color? unplayed = null, Color? played = null)
    {
        if (curve.Length == 0) return;
        Color cUnplayed = unplayed ?? UiTokens.Muted with { A = 0.55f };
        Color cPlayed = played ?? UiTokens.Signal;
        float sliceW = rect.Size.X / curve.Length;
        for (int i = 0; i < curve.Length; i++)
        {
            float h = Math.Max(1, curve[i] * rect.Size.Y);
            bool isPlayed = (i + 0.5f) / curve.Length <= playedFrac;
            c.DrawRect(new Rect2(rect.Position.X + i * sliceW, rect.End.Y - h, Math.Max(1, sliceW - 1), h),
                isPlayed ? cPlayed : cUnplayed);
        }
    }

    /// <summary>Indeterminate spinner for loading states: a single 3px arc.</summary>
    public static void Spinner(CanvasItem c, Vector2 center, float radius, Color color)
    {
        float phase = Time.GetTicksMsec() % 1000 / 1000f * Mathf.Tau;
        c.DrawArc(center, radius, phase, phase + Mathf.Tau * 0.72f, 40, color, 3, antialiased: true);
    }
}
