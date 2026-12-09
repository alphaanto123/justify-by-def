using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace Mapify.Map;

/// <summary>Wo der Höhenpfeil gezeichnet wird.</summary>
public enum HeightSurface
{
    Karte,
    /// <summary>Minimap samt Außenrand.</summary>
    Minimap,
    Kompass,
}

/// <summary>
/// Kleiner Pfeil an Symbolen, die deutlich über oder unter dem Spieler liegen.
/// Gilt für Aufträge, FATEs, Gruppenmitglieder und markierte Symbole – Kartensymbole aus den Spieldaten
/// und die Flagge haben keine Höhe. Eine gemeinsame Einstellung (Gruppe „Höhe“ in den Panels Karte, Minimap, Kompass).
/// </summary>
public static class HeightArrows
{
    public static bool On(Configuration cfg, HeightSurface surface) => cfg.HeightArrows && surface switch
    {
        HeightSurface.Karte => cfg.HeightArrowsOnMap,
        HeightSurface.Minimap => cfg.HeightArrowsOnMinimap,
        _ => cfg.HeightArrowsOnCompass,
    };

    /// <summary>
    /// Höhe eines Ziels oder NaN, wenn unbekannt. Kartensymbole aus den Spieldaten haben keine Höhe: ihre Weltposition
    /// kommt aus <see cref="MapContext.TextureToWorld"/> mit Y = 0 (z. B. markierte Kartensymbole), die Flagge hat Y = NaN.
    /// </summary>
    public static float TargetY(Vector3 world) => world.Y == 0f ? float.NaN : world.Y;

    /// <summary>Höhenunterschied Ziel − Spieler oder NaN, wenn unbekannt oder unter der Schwelle.</summary>
    public static float Delta(Configuration cfg, float playerY, float targetY)
    {
        if (float.IsNaN(playerY) || float.IsNaN(targetY)) return float.NaN;
        var d = targetY - playerY;
        return MathF.Abs(d) >= MathF.Max(1f, cfg.HeightArrowThreshold) ? d : float.NaN;
    }

    /// <summary>
    /// Pfeil an der rechten Seite des Symbols: oben nach oben (Ziel höher), unten nach unten (Ziel tiefer).
    /// Dunkle Kontur, damit er auf jeder Karte lesbar bleibt.
    /// </summary>
    public static void Draw(ImDrawListPtr dl, Configuration cfg, Vector2 center, float iconSize, float delta, float alpha = 1f)
    {
        if (float.IsNaN(delta) || alpha <= 0f) return;
        var sc = ImGuiHelpers.GlobalScale;
        var a = MathF.Max(4f * sc, iconSize * 0.2f) * Math.Clamp(cfg.HeightArrowScale, 0.5f, 2.5f); // halbe Breite
        var h = a * 1.15f;
        var up = delta > 0f;
        // Mittelpunkt des Pfeils an der oberen bzw. unteren rechten Ecke des Symbols
        var c = center + new Vector2(iconSize * 0.42f, (up ? -1f : 1f) * iconSize * 0.30f);
        var s = up ? -1f : 1f;
        var tip = c + new Vector2(0, s * h * 0.55f);
        var l = c + new Vector2(-a, -s * h * 0.45f);
        var r = c + new Vector2(a, -s * h * 0.45f);

        var outline = SharedUi.Theme.U32(new Vector4(0f, 0f, 0f, 0.85f * alpha));
        var o = 1.6f * sc;
        dl.AddTriangleFilled(tip + new Vector2(0, s * o * 1.6f), l + new Vector2(-o * 1.4f, -s * o), r + new Vector2(o * 1.4f, -s * o), outline);
        var col = SharedUi.ColorPalette.Resolve(cfg.HeightArrowColorSlot, cfg.HeightArrowColor);
        dl.AddTriangleFilled(tip, l, r, SharedUi.Theme.U32(col with { W = col.W * alpha }));
    }

    /// <summary>„12 Yalm höher“ bzw. „tiefer“ für Tooltips, leer ohne Höhe.</summary>
    public static string Text(float delta)
        => float.IsNaN(delta) ? "" : $"{MathF.Round(MathF.Abs(delta)):0} {SharedUi.Loc.T(delta > 0 ? "Yalm höher" : "Yalm tiefer")}";
}
