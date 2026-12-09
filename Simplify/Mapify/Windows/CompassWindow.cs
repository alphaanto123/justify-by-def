using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Mapify.Map;

namespace Mapify.Windows;

/// <summary>
/// Kompassleiste oben am Bildschirm: Himmelsrichtungen relativ zur Blickrichtung,
/// dazu Ziele (Quests, Events …) in ihrer Richtung mit Entfernung.
/// </summary>
public sealed class CompassWindow : Window
{
    private readonly MapModule plugin;

    public CompassWindow(MapModule plugin)
        : base("Kompass###MapifyCompass",
               ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
               ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse |
               ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoNav |
               ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    /// <summary>Skalierung der Leiste (Einstellung bzw. Layout-Modus).</summary>
    private static float K => Math.Clamp(MapModule.Configuration.CompassScale, 0.5f, 2.5f) * SharedUi.SizeScopes.Area(SharedUi.SizeScopes.Hud);
    private static float BarHeight => 30f * ImGuiHelpers.GlobalScale * K;
    private static float TextBand => 16f * ImGuiHelpers.GlobalScale * K;

    public override bool DrawConditions()
    {
        var cfg = MapModule.Configuration;
        if (!cfg.CompassEnabled && !SharedUi.Layout.LayoutHub.Active) return false;
        if (SharedUi.Layout.LayoutHub.IsHiddenInEditor("mapify.compass")) return false;
        if (!MapModule.ClientState.IsLoggedIn || MapModule.ObjectTable.LocalPlayer == null) return false;
        if (MapModule.GameGui.GameUiHidden) return false;
        var c = MapModule.Condition;
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] ||
            c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51])
            return false;
        return true;
    }

    private int colorDepth = -1;

    public override void PreDraw()
    {
        colorDepth = Simplify.Hud.ColorLevels.Enter("mapify.compass", false);
        var cfg = MapModule.Configuration;
        var sc = ImGuiHelpers.GlobalScale;
        var (pos, size) = LayoutRect();
        Position = pos;
        PositionCondition = ImGuiCond.Always;
        Size = size / sc;
        SizeCondition = ImGuiCond.Always;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar(2);
        SharedUi.ColorScopes.Exit(colorDepth);
        colorDepth = -1;
    }

    /// <summary>Bildschirmrechteck der Leiste (für den Layout-Modus).</summary>
    public static (Vector2 Pos, Vector2 Size) LayoutRect()
    {
        var cfg = MapModule.Configuration;
        var sc = ImGuiHelpers.GlobalScale;
        var w = Math.Clamp(cfg.CompassWidth, 200f, 2000f) * sc * K;
        var h = BarHeight + TextBand + 4f * sc * K;
        var vp = ImGui.GetMainViewport();
        var x = vp.Pos.X + (vp.Size.X - w) / 2f + cfg.CompassOffsetX * sc;
        x = Math.Clamp(x, vp.Pos.X, vp.Pos.X + MathF.Max(0, vp.Size.X - w));
        return (new Vector2(x, vp.Pos.Y + cfg.CompassOffsetY * sc), new Vector2(w, h));
    }

    /// <summary>Leiste an eine Bildschirmposition setzen (Layout-Modus).</summary>
    public static void LayoutMove(Vector2 pos, bool final)
    {
        var cfg = MapModule.Configuration;
        var sc = ImGuiHelpers.GlobalScale;
        var (_, size) = LayoutRect();
        var vp = ImGui.GetMainViewport();
        cfg.CompassOffsetX = (pos.X - (vp.Pos.X + (vp.Size.X - size.X) / 2f)) / sc;
        cfg.CompassOffsetY = Math.Clamp((pos.Y - vp.Pos.Y) / sc, 0f, 4000f);
        if (final) cfg.Save();
    }

    private static readonly string[] CardinalDe = { "N", "NO", "O", "SO", "S", "SW", "W", "NW" };
    private static readonly string[] CardinalEn = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= MathF.Tau;
        while (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    public override void Draw()
    {
        var cfg = MapModule.Configuration;
        // Spielschrift (Axis) in exakter Größe statt der Dalamud-Schrift
        using var uiFont = SharedUi.TextRenderer.PushUi();
        var player = MapModule.ObjectTable.LocalPlayer;
        var map = plugin.Maps.Get(MapModule.ClientState.MapId);
        if (player == null || map == null) return;

        var sc = ImGuiHelpers.GlobalScale * K;
        var alpha = Math.Clamp(cfg.CompassAlpha, 0.1f, 1f);
        var dl = ImGui.GetWindowDrawList();
        var min = ImGui.GetWindowPos();
        var w = ImGui.GetWindowSize().X;
        var barMin = min;
        var barMax = min + new Vector2(w, BarHeight);
        var cx = min.X + w / 2f;
        var cy = min.Y + BarHeight / 2f;

        var p = SharedUi.Theme.P;
        var accent = SharedUi.Theme.Accent;
        uint C(Vector4 v, float a = 1f) => SharedUi.Theme.U32(v with { W = v.W * a * alpha });

        // Leiste
        var rounding = BarHeight / 2f;
        dl.AddRectFilled(barMin + new Vector2(0, 2f * sc), barMax + new Vector2(0, 2f * sc), C(new Vector4(0, 0, 0, 0.25f)), rounding);
        if (SharedUi.ColorScopes.Gradient is { } cg) SharedUi.Gradient.FillRect(dl, barMin, barMax, cg, p.WindowBg.W * 0.8f * alpha, rounding);
        else dl.AddRectFilled(barMin, barMax, C(p.WindowBg, 0.8f), rounding);
        dl.AddRect(barMin, barMax, C(accent, 0.45f), rounding, ImDrawFlags.None, 1f * sc);

        // Blickrichtung: 0 = Norden, im Uhrzeigersinn
        var dir = cfg.CompassFollowCamera && MapRenderer.CameraDirectionTexture() is { } cd ? cd : MapRenderer.FacingTexture(player.Rotation);
        var heading = MathF.Atan2(dir.X, -dir.Y);
        var half = Math.Clamp(cfg.CompassFov, 60f, 360f) * MathF.PI / 360f;
        var usable = w / 2f - rounding;
        var pxPerRad = usable / half;

        dl.PushClipRect(barMin + new Vector2(rounding * 0.5f, 0), barMax - new Vector2(rounding * 0.5f, 0), true);

        // Skala
        var names = SharedUi.Loc.English ? CardinalEn : CardinalDe;
        for (var deg = 0; deg < 360; deg += 15)
        {
            var rel = Wrap(deg * MathF.PI / 180f - heading);
            if (MathF.Abs(rel) > half) continue;
            var x = cx + rel * pxPerRad;
            var fade = 1f - MathF.Pow(MathF.Abs(rel) / half, 3f);
            if (deg % 45 == 0)
            {
                // Haupt-Himmelsrichtungen kräftig, Zwischenrichtungen kleiner und gedämpft; Norden in Akzentfarbe
                var label = names[deg / 45];
                var main = deg % 90 == 0;
                var col = deg == 0 ? C(accent, fade) : main ? C(p.Text, fade) : C(p.TextDim, fade);
                var fsz = ImGui.GetFontSize() * K * (main ? 1f : 0.82f);
                // Nach sichtbarer Schrift auf die Mittellinie (vorher saßen die Buchstaben unter der Mitte)
                SharedUi.TextRenderer.AddTextAt(dl, new Vector2(x, cy), label, col, 0.5f, fsz);
                if (main) SharedUi.TextRenderer.AddTextAt(dl, new Vector2(x + 1f, cy), label, col, 0.5f, fsz);
            }
            else
            {
                var len = BarHeight * 0.22f;
                dl.AddLine(new Vector2(x, cy - len), new Vector2(x, cy + len), C(p.TextDim, 0.8f * fade), 1f * sc);
            }
        }

        // Ziele: ferne zuerst, nahe oben drauf
        var targets = Targets.Collect(map, cfg, MarkerSurface.Kompass);
        var list = new List<(Target T, float Rel, float Dist, float Height)>(targets.Count);
        foreach (var t in targets)
        {
            var world = float.IsNaN(t.World.Y) ? t.World with { Y = player.Position.Y } : t.World;
            var rel = Wrap(Targets.Bearing(player.Position, world) - heading);
            // Höhenpfeil sitzt am Symbol, nicht mehr in der Entfernungsplakette
            var delta = HeightArrows.On(cfg, HeightSurface.Kompass) ? HeightArrows.Delta(cfg, player.Position.Y, HeightArrows.TargetY(t.World)) : float.NaN;
            list.Add((t, rel, Targets.Distance(player.Position, world), delta));
        }

        // Fokusziele (markiertes Symbol, Flagge) zuletzt, also obenauf
        list.Sort((a, b) => a.T.Focus != b.T.Focus ? a.T.Focus.CompareTo(b.T.Focus) : b.Dist.CompareTo(a.Dist));
        var iconSize = BarHeight * 0.86f;
        var labels = new List<(float X, string Text, float Height)>();
        foreach (var (t, rel, dist, height) in list)
        {
            var inside = MathF.Abs(rel) <= half;
            if (!inside && !cfg.CompassShowOffscreen && !t.Focus) continue;
            var x = inside ? cx + rel * pxPerRad : cx + MathF.Sign(rel) * (usable - iconSize * 0.2f);
            var size = (inside ? iconSize : iconSize * 0.7f) * cfg.KindScale(t.Kind, MarkerSurface.Kompass) * (t.Focus ? 1.2f : 1f);
            var pos = new Vector2(x, cy);
            if (t.Focus) MapRenderer.DrawFocus(dl, pos, size, alpha);
            if (t.IconId != 0) MapRenderer.DrawIcon(dl, t.IconId, pos, size);
            else
            {
                dl.AddCircleFilled(pos, 5.5f * sc, C(new Vector4(0, 0, 0, 0.85f)), 16);
                dl.AddCircleFilled(pos, 4f * sc, C(new Vector4(0.35f, 0.75f, 1f, 1f)), 16);
            }

            HeightArrows.Draw(dl, cfg, pos, t.IconId != 0 ? size : 11f * sc, height, alpha);

            if (!inside)
            {
                // Pfeil nach außen: Ziel liegt hinter dem sichtbaren Bereich
                var s = MathF.Sign(rel);
                if (t.Focus)
                {
                    var ftip = new Vector2(x + s * (size / 2f + 9f * sc), cy);
                    MapRenderer.DrawFocusArrow(dl, ftip, new Vector2(s, 0), 8f * sc, alpha);
                }
                else
                {
                    var tip = new Vector2(x + s * (size / 2f + 6f * sc), cy);
                    dl.AddTriangleFilled(tip, tip - new Vector2(s * 5f * sc, 4f * sc), tip - new Vector2(s * 5f * sc, -4f * sc), C(accent, 0.9f));
                }
            }
            else if (cfg.CompassShowDistance || t.Focus)
            {
                labels.Add((x, Targets.FormatDistance(dist), float.NaN));
            }
        }

        dl.PopClipRect();

        // Mittelmarke
        var mark = 5f * sc;
        dl.AddTriangleFilled(new Vector2(cx, barMax.Y - mark), new Vector2(cx - mark, barMax.Y + 1f), new Vector2(cx + mark, barMax.Y + 1f), C(accent));

        // Entfernungen unter der Leiste: nächste Ziele zuerst, überlappende fernere entfallen
        var taken = new List<(float L, float R)>();
        for (var i = labels.Count - 1; i >= 0; i--)
        {
            var (x, text, height) = labels[i];
            var size = MinimapRing.DistanceLabel(dl, default, text, height, alpha, measureOnly: true);
            float l = x - size.X / 2f - 2f * sc, r = x + size.X / 2f + 2f * sc;
            var free = true;
            foreach (var (tl, tr) in taken)
                if (l < tr && r > tl) { free = false; break; }
            if (!free) continue;
            taken.Add((l, r));
            MinimapRing.DistanceLabel(dl, new Vector2(x, barMax.Y + 3f * sc), text, height, alpha);
        }
    }
}
