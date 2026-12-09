using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace Mapify.Map;

/// <summary>
/// Zweiter, äußerer Rahmen um die Minimap: Ziele (Quests, Events …) erscheinen dort in ihrer Richtung
/// mit Entfernung. Für Spieler ohne Kompassleiste.
/// </summary>
public static class MinimapRing
{
    /// <summary>Auftrag des zuletzt gelieferten Tooltips (dann Auftragskarte zeigen) und Zusatz für ihre Unterzeile.</summary>
    public static QuestMarker? TooltipQuest { get; private set; }
    public static string? TooltipExtra { get; private set; }
    /// <summary>Ziel auf dem Rand unter der Maus (für Mittelklick = markieren), sonst null.</summary>
    public static Target? HoverTarget { get; private set; }

    /// <summary>Breite des Außenrands in Bildschirmpixeln (0 = aus).</summary>
    public static float Width(Configuration cfg)
        => cfg.MinimapRingMode == MinimapRingMode.Aus ? 0f : 34f * ImGuiHelpers.GlobalScale;

    /// <summary>Zeichnet den Außenrand. Gibt einen Tooltip für das Ziel unter der Maus zurück.</summary>
    public static string? Draw(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip, Configuration cfg,
                               Vector3 playerWorld, Vector2? mouse, bool hovered, float alpha)
    {
        HoverTarget = null;
        var width = Width(cfg);
        if (width <= 0f) return null;
        var sc = ImGuiHelpers.GlobalScale;
        var targets = Targets.Collect(map, cfg, MarkerSurface.Kompass);
        var always = cfg.MinimapRingMode == MinimapRingMode.Immer;

        // Welche Ziele kommen auf den Rand?
        var shown = new System.Collections.Generic.List<(Target T, Vector2 Dir, float Dist)>();
        var heights = HeightArrows.On(cfg, HeightSurface.Minimap);
        // Dieselbe Grenze wie die Minimap selbst: Symbole stehen dort, solange ihre Mitte im Ausschnitt liegt
        // (am Rand angeschnitten), danach auf dem Außenrand – lückenlos
        var inner = clip;
        foreach (var t in targets)
        {
            var world = float.IsNaN(t.World.Y) ? t.World with { Y = playerWorld.Y } : t.World;
            var screen = view.ToScreen(map.WorldToTexture(world));
            if (!always && inner.Contains(screen)) continue;
            var dir = screen - clip.Center;
            if (dir.LengthSquared() < 1f) continue;
            shown.Add((t, Vector2.Normalize(dir), Targets.Distance(playerWorld, world)));
        }

        if (shown.Count == 0 && !(hovered && cfg.MinimapRingMode == MinimapRingMode.Automatisch) && !always)
            return null;

        var p = SharedUi.Theme.P;
        var accent = SharedUi.Theme.Accent;
        var band = width * 0.62f;
        var mid = width * 0.34f; // Abstand der Symbolmitte vom Minimap-Rand

        // Band zeichnen (abschaltbar, Symbole bleiben)
        var bandCol = SharedUi.Theme.U32(p.WindowBg with { W = 0.55f * alpha });
        var lineCol = SharedUi.Theme.U32(accent with { W = 0.45f * alpha });
        if (!cfg.MinimapRingShowBand)
        {
            // nur Symbole, Pfeile und Entfernungen
        }
        else if (clip.Circle)
        {
            dl.AddCircle(clip.Center, clip.Radius + mid, bandCol, 96, band);
            dl.AddCircle(clip.Center, clip.Radius + mid + band / 2f, lineCol, 96, 1f * sc);
        }
        else
        {
            var r = clip.EffectiveRounding;
            var g = new Vector2(mid);
            dl.AddRect(clip.Min - g, clip.Max + g, bandCol, r + mid, ImDrawFlags.None, band);
            dl.AddRect(clip.Min - g - new Vector2(band / 2f), clip.Max + g + new Vector2(band / 2f), lineCol, r + mid + band / 2f, ImDrawFlags.None, sc);
        }

        // Ferne Ziele zuerst, nahe oben drauf
        // Fokusziele (markiertes Symbol, Flagge) zuletzt, also obenauf
        shown.Sort((a, b) => a.T.Focus != b.T.Focus ? a.T.Focus.CompareTo(b.T.Focus) : b.Dist.CompareTo(a.Dist));
        string? tooltip = null;
        TooltipQuest = null;
        TooltipExtra = null;
        HoverTarget = null;
        var bestMouse = float.MaxValue;
        var iconSize = band * 0.95f;
        foreach (var (t, dir, dist) in shown)
        {
            var delta = heights ? HeightArrows.Delta(cfg, playerWorld.Y, HeightArrows.TargetY(t.World)) : float.NaN;
            var pos = PointOnRing(clip, dir, mid);
            // kleiner Pfeil am Innenrand zeigt nach außen in Zielrichtung
            var tip = PointOnRing(clip, dir, 2f * sc);
            var kScale = cfg.KindScale(t.Kind, MarkerSurface.Kompass);
            if (t.Focus)
            {
                // Fokusziel: größer, Leuchten, kräftiger Pfeil in Fokusfarbe
                kScale *= 1.3f;
                MapRenderer.DrawFocus(dl, pos, iconSize * kScale, alpha);
                MapRenderer.DrawFocusArrow(dl, tip + dir * 6f * sc, dir, 8f * sc, alpha);
            }
            else
            {
                var side = new Vector2(-dir.Y, dir.X) * 3.5f * sc;
                dl.AddTriangleFilled(tip + dir * 4f * sc, tip - side, tip + side, SharedUi.Theme.U32(accent with { W = 0.9f * alpha }));
            }

            if (t.IconId != 0) MapRenderer.DrawIcon(dl, t.IconId, pos, iconSize * kScale);
            else
            {
                dl.AddCircleFilled(pos, 5.5f * kScale * sc, SharedUi.Theme.U32(new Vector4(0, 0, 0, 0.85f * alpha)), 16);
                dl.AddCircleFilled(pos, 4f * sc, SharedUi.Theme.U32(new Vector4(0.35f, 0.75f, 1f, alpha)), 16);
            }

            HeightArrows.Draw(dl, cfg, pos, t.IconId != 0 ? iconSize * kScale : 11f * kScale * sc, delta, alpha);

            if (cfg.MinimapRingShowDistance || t.Focus)
                DistanceLabel(dl, pos + new Vector2(0, iconSize * kScale / 2f - 2f * sc), Targets.FormatDistance(dist), float.NaN, alpha);

            if (mouse is { } m)
            {
                var d = Vector2.Distance(m, pos);
                if (d <= iconSize * 0.7f && d < bestMouse)
                {
                    bestMouse = d;
                    var label = string.IsNullOrWhiteSpace(t.Label) ? SharedUi.Loc.T(MarkerKinds.Get(t.Kind).Name) : t.Label;
                    var distText = Targets.FormatDistance(dist) + (float.IsNaN(delta) ? "" : " · " + HeightArrows.Text(delta));
                    tooltip = $"{label}\n{distText}";
                    TooltipQuest = t.Quest;
                    HoverTarget = t;
                    TooltipExtra = t.Via is { } via ? $"{via} · {distText}" : distText;
                }
            }
        }

        return tooltip;
    }

