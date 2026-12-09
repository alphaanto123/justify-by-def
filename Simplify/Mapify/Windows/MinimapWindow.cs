using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Mapify.Map;

namespace Mapify.Windows;

/// <summary>Kleine, rahmenlose Minimap, die dem Spieler folgt.</summary>
public sealed class MinimapWindow : Window
{
    private const float MinZoom = 0.3f;
    private const float MaxZoom = 6f;

    private readonly MapModule plugin;

    public MinimapWindow(MapModule plugin)
        : base("Minimap###MapPlusMinimap",
               ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
               ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse |
               ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav)
    {
        this.plugin = plugin;
        Position = new Vector2(1650, 60);
        PositionCondition = ImGuiCond.FirstUseEver;
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    public override bool DrawConditions()
    {
        if (!MapModule.Configuration.MinimapEnabled && !SharedUi.Layout.LayoutHub.Active) return false;
        if (SharedUi.Layout.LayoutHub.IsHiddenInEditor("mapify.minimap")) return false;
        if (!MapModule.ClientState.IsLoggedIn || MapModule.ObjectTable.LocalPlayer == null) return false;
        if (MapModule.GameGui.GameUiHidden) return false;
        var c = MapModule.Condition;
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] ||
            c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51])
            return false;
        return true;
    }

    private const float SnapDistance = 28f;
    private const float SnapMargin = 8f;

    private bool dragging;
    private Vector2 dragPos;
    private Vector2 windowSizePx;

    private int colorDepth = -1;

    public override void PreDraw()
    {
        colorDepth = Simplify.Hud.ColorLevels.Enter("mapify.minimap", false);
        var cfg = MapModule.Configuration;
        windowSizePx = WindowSize(cfg);

        // Dalamud skaliert Size selbst mit GlobalScale, daher hier unskaliert übergeben.
        Size = windowSizePx / ImGuiHelpers.GlobalScale;
        SizeCondition = ImGuiCond.Always;

        // Position verwalten wir selbst: an einer Bildschirmecke verankert, immer vollständig sichtbar.
        Flags |= ImGuiWindowFlags.NoMove;
        // Kein NoInputs mehr beim Sperren: sonst meldet ImGui kein Hover und das Mausrad zoomt die Spielkamera.
        // Gesperrt verhindert nur das Verschieben (siehe Draw).
        Flags &= ~ImGuiWindowFlags.NoInputs;

        Position = dragging ? ClampToScreen(dragPos, windowSizePx) : AnchoredPosition(cfg, windowSizePx);
        PositionCondition = ImGuiCond.Always;

        themePushed = SharedUi.Theme.Push(new Vector2(8, 8) * ImGuiHelpers.GlobalScale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        themePushed.Vars++;
    }

    private (int Colors, int Vars) themePushed;

    /// <summary>Fenstergröße in Pixeln, direkt aus der Konfiguration (auch für den Layout-Modus beim Skalieren).</summary>
    private static Vector2 WindowSize(Configuration cfg)
    {
        var size = cfg.MinimapSize * ImGuiHelpers.GlobalScale * SharedUi.SizeScopes.Area(SharedUi.SizeScopes.Hud);
        var (zone, info, infoTop) = TextLines(cfg);
        // Ortsname und Info-Zeile teilen sich unten eine Leiste
        var lines = (cfg.MinimapShowCoordinates ? 1 : 0) + (zone || (info && !infoTop) ? 1 : 0);
        var lineH = SharedUi.Widgets.PlateHeight + 6f * ImGuiHelpers.GlobalScale;
        var extra = (lines > 0 ? lines * lineH + 4f : 0) + (infoTop ? lineH : 0);
        var ring = MinimapRing.Width(cfg);
        return new Vector2(size + 16 + 2 * ring, size + 16 + 2 * ring + extra);
    }

    private static Vector2 AnchoredPosition(Configuration cfg, Vector2 win)
    {
        var vp = ImGui.GetMainViewport();
        var right = cfg.MinimapAnchor is MinimapAnchor.TopRight or MinimapAnchor.BottomRight;
        var bottom = cfg.MinimapAnchor is MinimapAnchor.BottomLeft or MinimapAnchor.BottomRight;
        var x = right ? vp.Pos.X + vp.Size.X - win.X - cfg.MinimapOffset.X : vp.Pos.X + cfg.MinimapOffset.X;
        var y = bottom ? vp.Pos.Y + vp.Size.Y - win.Y - cfg.MinimapOffset.Y : vp.Pos.Y + cfg.MinimapOffset.Y;
        return ClampToScreen(new Vector2(x, y), win);
    }

    private static Vector2 ClampToScreen(Vector2 pos, Vector2 win)
    {
        var vp = ImGui.GetMainViewport();
        var maxPos = vp.Pos + Vector2.Max(Vector2.Zero, vp.Size - win);
        return Vector2.Clamp(pos, vp.Pos, maxPos);
    }

    /// <summary>Nach dem Ziehen: nächste Ecke als Anker wählen und ggf. an Rändern einrasten.</summary>
    private static void StoreAnchor(Configuration cfg, Vector2 pos, Vector2 win, bool snap = true, bool save = true)
    {
        var vp = ImGui.GetMainViewport();
        pos = ClampToScreen(pos, win);
        var center = pos + win / 2f;
        var right = center.X > vp.Pos.X + vp.Size.X / 2f;
        var bottom = center.Y > vp.Pos.Y + vp.Size.Y / 2f;

        var offX = right ? vp.Pos.X + vp.Size.X - (pos.X + win.X) : pos.X - vp.Pos.X;
        var offY = bottom ? vp.Pos.Y + vp.Size.Y - (pos.Y + win.Y) : pos.Y - vp.Pos.Y;

        if (snap && cfg.MinimapSnap)
        {
            if (offX < SnapDistance) offX = SnapMargin;
            if (offY < SnapDistance) offY = SnapMargin;
        }

        cfg.MinimapAnchor = (right, bottom) switch
        {
            (false, false) => MinimapAnchor.TopLeft,
            (true, false) => MinimapAnchor.TopRight,
            (false, true) => MinimapAnchor.BottomLeft,
            _ => MinimapAnchor.BottomRight,
        };
        cfg.MinimapOffset = new Vector2(MathF.Max(0, offX), MathF.Max(0, offY));
        if (save) cfg.Save();
    }

    /// <summary>Bildschirmrechteck der Minimap (für den Layout-Modus).</summary>
    public (Vector2 Pos, Vector2 Size) LayoutRect()
    {
        var win = WindowSize(MapModule.Configuration);
        return (AnchoredPosition(MapModule.Configuration, win), win);
    }

    /// <summary>Minimap an eine Bildschirmposition setzen (Layout-Modus; das Einrasten übernimmt der Layout-Modus).</summary>
    public void LayoutMove(Vector2 pos, bool final)
    {
        var (_, win) = LayoutRect();
        StoreAnchor(MapModule.Configuration, pos, win, snap: false, save: final);
    }

    public override void PostDraw()
    {
        SharedUi.Theme.Pop(themePushed);
        SharedUi.ColorScopes.Exit(colorDepth);
        colorDepth = -1;
    }

    public override void Draw()
    {
        // Spielschrift (Axis) in exakter Größe statt der Dalamud-Schrift, auch für Tooltips
        using var uiFont = SharedUi.TextRenderer.PushUi();
        var cfg = MapModule.Configuration;
        var player = MapModule.ObjectTable.LocalPlayer;
        var map = plugin.Maps.Get(MapModule.ClientState.MapId);
        if (player == null || map == null) return;

        var size = cfg.MinimapSize * ImGuiHelpers.GlobalScale * SharedUi.SizeScopes.Area(SharedUi.SizeScopes.Hud);
        // Außenrand (Richtung + Entfernung zu Zielen) liegt rund um die Minimap
        var ring = MinimapRing.Width(cfg);
        var (showZone, showInfo, infoTop) = TextLines(cfg);
        var top = ImGui.GetCursorScreenPos();
        if (infoTop)
        {
            // Info-Zeile über der Minimap
            ImGui.SetCursorScreenPos(top + new Vector2(ring, 0));
            CenteredBar(cfg, null, true, size + 2 * ring, top.X);
            ImGui.SetCursorScreenPos(new Vector2(top.X, ImGui.GetCursorScreenPos().Y));
        }

        var origin = ImGui.GetCursorScreenPos();
        var min = origin + new Vector2(ring);
        var max = min + new Vector2(size);
        var circle = cfg.MinimapShape == MinimapShape.Round;

        ImGui.InvisibleButton("##minimapcanvas", new Vector2(size + 2 * ring));
        var hovered = ImGui.IsItemHovered();
        var io = ImGui.GetIO();

        if (hovered && io.MouseWheel != 0)
        {
            cfg.MinimapZoom = Math.Clamp(cfg.MinimapZoom * MathF.Pow(1.15f, io.MouseWheel), MinZoom, MaxZoom);
            cfg.Save();
        }

        // Verschieben per Ziehen (Fensterposition verwalten wir selbst)
        if (!cfg.MinimapLocked && !SharedUi.Layout.LayoutHub.Active && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4f))
        {
            if (!dragging)
            {
                dragging = true;
                dragPos = ImGui.GetWindowPos();
            }

            dragPos += io.MouseDelta;
        }
        else if (dragging && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            dragging = false;
            StoreAnchor(cfg, dragPos, windowSizePx);
        }

        if (dragging)
            DrawSnapGuides();

        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            plugin.MapWindow.Open(0);

        var rotation = cfg.MinimapRotation switch
        {
            MinimapRotation.Camera => MapRenderer.CameraDirectionTexture() is { } d ? MapRenderer.RotationForUp(d) : 0f,
            MinimapRotation.Player => MapRenderer.RotationForUp(MapRenderer.FacingTexture(player.Rotation)),
            _ => 0f,
        };

        var view = new MapView
        {
            ScreenCenter = (min + max) / 2f,
            TexCenter = map.WorldToTexture(player.Position),
            Scale = cfg.MinimapZoom * ImGuiHelpers.GlobalScale * 0.5f,
            Rotation = rotation,
        };

        var dl = ImGui.GetWindowDrawList();
        var rounding = cfg.MinimapCornerRadius * ImGuiHelpers.GlobalScale;
        var clip = new ViewClip(min, max, circle, circle ? 0f : rounding);
        var bg = ImGui.ColorConvertFloat4ToU32(MapStyle.OutsideColor(MapStyle.ActiveTheme(cfg, true)) with { W = 0.85f * cfg.MinimapAlpha });
        var frameColor = cfg.FrameColorResolved() with { W = cfg.FrameColorResolved().W * cfg.MinimapAlpha };
        var border = ImGui.ColorConvertFloat4ToU32(frameColor);

        dl.PushClipRect(min, max, true);
        if (SharedUi.ColorScopes.Gradient is { } mg)
        {
            var ga = 0.85f * cfg.MinimapAlpha;
            if (circle) SharedUi.Gradient.FillCircle(dl, clip.Center, clip.Radius, mg, ga);
            else SharedUi.Gradient.FillRect(dl, min, max, mg, ga, rounding);
        }
        else if (circle) dl.AddCircleFilled(clip.Center, clip.Radius, bg, 96);
        else dl.AddRectFilled(min, max, bg, rounding);

        // Textur minimal einrücken, damit der Rahmen die Kanten sicher überdeckt
        var texClip = new ViewClip(min + new Vector2(1.5f), max - new Vector2(1.5f), circle, circle ? 0f : MathF.Max(0f, rounding - 1.5f));
        MapRenderer.DrawMapTexture(dl, map, view, texClip, cfg.MinimapAlpha, true);
        MapFrames.DrawVignette(dl, texClip, cfg.MinimapVignette * cfg.MinimapAlpha);
        var tooltip = MapRenderer.DrawLayers(dl, map, view, clip, cfg, true, hovered ? io.MousePos : null);
        var tooltipQuest = MapRenderer.TooltipQuest;
        var tooltipOthers = new System.Collections.Generic.List<string>(MapRenderer.TooltipQuestOthers);
        dl.PopClipRect();

        // Rahmen und Nord-Markierung
        MapFrames.DrawFrame(dl, clip, cfg.MinimapFrame, frameColor, cfg.FrameThickness);

        var north = MapView.Rotate(new Vector2(0, -1), rotation);
        var nr = 9f * ImGuiHelpers.GlobalScale;
        var nPos = circle ? clip.Center + north * (clip.Radius - nr - 1f) : clip.ClampToEdge(clip.Center + north * size, nr + 1f);
        dl.AddCircleFilled(nPos, nr, ImGui.ColorConvertFloat4ToU32(new Vector4(0.15f, 0.12f, 0.08f, 0.95f)), 24);
        // „N“ optisch mittig im Kreis (nach Glyphe, nicht nach Zeilenhöhe), Größe passend zum Kreis
        SharedUi.TextRenderer.AddTextAt(dl, nPos, "N", border, 0.5f, MathF.Min(ImGui.GetFontSize(), nr * 1.45f));

        string? ringTooltip = null;
        if (ring > 0)
        {
            dl.PushClipRect(ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize(), false);
            ringTooltip = MinimapRing.Draw(dl, map, view, clip, cfg, player.Position, hovered ? io.MousePos : null, hovered, cfg.MinimapAlpha);
            dl.PopClipRect();
        }

        // Mittelklick wie auf der großen Karte: Symbol (auch auf dem Außenrand) markieren bzw. Markierung aufheben,
        // auf der Flagge entfernen, auf freier Fläche Flagge setzen
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Middle))
        {
            if (ring > 0 && MinimapRing.HoverTarget is { } rt)
            {
                if (rt.Kind == MarkerKind.Flagge) MapWindow.ClearFlag();
                else if (rt.IconId != 0) MapPin.Toggle(rt.Quest?.MapId ?? map.MapId, rt.Quest?.Position ?? rt.World, rt.IconId, rt.Quest?.Text ?? rt.Label);
            }
            else if (MapRenderer.MinimapHoverPick is { } pk)
                MapPin.Toggle(pk.MapId, pk.World, pk.IconId, pk.Label);
            else if (clip.Contains(io.MousePos))
                MapWindow.HandleFlagClick(map, view, io.MousePos);
        }

        // Text unter der Karte
        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y + ring + 4));
        var bottomInfo = showInfo && !infoTop;
        if (showZone || bottomInfo)
            // volle Fensterbreite inkl. Außenrand nutzen, nicht nur die Kartenbreite
            CenteredBar(cfg, showZone ? map.Name : null, bottomInfo, size + 2 * ring, min.X - ring);
        if (cfg.MinimapShowCoordinates)
        {
            var c = map.TextureToMapCoords(view.TexCenter);
            CenteredText($"X: {c.X:0.0}  Y: {c.Y:0.0}", size, min.X, dim: showZone || (showInfo && !infoTop));
        }

        if (tooltip != null)
        {
            if (tooltipQuest is { } tq) Simplify.Hud.Cards.QuestCard.Tooltip(tq, others: tooltipOthers);
            else SharedUi.Widgets.Tooltip(tooltip);
        }
        else if (ringTooltip != null)
        {
            if (MinimapRing.TooltipQuest is { } rq) Simplify.Hud.Cards.QuestCard.Tooltip(rq, MinimapRing.TooltipExtra);
            else SharedUi.Widgets.Tooltip(ringTooltip);
        }
    }

    /// <summary>Zeigt beim Ziehen die Einrastzonen an den Bildschirmrändern.</summary>
    private static void DrawSnapGuides()
    {
        if (!MapModule.Configuration.MinimapSnap) return;
        var vp = ImGui.GetMainViewport();
        var dl = ImGui.GetForegroundDrawList();
        var col = ImGui.ColorConvertFloat4ToU32(new Vector4(0.80f, 0.70f, 0.45f, 0.35f));
        dl.AddRect(vp.Pos + new Vector2(SnapMargin), vp.Pos + vp.Size - new Vector2(SnapMargin), col, 0f, ImDrawFlags.None, 2f);
    }

    /// <summary>Beschriftung unter der Minimap als Plakette im Fensterdesign (lesbar auf jedem Hintergrund).</summary>
    /// <summary>Welche Textzeilen die Minimap hat: Ortsname, Info-Zeile, und ob die Info-Zeile oben steht.</summary>
    private static (bool Zone, bool Info, bool InfoTop) TextLines(Configuration cfg)
    {
        var info = InfoLine.AnyEnabled(cfg);
        var zone = cfg.MinimapShowZoneName && !(info && cfg.MinimapInfoPosition == MinimapInfoPosition.StattOrt);
        return (zone, info, info && cfg.MinimapInfoPosition == MinimapInfoPosition.Oben);
    }

    /// <summary>Eine Leiste aus Ortsname und/oder Info-Elementen (mit Symbolen), zentriert unter bzw. über der Minimap.</summary>
    private static void CenteredBar(Configuration cfg, string? zone, bool info, float width, float left)
    {
        var h = SharedUi.Widgets.PlateHeight;
        var y = ImGui.GetCursorScreenPos().Y;
        InfoLine.Draw(ImGui.GetWindowDrawList(), new Vector2(left + width / 2f, y + h / 2f), width, cfg, zone, info, cfg.MinimapAlpha);
        ImGui.Dummy(new Vector2(width, h));
        ImGui.SetCursorScreenPos(new Vector2(left, y + h + 6f * ImGuiHelpers.GlobalScale));
    }

    private static void CenteredText(string text, float width, float left, bool dim = false)
    {
        var h = SharedUi.Widgets.PlateHeight;
        var y = ImGui.GetCursorScreenPos().Y;
        SharedUi.Widgets.Plate(ImGui.GetWindowDrawList(), new Vector2(left + width / 2f, y + h / 2f), text,
                                 MapModule.Configuration.MinimapAlpha, maxWidth: width, dim: dim);
        ImGui.Dummy(new Vector2(width, h));
        ImGui.SetCursorScreenPos(new Vector2(left, y + h + 6f * ImGuiHelpers.GlobalScale));
    }
}
