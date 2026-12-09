using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;

namespace Simplify.Hud.Cards;

/// <summary>
/// Gemeinsamer Rahmen und Bausteine ALLER Vorschaukarten in Simplify (Gegenstand, Kommando, Statuseffekt …).
/// Jede Art von Sache hat genau eine Karte (<see cref="Journal.JournalItems"/>, <see cref="CommandCard"/>, <see cref="StatusCard"/>);
/// alle Stellen, die etwas davon zeigen, rufen diese Karte auf. Die Karte setzt ihren eigenen Stil und ihre eigene Schrift
/// (erbt nichts vom aufrufenden Fenster).
/// </summary>
public static class Card
{
    /// <summary>Breite des Karteninhalts (px bei 100 %).</summary>
    public const float BaseWidth = 340f;

    public static float Width(float s) => BaseWidth * s;

    /// <summary>Pixel-Faktor einer Karte: Dalamud-Skalierung × Fensterskalierung.</summary>
    public static float Px(float scale) => ImGuiHelpers.GlobalScale * scale;

    /// <summary>Karte als Tooltip öffnen (mit using). Stil und Schrift sind für alle Karten gleich.</summary>
    public static IDisposable Tooltip(float scale) => new Scope(scale);

    private sealed class Scope : IDisposable
    {
        private readonly IDisposable style;
        private readonly IDisposable? font;

        public Scope(float scale)
        {
            style = Widgets.TooltipStyle(scale);
            // Feste Grundschrift: sonst gilt die gerade gepushte Schrift des Aufrufers (HUD, Raster …)
            ImGui.PushFont(UiBuilder.DefaultFont);
            font = TextRenderer.PushUi(scale, Journal.JournalWindow.BodyFont);
            ImGui.BeginTooltip();
        }

        public void Dispose()
        {
            ImGui.EndTooltip();
            font?.Dispose();
            ImGui.PopFont();
            style.Dispose();
        }
    }

