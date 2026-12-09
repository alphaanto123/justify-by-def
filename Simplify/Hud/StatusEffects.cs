using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace Simplify.Hud;

/// <summary>
/// Statuseffekte des eigenen Charakters als Bereiche links, rechts und über dem kombinierten Element.
/// Positiv = Status.StatusCategory 1, negativ = 2, „andere“ = Nahrung/Arznei, FC-Effekte, dauerhafte und sonstige Effekte.
/// Die Bereiche haben eine feste, reservierte Größe, damit das Element beim Kommen und Gehen von Effekten nicht springt.
/// </summary>
/// <summary>Anordnung der Symbole in einem Statusbereich.</summary>
public sealed class StatusFlow
{
    /// <summary>Senkrecht = erst eine Spalte füllen, dann die nächste; sonst zeilenweise.</summary>
    public bool Vertical { get; set; }

    /// <summary>Waagerecht umkehren: seitliche Bereiche beginnen außen statt am Element, der obere Bereich rechts statt links.</summary>
    public bool ReverseX { get; set; }

    /// <summary>Senkrecht umkehren: seitliche Bereiche beginnen unten statt oben, der obere Bereich oben statt am Element.</summary>
    public bool ReverseY { get; set; }
}

public static class StatusEffects
{
    public enum Kind
    {
        Buff,
        Debuff,
        Other,
    }

    private readonly record struct Entry(uint Icon, float Remaining, int Stacks, string Name, Kind Kind, uint StatusId = 0);

    private static Configuration Cfg => Plugin.Configuration;
    private static float S => HudScale.S;

    // Nahrung (48) und Arznei (49) zeigt das Spiel bei „Andere“
    private static readonly HashSet<uint> OtherIds = new() { 48, 49 };

    public static bool Active => Cfg.CombinedStatus;

    /// <summary>X-Bereich (Bildschirm), den der obere Bereich frei lässt (z. B. für die Kreis-Vitalleiste mittig darüber).</summary>
    public static (float X0, float X1)? TopHole { get; set; }

    public static StatusFlow FlowOf(StatusArea area) => area switch
    {
        StatusArea.Left => Cfg.StatusLeftFlow ??= new StatusFlow(),
        StatusArea.Right => Cfg.StatusRightFlow ??= new StatusFlow(),
        StatusArea.Bottom => Cfg.StatusBottomFlow ??= new StatusFlow(),
        _ => Cfg.StatusTopFlow ??= new StatusFlow(),
    };

    public static StatusArea AreaOf(Kind kind) => kind switch
    {
        Kind.Buff => Cfg.StatusBuffArea,
        Kind.Debuff => Cfg.StatusDebuffArea,
        _ => Cfg.StatusOtherArea,
    };

    private static bool Uses(StatusArea area) =>
        Active && (Cfg.StatusBuffArea == area || Cfg.StatusDebuffArea == area || Cfg.StatusOtherArea == area);

    private static float IconH => Cfg.StatusIconSize * S;
    private static float IconW => MathF.Round(IconH * 0.75f);
    private static float Gap => 3f * S;
    /// <summary>Abstand der Bereiche zum Körper; der Platzhalter ragt 2 px darüber hinaus, sichtbar bleiben 6 px (Spacing.Sm).</summary>
    private static float Margin => Spacing.Sm * S;
    private static float TextH => Cfg.StatusShowTimer ? MathF.Round(IconH * 0.45f) : 0f;
    private static float CellW => IconW + Gap;
    private static float CellH => IconH + TextH + Gap;

    /// <summary>Platz, den die Bereiche um das Element herum belegen (links, rechts, oben, unten).</summary>
    public static (float Left, float Right, float Top, float Bottom) Reserve()
    {
        if (!Active) return (0, 0, 0, 0);
        var side = Math.Clamp(Cfg.StatusSideColumns, 1, 12) * CellW - Gap + Margin;
        var top = Math.Clamp(Cfg.StatusTopRows, 1, 6) * CellH - Gap + Margin;
        var bottom = Math.Clamp(Cfg.StatusBottomRows, 1, 6) * CellH - Gap + Margin;
        return (Uses(StatusArea.Left) ? side : 0, Uses(StatusArea.Right) ? side : 0, Uses(StatusArea.Top) ? top : 0,
                Uses(StatusArea.Bottom) ? bottom : 0);
    }

