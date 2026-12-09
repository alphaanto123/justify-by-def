using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace Simplify.Hud.Journal;

/// <summary>
/// Simplify-Journal: links die Aufträge (laufend bzw. abgeschlossen, nach Abschnitten gruppiert, mit Suche), rechts die Details
/// (Ziel, Beschreibung, Verlauf, Belohnungen) und Aktionen (Auf Karte zeigen → Mapify, Im Original-Journal öffnen).
/// Position, Skalierung und Sperre im Layout-Editor (eigener Bereich „Journal“); Größe per Griff unten rechts oder im Panel.
/// </summary>
public sealed class JournalWindow : Window
{
    public const string ElementId = "simplify.journal";
    public const string Area = "Journal";
    public const string WindowId = "###Simplify_" + ElementId;

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking;

    private (int Colors, int Vars) pushed;
    private bool openedForEditor;
    private int tab; // 0 = laufend, 1 = abgeschlossen
    private string search = "";
    private (ushort Id, bool Leve, bool Done)? selected;
    private (ushort Id, bool Leve)? scrollTo;
    private readonly Dictionary<string, bool> groupOpen = new();
    private Vector2 dragStart;
    private Vector2 posStart;
    private Vector2 sizeStart;
    private bool resizing;
    private bool dragging;
    private bool explicitOpen;
    /// <summary>Beim Öffnen nach vorn holen (z. B. vor die Mapify-Karte).</summary>
    private bool bringToFront;

    public JournalWindow() : base("Journal" + WindowId, BaseFlags)
    {
        RespectCloseHotkey = true;
        DisableWindowSounds = false;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
        IsOpen = false;
    }

    private static Configuration Cfg => Plugin.Configuration;
    private static JournalSettings J => Cfg.Journal;
    private static LayoutEntry Entry => Cfg.Entry(ElementId);
    /// <summary>Grundgröße „Fenster“ (alle Plugins) × Skalierung des Journals.</summary>
    public static float CompScale => Math.Clamp(Entry.Scale, 0.6f, 1.8f) * SizeScopes.Area(SizeScopes.Windows);
    /// <summary>Inhalt (Teil „body“) und Kopfzeile (Teil „header“).</summary>
    public static float Scale => CompScale * SizeScopes.Part(Entry.PartScales, "body");
    public static float HeaderScale => CompScale * SizeScopes.Part(Entry.PartScales, "header");
    /// <summary>Fließtext = Palettenstil „Text“, Überschriften = „Titel“ (nur Palettenschriften).</summary>
    internal static TextFont BodyFont => FontPalette.Get(FontPalette.Text).Font;
    internal static TextFont TitleFont => FontPalette.Get(FontPalette.Title).Font;
    private static Vector4 TitleColor { get { var t = FontPalette.Get(FontPalette.Title); return ColorPalette.Resolve(t.ColorSlot, t.Color); } }
    private static float S => ImGuiHelpers.GlobalScale * Scale;

    /// <summary>Größe in Bildschirmpixeln (aus der Konfiguration, gilt sofort beim Skalieren).</summary>
    public static Vector2 PixelSize => new Vector2(Math.Clamp(J.Width, 620f, 1600f), Math.Clamp(J.Height, 380f, 1200f)) * ImGuiHelpers.GlobalScale * CompScale;

    public static Vector2 PixelPosition
    {
        get
        {
            var p = Entry.Position;
            if (!float.IsNaN(p.X) && !float.IsNaN(p.Y)) return p;
            var vp = ImGui.GetMainViewport();
            return vp.Pos + (vp.Size - PixelSize) / 2f;
        }
    }

    /// <summary>Mit einem bestimmten Auftrag öffnen.</summary>
    public void Open(ushort id, bool leve)
    {
        IsOpen = true;
        JournalData.Refresh(true);
        // Laufend hat Vorrang; nur wirklich abgeschlossene Aufträge im Reiter „Abgeschlossen“ öffnen
        var hit = JournalData.Active.Find(q => q.Id == id && q.IsLeve == leve)
                  ?? JournalData.Active.Find(q => q.Id == id)
                  ?? (leve ? null : JournalData.Active.Find(q => !q.IsLeve && (q.Id & 0xFFFF) == (id & 0xFFFF)));
        var done = hit == null && !leve && FFXIVClientStructs.FFXIV.Client.Game.QuestManager.IsQuestComplete(id);
        if (hit != null)
        {
            id = hit.Id;
            leve = hit.IsLeve;
        }

        Plugin.Log.Information($"[Simplify] Journal für Auftrag {id} ({(leve ? "Freibrief" : "Auftrag")}): {(hit != null ? "laufend" : done ? "abgeschlossen" : "nicht gefunden")}");
        tab = done ? 1 : 0;
        selected = (id, leve, done);
        scrollTo = (id, leve);
        search = "";
        explicitOpen = true;
        bringToFront = true;
    }

    public override void OnOpen()
    {
        bringToFront = !openedForEditor;
        JournalData.Refresh(true);
        if (explicitOpen)
        {
            explicitOpen = false;
            return;
        }

        if (!J.RememberSelection || selected == null || SelectedQuest() == null)
        {
            var msq = JournalData.Active.FirstOrDefault(q => q.IsMsq) ?? JournalData.Active.FirstOrDefault();
            if (msq != null)
            {
                tab = 0;
                selected = (msq.Id, msq.IsLeve, false);
                scrollTo = (msq.Id, msq.IsLeve);
            }
        }
    }

    public override void PreOpenCheck()
    {
        // Im Layout-Editor (Bereich „Journal“) als Vorschau zeigen, danach wieder schließen
        var editing = LayoutHub.IsEditingElement(ElementId) && Cfg.Enabled && JournalSettings.Active;
        if (editing && !IsOpen)
        {
            IsOpen = true;
            openedForEditor = true;
        }
        else if (!editing && openedForEditor)
        {
            IsOpen = false;
            openedForEditor = false;
        }
    }

