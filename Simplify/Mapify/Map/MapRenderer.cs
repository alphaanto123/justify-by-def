using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Mapify.Map;

/// <summary>Sichtbarer Bereich, in den gezeichnet wird: Rechteck oder Kreis.</summary>
public readonly record struct ViewClip(Vector2 Min, Vector2 Max, bool Circle, float Rounding = 0f)
{
    /// <summary>Umriss des Bereichs als Polygon (im Uhrzeigersinn), für Kreis und abgerundetes Rechteck.</summary>
    public List<Vector2> Outline()
    {
        var pts = new List<Vector2>();
        if (Circle)
        {
            const int segments = 72;
            for (var i = 0; i < segments; i++)
            {
                var a = i * MathF.Tau / segments;
                pts.Add(Center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * Radius);
            }

            return pts;
        }

        var r = EffectiveRounding;
        // Ecken: rechts unten, links unten, links oben, rechts oben (Winkel im Bildschirmsystem, y nach unten)
        var corners = new[]
        {
            (new Vector2(Max.X - r, Max.Y - r), 0f),
            (new Vector2(Min.X + r, Max.Y - r), MathF.PI / 2f),
            (new Vector2(Min.X + r, Min.Y + r), MathF.PI),
            (new Vector2(Max.X - r, Min.Y + r), MathF.PI * 1.5f),
        };
        const int steps = 8;
        foreach (var (c, start) in corners)
            for (var i = 0; i <= steps; i++)
            {
                var a = start + i * (MathF.PI / 2f) / steps;
                pts.Add(c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r);
            }

        return pts;
    }

    public Vector2 Center => (Min + Max) / 2f;
    public float Radius => MathF.Min(Max.X - Min.X, Max.Y - Min.Y) / 2f;

    /// <summary>Bereich, um <paramref name="inset"/> Pixel nach innen verkleinert.</summary>
    public ViewClip Shrink(float inset)
        => new(Min + new Vector2(inset), Max - new Vector2(inset), Circle, MathF.Max(0f, Rounding - inset));

    public float EffectiveRounding => MathF.Min(Rounding, MathF.Min(Max.X - Min.X, Max.Y - Min.Y) / 2f);

    public bool Contains(Vector2 p)
    {
        if (Circle) return Vector2.DistanceSquared(p, Center) <= Radius * Radius;
        if (p.X < Min.X || p.Y < Min.Y || p.X > Max.X || p.Y > Max.Y) return false;
        var r = EffectiveRounding;
        if (r <= 0) return true;
        var inner = Vector2.Clamp(p, Min + new Vector2(r), Max - new Vector2(r));
        return Vector2.DistanceSquared(p, inner) <= r * r;
    }

    /// <summary>Zieht einen Punkt außerhalb des Bereichs an den Rand (für Flagge/Quest-Marker auf der Minimap).</summary>
    public Vector2 ClampToEdge(Vector2 p, float inset)
    {
        if (Circle)
        {
            var fromCenter = p - Center;
            var r = Radius - inset;
            return fromCenter.LengthSquared() > r * r ? Center + Vector2.Normalize(fromCenter) * r : p;
        }

        var clamped = Vector2.Clamp(p, Min + new Vector2(inset), Max - new Vector2(inset));
        var rr = EffectiveRounding - inset;
        if (rr <= 0) return clamped;
        // In den abgerundeten Ecken auf den Eckbogen ziehen
        var innerMin = Min + new Vector2(EffectiveRounding);
        var innerMax = Max - new Vector2(EffectiveRounding);
        var corner = Vector2.Clamp(clamped, innerMin, innerMax);
        var d = clamped - corner;
        return d.LengthSquared() > rr * rr ? corner + Vector2.Normalize(d) * rr : clamped;
    }
}

/// <summary>
/// Abbildung Kartentextur → Bildschirm: TexCenter liegt bei ScreenCenter,
/// Scale = Bildschirmpixel pro Texturpixel, Rotation in Radiant (im Uhrzeigersinn auf dem Bildschirm).
/// </summary>
public struct MapView
{
    public Vector2 ScreenCenter;
    public Vector2 TexCenter;
    public float Scale;
    public float Rotation;

    public readonly Vector2 ToScreen(Vector2 tex) => ScreenCenter + Rotate(tex - TexCenter, Rotation) * Scale;
    public readonly Vector2 ToTexture(Vector2 screen) => TexCenter + Rotate((screen - ScreenCenter) / Scale, -Rotation);

    public static Vector2 Rotate(Vector2 v, float angle)
    {
        var (s, c) = MathF.SinCos(angle);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }
}

/// <summary>Zeichnet Kartentextur und alle Ebenen. Wird von Vollbild-Karte und Minimap gemeinsam genutzt.</summary>
public static class MapRenderer
{
    public const uint FlagIconId = 60561;