    private static List<Entry> Collect()
    {
        var list = new List<Entry>();
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null) return list;
        foreach (var st in player.StatusList)
        {
            if (st == null || st.StatusId == 0) continue;
            if (!st.GameData.IsValid) continue;
            var row = st.GameData.Value;
            if (row.Icon == 0) continue;
            var kind = row.StatusCategory switch
            {
                1 => Kind.Buff,
                2 => Kind.Debuff,
                _ => Kind.Other,
            };
            if (row.IsFcBuff || row.IsPermanent || OtherIds.Contains(st.StatusId)) kind = Kind.Other;
            if (kind == Kind.Debuff && row.StatusCategory != 2) kind = Kind.Other;

            // Gestapelte Effekte haben ein eigenes Symbol je Stufe
            var stacks = row.MaxStacks > 0 ? st.Param : 0;
            var icon = row.Icon;
            if (row.MaxStacks > 1 && stacks > 1) icon += (uint)Math.Min(stacks, row.MaxStacks) - 1;
            list.Add(new Entry(icon, st.RemainingTime, stacks, row.Name.ExtractText(), kind, st.StatusId));
        }

        return list;
    }

    /// <summary>Bereiche um den Körper des Elements zeichnen (bodyMin/bodyMax = Rechteck von Leisten und Vitals).</summary>
    public static void Draw(ImDrawListPtr dl, Vector2 bodyMin, Vector2 bodyMax, bool layout, bool sample = false)
    {
        if (!Active) return;
        var entries = sample ? SampleEntries() : Collect();
        DrawArea(dl, StatusArea.Left, bodyMin, bodyMax, entries, layout);
        DrawArea(dl, StatusArea.Right, bodyMin, bodyMax, entries, layout);
        DrawArea(dl, StatusArea.Top, bodyMin, bodyMax, entries, layout);
        DrawArea(dl, StatusArea.Bottom, bodyMin, bodyMax, entries, layout);
    }

    private static void DrawArea(ImDrawListPtr dl, StatusArea area, Vector2 bodyMin, Vector2 bodyMax, List<Entry> all, bool layout)
    {
        if (!Uses(area)) return;
        var cfg = Cfg;
        var bodyW = bodyMax.X - bodyMin.X;
        var bodyH = bodyMax.Y - bodyMin.Y;
        int cols, rows;
        if (area is StatusArea.Top or StatusArea.Bottom)
        {
            cols = Math.Max(1, (int)((bodyW + Gap) / CellW));
            rows = Math.Clamp(area == StatusArea.Top ? cfg.StatusTopRows : cfg.StatusBottomRows, 1, 6);
        }
        else
        {
            cols = Math.Clamp(cfg.StatusSideColumns, 1, 12);
            rows = Math.Max(1, (int)((bodyH + Gap) / CellH));
        }

        var flow = FlowOf(area);

        Vector2 CellPos(int k)
        {
            int c, r;
            if (flow.Vertical)
            {
                r = k % rows;
                c = k / rows;
            }
            else
            {
                c = k % cols;
                r = k / cols;
            }

            if (flow.ReverseX) c = cols - 1 - c;
            if (flow.ReverseY) r = rows - 1 - r;
            return area switch
            {
                StatusArea.Left => new Vector2(bodyMin.X - Margin - (c + 1) * CellW + Gap, bodyMin.Y + r * CellH),
                StatusArea.Right => new Vector2(bodyMax.X + Margin + c * CellW, bodyMin.Y + r * CellH),
                StatusArea.Bottom => new Vector2(bodyMin.X + c * CellW, bodyMax.Y + Margin + r * CellH),
                _ => new Vector2(bodyMin.X + c * CellW, bodyMin.Y - Margin - (r + 1) * CellH + Gap),
            };
        }

        // Platzhalter: im Layout-Editor immer, sonst nur auf Wunsch
        if (layout || cfg.StatusShowPlaceholder)
        {
            var a = CellPos(0);
            var b = CellPos(cols * rows - 1);
            var min = Vector2.Min(a, b);
            var max = Vector2.Max(a, b) + new Vector2(IconW, IconH + TextH);
            // Ganze Zellen passen selten genau: Fläche bis an die Enden des Körpers ziehen (wie bei den Seitenbereichen)
            if (area is StatusArea.Top or StatusArea.Bottom)
            {
                min.X = MathF.Min(min.X, bodyMin.X);
                max.X = MathF.Max(max.X, bodyMax.X);
            }
            else
            {
                min.Y = MathF.Min(min.Y, bodyMin.Y);
                max.Y = MathF.Max(max.Y, bodyMax.Y);
            }
            dl.AddRectFilled(min - new Vector2(2f * S), max + new Vector2(2f * S), Theme.U32(Theme.Alpha(Theme.P.WindowBg, 0.35f)), 4f * S);
            dl.AddRect(min - new Vector2(2f * S), max + new Vector2(2f * S), Theme.U32(Theme.Alpha(Theme.P.Border, 0.6f)), 4f * S);
            if (layout)
            {
                var label = string.Join(" · ", Names(area));
                if (ImGui.CalcTextSize(label).X < max.X - min.X - 2f * Spacing.Xs * S)
                    Spacing.TextIn(dl, min, max, label, Theme.U32(Theme.P.TextDim));
            }
        }

        var k = 0;
        var cap = cols * rows;
        var hole = area == StatusArea.Top ? TopHole : null;
        bool Blocked(int i)
        {
            if (hole == null) return false;
            var x = CellPos(i).X;
            return x + IconW > hole.Value.X0 && x < hole.Value.X1;
        }

        foreach (var kind in new[] { Kind.Buff, Kind.Debuff, Kind.Other })
        {
            if (AreaOf(kind) != area) continue;
            foreach (var e in all)
            {
                if (e.Kind != kind) continue;
                while (k < cap && Blocked(k)) k++;
                if (k >= cap) return;
                DrawIcon(dl, CellPos(k++), e, area == StatusArea.Top);
            }
        }
    }

    /// <summary>Beispiel-Statuseffekte für den Layout-Editor (Schalter „Beispieldaten anzeigen“).</summary>
    private static List<Entry> SampleEntries()
    {
        var list = new List<Entry>();
        foreach (var s in Game.SampleData.Statuses)
            list.Add(new Entry(s.Icon, s.Remaining, 0, s.Name, s.Kind switch { 1 => Kind.Buff, 2 => Kind.Debuff, _ => Kind.Other }));
        return list;
    }

    private static IEnumerable<string> Names(StatusArea area)
    {
        if (Cfg.StatusBuffArea == area) yield return Loc.T("Positiv");
        if (Cfg.StatusDebuffArea == area) yield return Loc.T("Negativ");
        if (Cfg.StatusOtherArea == area) yield return Loc.T("Andere");
    }

    /// <summary>Symbol mit Restdauer; <paramref name="textAbove"/> (oberer Bereich): Restdauer über dem Symbol, das Symbol sitzt unten an der Leiste.</summary>
    private static void DrawIcon(ImDrawListPtr dl, Vector2 cell, Entry e, bool textAbove = false)
    {
        var cfg = Cfg;
        var pos = textAbove ? cell + new Vector2(0, TextH) : cell;
        var end = pos + new Vector2(IconW, IconH);
        var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(e.Icon));
        dl.AddImage(wrap.Handle, pos, end);

        if (cfg.StatusShowTimer && e.Remaining > 0.05f)
        {
            // Restdauer mittig zum Symbol, nach sichtbarer Schrift 2 px Abstand zum Symbol (über bzw. unter ihm)
            var t = FormatTime(e.Remaining);
            var auto = TextH * 0.95f;
            var ink = TextRenderer.MeasureInk(cfg.TextStatusTimer, t, auto);
            var f = ink.Width > CellW + Gap ? (CellW + Gap) / ink.Width : 1f;
            var w = CellW + Gap;
            var cx = pos.X + IconW / 2f;
            var gap = 2f * S;
            if (textAbove)
                TextRenderer.DrawAligned(dl, new Vector2(cx - w, cell.Y), new Vector2(cx + w, pos.Y - gap), t, cfg.TextStatusTimer, auto, 0.5f, 1f, 0f, f);
            else
                TextRenderer.DrawAligned(dl, new Vector2(cx - w, end.Y + gap), new Vector2(cx + w, end.Y + TextH), t, cfg.TextStatusTimer, auto, 0.5f, 0f, 0f, f);
        }

        if (ImGui.IsMouseHoveringRect(cell, cell + new Vector2(IconW, IconH + TextH)) && e.Name.Length > 0)
            Cards.StatusCard.Tooltip(e.StatusId, e.Icon, e.Name, e.Remaining, e.Stacks);
    }

    private static string FormatTime(float seconds)
    {
        if (seconds >= 3600f) return $"{(int)MathF.Ceiling(seconds / 3600f)}h";
        if (seconds >= 60f) return $"{(int)MathF.Ceiling(seconds / 60f)}m";
        return ((int)MathF.Ceiling(seconds)).ToString();
    }
}
