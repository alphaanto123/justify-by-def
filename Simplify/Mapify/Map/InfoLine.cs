using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace Mapify.Map;

/// <summary>
/// Leiste an der Minimap wie die Server-Infoleiste des Spiels: Ortsname zuerst, danach FPS, Welt, Gehen,
/// Eorzea- und Ortszeit – mit den Originalsymbolen. Eine Zeile, bei Platzmangel wird der Ortsname gekürzt.
/// </summary>
public static class InfoLine
{
    private enum DtrIcon { None, Home, Walk }

    /// <summary>Drop: Reihenfolge, in der Info-Elemente bei Platzmangel wegfallen (1 zuerst, 0 = nie).</summary>
    private readonly record struct Segment(string Text, DtrIcon Icon, bool IsZone, int Drop = 0);

    /// <summary>Symbole der Original-Infoleiste (ui/uld/DTR_hr1.tex, Raster 4×6 Felder à 56×48).</summary>
    private const string DtrTexture = "ui/uld/DTR_hr1.tex";
    private const float CellW = 56f, CellH = 48f, TexW = 224f, TexH = 288f;

    private static (Vector2 Uv0, Vector2 Uv1) Cell(int col, int row)
        => (new Vector2(col * CellW / TexW, row * CellH / TexH), new Vector2((col + 1) * CellW / TexW, (row + 1) * CellH / TexH));

    /// <summary>Gibt es überhaupt Info-Elemente?</summary>
    public static bool AnyEnabled(Configuration cfg)
        => cfg.MinimapShowInfo && (cfg.MinimapInfoFps || cfg.MinimapInfoWorld || cfg.MinimapInfoMovement ||
                                   cfg.MinimapInfoEorzeaTime || cfg.MinimapInfoLocalTime);

    private static unsafe List<Segment> Segments(Configuration cfg, string? zone, bool info)
    {
        var list = new List<Segment>(6);
        if (!string.IsNullOrEmpty(zone)) list.Add(new Segment(zone, DtrIcon.None, true));
        if (!info) return list;

        var fw = Framework.Instance();
        if (cfg.MinimapInfoFps && fw != null)
            list.Add(new Segment($"{fw->FrameRate:0} FPS", DtrIcon.None, false, 1));

        if (cfg.MinimapInfoWorld && MapModule.ObjectTable.LocalPlayer?.CurrentWorld.ValueNullable is { } world)
            list.Add(new Segment(world.Name.ToString(), DtrIcon.Home, false, 3));

        // Wie im Original: Figur nur beim Gehen
        if (cfg.MinimapInfoMovement)
        {
            var control = Control.Instance();
            if (control != null && control->IsWalking)
                list.Add(new Segment(string.Empty, DtrIcon.Walk, false, 4));
        }

        var en = SharedUi.Loc.English;
        if (cfg.MinimapInfoEorzeaTime && fw != null)
        {
            var seconds = fw->ClientTime.IsEorzeaTimeOverridden ? fw->ClientTime.EorzeaTimeOverride : fw->ClientTime.EorzeaTime;
            var et = DateTimeOffset.FromUnixTimeSeconds(seconds);
            var glyph = (char)(en ? SeIconChar.EorzeaTimeEn : SeIconChar.EorzeaTimeDe);
            list.Add(new Segment($"{glyph} {et.Hour}:{et.Minute:00}", DtrIcon.None, false, 5));
        }

        if (cfg.MinimapInfoLocalTime)
        {
            var glyph = (char)(en ? SeIconChar.LocalTimeEn : SeIconChar.LocalTimeDe);
            list.Add(new Segment($"{glyph} {DateTime.Now:H:mm}", DtrIcon.None, false, 2));
        }

        return list;
    }