    private static readonly uint ColPartyFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.30f, 0.65f, 1.00f, 1f));
    private static readonly uint ColOutline = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.85f));
    private static readonly uint ColShadow = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.45f));
    private static readonly uint ColWhite = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f));
    private static readonly uint ColFateArea = ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.45f, 0.15f, 0.16f));
    private static readonly uint ColFateBorder = ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.45f, 0.15f, 0.70f));
    private static readonly uint ColQuestArea = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.80f, 0.20f, 0.15f));
    private static readonly uint ColQuestAreaHighlight = ImGui.ColorConvertFloat4ToU32(new Vector4(1.00f, 0.80f, 0.20f, 0.30f));

    /// <summary>Auftrag, der auf der großen Karte hervorgehoben wird (Quest-ID wie im Spiel, 0 = keiner).</summary>
    public static uint HighlightQuestId;
    /// <summary>Beginn der Hervorhebung (Sekunden, Environment.TickCount64 / 1000).</summary>
    public static double HighlightStart;
    /// <summary>So lange pulsiert die Hervorhebung, danach bleibt ein ruhiger Leuchtring.</summary>
    private const double HighlightPulseSeconds = 8.0;

    /// <summary>Name des hervorgehobenen Auftrags (Ersatz, falls die Nummer nicht zu den Markern passt).</summary>
    public static string? HighlightTitle;

    /// <summary>Auftragssymbol unter der Maus auf der großen Karte (letztes Bild), für das Kontextfenster beim Klick.</summary>
    public static QuestMarker? HoveredQuest { get; private set; }
    /// <summary>Auftrag, zu dem der zuletzt von <see cref="DrawLayers"/> gelieferte Tooltip gehört (Symbol oder Auftragsbereich), sonst null.
    /// Aufrufer zeigen dann die Auftragskarte statt des Texts.</summary>
    public static QuestMarker? TooltipQuest { get; private set; }
    /// <summary>Weitere Aufträge, deren Bereiche an derselben Stelle liegen (Namen, für die Auftragskarte).</summary>
    public static List<string> TooltipQuestOthers { get; } = new();

    /// <summary>Symbol unter der Maus auf der großen Karte (für Mittelklick = markieren), sonst null.</summary>
    public static (uint MapId, Vector3 World, uint IconId, string Label)? HoverPick { get; private set; }
    /// <summary>Bild, in dem <see cref="HoverPick"/> ermittelt wurde.</summary>
    public static int HoverPickFrame { get; private set; } = -1;
    /// <summary>Symbol unter der Maus auf der Minimap (aus dem gerade gezeichneten Bild), für Mittelklick.</summary>
    public static (uint MapId, Vector3 World, uint IconId, string Label)? MinimapHoverPick { get; private set; }
    /// <summary>Beginn des Aufleuchtens nach dem Markieren (Sekunden).</summary>
    public static double FocusStart { get; set; }
    /// <summary>Bild, in dem <see cref="HoveredQuest"/> ermittelt wurde.</summary>
    public static int HoveredQuestFrame { get; private set; } = -1;

    public static void StartHighlight(uint questId, string? title)
    {
        HighlightQuestId = questId;
        HighlightTitle = title;
        HighlightStart = Environment.TickCount64 / 1000.0;
    }

    /// <summary>Fokusziele der Karte <paramref name="mapId"/>: markiertes Symbol (MapPin) und Flagge, als (Welt, Symbol).</summary>
    public static unsafe System.Collections.Generic.List<(Vector3 World, uint IconId, string Label, bool IsFlag)> FocusTargets(uint mapId)
    {
        var list = new System.Collections.Generic.List<(Vector3, uint, string, bool)>(2);
        if (MapPin.Active && MapPin.MapId == mapId) list.Add((MapPin.World, MapPin.IconId, MapPin.Label, false));
        var agent = AgentMap.Instance();
        if (agent != null && agent->FlagMarkerCount > 0)
        {
            var flag = agent->FlagMapMarkers[0];
            if (flag.MapId == mapId) list.Add((new Vector3(flag.XFloat, float.NaN, flag.YFloat), FlagIconId, SharedUi.Loc.T("Flagge"), true));
        }

        return list;
    }

    /// <summary>
    /// Fokusziele zeichnen: auf der großen Karte und innerhalb der Minimap ein pulsierendes Leuchten um das Symbol;
    /// liegt ein Ziel außerhalb der Minimap und zeigt kein Außenrand es, sitzt es am Rand mit Pfeil in seine Richtung.
    /// </summary>
    private static void DrawFocusTargets(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip, in ViewClip inner,
                                         Configuration cfg, bool minimap, bool ringTakesOver, float iconSize, float playerY = float.NaN)
    {
        foreach (var (world, icon, _, isFlag) in FocusTargets(map.MapId))
        {
            var delta = isFlag ? float.NaN : HeightArrows.Delta(cfg, playerY, HeightArrows.TargetY(world));
            var w = float.IsNaN(world.Y) ? world with { Y = 0 } : world;
            var p = view.ToScreen(map.WorldToTexture(w));
            var size = iconSize * (isFlag ? 1.2f : 1f) * cfg.IconSizeFactor(icon, minimap);
            if (inner.Contains(p))
            {
                // Leuchten nur, wenn es ganz in den Ausschnitt passt (am Rand nur das angeschnittene Symbol)
                if (!minimap || FullyInside(clip, p, size * 0.62f * 2.4f)) DrawFocus(dl, p, size);
                DrawIcon(dl, icon, p, size);
                if (!minimap || FullyInside(clip, p, size * 0.75f)) HeightArrows.Draw(dl, cfg, p, size, delta);
                continue;
            }

            if (!minimap || ringTakesOver) continue;
            // Am Minimap-Rand, etwas größer, mit Pfeil nach außen
            var dir = p - clip.Center;
            if (dir.LengthSquared() < 1f) continue;
            dir = Vector2.Normalize(dir);
            var big = size * 1.25f;
            var edge = clip.ClampToEdge(p, big / 2f + 2f * ImGuiHelpersScale);
            DrawFocus(dl, edge, big);
            DrawIcon(dl, icon, edge, big);
            HeightArrows.Draw(dl, cfg, edge, big, delta);
            DrawFocusArrow(dl, edge + dir * (big / 2f + 2f * ImGuiHelpersScale), dir, 7f * ImGuiHelpersScale);
        }
    }

    private static readonly Vector4 FocusGold = new(1.00f, 0.82f, 0.25f, 1f);

    /// <summary>Dauerhaftes Fokus-Leuchten: Schein, Ring und langsam nach außen laufende Welle (anfangs kräftiger).</summary>
    public static void DrawFocus(ImDrawListPtr dl, Vector2 p, float size, float alpha = 1f)
    {
        var t = Environment.TickCount64 / 1000.0;
        var sc = ImGuiHelpersScale;
        var r = size * 0.62f;
        uint C(float a) => ImGui.ColorConvertFloat4ToU32(FocusGold with { W = a * alpha });
        dl.AddCircleFilled(p, r * 1.3f, C(0.18f), 32);
        dl.AddCircle(p, r * 1.15f, C(0.95f), 32, 2f * sc);
        var fresh = t - FocusStart < 3.0;
        var period = fresh ? 1.0 : 1.8;
        for (var i = 0; i < (fresh ? 2 : 1); i++)
        {
            var phase = (float)((t + i * period / 2) % period / period);
            dl.AddCircle(p, r * (1.15f + phase * 1.2f), C((1f - phase) * (fresh ? 0.9f : 0.6f)), 40, 2f * sc);
        }
    }

    /// <summary>Fokus-Leuchten um eine Listenzeile (markierter Auftrag in Auftragsliste/Journal): Schein, Rahmen, Welle.</summary>
    public static void DrawFocusRect(ImDrawListPtr dl, Vector2 min, Vector2 max, float rounding)
    {
        var t = Environment.TickCount64 / 1000.0;
        var sc = ImGuiHelpersScale;
        uint C(float a) => ImGui.ColorConvertFloat4ToU32(FocusGold with { W = a });
        dl.AddRectFilled(min, max, C(0.12f), rounding);
        dl.AddRect(min, max, C(0.9f), rounding, ImDrawFlags.None, 1.6f * sc);
        var fresh = t - FocusStart < 3.0;
        var period = fresh ? 1.0 : 1.8;
        var phase = (float)(t % period / period);
        var grow = new Vector2(phase * 5f * sc);
        dl.AddRect(min - grow, max + grow, C((1f - phase) * (fresh ? 0.8f : 0.45f)), rounding + grow.X, ImDrawFlags.None, 1.4f * sc);
    }

    /// <summary>Gefüllter Richtungspfeil (Spitze bei <paramref name="tip"/>) in Fokusfarbe mit dunkler Kontur.</summary>
    public static void DrawFocusArrow(ImDrawListPtr dl, Vector2 tip, Vector2 dir, float len, float alpha = 1f)
    {
        var side = new Vector2(-dir.Y, dir.X) * len * 0.7f;
        var back = tip - dir * len;
        dl.AddTriangleFilled(tip + dir * 1.5f, back - side * 1.2f - dir * 1f, back + side * 1.2f - dir * 1f, ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, 0.6f * alpha)));
        dl.AddTriangleFilled(tip, back - side, back + side, ImGui.ColorConvertFloat4ToU32(FocusGold with { W = alpha }));
    }

    /// <summary>Leuchten hinter einem Symbol: weicher Schein, ruhiger Ring und anfangs pulsierende Wellen.</summary>
    private static void DrawHighlight(ImDrawListPtr dl, Vector2 p, float size)
    {
        var t = Environment.TickCount64 / 1000.0 - HighlightStart;
        var gold = new Vector4(1.00f, 0.82f, 0.25f, 1f);
        var r = size * 0.62f;
        dl.AddCircleFilled(p, r * 1.35f, ImGui.ColorConvertFloat4ToU32(gold with { W = 0.22f }), 32);
        dl.AddCircleFilled(p, r * 1.05f, ImGui.ColorConvertFloat4ToU32(gold with { W = 0.28f }), 32);
        dl.AddCircle(p, r * 1.15f, ImGui.ColorConvertFloat4ToU32(gold with { W = 0.9f }), 32, 2f * ImGuiHelpersScale);
        if (t < 0 || t > HighlightPulseSeconds) return;
        for (var i = 0; i < 2; i++)
        {
            var phase = (float)((t + i * 0.6) % 1.2 / 1.2);
            var a = (1f - phase) * 0.85f;
            dl.AddCircle(p, r * (1.15f + phase * 1.8f), ImGui.ColorConvertFloat4ToU32(gold with { W = a }), 40, 2.5f * ImGuiHelpersScale);
        }
    }
    private static readonly uint ColLink = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.86f, 0.45f, 1f));
    private static readonly uint ColLabel = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.97f, 0.88f, 1f));

    /// <summary>Kartentextur (mit optionalem Pergament-Hintergrund) in den Clip-Bereich zeichnen.</summary>
    public static void DrawMapTexture(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip, float alpha = 1f, bool minimap = false)
    {
        var col = ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, alpha));
        // UI-Rework: Farbthema (umgefärbte Textur, solange sie noch berechnet wird: Original)
        var cfgStyle = MapModule.Configuration;
        var theme = MapStyle.ActiveTheme(cfgStyle, minimap);
        var accent = cfgStyle.MapThemeAccent is { W: > 0 } ac ? ac : MapStyle.DefaultAccent(theme);
        if (map.BackgroundPath != null)
        {
            var bg = MapStyle.Get(map.BackgroundPath, theme, accent, cfgStyle.MapThemeStrength)
                     ?? MapModule.TextureProvider.GetFromGame(map.BackgroundPath).GetWrapOrDefault();
            if (bg != null)
                DrawTexture(dl, bg, view, clip, col);
        }

        var tex = MapStyle.Get(map.TexturePath, theme, accent, cfgStyle.MapThemeStrength)
                  ?? MapModule.TextureProvider.GetFromGame(map.TexturePath).GetWrapOrDefault();
        if (tex != null)
            DrawTexture(dl, tex, view, clip, col);
    }

    private static void DrawTexture(ImDrawListPtr dl, IDalamudTextureWrap tex, in MapView view, in ViewClip clip, uint col)
    {
        if (!clip.Circle && clip.Rounding <= 0f)
        {
            // Ganze Textur als (ggf. gedrehtes) Viereck; das Clip-Rect schneidet den Rest ab.
            var s = MapContext.TextureSize;
            dl.AddImageQuad(tex.Handle,
                view.ToScreen(new Vector2(0, 0)), view.ToScreen(new Vector2(s, 0)),
                view.ToScreen(new Vector2(s, s)), view.ToScreen(new Vector2(0, s)),
                new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), col);
            return;
        }

        // Kreis bzw. abgerundetes Rechteck als Dreiecksfächer, UVs pro Eckpunkt aus der Rücktransformation.
        var outline = clip.Outline();
        var c = clip.Center;
        var uvC = view.ToTexture(c) / MapContext.TextureSize;
        for (var i = 0; i < outline.Count; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            var uvA = view.ToTexture(a) / MapContext.TextureSize;
            var uvB = view.ToTexture(b) / MapContext.TextureSize;
            dl.AddImageQuad(tex.Handle, c, a, b, b, uvC, uvA, uvB, uvB, col);
        }
    }

    /// <summary>Alle Ebenen (Marker, FATEs, Quests, Gruppe, Flagge, Spieler) zeichnen.
    /// Gibt einen Tooltip-Text für das Element unter der Maus zurück (oder null).</summary>
    public static unsafe string? DrawLayers(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip,
                                            Configuration cfg, bool clampImportant, Vector2? mouse, MapCache? maps = null)
    {
        string? tooltip = null;
        string? areaTooltip = null;
        var bestDist = float.MaxValue;
        QuestMarker? hoverQuest = null;
        var hoverQuestDist = float.MaxValue;
        if (!clampImportant)
        {
            HoveredQuest = null;
            HoveredQuestFrame = ImGui.GetFrameCount();
        }

        // Nur übernehmen, wenn das Auftragssymbol auch das nächste Element unter der Maus ist
        QuestMarker? tooltipQuest = null;
        (uint, Vector3, uint, string)? pick = null;
        var areaQuests = new List<(QuestMarker Q, int Rank, float Radius)>();
        string? Finish()
        {
            IconClip = null;
            if (!clampImportant && hoverQuest != null && hoverQuestDist <= bestDist) HoveredQuest = hoverQuest;
            if (!clampImportant)
            {
                HoverPick = pick;
                HoverPickFrame = ImGui.GetFrameCount();
            }
            else MinimapHoverPick = pick;

            if (tooltip != null)
            {
                TooltipQuest = tooltipQuest;
                TooltipQuestOthers.Clear();
                return tooltip;
            }

            // Kein Symbol getroffen: Auftragsbereich unter der Maus vor Gebietsflächen. Bei überlappenden Bereichen gewinnt
            // der geöffnete Auftrag, dann angenommene Aufträge, dann der kleinste Bereich (fremder
            // Bereich überdeckte den geöffneten Auftrag); die übrigen nennt die Karte unten.
            TooltipQuestOthers.Clear();
            if (areaQuests.Count == 0)
            {
                TooltipQuest = null;
                return areaTooltip;
            }

            areaQuests.Sort((a, b) => a.Rank != b.Rank ? b.Rank.CompareTo(a.Rank) : a.Radius.CompareTo(b.Radius));
            var primary = areaQuests[0].Q;
            for (var i = 1; i < areaQuests.Count; i++)
            {
                var other = areaQuests[i].Q;
                var name = Quests.QuestSteps.For(other).Name ?? other.Text;
                if (!string.IsNullOrWhiteSpace(name) && !TooltipQuestOthers.Contains(name)) TooltipQuestOthers.Add(name);
            }

            TooltipQuest = primary;
            return string.IsNullOrEmpty(primary.Text) ? " " : primary.Text;
        }
        // UI-Rework: Grundgröße getrennt für Karte und Minimap; je Symbol kommt noch cfg.IconSizeFactor hinzu
        var iconSize = 24f * cfg.BaseIconScale(clampImportant) * ImGuiHelpersScale;
        // Auf der Minimap Symbole nur zeigen, wenn sie vollständig innerhalb des Rahmens liegen
        // Minimap: Symbole bleiben sichtbar, solange ihre Mitte im Ausschnitt liegt, und werden an der Kante angeschnitten
        // (wirkt natürlicher und schließt die Lücke zum Außenrand)
        var inner = clip;
        IconClip = clampImportant ? clip : null;

        void Hover(Vector2 p, float radius, string text, uint pickIcon = 0, Vector3 pickWorld = default, uint pickMap = 0)
        {
            if (mouse is not { } m || (string.IsNullOrWhiteSpace(text) && pickIcon == 0)) return;
            var d = Vector2.Distance(m, p);
            if (d <= radius && d < bestDist)
            {
                bestDist = d;
                tooltip = string.IsNullOrWhiteSpace(text) ? null : text;
                tooltipQuest = null;
                pick = pickIcon != 0 ? (pickMap != 0 ? pickMap : map.MapId, pickWorld, pickIcon, (text ?? "").Split('\n')[0]) : null;
            }
        }

        void HoverQuest(Vector2 p, float radius, in QuestMarker q)
        {
            if (mouse is not { } m) return;
            var d = Vector2.Distance(m, p);
            if (d <= radius && d < bestDist)
            {
                bestDist = d;
                tooltip = string.IsNullOrEmpty(q.Text) ? " " : q.Text;
                tooltipQuest = q;
                pick = q.IconId != 0 ? (q.MapId, q.Position, q.IconId, q.Text) : null;
            }
        }

        var onCurrentMap = MapModule.ClientState.MapId == map.MapId;

        // Höhenpfeile: nur auf der Karte, auf der der Spieler steht
        var playerY = onCurrentMap && HeightArrows.On(cfg, clampImportant ? HeightSurface.Minimap : HeightSurface.Karte)
                      && MapModule.ObjectTable.LocalPlayer is { } heightPlayer ? heightPlayer.Position.Y : float.NaN;

        // Pfeil an ein Symbol hängen; auf der Minimap nur, wenn er nicht über den Rand ragt
        float HeightMark(Vector2 p, float size, float worldY)
        {
            var delta = HeightArrows.Delta(cfg, playerY, worldY);
            if (!float.IsNaN(delta) && (!clampImportant || FullyInside(inner, p, size * 0.75f)))
                HeightArrows.Draw(dl, cfg, p, size, delta);
            return delta;
        }

        // ---- Gebietsflächen (Regions-/Weltkarte) ----
        // Regionskarten bestehen aus einem Hintergrund plus je Gebiet einem großen Marker-Icon,
        // das die Gebietsfläche zeigt. Diese Icons werden im Kartenmaßstab gezeichnet, nicht als Symbol.
        // Genau eine Fläche ist „gehovert“: pixelgenau über den Alphakanal, die oberste gewinnt.
        var hoveredAreaIndex = mouse is { } mm ? HitTestAreaIndex(map, view, mm) : -1;
        var hoveredLinkIndex = mouse is { } ml ? HitTestLinkIndex(map, view, ml, cfg) : -1;
        // Weltkarte: nachgezeichnete Regionsgrenzen (immer sichtbar, Auswahlfarbe beim Hover)
        DrawWorldRegions(dl, map, view, hoveredLinkIndex);

        // Drei Durchgänge: erst die Ränder aller anderen Gebiete, dann der (goldene) Rand des gehoverten Gebiets,
        // zuletzt alle Flächen in der Originalreihenfolge (das gehoverte in Auswahlfarbe).
        // So überdeckt kein Rand ein angrenzendes Gebiet, und wo sich Flächen in den Spieldaten leicht
        // überlappen (z. B. Tiefer Wald / Südwald), entsteht ein sauberer Schnitt statt Überlagerung –
        // unabhängig davon, welches Gebiet gerade gehovert ist.
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < map.Markers.Count; i++)
            {
                var hovered = i == hoveredLinkIndex;
                if (pass == 0 && hovered) continue;
                if (pass == 1 && !hovered) continue;
                var m = map.Markers[i];
                if (GetAreaIconSize(m.IconId) is not { } areaSize) continue;
                var p = view.ToScreen(m.TexPos);
                DrawAreaIcon(dl, m.IconId, p, areaSize * view.Scale, hovered, outline: pass != 2, fill: pass == 2);
            }
        }

        // Hervorhebung für verknüpfte Ziele ohne Gebietsfläche (Weltkarte: Regionsbereich, sonst Ring um den Marker)
        if (hoveredLinkIndex >= 0 && GetAreaIconSize(map.Markers[hoveredLinkIndex].IconId) == null && WorldRegions.For(map.MapId) == null)
        {
            var hm = map.Markers[hoveredLinkIndex];
            if (hm.Region is { } r)
            {
                var rmin = view.ToScreen(new Vector2(r.X, r.Y));
                var rmax = view.ToScreen(new Vector2(r.X + r.Z, r.Y + r.W));
                dl.AddRectFilled(rmin, rmax, ColHighlightFill, 10f);
                dl.AddRect(rmin, rmax, ColHighlightLine, 10f, ImDrawFlags.None, 2.5f);
            }
            else if (HasLinkRects(map.MapId, hoveredLinkIndex))
            {
                // Übergang mit Namensplakette/Auftrags-Plakette: Auswahl auf den Plaketten, nicht um den Marker
                var pad = 3f * ImGuiHelpersScale;
                foreach (var lr in LinkHitRects)
                {
                    if (lr.MapId != map.MapId || lr.Index != hoveredLinkIndex) continue;
                    dl.AddRectFilled(lr.Min - new Vector2(pad), lr.Max + new Vector2(pad), ColHighlightFill, 8f * ImGuiHelpersScale);
                    dl.AddRect(lr.Min - new Vector2(pad), lr.Max + new Vector2(pad), ColHighlightLine, 8f * ImGuiHelpersScale, ImDrawFlags.None, 2.5f);
                }
            }
            else
            {
                var hp = view.ToScreen(hm.TexPos);
                var rad = hm.IsLabelOnly ? ImGui.CalcTextSize(hm.Label).X / 2f + 10f : iconSize * 0.8f;
                dl.AddCircleFilled(hp, rad, ColHighlightFill, 48);
                dl.AddCircle(hp, rad, ColHighlightLine, 48, 2.5f);
            }
        }

        // Gleiche Beschriftung nah beieinander nur einmal zeigen (z. B. Fläche + Namensmarker desselben Gebiets)
        var drawnLabels = new List<(string Text, Vector2 Pos)>();
        // Ortsnamen in eigener, größerer Schrift; Namen an Symbolen erst danach, nur wo Platz ist
        var labelStyle = cfg.PlaceNameStyle;
        var labelLook = SharedUi.FontPalette.IsKnown(cfg.PlaceNameFontSlot) ? SharedUi.FontPalette.Get(cfg.PlaceNameFontSlot!) : null;
        var labelBase = labelLook is { Size: > 0 } ? labelLook.Size * ImGuiHelpersScale : ImGui.GetFontSize();
        var labelFont = LabelFont.Push(labelBase * Math.Clamp(cfg.PlaceNameScale, 0.8f, 2f) * (clampImportant ? 0.9f : 1f) * cfg.LayerScale(MapLayer.PlaceNames, clampImportant),
                                       labelLook?.Font ?? SharedUi.TextFont.Axis);
        LabelRects.Clear();
        IconNames.Clear();
        var showIconNames = cfg.ShowIconNames && cfg.ShowLayer(MapLayer.PlaceNames, clampImportant) && view.Scale >= 0.35f;

        // ---- Statische Marker / Ortsnamen ----
        // Verweise auf andere Karten (Gebiete auf Regions-/Weltkarte) werden immer gezeigt, da man darüber navigiert.
        var hasWorldRegions = WorldRegions.For(map.MapId) != null;
        // Aufträge in Nachbargebieten: Symbole in die Plakette des Übergangs (wie die Originalkarte)
        NeighborIcons.Clear();
        NeighborNames.Clear();
        var recordLinks = !clampImportant;
        if (recordLinks) LinkHitRectsNext.Clear();
        if (cfg.ShowLayer(MapLayer.QuestMarkers, clampImportant))
        {
            var nSurface = clampImportant ? MarkerSurface.Minimap : MarkerSurface.Karte;
            foreach (var v in NeighborQuests.For(map))
            {
                if (!cfg.KindVisible(v.Kind, nSurface)) continue;
                if (!NeighborIcons.TryGetValue(v.MarkerIndex, out var icons)) NeighborIcons[v.MarkerIndex] = icons = new List<(uint Id, float Scale)>();
                var nScale = cfg.BaseIconScale(clampImportant) * cfg.IconSizeFactor(v.Quest.IconId, clampImportant)
                             * cfg.LayerScale(MapLayer.QuestMarkers, clampImportant) * cfg.KindScale(v.Kind, nSurface);
                if (!icons.Exists(e => e.Id == v.Quest.IconId) && icons.Count < 4) icons.Add((v.Quest.IconId, nScale));
                NeighborNames[v.MarkerIndex] = (NeighborNames.TryGetValue(v.MarkerIndex, out var n) ? n : "") + "\n" + v.Quest.Text;
            }
        }

        for (var i = 0; i < map.Markers.Count; i++)
        {
            var m = map.Markers[i];
            var isLink = m.LinkMapId != 0;
            if (hasWorldRegions && isLink && !string.IsNullOrEmpty(m.Label))
            {
                // Weltkarte: Regionsname immer sichtbar als Plakette statt Stecknadel + Tooltip
                DrawRegionLabel(dl, view.ToScreen(m.TexPos), m.Label, i == hoveredLinkIndex);
                continue;
            }
            if (!isLink && !cfg.ShowLayer(MapLayer.MapMarkers, clampImportant) && !cfg.ShowLayer(MapLayer.PlaceNames, clampImportant)) continue;
            var p = view.ToScreen(m.TexPos);
            var linkHint = isLink ? "\n" + SharedUi.Loc.T("(Klicken zum Öffnen)") : string.Empty;
            NeighborIcons.TryGetValue(i, out var questIcons);
            if (NeighborNames.TryGetValue(i, out var questNames)) linkHint = questNames + linkHint;

            if (GetAreaIconSize(m.IconId) is { } areaSize)
            {
                // Name des Gebiets mittig auf die Fläche
                if (string.IsNullOrEmpty(m.Label) || !clip.Contains(p)) continue;
                if (LabelSeen(drawnLabels, m.Label, p)) continue;
                DrawPlaceLabel(dl, p, LabelAlign.Center, m.Label, isLink ? ColLink : ColLabel, labelStyle, i == hoveredAreaIndex || i == hoveredLinkIndex);
                // Fläche unter der Maus: Tooltip nur, wenn kein Symbol darüber getroffen wird
                if (i == hoveredAreaIndex || i == hoveredLinkIndex)
                    areaTooltip = m.Label + linkHint;

                continue;
            }

            if (!inner.Contains(p)) continue;

            if (m.IsLabelOnly)
            {
                if (!isLink && (!cfg.ShowLayer(MapLayer.PlaceNames, clampImportant) || view.Scale < 0.2f)) continue;
                var size = ImGui.CalcTextSize(m.Label);
                if (LabelSeen(drawnLabels, m.Label, p)) continue;
                var lr = DrawPlaceLabel(dl, p, LabelAlign.Center, m.Label, isLink ? ColLink : ColLabel, labelStyle, isLink && i == hoveredLinkIndex, icons: questIcons);
                if (isLink) AddLinkRect(recordLinks, map.MapId, i, lr);
                if (isLink) Hover(p, MathF.Max(size.X, size.Y) / 2f + 4f, m.Label + linkHint);
            }
            else if (cfg.ShowLayer(MapLayer.MapMarkers, clampImportant) || isLink)
            {
                if (!IconRegistry.Allow(cfg, m.IconId, clampImportant, m.Label, IconCategory.Kartensymbol)) continue;
                var mSize = iconSize * cfg.IconSizeFactor(m.IconId, clampImportant) * cfg.LayerScale(MapLayer.MapMarkers, clampImportant);
                DrawIcon(dl, m.IconId, p, mSize);
                Hover(p, mSize / 2f, m.Label + linkHint, m.IconId, map.TextureToWorld(m.TexPos));
                // Aufträge dahinter: kleine Plakette mit ihren Symbolen unter dem Übergangssymbol
                if (questIcons is { Count: > 0 })
                    AddLinkRect(recordLinks, map.MapId, i, DrawIconPlate(dl, p + new Vector2(0, mSize / 2f + 2f * ImGuiHelpersScale), questIcons, ImGui.GetFontSize() * 1.15f));
                if (showIconNames && !string.IsNullOrEmpty(m.Label))
                    IconNames.Add((p, m.Orientation, m.Label, isLink ? ColLink : ColLabel, isLink ? i : -1));
            }
        }

        // Namen neben Kartensymbolen (Seite aus den Spieldaten), nur wenn sie keinen anderen Namen verdecken
        foreach (var (p, orientation, text, color, linkIndex) in IconNames)
        {
            if (LabelSeen(drawnLabels, text, p)) continue;
            var gap = iconSize / 2f + 3f * ImGuiHelpersScale;
            var (anchor, align) = orientation switch
            {
                1 => (p - new Vector2(gap, 0), LabelAlign.Left),
                3 => (p - new Vector2(0, gap), LabelAlign.Above),
                4 => (p + new Vector2(0, gap), LabelAlign.Below),
                _ => (p + new Vector2(gap, 0), LabelAlign.Right),
            };
            var nr = DrawPlaceLabel(dl, anchor, align, text, color, labelStyle, linkIndex >= 0 && linkIndex == hoveredLinkIndex, skipIfOverlapping: true);
            if (linkIndex >= 0) AddLinkRect(recordLinks, map.MapId, linkIndex, nr);
        }

        labelFont?.Dispose();
        if (recordLinks)
        {
            LinkHitRects.Clear();
            LinkHitRects.AddRange(LinkHitRectsNext);
        }

        var surface = clampImportant ? MarkerSurface.Minimap : MarkerSurface.Karte;
        // Minimap mit Außenrand: Ziele außerhalb des Ausschnitts stehen auf dem Rand statt innen am Kreis
        var ringTakesOver = clampImportant && cfg.MinimapRingMode != MinimapRingMode.Aus;

        // ---- FATEs ----
        if (cfg.ShowLayer(MapLayer.Fates, clampImportant) && cfg.KindVisible(MarkerKind.Fate, surface) && onCurrentMap)
        {
            foreach (var fate in MapModule.FateTable)
            {
                if (fate.TerritoryType.RowId != map.TerritoryId) continue;
                var p = view.ToScreen(map.WorldToTexture(fate.Position));
                var radius = fate.Radius * map.Scale * view.Scale;
                if (radius > 4f)
                {
                    dl.AddCircleFilled(p, radius, ColFateArea, 48);
                    dl.AddCircle(p, radius, ColFateBorder, 48, 1.5f);
                }

                if (!inner.Contains(p)) continue;
                var icon = fate.MapIconId != 0 ? fate.MapIconId : fate.IconId;
                if (!IconRegistry.Allow(cfg, icon, clampImportant, fate.Name.ToString(), IconCategory.Fate)) continue;
                var fSize = iconSize * 1.1f * cfg.IconSizeFactor(icon, clampImportant) * cfg.KindScale(MarkerKind.Fate, surface);
                DrawIcon(dl, icon, p, fSize);
                var fDelta = HeightMark(p, fSize, fate.Position.Y);
                var remaining = TimeSpan.FromSeconds(Math.Max(0, fate.TimeRemaining));
                Hover(p, fSize / 2f,
                      $"{fate.Name} (Lv. {fate.Level})\n{SharedUi.Loc.T("Fortschritt:")} {fate.Progress}%  ·  {remaining:mm\\:ss} {SharedUi.Loc.T("verbleibend")}"
                      + (float.IsNaN(fDelta) ? "" : "\n" + HeightArrows.Text(fDelta)),
                      icon, fate.Position);
            }
        }

        // ---- Quest-/Event-Marker (AgentMap-Events + angenommene Aufträge aller Gebiete) ----
        // Ein geöffneter Auftrag (Hervorhebung) erscheint auf der großen Karte auch, wenn seine Ebene aus ist.
        var hlQuest = !clampImportant && cfg.HighlightOpenedQuest ? HighlightQuestId : 0u;
        var showQuests = cfg.ShowLayer(MapLayer.QuestMarkers, clampImportant);
        if (showQuests || hlQuest != 0)
        {
            {
                // Regions-/Weltkarte: Aufträge der Gebiete darunter über deren Gebietsflächen umrechnen (Option)
                var onParent = !clampImportant && maps != null && cfg.ShowQuestsOnParentMaps;
                foreach (var em in QuestSources.Collect())
                {
                    var own = em.MapId == map.MapId;
                    if (!own && !onParent) continue;
                    var hl = em.Matches(hlQuest, HighlightTitle);
                    var kind = MarkerKinds.Classify(em.IconId);
                    if (!hl && (!showQuests || !cfg.KindVisible(kind, surface))) continue;
                    Vector2 p;
                    if (own)
                    {
                        p = view.ToScreen(map.WorldToTexture(em.Position));
                        var radius = em.Radius * map.Scale * view.Scale;
                        if (radius > 6f)
                        {
                            dl.AddCircleFilled(p, radius, hl ? ColQuestAreaHighlight : ColQuestArea, 48);
                            if (mouse is { } am && clip.Contains(am) && Vector2.Distance(am, p) <= radius)
                                areaQuests.Add((em, hl ? 2 : IsAccepted(em) ? 1 : 0, radius));
                        }
                    }
                    else
                    {
                        var child = maps!.Get(em.MapId);
                        if (child == null || TexOnShown(map, maps, em.MapId, child.WorldToTexture(em.Position)) is not { } t) continue;
                        p = view.ToScreen(t);
                    }

                    if (!inner.Contains(p))
                    {
                        if (!clampImportant) continue;
                        if (ringTakesOver && cfg.KindVisible(kind, MarkerSurface.Kompass)) continue;
                        p = clip.ClampToEdge(p, iconSize / 2f);
                    }

                    var text = em.Text;
                    if (!IconRegistry.Allow(cfg, em.IconId, clampImportant, text, IconCategory.Quest) && !hl) continue;
                    var qSize = iconSize * cfg.IconSizeFactor(em.IconId, clampImportant) * cfg.LayerScale(MapLayer.QuestMarkers, clampImportant)
                                * cfg.KindScale(kind, surface);
                    if (hl) DrawHighlight(dl, p, qSize);
                    DrawIcon(dl, em.IconId, p, qSize);
                    // markiertes Symbol bekommt seinen Pfeil in DrawFocusTargets (obenauf)
                    if (own && !MapPin.Matches(em.MapId, em.Position, em.IconId)) HeightMark(p, qSize, em.Position.Y);
                    HoverQuest(p, qSize / 2f, em);
                    if (!clampImportant && mouse is { } qm)
                    {
                        var qd = Vector2.Distance(qm, p);
                        if (qd <= qSize / 2f && qd < hoverQuestDist)
                        {
                            hoverQuestDist = qd;
                            hoverQuest = em;
                        }
                    }
                }
            }
        }

        // ---- Flagge ----
        if (cfg.ShowLayer(MapLayer.Flag, clampImportant) && cfg.KindVisible(MarkerKind.Flagge, surface))
        {
            var agent = AgentMap.Instance();
            if (agent != null && agent->FlagMarkerCount > 0)
            {
                var flag = agent->FlagMapMarkers[0];
                if (flag.MapId == map.MapId)
                {
                    var tex = map.WorldToTexture(new Vector3(flag.XFloat, 0, flag.YFloat));
                    var p = view.ToScreen(tex);
                    // außerhalb der Minimap übernimmt DrawFocusTargets (Rand mit Pfeil) bzw. der Außenrand
                    if (inner.Contains(p))
                    {
                        p = clip.ClampToEdge(p, iconSize / 2f);
                        IconRegistry.Allow(cfg, FlagIconId, clampImportant, "Flagge", IconCategory.Kartensymbol);
                        var flSize = iconSize * 1.2f * cfg.IconSizeFactor(FlagIconId, clampImportant) * cfg.KindScale(MarkerKind.Flagge, surface);
                        DrawIcon(dl, FlagIconId, p, flSize);
                        var c = map.TextureToMapCoords(tex);
                        Hover(p, flSize / 2f, $"{SharedUi.Loc.T("Flagge")}  X: {c.X:0.0}  Y: {c.Y:0.0}");
                    }
                }
            }
        }

        if (!onCurrentMap)
        {
            // Übergeordnete Karte (Region/Welt): Spieler im passenden Gebiet einzeichnen
            if (maps != null && MapModule.ObjectTable.LocalPlayer is { } pl &&
                ParentMapPlayerPosition(map, maps, pl.Position) is var (pp, exact))
            {
                // Echte Position (anteilig in der Gebietsfläche) voll, sonst nur „hier geht's zu dir“ (Übergang) halbtransparent
                var facing = MapView.Rotate(FacingTexture(pl.Rotation), view.Rotation);
                var pos = pp(view);
                var size = 15f * cfg.PlayerArrowScaleFor(clampImportant) * ImGuiHelpersScale;
                DrawPlayerArrow(dl, pos, facing, size, exact ? 1f : Math.Clamp(cfg.PlayerProxyAlpha, 0.1f, 1f));
                if (!exact)
                    Hover(pos, size, $"{SharedUi.Loc.T("Weg zu deinem Standort")}: {maps.Get(MapModule.ClientState.MapId)?.Name}");
            }

            // Wegweisung: gestrichelte Vorschau auf Karten der Route, auf denen der Spieler nicht steht
            NavRoute.Draw(dl, map, view, clip, clampImportant);
            return Finish();
        }

        var player = MapModule.ObjectTable.LocalPlayer;

        // ---- Gruppenmitglieder ----
        if (cfg.ShowLayer(MapLayer.Party, clampImportant) && cfg.KindVisible(MarkerKind.Gruppe, surface))
        {
            foreach (var member in MapModule.PartyList)
            {
                if (player != null && member.EntityId == player.EntityId) continue;
                if (member.Territory.RowId != map.TerritoryId) continue;
                var p = view.ToScreen(map.WorldToTexture(member.Position));
                if (!(clampImportant ? clip.Shrink(8f * ImGuiHelpersScale) : inner).Contains(p)) continue;
                var r = 5.5f * cfg.BaseIconScale(clampImportant) * cfg.KindScale(MarkerKind.Gruppe, surface) * ImGuiHelpersScale;
                dl.AddCircleFilled(p, r + 1.5f, ColOutline, 16);
                dl.AddCircleFilled(p, r, ColPartyFill, 16);
                var mDelta = HeightMark(p, r * 2f + 3f, member.Position.Y);
                Hover(p, r + 3f, $"{member.Name} ({member.ClassJob.ValueNullable?.Abbreviation} Lv. {member.Level})"
                                 + (float.IsNaN(mDelta) ? "" : "\n" + HeightArrows.Text(mDelta)));
            }
        }

        // ---- Fokusziele: markiertes Symbol und Flagge (Leuchten; auf der Minimap außerhalb am Rand mit Richtungspfeil) ----
        // ---- Wegweisung (vnavmesh): Laufweg zum Fokusziel als Linie, unter den Fokuszielen und dem Spieler ----
        NavRoute.Draw(dl, map, view, clip, clampImportant);

        DrawFocusTargets(dl, map, view, clip, inner, cfg, clampImportant, ringTakesOver, iconSize, playerY);

        // ---- Spieler ----
        if (player != null)
        {
            var tex = map.WorldToTexture(player.Position);
            var p = view.ToScreen(tex);
            if (inner.Contains(p))
            {
                // Kamera-Blickkegel
                var camDir = CameraDirectionTexture();
                if (camDir is { } cd)
                {
                    var dir = MapView.Rotate(cd, view.Rotation);
                    var len = 70f * cfg.PlayerArrowScaleFor(clampImportant) * ImGuiHelpersScale;
                    DrawViewCone(dl, p, dir, len, 0.75f, cfg.PlayerColor(), 0.38f);
                }

                // Spielermarker: gut sichtbarer Pfeil mit dunkler Kontur und hellem Rand
                var facing = MapView.Rotate(FacingTexture(player.Rotation), view.Rotation);
                DrawPlayerArrow(dl, p, facing, 15f * cfg.PlayerArrowScaleFor(clampImportant) * ImGuiHelpersScale);
            }
        }

        return Finish();
    }

    /// <summary>
    /// Zeichnet einen Navigationspfeil (Spitze, zwei Flügel, Kerbe hinten) um <paramref name="center"/>.
    /// Die Form ist konkav, daher wird sie als zwei konvexe Hälften gefüllt und als Polylinie umrandet.
    /// </summary>
    public static void DrawPlayerArrow(ImDrawListPtr dl, Vector2 center, Vector2 dir, float size, float alpha = 1f)
    {
        var side = new Vector2(-dir.Y, dir.X);
        var tip = center + dir * size;
        var leftWing = center - dir * size * 0.75f + side * size * 0.8f;
        var rightWing = center - dir * size * 0.75f - side * size * 0.8f;
        var notch = center - dir * size * 0.3f;
        var outline = new[] { tip, leftWing, notch, rightWing };
        var fill = ImGui.ColorConvertFloat4ToU32(MapModule.Configuration.PlayerColor() with { W = alpha });
        var white = alpha >= 1f ? ColWhite : ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, alpha));
        var outlineCol = alpha >= 1f ? ColOutline : ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.85f * alpha));

        // Weißer Außenrand, darüber die volle Füllung, darüber schwarze Kontur → auf jedem Untergrund gut sichtbar
        for (var i = 0; i < outline.Length; i++)
            dl.AddLine(outline[i], outline[(i + 1) % outline.Length], white, 6f);
        FillTri(dl, tip, leftWing, notch, fill);
        FillTri(dl, tip, notch, rightWing, fill);
        for (var i = 0; i < outline.Length; i++)
            dl.AddLine(outline[i], outline[(i + 1) % outline.Length], outlineCol, 2f);
    }

    /// <summary>
    /// Blickkegel als Kreissektor mit weichem Verlauf: am Spieler am kräftigsten, nach außen und zu den
    /// Seitenrändern hin ausblendend. Gezeichnet als Gitter aus Ringen × Strahlen mit Farbe je Eckpunkt (PrimReserve), damit der
    /// Verlauf ohne Kanten/Streifen erscheint.
    /// </summary>
    public static void DrawViewCone(ImDrawListPtr dl, Vector2 center, Vector2 dir, float length, float halfAngle, Vector4 color, float maxAlpha)
    {
        const int rings = 10;
        const int rays = 28;
        var uv = ImGui.GetFontTexUvWhitePixel();
        var vtxCount = (rings + 1) * (rays + 1);
        var idxCount = rings * rays * 6;
        dl.PrimReserve(idxCount, vtxCount);
        var baseIdx = dl.VtxCurrentIdx;
        for (var r = 0; r <= rings; r++)
        {
            var t = r / (float)rings;
            // nach außen: kurz kräftig, dann weich auf 0 (smoothstep-Abfall)
            var radial = 1f - SmoothStep(0.15f, 1f, t);
            for (var a = 0; a <= rays; a++)
            {
                var u = a / (float)rays * 2f - 1f; // -1 … 1 über die Breite
                var ang = u * halfAngle;
                // zu den Seitenrändern: Mitte voll, ab ~40 % der halben Breite weich auf 0
                var side = 1f - SmoothStep(0.4f, 1f, MathF.Abs(u));
                var alpha = maxAlpha * radial * side;
                var pos = center + MapView.Rotate(dir, ang) * (length * t);
                dl.PrimWriteVtx(pos, uv, ImGui.ColorConvertFloat4ToU32(color with { W = alpha }));
            }
        }

        for (var r = 0; r < rings; r++)
        {
            for (var a = 0; a < rays; a++)
            {
                var i0 = (ushort)(baseIdx + r * (rays + 1) + a);
                var i1 = (ushort)(i0 + 1);
                var i2 = (ushort)(i0 + rays + 1);
                var i3 = (ushort)(i2 + 1);
                dl.PrimWriteIdx(i0); dl.PrimWriteIdx(i1); dl.PrimWriteIdx(i3);
                dl.PrimWriteIdx(i0); dl.PrimWriteIdx(i3); dl.PrimWriteIdx(i2);
            }
        }
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// ImGui füllt mit Kantenglättung nur im Uhrzeigersinn sauber; gegen den Uhrzeigersinn
    /// wird das Dreieck nach innen „weichgezeichnet“ und fast unsichtbar. Daher Reihenfolge normalisieren.
    /// </summary>
    private static void FillTri(ImDrawListPtr dl, Vector2 a, Vector2 b, Vector2 c, uint col)
    {
        var cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (cross < 0) (b, c) = (c, b);
        dl.AddTriangleFilled(a, b, c, col);
    }

    /// <summary>
    /// Position des Spielers auf einer übergeordneten Karte. Wir laufen von der aktuellen Karte die
    /// Hierarchie hinauf bis zur gezeigten Karte. Der Marker, der auf die Zwischenkarte verweist, liefert die Stelle:
    /// Ist es die Karte des Spielers und hat sie eine Gebietsfläche, wird die Position darin anteilig umgerechnet,
    /// sonst wird die Mitte des Markers verwendet.
    /// </summary>
    /// <returns>Position und ob sie echt ist (anteilig in der Gebietsfläche) oder nur der Zugang (Übergang/Verweis).</returns>
    private static (Func<MapView, Vector2> Pos, bool Exact)? ParentMapPlayerPosition(MapContext shown, MapCache maps, Vector3 worldPos)
    {
        var currentId = MapModule.ClientState.MapId;
        var current = maps.Get(currentId);
        if (current == null) return null;

        // Kette der Karten von der aktuellen aufwärts (aktuelle, Region, Welt …)
        var chain = new List<uint> { currentId };
        for (var id = currentId; chain.Count < 6;)
        {
            id = maps.GetParent(id);
            if (id == 0 || chain.Contains(id)) break;
            chain.Add(id);
        }

        // Auf der gezeigten Karte den Marker suchen, der auf ein Glied der Kette verweist (am tiefsten zuerst).
        // Verweise werden auch über gleiches Gebiet bzw. gleichen Ortsnamen erkannt, falls die Map-ID abweicht.
        foreach (var target in chain)
        {
            if (target == shown.MapId) break;
            var targetCtx = maps.Get(target);
            StaticMarker? found = null;
            foreach (var m in shown.Markers)
            {
                if (m.LinkMapId == 0) continue;
                var linked = m.LinkMapId == target ? targetCtx : maps.Get(m.LinkMapId);
                if (linked == null || targetCtx == null) continue;
                var match = m.LinkMapId == target
                            || (linked.TerritoryId != 0 && linked.TerritoryId == targetCtx.TerritoryId)
                            || (linked.PlaceNameId != 0 && linked.PlaceNameId == targetCtx.PlaceNameId);
                if (!match) continue;
                // Gebietsfläche bevorzugen (genauere Position)
                if (found == null || GetAreaIconSize(m.IconId) != null)
                    found = m;
            }

            if (found is not { } marker) continue;
            var markerPos = marker.TexPos;
            if (target == currentId && GetAreaIconSize(marker.IconId) is { } area)
            {
                // Anteilige Position innerhalb der Gebietsfläche (Gebietskarte 2048² → Flächen-Icon)
                var rel = current.WorldToTexture(worldPos) / MapContext.TextureSize - new Vector2(0.5f);
                var tex = markerPos + rel * area;
                return (v => v.ToScreen(tex), true);
            }

            return (v => v.ToScreen(markerPos), false);
        }

        if (LoggedMissingPlayer.Add(shown.MapId))
            MapModule.Log.Information($"[Mapify] Spieler auf Karte {shown.MapId} nicht verortbar (Kette: {string.Join(" > ", chain)})");
        return null;
    }

    private static readonly HashSet<uint> LoggedMissingPlayer = new();

    /// <summary>Blickrichtung des Charakters als Einheitsvektor im Texturraum (X = Ost, Y = Süd).</summary>
    public static Vector2 FacingTexture(float rotation)
    {
        var (s, c) = MathF.SinCos(rotation);
        return new Vector2(s, c);
    }

    /// <summary>Blickrichtung der Kamera im Texturraum, falls verfügbar.</summary>
    public static unsafe Vector2? CameraDirectionTexture()
    {
        var mgr = CameraManager.Instance();
        if (mgr == null || mgr->Camera == null) return null;
        // DirH beschreibt die Richtung vom Charakter zur Kamera; die Kamera schaut also entgegengesetzt.
        var angle = mgr->Camera->DirH + (MapModule.Configuration.InvertCameraDirection ? 0f : MathF.PI);
        var (s, c) = MathF.SinCos(angle);
        return new Vector2(s, c);
    }

    /// <summary>Rotation für den MapView, damit die Richtung <paramref name="dir"/> auf dem Bildschirm nach oben zeigt.</summary>
    public static float RotationForUp(Vector2 dir) => -MathF.PI / 2f - MathF.Atan2(dir.Y, dir.X);

    private static readonly HashSet<uint> MissingIcons = new();

    /// <summary>Welche verknüpfte Karte liegt unter der Maus? (0 = keine)</summary>
    public static uint HitTestLink(MapContext map, in MapView view, Vector2 mouse, Configuration cfg)
    {
        var i = HitTestLinkIndex(map, view, mouse, cfg);
        return i >= 0 ? map.Markers[i].LinkMapId : 0u;
    }

    /// <summary>
    /// Index des verknüpften Markers unter der Maus (oder -1).
    /// Reihenfolge: kleine Symbole/Beschriftungen → Gebietsfläche (pixelgenau) → Regionsbereich (Weltkarte, kleinster gewinnt).
    /// </summary>
    public static int HitTestLinkIndex(MapContext map, in MapView view, Vector2 mouse, Configuration cfg)
    {
        // Ganze Namensplakette des Nachbarorts ist klickbar, Flächen aus dem letzten Bild der großen Karte
        foreach (var (mapId, index, min, max) in LinkHitRects)
            if (mapId == map.MapId && index < map.Markers.Count && mouse.X >= min.X && mouse.Y >= min.Y && mouse.X <= max.X && mouse.Y <= max.Y)
                return index;

        var iconSize = 24f * cfg.IconScale * ImGuiHelpersScale;
        var best = -1;
        var bestDist = float.MaxValue;
        for (var i = 0; i < map.Markers.Count; i++)
        {
            var m = map.Markers[i];
            if (m.LinkMapId == 0 || GetAreaIconSize(m.IconId) != null) continue;
            var p = view.ToScreen(m.TexPos);
            var radius = m.IsLabelOnly
                ? MathF.Max(ImGui.CalcTextSize(m.Label).X, ImGui.CalcTextSize(m.Label).Y) / 2f + 4f
                : iconSize / 2f;
            var d = Vector2.Distance(p, mouse);
            if (d <= radius && d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }

        if (best >= 0) return best;

        // Weltkarte mit nachgezeichneten Regionen: Punkt-in-Polygon statt Rechtecke
        if (WorldRegions.For(map.MapId) != null)
        {
            var region = WorldRegions.HitTest(map.MapId, view.ToTexture(mouse));
            if (region == null) return -1;
            for (var i = 0; i < map.Markers.Count; i++)
                if (map.Markers[i].LinkMapId == region.MapId) return i;
            return -1;
        }

        var area = HitTestAreaIndex(map, view, mouse);
        if (area >= 0 && map.Markers[area].LinkMapId != 0) return area;

        var bestArea = float.MaxValue;
        for (var i = 0; i < map.Markers.Count; i++)
        {
            var m = map.Markers[i];
            if (m.LinkMapId == 0 || m.Region is not { } r) continue;
            var min = view.ToScreen(new Vector2(r.X, r.Y));
            var max = view.ToScreen(new Vector2(r.X + r.Z, r.Y + r.W));
            if (mouse.X < min.X || mouse.Y < min.Y || mouse.X > max.X || mouse.Y > max.Y) continue;
            var a = r.Z * r.W;
            if (a < bestArea)
            {
                bestArea = a;
                best = i;
            }
        }

        return best;
    }

    /// <summary>
    /// Index der Gebietsfläche unter der Maus (oder -1). Prüft pixelgenau den Alphakanal des Flächen-Icons;
    /// bei Überlappung gewinnt die zuletzt (also oben) gezeichnete Fläche.
    /// </summary>
    public static int HitTestAreaIndex(MapContext map, in MapView view, Vector2 mouse)
    {
        for (var i = map.Markers.Count - 1; i >= 0; i--)
        {
            var m = map.Markers[i];
            if (GetAreaIconSize(m.IconId) is not { } areaSize) continue;
            var size = areaSize * view.Scale;
            var p = view.ToScreen(m.TexPos);
            if (!InRect(mouse, p, size)) continue;

            var uv = (mouse - (p - size / 2f)) / size;
            if (GetAlphaMask(m.IconId) is not { } mask) continue;
            var x = Math.Clamp((int)(uv.X * mask.Width), 0, mask.Width - 1);
            var y = Math.Clamp((int)(uv.Y * mask.Height), 0, mask.Height - 1);
            if (mask.Alpha[y * mask.Width + x] > 40)
                return i;
        }

        return -1;
    }

    private sealed record AlphaMask(int Width, int Height, byte[] Alpha);
    private static readonly Dictionary<uint, AlphaMask?> AlphaMasks = new();

    /// <summary>Alphakanal eines Icons aus den Spieldaten (einmal geladen und zwischengespeichert).</summary>
    private static AlphaMask? GetAlphaMask(uint iconId)
    {
        if (AlphaMasks.TryGetValue(iconId, out var cached)) return cached;
        AlphaMask? mask = null;
        try
        {
            var path = MapModule.TextureProvider.GetIconPath(new GameIconLookup(iconId, false, false));
            var tex = MapModule.DataManager.GetFile<Lumina.Data.Files.TexFile>(path);
            if (tex != null)
            {
                var bgra = tex.ImageData; // B8G8R8A8, erste Mip-Stufe
                int w = tex.Header.Width, h = tex.Header.Height;
                if (bgra.Length >= w * h * 4)
                {
                    var alpha = new byte[w * h];
                    for (var k = 0; k < alpha.Length; k++)
                        alpha[k] = bgra[k * 4 + 3];
                    mask = new AlphaMask(w, h, alpha);
                }
            }
        }
        catch (Exception ex)
        {
            MapModule.Log.Debug(ex, $"[Mapify] Alphamaske für Icon {iconId} nicht lesbar");
        }

        AlphaMasks[iconId] = mask;
        return mask;
    }

    /// <summary>Icons größer als das hier sind Gebietsflächen und keine Symbole.</summary>
    private const float AreaIconThreshold = 64f;
    private static readonly Dictionary<uint, Vector2?> IconSizes = new();

    /// <summary>
    /// Das Spiel zeichnet Gebietsflächen mit 5/6 ihrer Dateigröße, zentriert auf den Marker.
    /// Gemessen an den Wegenden in Finsterwald, La Noscea und Thanalan (Abweichung ca. 2 px);
    /// in 100 % überlappen sich die Flächen und die Wege enden davor.
    /// </summary>
    private const float AreaIconGameScale = 1f / 1.2f;

    /// <summary>Größe auf der Kartentextur, in der das Spiel eine Gebietsfläche zeichnet; null, wenn das Icon keine Fläche ist.</summary>
    /// <summary>
    /// Texturposition einer Stelle der Karte <paramref name="mapId"/> auf der gezeigten übergeordneten Karte:
    /// über die Gebietsfläche, die auf der Elternkarte auf die Karte verweist, Ebene für Ebene nach oben.
    /// </summary>
    private static Vector2? TexOnShown(MapContext shown, MapCache maps, uint mapId, Vector2 tex, int depth = 0)
    {
        if (mapId == shown.MapId) return tex;
        if (depth > 3) return null;
        var parentId = maps.GetParent(mapId);
        if (parentId == 0 || parentId == mapId) return null;
        var parent = maps.Get(parentId);
        var child = maps.Get(mapId);
        if (parent == null || child == null) return null;
        foreach (var m in parent.Markers)
        {
            if (m.LinkMapId == 0 || GetAreaIconSize(m.IconId) is not { } area) continue;
            var linked = m.LinkMapId == mapId ? child : maps.Get(m.LinkMapId);
            if (linked == null) continue;
            if (m.LinkMapId != mapId && (linked.TerritoryId == 0 || linked.TerritoryId != child.TerritoryId)) continue;
            var t = m.TexPos + (tex / MapContext.TextureSize - new Vector2(0.5f)) * area;
            return TexOnShown(shown, maps, parentId, t, depth + 1);
        }

        return null;
    }

    public static Vector2? GetAreaIconSize(uint iconId)
    {
        if (iconId == 0 || MissingIcons.Contains(iconId)) return null;
        if (IconSizes.TryGetValue(iconId, out var known)) return known;

        if (!MapModule.TextureProvider.TryGetFromGameIcon(new GameIconLookup(iconId, false, false), out var shared))
        {
            MissingIcons.Add(iconId);
            return null;
        }

        var wrap = shared.GetWrapOrDefault();
        if (wrap == null) return null; // noch nicht geladen, im nächsten Frame erneut prüfen
        Vector2? result = MathF.Max(wrap.Size.X, wrap.Size.Y) > AreaIconThreshold ? wrap.Size * AreaIconGameScale : null;
        IconSizes[iconId] = result;
        return result;
    }

    private static void DrawAreaIcon(ImDrawListPtr dl, uint iconId, Vector2 center, Vector2 size, bool highlight, bool outline, bool fill)
    {
        if (!MapModule.TextureProvider.TryGetFromGameIcon(new GameIconLookup(iconId, false, false), out var shared)) return;
        var wrap = shared.GetWrapOrDefault();
        if (wrap == null) return;
        var min = center - size / 2f;
        var max = center + size / 2f;
        // UI-Rework: Farben passend zum Kartenfarbthema
        var themed = MapStyle.AreaColors(MapModule.Configuration);

        // Grenze immer sichtbar: das Flächenbild mehrfach leicht versetzt als Silhouette dahinter zeichnen
        if (outline)
        {
            // Bewusst schmal und halbtransparent: Die Wege der Hintergrundkarte enden genau am Flächenrand,
            // ein breiter dunkler Rand würde ihre Enden verdecken und sie wirkten abgeschnitten.
            var outlineCol = ImGui.ColorConvertFloat4ToU32(themed is { } tc
                ? (highlight ? tc.Hover with { W = 1f } : tc.Outline)
                : highlight ? new Vector4(1f, 0.78f, 0.25f, 1f) : new Vector4(0.36f, 0.24f, 0.12f, 0.55f));
            var width = highlight ? 2.5f : 1.2f;
            var steps = highlight ? 12 : 8;
            for (var k = 0; k < steps; k++)
            {
                var a = k * MathF.Tau / steps;
                var o = new Vector2(MathF.Cos(a), MathF.Sin(a)) * width;
                dl.AddImage(wrap.Handle, min + o, max + o, Vector2.Zero, Vector2.One, outlineCol);
            }
        }

        // Die Flächenbilder sind hell/grau; das Spiel färbt sie pergamentfarben ein. Beim Hover: Auswahlfarbe.
        if (fill)
            dl.AddImage(wrap.Handle, min, max, Vector2.Zero, Vector2.One, ImGui.ColorConvertFloat4ToU32(themed is { } tf ? (highlight ? tf.Hover : tf.Fill) : highlight ? AreaTintHover : AreaTint));
    }

    private static readonly uint ColRegionFill = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.95f, 0.8f, 0.07f));
    private static readonly uint ColRegionHoverFill = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.82f, 0.35f, 0.32f));
    private static readonly uint ColRegionLineDark = ImGui.ColorConvertFloat4ToU32(new Vector4(0.2f, 0.12f, 0.05f, 0.85f));
    private static readonly uint ColRegionLineLight = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.92f, 0.72f, 0.8f));
    private static readonly uint ColRegionLineHover = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.78f, 0.25f, 1f));
    private static readonly List<Vector2> RegionScreenPts = new();

    /// <summary>Plakette mit Regionsnamen (Farben folgen dem gewählten UI-Design).</summary>
    private static void DrawRegionLabel(ImDrawListPtr dl, Vector2 center, string text, bool hovered)
    {
        var sc = ImGuiHelpersScale;
        var pad = new Vector2(10f, 4f) * sc;
        var ts = ImGui.CalcTextSize(text);
        var min = center - ts / 2f - pad;
        var max = center + ts / 2f + pad;
        var rounding = 6f * sc;
        var p = SharedUi.Theme.P;
        var accent = SharedUi.Theme.Accent;
        // leichter Schatten für Lesbarkeit auf hellen Kartenstellen
        dl.AddRectFilled(min + new Vector2(0, 2f * sc), max + new Vector2(0, 2f * sc), SharedUi.Theme.U32(new Vector4(0, 0, 0, 0.25f)), rounding);
        dl.AddRectFilled(min, max, SharedUi.Theme.U32(p.WindowBg with { W = hovered ? 0.9f : 0.78f }), rounding);
        dl.AddRect(min, max, SharedUi.Theme.U32(accent with { W = hovered ? 1f : 0.55f }), rounding, ImDrawFlags.None, (hovered ? 2f : 1.2f) * sc);
        dl.AddText(center - ts / 2f, SharedUi.Theme.U32(p.Text), text);
    }

    private static void DrawWorldRegions(ImDrawListPtr dl, MapContext map, in MapView view, int hoveredLinkIndex)
    {
        var regions = WorldRegions.For(map.MapId);
        if (regions == null) return;
        var hoveredId = hoveredLinkIndex >= 0 ? map.Markers[hoveredLinkIndex].LinkMapId : 0u;

        // Flächen als Dreiecke; ohne Kantenglättung, sonst entstehen sichtbare Nähte zwischen den Dreiecken
        ref var flags = ref dl.Flags;
        var oldFlags = flags;
        flags &= ~ImDrawListFlags.AntiAliasedFill;
        foreach (var r in regions)
        {
            var col = r.MapId == hoveredId ? ColRegionHoverFill : ColRegionFill;
            for (var i = 0; i < r.Polygons.Length; i++)
            {
                ToScreen(r.Polygons[i], view);
                var t = r.Triangles[i];
                for (var k = 0; k + 2 < t.Length; k += 3)
                    dl.AddTriangleFilled(RegionScreenPts[t[k]], RegionScreenPts[t[k + 1]], RegionScreenPts[t[k + 2]], col);
            }
        }
        flags = oldFlags;

        // Grenzen: dunkle Linie mit heller Innenlinie, die gehoverte Region zuletzt in Gold
        foreach (var r in regions)
        {
            if (r.MapId == hoveredId) continue;
            foreach (var poly in r.Polygons)
            {
                ToScreen(poly, view);
                StrokeClosed(dl, ColRegionLineDark, 3.5f);
                StrokeClosed(dl, ColRegionLineLight, 1.2f);
            }
        }
        foreach (var r in regions)
        {
            if (r.MapId != hoveredId) continue;
            foreach (var poly in r.Polygons)
            {
                ToScreen(poly, view);
                StrokeClosed(dl, ColRegionLineDark, 5f);
                StrokeClosed(dl, ColRegionLineHover, 2.5f);
            }
        }

        static void ToScreen(Vector2[] poly, in MapView view)
        {
            RegionScreenPts.Clear();
            foreach (var p in poly)
                RegionScreenPts.Add(view.ToScreen(p));
        }

        static void StrokeClosed(ImDrawListPtr dl, uint col, float thickness)
        {
            foreach (var p in RegionScreenPts)
                dl.PathLineTo(p);
            dl.PathStroke(col, ImDrawFlags.Closed, thickness);
        }
    }

    private static readonly Vector4 AreaTintHover = new(1f, 0.86f, 0.45f, 1f);
    private static readonly uint ColHighlightFill = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.85f, 0.4f, 0.18f));
    private static readonly uint ColHighlightLine = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.78f, 0.25f, 0.95f));

    private static readonly Vector4 AreaTint = new(0.93f, 0.86f, 0.68f, 1f);

    private static bool LabelSeen(List<(string Text, Vector2 Pos)> drawn, string text, Vector2 pos)
    {
        foreach (var (t, p) in drawn)
            if (t == text && Vector2.DistanceSquared(p, pos) < 80f * 80f)
                return true;
        drawn.Add((text, pos));
        return false;
    }

    private static bool InRect(Vector2 point, Vector2 center, Vector2 size)
        => MathF.Abs(point.X - center.X) <= size.X / 2f && MathF.Abs(point.Y - center.Y) <= size.Y / 2f;

    public static void DrawIcon(ImDrawListPtr dl, uint iconId, Vector2 center, float size)
    {
        if (iconId == 0) return;
        iconId = global::Mapify.Quests.QuestIconDiag.ListIcon(iconId); // Familien-Basis = SE-Platzhalter → echtes Symbol
        if (MissingIcons.Contains(iconId)) return;
        // Flagge: eigenes, modernes Zielsymbol statt des Spielsymbols, überall wo Symbole gezeichnet werden
        if (iconId == FlagIconId)
        {
            if (IconClip is { } fc && !fc.Contains(center)) return;
            DrawTargetMarker(dl, center, size);
            return;
        }

        if (!MapModule.TextureProvider.TryGetFromGameIcon(new GameIconLookup(iconId), out var shared))
        {
            // Manche Marker verweisen auf Icons, die es in den Spieldaten nicht gibt: einmal merken und überspringen.
            MissingIcons.Add(iconId);
            MapModule.Log.Debug($"Icon {iconId} nicht gefunden, wird übersprungen.");
            return;
        }

        var wrap = shared.GetWrapOrDefault();
        if (wrap == null) return;
        var half = new Vector2(size / 2f);
        if (IconClip is { } clip && !FullyInside(clip, center, half.X))
        {
            DrawImageClipped(dl, wrap.Handle, center - half, center + half, clip);
            return;
        }

        dl.AddImage(wrap.Handle, center - half, center + half);
    }

    /// <summary>
    /// Eigenes Zielsymbol (ersetzt die Spielflagge): runder Pin mit Spitze nach unten, Akzentfarbe, weißer Rand und Kern,
    /// weicher Schatten. Die Spitze zeigt auf die Zielstelle (<paramref name="center"/> + halbe Größe nach unten wie beim Spielsymbol).
    /// </summary>
    public static void DrawTargetMarker(ImDrawListPtr dl, Vector2 center, float size, float alpha = 1f)
    {
        var acc = new Vector4(0.96f, 0.36f, 0.30f, 1f); // kräftiges Korallrot, hebt sich von Karte und Wegfarbe ab
        var r = size * 0.30f;
        var head = center - new Vector2(0, size * 0.10f);
        var tip = center + new Vector2(0, size * 0.42f);
        uint C(Vector4 c, float a = 1f) => ImGui.ColorConvertFloat4ToU32(c with { W = c.W * a * alpha });
        var white = new Vector4(1f, 1f, 1f, 1f);
        var shadow = new Vector4(0f, 0f, 0f, 0.35f);
        // Schatten (leicht versetzt) und Bodenpunkt
        dl.AddCircleFilled(tip + new Vector2(0, 1f), size * 0.08f, C(shadow), 12);
        dl.AddCircleFilled(head + new Vector2(1.2f, 1.8f), r + 2f, C(shadow), 32);
        // Spitze: Dreieck tangential an den Kopf
        var side = r * 0.78f;
        var baseY = head.Y + r * 0.62f;
        dl.AddTriangleFilled(new Vector2(head.X - side - 1.5f, baseY - 1f), new Vector2(head.X + side + 1.5f, baseY - 1f), tip + new Vector2(0, 1.5f), C(white));
        dl.AddCircleFilled(head, r + 1.8f, C(white), 32);
        dl.AddTriangleFilled(new Vector2(head.X - side, baseY), new Vector2(head.X + side, baseY), tip, C(acc));
        dl.AddCircleFilled(head, r, C(acc), 32);
        // Glanz oben links und weißer Kern
        dl.AddCircleFilled(head - new Vector2(r * 0.28f, r * 0.30f), r * 0.55f, C(white, 0.16f), 24);
        dl.AddCircleFilled(head, r * 0.42f, C(white), 24);
        dl.AddCircleFilled(head, r * 0.20f, C(acc), 16);
    }

    /// <summary>Während der Minimap-Ebenen gesetzt: Symbole an diesem Umriss anschneiden.</summary>
    [ThreadStatic] private static ViewClip? IconClip;

    private static unsafe bool IsAccepted(in QuestMarker q)
    {
        if (q.ObjectiveId == 0) return false;
        if (q.IsLeve) return true;
        var qm = FFXIVClientStructs.FFXIV.Client.Game.QuestManager.Instance();
        return qm != null && qm->IsQuestAccepted((ushort)(q.ObjectiveId & 0xFFFF));
    }

    private static bool FullyInside(in ViewClip clip, Vector2 c, float h)
        => clip.Contains(c + new Vector2(-h, -h)) && clip.Contains(c + new Vector2(h, -h))
           && clip.Contains(c + new Vector2(h, h)) && clip.Contains(c + new Vector2(-h, h));

    /// <summary>Bild auf den (konvexen) Umriss von <paramref name="clip"/> zugeschnitten zeichnen (Sutherland-Hodgman, Fächer).</summary>
    private static void DrawImageClipped(ImDrawListPtr dl, ImTextureID tex, Vector2 min, Vector2 max, in ViewClip clip)
    {
        var poly = new List<Vector2> { min, new(max.X, min.Y), max, new(min.X, max.Y) };
        var outline = clip.Outline();
        // Umlaufsinn des Umrisses bestimmen, damit „innen“ unabhängig davon stimmt
        var area = 0f;
        for (var i = 0; i < outline.Count; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            area += a.X * b.Y - b.X * a.Y;
        }

        var sign = MathF.Sign(area);
        for (var e = 0; e < outline.Count && poly.Count > 0; e++)
        {
            var a = outline[e];
            var b = outline[(e + 1) % outline.Count];
            var edge = b - a;
            float Side(Vector2 p) => sign * (edge.X * (p.Y - a.Y) - edge.Y * (p.X - a.X));
            var input = poly;
            poly = new List<Vector2>(input.Count + 2);
            for (var i = 0; i < input.Count; i++)
            {
                var cur = input[i];
                var prev = input[(i + input.Count - 1) % input.Count];
                var sc = Side(cur);
                var sp = Side(prev);
                if (sc >= 0)
                {
                    if (sp < 0) poly.Add(prev + (cur - prev) * (sp / (sp - sc)));
                    poly.Add(cur);
                }
                else if (sp >= 0)
                {
                    poly.Add(prev + (cur - prev) * (sp / (sp - sc)));
                }
            }
        }

        if (poly.Count < 3) return;
        var size = max - min;
        Vector2 Uv(Vector2 p) => (p - min) / size;
        for (var i = 1; i + 1 < poly.Count; i++)
            dl.AddImageQuad(tex, poly[0], poly[i], poly[i + 1], poly[i + 1], Uv(poly[0]), Uv(poly[i]), Uv(poly[i + 1]), Uv(poly[i + 1]));
    }

    private enum LabelAlign { Center, Left, Right, Above, Below }

    private static readonly List<(Vector2 Min, Vector2 Max)> LabelRects = new();
    private static readonly List<(Vector2 Pos, byte Orientation, string Text, uint Color, int LinkIndex)> IconNames = new();
    private static readonly uint ColLabelShadow = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.55f));

    /// <summary>
    /// Ortsname im eingestellten Stil. Die Kartentextur enthält eingemalte Namen in eorzäischer Schrift;
    /// Kontur bzw. Plakette heben den deutschen Namen klar davon ab.
    /// </summary>
    private static (Vector2 Min, Vector2 Max)? DrawPlaceLabel(ImDrawListPtr dl, Vector2 anchor, LabelAlign align, string text, uint color,
                                       PlaceNameStyle style, bool highlight, bool skipIfOverlapping = false, List<(uint Id, float Scale)>? icons = null)
    {
        var sc = ImGuiHelpersScale;
        var textSize = ImGui.CalcTextSize(text);
        // Auftragssymbole aus Nachbargebieten hinter dem Namen, in derselben Plakette
        var iconSize = textSize.Y * 1.25f;
        var iconGap = 3f * sc;
        var iconsWidth = 0f;
        var iconsHeight = 0f;
        if (icons is { Count: > 0 })
        {
            foreach (var e in icons) { iconsWidth += iconSize * e.Scale + iconGap; iconsHeight = MathF.Max(iconsHeight, iconSize * e.Scale); }
            iconsWidth += 2f * sc;
        }
        var ts = new Vector2(textSize.X + iconsWidth, MathF.Max(textSize.Y, iconsHeight));
        var pos = align switch
        {
            LabelAlign.Left => anchor - new Vector2(ts.X, ts.Y / 2f),
            LabelAlign.Right => anchor - new Vector2(0, ts.Y / 2f),
            LabelAlign.Above => anchor - new Vector2(ts.X / 2f, ts.Y),
            LabelAlign.Below => anchor - new Vector2(ts.X / 2f, 0),
            _ => anchor - ts / 2f,
        };
        pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));

        var pad = style == PlaceNameStyle.Plakette ? new Vector2(6f, 2f) * sc : new Vector2(2f) * sc;
        var rmin = pos - pad;
        var rmax = pos + ts + pad;
        if (skipIfOverlapping)
            foreach (var (a, b) in LabelRects)
                if (rmin.X < b.X && rmax.X > a.X && rmin.Y < b.Y && rmax.Y > a.Y)
                    return null;
        LabelRects.Add((rmin, rmax));

        var textPos = new Vector2(pos.X, MathF.Round(pos.Y + (ts.Y - textSize.Y) / 2f));
        switch (style)
        {
            case PlaceNameStyle.Plakette:
            {
                var p = SharedUi.Theme.P;
                var rounding = 5f * sc;
                dl.AddRectFilled(rmin + new Vector2(0, 1.5f * sc), rmax + new Vector2(0, 1.5f * sc), ColLabelShadow & 0x40FFFFFF, rounding);
                dl.AddRectFilled(rmin, rmax, SharedUi.Theme.U32(p.WindowBg with { W = highlight ? 0.9f : 0.75f }), rounding);
                dl.AddRect(rmin, rmax, SharedUi.Theme.U32(SharedUi.Theme.Accent with { W = highlight ? 0.9f : 0.35f }), rounding, ImDrawFlags.None, sc);
                dl.AddText(textPos, color, text);
                break;
            }
            case PlaceNameStyle.Kraeftig:
            {
                // weicher Schatten, dann breite Kontur aus 16 Richtungen
                dl.AddText(textPos + new Vector2(1.5f, 2f) * sc, ColLabelShadow, text);
                var r = 1.6f * sc;
                for (var k = 0; k < 16; k++)
                {
                    var ang = k * MathF.PI / 8f;
                    dl.AddText(textPos + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * r, ColOutline, text);
                }

                dl.AddText(textPos, color, text);
                break;
            }
            default:
                DrawOutlinedText(dl, textPos, text, color);
                break;
        }

        if (icons is { Count: > 0 })
        {
            var x = pos.X + textSize.X + 2f * sc + iconGap;
            var cy = pos.Y + ts.Y / 2f;
            foreach (var e in icons)
            {
                var s = iconSize * e.Scale;
                DrawIcon(dl, e.Id, new Vector2(x + s / 2f, cy), s);
                x += s + iconGap;
            }
        }

        return (rmin, rmax);
    }

    private static readonly Dictionary<int, List<(uint Id, float Scale)>> NeighborIcons = new();
    private static readonly Dictionary<int, string> NeighborNames = new();

    /// <summary>Kleine Plakette mit Symbolen, oben mittig an <paramref name="top"/>.</summary>
    private static (Vector2 Min, Vector2 Max) DrawIconPlate(ImDrawListPtr dl, Vector2 top, List<(uint Id, float Scale)> icons, float iconSize)
    {
        var sc = ImGuiHelpersScale;
        var gap = 3f * sc;
        var pad = new Vector2(4f, 2f) * sc;
        var w = (icons.Count - 1) * gap;
        var h = 0f;
        foreach (var e in icons) { w += iconSize * e.Scale; h = MathF.Max(h, iconSize * e.Scale); }
        var min = new Vector2(top.X - w / 2f, top.Y) - new Vector2(pad.X, 0);
        var max = new Vector2(top.X + w / 2f, top.Y + h) + pad * new Vector2(1, 2);
        var p = SharedUi.Theme.P;
        dl.AddRectFilled(min, max, SharedUi.Theme.U32(p.WindowBg with { W = 0.75f }), 5f * sc);
        dl.AddRect(min, max, SharedUi.Theme.U32(SharedUi.Theme.Accent with { W = 0.35f }), 5f * sc, ImDrawFlags.None, sc);
        var x = top.X - w / 2f;
        foreach (var e in icons)
        {
            var s = iconSize * e.Scale;
            DrawIcon(dl, e.Id, new Vector2(x + s / 2f, top.Y + pad.Y + h / 2f), s);
            x += s + gap;
        }

        return (min, max);
    }

    // Klickflächen der Übergänge auf der großen Karte (Plakette, Name neben dem Symbol, Auftrags-Plakette), aus dem letzten Bild
    private static readonly List<(uint MapId, int Index, Vector2 Min, Vector2 Max)> LinkHitRects = new();
    private static readonly List<(uint MapId, int Index, Vector2 Min, Vector2 Max)> LinkHitRectsNext = new();

    private static bool HasLinkRects(uint mapId, int index)
    {
        foreach (var lr in LinkHitRects)
            if (lr.MapId == mapId && lr.Index == index) return true;
        return false;
    }

    private static void AddLinkRect(bool record, uint mapId, int index, (Vector2 Min, Vector2 Max)? rect)
    {
        if (record && rect is { } r) LinkHitRectsNext.Add((mapId, index, r.Min, r.Max));
    }

    public static void DrawOutlinedText(ImDrawListPtr dl, Vector2 pos, string text)
        => DrawOutlinedText(dl, pos, text, ColLabel);

    public static void DrawOutlinedText(ImDrawListPtr dl, Vector2 pos, string text, uint color)
    {
        for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                if (x != 0 || y != 0)
                    dl.AddText(pos + new Vector2(x, y), ColOutline, text);
        dl.AddText(pos, color, text);
    }

    private static float ImGuiHelpersScale => Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
}