    /// <summary>
    /// Kleine Entfernungsplakette (Pille in Fensterfarbe mit Akzentkante), oben mittig an <paramref name="topCenter"/>.
    /// Bei bekanntem Höhenunterschied (&gt; 8 Yalm) zeigt ein Pfeil nach oben oder unten. Gibt die Größe zurück.
    /// </summary>
    public static Vector2 DistanceLabel(ImDrawListPtr dl, Vector2 topCenter, string text, float height, float alpha, bool measureOnly = false)
    {
        var sc = ImGuiHelpers.GlobalScale;
        var font = ImGui.GetFont();
        var fs = ImGui.GetFontSize() * 0.78f;
        var ts = ImGui.CalcTextSize(text) * (fs / ImGui.GetFontSize());
        var arrow = !float.IsNaN(height) && MathF.Abs(height) > 8f;
        var a = 3f * sc;
        var padX = 5f * sc;
        var size = new Vector2(ts.X + padX * 2f + (arrow ? 2f * a + 3f * sc : 0f), ts.Y + 2f * sc);
        if (measureOnly) return size;

        var min = new Vector2(MathF.Round(topCenter.X - size.X / 2f), MathF.Round(topCenter.Y));
        var max = min + size;
        var p = SharedUi.Theme.P;
        var accent = SharedUi.Theme.Accent;
        dl.AddRectFilled(min, max, SharedUi.Theme.U32(p.WindowBg with { W = 0.82f * alpha }), size.Y / 2f);
        dl.AddRect(min, max, SharedUi.Theme.U32(accent with { W = 0.35f * alpha }), size.Y / 2f, ImDrawFlags.None, 1f * sc);
        SharedUi.TextRenderer.AddTextAt(dl, new Vector2(min.X + padX, min.Y + size.Y / 2f), text, SharedUi.Theme.U32(p.Text with { W = alpha }), 0f, fs);
        if (arrow)
        {
            var ax = min.X + padX + ts.X + 3f * sc;
            var ay = min.Y + size.Y / 2f;
            var col = SharedUi.Theme.U32(accent with { W = alpha });
            if (height > 0)
                dl.AddTriangleFilled(new Vector2(ax + a, ay - a), new Vector2(ax + 2 * a, ay + a * 0.7f), new Vector2(ax, ay + a * 0.7f), col);
            else
                dl.AddTriangleFilled(new Vector2(ax + a, ay + a), new Vector2(ax, ay - a * 0.7f), new Vector2(ax + 2 * a, ay - a * 0.7f), col);
        }

        return size;
    }

    /// <summary>Punkt im Abstand <paramref name="offset"/> außerhalb des Minimap-Rands in Richtung <paramref name="dir"/>.</summary>
    private static Vector2 PointOnRing(in ViewClip clip, Vector2 dir, float offset)
    {
        if (clip.Circle) return clip.Center + dir * (clip.Radius + offset);
        var half = (clip.Max - clip.Min) / 2f + new Vector2(offset);
        var tx = MathF.Abs(dir.X) > 1e-4f ? half.X / MathF.Abs(dir.X) : float.MaxValue;
        var ty = MathF.Abs(dir.Y) > 1e-4f ? half.Y / MathF.Abs(dir.Y) : float.MaxValue;
        return clip.Center + dir * MathF.Min(tx, ty);
    }
}