    public override bool DrawConditions()
    {
        if (!Cfg.Enabled || !JournalSettings.Active) return false;
        if (LayoutHub.IsHiddenInEditor(ElementId)) return false;
        if (Plugin.ObjectTable.LocalPlayer == null) return false;
        return !LayoutHub.Active || LayoutHub.IsEditingElement(ElementId);
    }

    public override void PreDraw()
    {
        var editor = LayoutHub.Active;
        Flags = BaseFlags | (editor ? ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing : ImGuiWindowFlags.None);
        Position = PixelPosition;
        PositionCondition = ImGuiCond.Always;
        Size = PixelSize / ImGuiHelpers.GlobalScale; // Dalamud rechnet Size mit GlobalScale
        SizeCondition = ImGuiCond.Always;
        if (bringToFront && !editor) ImGui.SetNextWindowFocus();
        bringToFront = false;
        colorDepth = ColorLevels.Enter(ElementId, true);
        pushed = Theme.Push(Vector2.Zero, ColorScopes.Gradient != null ? 0f : Math.Clamp(J.Opacity, 0.4f, 1f));
    }

    private int colorDepth = -1;

    public override void PostDraw()
    {
        Theme.Pop(pushed);
        ColorScopes.Exit(colorDepth);
        colorDepth = -1;
    }


    public override void Draw()
    {
        var s = S;
        var p = Theme.P;
        // Nur Palettenschriften (Spielschrift in exakter Größe), nichts per FontScale hochrechnen
        ImGui.SetWindowFontScale(1f);
        using var bodyFont = TextRenderer.PushUi(Scale, BodyFont);
        var origin = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var dl = ImGui.GetWindowDrawList();
        var editor = LayoutHub.Active;
        if (ColorScopes.Gradient is { } cg) Gradient.WindowBackground(cg, Math.Clamp(J.Opacity, 0.4f, 1f));
        JournalData.Refresh();
        QuestData.Refresh();

        // ---- Kopfzeile ----
        var hs = ImGuiHelpers.GlobalScale * HeaderScale;
        var headerH = 56f * hs;
        using (ColorLevels.Part(ElementId, "header", origin, origin + new Vector2(size.X, headerH), Math.Clamp(J.Opacity, 0.4f, 1f), 12f * ImGuiHelpers.GlobalScale,
                                 ImDrawFlags.RoundCornersTop))
        {
            var hp = Theme.P;
            if (ColorLevels.PartOf(ElementId, "header")?.Gradient is not { Enabled: true })
                dl.AddRectFilled(origin, origin + new Vector2(size.X, headerH), Theme.U32(Theme.Alpha(hp.Sidebar, 0.9f)), 12f * ImGuiHelpers.GlobalScale,
                                 ImDrawFlags.RoundCornersTop);
            dl.AddLine(origin + new Vector2(0, headerH), origin + new Vector2(size.X, headerH), Theme.U32(hp.Border));
            // Kopfzeile mit eigener Größe (Teil „header“): Schrift relativ zum Inhalt umrechnen
            using (TextRenderer.PushUi(HeaderScale / MathF.Max(0.01f, Scale), BodyFont))
                DrawHeader(dl, origin, size, headerH, hs);
        }

        // Ziehen an freien Stellen der Kopfzeile (nicht im Editor, dort zieht das Overlay)
        var mouse = ImGui.GetMousePos();
        if (!editor && !Entry.Locked && !dragging && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsAnyItemHovered() &&
            ImGui.IsWindowHovered() && mouse.Y < origin.Y + headerH)
        {
            dragging = true;
            dragStart = mouse;
            posStart = PixelPosition;
        }

        if (dragging)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                Entry.Position = posStart + mouse - dragStart;
            else
            {
                dragging = false;
                Cfg.Save();
            }
        }

