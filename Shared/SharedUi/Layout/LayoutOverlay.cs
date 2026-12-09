using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SharedUi.Layout;

/// <summary>
/// Layout-Modus: bildschirmfüllendes Overlay mit Raster, Rahmen aller Elemente (aller Plugins), Ziehen mit
/// Einrasten und Sperren. Wird nur vom Leiter (<see cref="LayoutHub.IsLeader"/>) gezeichnet.
/// </summary>
internal static class LayoutOverlay
{
    private const float SnapThreshold = 10f;

    private static string Key(LayoutElementInfo e) => e.Plugin + "|" + e.Id;

    /// <summary>Zeitpunkt des letzten verarbeiteten Esc (ImGui und Spieltastatur können denselben Druck melden).</summary>
    private static long lastEsc;

    // Auswahl (Strg+Klick, Auswahlrahmen) und Ziehen (einzeln oder als Gruppe)
    private static readonly HashSet<string> Selected = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Vector2> DragStart = new(StringComparer.Ordinal);
    private static bool dragging;
    private static Vector2 dragMouseStart;
    private static Vector2 dragDelta;

    // Pfeiltasten: Startpositionen der verschobenen Elemente, Versatz, letzter Schritt (danach wird gespeichert)
    private static readonly Dictionary<string, Vector2> ArrowStart = new(StringComparer.Ordinal);
    private static Vector2 arrowDelta;
    private static long arrowLast;
    private static bool movableSelection;

    /// <summary>Etwas Verschiebbares (nicht gesperrt) ausgewählt? Dann gehören die Pfeiltasten dem Editor.</summary>
    internal static bool HasMovableSelection => movableSelection;
    private static Vector2? marqueeStart;
    private static bool marqueeAdd;
    private static float? guideX;
    private static float? guideY;
    private static (Vector2 Min, Vector2 Max) lastToolbar;
    private static readonly List<(Vector2 Min, Vector2 Max)> panelRects = new();
    private static string? pendingPanelKey;
    private static int toolbarSlot = -1;

    // Werkzeugleiste verschieben (Griff oder Umschalt+Ziehen)
    private static bool toolbarDragging;
    private static Vector2 toolbarGrab;

    // Skalieren über Griffe an Ecken und Kanten
    private static string? resizeKey;
    private static int resizeHx, resizeHy;
    private static Vector2 resizeMouseStart, resizeStartPos, resizeStartSize;
    private static float resizeStartScale;
    private static bool resizeGuides;

    private static float S => ImGuiHelpers.GlobalScale;

    public static void Reset()
    {
        dragging = false;
        DragStart.Clear();
        marqueeStart = null;
        guideX = guideY = null;
        resizeKey = null;
        resizeGuides = false;
        toolbarDragging = false;
        menuPlaced = false;
    }

    /// <summary>Panel wurde geöffnet (auch von einem anderen Plugin): das Element auswählen.</summary>
    public static void OnPanel(string plugin, string id)
    {
        if (string.IsNullOrEmpty(plugin)) return;
        pendingPanelKey = plugin + "|" + id;
    }

    public static void ClearSelection() => Selected.Clear();

    private static bool hasWindows;
    private static List<LayoutElementInfo> windowList = new();

    /// <summary>„Fenster“ gewählt: das zuletzt gewählte Fenster wieder zeigen, sonst nur die Liste (Fläche leer).</summary>
    private static void FocusLastWindow()
    {
        var w = windowList.Find(x => Key(x) == lastWindowFocus);
        if (w != null) LayoutHub.FocusWindow(w.Plugin, w.Id, w.Area);
        else LayoutHub.SetArea(LayoutHub.WindowsArea);
    }

    /// <summary>Zuletzt unter „Fenster“ gewähltes Fenster („Plugin|Id“), wird beim Zurückwechseln wieder gewählt.</summary>
    private static string lastWindowFocus = "";

    /// <summary>Anzeigename eines Bereichs in der Werkzeugleiste (der interne Name bleibt für IPC und Konfiguration gleich).</summary>
    public static string AreaLabel(string area) => area == LayoutHub.DefaultArea ? LayoutHub.DefaultAreaLabel : area;