    /// <summary>Kopf: Symbol (optional mit Rahmenfarbe), Name, Unterzeile, Plakette rechts oben.</summary>
    public static void Header(uint icon, string name, Vector4 nameColor, string sub, string? badge, float s, float iconSize,
                              Vector4? frame = null, bool hqIcon = false, bool dimIcon = false)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var w = Width(s);
        var pos = ImGui.GetCursorScreenPos();
        // Fehlendes Symbol (z. B. Kartensymbol ohne HiRes-Fassung) = Karte ohne Symbol statt Absturz
        ISharedImmediateTexture? tex = null;
        var hasIcon = icon != 0
                      && (Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(icon, hqIcon), out tex)
                          || (hqIcon && Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(icon), out tex)));
        if (hasIcon && tex != null)
        {
            var wrap = tex.GetWrapOrEmpty();
            var tint = dimIcon ? Theme.U32(new Vector4(0.55f, 0.55f, 0.6f, 1f)) : 0xFFFFFFFF;
            dl.AddImageRounded(wrap.Handle, pos, pos + new Vector2(iconSize), Vector2.Zero, Vector2.One, tint, 6f * s);
            if (frame is { } fc) dl.AddRect(pos, pos + new Vector2(iconSize), Theme.U32(Theme.Alpha(fc, 0.8f)), 6f * s, ImDrawFlags.None, 1.5f * s);
        }

        var tx = hasIcon ? pos.X + iconSize + 10f * s : pos.X;
        var badgeW = 0f;
        if (!string.IsNullOrEmpty(badge))
        {
            var ls = ImGui.CalcTextSize(badge);
            badgeW = ls.X + 14f * s;
            var lp = new Vector2(pos.X + w - badgeW, pos.Y);
            dl.AddRectFilled(lp, lp + new Vector2(badgeW, ls.Y + 6f * s), Theme.U32(Theme.Alpha(Theme.Accent, 0.2f)), (ls.Y + 6f * s) / 2f);
            dl.AddText(lp + new Vector2(7f * s, 3f * s), Theme.U32(Theme.Accent), badge);
        }

        var lineH = ImGui.GetTextLineHeight();
        dl.AddText(new Vector2(tx, pos.Y + 2f * s), Theme.U32(nameColor), Widgets.Ellipsize(name, w - (tx - pos.X) - badgeW - 6f * s));
        if (sub.Length > 0) dl.AddText(new Vector2(tx, pos.Y + 4f * s + lineH), Theme.U32(p.TextDim), Widgets.Ellipsize(sub, w - (tx - pos.X)));
        ImGui.Dummy(new Vector2(w, MathF.Max(hasIcon ? iconSize : 0f, lineH * (sub.Length > 0 ? 2f : 1f) + 6f * s)));
    }

    /// <summary>Merkmale als runde Plaketten (umbrechend).</summary>
    public static void Tags(IReadOnlyList<string> tags, float s)
    {
        if (tags.Count == 0) return;
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var w = Width(s);
        ImGui.Dummy(new Vector2(0, 4f * s));
        var x0 = ImGui.GetCursorScreenPos().X;
        var first = true;
        var h = ImGui.GetTextLineHeight() + 6f * s;
        foreach (var t in tags)
        {
            var text = Widgets.Ellipsize(t, w - 16f * s);
            var tw = ImGui.CalcTextSize(text).X + 16f * s;
            if (!first)
            {
                ImGui.SameLine(0, 6f * s);
                if (ImGui.GetCursorScreenPos().X + tw > x0 + w) ImGui.NewLine();
            }

            first = false;
            var tp = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(tw, h));
            dl.AddRectFilled(tp, tp + new Vector2(tw, h), Theme.U32(p.SurfaceHover), h / 2f);
            dl.AddText(tp + new Vector2(8f * s, 3f * s), Theme.U32(Theme.Mix(p.TextDim, p.Text, 0.5f)), text);
        }
    }

    /// <summary>Hauptwerte als Kacheln (Name klein, Wert groß), höchstens <paramref name="perRow"/> je Zeile.</summary>
    public static void Tiles(IReadOnlyList<(string Name, string Value)> tiles, float s, int perRow = 3)
    {
        if (tiles.Count == 0) return;
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var w = Width(s);
        var gap = 6f * s;
        var lh = ImGui.GetTextLineHeight();
        float bigH;
        using (TextRenderer.PushUi(1.25f, Journal.JournalWindow.BodyFont)) bigH = ImGui.GetTextLineHeight();
        var padX = Spacing.Md * s;
        var padY = Spacing.Sm * s;
        var tileH = padY + lh + 2f * s + bigH + padY;
        for (var row = 0; row < tiles.Count; row += perRow)
        {
            var n = Math.Min(perRow, tiles.Count - row);
            var tileW = (w - gap * (n - 1)) / n;
            ImGui.Dummy(new Vector2(0, (row == 0 ? 6f : 0f) * s));
            var tp = ImGui.GetCursorScreenPos();
            for (var i = 0; i < n; i++)
            {
                var (name, value) = tiles[row + i];
                var a = tp + new Vector2(i * (tileW + gap), 0);
                dl.AddRectFilled(a, a + new Vector2(tileW, tileH), Theme.U32(p.Surface), 8f * s);
                dl.AddRect(a, a + new Vector2(tileW, tileH), Theme.U32(Theme.Alpha(p.Border, 0.6f)), 8f * s);
                dl.AddText(Spacing.Snap(a + new Vector2(padX, padY)), Theme.U32(p.TextDim), Widgets.Ellipsize(name, tileW - 2f * padX));
                using (TextRenderer.PushUi(1.25f, Journal.JournalWindow.BodyFont))
                    dl.AddText(Spacing.Snap(a + new Vector2(padX, padY + lh + 2f * s)), Theme.U32(p.Text),
                               Widgets.Ellipsize(value, tileW - 2f * padX));
            }

            ImGui.Dummy(new Vector2(w, tileH));
        }
    }

    /// <summary>Werte als Zeilen (Name links, Wert rechts in Akzentfarbe), abwechselnd hinterlegt.</summary>
    public static void Rows(IReadOnlyList<(string Name, string Value)> rows, float s)
    {
        if (rows.Count == 0) return;
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var w = Width(s);
        ImGui.Dummy(new Vector2(0, 4f * s));
        var lineH = ImGui.GetTextLineHeight() + 6f * s;
        for (var i = 0; i < rows.Count; i++)
        {
            var rp = ImGui.GetCursorScreenPos();
            if (i % 2 == 0) dl.AddRectFilled(rp, rp + new Vector2(w, lineH), Theme.U32(Theme.Alpha(p.Surface, 0.6f)), 5f * s);
            dl.AddText(Spacing.Snap(rp + new Vector2(Spacing.Md * s, 3f * s)), Theme.U32(p.Text), rows[i].Name);
            var vw = ImGui.CalcTextSize(rows[i].Value).X;
            dl.AddText(Spacing.Snap(new Vector2(rp.X + w - vw - Spacing.Md * s, rp.Y + 3f * s)), Theme.U32(Theme.Accent), rows[i].Value);
            ImGui.Dummy(new Vector2(w, lineH));
        }
    }

    /// <summary>Umbrochener Text auf Kartenbreite (Beschreibung, Hinweise).</summary>
    public static void Text(string text, Vector4 color, float s, float gapAbove = 6f)
    {
        if (string.IsNullOrEmpty(text)) return;
        ImGui.Dummy(new Vector2(0, gapAbove * s));
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Width(s));
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>Beschreibung im gedämpften Fließtext.</summary>
    public static void Description(string text, float s)
    {
        var p = Theme.P;
        Text(text.Length > 900 ? text[..900] + " …" : text, Theme.Mix(p.TextDim, p.Text, 0.3f), s);
    }

    /// <summary>Bedienhinweis unter einer Trennlinie (Klick/Ziehen/Rechtsklick …).</summary>
    public static void Hint(string? hint, float s)
    {
        if (string.IsNullOrEmpty(hint)) return;
        ImGui.Dummy(new Vector2(0, 2f * s));
        var a = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(a, a + new Vector2(Width(s), 0), Theme.U32(Theme.P.Border), 1f);
        Text(hint, Theme.Alpha(Theme.Accent, 0.9f), s, 2f);
    }
}