        // ---- Inhalt ----
        var bodyTop = origin.Y + headerH;
        var listW = Math.Clamp(J.ListWidth * s, 180f * s, size.X - 300f * s);
        var bodyH = size.Y - headerH;
        ImGui.SetCursorScreenPos(new Vector2(origin.X, bodyTop));
        using (ColorLevels.Part(ElementId, "list", new Vector2(origin.X, bodyTop), new Vector2(origin.X + listW, origin.Y + size.Y), Math.Clamp(J.Opacity, 0.4f, 1f),
                                 12f * ImGuiHelpers.GlobalScale, ImDrawFlags.RoundCornersBottomLeft))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f) * s))
        using (var child = ImRaii.Child("##jrlist", new Vector2(listW, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success)
            {
                DrawList(s, editor);
            }
        }

        dl.AddRectFilled(new Vector2(origin.X + listW, bodyTop), new Vector2(origin.X + listW + 1f, origin.Y + size.Y), Theme.U32(p.Border));
        ImGui.SetCursorScreenPos(new Vector2(origin.X + listW + 1f, bodyTop));
        using (ColorLevels.Part(ElementId, "body", new Vector2(origin.X + listW + 1f, bodyTop), origin + size, Math.Clamp(J.Opacity, 0.4f, 1f),
                                 12f * ImGuiHelpers.GlobalScale, ImDrawFlags.RoundCornersBottomRight))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(22f, 16f) * s))
        using (var child = ImRaii.Child("##jrdetail", new Vector2(size.X - listW - 1f, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success)
            {
                DrawDetail(s, editor);
            }
        }

        // ---- Größe ändern (Griff unten rechts) ----
        if (!editor) DrawResizeGrip(dl, origin, size, s);
    }

    /// <summary>
    /// Journal eingebettet in ein Hauptmenü-Fenster (Kategorie „Spielinhalte“, Befehl „Archiv“): Werkzeugzeile mit Reitern und
    /// Suche, darunter Liste und Details wie im eigenen Fenster. Ohne Kopfzeile, Ziehen und Größengriff.
    /// </summary>
    public void DrawEmbedded(Vector2 size, float s, bool editor)
    {
        using var bodyFont = TextRenderer.PushUi(Scale, BodyFont);
        var p = Theme.P;
        var start = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        JournalData.Refresh();
        QuestData.Refresh();

        var fh = ImGui.GetFrameHeight();
        var pad = Spacing.Lg * s;
        var barY = start.Y + Spacing.Md * s;
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, barY));
        var tabs = new[] { $"{SharedUi.Loc.T("Laufend")} ({JournalData.Active.Count})", SharedUi.Loc.T("Abgeschlossen") };
        var t = tab;
        using (ImRaii.PushId("jrembtabs"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f * s, 0));
            for (var i = 0; i < tabs.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (Chip(tabs[i], t == i, s) && !editor) t = i;
            }

            ImGui.PopStyleVar();
        }

        if (t != tab)
        {
            tab = t;
            groupOpen.Clear();
        }

        var tabsEnd = ImGui.GetItemRectMax().X;
        var hiddenCount = JournalData.Active.Count(q => q.Hidden);
        if (tab == 0 && hiddenCount > 0)
        {
            ImGui.SetCursorScreenPos(new Vector2(tabsEnd + 8f * s, barY));
            if (Widgets.IconButton("##jrembhidden", J.ShowHidden ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                                   string.Format(SharedUi.Loc.T(J.ShowHidden ? "Ausgeblendete Aufträge verbergen ({0})" : "Ausgeblendete Aufträge zeigen ({0})"), hiddenCount),
                                   active: J.ShowHidden, size: fh) && !editor)
            {
                J.ShowHidden = !J.ShowHidden;
                Cfg.Save();
            }

            tabsEnd = ImGui.GetItemRectMax().X;
        }

        var right = start.X + size.X - pad;
        var searchW = MathF.Min(240f * s, right - (tabsEnd + 16f * s));
        if (searchW > 80f * s)
        {
            ImGui.SetCursorScreenPos(new Vector2(right - searchW, barY));
            ImGui.SetNextItemWidth(searchW);
            SharedUi.Widgets.InputHint("##jrembsearch", SharedUi.Loc.T("Suchen …"), ref search, 64);
        }

        var top = barY + fh + Spacing.Md * s;
        dl.AddLine(new Vector2(start.X, top - 1f), new Vector2(start.X + size.X, top - 1f), Theme.U32(p.Border));
        var bodyH = start.Y + size.Y - top;
        var listW = Math.Clamp(J.ListWidth * s, 180f * s, MathF.Max(180f * s, size.X - 300f * s));
        ImGui.SetCursorScreenPos(new Vector2(start.X, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f) * s))
        using (var child = ImRaii.Child("##jremblist", new Vector2(listW, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawList(s, editor);
        }

        dl.AddRectFilled(new Vector2(start.X + listW, top), new Vector2(start.X + listW + 1f, top + bodyH), Theme.U32(p.Border));
        ImGui.SetCursorScreenPos(new Vector2(start.X + listW + 1f, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(22f, 16f) * s))
        using (var child = ImRaii.Child("##jrembdetail", new Vector2(size.X - listW - 1f, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawDetail(s, editor);
        }
    }

    /// <summary>Für den Überblick: laufende Aufträge.</summary>
    public static int ActiveCount
    {
        get
        {
            JournalData.Refresh();
            return JournalData.Active.Count(q => !q.Hidden);
        }
    }

    /// <summary>Suchtext (übergreifende Suche der Hauptmenü-Fenster).</summary>
    public string Query { get => search; set => search = value; }

    public int CountMatches() => Filtered().Count();

    private void DrawHeader(ImDrawListPtr dl, Vector2 origin, Vector2 size, float headerH, float s)
    {
        var p = Theme.P;
        var mid = origin.Y + headerH / 2f;

        // Symbol + Titel
        var r = 14f * s;
        var c = new Vector2(origin.X + 18f * s + r, mid);
        dl.AddCircleFilled(c, r, Theme.U32(Theme.Alpha(Theme.Accent, 0.22f)), 32);
        Spacing.Icon(dl, c, FontAwesomeIcon.Book, Theme.U32(Theme.Accent), HeaderScale);

        // Titel im Palettenstil „Titel“
        var title = SharedUi.Loc.T("Journal");
        Vector2 ts;
        using (TextRenderer.PushUi(1.3f, TitleFont))
        {
            ts = ImGui.CalcTextSize(title);
            dl.AddText(new Vector2(c.X + r + 10f * s, mid - ts.Y / 2f), Theme.U32(TitleColor), title);
        }
        var x = c.X + r + 10f * s + ts.X + 22f * s;

        // Reiter
        var fh = ImGui.GetFrameHeight();
        ImGui.SetCursorScreenPos(new Vector2(x, mid - fh / 2f));
        var active = JournalData.Active.Count;
        var tabs = new[] { $"{SharedUi.Loc.T("Laufend")} ({active})", SharedUi.Loc.T("Abgeschlossen") };
        var t = tab;
        using (ImRaii.PushId("jrtabs"))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f * s, 0));
            for (var i = 0; i < tabs.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (Chip(tabs[i], t == i, s)) t = i;
            }

            ImGui.PopStyleVar();
        }

        if (t != tab)
        {
            tab = t;
            groupOpen.Clear();
        }

        var tabsEnd = ImGui.GetItemRectMax().X;
        // Ausgeblendete Aufträge zeigen (nur „Laufend“)
        var hiddenCount = JournalData.Active.Count(q => q.Hidden);
        if (tab == 0 && hiddenCount > 0)
        {
            ImGui.SetCursorScreenPos(new Vector2(tabsEnd + 8f * s, mid - fh / 2f));
            if (Widgets.IconButton("##jrshowhidden", J.ShowHidden ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                                   string.Format(SharedUi.Loc.T(J.ShowHidden ? "Ausgeblendete Aufträge verbergen ({0})" : "Ausgeblendete Aufträge zeigen ({0})"), hiddenCount),
                                   active: J.ShowHidden, size: fh))
            {
                J.ShowHidden = !J.ShowHidden;
                Cfg.Save();
            }

            tabsEnd = ImGui.GetItemRectMax().X;
        }

        // Rechts: Knöpfe
        var bs = 30f * s;
        var bx = origin.X + size.X - 14f * s - bs;
        ImGui.SetCursorScreenPos(new Vector2(bx, mid - bs / 2f));
        if (Widgets.IconButton("##jrclose", FontAwesomeIcon.Times, SharedUi.Loc.T("Schließen (Esc)"), size: bs)) IsOpen = false;
        bx -= bs + 6f * s;
        ImGui.SetCursorScreenPos(new Vector2(bx, mid - bs / 2f));
        if (Widgets.EditorButton("##jreditor", SharedUi.Loc.T("Im Layout-Editor anpassen: Position, Größe und Einstellungen des Journals"), bs))
            LayoutHub.Configure(ElementId);
        bx -= bs + 6f * s;
        ImGui.SetCursorScreenPos(new Vector2(bx, mid - bs / 2f));
        if (Widgets.IconButton("##jrorig", FontAwesomeIcon.ExternalLinkAlt,
                               SharedUi.Loc.T("Original-Journal öffnen (dort: verfolgen, abbrechen, Gegenstände übergeben)"), size: bs))
        {
            JournalNative.AllowOriginalOnce();
            unsafe
            {
                var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentQuestJournal.Instance();
                if (agent != null) agent->Show();
            }
        }

        // Suche (füllt den Platz zwischen Reitern und Knöpfen)
        var searchW = MathF.Min(260f * s, bx - 12f * s - (tabsEnd + 16f * s));
        if (searchW > 80f * s)
        {
            ImGui.SetCursorScreenPos(new Vector2(bx - 12f * s - searchW, mid - fh / 2f));
            ImGui.SetNextItemWidth(searchW);
            SharedUi.Widgets.InputHint("##jrsearch", SharedUi.Loc.T("Suchen …"), ref search, 64);
        }
    }

    /// <summary>Reiter-Chip (wie Widgets.Segmented, aber in einer Zeile mit eigener Skalierung).</summary>
    private static bool Chip(string label, bool selected, float s)
    {
        var p = Theme.P;
        var h = ImGui.GetFrameHeight();
        var w = ImGui.CalcTextSize(label).X + 24f * s;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(label, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var bg = selected ? Theme.Accent : hovered ? p.SurfaceActive : p.SurfaceHover;
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(bg), h / 2f);
        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + (new Vector2(w, h) - ts) / 2f, Theme.U32(selected ? Theme.OnAccent : p.Text), label);
        return clicked;
    }

    // ------------------------------------------------------------------ Liste

    private IEnumerable<JournalQuest> Filtered()
    {
        IEnumerable<JournalQuest> src = tab == 0 ? JournalData.Active : JournalData.Completed;
        if (tab == 0 && !J.ShowHidden) src = src.Where(e => !e.Hidden);
        var q = search.Trim().ToLowerInvariant();
        return q.Length == 0 ? src : src.Where(e => e.NameLower.Contains(q) || e.Genre.ToLowerInvariant().Contains(q));
    }

    private void DrawList(float s, bool editor)
    {
        var p = Theme.P;
        var items = Filtered().ToList();
        if (items.Count == 0)
        {
            ImGui.Dummy(new Vector2(0, 12f * s));
            ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(SharedUi.Loc.T(search.Length > 0 ? "Keine Treffer." : tab == 0 ? "Keine laufenden Aufträge." : "Noch keine abgeschlossenen Aufträge."));
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            return;
        }

        // Laufend: nach Abschnitt, abgeschlossen: nach Kategorie (einklappbar; bei Suche alles offen)
        var searching = search.Trim().Length > 0;
        var counts = new Dictionary<string, int>();
        foreach (var e in items) counts[GroupKey(e)] = counts.GetValueOrDefault(GroupKey(e)) + 1;
        string? group = null;
        var open = true;
        foreach (var e in items)
        {
            var g = GroupKey(e);
            if (g != group)
            {
                group = g;
                open = tab == 0 || searching || GroupOpen(g, e);
                if (!GroupHeader(g, open, tab == 1 && !searching, s, counts[g]))
                    continue;
                open = tab == 0 || searching || groupOpen[g];
            }

            if (!open) continue;
            DrawRow(e, s, editor);
        }
    }

    private string GroupKey(JournalQuest e) =>
        tab == 0 ? (e.IsMsq ? SharedUi.Loc.T("Hauptszenario") : e.Section) : (e.Category.Length > 0 ? e.Category : e.Section);

    private bool GroupOpen(string g, JournalQuest first)
    {
        if (!groupOpen.TryGetValue(g, out var o))
        {
            // Gruppe des ausgewählten Auftrags aufklappen
            o = selected is { } sel && Filtered().Any(x => GroupKey(x) == g && x.Id == sel.Id && x.IsLeve == sel.Leve);
            groupOpen[g] = o;
        }

        return o;
    }

    /// <summary>Gruppenkopf; gibt true zurück, wenn er gezeichnet wurde (immer).</summary>
    private bool GroupHeader(string label, bool open, bool collapsible, float s, int count)
    {
        var p = Theme.P;
        ImGui.Dummy(new Vector2(0, 4f * s));
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetTextLineHeight() + 6f * s;
        var dl = ImGui.GetWindowDrawList();
        if (collapsible)
        {
            if (ImGui.InvisibleButton("##grp" + label, new Vector2(w, h))) groupOpen[label] = !open;
            if (ImGui.IsItemHovered()) dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(p.SurfaceHover, 0.6f)), 6f * s);
            Spacing.Icon(dl, pos + new Vector2(10f * s, h / 2f), open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight,
                         Theme.U32(p.TextDim), Scale * 0.75f);
        }
        else
        {
            ImGui.Dummy(new Vector2(w, h));
        }

        var x = pos.X + (collapsible ? 20f * s : 4f * s);
        var text = Widgets.Ellipsize(label.ToUpperInvariant(), w - (x - pos.X) - 40f * s);
        dl.AddText(new Vector2(x, pos.Y + 3f * s), Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), text);
        var cnt = count.ToString();
        var cs = ImGui.CalcTextSize(cnt);
        dl.AddText(new Vector2(pos.X + w - cs.X - 6f * s, pos.Y + 3f * s), Theme.U32(p.TextDim), cnt);
        return true;
    }

    private void DrawRow(JournalQuest e, float s, bool editor)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var w = ImGui.GetContentRegionAvail().X;
        var h = lineH * 2f + 12f * s;
        var pos = ImGui.GetCursorScreenPos();
        var isSel = selected is { } sel && sel.Id == e.Id && sel.Leve == e.IsLeve && sel.Done == e.Completed;

        if (scrollTo is { } st && st.Id == e.Id && st.Leve == e.IsLeve)
        {
            ImGui.SetScrollHereY(0.3f);
            scrollTo = null;
        }

        var clicked = ImGui.InvisibleButton($"##row{e.Id}_{e.IsLeve}_{e.Completed}", new Vector2(w, h));
        var hovered = ImGui.IsItemHovered() && !editor;
        if (clicked && !editor) selected = (e.Id, e.IsLeve, e.Completed);
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            JournalData.ShowOnMap(e, JournalData.Detail(e));
        if (ImGui.IsItemClicked(ImGuiMouseButton.Middle) && !editor && !e.Completed)
            Mapify.Map.MapPin.ToggleQuest(e.Id, e.IsLeve, e.Name);
        if (hovered && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId) && !e.Completed && ImGui.GetMousePos().X <= pos.X + w - 20f * s)
            Widgets.Tooltip(SharedUi.Loc.T("Mittelklick: hervorheben"));
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right) && !editor)
        {
            selected = (e.Id, e.IsLeve, e.Completed);
            ImGui.OpenPopup("##jrctx");
        }

        var msqCol = MsqColor;
        var highlight = e.IsMsq && J.HighlightMsq;
        if (isSel)
        {
            dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(highlight ? msqCol : Theme.Accent, 0.18f)), 8f * s);
            dl.AddRectFilled(pos + new Vector2(0, 8f * s), pos + new Vector2(3f * s, h - 8f * s), Theme.U32(highlight ? msqCol : Theme.Accent), 2f * s);
        }
        else if (hovered)
            dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(p.SurfaceHover), 8f * s);
        if (!e.Completed && Mapify.Map.MapPin.IsQuestPinned(e.Id, e.IsLeve))
            Mapify.Map.MapRenderer.DrawFocusRect(dl, pos, pos + new Vector2(w, h), 8f * s);

        // Symbol der Kategorie
        var iconS = 30f * s;
        var ip = pos + new Vector2(10f * s, (h - iconS) / 2f);
        if (e.GenreIcon != 0)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(e.GenreIcon));
            dl.AddImage(wrap.Handle, ip, ip + new Vector2(iconS), Vector2.Zero, Vector2.One,
                        e.Completed ? Theme.U32(new Vector4(1, 1, 1, 0.6f)) : 0xFFFFFFFF);
        }
        else
            dl.AddCircleFilled(ip + new Vector2(iconS / 2f), iconS / 3f, Theme.U32(p.SurfaceActive));

        var tx = ip.X + iconS + 10f * s;
        var right = pos.X + w - 10f * s;
        var trackedW = e.Tracked || (e.Hidden && !e.Completed) ? 18f * s : 0f;
        var nameCol = highlight ? msqCol : e.Completed ? Theme.Mix(p.TextDim, p.Text, 0.5f) : p.Text;
        if (e.Hidden && !e.Completed) nameCol = Theme.Alpha(nameCol, 0.45f);
        var name = Widgets.Ellipsize(e.Name, right - tx - trackedW);
        dl.AddText(new Vector2(tx, pos.Y + 6f * s), Theme.U32(nameCol), name);
        var sub = string.Join(" · ", new[] { e.Genre, e.Level > 0 ? $"{SharedUi.Loc.T("St.")} {e.Level}" : "" }.Where(x => x.Length > 0));
        dl.AddText(new Vector2(tx, pos.Y + 6f * s + lineH), Theme.U32(p.TextDim), Widgets.Ellipsize(sub, right - tx));

        if (e.Hidden && !e.Completed)
        {
            Spacing.Icon(dl, new Vector2(right - 9f * s, pos.Y + 6f * s + lineH / 2f), FontAwesomeIcon.EyeSlash, Theme.U32(p.TextDim), Scale * 0.8f);

            if (hovered && ImGui.GetMousePos().X > right - 20f * s) Widgets.Tooltip(SharedUi.Loc.T("Ausgeblendet"));
        }
        else if (e.Tracked)
        {
            Spacing.Icon(dl, new Vector2(right - 9f * s, pos.Y + 6f * s + lineH / 2f), FontAwesomeIcon.Eye, Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), Scale * 0.8f);

            if (hovered && ImGui.GetMousePos().X > right - 20f * s) Widgets.Tooltip(SharedUi.Loc.T("In der Auftragsliste verfolgt"));
        }

        if (isSel) DrawContextMenu(e);
        ImGui.Dummy(new Vector2(0, 2f * s));
    }

    private void DrawContextMenu(JournalQuest e)
    {
        using var popup = ImRaii.Popup("##jrctx");
        if (!popup.Success) return;
        var d = JournalData.Detail(e);
        if (!JournalData.HasMap(d)) ImGui.BeginDisabled();
        if (ImGui.Selectable(SharedUi.Loc.T("Auf Karte zeigen"))) JournalData.ShowOnMap(e, d);
        if (!JournalData.HasMap(d)) ImGui.EndDisabled();
        if (!e.Completed && !e.GameHidden && ImGui.Selectable(SharedUi.Loc.T(e.Hidden ? "Einblenden" : "Ausblenden"))) ToggleHidden(e);
        if (!e.Completed && ImGui.Selectable(SharedUi.Loc.T(Mapify.Map.MapPin.IsQuestPinned(e.Id, e.IsLeve) ? "Hervorhebung aufheben" : "Hervorheben")))
            Mapify.Map.MapPin.ToggleQuest(e.Id, e.IsLeve, e.Name);
        if (ImGui.Selectable(SharedUi.Loc.T("Im Original-Journal öffnen"))) JournalData.OpenInOriginal(e);
    }

    private static void ToggleHidden(JournalQuest e)
    {
        var set = J.HiddenQuests;
        if (!set.Remove(e.Key)) set.Add(e.Key);
        Cfg.Save();
        JournalUi.MarkHiddenChanged(); // Auftragsliste sofort aktualisieren
    }

    private static Vector4 MsqColor => ColorPalette.Resolve(ColorPalette.Msq, new Vector4(0.93f, 0.76f, 0.36f, 1f)) with { W = 1f };

    // ------------------------------------------------------------------ Details

    private JournalQuest? SelectedQuest()
    {
        if (selected is not { } sel) return null;
        var src = sel.Done ? JournalData.Completed : JournalData.Active;
        return src.Find(q => q.Id == sel.Id && q.IsLeve == sel.Leve);
    }

    private void DrawDetail(float s, bool editor)
    {
        var p = Theme.P;
        var e = SelectedQuest();
        if (e == null)
        {
            var avail = ImGui.GetContentRegionAvail();
            var msg = SharedUi.Loc.T("Wähle links einen Auftrag aus.");
            var ms = ImGui.CalcTextSize(msg);
            ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2((avail.X - ms.X) / 2f, avail.Y * 0.4f));
            ImGui.TextColored(p.TextDim, msg);
            return;
        }

        var d = JournalData.Detail(e);
        var highlight = e.IsMsq && J.HighlightMsq;

        // Titel
        using (TextRenderer.PushUi(1.35f, TitleFont))
        {
            ImGui.PushTextWrapPos(0f);
            ImGui.PushStyleColor(ImGuiCol.Text, highlight ? MsqColor : TitleColor);
            ImGui.TextUnformatted(e.Name);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }

        // Merkmale als Plaketten
        var tags = new List<(string Text, Vector4? Color)>();
        if (e.Genre.Length > 0) tags.Add((e.Genre, null));
        if (e.Level > 0) tags.Add(($"{SharedUi.Loc.T("St.")} {e.Level}", null));
        if (d.Location.Length > 0) tags.Add((d.Location, null));
        if (e.Tracked) tags.Add((SharedUi.Loc.T("Verfolgt"), Theme.Accent));
        if (e.Hidden && !e.Completed) tags.Add((SharedUi.Loc.T(e.GameHidden ? "Im Spiel ausgeblendet" : "Ausgeblendet"), null));
        if (e.Completed) tags.Add((SharedUi.Loc.T("Abgeschlossen"), new Vector4(0.45f, 0.82f, 0.55f, 1f)));
        DrawTags(tags, s);

        // Aktionen
        ImGui.Dummy(new Vector2(0, 4f * s));
        // Freibriefe beginnt das Spiel nur im Original-Journal (keine sichere eigene Funktion): dorthin springen
        if (e.IsLeve && !e.Completed)
        {
            if (editor) ImGui.BeginDisabled();
            if (Widgets.AccentButton(SharedUi.Loc.T("Freibrief beginnen") + "##jrleve")) JournalData.OpenInOriginal(e);
            if (editor) ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                Widgets.Tooltip(SharedUi.Loc.T("Öffnet diesen Freibrief im Original-Journal. Dort „Beginnen“ drücken (Kampf- und Sammel-Freibriefe). Handwerks-Freibriefe gibst du beim Auftraggeber ab."));
            ImGui.SameLine(0, 8f * s);
        }

        var hasMap = JournalData.HasMap(d);
        if (!hasMap || editor) ImGui.BeginDisabled();
        if (Widgets.AccentButton(SharedUi.Loc.T("Auf Karte zeigen") + "##jrmap")) JournalData.ShowOnMap(e, d);
        if (!hasMap || editor) ImGui.EndDisabled();
        if (!hasMap && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Widgets.Tooltip(SharedUi.Loc.T("Für diesen Auftrag ist kein Ort bekannt."));
        ImGui.SameLine(0, 8f * s);
        if (editor) ImGui.BeginDisabled();
        if (!e.Completed && !e.GameHidden)
        {
            if (SharedUi.Widgets.Button(SharedUi.Loc.T(e.Hidden ? "Einblenden" : "Ausblenden") + "##jrhide")) ToggleHidden(e);
            if (ImGui.IsItemHovered()) Widgets.Tooltip(SharedUi.Loc.T("Blendet den Auftrag in der Liste dieses Journals aus. Über das Augensymbol oben kannst du ausgeblendete Aufträge wieder anzeigen."));
            ImGui.SameLine(0, 8f * s);
        }

        if (SharedUi.Widgets.Button(SharedUi.Loc.T("Im Original-Journal öffnen") + "##jrorig2")) JournalData.OpenInOriginal(e);
        if (editor) ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) Widgets.Tooltip(SharedUi.Loc.T("Dort kannst du den Auftrag verfolgen, abbrechen oder Gegenstände übergeben."));

        // Aktuelles Ziel
        if (!e.Completed)
        {
            Heading(FontAwesomeIcon.MapMarkerAlt, "Aktuelles Ziel", s);
            if (d.Steps.Count == 0)
                Dim("Das Ziel steht im Original-Journal bzw. in der Auftragsliste, sobald du den Auftrag verfolgst.");
            foreach (var step in d.Steps) DrawStep(step, s);
        }

        // Beschreibung
        if (d.Description.Length > 0)
        {
            Heading(FontAwesomeIcon.AlignLeft, "Beschreibung", s);
            Wrapped(d.Description, p.Text);
        }

        // Verlauf
        if (J.ShowLog && d.Log.Count > 0)
        {
            Heading(FontAwesomeIcon.History, "Verlauf", s);
            for (var i = 0; i < d.Log.Count; i++)
            {
                var last = i == d.Log.Count - 1 && !e.Completed;
                DrawLogEntry(d.Log[i], last, s);
            }
        }

        // Belohnungen
        if (d.Gil > 0 || d.Rewards.Count > 0)
        {
            Heading(FontAwesomeIcon.Gift, "Belohnungen", s);
            if (d.Gil > 0) DrawReward(0, 65002, $"{d.Gil:N0} {SharedUi.Loc.T("Gil")}", 0, s);
            foreach (var r in d.Rewards.Where(r => !r.Optional)) DrawReward(r.ItemId, r.Icon, r.Name, r.Count, s);
            var optional = d.Rewards.Where(r => r.Optional).ToList();
            if (optional.Count > 0)
            {
                ImGui.Dummy(new Vector2(0, 2f * s));
                Dim("Zur Auswahl (eine davon):");
                foreach (var r in optional) DrawReward(r.ItemId, r.Icon, r.Name, r.Count, s);
            }
        }

        ImGui.Dummy(new Vector2(0, 12f * s));
    }

    private static void DrawTags(List<(string Text, Vector4? Color)> tags, float s)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var x0 = ImGui.GetCursorScreenPos().X;
        var right = x0 + ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetTextLineHeight() + 6f * s;
        var first = true;
        foreach (var (text, color) in tags)
        {
            var w = ImGui.CalcTextSize(text).X + 16f * s;
            if (!first)
            {
                ImGui.SameLine(0, 6f * s);
                if (ImGui.GetCursorScreenPos().X + w > right) ImGui.NewLine();
            }

            first = false;
            var pos = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(w, h));
            var c = color ?? p.TextDim;
            dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(color is { } cc ? Theme.Alpha(cc, 0.16f) : p.Surface), h / 2f);
            dl.AddText(pos + new Vector2(8f * s, 3f * s), Theme.U32(color ?? Theme.Mix(p.TextDim, p.Text, 0.5f)), text);
        }
    }

    private static void Heading(FontAwesomeIcon icon, string title, float s)
    {
        ImGui.Dummy(new Vector2(0, 10f * s));
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var lineH = ImGui.GetTextLineHeight();
        Spacing.Icon(dl, pos + new Vector2(8f * s, lineH / 2f), icon, Theme.U32(Theme.Accent), Scale * 0.8f);

        var text = SharedUi.Loc.T(title).ToUpperInvariant();
        dl.AddText(pos + new Vector2(24f * s, 0), Theme.U32(Theme.Accent), text);
        var tw = ImGui.CalcTextSize(text).X;
        var right = pos.X + ImGui.GetContentRegionAvail().X;
        dl.AddLine(new Vector2(pos.X + 24f * s + tw + 10f * s, pos.Y + lineH / 2f), new Vector2(right, pos.Y + lineH / 2f),
                   Theme.U32(Theme.Alpha(Theme.P.Border, 0.9f)));
        ImGui.Dummy(new Vector2(0, lineH + 4f * s));
    }

    private static void DrawStep(QuestStep step, float s)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var lineH = ImGui.GetTextLineHeight();
        var w = ImGui.GetContentRegionAvail().X;
        var progW = step.Progress.Length > 0 ? ImGui.CalcTextSize(step.Progress).X + 12f * s : 0f;
        var tx = 26f * s;
        var lines = Widgets.WrapLines(step.Text, w - tx - progW);
        var c = pos + new Vector2(9f * s, lineH / 2f);
        if (step.Done)
        {
            dl.AddCircleFilled(c, 7f * s, Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), 20);
            var ck = Theme.U32(Theme.OnAccent);
            dl.AddLine(c + new Vector2(-3.5f, 0) * s, c + new Vector2(-1f, 2.8f) * s, ck, 1.6f * s);
            dl.AddLine(c + new Vector2(-1f, 2.8f) * s, c + new Vector2(3.6f, -2.6f) * s, ck, 1.6f * s);
        }
        else
        {
            dl.AddCircle(c, 6.5f * s, Theme.U32(Theme.Accent), 20, 1.6f * s);
        }

        var col = step.Done ? p.TextDim : p.Text;
        var y = pos.Y;
        foreach (var l in lines)
        {
            dl.AddText(new Vector2(pos.X + tx, y), Theme.U32(col), l);
            y += lineH;
        }

        if (progW > 0)
            dl.AddText(new Vector2(pos.X + w - progW + 12f * s, pos.Y), Theme.U32(step.Done ? p.TextDim : Theme.Accent), step.Progress);
        ImGui.Dummy(new Vector2(w, MathF.Max(1, lines.Count) * lineH + 6f * s));
    }

    private static void DrawLogEntry(string text, bool current, float s)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var lineH = ImGui.GetTextLineHeight();
        var w = ImGui.GetContentRegionAvail().X;
        var tx = 18f * s;
        var lines = new List<string>();
        foreach (var para in text.Split('\n')) lines.AddRange(Widgets.WrapLines(para, w - tx));
        var h = MathF.Max(1, lines.Count) * lineH;
        dl.AddRectFilled(pos + new Vector2(4f * s, 2f * s), pos + new Vector2(6.5f * s, h - 2f * s),
                         Theme.U32(current ? Theme.Accent : Theme.Alpha(p.Border, 1f)), 1.5f * s);
        var y = pos.Y;
        foreach (var l in lines)
        {
            dl.AddText(new Vector2(pos.X + tx, y), Theme.U32(current ? p.Text : Theme.Mix(p.TextDim, p.Text, 0.35f)), l);
            y += lineH;
        }

        ImGui.Dummy(new Vector2(w, h + 8f * s));
    }

    private static void DrawReward(uint itemId, uint icon, string name, int count, float s)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var iconS = 32f * s;
        var w = ImGui.GetContentRegionAvail().X;
        // Überfahren = Gegenstandsinfo, Klick = als Fenster anheften
        var hovered = false;
        if (itemId != 0 && !LayoutHub.Active)
        {
            if (ImGui.InvisibleButton($"##rw{itemId}_{name}", new Vector2(w, iconS + 8f * s))) JournalItems.Pin(itemId);
            hovered = ImGui.IsItemHovered();
            ImGui.SetCursorScreenPos(pos);
        }

        dl.AddRectFilled(pos, pos + new Vector2(w, iconS + 8f * s), Theme.U32(hovered ? p.SurfaceHover : Theme.Alpha(p.Surface, 0.7f)), 8f * s);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            JournalItems.Tooltip(itemId, Scale);
        }
        if (icon != 0)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(icon));
            dl.AddImageRounded(wrap.Handle, pos + new Vector2(4f * s), pos + new Vector2(4f * s + iconS), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 5f * s);
        }

        var lineH = ImGui.GetTextLineHeight();
        var tx = pos.X + iconS + 16f * s;
        var cnt = count > 1 ? $"× {count}" : "";
        var cw = cnt.Length > 0 ? ImGui.CalcTextSize(cnt).X + 12f * s : 0f;
        dl.AddText(new Vector2(tx, pos.Y + (iconS + 8f * s - lineH) / 2f), Theme.U32(p.Text), Widgets.Ellipsize(name, pos.X + w - tx - cw - 8f * s));
        if (cw > 0)
            dl.AddText(new Vector2(pos.X + w - cw, pos.Y + (iconS + 8f * s - lineH) / 2f), Theme.U32(p.TextDim), cnt);
        ImGui.Dummy(new Vector2(w, iconS + 12f * s));
    }

    private static void Wrapped(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    private static void Dim(string german) => Wrapped(SharedUi.Loc.T(german), Theme.P.TextDim);

    // ------------------------------------------------------------------ Größe

    private void DrawResizeGrip(ImDrawListPtr dl, Vector2 origin, Vector2 size, float s)
    {
        var g = 18f * s;
        var gp = origin + size - new Vector2(g);
        // Von Hand geprüft: der Griff liegt über dem Detail-Bereich (eigenes Kindfenster), ein Knopf wäre dort nicht erreichbar
        var m = ImGui.GetMousePos();
        var hovered = m.X >= gp.X && m.Y >= gp.Y && m.X <= gp.X + g && m.Y <= gp.Y + g &&
                      ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        if (hovered && !resizing && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            resizing = true;
            dragStart = m;
            sizeStart = new Vector2(J.Width, J.Height);
        }

        if (resizing)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var delta = (m - dragStart) / (ImGuiHelpers.GlobalScale * CompScale);
                J.Width = Math.Clamp(sizeStart.X + delta.X, 620f, 1600f);
                J.Height = Math.Clamp(sizeStart.Y + delta.Y, 380f, 1200f);
            }
            else
            {
                resizing = false;
                Cfg.Save();
            }
        }

        if (hovered || resizing) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNwse);
        var col = Theme.U32(Theme.Alpha(Theme.Accent, hovered || resizing ? 0.9f : 0.35f));
        var c = origin + size - new Vector2(6f * s);
        for (var i = 1; i <= 3; i++)
            dl.AddLine(c - new Vector2(i * 4f * s, 0), c - new Vector2(0, i * 4f * s), col, 1.2f * s);
    }

    // ------------------------------------------------------------------ Layout-Editor

    public LayoutElement ToLayoutElement() => new()
    {
        Id = ElementId,
        Label = "Journal",
        Area = Area,
        GetRect = () => (PixelPosition, PixelSize),
        Move = (pos, final) =>
        {
            Entry.Position = pos;
            if (final) Cfg.Save();
        },
        IsLocked = () => Entry.Locked,
        SetLocked = locked =>
        {
            Entry.Locked = locked;
            Cfg.Save();
        },
        GetScale = () => Math.Clamp(Entry.Scale, 0.6f, 1.8f),
        SetScale = (scale, final) =>
        {
            Entry.Scale = Math.Clamp(scale, 0.6f, 1.8f);
            if (final) Cfg.Save();
        },
        MinScale = 0.6f,
        MaxScale = 1.8f,
        WindowName = WindowId,
        IsVisible = () => Cfg.Enabled && JournalSettings.Active && Plugin.ObjectTable.LocalPlayer != null,
        SetVisible = on =>
        {
            if (on) Cfg.Enabled = true;
            J.Enabled = on;
            Cfg.Save();
        },
        DrawSettings = () =>
        {
            if (JournalSettings.DrawSettings()) Cfg.Save();
        },
        ResetSettings = () =>
        {
            JournalSettings.Reset();
            Cfg.Save();
        },
    };
}