    /// <summary>
    /// Zeichnet die Leiste als Plakette (Stil wie SharedUi.Widgets.Plate), zentriert auf <paramref name="center"/>.
    /// </summary>
    public static void Draw(ImDrawListPtr dl, Vector2 center, float maxWidth, Configuration cfg, string? zone, bool info, float alpha, bool dim = false)
    {
        var segs = Segments(cfg, zone, info);
        if (segs.Count == 0) return;

        var s = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(10f, 4f) * s;
        var gap = 12f * s;
        var lineH = ImGui.GetTextLineHeight();
        var iconH = lineH * 1.15f;
        var iconW = iconH * CellW / CellH;
        var iconGap = 2f * s;

        float SegWidth(Segment g)
        {
            var w = g.Text.Length > 0 ? ImGui.CalcTextSize(g.Text).X : 0f;
            if (g.Icon != DtrIcon.None) w += iconW + (g.Text.Length > 0 ? iconGap : 0f);
            return w;
        }

        // Breite messen. Passt es nicht, behält der Ortsname mindestens die halbe Breite (oder seine volle, wenn kürzer):
        // erst fallen Info-Elemente weg (FPS, Ortszeit, Welt, Gehen, Eorzeazeit), dann wird der Ortsname mit „…“ gekürzt.
        var avail = maxWidth - pad.X * 2;
        float Total(float zoneW)
        {
            var t = 0f;
            for (var i = 0; i < segs.Count; i++)
                t += (segs[i].IsZone ? zoneW : SegWidth(segs[i])) + (i > 0 ? gap : 0f);
            return t;
        }

        var hasZone = segs[0].IsZone;
        var zoneFull = hasZone ? SegWidth(segs[0]) : 0f;
        var zoneMin = MathF.Min(zoneFull, avail * 0.5f);
        while (Total(zoneMin) > avail)
        {
            var drop = -1;
            for (var i = 0; i < segs.Count; i++)
                if (segs[i].Drop > 0 && (drop < 0 || segs[i].Drop < segs[drop].Drop)) drop = i;
            if (drop < 0) break;
            segs.RemoveAt(drop);
        }

        if (hasZone && Total(zoneFull) > avail)
        {
            var rest = Total(0f);
            var zoneText = SharedUi.Widgets.Ellipsize(segs[0].Text, MathF.Max(ImGui.CalcTextSize("…").X, avail - rest));
            segs[0] = segs[0] with { Text = zoneText };
        }

        var total = Total(hasZone ? SegWidth(segs[0]) : 0f);

        var size = new Vector2(total, lineH) + pad * 2;
        var min = center - size / 2f;
        min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));
        var max = min + size;
        var r = MathF.Min(size.Y / 2f, 7f * s);
        var p = SharedUi.Theme.P;
        dl.AddRectFilled(min + new Vector2(0, 2f * s), max + new Vector2(0, 2f * s), SharedUi.Theme.U32(new Vector4(0, 0, 0, 0.25f * alpha)), r);
        dl.AddRectFilled(min, max, SharedUi.Theme.U32(p.WindowBg with { W = 0.8f * alpha }), r);
        dl.AddRect(min, max, SharedUi.Theme.U32(SharedUi.Theme.Accent with { W = (dim ? 0.3f : 0.55f) * alpha }), r, ImDrawFlags.None, 1.2f * s);

        var wrap = MapModule.TextureProvider.GetFromGame(DtrTexture).GetWrapOrDefault();
        var x = min.X + pad.X;
        var y = min.Y + pad.Y;
        for (var i = 0; i < segs.Count; i++)
        {
            var g = segs[i];
            if (i > 0)
            {
                // Trenner nach dem Ortsnamen, sonst nur Abstand
                if (segs[i - 1].IsZone)
                    dl.AddCircleFilled(new Vector2(x + gap / 2f, y + lineH / 2f), 1.6f * s, SharedUi.Theme.U32(p.TextDim with { W = p.TextDim.W * alpha }), 8);
                x += gap;
            }

            if (g.Icon != DtrIcon.None && wrap != null)
            {
                var (uv0, uv1) = g.Icon == DtrIcon.Home ? Cell(3, 0) : Cell(2, 2);
                var iy = y + (lineH - iconH) / 2f;
                dl.AddImage(wrap.Handle, new Vector2(x, iy), new Vector2(x + iconW, iy + iconH), uv0, uv1,
                            SharedUi.Theme.U32(new Vector4(1, 1, 1, alpha)));
                x += iconW + (g.Text.Length > 0 ? iconGap : 0f);
            }
            else if (g.Icon != DtrIcon.None)
            {
                x += iconW + (g.Text.Length > 0 ? iconGap : 0f);
            }

            if (g.Text.Length > 0)
            {
                var col = g.IsZone ? p.Text : (dim ? p.TextDim : p.Text);
                // Senkrecht nach sichtbarer Schrift auf die Mitte der Zeile (wie die Symbole), Vorschub wie gemessen
                var adv = ImGui.CalcTextSize(g.Text).X;
                var ink = SharedUi.TextRenderer.InkOfCurrent(g.Text);
                dl.AddText(new Vector2(MathF.Round(x), MathF.Round(y + lineH / 2f - (ink.CapTop + ink.Baseline) / 2f)),
                           SharedUi.Theme.U32(col with { W = col.W * alpha }), g.Text);
                x += adv;
            }
        }
    }
}
