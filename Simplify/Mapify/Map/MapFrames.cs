using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace Mapify.Map;

/// <summary>Rahmenstil für Karte und Minimap.</summary>
public enum FrameStyle
{
    Keiner,
    Schlicht,
    Doppelt,
    Leuchten,
    Ornament,
}

/// <summary>Zeichnet Rahmen und Innenschatten (Vignette) um einen Kartenbereich (Rechteck, abgerundet oder Kreis).</summary>
public static class MapFrames
{
    public static readonly string[] StyleNames = { "Keiner", "Schlicht", "Doppelt", "Leuchten", "Ornament" };

    private static float S => ImGuiHelpers.GlobalScale;

    private static uint U32(Vector4 v) => ImGui.ColorConvertFloat4ToU32(v);

    private static void Stroke(ImDrawListPtr dl, List<Vector2> pts, uint col, float thickness)
    {
        foreach (var p in pts) dl.PathLineTo(p);
        dl.PathStroke(col, ImDrawFlags.Closed, thickness);
    }

    /// <summary>Innenschatten: dunkler Verlauf vom Rand nach innen. Vor dem Rahmen, nach der Karte zeichnen.</summary>
    public static void DrawVignette(ImDrawListPtr dl, in ViewClip clip, float strength, Vector4? tint = null)
    {
        if (strength <= 0.01f) return;
        var size = MathF.Min(clip.Max.X - clip.Min.X, clip.Max.Y - clip.Min.Y);
        var depth = MathF.Min(size * 0.22f, 70f * S);
        const int steps = 16;
        var step = depth / steps;
        var baseCol = tint ?? new Vector4(0, 0, 0, 1);
        for (var i = 0; i < steps; i++)
        {
            var t = 1f - i / (float)steps;
            var a = strength * 0.55f * t * t / (steps * 0.18f);
            var shape = clip.Shrink(step * (i + 0.5f));
            Stroke(dl, shape.Outline(), U32(baseCol with { W = Math.Clamp(a, 0f, 1f) }), step + 1f);
        }
    }

    /// <summary>Rahmen um den Bereich. <paramref name="intensity"/> skaliert Stärke und Leuchten.</summary>
    public static void DrawFrame(ImDrawListPtr dl, in ViewClip clip, FrameStyle style, Vector4 color, float intensity = 1f)
    {
        if (style == FrameStyle.Keiner) return;
        var s = S * Math.Clamp(intensity, 0.3f, 3f);
        var outline = clip.Outline();
        var dark = U32(new Vector4(0, 0, 0, 0.55f * color.W));
        var col = U32(color);

        switch (style)
        {
            case FrameStyle.Schlicht:
                Stroke(dl, outline, dark, 5f * s);
                Stroke(dl, outline, col, 2.5f * s);
                break;

            case FrameStyle.Doppelt:
                Stroke(dl, outline, dark, 6f * s);
                Stroke(dl, outline, col, 2.5f * s);
                Stroke(dl, clip.Shrink(6f * s).Outline(), U32(color with { W = color.W * 0.55f }), 1f * s);
                break;

            case FrameStyle.Leuchten:
                for (var i = 6; i >= 1; i--)
                {
                    var a = color.W * 0.10f * (7 - i) / 6f;
                    Stroke(dl, clip.Shrink(i * 1.8f * s).Outline(), U32(color with { W = a }), 3.6f * s);
                }

                Stroke(dl, outline, U32(color with { W = color.W * 0.35f }), 6f * s);
                Stroke(dl, outline, U32(Vector4.Lerp(color, new Vector4(1, 1, 1, color.W), 0.35f)), 1.8f * s);
                break;

            case FrameStyle.Ornament:
                Stroke(dl, outline, dark, 7f * s);
                Stroke(dl, outline, col, 3f * s);
                Stroke(dl, clip.Shrink(7f * s).Outline(), U32(color with { W = color.W * 0.6f }), 1.2f * s);
                DrawOrnaments(dl, clip, color, s);
                break;
        }
    }

    private static void Diamond(ImDrawListPtr dl, Vector2 c, float r, Vector4 color)
    {
        var top = c + new Vector2(0, -r);
        var right = c + new Vector2(r, 0);
        var bottom = c + new Vector2(0, r);
        var left = c + new Vector2(-r, 0);
        var outline = U32(new Vector4(0, 0, 0, 0.7f * color.W));
        dl.AddQuadFilled(top, right, bottom, left, U32(color));
        dl.AddQuad(top, right, bottom, left, outline, 1.2f * S);
        dl.AddCircleFilled(c, r * 0.3f, U32(new Vector4(0.08f, 0.06f, 0.04f, 0.9f * color.W)), 8);
    }

    private static void DrawOrnaments(ImDrawListPtr dl, in ViewClip clip, Vector4 color, float s)
    {
        if (clip.Circle)
        {
            // Vier Rauten auf den Himmelsrichtungen, plus kleine Zwischenpunkte
            for (var k = 0; k < 8; k++)
            {
                var a = k * MathF.PI / 4f;
                var p = clip.Center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * clip.Radius;
                if (k % 2 == 0 && k != 6) Diamond(dl, p, 7f * s, color); // oben (k = 6) bleibt frei für „N“
                else if (k % 2 == 1) dl.AddCircleFilled(p, 2.5f * s, U32(color), 8);
            }

            return;
        }

        // Eckwinkel und Rauten in den Ecken
        var len = MathF.Min(28f * s, (clip.Max.X - clip.Min.X) * 0.2f);
        var inset = MathF.Max(3f * s, clip.Rounding * 0.3f);
        var corners = new[]
        {
            (clip.Min + new Vector2(inset), new Vector2(1, 1)),
            (new Vector2(clip.Max.X - inset, clip.Min.Y + inset), new Vector2(-1, 1)),
            (clip.Max - new Vector2(inset), new Vector2(-1, -1)),
            (new Vector2(clip.Min.X + inset, clip.Max.Y - inset), new Vector2(1, -1)),
        };
        var col = U32(color);
        foreach (var (c, d) in corners)
        {
            dl.AddLine(c, c + new Vector2(d.X * len, 0), col, 3f * s);
            dl.AddLine(c, c + new Vector2(0, d.Y * len), col, 3f * s);
            Diamond(dl, c + d * 9f * s, 5.5f * s, color);
        }

        // Mittige Rauten an den Kanten
        var mid = clip.Center;
        Diamond(dl, new Vector2(mid.X, clip.Min.Y), 6f * s, color);
        Diamond(dl, new Vector2(mid.X, clip.Max.Y), 6f * s, color);
        Diamond(dl, new Vector2(clip.Min.X, mid.Y), 6f * s, color);
        Diamond(dl, new Vector2(clip.Max.X, mid.Y), 6f * s, color);
    }
}