    public static void Draw()
    {
        LayoutDiag.Tick();
        if (!LayoutHub.Active || !LayoutHub.IsLeader) return;

        // Auswahl „HUD“ / „Fenster“: unter „HUD“ alle HUD-Elemente, unter „Fenster“ listet das Menü
        // alle Fenster (Elemente mit eigenem Bereich wie Karte, Journal, Inventar), auf der Fläche steht nur das gewählte.
        var all = LayoutHub.AllElements();
        static bool IsWindow(LayoutElementInfo x) => !string.IsNullOrEmpty(x.Area) && x.Area != LayoutHub.DefaultArea;
        windowList = all.FindAll(IsWindow);
        hasWindows = windowList.Count > 0;
        if (LayoutHub.WindowMode && LayoutHub.FocusKey.Length > 0) lastWindowFocus = LayoutHub.FocusKey;
        var listedAll = LayoutHub.WindowMode ? all.FindAll(IsWindow) : all.FindAll(x => !IsWindow(x));
        var elements = listedAll.FindAll(x => LayoutHub.InView(x.Plugin, x.Id, x.Area));
        var vp = ImGui.GetMainViewport();
        var settings = LayoutHub.Settings;

        // Per Auge ausgeblendete Elemente: nicht zeichnen, nicht anklickbar, kein Einrasten daran (bleiben im Menü)
        var listed = listedAll;
        elements = elements.FindAll(e => !LayoutHub.IsHiddenKey(Key(e)));

        // Zusammengeführte Einträge (Original + Plugin-Variante): nur die aktive Variante steht auf der Fläche
        var inactive = InactiveVariants(BuildRows(listed));
        if (inactive.Count > 0)
        {
            elements = elements.FindAll(e => !inactive.Contains(Key(e)));
            Selected.RemoveWhere(inactive.Contains);
        }
        Selected.RemoveWhere(LayoutHub.IsHiddenKey);

        if (settings.Blackout) DrawBlackoutLayer(elements, vp.Pos, vp.Size, settings);

        // Offene Einstellungspanels (von den besitzenden Plugins gezeichnet)
        panelRects.Clear();
        var panelWindows = new List<ImGuiWindowPtr>();
        var names = new List<string>(LayoutHub.Connected.Keys) { LayoutHub.PluginName };
        foreach (var n in names)
        {
            try
            {
                var w = ImGuiP.FindWindowByName(LayoutPanel.WindowPrefix + n);
                if (w.IsNull || !(w.Active || w.WasActive)) continue;
                panelWindows.Add(w);
                panelRects.Add((w.Pos, w.Pos + w.Size));
            }
            catch (Exception)
            {
                // ignorieren
            }
        }

        ImGui.SetNextWindowPos(vp.Pos);
        ImGui.SetNextWindowSize(vp.Size);
        // Obenauf halten; solange ein Panel offen ist, nicht den Fokus stehlen (sonst schließen dessen Auswahllisten)
        var pushed = Theme.Push(Vector2.Zero, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        var open = ImGui.Begin("###SharedLayoutOverlay",
                               ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
                               ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar(2);
        ImGuiWindowPtr overlayWin = default;
        var overlayFont = TextRenderer.PushUi();
        try
        {
            if (open) DrawContent(elements, vp.Pos, vp.Size, settings);
            overlayWin = ImGuiP.GetCurrentWindow();
        }
        finally
        {
            overlayFont?.Dispose();
            ImGui.End();
            Theme.Pop(pushed);
        }

        // Menü des Editors (eigenes Fenster) über dem Overlay; seine Fläche sperrt im nächsten Frame die Klicks des Overlays
        var menuWin = DrawMenu(listed, vp.Pos, vp.Size, settings);
        try
        {
            lastToolbar = menuWin.IsNull ? default : (menuWin.Pos, menuWin.Pos + menuWin.Size);
        }
        catch (Exception)
        {
            lastToolbar = default;
        }

        try
        {
            if (!overlayWin.IsNull) ImGuiP.BringWindowToDisplayFront(overlayWin);
            if (!menuWin.IsNull) ImGuiP.BringWindowToDisplayFront(menuWin);
            foreach (var w in panelWindows) ImGuiP.BringWindowToDisplayFront(w);
            BringPopupsToFront();
        }
        catch (Exception)
        {
            // ignorieren
        }
    }

    /// <summary>
    /// Offene Popups (Farbwähler, Auswahllisten, Bestätigungen … aller Plugins) und Tooltips wieder ganz nach oben legen,
    /// nachdem Blackout, Overlay und Panels nach vorn geholt wurden. Sonst liegen sie darunter und lassen sich nicht anklicken.
    /// </summary>
    private static unsafe void BringPopupsToFront()
    {
        try
        {
            var stack = ImGui.GetCurrentContext().OpenPopupStack;
            for (var i = 0; i < stack.Size; i++)
            {
                var win = new ImGuiWindowPtr(stack[i].Window);
                if (!win.IsNull) ImGuiP.BringWindowToDisplayFront(win);
            }
        }
        catch (Exception)
        {
            // ignorieren
        }

        for (var i = 0; i < 3; i++)
        {
            try
            {
                var tip = ImGuiP.FindWindowByName($"##Tooltip_{i:00}");
                if (!tip.IsNull && tip.Active) ImGuiP.BringWindowToDisplayFront(tip);
            }
            catch (Exception)
            {
                // ignorieren
            }
        }
    }

    /// <summary>Irgendein ImGui-Popup offen (in irgendeinem Plugin, alle teilen sich einen ImGui-Kontext)?</summary>
    internal static bool AnyPopupOpen()
    {
        try { return ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel); }
        catch (Exception) { return false; }
    }

    private static void DrawContent(List<LayoutElementInfo> elements, Vector2 vpPos, Vector2 vpSize, LayoutSettings settings)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = Theme.P;
        var accent = Theme.Accent;
        var io = ImGui.GetIO();
        var mouse = io.MousePos;

        if (pendingPanelKey != null && elements.Exists(e => Key(e) == pendingPanelKey))
        {
            Selected.Clear();
            Selected.Add(pendingPanelKey);
            pendingPanelKey = null;
        }

        // Nicht mehr vorhandene Elemente aus der Auswahl nehmen
        Selected.RemoveWhere(k => !elements.Exists(e => Key(e) == k));

        // Abdunkeln bzw. Blackout: im Hintergrund-Zeichenbereich, also über dem Spielbild, aber unter allen Fenstern.
        // So bleiben die Elemente selbst (Minimap, Leisten …) voll sichtbar.
        // Gezogene Elemente an ihrer aktuellen Position zeigen
        if (dragging)
            foreach (var e in elements)
                if (DragStart.TryGetValue(Key(e), out var start)) { e.X = start.X + dragDelta.X; e.Y = start.Y + dragDelta.Y; }
        if (!dragging && ArrowStart.Count > 0)
            foreach (var e in elements)
                if (ArrowStart.TryGetValue(Key(e), out var ast)) { e.X = ast.X + arrowDelta.X; e.Y = ast.Y + arrowDelta.Y; }

        // Skalieren: neue Größe/Position berechnen und anwenden, Anzeige gleich anpassen
        var free = io.KeyAlt || !settings.Snap;
        if (resizeKey != null)
        {
            var re = elements.Find(x => Key(x) == resizeKey);
            if (re == null || re.Locked) resizeKey = null;
            if (re != null && resizeKey != null)
            {
                var final = !ImGui.IsMouseDown(ImGuiMouseButton.Left);
                ResizeStep(re, mouse, null, final, free, elements, vpPos, vpSize, settings);
                if (final) resizeKey = null;
            }
        }

        // Abdunkeln im Hintergrund-Zeichenbereich (über dem Spielbild, unter allen Fenstern). Der Blackout selbst liegt als
        // eigene Ebene über fremden Fenstern, aber unter den Elementen (siehe DrawBlackoutLayer).
        var bgAlpha = settings.Blackout ? Math.Clamp(settings.BlackoutAlpha, 0.1f, 1f) : 0.22f;
        ImGui.GetBackgroundDrawList().AddRectFilled(vpPos, vpPos + vpSize, Theme.U32(new Vector4(0, 0, 0, bgAlpha)));
        if (settings.ShowGrid && settings.GridSize >= 4)
        {
            var g = settings.GridSize * S;
            var i = 0;
            for (var x = vpPos.X; x <= vpPos.X + vpSize.X; x += g, i++)
                dl.AddLine(new Vector2(x, vpPos.Y), new Vector2(x, vpPos.Y + vpSize.Y),
                           Theme.U32(new Vector4(1, 1, 1, i % 4 == 0 ? 0.13f : 0.06f)));
            i = 0;
            for (var y = vpPos.Y; y <= vpPos.Y + vpSize.Y; y += g, i++)
                dl.AddLine(new Vector2(vpPos.X, y), new Vector2(vpPos.X + vpSize.X, y),
                           Theme.U32(new Vector4(1, 1, 1, i % 4 == 0 ? 0.13f : 0.06f)));
        }

        // Bildschirmmitte
        var mid = vpPos + vpSize / 2f;
        dl.AddLine(new Vector2(mid.X, vpPos.Y), new Vector2(mid.X, vpPos.Y + vpSize.Y), Theme.U32(Theme.Alpha(accent, 0.18f)), 1f);
        dl.AddLine(new Vector2(vpPos.X, mid.Y), new Vector2(vpPos.X + vpSize.X, mid.Y), Theme.U32(Theme.Alpha(accent, 0.18f)), 1f);

        // Werkzeugleiste: Fläche aus dem letzten Frame sperrt Klicks; gezeichnet wird sie zuletzt (obenauf)
        var toolbar = lastToolbar;
        var overToolbar = mouse.X >= toolbar.Min.X && mouse.X <= toolbar.Max.X && mouse.Y >= toolbar.Min.Y && mouse.Y <= toolbar.Max.Y;
        // Über einem Einstellungspanel nimmt das Overlay keine Klicks an
        foreach (var (pmin, pmax) in panelRects)
            if (mouse.X >= pmin.X && mouse.X <= pmax.X && mouse.Y >= pmin.Y && mouse.Y <= pmax.Y) overToolbar = true;
        // Offenes Popup (z. B. Farbwähler eines Panels): Overlay nimmt keine Klicks an
        if (AnyPopupOpen()) overToolbar = true;


        // Element unter der Maus (kleinstes zuerst, damit überlappende erreichbar bleiben)
        LayoutElementInfo? hovered = null;
        var busy = dragging || marqueeStart != null || resizeKey != null || toolbarDragging;
        if (!overToolbar && !busy)
        {
            foreach (var e in elements)
            {
                if (!Contains(e, mouse)) continue;
                if (hovered == null || e.W * e.H < hovered.W * hovered.H) hovered = e;
            }
        }

        // Griff zum Skalieren unter der Maus (Ecken und Kanten skalierbarer, nicht gesperrter Elemente)
        var (handleE, handleX, handleY) = !overToolbar && !busy ? HandleAt(elements, mouse) : (null, 0, 0);
        if (resizeKey != null)
        {
            handleE = elements.Find(x => Key(x) == resizeKey);
            handleX = resizeHx;
            handleY = resizeHy;
        }

        // Elemente zeichnen
        var lockSize = 22f * S;
        var lockClicked = false;
        foreach (var e in elements)
        {
            var min = e.Pos;
            var max = e.Pos + e.Size;
            var key = Key(e);
            var isDrag = dragging && DragStart.ContainsKey(key);
            var isSel = Selected.Contains(key);
            var isHover = e == hovered || e == handleE || key == menuHoverKey;
            var isResize = resizeKey != null && resizeKey == key;
            var a = e.Visible ? 1f : 0.4f;
            var fill = e.Locked ? Theme.Alpha(p.TextDim, 0.10f * a) : Theme.Alpha(accent, (isDrag ? 0.26f : isSel ? 0.24f : isHover ? 0.20f : 0.12f) * a);
            var border = e.Locked ? Theme.Alpha(p.TextDim, 0.8f * a) : Theme.Alpha(accent, (isDrag || isHover || isSel ? 1f : 0.75f) * a);
            dl.AddRectFilled(min, max, Theme.U32(fill), 6f * S);
            dl.AddRect(min, max, Theme.U32(border), 6f * S, ImDrawFlags.None, (isSel ? 2.5f : isDrag || isHover || isResize ? 2f : 1.2f) * S);
            if (e.Scalable && !e.Locked && (isSel || isHover || isResize))
            {
                // Griffe zum Skalieren: Ecken und Kantenmitten
                var hs = 4f * S;
                for (var hy = -1; hy <= 1; hy++)
                for (var hx = -1; hx <= 1; hx++)
                {
                    if (hx == 0 && hy == 0) continue;
                    var c = new Vector2(hx < 0 ? min.X : hx > 0 ? max.X : (min.X + max.X) / 2f,
                                        hy < 0 ? min.Y : hy > 0 ? max.Y : (min.Y + max.Y) / 2f);
                    var active = e == handleE && hx == handleX && hy == handleY;
                    var sz = active ? hs * 1.4f : hs;
                    dl.AddRectFilled(c - new Vector2(sz + 1f * S), c + new Vector2(sz + 1f * S), Theme.U32(new Vector4(0, 0, 0, 0.75f * a)), 2f * S);
                    dl.AddRectFilled(c - new Vector2(sz), c + new Vector2(sz), Theme.U32(active ? accent : Theme.Alpha(p.Text, 0.95f * a)), 1.5f * S);
                }
            }
            else if (isSel)
            {
                // Eckpunkte als Auswahlmarkierung
                var r = 3.5f * S;
                foreach (var c in new[] { min, new Vector2(max.X, min.Y), max, new Vector2(min.X, max.Y) })
                {
                    dl.AddCircleFilled(c, r + 1f * S, Theme.U32(new Vector4(0, 0, 0, 0.7f)), 12);
                    dl.AddCircleFilled(c, r, Theme.U32(e.Locked ? p.TextDim : accent), 12);
                }
            }

            var label = e.Plugin + " · " + e.Label + (e.Visible ? "" : " " + Loc.T("(ausgeblendet)"))
                        + (e.Scalable && (SizeUnits.Pixel || MathF.Abs(e.Scale - 1f) > 0.005f) ? "  ·  " + SizeUnits.Format(e.Scale, e.W, e.H) : "");
            // Kleine Elemente (z. B. Fadenkreuz): Beschriftung über dem Element, Schloss/Zahnrad rechts daneben und nur bei Hover
            // oder Auswahl, damit nichts das Element verdeckt
            var compact = e.W < lockSize * 2f + 70f * S || e.H < lockSize + Widgets.PlateHeight + 12f * S;
            var plateCenter = new Vector2((min.X + max.X) / 2f, min.Y + Widgets.PlateHeight / 2f + 4f * S);
            if (compact) plateCenter.Y = min.Y - Widgets.PlateHeight / 2f - 3f * S;
            if (!compact || isHover || isSel || isDrag)
                Widgets.Plate(dl, plateCenter, label, e.Visible || isHover ? 1f : 0.7f, isHover || isDrag || isSel,
                              maxWidth: compact ? 260f * S : MathF.Max(60f * S, e.W - lockSize * 2f - 16f * S), dim: !e.Visible);

            // Schloss oben rechts (klein: rechts neben dem Element)
            var lockMin = compact
                ? new Vector2(max.X + 4f * S, min.Y + (e.H - lockSize) / 2f)
                : new Vector2(max.X - lockSize - 3f * S, min.Y + 3f * S);
            var lockMax = lockMin + new Vector2(lockSize);
            var overLock = !overToolbar && !busy &&
                           mouse.X >= lockMin.X && mouse.X <= lockMax.X && mouse.Y >= lockMin.Y && mouse.Y <= lockMax.Y;
            var gearMinC = compact ? lockMax with { Y = lockMin.Y } + new Vector2(4f * S, 0) : lockMin - new Vector2(lockSize + 4f * S, 0);
            var overGearC = e.HasSettings && !overToolbar && !busy && mouse.X >= gearMinC.X && mouse.X <= gearMinC.X + lockSize
                            && mouse.Y >= gearMinC.Y && mouse.Y <= gearMinC.Y + lockSize;
            var showButtons = !compact || isHover || isSel || isDrag || overLock || overGearC
                              || (LayoutHub.PanelTarget == (e.Plugin, e.Id));
            if (!showButtons)
            {
                // nur ein kleines Schloss-Symbol, wenn gesperrt
                if (e.Locked)
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        var ic = FontAwesomeIcon.Lock.ToIconString();
                        dl.AddText(new Vector2(max.X + 3f * S, min.Y - 2f * S), Theme.U32(Theme.Alpha(p.TextDim, 0.8f)), ic);
                    }

                continue;
            }
            dl.AddRectFilled(lockMin, lockMax, Theme.U32(overLock ? p.SurfaceActive : Theme.Alpha(p.WindowBg, 0.85f)), 5f * S);
            Spacing.IconIn(dl, lockMin, lockMax, e.Locked ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen, Theme.U32(e.Locked ? accent : p.TextDim), 0.85f);

            // Zahnrad links neben dem Schloss: Einstellungspanel
            if (e.HasSettings)
            {
                var gMin = gearMinC;
                var gMax = gMin + new Vector2(lockSize);
                var overGear = !overToolbar && !busy && mouse.X >= gMin.X && mouse.X <= gMax.X && mouse.Y >= gMin.Y && mouse.Y <= gMax.Y;
                var isOpen = LayoutHub.PanelTarget == (e.Plugin, e.Id);
                dl.AddRectFilled(gMin, gMax, Theme.U32(overGear || isOpen ? p.SurfaceActive : Theme.Alpha(p.WindowBg, 0.85f)), 5f * S);
                Spacing.IconIn(dl, gMin, gMax, FontAwesomeIcon.Cog, Theme.U32(isOpen || overGear ? accent : p.TextDim), 0.85f);

                if (overGear)
                {
                    Widgets.Tooltip(isOpen ? "Einstellungen schließen" : "Einstellungen");
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    {
                        LayoutHub.OpenPanel(isOpen ? "" : e.Plugin, isOpen ? "" : e.Id);
                        lockClicked = true;
                    }

                    hovered = null;
                    if (handleE == e) handleE = null;
                }
            }

            if (overLock)
            {
                Widgets.Tooltip(e.Locked ? "Entsperren" : "Sperren");
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    LayoutHub.Lock(e, !e.Locked);
                    lockClicked = true;
                }

                hovered = null;
                if (handleE == e) handleE = null;
            }
        }

        // Größenanzeige beim Skalieren (Prozent oder Pixel, SizeUnits)
        if (resizeKey != null && handleE != null)
        {
            var txt = SizeUnits.Format(handleE.Scale, handleE.W, handleE.H);
            var ts = ImGui.CalcTextSize(txt);
            Widgets.Plate(dl, mouse + new Vector2(ts.X / 2f + 22f * S, ts.Y / 2f + 22f * S), txt, 1f, true);
        }


        // ---- Eingaben ----
        var clicked = ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !overToolbar && !lockClicked && !toolbarDragging;
        if (resizeKey != null)
        {
            ImGui.SetMouseCursor(CursorFor(resizeHx, resizeHy));
            if (resizeGuides) DrawGuides(dl, vpPos, vpSize, accent);
        }
        else if (handleE != null && !busy && !lockClicked && !overToolbar && !io.KeyCtrl)
        {
            ImGui.SetMouseCursor(CursorFor(handleX, handleY));
            Widgets.Tooltip(Loc.T("Ziehen = skalieren (rastet an anderen Elementen ein), Doppelklick = 100 %, Alt = ohne Einrasten"));
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                BeginResize(handleE, handleX, handleY, mouse);
                ResizeStep(handleE, mouse, 1f, true, true, elements, vpPos, vpSize, settings);
                resizeKey = null;
            }
            else if (clicked)
            {
                BeginResize(handleE, handleX, handleY, mouse);
            }

            clicked = false;
            hovered = null;
        }

        canvasHoverKey = hovered != null ? Key(hovered) : null;
        if (hovered != null)
        {
            var key = Key(hovered);
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && (io.KeyShift || !hovered.HasSettings))
            {
                // Umschalt+Rechtsklick (bzw. Rechtsklick bei Elementen ohne Einstellungen): Element bzw. ganze Auswahl sperren/entsperren
                var targets = Selected.Contains(key) ? elements.FindAll(x => Selected.Contains(Key(x))) : new List<LayoutElementInfo> { hovered };
                var lockIt = !hovered.Locked;
                foreach (var t in targets) LayoutHub.Lock(t, lockIt);
            }
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                // Rechtsklick: Einstellungen des Elements öffnen wie ein Kontextmenü; nochmal = schließen
                var isOpen = LayoutHub.PanelTarget == (hovered.Plugin, hovered.Id);
                if (!Selected.Contains(key))
                {
                    Selected.Clear();
                    Selected.Add(key);
                }

                listScrollKey = key;
                LayoutHub.OpenPanel(isOpen ? "" : hovered.Plugin, isOpen ? "" : hovered.Id);
                Reset();
            }
            else if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && hovered.HasSettings && !io.KeyCtrl)
            {
                listScrollKey = key;
                LayoutHub.OpenPanel(hovered.Plugin, hovered.Id);
                Reset();
            }
            else if (clicked && io.KeyCtrl)
            {
                // Strg+Klick: zur Auswahl hinzufügen / entfernen
                if (!Selected.Remove(key))
                {
                    Selected.Add(key);
                    listScrollKey = key;
                }
            }
            else if (clicked)
            {
                // Klick auf ein nicht ausgewähltes Element: nur dieses auswählen; die Liste im Menü zeigt es
                if (!Selected.Contains(key))
                {
                    Selected.Clear();
                    Selected.Add(key);
                }

                listScrollKey = key;

                // Alle ausgewählten, nicht gesperrten Elemente ziehen
                DragStart.Clear();
                foreach (var x in elements)
                    if (Selected.Contains(Key(x)) && !x.Locked)
                        DragStart[Key(x)] = x.Pos;
                if (DragStart.Count > 0)
                {
                    dragging = true;
                    dragMouseStart = mouse;
                    dragDelta = Vector2.Zero;
                }
            }
            else if (!hovered.Locked)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                Widgets.Tooltip(Loc.T("Ziehen = verschieben, Strg+Klick = auswählen, Rechtsklick = Einstellungen, Umschalt+Rechtsklick = sperren, Alt = ohne Einrasten"));
            }
        }
        else if (clicked && !dragging)
        {
            // Klick auf freie Fläche: Auswahlrahmen (mit Strg zur Auswahl hinzufügen)
            marqueeStart = mouse;
            marqueeAdd = io.KeyCtrl;
        }

        // Auswahlrahmen
        if (marqueeStart is { } ms)
        {
            var rmin = Vector2.Min(ms, mouse);
            var rmax = Vector2.Max(ms, mouse);
            var big = (rmax - rmin).Length() > 4f * S;
            if (big)
            {
                dl.AddRectFilled(rmin, rmax, Theme.U32(Theme.Alpha(accent, 0.10f)));
                dl.AddRect(rmin, rmax, Theme.U32(Theme.Alpha(accent, 0.9f)), 0f, ImDrawFlags.None, 1f * S);
            }

            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (!marqueeAdd) Selected.Clear();
                if (big)
                    foreach (var e in elements)
                        if (e.X < rmax.X && e.X + e.W > rmin.X && e.Y < rmax.Y && e.Y + e.H > rmin.Y)
                            Selected.Add(Key(e));
                marqueeStart = null;
            }
        }

        // Ziehen (einzeln oder Gruppe; die Gruppe rastet als Ganzes ein)
        if (dragging)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            var moved = elements.FindAll(x => DragStart.ContainsKey(Key(x)));
            if (moved.Count == 0)
            {
                Reset();
            }
            else
            {
                var bmin = new Vector2(float.MaxValue);
                var bmax = new Vector2(float.MinValue);
                foreach (var x in moved)
                {
                    var st = DragStart[Key(x)];
                    bmin = Vector2.Min(bmin, st);
                    bmax = Vector2.Max(bmax, st + x.Size);
                }

                var target = bmin + (mouse - dragMouseStart);
                var others = elements.FindAll(x => !DragStart.ContainsKey(Key(x)));
                var snapped = free ? Clamp(target, bmax - bmin, vpPos, vpSize) : Snap(target, bmax - bmin, others, vpPos, vpSize, settings);
                if (!free) DrawGuides(dl, vpPos, vpSize, accent);
                dragDelta = Vector2.Round(snapped - bmin);

                var final = !ImGui.IsMouseDown(ImGuiMouseButton.Left);
                foreach (var x in moved)
                    LayoutHub.Move(x, DragStart[Key(x)] + dragDelta, final);
                if (final) Reset();
            }
        }

        // Pfeiltasten: Auswahl um 1 px, mit Umschalt um 10 px verschieben, auch mehrere zusammen.
        // Kommen über die Spieltastatur (EscClose), das Spiel bekommt sie dann nicht. Gespeichert wird 0,5 s nach dem letzten Druck.
        movableSelection = elements.Exists(x => Selected.Contains(Key(x)) && !x.Locked);
        var arrow = EscClose.TakeEditorArrows();
        // Hat ein ImGui-Fenster (Editor-Menü, Panel) die Tastatur, kommen die Tasten nicht beim Spiel an: dann über ImGui
        if (arrow == Vector2.Zero && movableSelection && io.WantCaptureKeyboard && !io.WantTextInput)
        {
            var big = io.KeyShift ? 10f : 1f;
            if (ImGui.IsKeyPressed(ImGuiKey.LeftArrow, true)) arrow.X -= big;
            if (ImGui.IsKeyPressed(ImGuiKey.RightArrow, true)) arrow.X += big;
            if (ImGui.IsKeyPressed(ImGuiKey.UpArrow, true)) arrow.Y -= big;
            if (ImGui.IsKeyPressed(ImGuiKey.DownArrow, true)) arrow.Y += big;
        }
        var arrowNow = Environment.TickCount64;
        if (dragging)
        {
            ArrowStart.Clear();
        }
        else if (arrow != Vector2.Zero && !AnyPopupOpen())
        {
            if (ArrowStart.Count == 0)
            {
                arrowDelta = Vector2.Zero;
                foreach (var x in elements)
                    if (Selected.Contains(Key(x)) && !x.Locked)
                        ArrowStart[Key(x)] = x.Pos;
            }

            var moved = elements.FindAll(x => ArrowStart.ContainsKey(Key(x)));
            if (moved.Count > 0)
            {
                var bmin = new Vector2(float.MaxValue);
                var bmax = new Vector2(float.MinValue);
                foreach (var x in moved)
                {
                    var st = ArrowStart[Key(x)];
                    bmin = Vector2.Min(bmin, st);
                    bmax = Vector2.Max(bmax, st + x.Size);
                }

                var target = Clamp(bmin + arrowDelta + arrow, bmax - bmin, vpPos, vpSize);
                arrowDelta = Vector2.Round(target - bmin);
                foreach (var x in moved)
                {
                    var np = ArrowStart[Key(x)] + arrowDelta;
                    LayoutHub.Move(x, np, false);
                    x.X = np.X;
                    x.Y = np.Y;
                }

                arrowLast = arrowNow;
            }
            else
            {
                ArrowStart.Clear();
            }
        }
        else if (ArrowStart.Count > 0 && arrowNow - arrowLast > 500)
        {
            foreach (var x in elements)
                if (ArrowStart.TryGetValue(Key(x), out var st))
                    LayoutHub.Move(x, st + arrowDelta, true);
            ArrowStart.Clear();
        }

        // Esc kommt über ImGui (Editor-Fenster hat den Fokus) oder über die Spieltastatur (EscClose); ein Druck zählt nur einmal
        var escImGui = ImGui.IsKeyPressed(ImGuiKey.Escape, false);
        var escGame = EscClose.TakeEditorEscape();
        var escNow = Environment.TickCount64;
        if ((escImGui || escGame) && escNow - lastEsc > 200 && !AnyPopupOpen())
        {
            lastEsc = escNow;
            if (!string.IsNullOrEmpty(LayoutHub.PanelTarget.Plugin)) LayoutHub.OpenPanel("", "");
            else if (Selected.Count > 0) Selected.Clear();
            else LayoutHub.SetActive(false);
        }
    }

    /// <summary>
    /// Blackout als eigenes Fenster: liegt über allen fremden Fenstern (Dalamud, andere Plugins), aber unter den Fenstern der
    /// Elemente. Diese werden dazu direkt über die Blackout-Ebene gelegt, das Overlay danach ganz nach oben. So ist die
    /// Abdunkelung auch hinter transparenten Teilen der Elemente durchgehend. Elemente ohne bekanntes Fenster (ältere Plugins)
    /// werden wie bisher ausgespart.
    /// </summary>
    private static void DrawBlackoutLayer(List<LayoutElementInfo> elements, Vector2 vpPos, Vector2 vpSize, LayoutSettings settings)
    {
        var windows = new List<ImGuiWindowPtr>();
        var holes = new List<LayoutElementInfo>();
        foreach (var e in elements)
        {
            ImGuiWindowPtr w = default;
            if (!string.IsNullOrEmpty(e.WindowName))
            {
                try { w = ImGuiP.FindWindowByName(e.WindowName); }
                catch (Exception) { w = default; }
            }

            if (!w.IsNull) windows.Add(w);
            else if (!e.OnTop) holes.Add(e); // im Vordergrund gezeichnete Elemente liegen ohnehin über dem Blackout
        }

        ImGui.SetNextWindowPos(vpPos);
        ImGui.SetNextWindowSize(vpSize);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var open = ImGui.Begin("###SharedLayoutBlackout",
                               ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
                               ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoNav |
                               ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus);
        ImGui.PopStyleVar(3);
        ImGuiWindowPtr self = default;
        try
        {
            if (open)
            {
                var col = Theme.U32(new Vector4(0, 0, 0, Math.Clamp(settings.BlackoutAlpha, 0.1f, 1f)));
                BlackoutWithHoles(ImGui.GetWindowDrawList(), holes, vpPos, vpSize, col);
            }

            self = ImGuiP.GetCurrentWindow();
        }
        finally
        {
            ImGui.End();
        }

        try
        {
            if (!self.IsNull) ImGuiP.BringWindowToDisplayFront(self);
            foreach (var w in windows) ImGuiP.BringWindowToDisplayFront(w);
            BringPopupsToFront();
            HideWindowsInHoles(holes, windows, self);
        }
        catch (Exception)
        {
            // ohne interne ImGui-Funktionen bleibt nur die Ebene selbst
        }
    }

    /// <summary>
    /// Elemente ohne eigenes Fenster (z. B. Original-Elemente des Spiels) brauchen ein Loch im Blackout, weil das Spiel sie unter
    /// allen Fenstern zeichnet. Fremde Fenster (Dalamud, andere Plugins), die in so ein Loch ragen, würden dort durchscheinen:
    /// sie werden im Blackout ausgesetzt (HiddenFramesCanSkipItems, wirkt ab dem nächsten Bild, endet mit dem Editor).
    /// </summary>
    private static unsafe void HideWindowsInHoles(List<LayoutElementInfo> holes, List<ImGuiWindowPtr> keep, ImGuiWindowPtr self)
    {
        LayoutDiag.LastHoles.Clear();
        LayoutDiag.LastHoles.AddRange(holes);
        LayoutDiag.HiddenByBlackout.Clear();
        if (holes.Count == 0) return;
        var ctx = ImGui.GetCurrentContext();
        if (ctx.IsNull) return;
        ref var list = ref ctx.Windows;
        for (var i = 0; i < list.Size; i++)
        {
            var w = list[i];
            if (w.IsNull || w.IsFallbackWindow) continue;
            if (!w.Active && !w.WasActive) continue;
            if (w.RootWindow.Handle != w.Handle) continue; // Kindfenster folgen ihrem Hauptfenster
            if ((w.Flags & (ImGuiWindowFlags.Tooltip | ImGuiWindowFlags.Popup)) != 0) continue;
            if (w.Handle == self.Handle) continue;
            var mine = false;
            foreach (var k in keep)
                if (k.Handle == w.Handle) { mine = true; break; }
            if (mine) continue;
            var name = w.Name != null ? System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)w.Name) ?? "" : "";
            if (name.Contains("Shared", StringComparison.Ordinal)) continue; // Overlay, Menü, Panels, Blackout
            var p = w.Pos;
            var sz = w.Size;
            foreach (var h in holes)
            {
                if (p.X < h.X + h.W && p.X + sz.X > h.X && p.Y < h.Y + h.H && p.Y + sz.Y > h.Y)
                {
                    // ImGui zählt den Wert im nächsten Begin zuerst herunter und prüft erst danach: 2 = ein Bild ausgesetzt
                    w.HiddenFramesCanSkipItems = 2;
                    LayoutDiag.HiddenByBlackout.Add(name);
                    break;
                }
            }
        }
    }

    /// <summary>Füllt den Bildschirm außer den Rechtecken der übergebenen Elemente (Streifen zwischen allen X-Kanten).</summary>
    private static void BlackoutWithHoles(ImDrawListPtr dl, List<LayoutElementInfo> elements, Vector2 vpPos, Vector2 vpSize, uint col)
    {
        var x0 = vpPos.X;
        var x1 = vpPos.X + vpSize.X;
        var y0 = vpPos.Y;
        var y1 = vpPos.Y + vpSize.Y;
        var xs = new List<float> { x0, x1 };
        foreach (var e in elements)
        {
            xs.Add(Math.Clamp(e.X, x0, x1));
            xs.Add(Math.Clamp(e.X + e.W, x0, x1));
        }

        xs.Sort();
        for (var i = 0; i + 1 < xs.Count; i++)
        {
            var a = xs[i];
            var b = xs[i + 1];
            if (b - a < 0.5f) continue;
            var mid = (a + b) / 2f;
            var cover = new List<(float Top, float Bottom)>();
            foreach (var e in elements)
                if (e.X <= mid && e.X + e.W >= mid)
                    cover.Add((Math.Clamp(e.Y, y0, y1), Math.Clamp(e.Y + e.H, y0, y1)));
            cover.Sort((p, q) => p.Top.CompareTo(q.Top));
            var y = y0;
            foreach (var (top, bottom) in cover)
            {
                if (top > y) dl.AddRectFilled(new Vector2(a, y), new Vector2(b, top), col);
                y = MathF.Max(y, bottom);
            }

            if (y < y1) dl.AddRectFilled(new Vector2(a, y), new Vector2(b, y1), col);
        }
    }


    private static ImGuiMouseCursor CursorFor(int hx, int hy)
        => hx == 0 ? ImGuiMouseCursor.ResizeNs
         : hy == 0 ? ImGuiMouseCursor.ResizeEw
         : hx == hy ? ImGuiMouseCursor.ResizeNwse
         : ImGuiMouseCursor.ResizeNesw;

    // ------------------------------------------------------------------ Skalieren

    /// <summary>Griff (Ecke oder Kante) eines skalierbaren Elements unter der Maus; ausgewählte Elemente zuerst, sonst das kleinste.</summary>
    private static (LayoutElementInfo? E, int Hx, int Hy) HandleAt(List<LayoutElementInfo> elements, Vector2 m)
    {
        var outer = 8f * S;
        var inner = 5f * S;
        var corner = 14f * S;
        LayoutElementInfo? best = null;
        int bx = 0, by = 0;
        var bestSel = false;
        foreach (var e in elements)
        {
            if (!e.Scalable || e.Locked) continue;
            if (m.X < e.X - outer || m.X > e.X + e.W + outer || m.Y < e.Y - outer || m.Y > e.Y + e.H + outer) continue;
            var hx = m.X <= e.X + inner ? -1 : m.X >= e.X + e.W - inner ? 1 : 0;
            var hy = m.Y <= e.Y + inner ? -1 : m.Y >= e.Y + e.H - inner ? 1 : 0;
            if (hx == 0 && hy == 0) continue;
            // Ecken großzügiger treffen
            if (hy == 0) hy = m.Y <= e.Y + corner ? -1 : m.Y >= e.Y + e.H - corner ? 1 : 0;
            if (hx == 0) hx = m.X <= e.X + corner ? -1 : m.X >= e.X + e.W - corner ? 1 : 0;
            var sel = Selected.Contains(Key(e));
            if (best == null || (sel && !bestSel) || (sel == bestSel && e.W * e.H < best.W * best.H))
            {
                best = e;
                bx = hx;
                by = hy;
                bestSel = sel;
            }
        }

        return (best, bx, by);
    }

    private static void BeginResize(LayoutElementInfo e, int hx, int hy, Vector2 mouse)
    {
        resizeKey = Key(e);
        resizeHx = hx;
        resizeHy = hy;
        resizeMouseStart = mouse;
        resizeStartPos = e.Pos;
        resizeStartSize = e.Size;
        resizeStartScale = MathF.Max(0.05f, e.Scale);
    }

    /// <summary>
    /// Ein Schritt beim Skalieren. Die gegenüberliegende Seite bleibt stehen. Die Größe wird pro Achse als a + b·Skalierung
    /// angenommen (Elemente mit festem Anteil, z. B. Beschriftung unter der Minimap); a und b werden aus Start- und aktuellem
    /// Zustand ermittelt. Die bewegten Kanten rasten an Kanten anderer Elemente, am Bildschirm und am Raster ein.
    /// </summary>
    private static void ResizeStep(LayoutElementInfo e, Vector2 mouse, float? forced, bool final, bool free,
                                   List<LayoutElementInfo> elements, Vector2 vpPos, Vector2 vpSize, LayoutSettings settings)
    {
        var s0 = resizeStartScale;
        var z0 = resizeStartSize;
        var a = Vector2.Zero;
        var b = z0 / s0;
        if (MathF.Abs(e.Scale - s0) > 0.01f)
        {
            var bx = (e.W - z0.X) / (e.Scale - s0);
            var by = (e.H - z0.Y) / (e.Scale - s0);
            if (bx > 0.01f && by > 0.01f)
            {
                b = new Vector2(bx, by);
                a = z0 - b * s0;
            }
        }

        Vector2 SizeAt(float sc) => a + b * sc;
        float ScaleFor(int axis, float size) => axis == 0 ? (size - a.X) / b.X : (size - a.Y) / b.Y;

        var dir = new Vector2(resizeHx != 0 ? resizeHx : 1, resizeHy != 0 ? resizeHy : 1);
        var anchor = new Vector2(dir.X > 0 ? resizeStartPos.X : resizeStartPos.X + z0.X,
                                 dir.Y > 0 ? resizeStartPos.Y : resizeStartPos.Y + z0.Y);
        float Edge(float sc, int axis) => axis == 0 ? anchor.X + dir.X * SizeAt(sc).X : anchor.Y + dir.Y * SizeAt(sc).Y;
        float ScaleForEdge(int axis, float edge) => ScaleFor(axis, axis == 0 ? dir.X * (edge - anchor.X) : dir.Y * (edge - anchor.Y));

        float target;
        var primary = resizeHx != 0 ? 0 : 1;
        if (forced is { } f)
        {
            target = f;
        }
        else
        {
            var d = mouse - resizeMouseStart;
            var sx = resizeHx != 0 ? ScaleFor(0, z0.X + resizeHx * d.X) : s0;
            var sy = resizeHy != 0 ? ScaleFor(1, z0.Y + resizeHy * d.Y) : s0;
            if (resizeHx != 0 && resizeHy != 0)
            {
                primary = MathF.Abs(sx - s0) >= MathF.Abs(sy - s0) ? 0 : 1;
                target = primary == 0 ? sx : sy;
            }
            else
            {
                target = resizeHx != 0 ? sx : sy;
            }
        }

        target = Math.Clamp(target, e.MinScale, e.MaxScale);
        guideX = guideY = null;
        resizeGuides = false;
        if (forced == null && !free)
        {
            // Kanten-Einrasten: beide bewegten Kanten prüfen, die nächste gewinnt
            var gap = settings.SnapGap * S;
            var th = SnapThreshold * S;
            var best = th;
            float? snapped = null;
            var others = elements.FindAll(x => Key(x) != Key(e));
            for (var axis = 0; axis < 2; axis++)
            {
                var edge = Edge(target, axis);
                foreach (var (c, gd) in EdgeTargets(axis, others, vpPos, vpSize, gap))
                {
                    var dd = MathF.Abs(c - edge);
                    if (dd >= best) continue;
                    var sc = ScaleForEdge(axis, c);
                    if (sc < e.MinScale || sc > e.MaxScale) continue;
                    best = dd;
                    snapped = sc;
                    if (axis == 0) { guideX = gd; guideY = null; }
                    else { guideY = gd; guideX = null; }
                }
            }

            if (snapped == null && settings.ShowGrid && settings.GridSize >= 4)
            {
                var g = settings.GridSize * S;
                var origin = primary == 0 ? vpPos.X : vpPos.Y;
                var edge = Edge(target, primary);
                var sc = ScaleForEdge(primary, origin + MathF.Round((edge - origin) / g) * g);
                if (sc >= e.MinScale && sc <= e.MaxScale) snapped = sc;
            }

            if (snapped is { } sn) target = sn;
            resizeGuides = guideX != null || guideY != null;
        }

        var size = SizeAt(target);
        var pos = new Vector2(dir.X > 0 ? anchor.X : anchor.X - size.X, dir.Y > 0 ? anchor.Y : anchor.Y - size.Y);
        pos = Vector2.Round(pos);
        LayoutHub.Scale(e, target, final);
        LayoutHub.Move(e, pos, final);

        // Anzeige in diesem Frame
        e.Scale = target;
        e.X = pos.X;
        e.Y = pos.Y;
        e.W = size.X;
        e.H = size.Y;
    }

    /// <summary>Mögliche Lagen einer bewegten Kante auf einer Achse: Bildschirmränder und -mitte, Kanten anderer Elemente (bündig und mit Abstand).</summary>
    private static IEnumerable<(float Pos, float Guide)> EdgeTargets(int axis, List<LayoutElementInfo> others, Vector2 vpPos, Vector2 vpSize, float gap)
    {
        var lo = axis == 0 ? vpPos.X : vpPos.Y;
        var len = axis == 0 ? vpSize.X : vpSize.Y;
        yield return (lo, lo);
        yield return (lo + len, lo + len);
        yield return (lo + len / 2f, lo + len / 2f);
        foreach (var o in others)
        {
            var p0 = axis == 0 ? o.X : o.Y;
            var p1 = p0 + (axis == 0 ? o.W : o.H);
            yield return (p0, p0);
            yield return (p1, p1);
            yield return (p0 - gap, p0 - gap / 2f);
            yield return (p1 + gap, p1 + gap / 2f);
        }
    }

    private static bool Contains(LayoutElementInfo e, Vector2 m)
        => m.X >= e.X && m.X <= e.X + e.W && m.Y >= e.Y && m.Y <= e.Y + e.H;

    private static Vector2 Clamp(Vector2 pos, Vector2 size, Vector2 vpPos, Vector2 vpSize)
        => Vector2.Clamp(pos, vpPos, vpPos + Vector2.Max(Vector2.Zero, vpSize - size));

    // ------------------------------------------------------------------ Einrasten

    /// <summary>
    /// Rechteck (Element oder Gruppe) an Elementen und Bildschirm (Rand, Mitte) ausrichten, sonst am Raster; Schwelle 10 px.
    /// </summary>
    private static Vector2 Snap(Vector2 pos, Vector2 size, List<LayoutElementInfo> others, Vector2 vpPos, Vector2 vpSize, LayoutSettings s)
    {
        var gap = s.SnapGap * S;
        var th = SnapThreshold * S;
        var xs = new List<(float Pos, float Guide)>
        {
            (vpPos.X, vpPos.X),
            (vpPos.X + vpSize.X - size.X, vpPos.X + vpSize.X),
            (vpPos.X + (vpSize.X - size.X) / 2f, vpPos.X + vpSize.X / 2f),
        };
        var ys = new List<(float Pos, float Guide)>
        {
            (vpPos.Y, vpPos.Y),
            (vpPos.Y + vpSize.Y - size.Y, vpPos.Y + vpSize.Y),
            (vpPos.Y + (vpSize.Y - size.Y) / 2f, vpPos.Y + vpSize.Y / 2f),
        };

        foreach (var o in others)
        {
            // Kanten bündig, daneben (mit Abstand) und mittig
            xs.Add((o.X, o.X));
            xs.Add((o.X + o.W - size.X, o.X + o.W));
            xs.Add((o.X + o.W + gap, o.X + o.W + gap / 2f));
            xs.Add((o.X - gap - size.X, o.X - gap / 2f));
            xs.Add((o.X + (o.W - size.X) / 2f, o.X + o.W / 2f));
            ys.Add((o.Y, o.Y));
            ys.Add((o.Y + o.H - size.Y, o.Y + o.H));
            ys.Add((o.Y + o.H + gap, o.Y + o.H + gap / 2f));
            ys.Add((o.Y - gap - size.Y, o.Y - gap / 2f));
            ys.Add((o.Y + (o.H - size.Y) / 2f, o.Y + o.H / 2f));
        }

        guideX = guideY = null;
        var result = pos;
        var best = th;
        foreach (var (c, gd) in xs)
        {
            var d = MathF.Abs(c - pos.X);
            if (d < best) { best = d; result.X = c; guideX = gd; }
        }

        best = th;
        foreach (var (c, gd) in ys)
        {
            var d = MathF.Abs(c - pos.Y);
            if (d < best) { best = d; result.Y = c; guideY = gd; }
        }

        if (s.ShowGrid && s.GridSize >= 4)
        {
            var g = s.GridSize * S;
            if (guideX == null) result.X = vpPos.X + MathF.Round((pos.X - vpPos.X) / g) * g;
            if (guideY == null) result.Y = vpPos.Y + MathF.Round((pos.Y - vpPos.Y) / g) * g;
        }

        return Clamp(result, size, vpPos, vpSize);
    }

    private static void DrawGuides(ImDrawListPtr dl, Vector2 vpPos, Vector2 vpSize, Vector4 accent)
    {
        var col = Theme.U32(Theme.Alpha(accent, 0.9f));
        if (guideX is { } gx) dl.AddLine(new Vector2(gx, vpPos.Y), new Vector2(gx, vpPos.Y + vpSize.Y), col, 1.5f * S);
        if (guideY is { } gy) dl.AddLine(new Vector2(vpPos.X, gy), new Vector2(vpPos.X + vpSize.X, gy), col, 1.5f * S);
    }

    // ------------------------------------------------------------------ Werkzeugleiste

    // ------------------------------------------------------------------ Editor-Menü

    private const string MenuWindow = "###SharedLayoutMenu";
    private static bool menuPlaced;
    private static Vector2 menuLastPos;
    private static Vector2 menuLastSize;
    private static bool menuMoved;
    private static bool menuResized;
    private static bool menuWasCollapsed;
    private static float menuFooterH = 120f;
    private static string? menuHoverKey;

    /// <summary>Auf der Fläche angeklicktes Element: die Liste im Editor-Menü scrollt einmal dorthin.</summary>
    private static string? listScrollKey;

    /// <summary>Element unter der Maus auf der Fläche (für die Hervorhebung in der Liste).</summary>
    private static string? canvasHoverKey;
    private static string themeName = "";

    /// <summary>Freier Platz für das Menü: oben links, oben rechts, unten links, unten rechts.</summary>
    private static Vector2 AutoMenuPos(List<LayoutElementInfo> elements, Vector2 vpPos, Vector2 vpSize, Vector2 size)
    {
        var m = 14f * S;
        var slots = new[]
        {
            vpPos + new Vector2(m, m),
            vpPos + new Vector2(vpSize.X - size.X - m, m),
            vpPos + new Vector2(m, vpSize.Y - size.Y - m),
            vpPos + new Vector2(vpSize.X - size.X - m, vpSize.Y - size.Y - m),
        };
        foreach (var at in slots)
            if (!elements.Exists(e => e.X < at.X + size.X + 8f * S && e.X + e.W > at.X - 8f * S && e.Y < at.Y + size.Y + 8f * S && e.Y + e.H > at.Y - 8f * S))
                return at;
        return slots[0];
    }

    /// <summary>
    /// Menü des Layout-Editors (eigenes Fenster in der Editor-Farbe, verschieb- und in der Größe änderbar, einklappbar): Bereich,
    /// Liste aller Elemente des Bereichs (ein-/ausblenden, auswählen, sperren, Einstellungen) und Akkordeons für Editor-Einstellungen,
    /// gemeinsame Farbpalette und Bedienung.
    /// </summary>
    private static ImGuiWindowPtr DrawMenu(List<LayoutElementInfo> elements, Vector2 vpPos, Vector2 vpSize, LayoutSettings s)
    {
        var p = Theme.P;
        var actions = LayoutHub.AllActions();
        var editor = Theme.EditorColor;
        var h0 = ImGui.GetFrameHeight();
        var pad = new Vector2(12f, 10f) * S;
        var headerH = h0 + pad.Y * 2f;
        var w = (s.MenuW > 0 ? s.MenuW : 330f) * S;
        var fullH = (s.MenuH > 0 ? s.MenuH : 560f) * S;
        w = Math.Clamp(w, 260f * S, MathF.Max(260f * S, vpSize.X - 20f * S));
        fullH = Math.Clamp(fullH, 200f * S, MathF.Max(200f * S, vpSize.Y - 20f * S));

        var initPos = Vector2.Zero;
        if (!menuPlaced)
        {
            WindowDrag.Reset("menu");
            var est = new Vector2(w, s.MenuCollapsed ? headerH : fullH);
            var pos = s.ToolbarMoved
                ? vpPos + new Vector2(s.ToolbarX * vpSize.X, s.ToolbarY * vpSize.Y)
                : AutoMenuPos(elements, vpPos, vpSize, est);
            pos = Vector2.Clamp(pos, vpPos, vpPos + Vector2.Max(Vector2.Zero, vpSize - new Vector2(w, headerH)));
            initPos = Vector2.Round(pos);
            ImGui.SetNextWindowSize(est, ImGuiCond.Always);
            menuPlaced = true;
            menuLastPos = Vector2.Round(pos);
            menuLastSize = est;
            menuMoved = menuResized = false;
            menuWasCollapsed = s.MenuCollapsed;
        }
        else if (menuWasCollapsed != s.MenuCollapsed)
        {
            // Ein-/Ausklappen: Höhe umstellen, Breite behalten
            ImGui.SetNextWindowSize(new Vector2(menuLastSize.X, s.MenuCollapsed ? headerH : fullH), ImGuiCond.Always);
            menuWasCollapsed = s.MenuCollapsed;
        }

        if (s.MenuCollapsed)
            ImGui.SetNextWindowSizeConstraints(new Vector2(260f * S, headerH), new Vector2(vpSize.X, headerH));
        else
            ImGui.SetNextWindowSizeConstraints(new Vector2(260f * S, 200f * S), vpSize - new Vector2(20f * S));

        // Position selbst führen (vor Begin), damit der Inhalt beim Ziehen nicht hinterherhängt; Einrasten an Elementen
        var dragEnded = WindowDrag.PreBegin("menu", initPos, elements.Where(e => !LayoutHub.IsHiddenKey(Key(e))).Select(e => (e.Pos, e.Pos + e.Size)).ToList());
        var pushed = Theme.PushEditor(pad);
        Motion.BeginWindowFade("lmmenu", 0.2f);
        var open = ImGui.Begin(Loc.T("Layout-Editor") + MenuWindow,
                               ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove |
                               ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGuiWindowPtr self = default;
        var changed = false;
        menuHoverKey = null;
        var menuFont = TextRenderer.PushUi();
        try
        {
            self = ImGuiP.GetCurrentWindow();
            if (open)
            {
                var winPos = ImGui.GetWindowPos();
                var right = winPos.X + ImGui.GetWindowContentRegionMax().X;

                // Kopf: Griff, Titel (Editor-Farbe), Einklappen, Fertig
                var headTop = ImGui.GetCursorScreenPos();
                // Kopfband über die ganze Fensterbreite: Fenster-Clip (schneidet sonst den halben Innenabstand ab) kurz aufheben
                ImGui.PushClipRect(winPos, winPos + ImGui.GetWindowSize(), false);
                ImGui.GetWindowDrawList().AddRectFilled(winPos, new Vector2(winPos.X + ImGui.GetWindowSize().X, winPos.Y + headerH),
                                                        Theme.U32(Theme.Alpha(editor, 0.16f)), 12f * S, ImDrawFlags.RoundCornersTop);
                ImGui.PopClipRect();
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.PushStyleColor(ImGuiCol.Text, Theme.Alpha(editor, 0.8f));
                    ImGui.TextUnformatted(FontAwesomeIcon.GripVertical.ToIconString());
                    ImGui.PopStyleColor();
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                    Widgets.Tooltip("Ziehen = Menü verschieben (an jeder freien Stelle), Doppelklick = automatisch platzieren");
                    if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        s.ToolbarMoved = false;
                        menuPlaced = false;
                        changed = true;
                    }
                    else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    {
                        WindowDrag.Start("menu");
                    }
                }

                ImGui.SameLine(0, 8f * S);
                ImGui.AlignTextToFramePadding();
                ImGui.PushStyleColor(ImGuiCol.Text, editor);
                ImGui.TextUnformatted(Loc.T("Layout-Editor"));
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    s.MenuCollapsed = !s.MenuCollapsed;
                    changed = true;
                }

                var done = Loc.T("Fertig");
                var doneW = ImGui.CalcTextSize(done).X + ImGui.GetStyle().FramePadding.X * 2f + 8f * S;
                ImGui.SameLine(0, 0);
                ImGui.SetCursorScreenPos(new Vector2(right - doneW - h0 - 4f * S, headTop.Y));
                if (Widgets.IconButton("##lmcollapse", s.MenuCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp,
                                       s.MenuCollapsed ? "Ausklappen" : "Einklappen (auch Doppelklick auf den Titel)"))
                {
                    s.MenuCollapsed = !s.MenuCollapsed;
                    changed = true;
                }

                ImGui.SameLine(0, 4f * S);
                if (Widgets.AccentButton(done + "##lmdone", new Vector2(doneW, h0))) LayoutHub.SetActive(false);

                if (!s.MenuCollapsed)
                {
                    ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, winPos.Y + headerH + 6f * S));

                    // Seitenleiste links (Symbole statt Akkordeons), rechts die gewählte Seite
                    var bodyTop = ImGui.GetCursorScreenPos();
                    var availH = MathF.Max(60f * S, ImGui.GetContentRegionAvail().Y);
                    var iconSize = 30f * S;
                    var sideW = iconSize + 4f * S;
                    if (MenuSections.All(m => m.Id != s.MenuSection)) s.MenuSection = "list";
                    ImGui.BeginChild("##lmside", new Vector2(sideW, availH), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                    foreach (var (sid, sicon, slabel) in MenuSections)
                    {
                        var act = s.MenuSection == sid;
                        var ip = ImGui.GetCursorScreenPos();
                        if (Widgets.IconButton("##lmsec" + sid, sicon, Loc.T(slabel), true, act, iconSize) && !act)
                        {
                            s.MenuSection = sid;
                            changed = true;
                        }

                        if (act)
                            ImGui.GetWindowDrawList().AddRectFilled(new Vector2(ip.X, ip.Y + iconSize * 0.22f), new Vector2(ip.X + 3f * S, ip.Y + iconSize * 0.78f),
                                                                    Theme.U32(editor), 2f * S);
                        ImGui.Dummy(new Vector2(0, 2f * S));
                    }

                    ImGui.EndChild();
                    var lx = bodyTop.X + sideW + 4f * S;
                    ImGui.GetWindowDrawList().AddLine(new Vector2(lx, bodyTop.Y), new Vector2(lx, bodyTop.Y + availH), Theme.U32(Theme.Alpha(p.Border, 0.7f)));
                    ImGui.SameLine(0, 10f * S);

                    var listPage = s.MenuSection == "list";
                    ImGui.BeginChild("##lmmain", new Vector2(0, availH), false,
                                     listPage ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None);
                    if (listPage)
                    {
                        // Auswahl HUD / Fenster
                        if (hasWindows || LayoutHub.WindowMode)
                        {
                            var hudLabel = Loc.T(LayoutHub.DefaultAreaLabel);
                            var winLabel = Loc.T("Fenster");
                            ImGui.SetNextItemWidth(-1);
                            using (var combo = ImRaii.Combo("##lmarea", LayoutHub.WindowMode ? winLabel : hudLabel))
                            {
                                if (combo.Success)
                                {
                                    if (ImGui.Selectable(hudLabel + "##lmareahud", !LayoutHub.WindowMode) && LayoutHub.WindowMode)
                                        LayoutHub.SetArea(LayoutHub.DefaultArea);
                                    if (ImGui.Selectable(winLabel + "##lmareawin", LayoutHub.WindowMode) && !LayoutHub.WindowMode)
                                        FocusLastWindow();
                                }
                            }

                            if (ImGui.IsItemHovered())
                                Widgets.Tooltip(Loc.T("HUD: alle Anzeigen im Spielbild. Fenster: ein einzelnes Fenster wie Karte, Journal oder Inventar anpassen."));
                        }

                        // Knöpfe der Plugins für diesen Bereich (z. B. Original-HUD-Layout öffnen)
                        foreach (var act in actions)
                        {
                            if (act.Area != LayoutHub.CurrentArea) continue;
                            if (SharedUi.Widgets.Button(act.Label + "##lmact" + act.Plugin + act.Id, new Vector2(-1, 0))) LayoutHub.RunAction(act);
                            if (!string.IsNullOrEmpty(act.Tooltip) && ImGui.IsItemHovered()) Widgets.Tooltip(act.Tooltip);
                        }

                        // Elementliste (füllt den Rest)
                        Widgets.Section(LayoutHub.WindowMode ? Loc.T("Fenster") : Loc.T(LayoutHub.DefaultAreaLabel));
                        if (LayoutHub.WindowMode && LayoutHub.FocusKey.Length == 0 && elements.Count > 0)
                            Widgets.Hint("Wähle ein Fenster aus der Liste. Nur dieses Fenster erscheint dann im Editor.");
                        var listH = MathF.Max(60f * S, ImGui.GetContentRegionAvail().Y - 2f * S);
                        if (elements.Count == 0)
                        {
                            ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                            ImGui.TextUnformatted(Loc.T("Keine verschiebbaren Elemente gefunden."));
                            ImGui.PopStyleColor();
                        }
                        else
                        {
                            DrawMenuList(elements, listH);
                        }
                    }
                    else
                    {
                        var (_, _, title) = MenuSections.First(m => m.Id == s.MenuSection);
                        Widgets.Section(Loc.T(title));
                        switch (s.MenuSection)
                        {
                            case "settings": changed |= DrawMenuSettings(elements, s); break;
                            case "colors": DrawMenuColors(); break;
                            case "size": DrawMenuSize(); break;
                            case "fonts": DrawMenuFonts(); break;
                            default: DrawMenuHelp(); break;
                        }
                    }

                    ImGui.EndChild();
                }
            }

            // Ziehen an freier Stelle starten; Größe für Einrasten/Begrenzung merken
            WindowDrag.InWindow("menu");
            var nowPos = Vector2.Round(ImGui.GetWindowPos());
            var nowSize = Vector2.Round(ImGui.GetWindowSize());
            if (dragEnded)
            {
                s.ToolbarMoved = true;
                s.ToolbarX = vpSize.X > 0 ? (nowPos.X - vpPos.X) / vpSize.X : 0f;
                s.ToolbarY = vpSize.Y > 0 ? (nowPos.Y - vpPos.Y) / vpSize.Y : 0f;
                changed = true;
            }

            // Größe geändert? Merken, sobald die Maus losgelassen ist.
            if (Vector2.DistanceSquared(nowSize, menuLastSize) > 0.25f)
            {
                menuResized = true;
                menuLastSize = nowSize;
            }

            if (menuResized && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                s.MenuW = nowSize.X / S;
                if (!s.MenuCollapsed) s.MenuH = nowSize.Y / S;
                menuResized = false;
                changed = true;
            }
        }
        finally
        {
            menuFont?.Dispose();
            ImGui.End();
            Motion.EndWindowFade();
            Theme.Pop(pushed);
        }

        if (changed) LayoutHub.SaveSettings();
        return self;
    }

    /// <summary>
    /// Hält das aktuelle ImGui-Fenster auf dem Bildschirm und lässt es beim Ziehen einrasten (Bildschirmränder, Mitte und die
    /// übergebenen Rechtecke, z. B. Elemente). Im Fenster nach Begin aufrufen.
    /// </summary>
    internal static void KeepOnScreen(List<(Vector2 Min, Vector2 Max)>? targets = null)
    {
        var vp = ImGui.GetMainViewport();
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var m = 6f * S;
        size = Vector2.Min(size, vp.Size - new Vector2(2f * m));
        var want = pos;

        // Einrasten nur, solange das Fenster gezogen wird (linke Maustaste gedrückt, Fenster bewegt sich mit der Maus)
        var io = ImGui.GetIO();
        if (ImGui.IsMouseDragging(ImGuiMouseButton.Left) && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && !io.KeyAlt
            && ImGuiP.GetActiveID() == ImGuiP.GetCurrentWindow().MoveId)
        {
            var range = 12f * S;
            var gap = 6f * S;
            float SnapAxis(float p0, float len, float lo, float hi, IEnumerable<(float A, float B)> others)
            {
                var best = p0;
                var bestD = range;
                void Try(float cand)
                {
                    var d = MathF.Abs(cand - p0);
                    if (d < bestD) { bestD = d; best = cand; }
                }

                Try(lo + m);
                Try(hi - m - len);
                Try((lo + hi - len) / 2f);
                foreach (var (a, b) in others)
                {
                    Try(b + gap);       // rechts/unter dem Ziel
                    Try(a - gap - len); // links/über dem Ziel
                    Try(a);             // bündig vorn
                    Try(b - len);       // bündig hinten
                }

                return best;
            }

            var t = targets ?? new List<(Vector2 Min, Vector2 Max)>();
            want.X = SnapAxis(pos.X, size.X, vp.Pos.X, vp.Pos.X + vp.Size.X, t.Select(r => (r.Min.X, r.Max.X)));
            want.Y = SnapAxis(pos.Y, size.Y, vp.Pos.Y, vp.Pos.Y + vp.Size.Y, t.Select(r => (r.Min.Y, r.Max.Y)));
        }

        // Nie über den Rand hinaus
        want = Vector2.Clamp(want, vp.Pos + new Vector2(m), Vector2.Max(vp.Pos + new Vector2(m), vp.Pos + vp.Size - size - new Vector2(m)));
        if (Vector2.DistanceSquared(want, pos) > 0.01f) ImGui.SetWindowPos(want);
        if (Vector2.DistanceSquared(size, ImGui.GetWindowSize()) > 0.01f) ImGui.SetWindowSize(size);
    }

    /// <summary>Gemeinsame Farbpalette: Schema, Plätze (mit Live-Vorschau in allen Plugins), eigene Themes.</summary>
    private static void DrawMenuColors()
    {
        var p = Theme.P;
        if (!ColorPalette.Ready)
        {
            ImGui.TextDisabled(Loc.T("Palette nicht verfügbar."));
            return;
        }

        // Ebene: ganze Palette (alle Reiter) oder ein Reiter mit eigenen Farben (erbt von der Palette)
        if (Widgets.Choice(Loc.T("Gilt für"), "lmcolorlevel", ref colorLevel, new[] { "Alle Reiter", "HUD", "Fenster" }))
        {
        }

        if (colorLevel > 0)
        {
            var key = colorLevel == 1 ? ColorScopes.Hud : ColorScopes.Windows;
            var scope = ColorScopes.Area(key);
            ColorScopes.DrawEditor("area." + key, new ScopeColors?[] { scope }, new[] { "Reiter " + ColorScopes.AreaLabel(key) }, 0,
                                   () => scope, ColorScopes.TouchArea);
            if (!scope.IsEmpty &&
                SharedUi.Widgets.Button(Loc.T("Alle Farben dieses Reiters zurücksetzen") + "##lmarearesest", new Vector2(ImGui.GetContentRegionAvail().X, 0)))
            {
                scope.Reset();
                ColorScopes.TouchArea();
            }

            ImGui.Dummy(new Vector2(0, 2f * S));
            return;
        }

        var b = (int)ColorPalette.Base;
        if (Widgets.Segmented("lmbase", ref b, Theme.PresetNames)) ColorPalette.SetBase((UiThemePreset)b);

        ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(Loc.T("Gilt für Simplify und Immersify. Farboptionen, die einen Palettenplatz nutzen, ändern sich mit."));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();

        var h = ImGui.GetFrameHeight();
        foreach (var slot in ColorPalette.Slots)
        {
            ImGui.PushID("pal" + slot.Id);
            var c = ColorPalette.Get(slot.Id);
            if (ImGui.ColorEdit4("##c", ref c, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.PickerHueBar))
                ColorPalette.Set(slot.Id, c);
            ImGui.SameLine(0, 8f * S);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.T(slot.Label));
            if (ColorPalette.IsOverridden(slot.Id))
            {
                ImGui.SameLine(0, 0);
                ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - h, ImGui.GetCursorScreenPos().Y));
                if (Widgets.IconButton("rs", FontAwesomeIcon.Undo, "Farbe des Schemas verwenden")) ColorPalette.ResetSlot(slot.Id);
            }

            ImGui.PopID();
        }

        ImGui.Dummy(new Vector2(0, 2f * S));
        ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
        ImGui.TextUnformatted(Loc.T("Eigene Themes"));
        ImGui.PopStyleColor();
        var btn = Loc.T("Speichern");
        var bw = ImGui.CalcTextSize(btn).X + ImGui.GetStyle().FramePadding.X * 2f;
        ImGui.SetNextItemWidth(MathF.Max(80f * S, ImGui.GetContentRegionAvail().X - bw - 6f * S));
        SharedUi.Widgets.InputHint("##lmthemename", Loc.T("Name"), ref themeName, 40);
        ImGui.SameLine(0, 6f * S);
        ImGui.BeginDisabled(themeName.Trim().Length == 0);
        if (SharedUi.Widgets.Button(btn + "##lmthemesave"))
        {
            ColorPalette.SaveTheme(themeName);
            themeName = "";
        }

        ImGui.EndDisabled();
        PaletteTheme? del = null;
        foreach (var t in ColorPalette.Themes)
        {
            ImGui.PushID("th" + t.Name);
            if (ImGui.Selectable(t.Name, false, ImGuiSelectableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - h - 4f * S, h)))
                ColorPalette.ApplyTheme(t);
            if (ImGui.IsItemHovered()) Widgets.Tooltip("Theme anwenden");
            ImGui.SameLine(0, 4f * S);
            if (Widgets.IconButton("del", FontAwesomeIcon.Trash, "Theme löschen")) del = t;
            ImGui.PopID();
        }

        if (del != null) ColorPalette.DeleteTheme(del);
        ColorScopes.DrawGlobalSurface();
        ImGui.Dummy(new Vector2(0, 2f * S));
        if (SharedUi.Widgets.Button(Loc.T("Alle Farben auf das Schema zurücksetzen") + "##lmpalreset", new Vector2(ImGui.GetContentRegionAvail().X, 0)))
            ColorPalette.ResetAll(ColorPalette.Base);
        ImGui.Dummy(new Vector2(0, 2f * S));
    }

    private static int colorLevel;
    private static string? fontOpen;
    private static TextStyle? fontWork;

    /// <summary>Akkordeon „Schriften“: Stile der gemeinsamen Schriftpalette mit Vorschau, aufklappbar zum Bearbeiten.</summary>
    private static void DrawMenuFonts()
    {
        var p = Theme.P;
        if (!FontPalette.Ready)
        {
            ImGui.TextDisabled(Loc.T("Schriftpalette nicht verfügbar."));
            return;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(Loc.T("Gilt für Simplify und Immersify. Texte, die einen dieser Stile nutzen, ändern sich mit."));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();

        var h = ImGui.GetFrameHeight();
        var rowH = MathF.Max(h, 26f * S);
        foreach (var slot in FontPalette.Slots)
        {
            ImGui.PushID("font" + slot.Id);
            var open = fontOpen == slot.Id;
            var style = FontPalette.Get(slot.Id);
            var pos = ImGui.GetCursorScreenPos();
            var w = ImGui.GetContentRegionAvail().X;
            var resetW = FontPalette.IsOverridden(slot.Id) ? h + 4f * S : 0f;
            if (ImGui.InvisibleButton("row", new Vector2(w - resetW, rowH)))
            {
                fontOpen = open ? null : slot.Id;
                fontWork = null;
                open = !open;
            }

            var hov = ImGui.IsItemHovered();
            var dl = ImGui.GetWindowDrawList();
            if (hov || open)
                dl.AddRectFilled(pos, pos + new Vector2(w - resetW, rowH), Theme.U32(Theme.Alpha(p.SurfaceHover, open ? 0.8f : 0.5f)), 6f * S);
            var name = Loc.T(slot.Label);
            var ns = ImGui.CalcTextSize(name);
            dl.AddText(pos + new Vector2(8f * S, (rowH - ns.Y) / 2f), Theme.U32(open ? Theme.Accent : p.TextDim), name);

            // Vorschau rechts daneben, höchstens so hoch wie die Zeile
            var sample = Loc.T(slot.Sample);
            var size = style.Size > 0 ? MathF.Min(style.Size * S, rowH - 4f * S) : MathF.Min(ImGui.GetFontSize() * 1.1f, rowH - 4f * S);
            var probe = style.Clone();
            probe.Size = 0;
            var ts = TextRenderer.Measure(probe, sample, size);
            var px = pos.X + MathF.Max(110f * S, ns.X + 20f * S);
            ImGui.PushClipRect(pos, pos + new Vector2(w - resetW - 4f * S, rowH), true);
            TextRenderer.Draw(dl, new Vector2(px, pos.Y + (rowH - ts.Y) / 2f), sample, probe, size);
            ImGui.PopClipRect();

            if (resetW > 0)
            {
                ImGui.SetCursorScreenPos(new Vector2(pos.X + w - h, pos.Y + (rowH - h) / 2f));
                if (Widgets.IconButton("rs", FontAwesomeIcon.Undo, "Werksstil verwenden"))
                {
                    FontPalette.ResetSlot(slot.Id);
                    fontWork = null;
                }

                ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + rowH));
                ImGui.Dummy(Vector2.Zero);
            }

            if (open)
            {
                fontWork ??= FontPalette.Get(slot.Id).Clone();
                ImGui.Indent(8f * S);
                if (TextRenderer.DrawLook("lmfont" + slot.Id, fontWork)) FontPalette.Set(slot.Id, fontWork);
                ImGui.Unindent(8f * S);
                ImGui.Dummy(new Vector2(0, 4f * S));
            }

            ImGui.PopID();
        }

        if (SharedUi.Widgets.Button(Loc.T("Alle Schriften zurücksetzen") + "##lmfontreset", new Vector2(ImGui.GetContentRegionAvail().X, 0)))
        {
            FontPalette.ResetAll();
            fontWork = null;
        }

        ImGui.Dummy(new Vector2(0, 2f * S));
    }

    /// <summary>Seiten der Seitenleiste im Editor-Menü (Reihenfolge = Symbole von oben nach unten).</summary>
    private static readonly (string Id, FontAwesomeIcon Icon, string Label)[] MenuSections =
    {
        ("list", FontAwesomeIcon.ListUl, "Elemente"),
        ("settings", FontAwesomeIcon.Cog, "Einstellungen"),
        ("colors", FontAwesomeIcon.Palette, "Farben"),
        ("size", FontAwesomeIcon.Expand, "Größe"),
        ("fonts", FontAwesomeIcon.Font, "Schriften"),
        ("help", FontAwesomeIcon.QuestionCircle, "Bedienung"),
    };

    /// <summary>Seite „Bedienung“: Kurzhilfe.</summary>
    private static void DrawMenuHelp()
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
        ImGui.PushTextWrapPos(0f);
        foreach (var line in new[]
                 {
                     "Ziehen = verschieben, Alt gedrückt = ohne Einrasten",
                     "Ränder und Ecken ziehen = skalieren, Doppelklick auf einen Griff = 100 %",
                     "Strg+Klick oder Rahmen aufziehen = mehrere auswählen",
                     "Pfeiltasten = Auswahl um 1 px verschieben, mit Umschalt um 10 px",
                     "Rechtsklick, Zahnrad oder Doppelklick = Einstellungen des Elements",
                     "Umschalt+Rechtsklick = sperren/entsperren",
                     "Esc = Einstellungen schließen, Auswahl aufheben, Editor beenden",
                     "Menü: Rand ziehen = Größe ändern, Doppelklick auf den Titel = einklappen",
                     "Symbole links im Menü und im Panel = Seiten wechseln",
                 })
            ImGui.TextUnformatted("• " + Loc.T(line));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>Akkordeon „Größe“: Grundgröße des gerade bearbeiteten Bereichs (HUD oder Fenster), gilt für alle Plugins.</summary>
    private static void DrawMenuSize()
    {
        var key = LayoutHub.WindowMode ? SizeScopes.Windows : SizeScopes.Hud;
        SizeScopes.DrawAreaSlider(key);
        Widgets.Hint(LayoutHub.WindowMode
                         ? "Grundgröße aller Fenster. Jedes Fenster und seine Teile (Kopfzeile, Inhalt) passt du im Panel unter „Größe“ zusätzlich an."
                         : "Grundgröße aller HUD-Komponenten. Jede Komponente und ihre Teile passt du im Panel unter „Größe“ zusätzlich an.");
    }

    /// <summary>Kopfzeile eines Akkordeons (ganze Breite, Pfeil rechts). true = umgeschaltet.</summary>
    private static bool AccordionHeader(string id, string title, ref bool open)
    {
        var p = Theme.P;
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetFrameHeight();
        var clicked = ImGui.InvisibleButton(id, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var gid = ImGui.GetID(id);
        var ht = Motion.Toggle(gid, hovered, 0.12f);
        var ot = Motion.Toggle(gid + 1, open, 0.18f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(p.SurfaceHover, 0.5f + 0.5f * ht)), 7f * S);
        Motion.Ripple(dl, gid, clicked, pos, pos + new Vector2(w, h), Theme.Accent, 7f * S);
        var text = Loc.T(title);
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(Spacing.Snap(pos + new Vector2(Spacing.Md * S, (h - ts.Y) / 2f)), Theme.U32(Theme.Mix(p.Text, Theme.Accent, ot)), text);
        Spacing.Icon(dl, pos + new Vector2(w - Spacing.Md * S - 7f * S, h / 2f), open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown,
                     Theme.U32(p.TextDim), 0.85f);

        ImGui.Dummy(new Vector2(0, 2f * S));
        if (clicked) open = !open;
        return clicked;
    }

    /// <summary>Liste der Elemente (nach Plugin gruppiert): Schalter, Name (auswählen), Schloss, Zahnrad.</summary>
    /// <summary>
    /// Eintrag der Elementliste: eine Komponente, ggf. zusammengeführt aus Plugin-Variante (<see cref="Custom"/>) und den
    /// Original-Elementen des Spiels, die sie ersetzt (<see cref="Natives"/>). Bereich „HUD“ mit
    /// Anzeige Original / Plugin / Aus statt getrennter Reiter für eigene und native Komponenten.
    /// </summary>
    private sealed class Row
    {
        public LayoutElementInfo? Custom;
        public readonly List<LayoutElementInfo> Natives = new();
        public string Group = "";

        public bool Merged => Custom != null && Natives.Count > 0;

        public RowMode Mode =>
            Custom is { Visible: true } ? RowMode.Plugin : Natives.Exists(n => n.Visible) ? RowMode.Original : RowMode.Off;

        /// <summary>Element, das Auswahl, Sperre, Zahnrad und Auge bedient: die gerade aktive Variante.</summary>
        public LayoutElementInfo Main => Mode == RowMode.Original || Custom == null ? Natives[0] : Custom;

        public IEnumerable<LayoutElementInfo> All
        {
            get
            {
                if (Custom != null) yield return Custom;
                foreach (var n in Natives) yield return n;
            }
        }

        public string Label => Custom?.Label ?? Natives[0].Label;

        /// <summary>Gesperrt wegen der Plugin-Variante (z. B. in der kombinierten Leiste) bzw. beim reinen Original wegen dessen Grund.</summary>
        public string? Blocked => Custom != null ? Custom.Blocked : Natives[0].Blocked;
    }

    private enum RowMode
    {
        Original,
        Plugin,
        Off,
    }

    /// <summary>Gruppenname der Original-Elemente des Spiels in der Liste.</summary>
    private const string GameGroup = "Original (Spiel)";

    /// <summary>Gruppenname der kombinierten Komponenten (eigener Abschnitt neben den Plugins).</summary>
    private const string CombinedGroup = "Kombinierte Komponenten";

    private static List<Row> BuildRows(List<LayoutElementInfo> elements)
    {
        var natives = new Dictionary<string, LayoutElementInfo>(StringComparer.Ordinal);
        foreach (var e in elements)
            if (!string.IsNullOrEmpty(e.Native)) natives.TryAdd(e.Native!, e);

        var claimed = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<Row>();
        foreach (var e in elements)
        {
            if (!string.IsNullOrEmpty(e.Native)) continue;
            var r = new Row { Custom = e, Group = e.Combined ? Loc.T(CombinedGroup) : e.Plugin };
            if (e.Replaces != null)
            {
                foreach (var a in e.Replaces)
                {
                    if (string.IsNullOrEmpty(a) || !natives.TryGetValue(a, out var n) || !claimed.Add(a)) continue;
                    r.Natives.Add(n);
                }
            }

            rows.Add(r);
        }

        foreach (var (addon, n) in natives)
        {
            if (claimed.Contains(addon)) continue;
            var r = new Row { Group = Loc.T(GameGroup) };
            r.Natives.Add(n);
            rows.Add(r);
        }

        return rows;
    }

    /// <summary>Schlüssel der gerade nicht aktiven Varianten zusammengeführter Einträge (werden auf der Fläche nicht gezeichnet).</summary>
    private static HashSet<string> InactiveVariants(List<Row> rows)
    {
        var set = new HashSet<string>();
        foreach (var r in rows)
        {
            if (!r.Merged) continue;
            if (r.Mode == RowMode.Original) set.Add(Key(r.Custom!));
            else
                foreach (var n in r.Natives) set.Add(Key(n));
        }

        return set;
    }

    private static string ModeLabel(Row r, RowMode m) => m switch
    {
        RowMode.Original => Loc.T("Original"),
        RowMode.Plugin => r.Custom?.Plugin ?? "",
        _ => Loc.T("Aus"),
    };

    private static List<RowMode> ModeOptions(Row r)
    {
        var list = new List<RowMode>(3);
        if (r.Natives.Exists(n => n.CanHide)) list.Add(RowMode.Original);
        if (r.Custom is { CanHide: true }) list.Add(RowMode.Plugin);
        // „Aus“ gibt es nicht mehr: nur Original oder Plugin-Variante
        return list;
    }

    /// <summary>Anzeige umschalten: immer erst die bisherige Variante aus, dann die neue an (eine Variante an = die andere aus).</summary>
    private static void SetMode(Row r, RowMode m)
    {
        switch (m)
        {
            case RowMode.Original:
                if (r.Custom is { Visible: true, CanHide: true }) LayoutHub.SetVisible(r.Custom, false);
                foreach (var n in r.Natives)
                    if (n.CanHide) LayoutHub.SetVisible(n, true);
                break;
            case RowMode.Plugin:
                if (r.Custom is { CanHide: true }) LayoutHub.SetVisible(r.Custom, true);
                break;
            default:
                if (r.Custom is { Visible: true, CanHide: true }) LayoutHub.SetVisible(r.Custom, false);
                foreach (var n in r.Natives)
                    if (n.CanHide) LayoutHub.SetVisible(n, false);
                break;
        }
    }

    private static void DrawMenuList(List<LayoutElementInfo> elements, float maxH)
    {
        var p = Theme.P;
        var io = ImGui.GetIO();
        var h = ImGui.GetFrameHeight();
        var rowH = h + ImGui.GetStyle().ItemSpacing.Y;
        var rows = BuildRows(elements);
        if (LayoutHub.WindowMode)
            foreach (var r in rows)
                r.Group = Loc.T(AreaLabel(r.Main.Area));
        var gameGroup = Loc.T(GameGroup);
        var combinedGroup = Loc.T(CombinedGroup);
        var groups = rows.GroupBy(r => r.Group)
                         .OrderBy(g => g.Key == gameGroup ? 2 : g.Key == combinedGroup ? 1 : 0)
                         .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                         .ToList();
        var contentH = rows.Count * rowH + groups.Count * (ImGui.GetTextLineHeightWithSpacing() + 2f * S) + 4f * S;
        var listH = MathF.Min(contentH, maxH);
        var modeW = 0f;
        foreach (var r in rows)
            foreach (var m in ModeOptions(r))
                modeW = MathF.Max(modeW, ImGui.CalcTextSize(ModeLabel(r, m)).X);
        modeW += ImGui.GetStyle().FramePadding.X * 2f + h;

        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        if (ImGui.BeginChild("##lmlist", new Vector2(0, listH), false, contentH > listH ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar))
        {
            foreach (var g in groups)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                ImGui.TextUnformatted(g.Key);
                ImGui.PopStyleColor();
                foreach (var r in g.OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase))
                {
                    var e = r.Main;
                    var key = Key(e);
                    ImGui.PushID(Key(r.Custom ?? r.Natives[0]));
                    var hiddenHere = LayoutHub.IsHiddenKey(key);
                    if (Widgets.IconButton("eye", hiddenHere ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye,
                                           hiddenHere ? "Im Editor wieder anzeigen" : "Im Editor ausblenden (bleibt aktiv, nach dem Editor wieder sichtbar)",
                                           true, !hiddenHere))
                    {
                        foreach (var x in r.All) LayoutHub.SetHiddenInEditor(x, !hiddenHere);
                    }

                    // Anzeige: Original / Plugin / Aus
                    ImGui.SameLine(0, 4f * S);
                    var mode = r.Mode;
                    var blockedText = r.Blocked;
                    var blocked = !string.IsNullOrEmpty(blockedText);
                    var options = ModeOptions(r);
                    var canSwitch = !blocked && (options.Count > 1 || (options.Count == 1 && !options.Contains(mode)));
                    ImGui.BeginDisabled(!canSwitch);
                    ImGui.SetNextItemWidth(modeW);
                    var modeColor = mode == RowMode.Off ? p.TextDim : mode == RowMode.Original ? p.Text : Theme.Accent;
                    ImGui.PushStyleColor(ImGuiCol.Text, modeColor);
                    using (var combo = ImRaii.Combo("##mode", ModeLabel(r, mode)))
                    {
                        ImGui.PopStyleColor();
                        if (combo.Success)
                        {
                            foreach (var m in options)
                                if (ImGui.Selectable(ModeLabel(r, m), m == mode) && m != mode)
                                    SetMode(r, m);
                        }
                    }

                    ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    {
                        if (blocked) Widgets.Tooltip(Loc.T("Gesperrt") + ": " + blockedText);
                        else if (r.Merged)
                            Widgets.Tooltip(Loc.T("Anzeige") + ": " + Loc.T("Original") + " = " + string.Join(", ", r.Natives.Select(n => n.Label)) +
                                            ", " + r.Custom!.Plugin + " = " + r.Custom.Label);
                        else if (!canSwitch) Widgets.Tooltip(Loc.T("Dieses Element lässt sich hier nicht ausschalten (Einstellungen des Plugins)."));
                        else Widgets.Tooltip(Loc.T("Anzeige"));
                    }

                    var on = mode != RowMode.Off;
                    ImGui.SameLine(0, 6f * S);
                    var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
                    var labelW = MathF.Max(40f * S, right - ImGui.GetCursorScreenPos().X - (h + 2f * S) * 2f - 4f * S);
                    var isSel = r.All.Any(x => Selected.Contains(Key(x)));
                    var scrollHere = listScrollKey != null && r.All.Any(x => Key(x) == listScrollKey);
                    var canvasHover = canvasHoverKey != null && r.All.Any(x => Key(x) == canvasHoverKey);
                    ImGui.PushStyleColor(ImGuiCol.Text, on && !hiddenHere ? p.Text : p.TextDim);
                    // Hervorhebung selbst zeichnen: ImGui.Selectable füllt bis in den Elementabstand hinein (lief unter Schloss/Zahnrad)
                    ImGui.PushStyleColor(ImGuiCol.Header, Vector4.Zero);
                    ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Vector4.Zero);
                    ImGui.PushStyleColor(ImGuiCol.HeaderActive, Vector4.Zero);
                    var lp = ImGui.GetCursorScreenPos();
                    var focused = LayoutHub.WindowMode && LayoutHub.FocusKey == key;
                    isSel |= focused;
                    var selClicked = ImGui.Selectable("##sel", isSel, ImGuiSelectableFlags.AllowDoubleClick, new Vector2(labelW, h));
                    {
                        var hov = ImGui.IsItemHovered();
                        var act = ImGui.IsItemActive();
                        if (isSel || hov)
                            ImGui.GetWindowDrawList().AddRectFilled(lp, lp + new Vector2(labelW, h),
                                Theme.U32(act ? Theme.Alpha(Theme.Accent, 0.35f) : isSel ? Theme.Alpha(Theme.Accent, 0.32f) : p.SurfaceHover), 5f * S);
                    }

                    if (selClicked)
                    {
                        // Unter „Fenster“: Klick wählt das Fenster, nur dieses erscheint im Editor
                        if (LayoutHub.WindowMode && !focused) LayoutHub.FocusWindow(e.Plugin, e.Id, e.Area);
                        else if (io.KeyCtrl)
                        {
                            if (!Selected.Remove(key)) Selected.Add(key);
                        }
                        else
                        {
                            Selected.Clear();
                            Selected.Add(key);
                        }

                        if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && e.HasSettings) LayoutHub.OpenPanel(e.Plugin, e.Id);
                    }

                    // Auf der Fläche angeklickt: Zeile sichtbar machen (nur scrollen, wenn sie nicht ganz zu sehen ist)
                    if (scrollHere)
                    {
                        var wy = ImGui.GetWindowPos().Y;
                        var wh = ImGui.GetWindowHeight();
                        var iy0 = ImGui.GetItemRectMin().Y;
                        var iy1 = ImGui.GetItemRectMax().Y;
                        if (iy0 < wy || iy1 > wy + wh) ImGui.SetScrollHereY(0.5f);
                        listScrollKey = null;
                    }

                    // Ausgewählt: Akzentstrich links; unter der Maus auf der Fläche: Rahmen
                    if (isSel || canvasHover)
                    {
                        var dl0 = ImGui.GetWindowDrawList();
                        // Genau die gezeichnete Auswahlfläche (Selectable-Rechteck ist um den Zeilenabstand höher)
                        var a = lp;
                        var b = lp + new Vector2(labelW, h);
                        if (isSel) dl0.AddRectFilled(a, new Vector2(a.X + 3f * S, b.Y), Theme.U32(Theme.Accent), 2f * S, ImDrawFlags.RoundCornersLeft);
                        if (canvasHover) dl0.AddRect(a, b, Theme.U32(Theme.Alpha(Theme.Accent, 0.7f)), 4f * S, ImDrawFlags.None, 1f * S);
                    }

                    if (ImGui.IsItemHovered() && !hiddenHere) menuHoverKey = key;
                    if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right) && e.HasSettings)
                    {
                        if (LayoutHub.WindowMode && !focused) LayoutHub.FocusWindow(e.Plugin, e.Id, e.Area);
                        var open = LayoutHub.PanelTarget == (e.Plugin, e.Id);
                        Selected.Clear();
                        Selected.Add(key);
                        LayoutHub.OpenPanel(open ? "" : e.Plugin, open ? "" : e.Id);
                    }

                    if (blocked && ImGui.IsItemHovered()) Widgets.Tooltip(Loc.T("Gesperrt") + ": " + blockedText);
                    var ldl = ImGui.GetWindowDrawList();
                    var ty = lp.Y + (h - ImGui.GetTextLineHeight()) / 2f;
                    if (blocked)
                    {
                        // Gesperrt: Ketten-Symbol, Name gedimmt, Grund als Hinweis dahinter
                        float iw;
                        using (ImRaii.PushFont(UiBuilder.IconFont))
                        {
                            var ic = FontAwesomeIcon.Link.ToIconString();
                            iw = ImGui.CalcTextSize(ic).X;
                            ldl.AddText(new Vector2(lp.X + 6f * S, ty), Theme.U32(Theme.Alpha(Theme.Accent, 0.8f)), ic);
                        }

                        var x0 = lp.X + 6f * S + iw + 6f * S;
                        var nameW = MathF.Min(ImGui.CalcTextSize(r.Label).X, (labelW - (x0 - lp.X)) * 0.55f);
                        var name = Widgets.Ellipsize(r.Label, nameW + 1f);
                        ldl.AddText(new Vector2(x0, ty), Theme.U32(p.TextDim), name);
                        var hintX = x0 + ImGui.CalcTextSize(name).X + 8f * S;
                        var hint = Widgets.Ellipsize(blockedText!, lp.X + labelW - 6f * S - hintX);
                        ldl.AddText(new Vector2(hintX, ty), Theme.U32(Theme.Alpha(Theme.Accent, 0.85f)), hint);
                    }
                    else
                    {
                        var text = Widgets.Ellipsize(r.Label + (e.Scalable && (SizeUnits.Pixel || MathF.Abs(e.Scale - 1f) > 0.005f) ? "  " + SizeUnits.Format(e.Scale, e.W, e.H) : ""), labelW - 12f * S);
                        ldl.AddText(new Vector2(lp.X + 6f * S, ty), Theme.U32(on && !hiddenHere ? p.Text : p.TextDim), text);
                    }
                    ImGui.PopStyleColor(4);

                    ImGui.SameLine(0, 2f * S);
                    if (Widgets.IconButton("lk", e.Locked ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen, e.Locked ? "Entsperren" : "Sperren", true, e.Locked))
                        LayoutHub.Lock(e, !e.Locked);
                    ImGui.SameLine(0, 2f * S);
                    var isOpen = LayoutHub.PanelTarget == (e.Plugin, e.Id);
                    if (Widgets.IconButton("cfg", FontAwesomeIcon.Cog, e.HasSettings ? (isOpen ? "Einstellungen schließen" : "Einstellungen") : null, e.HasSettings, isOpen))
                    {
                        if (LayoutHub.WindowMode && !focused) LayoutHub.FocusWindow(e.Plugin, e.Id, e.Area);
                        LayoutHub.OpenPanel(isOpen ? "" : e.Plugin, isOpen ? "" : e.Id);
                    }

                    ImGui.PopID();
                }
            }
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    /// <summary>Editor-Einstellungen im Akkordeon: Raster, Einrasten, Blackout, alle sperren/entsperren.</summary>
    private static bool DrawMenuSettings(List<LayoutElementInfo> elements, LayoutSettings s)
    {
        var changed = false;
        var grid = s.ShowGrid;
        if (Widgets.Toggle("Raster##lmgrid", ref grid)) { s.ShowGrid = grid; changed = true; }
        ImGui.SameLine(0, 12f * S);
        if (Widgets.IconButton("##lmminus", FontAwesomeIcon.Minus, Loc.T("Raster feiner"), s.GridSize > 4))
        {
            s.GridSize = Math.Max(4, s.GridSize - 4);
            changed = true;
        }

        ImGui.SameLine(0, 4f * S);
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted($"{s.GridSize} px");
        ImGui.SameLine(0, 4f * S);
        if (Widgets.IconButton("##lmplus", FontAwesomeIcon.Plus, Loc.T("Raster gröber"), s.GridSize < 64))
        {
            s.GridSize = Math.Min(64, s.GridSize + 4);
            changed = true;
        }

        var snap = s.Snap;
        if (Widgets.Toggle("Einrasten##lmsnap", ref snap, "An Bildschirmrändern, der Bildschirmmitte, anderen Elementen und am Raster. Alt gedrückt halten = frei verschieben."))
        {
            s.Snap = snap;
            changed = true;
        }

        // Beispieldaten für alle Komponenten (einzeln im Panel der Komponente)
        var allSamples = LayoutHub.IsSampleKey(LayoutHub.AllSamples);
        if (Widgets.Toggle("Beispieldaten in allen Komponenten##lmsamples", ref allSamples,
                           "Füllt alle Komponenten im Layout-Editor mit Beispielinhalten (z. B. Gruppe, Ziel, Allianzliste), damit du siehst, wie sie später aussehen. Einzeln im Panel einer Komponente."))
            LayoutHub.SetSample(LayoutHub.AllSamples, allSamples);

        var black = s.Blackout;
        if (Widgets.Toggle("Blackout##lmblack", ref black, "Spielbild hinter dem Layout abdunkeln bzw. schwärzen. Elemente, Raster und dieses Menü bleiben sichtbar."))
        {
            s.Blackout = black;
            changed = true;
        }

        if (s.Blackout)
        {
            var a = s.BlackoutAlpha * 100f;
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.T("Deckkraft"));
            ImGui.PopStyleColor();
            ImGui.SameLine(0, 10f * S);
            if (Widgets.SliderBare("lmblackalpha", ref a, 10f, 100f, "%.0f %%", MathF.Max(80f * S, ImGui.GetContentRegionAvail().X)))
            {
                s.BlackoutAlpha = Math.Clamp(a / 100f, 0.1f, 1f);
                changed = true;
            }
        }

        ImGui.Dummy(new Vector2(0, 2f * S));
        var half = (ImGui.GetContentRegionAvail().X - 6f * S) / 2f;
        if (SharedUi.Widgets.Button(Loc.T("Alle sperren") + "##lmlock", new Vector2(half, 0)))
            foreach (var e in elements) if (!e.Locked) LayoutHub.Lock(e, true);
        ImGui.SameLine(0, 6f * S);
        if (SharedUi.Widgets.Button(Loc.T("Alle entsperren") + "##lmunlock", new Vector2(half, 0)))
            foreach (var e in elements) if (e.Locked) LayoutHub.Lock(e, false);
        ImGui.Dummy(new Vector2(0, 2f * S));
        return changed;
    }
}
