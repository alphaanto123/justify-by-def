using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Mapify.Map;

namespace Mapify.Windows;

/// <summary>Große, frei verschieb- und zoombare Karte.</summary>
public sealed class MapWindow : Window
{
    private const float MinScale = 0.15f;
    private const float MaxScale = 6f;

    private readonly MapModule plugin;
    private uint shownMapId;
    private Vector2 texCenter = new(MapContext.TextureSize / 2f);
    private float scale = 0.5f;
    private bool followPlayer;
    private bool draggedThisClick;

    private const ImGuiWindowFlags FullscreenFlags =
        ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse;
    private bool wasFullscreen;
    private bool restoreWindowed;
    private Vector2 windowedPos = new(100, 100);
    private Vector2 windowedSize = new(900, 760);
    private Vector2? pendingPos;
    private Vector2? pendingSize;

    /// <summary>Breite in Pixeln, die im Layout-Editor 100 % entspricht.</summary>
    public const float LayoutBaseWidth = 1000f;

    /// <summary>Im Layout-Editor im Bereich „Karte“ geöffnet (wird danach wieder geschlossen).</summary>
    public bool OpenedForEditor;

    public MapWindow(MapModule plugin) : base("Karte###MapPlusMap", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoTitleBar)
    {
        this.plugin = plugin;
        Size = new Vector2(900, 760);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 280), MaximumSize = new Vector2(float.MaxValue) };
        followPlayer = MapModule.Configuration.MapFollowPlayer;
    }

    public uint ShownMapId => shownMapId;

    /// <summary>Auftrag, auf den nach dem Öffnen zentriert wird, sobald seine Marker bekannt sind.</summary>
    private uint pendingCenterQuest;
    private string? pendingCenterTitle;
    private long pendingCenterUntil;

    /// <summary>Öffnet die Karte für eine bestimmte Map (0 = aktuelle Position), optional zentriert auf einen Auftrag.</summary>
    public void Open(uint mapId, uint questId = 0, string? questTitle = null)
    {
        var current = MapModule.ClientState.MapId;
        shownMapId = mapId != 0 ? mapId : current;
        followPlayer = shownMapId == current && MapModule.Configuration.MapFollowPlayer && questId == 0;
        if (!followPlayer)
            texCenter = new Vector2(MapContext.TextureSize / 2f);

        pendingCenterQuest = questId;
        pendingCenterTitle = questTitle;
        pendingCenterUntil = Environment.TickCount64 + 2000;
        if (questId != 0) MapRenderer.StartHighlight(questId, questTitle);
        else MapRenderer.HighlightQuestId = 0;
        IsOpen = true;
    }

    public override void OnClose() => MapRenderer.HighlightQuestId = 0;

    public override void OnOpen()
    {
        if (shownMapId == 0)
            shownMapId = MapModule.ClientState.MapId;
    }

    /// <summary>Im Layout-Editor nur im Bereich „Karte“ zeigen, nicht bei den Komponenten.</summary>
    public override bool DrawConditions()
        => SharedUi.Layout.LayoutHub.Active
               ? SharedUi.Layout.LayoutHub.IsEditingElement("mapify.map") && !SharedUi.Layout.LayoutHub.IsHiddenInEditor("mapify.map")
               : !(MapModule.Configuration.MapYieldToJournal && GameJournalOpen());

    /// <summary>
    /// Ist das Journal des Spiels sichtbar? Spielfenster liegen immer unter den Plugin-Fenstern, deshalb macht die Karte
    /// solange Platz (bleibt offen und erscheint wieder, wenn das Journal schließt).
    /// </summary>
    private static unsafe bool GameJournalOpen()
    {
        var byName = "";
        foreach (var name in JournalAddons)
        {
            var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)MapModule.GameGui.GetAddonByName(name).Address;
            if (addon != null && addon->IsVisible) byName = name;
        }

        // Über den Agenten: unabhängig vom Fensternamen (aktiv, solange das Journal offen ist)
        var agentActive = false;
        var agentAddon = "";
        var module = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentModule.Instance();
        var agent = module != null ? module->GetAgentByInternalId(AgentId.QuestJournal) : null;
        if (agent != null && agent->IsAgentActive())
        {
            agentActive = true;
            var id = agent->GetAddonId();
            var mgr = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
            if (id != 0 && mgr != null)
            {
                var unit = mgr->GetAddonById((ushort)id);
                if (unit != null) agentAddon = $"{unit->NameString}{(unit->IsVisible ? "" : " (unsichtbar)")}";
            }
        }

        var open = byName.Length > 0 || agentActive;
        if (open != journalWasOpen)
        {
            journalWasOpen = open;
            MapModule.Log.Information($"[Mapify] Spiel-Journal {(open ? "offen" : "geschlossen")}: Fenster „{byName}“, Agent {(agentActive ? "aktiv" : "inaktiv")} {agentAddon} → Karte {(open && MapModule.Configuration.MapYieldToJournal ? "weicht aus" : "sichtbar")}");
        }

        return open;
    }

    private static bool journalWasOpen;

    private static readonly string[] JournalAddons = { "Journal", "JournalDetail" };

    // ---- Layout-Editor -------------------------------------------------------------------------

    /// <summary>Fensterfläche in Bildschirmpixeln (Vollbild = Hauptbildschirm).</summary>
    public (Vector2 Pos, Vector2 Size) LayoutRect()
    {
        if (MapModule.Configuration.MapFullscreen)
        {
            var vp = ImGui.GetMainViewport();
            return (vp.Pos, vp.Size);
        }

        return (pendingPos ?? windowedPos, pendingSize ?? windowedSize);
    }

    public void LayoutMove(Vector2 pos, bool final)
    {
        if (MapModule.Configuration.MapFullscreen) return;
        pendingPos = pos;
        windowedPos = pos;
    }

    public float LayoutScale() => (MapModule.Configuration.MapFullscreen ? ImGui.GetMainViewport().Size.X : (pendingSize ?? windowedSize).X) / LayoutBaseWidth;

    public void LayoutSetScale(float scale, bool final)
    {
        if (MapModule.Configuration.MapFullscreen) return;
        var cur = pendingSize ?? windowedSize;
        var aspect = cur.X > 1f ? cur.Y / cur.X : 0.85f;
        var s = ImGuiHelpers.GlobalScale;
        var w = MathF.Max(scale * LayoutBaseWidth, 320f * s);
        var h = MathF.Max(w * aspect, 280f * s);
        pendingSize = new Vector2(MathF.Round(w), MathF.Round(h));
        windowedSize = pendingSize.Value;
    }

    private int colorDepth = -1;

    public override void PreDraw()
    {
        colorDepth = Simplify.Hud.ColorLevels.Enter("mapify.map", true);
        var cfg = MapModule.Configuration;
        if (!cfg.MapFullscreen && (pendingPos != null || pendingSize != null) && !wasFullscreen)
        {
            if (pendingPos is { } pp)
            {
                Position = pp;
                PositionCondition = ImGuiCond.Always;
            }

            if (pendingSize is { } ps)
            {
                Size = ps / ImGuiHelpers.GlobalScale;
                SizeCondition = ImGuiCond.Always;
            }

            pendingPos = null;
            pendingSize = null;
            restoreWindowed = true;
        }

        if (cfg.MapLocked && !cfg.MapFullscreen)
            Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;

        if (cfg.MapFullscreen)
        {
            var vp = ImGui.GetMainViewport();
            Flags |= FullscreenFlags;
            Position = vp.Pos;
            PositionCondition = ImGuiCond.Always;
            Size = vp.Size / ImGuiHelpers.GlobalScale;
            SizeCondition = ImGuiCond.Always;
            BgAlpha = cfg.MapFullscreenDim;
            wasFullscreen = true;
        }
        else
        {
            Flags &= ~FullscreenFlags;
            if (cfg.MapLocked) Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
            BgAlpha = SharedUi.ColorScopes.Gradient != null ? 0f : cfg.MapBackgroundAlpha;
            if (wasFullscreen)
            {
                // Einmalig die alte Fenstergröße/-position wiederherstellen
                Position = windowedPos;
                PositionCondition = ImGuiCond.Always;
                Size = windowedSize / ImGuiHelpers.GlobalScale;
                SizeCondition = ImGuiCond.Always;
                wasFullscreen = false;
                restoreWindowed = true;
            }
            else if (restoreWindowed)
            {
                Position = null;
                Size = new Vector2(900, 760);
                SizeCondition = ImGuiCond.FirstUseEver;
                restoreWindowed = false;
            }
        }

        PushTheme();
    }

    private (int Colors, int Vars) themePushed;

    /// <summary>Design setzen (eigene Fensterfarbe, keine Ränder um die Karte).</summary>
    private void PushTheme()
    {
        themePushed = SharedUi.Theme.Push(Vector2.Zero);
        if (MapModule.Configuration.MapFullscreen)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            themePushed.Vars += 2;
        }
    }

    public override void PostDraw()
    {
        SharedUi.Theme.Pop(themePushed);
        SharedUi.ColorScopes.Exit(colorDepth);
        colorDepth = -1;
    }

    public void ToggleFullscreen()
    {
        MapModule.Configuration.MapFullscreen = !MapModule.Configuration.MapFullscreen;
        MapModule.Configuration.Save();
    }

    public override void Draw()
    {
        // Spielschrift (Axis) in exakter Größe statt der Dalamud-Schrift, auch für Tooltips
        using var uiFont = SharedUi.TextRenderer.PushUi();
        var cfg = MapModule.Configuration;
        if (!cfg.MapFullscreen && SharedUi.ColorScopes.Gradient is { } mg) SharedUi.Gradient.WindowBackground(mg, cfg.MapBackgroundAlpha);
        if (!cfg.MapFullscreen && !restoreWindowed)
        {
            windowedPos = ImGui.GetWindowPos();
            windowedSize = ImGui.GetWindowSize();
        }

        // Beim Zonenwechsel mitwandern, solange der Spieler verfolgt wird.
        if (followPlayer && shownMapId != MapModule.ClientState.MapId)
            shownMapId = MapModule.ClientState.MapId;

        var map = plugin.Maps.Get(shownMapId);
        var s = ImGuiHelpers.GlobalScale;
        var toolbarH = 42f * s;
        var transparentBar = cfg.MapToolbarTransparent;
        var winMin = ImGui.GetCursorScreenPos();
        var winAvail = ImGui.GetContentRegionAvail();
        var winMax = winMin + winAvail;

        if (map == null)
        {
            ImGui.SetCursorScreenPos(winMin + new Vector2(16 * s, toolbarH + 12 * s));
            ImGui.TextDisabled(SharedUi.Loc.T("Keine Karte für diesen Ort verfügbar."));
            DrawToolbar(map, winMin, winMax.X, toolbarH, false);
            return;
        }

        // Über einen Auftrag geöffnet: auf ihn zentrieren (Marker können einen Moment später kommen)
        if (pendingCenterQuest != 0)
        {
            if (QuestSources.Find(pendingCenterQuest, pendingCenterTitle, map.MapId) is { } q)
            {
                texCenter = map.WorldToTexture(q.Position);
                // Heranzoomen, damit der Auftrag nicht im Übersichtsmaßstab untergeht
                scale = Math.Clamp(MathF.Max(scale, 1f), MinScale, MaxScale);
                followPlayer = false;
                MapModule.Log.Information($"[Mapify] Auftrag {pendingCenterQuest} „{pendingCenterTitle}“ gefunden (Marker {q.ObjectiveId}), zentriert");
                pendingCenterQuest = 0;
            }
            else if (Environment.TickCount64 > pendingCenterUntil)
            {
                MapModule.Log.Warning($"[Mapify] Auftrag {pendingCenterQuest} „{pendingCenterTitle}“ auf Map {map.MapId} nicht gefunden. Marker:{QuestSources.Describe(map.MapId)}");
                pendingCenterQuest = 0;
            }
        }

        var player = MapModule.ObjectTable.LocalPlayer;
        if (followPlayer && player != null && MapModule.ClientState.MapId == map.MapId)
            texCenter = map.WorldToTexture(player.Position);

        // Kartenbereich: bei transparenter Leiste das ganze Fenster, sonst darunter mit kleinem Rand.
        var fullscreen = cfg.MapFullscreen;
        var inset = transparentBar || fullscreen ? 0f : 8f * s;
        var min = transparentBar ? winMin : winMin + new Vector2(inset, toolbarH);
        var max = winMax - new Vector2(inset);
        // Auftragsliste als Leiste neben der Karte: Kartenfläche um ihre Breite verkleinern
        var sidebar = SidebarRect(winMin, winMax, toolbarH, inset);
        if (sidebar is { } sb)
        {
            var gap = MathF.Max(inset, 6f * s);
            if (MapModule.Configuration.Quests.MapMode == Quests.QuestMapMode.Links) min.X = sb.Max.X + gap;
            else max.X = sb.Min.X - gap;
        }

        var avail = max - min;
        if (avail.X < 10 || avail.Y < 10)
        {
            DrawToolbar(map, winMin, winMax.X, toolbarH, transparentBar);
            return;
        }

        var rounding = fullscreen ? 0f : transparentBar ? ImGui.GetStyle().WindowRounding : 8f * s;

        // Unsichtbarer Button nimmt Maus-Eingaben für Pan/Zoom entgegen (nicht unter der Leiste).
        var inputMin = new Vector2(min.X, winMin.Y + toolbarH);
        ImGui.SetCursorScreenPos(inputMin);
        ImGui.InvisibleButton("##mapcanvas", Vector2.Max(new Vector2(1), max - inputMin), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight | ImGuiButtonFlags.MouseButtonMiddle);
        var hovered = ImGui.IsItemHovered();
        var io = ImGui.GetIO();

        var view = new MapView { ScreenCenter = (min + max) / 2f, TexCenter = texCenter, Scale = scale, Rotation = 0 };
        if (ImGui.IsItemActivated())
            draggedThisClick = false;

        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            draggedThisClick = true;
            texCenter -= io.MouseDelta / scale;
            followPlayer = false;
            view.TexCenter = texCenter;
        }

        if (hovered && io.MouseWheel != 0)
        {
            // Zoom um die Mausposition herum
            // Untergrenze gleich hier berücksichtigen: Am Zoom-Limit darf sich die Karte nicht verschieben.
            var minScale = cfg.MapClampToBounds
                ? Math.Clamp(MathF.Max(avail.X, avail.Y) / MapContext.TextureSize, MinScale, MaxScale)
                : MinScale;
            var newScale = Math.Clamp(scale * MathF.Pow(1.15f, io.MouseWheel), minScale, MaxScale);
            if (MathF.Abs(newScale - scale) > 1e-4f)
            {
                var before = view.ToTexture(io.MousePos);
                scale = newScale;
                view.Scale = scale;
                var after = view.ToTexture(io.MousePos);
                if (!followPlayer)
                {
                    texCenter += before - after;
                    view.TexCenter = texCenter;
                }
            }
        }

        // Option: Ansicht auf die Kartenfläche begrenzen (kein leerer Bereich neben der Karte)
        if (cfg.MapClampToBounds)
        {
            var coverScale = Math.Min(MathF.Max(avail.X, avail.Y) / MapContext.TextureSize, MaxScale);
            if (scale < coverScale) scale = coverScale;
            // Je Achse: Ist der Karteninhalt kleiner als die Ansicht, wird er zentriert und fixiert,
            // sonst darf nur innerhalb des Inhalts verschoben werden.
            var half = avail / 2f / scale;
            var (cMin, cMax) = map.ContentBounds;
            var cCenter = (cMin + cMax) / 2f;
            texCenter = new Vector2(
                cMax.X - cMin.X <= half.X * 2 ? cCenter.X : Math.Clamp(texCenter.X, cMin.X + half.X, cMax.X - half.X),
                cMax.Y - cMin.Y <= half.Y * 2 ? cCenter.Y : Math.Clamp(texCenter.Y, cMin.Y + half.Y, cMax.Y - half.Y));
            view.Scale = scale;
            view.TexCenter = texCenter;
        }

        // Linksklick (ohne Ziehen) auf ein Gebiet der Regions-/Weltkarte → hineinwechseln
        var hoveredLink = hovered ? MapRenderer.HitTestLink(map, view, io.MousePos, cfg) : 0u;
        // Auftragssymbol unter der Maus (aus dem letzten Bild): Klick öffnet das Kontextfenster, Vorrang vor dem Gebiet
        var hoveredQuest = hovered && MapRenderer.HoveredQuestFrame >= ImGui.GetFrameCount() - 1 && MapRenderer.HoveredQuest is { ObjectiveId: not 0 } hq
                               ? hq
                               : (QuestMarker?)null;
        if (hoveredLink != 0 || hoveredQuest != null)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsItemDeactivated() && ImGui.IsMouseReleased(ImGuiMouseButton.Left) && !draggedThisClick && hoveredQuest is { } clickedQuest)
        {
            var leve = clickedQuest.IsLeve;
            var id = (ushort)(leve ? clickedQuest.ObjectiveId : clickedQuest.ObjectiveId & 0xFFFF);
            Quests.QuestMenu.Open(new Quests.QuestEntry(id, leve, clickedQuest.Text, clickedQuest.IconId, "", new(), 0, clickedQuest.MapId, true), false);
            hoveredLink = 0;
        }

        // Nur beim Loslassen der LINKEN Taste: Sonst würde das Loslassen nach einem Rechtsklick (übergeordnete Karte)
        // oder Mittelklick (Flagge) über einem Gebiet sofort wieder hineinwechseln.
        if (ImGui.IsItemDeactivated() && ImGui.IsMouseReleased(ImGuiMouseButton.Left) && !draggedThisClick && hoveredLink != 0)
            Navigate(hoveredLink);

        // Mittlere Maustaste: auf einem Symbol markieren/Markierung aufheben, sonst Flagge setzen bzw. auf der Flagge entfernen
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Middle))
        {
            if (MapRenderer.HoverPickFrame >= ImGui.GetFrameCount() - 1 && MapRenderer.HoverPick is { } pk)
                MapPin.Toggle(pk.MapId, pk.World, pk.IconId, pk.Label);
            else
                HandleFlagClick(map, view, io.MousePos);
        }

        // Rechtsklick: zur übergeordneten Karte (Gebiet → Region → Welt)
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            Navigate(plugin.Maps.GetParent(map.MapId));

        var dl = ImGui.GetWindowDrawList();
        var clip = new ViewClip(min, max, false, rounding);
        var theme = MapStyle.ActiveTheme(cfg, false);
        dl.PushClipRect(min, max, true);
        dl.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(MapStyle.OutsideColor(theme)), rounding);
        MapRenderer.DrawMapTexture(dl, map, view, clip);
        MapFrames.DrawVignette(dl, clip, cfg.MapVignette);
        var tooltip = MapRenderer.DrawLayers(dl, map, view, clip, cfg, false, hovered ? io.MousePos : null, plugin.Maps);
        var tooltipQuest = MapRenderer.TooltipQuest;

        if (cfg.MapShowCoordinates && hovered)
        {
            var c = map.TextureToMapCoords(view.ToTexture(io.MousePos));
            var text = $"X: {c.X:0.0}  Y: {c.Y:0.0}";
            var size = ImGui.CalcTextSize(text) + new Vector2(20, 8) * s;
            SharedUi.Widgets.Plate(dl, new Vector2(max.X - size.X / 2f - 12 * s, max.Y - size.Y / 2f - 12 * s), text);
        }

        dl.PopClipRect();
        MapFrames.DrawFrame(dl, clip.Shrink(fullscreen ? 2f * s : 0f), cfg.MapFrame, cfg.FrameColorResolved(), cfg.FrameThickness);

        DrawToolbar(map, winMin, winMax.X, toolbarH, transparentBar);
        if (sidebar is { } side) DrawQuestSidebar(side.Min, side.Max);
        Quests.QuestMenu.Draw();

        if (tooltipQuest is { } tq)
            Simplify.Hud.Cards.QuestCard.Tooltip(tq, null, tq.ObjectiveId != 0 ? SharedUi.Loc.T("Klicken: Optionen zum Auftrag") : null,
                                                 others: MapRenderer.TooltipQuestOthers);
        else if (tooltip != null)
            SharedUi.Widgets.Tooltip(tooltip);
    }

    private readonly Quests.QuestListView questView = new("m");

    /// <summary>Fläche der Auftragslisten-Leiste (unter der Kartenleiste), oder null, wenn keine gezeigt wird.</summary>
    private static (Vector2 Min, Vector2 Max)? SidebarRect(Vector2 winMin, Vector2 winMax, float toolbarH, float inset)
    {
        if (!Quests.QuestListSettings.SidebarShown) return null;
        var s = ImGuiHelpers.GlobalScale;
        var q = MapModule.Configuration.Quests;
        var width = Math.Clamp(q.SidebarWidth, 180f, 600f) * s;
        var total = winMax.X - winMin.X;
        // Mindestens 200 px Karte übrig lassen
        width = MathF.Min(width, total - 200f * s - inset * 2f);
        if (width < 120f * s) return null;
        var top = winMin.Y + toolbarH + MathF.Max(inset, 6f * s);
        var bottom = winMax.Y - MathF.Max(inset, 6f * s);
        if (bottom - top < 60f * s) return null;
        var edge = MathF.Max(inset, 6f * s);
        return q.MapMode == Quests.QuestMapMode.Links
            ? (new Vector2(winMin.X + edge, top), new Vector2(winMin.X + edge + width, bottom))
            : (new Vector2(winMax.X - edge - width, top), new Vector2(winMax.X - edge, bottom));
    }

    /// <summary>Auftragsliste in der Leiste neben der Karte (eigener scrollbarer Bereich).</summary>
    private void DrawQuestSidebar(Vector2 min, Vector2 max)
    {
        var s = ImGuiHelpers.GlobalScale;
        var pal = SharedUi.Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var r = 8f * s;
        SharedUi.Gradient.Rect(dl, min, max, SharedUi.ColorScopes.Gradient, pal.WindowBg with { W = 0.94f }, r);
        dl.AddRect(min, max, SharedUi.Theme.U32(SharedUi.Theme.Alpha(pal.Border, 0.9f)), r);

        var pad = 10f * s;
        ImGui.SetCursorScreenPos(min + new Vector2(pad));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if (ImGui.BeginChild("##mapifyQuestSidebar", max - min - new Vector2(pad * 2f), false, ImGuiWindowFlags.NoBackground))
        {
            var origin = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            if (ImGui.GetScrollMaxY() > 0) width -= ImGui.GetStyle().ScrollbarSize * 0.5f;
            var size = questView.Draw(ImGui.GetWindowDrawList(), origin, width, 1f, false, SharedUi.Layout.LayoutHub.Active);
            ImGui.SetCursorScreenPos(origin);
            ImGui.Dummy(size);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
    }

    /// <summary>
    /// Leiste oben: eigener Titel und flache Symbol-Buttons. Fensterfarbe des Designs oder (optional) transparent,
    /// dann mit leichtem Verlauf, damit die Symbole lesbar bleiben. Leere Stellen der Leiste verschieben das Fenster.
    /// </summary>
    private void DrawToolbar(MapContext? map, Vector2 origin, float right, float height, bool transparent)
    {
        var s = ImGuiHelpers.GlobalScale;
        var dl = ImGui.GetWindowDrawList();
        var pal = SharedUi.Theme.P;
        var barMax = new Vector2(right, origin.Y + height);
        var rounding = MapModule.Configuration.MapFullscreen ? 0f : ImGui.GetStyle().WindowRounding;
        if (transparent)
        {
            var top = ImGui.ColorConvertFloat4ToU32(pal.WindowBg with { W = 0.75f });
            var bottom = ImGui.ColorConvertFloat4ToU32(pal.WindowBg with { W = 0f });
            dl.AddRectFilledMultiColor(origin, barMax + new Vector2(0, 14 * s), top, top, bottom, bottom);
        }
        else
        {
            dl.AddRectFilled(origin, barMax, ImGui.ColorConvertFloat4ToU32(pal.WindowBg), rounding, ImDrawFlags.RoundCornersTop);
            dl.AddLine(new Vector2(origin.X, barMax.Y - 1), new Vector2(right, barMax.Y - 1), ImGui.ColorConvertFloat4ToU32(pal.Border), 1f);
        }

        var btn = 30f * s;
        var y = origin.Y + (height - btn) / 2f;
        var x = origin.X + 8f * s;

        // Übergeordnete Karte (Gebiet → Region → Welt)
        var parent = map != null ? plugin.Maps.GetParent(map.MapId) : 0u;
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        if (SharedUi.Widgets.IconButton("##up", FontAwesomeIcon.LevelUpAlt,
                parent != 0 ? $"{SharedUi.Loc.T("Übergeordnete Karte:")} {plugin.Maps.Get(parent)?.Name}" : "Keine übergeordnete Karte", parent != 0, size: btn))
            Navigate(parent);

        // Titel
        var title = map?.Name ?? "–";
        var tPos = new Vector2(x + btn + 10f * s, origin.Y + (height - ImGui.GetTextLineHeight()) / 2f);
        var acc = SharedUi.Theme.Accent;
        dl.AddCircleFilled(tPos + new Vector2(3f * s, ImGui.GetTextLineHeight() / 2f), 3f * s, ImGui.ColorConvertFloat4ToU32(acc), 12);
        var titleCol = ImGui.ColorConvertFloat4ToU32(pal.Text);
        if (transparent) MapRenderer.DrawOutlinedText(dl, tPos + new Vector2(12f * s, 0), title, titleCol);
        else dl.AddText(tPos + new Vector2(12f * s, 0), titleCol, title);

        // Rechts: Zentrieren, Einstellungen, Vollbild, Schließen
        var fullscreen = MapModule.Configuration.MapFullscreen;
        var q = MapModule.Configuration.Quests;
        var questButton = q.Enabled && q.MapMode != Quests.QuestMapMode.Aus;
        var buttons = questButton ? 5 : 4;
        var bx = right - 8f * s - buttons * btn - (buttons - 1) * 4f * s;
        // Wegweisung (vnavmesh): Restweg bzw. Hinweis, wenn vnavmesh fehlt – zwischen Titel und Knöpfen
        NavRoute.DrawToolbarChip(tPos.X + 24f * s + ImGui.CalcTextSize(title).X, bx - 10f * s, origin.Y + height / 2f);

        ImGui.SetCursorScreenPos(new Vector2(bx, y));
        if (questButton)
        {
            if (SharedUi.Widgets.IconButton("##quests", FontAwesomeIcon.ListUl,
                    q.SidebarOpen ? "Auftragsliste einklappen" : "Auftragsliste zeigen", active: q.SidebarOpen, size: btn))
            {
                q.SidebarOpen = !q.SidebarOpen;
                MapModule.Configuration.Save();
            }

            ImGui.SameLine(0, 4f * s);
        }

        if (SharedUi.Widgets.IconButton("##center", FontAwesomeIcon.Crosshairs, "Auf Spieler zentrieren", active: followPlayer, size: btn))
        {
            shownMapId = MapModule.ClientState.MapId;
            followPlayer = true;
        }

        ImGui.SameLine(0, 4f * s);
        if (SharedUi.Widgets.IconButton("##cfg", FontAwesomeIcon.Cog, "Einstellungen", size: btn))
            plugin.ToggleConfigUi();

        ImGui.SameLine(0, 4f * s);
        if (SharedUi.Widgets.IconButton("##fs", fullscreen ? FontAwesomeIcon.Compress : FontAwesomeIcon.Expand,
                fullscreen ? "Vollbild verlassen" : "Vollbild", size: btn))
            ToggleFullscreen();

        ImGui.SameLine(0, 4f * s);
        if (SharedUi.Widgets.IconButton("##close", FontAwesomeIcon.Times, "Karte schließen (auch mit M oder Esc)", size: btn))
            IsOpen = false;
    }

    /// <summary>Wechselt zu einer anderen Karte (übergeordnet oder untergeordnet).</summary>
    private void Navigate(uint mapId)
    {
        if (mapId == 0 || plugin.Maps.Get(mapId) == null) return;
        var current = MapModule.ClientState.MapId;
        shownMapId = mapId;
        followPlayer = mapId == current && MapModule.Configuration.MapFollowPlayer;
        var player = MapModule.ObjectTable.LocalPlayer;
        texCenter = mapId == current && player != null
            ? plugin.Maps.Get(mapId)!.WorldToTexture(player.Position)
            : new Vector2(MapContext.TextureSize / 2f);
    }

    /// <summary>Mittlere Maustaste: auf die vorhandene Flagge → entfernen, sonst Flagge an dieser Stelle setzen.</summary>
    internal static unsafe void HandleFlagClick(MapContext map, in MapView view, Vector2 mouse)
    {
        var agent = AgentMap.Instance();
        if (agent == null) return;

        if (agent->FlagMarkerCount > 0)
        {
            var flag = agent->FlagMapMarkers[0];
            if (flag.MapId == map.MapId)
            {
                var flagScreen = view.ToScreen(map.WorldToTexture(new Vector3(flag.XFloat, 0, flag.YFloat)));
                var hitRadius = 16f * MapModule.Configuration.IconScale * ImGuiHelpers.GlobalScale;
                if (Vector2.Distance(flagScreen, mouse) <= hitRadius)
                {
                    ClearFlag();
                    return;
                }
            }
        }

        SetFlag(map, view.ToTexture(mouse));
    }

    private static unsafe void SetFlag(MapContext map, Vector2 tex)
    {
        var agent = AgentMap.Instance();
        if (agent == null) return;
        var world = map.TextureToWorld(tex);
        agent->SetFlagMapMarker(map.TerritoryId, map.MapId, world, MapRenderer.FlagIconId);
    }

    internal static unsafe void ClearFlag()
    {
        var agent = AgentMap.Instance();
        if (agent == null) return;
        agent->FlagMarkerCount = 0;
    }
}
