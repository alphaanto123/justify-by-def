using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SharedUi;

/// <summary>
/// Gemeinsame Abstände und Zentrier-Helfer für alle Plugin-Fenster (Inhalte sollen nicht an
/// Nachbarn kleben, Texte/Werte/Symbole richtig zentriert sein). Raster 4 px (bei 100 %, mit <see cref="ImGuiHelpers.GlobalScale"/>
/// bzw. der Fensterskalierung multiplizieren).
/// <list type="bullet">
/// <item><see cref="Xs"/> 4 – innerhalb eines Bausteins (Symbol↔Text in einem Chip)</item>
/// <item><see cref="Sm"/> 8 – zwischen zusammengehörigen Bausteinen (Knöpfe einer Gruppe, Zeilen einer Liste)</item>
/// <item><see cref="Md"/> 12 – Innenabstand von Zeilen/Kacheln, Abstand zwischen Gruppen</item>
/// <item><see cref="Lg"/> 16 – Fensterinnenrand, Abstand zwischen Spalten/Bereichen nebeneinander</item>
/// <item><see cref="Xl"/> 24 – zwischen großen Abschnitten</item>
/// </list>
/// Regeln: Bereiche nebeneinander immer mit <see cref="Lg"/> Abstand (bei Trennlinie je Seite <see cref="Lg"/>); Kindfenster mit Fläche
/// oder Rand immer mit Innenabstand (<c>AlwaysUseWindowPadding</c>); Texte und Symbole in Kästen über <see cref="TextIn"/> /
/// <see cref="Icon"/> zentrieren (Symbole nach Glyphengrenzen, nicht nach Zeilenhöhe).
/// </summary>
public static class Spacing
{
    public const float Xs = 4f;
    public const float Sm = 8f;
    public const float Md = 12f;
    public const float Lg = 16f;
    public const float Xl = 24f;

    /// <summary>Innenabstand des Inhalts eines Fensters (px bei 100 %).</summary>
    public static readonly Vector2 WindowPad = new(Lg, Md + 2f);

    private static float S => ImGuiHelpers.GlobalScale;

    /// <summary>Wert in Pixel (Dalamud-Skalierung; <paramref name="scale"/> = zusätzliche Fensterskalierung).</summary>
    public static float Px(float v, float scale = 1f) => v * S * scale;

    /// <summary>Senkrechter Abstand (Dummy).</summary>
    public static void Gap(float v = Md, float scale = 1f) => ImGui.Dummy(new Vector2(0, v * S * scale));

    /// <summary>Auf ganze Pixel runden (scharfe Texte/Linien).</summary>
    public static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X), MathF.Round(v.Y));

    /// <summary>Oberkante, damit etwas der Höhe <paramref name="h"/> in [top, top+height] senkrecht mittig sitzt.</summary>
    public static float MidY(float top, float height, float h) => MathF.Round(top + (height - h) / 2f);

    // ------------------------------------------------------------------ Text

    /// <summary>Text in einem Kasten zentrieren (waagerecht und senkrecht) und zeichnen; zu lange Texte werden gekürzt.</summary>
    public static void TextIn(ImDrawListPtr dl, Vector2 min, Vector2 max, string text, uint color, float pad = 0f)
    {
        var w = max.X - min.X - 2f * pad;
        if (w <= 0) return;
        var t = Widgets.Ellipsize(text, w);
        var ts = ImGui.CalcTextSize(t);
        dl.AddText(Snap(new Vector2(min.X + (max.X - min.X - ts.X) / 2f, min.Y + (max.Y - min.Y - ts.Y) / 2f)), color, t);
    }

    /// <summary>Text linksbündig (mit Abstand <paramref name="pad"/>), senkrecht mittig zwischen <paramref name="top"/> und top+height.</summary>
    public static Vector2 TextLeft(ImDrawListPtr dl, float x, float top, float height, string text, uint color)
    {
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(Snap(new Vector2(x, top + (height - ts.Y) / 2f)), color, text);
        return ts;
    }

    /// <summary>Text rechtsbündig an <paramref name="right"/>, senkrecht mittig.</summary>
    public static Vector2 TextRight(ImDrawListPtr dl, float right, float top, float height, string text, uint color)
    {
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(Snap(new Vector2(right - ts.X, top + (height - ts.Y) / 2f)), color, text);
        return ts;
    }

    // ------------------------------------------------------------------ FontAwesome-Symbole

    /// <summary>
    /// FontAwesome-Symbol optisch zentriert zeichnen: nach den Grenzen der Glyphe, nicht nach Vorschub/Zeilenhöhe (sonst sitzen
    /// Symbole je nach Form etwas zu tief/zu weit links). <paramref name="scale"/> = Faktor auf die Größe der Symbolschrift,
    /// <paramref name="sizePx"/> (falls &gt; 0) = Schriftgröße in Pixel.
    /// </summary>
    public static void Icon(ImDrawListPtr dl, Vector2 center, FontAwesomeIcon icon, uint color, float scale = 1f, float sizePx = 0f)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var font = ImGui.GetFont();
            var size = sizePx > 0 ? sizePx : font.FontSize * scale;
            var str = icon.ToIconString();
            var (gMin, gMax) = GlyphBounds(font, str, size);
            dl.AddText(font, size, Snap(center - (gMin + gMax) / 2f), color, str);
        }
    }

    /// <summary>Sichtbare Größe eines Symbols (Glyphengrenzen) bei <paramref name="scale"/>.</summary>
    public static Vector2 IconSize(FontAwesomeIcon icon, float scale = 1f)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var font = ImGui.GetFont();
            var (gMin, gMax) = GlyphBounds(font, icon.ToIconString(), font.FontSize * scale);
            return gMax - gMin;
        }
    }

    /// <summary>Symbol in einem Kasten zentrieren.</summary>
    public static void IconIn(ImDrawListPtr dl, Vector2 min, Vector2 max, FontAwesomeIcon icon, uint color, float scale = 1f) =>
        Icon(dl, (min + max) / 2f, icon, color, scale);

    private static unsafe (Vector2 Min, Vector2 Max) GlyphBounds(ImFontPtr font, string str, float size)
    {
        var k = size / MathF.Max(1f, font.FontSize);
        if (str.Length > 0)
        {
            var g = font.FindGlyph(str[0]);
            if (g != null && g->X1 > g->X0 && g->Y1 > g->Y0)
                return (new Vector2(g->X0, g->Y0) * k, new Vector2(g->X1, g->Y1) * k);
        }

        // Rückfall: Vorschub × Schriftgröße
        var ts = ImGui.CalcTextSize(str) * k;
        return (Vector2.Zero, ts);
    }
}
