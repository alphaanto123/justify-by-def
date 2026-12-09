using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Simplify.Hud.Character;
using Simplify.Hud.Game;
using Simplify.Hud.GameWindows;
using Simplify.Hud.Menus;

namespace Simplify.Hud.Categories;

/// <summary>
/// Hauptmenü-Fenster (optional, Standard aus): jeder Kategorie-Knopf des Hauptmenüs öffnet ein
/// Sammelfenster mit allen Befehlen der Kategorie (wie im Spiel, aus MainCommand/MainCommandCategory) als Seitenleiste links
/// und dem Inhalt rechts. Befehle mit Simplify-Fenster zeigen dessen Seite, alle anderen öffnen das Original des Spiels.
/// Ist die Funktion an, ersetzen die Kategorie-Fenster die Sammelfenster „Charakter &amp; Besitz“ und „Sammlung“; Tasten und
/// Hauptmenü-Befehle (z. B. I = Inventar) öffnen das Fenster der passenden Kategorie auf der richtigen Seite.
/// Symbole: dieselben Spielsymbole wie die Simplify-Hauptmenüleiste (MainMenuData).
/// </summary>
public static class CategoryUi
{
    public const string Area = "Hauptmenü";

    private static readonly List<CategoryWindow> Windows = new();
    private static readonly Dictionary<uint, CatPage> ByCommand = new();
    private static readonly Dictionary<string, CatPage> ByKey = new();

    private static MainMenuSettings M => Plugin.Configuration.GameUi.MainMenu;

    /// <summary>Funktion „Hauptmenü öffnet Fenster“ an?</summary>
    public static bool On => Plugin.Configuration.Enabled && M.CategoryWindows;

    /// <summary>Englische Hauptmenü-Befehle der Menüseiten (Charakterseiten bringen ihre eigenen mit).</summary>
    private static readonly Dictionary<string, string[]> MenuCommands = new()
    {
        ["simplify.actions"] = new[] { "Actions & Traits", "Actions and Traits", "Actions" },
        ["simplify.mounts"] = new[] { "Mount Guide", "Mounts" },
        ["simplify.minions"] = new[] { "Minion Guide", "Minions" },
        ["simplify.emotes"] = new[] { "Emotes", "Emote" },
        ["simplify.ornaments"] = new[] { "Fashion Accessories", "Fashion Accessory Guide" },
        ["simplify.curiosities"] = new[] { "Collection", "Curiosities" },
        ["simplify.achievements"] = new[] { "Achievements" },
        ["simplify.recipes"] = new[] { "Crafting Log" },
        ["simplify.facewear"] = new[] { "Facewear" },
        ["simplify.orchestrion"] = new[] { "Orchestrion List" },
        ["simplify.aethercurrents"] = new[] { "Aether Currents" },
        ["simplify.sightseeing"] = new[] { "Sightseeing Log" },
        ["simplify.fishguide"] = new[] { "Fish Guide" },
        ["simplify.bluemagic"] = new[] { "Blue Magic Spellbook" },
        ["simplify.gatheringlog"] = new[] { "Gathering Log" },
        ["simplify.friends"] = new[] { "Friend List" },
        ["simplify.freecompany"] = new[] { "Free Company" },
        ["simplify.blacklist"] = new[] { "Blacklist" },
        ["simplify.linkshells"] = new[] { "Linkshells" },
        ["simplify.timers"] = new[] { "Timers" },
    };

    public static void Init(WindowSystem ws)
    {
        ByCommand.Clear();
        ByKey.Clear();
        foreach (var p in CharacterUi.AllPages)
        {
            if (p.BundleOnly) continue;
            Add(new CharCatPage(p), p.Commands);
        }

        foreach (var w in MenusUi.Windows)
            Add(new MenuCatPage(w.Page), MenuCommands.GetValueOrDefault(w.Page.Id, Array.Empty<string>()));
        Add(new JournalCatPage(), new[] { "Journal" });

        var i = 0;
        foreach (var cat in MainMenuData.Categories)
        {
            // System-Kategorie (Einstellungen, Abmelden …) bleibt ohne Fenster, ihre Befehle öffnen die Originale
            if (IsSystem(cat))
            {
                Plugin.Log.Information($"[Simplify] Hauptmenü-Kategorie „{cat.Name}“ ({cat.Id}) = System, ohne Fenster");
                continue;
            }

            var win = new CategoryWindow(cat, i++);
            Windows.Add(win);
            ws.AddWindow(win);
            LayoutHub.Register(win.ToLayoutElement());
            Plugin.Log.Information($"[Simplify] Hauptmenü-Fenster „{cat.Name}“ ({cat.Id}): " +
                                   string.Join(", ", cat.Commands.Select(c => $"{c.Name}={(ByCommand.TryGetValue(c.Id, out var pg) ? pg.Key : "Original")}")));
        }
    }

    /// <summary>System-Kategorie erkennen: enthält einen der Systembefehle (englische Namen, sprachunabhängig).</summary>
    private static bool IsSystem(MainMenuData.Category cat)
    {
        var ids = new[] { "System Configuration", "Character Configuration", "Log Out", "Logout", "Exit Game", "Keybind" }
                  .Select(MainCommands.Find).Where(id => id != 0).ToHashSet();
        return cat.Commands.Any(c => ids.Contains(c.Id));
    }

    /// <summary>Hat diese Kategorie ein Hauptmenü-Fenster? (System nicht)</summary>
    public static bool HasWindow(uint category) => Windows.Any(w => w.Cat.Id == category);

    private static void Add(CatPage page, IEnumerable<string> commands)
    {
        foreach (var n in commands)
        {
            var id = MainCommands.Find(n);
            if (id == 0 || ByCommand.ContainsKey(id)) continue;
            page.CommandId = id;
            ByCommand[id] = page;
            ByKey[page.Key] = page;
            return;
        }

        Plugin.Log.Debug($"[Simplify] Hauptmenü-Fenster: kein Befehl für {page.Key}");
    }

    public static void Dispose()
    {
        foreach (var w in Windows) LayoutHub.Unregister(w.ElementId);
        Windows.Clear();
        ByCommand.Clear();
        ByKey.Clear();
    }

    public static CatPage? PageFor(uint command) => ByCommand.GetValueOrDefault(command);

    /// <summary>Kategorie-Fenster, das die Seite gerade übernimmt (Funktion an, Simplify-Fenster der Seite eingeschaltet), sonst null.</summary>
    public static CategoryWindow? HostFor(string key)
    {
        if (!On || !ByKey.TryGetValue(key, out var page) || !page.Available) return null;
        return Windows.FirstOrDefault(w => w.Contains(page.CommandId));
    }

    /// <summary>Seite im Kategorie-Fenster öffnen; <paramref name="toggle"/> schließt, wenn genau sie schon offen ist. false = nicht zuständig.</summary>
    public static bool TryOpen(string key, bool toggle)
    {
        if (HostFor(key) is not { } w) return false;
        w.ShowCommand(ByKey[key].CommandId, toggle);
        return true;
    }

    /// <summary>Schließt das Kategorie-Fenster, wenn es gerade diese Seite zeigt.</summary>
    public static bool CloseIfShowing(string key)
    {
        if (HostFor(key) is not { } w) return false;
        if (w.IsOpen && w.Shows(key)) w.IsOpen = false;
        return true;
    }

    public static bool IsOpen(uint category) => On && Windows.Any(w => w.Cat.Id == category && w.IsOpen);

    /// <summary>Kategorie-Knopf des Hauptmenüs.</summary>
    public static void Toggle(uint category)
    {
        var w = Windows.FirstOrDefault(x => x.Cat.Id == category);
        if (w == null) return;
        if (w.IsOpen) w.IsOpen = false;
        else w.Show();
    }

    /// <summary>Zeigt diese Seite gerade ein Kategorie-Fenster? (für Panels der Einzelfenster)</summary>
    public static string? HostLabel(string key) => HostFor(key) is { } w ? w.Cat.Name : null;
}

/// <summary>Eine Simplify-Seite im Kategorie-Fenster (Charakterseite oder Menüseite).</summary>
public abstract class CatPage
{
    public uint CommandId { get; set; }
    public abstract string Key { get; }
    public abstract string Title { get; }
    /// <summary>Eigenes Fenster der Seite (bestimmt, ob Simplify die Seite übernimmt und ob das Original ersetzt wird).</summary>
    public abstract GameWindow? Single { get; }
    public virtual bool Available => Single is { } w && w.W.Enabled;
    public virtual Vector2 MinSize => new(360f, 280f);
    public virtual bool Padded => false;
    public abstract void Draw(Vector2 size, float s, bool editor, float scale);
    public virtual float DrawHeaderCenter(float x, float right, float mid, float s) => x;
    public virtual void OnOpen() { }
    public abstract void OpenOriginal();
    public abstract IEnumerable<PanelGroup> Groups();
    /// <summary>Suchtext der Seite (übergreifende Suche setzt ihn auf allen Seiten).</summary>
    public abstract string Query { get; set; }
    /// <summary>Treffer zum aktuellen Suchtext, null = Seite kann nicht zählen.</summary>
    public abstract int? CountMatches();
    /// <summary>Kennzahl für den Überblick (null = keine).</summary>
    public virtual PageSummary? Summary() => null;
}

public sealed class CharCatPage : CatPage
{
    public CharPage Page { get; }
    public CharCatPage(CharPage page) => Page = page;
    public override string Key => Page.Id;
    public override string Title => Page.Label;
    public override GameWindow? Single => CharacterUi.WindowOf(Page.Id);
    public override Vector2 MinSize => Page.MinSize;
    public override bool Padded => true;
    public override void Draw(Vector2 size, float s, bool editor, float scale) => Page.Draw(s, editor, scale);
    public override float DrawHeaderCenter(float x, float right, float mid, float s) => Page.DrawHeaderCenter(x, right, mid, s);
    public override void OpenOriginal() => CharacterUi.OpenOriginal(Page);
    public override IEnumerable<PanelGroup> Groups() => Page.Groups();
    public override string Query { get => Page.Query; set => Page.Query = value; }
    public override int? CountMatches() => Page.CountMatches();
}

public sealed class MenuCatPage : CatPage
{
    public MenuPage Page { get; }
    public MenuCatPage(MenuPage page) => Page = page;
    public override string Key => Page.Id;
    public override string Title => Page.Title;
    public override GameWindow? Single => MenusUi.Single(Page);
    public override void Draw(Vector2 size, float s, bool editor, float scale) => Page.Draw(size, s, editor);
    public override void OnOpen() => Page.OnOpen();
    public override void OpenOriginal() => MenusUi.OpenOriginal(Page);
    public override IEnumerable<PanelGroup> Groups() => Page.PanelGroups("Ansicht");
    public override PageSummary? Summary() => Page.Summary();
    public override string Query { get => Page.Query; set => Page.Query = value; }
    public override int? CountMatches() => Page.CountMatches();
}

/// <summary>Simplify-Journal eingebettet (Befehl „Archiv“/Journal), solange das Journal-Fenster an ist.</summary>
public sealed class JournalCatPage : CatPage
{
    private static Journal.JournalWindow? W => Journal.JournalUi.Window;
    public override string Key => Journal.JournalWindow.ElementId;
    public override string Title => "Journal";
    public override GameWindow? Single => null;
    public override bool Available => W != null && Plugin.Configuration.Journal.Enabled;
    public override Vector2 MinSize => new(620f, 380f);
    public override void Draw(Vector2 size, float s, bool editor, float scale) => W?.DrawEmbedded(size, s, editor);
    public override void OpenOriginal()
    {
        Journal.JournalNative.AllowOriginalOnce();
        Plugin.Framework.RunOnTick(() =>
        {
            unsafe
            {
                var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentQuestJournal.Instance();
                if (agent != null) agent->Show();
            }
        });
    }

    public override IEnumerable<PanelGroup> Groups() => Enumerable.Empty<PanelGroup>();
    public override string Query { get => W?.Query ?? ""; set { if (W != null) W.Query = value; } }
    public override int? CountMatches() => W?.CountMatches();
    public override PageSummary? Summary() => new(Journal.JournalWindow.ActiveCount.ToString(), Loc.T("laufende Aufträge"), null, null);
}

/// <summary>
/// Sammelfenster einer Hauptmenü-Kategorie: Seitenleiste mit Suche über alle Seiten, Reiter „Überblick“ (bis zu zwei Seiten
/// nebeneinander) und allen Befehlen der Kategorie; rechts die gewählte Simplify-Seite.
/// </summary>
public sealed class CategoryWindow : GameWindow
{
    /// <summary>Gespeicherter Reiter für den Überblick (MainCommand-Ids sind nie 0).</summary>
    private const uint OverviewTab = 0;
    public const int MaxOverview = 2;

    public MainMenuData.Category Cat { get; }
    private readonly Vector2 offset;
    private bool drewItems;
    private string search = "";

    public CategoryWindow(MainMenuData.Category cat, int index) : base("simplify.menu." + cat.Id, cat.Name, FontAwesomeIcon.Bars, CategoryUi.Area)
    {
        Cat = cat;
        offset = new Vector2(-200f + 40f * index, -120f + 30f * index);
    }

    private static MainMenuSettings M => Plugin.Configuration.GameUi.MainMenu;

    protected override Vector2 DefaultSize => new(1080f, 660f);
    protected override Vector2 MinSize => new(560f, 360f);
    protected override Vector2 DefaultOffset => offset;
    protected override Vector2 BodyPadding => Vector2.Zero;
    protected override uint HeaderGameIcon => Cat.Icon;
    protected override bool CanReplaceNative => false;
    protected override string? OriginalTooltip => Current != null ? "Original-Fenster des Spiels öffnen" : null;

    public override string? BlockedReason() => CategoryUi.On ? null : Loc.T("Nur mit „Kategorien öffnen Fenster“ (Panel des Hauptmenüs)");

    public bool Contains(uint command) => Cat.Commands.Any(c => c.Id == command);

    private IEnumerable<CatPage> Pages =>
        Cat.Commands.Select(c => CategoryUi.PageFor(c.Id)).Where(p => p != null && p.Available).Select(p => p!);

    /// <summary>Im Überblick gewählte Befehle (Standard: Charakter + Inventar, wenn die Kategorie beide hat).</summary>
    private List<uint> OverviewIds
    {
        get
        {
            if (M.CategoryOverview.TryGetValue(Cat.Id, out var list)) return list;
            var def = new List<uint>();
            var ch = Pages.FirstOrDefault(p => p is CharCatPage { Page: CharacterPage });
            var inv = Pages.FirstOrDefault(p => p is CharCatPage { Page: InventoryPage });
            if (ch != null && inv != null) def.AddRange(new[] { ch.CommandId, inv.CommandId });
            return def;
        }
    }

    private List<CatPage> OverviewPages =>
        OverviewIds.Select(CategoryUi.PageFor).Where(p => p is { Available: true } && MainMenuData.Unlocked(p.CommandId)).Select(p => p!)
                   .Take(MaxOverview).ToList();

    /// <summary>Zeigt der Überblick gerade (Reiter gewählt, oder nichts gewählt und der Überblick hat Inhalt bzw. es gibt keine Seite).</summary>
    public bool ShowingOverview
    {
        get
        {
            if (M.CategoryTabs.TryGetValue(Cat.Id, out var cmd))
            {
                if (cmd == OverviewTab) return true;
                if (CategoryUi.PageFor(cmd) is { Available: true } && MainMenuData.Unlocked(cmd)) return false;
            }

            // Ohne gespeicherten Reiter startet das Fenster im Überblick (Kennzahlen aller Seiten)
            return true;
        }
    }

    /// <summary>Gewählte Einzelseite (null = Überblick).</summary>
    public CatPage? Current
    {
        get
        {
            if (ShowingOverview) return null;
            if (M.CategoryTabs.TryGetValue(Cat.Id, out var cmd) && CategoryUi.PageFor(cmd) is { Available: true } p && MainMenuData.Unlocked(cmd)) return p;
            return Pages.FirstOrDefault(x => MainMenuData.Unlocked(x.CommandId)) ?? Pages.FirstOrDefault();
        }
    }

    protected override string ContentKey => ShowingOverview ? "overview" : Current?.Key ?? "";

    /// <summary>Ist diese Seite gerade zu sehen (einzeln oder im Überblick)?</summary>
    public bool Shows(string key) => ShowingOverview ? OverviewPages.Any(p => p.Key == key) : Current?.Key == key;

    private void SetTab(uint tab)
    {
        if (M.CategoryTabs.TryGetValue(Cat.Id, out var old) && old == tab) return;
        M.CategoryTabs[Cat.Id] = tab;
        Plugin.Configuration.Save();
    }

    /// <summary>Gamecontroller L1/R1: Überblick und Seiten der Seitenleiste durchblättern (nur freigeschaltete Seiten).</summary>
    protected override void OnGamepadTab(int dir)
    {
        var tabs = new List<uint>();
        if (OverviewPages.Count > 0) tabs.Add(OverviewTab);
        foreach (var p in Pages)
            if (MainMenuData.Unlocked(p.CommandId) && !tabs.Contains(p.CommandId))
                tabs.Add(p.CommandId);
        if (tabs.Count < 2)
        {
            base.OnGamepadTab(dir);
            return;
        }

        var cur = ShowingOverview ? OverviewTab : Current?.CommandId ?? OverviewTab;
        var idx = Math.Max(0, tabs.IndexOf(cur));
        var next = tabs[Gamepad.Cycle(idx, tabs.Count, dir)];
        SetTab(next);
        if (next == OverviewTab)
            foreach (var p in OverviewPages) p.OnOpen();
        else CategoryUi.PageFor(next)?.OnOpen();
    }

    /// <summary>Befehl öffnen (Spieltaste, Hauptmenü): steckt die Seite im Überblick, den Überblick zeigen.</summary>
    public void ShowCommand(uint command, bool toggle)
    {
        var inOverview = OverviewPages.Any(p => p.CommandId == command);
        var visible = inOverview ? ShowingOverview : Current?.CommandId == command;
        if (toggle && IsOpen && visible)
        {
            IsOpen = false;
            return;
        }

        SetTab(inOverview ? OverviewTab : command);
        if (IsOpen) CategoryUi.PageFor(command)?.OnOpen();
        Show();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        if (ShowingOverview)
            foreach (var p in OverviewPages) p.OnOpen();
        else Current?.OnOpen();
    }

    protected override void OpenOriginal() => Current?.OpenOriginal();

    protected override float DrawHeaderCenter(float x, float right, float mid, float s) => Current?.DrawHeaderCenter(x, right, mid, s) ?? x;

    /// <summary>Befehl ohne Simplify-Seite: Original des Spiels öffnen (im Spieltakt, nicht aus dem Zeichnen).</summary>
    private static void RunOriginal(uint id)
    {
        Plugin.Log.Information($"[Simplify] Hauptmenü-Fenster: Original-Befehl {id}");
        Plugin.Framework.RunOnTick(() => MainCommands.ExecuteOriginal(id));
    }

    private void Select(MainMenuData.Command c, bool editor)
    {
        if (editor || !MainMenuData.Unlocked(c.Id)) return;
        if (CategoryUi.PageFor(c.Id) is { Available: true } page)
        {
            SetTab(c.Id);
            page.OnOpen();
        }
        else
        {
            // Spielfenster liegen immer unter ImGui: das Hauptmenü-Fenster schließen, damit das Original sichtbar ist
            RunOriginal(c.Id);
            IsOpen = false;
        }
    }

    // ------------------------------------------------------------------ Suche über alle Seiten

    private bool Searching => search.Trim().Length > 0;

    private void ApplySearch()
    {
        foreach (var p in Pages) p.Query = search;
        if (!Searching) return;
        // Zeigt die gewählte Ansicht nichts, zur ersten Seite mit Treffern springen
        var shown = ShowingOverview ? OverviewPages : Current is { } c ? new List<CatPage> { c } : new List<CatPage>();
        if (shown.Any(p => p.CountMatches() is null or > 0)) return;
        var hit = Pages.FirstOrDefault(p => p.CountMatches() > 0 && MainMenuData.Unlocked(p.CommandId));
        if (hit != null) SetTab(OverviewPages.Contains(hit) ? OverviewTab : hit.CommandId);
    }

    // ------------------------------------------------------------------ Zeichnen

    protected override void DrawBody(float s, bool editor)
    {
        drewItems = false;
        var size = ImGui.GetContentRegionAvail();
        var start = ImGui.GetCursorScreenPos();
        // Seitenleiste ein-/ausklappbar (eingeklappt = nur Symbole), Breite weich animiert
        var open = Motion.Toggle(ImGui.GetID("##catnavopen"), M.CategoryNavExpanded, 0.18f);
        var compact = open < 0.5f;
        var navW = MathF.Round((CollapsedNavW + (220f - CollapsedNavW) * open) * s);
        var dl = ImGui.GetWindowDrawList();
        var overview = ShowingOverview;
        var current = Current;
        var counts = Searching ? Pages.ToDictionary(p => p.CommandId, p => p.CountMatches()) : null;

        ImGui.SetCursorScreenPos(start);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Spacing.Sm, Spacing.Md) * s))
        using (var child = ImRaii.Child("##catnav", new Vector2(navW, size.Y), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success)
            {
                var fh = ImGui.GetFrameHeight();
                if (compact)
                {
                    // Eingeklappt: Ausklappen, darunter Suche als Symbol (klappt aus); laufende Suche als Punkt markiert
                    var cx = ImGui.GetCursorScreenPos().X + (ImGui.GetContentRegionAvail().X - fh) / 2f;
                    ImGui.SetCursorScreenPos(new Vector2(cx, ImGui.GetCursorScreenPos().Y));
                    if (Widgets.IconButton("##catnavx", FontAwesomeIcon.AngleDoubleRight, Loc.T("Seitenleiste ausklappen"), size: fh) && !editor) SetExpanded(true);
                    ImGui.SetCursorScreenPos(new Vector2(cx, ImGui.GetCursorScreenPos().Y));
                    var sp0 = ImGui.GetCursorScreenPos();
                    if (Widgets.IconButton("##catsearchx", FontAwesomeIcon.Search, Searching ? search : Loc.T("Alle Seiten durchsuchen"), active: Searching, size: fh) && !editor)
                    {
                        SetExpanded(true);
                        focusSearch = true;
                    }

                    if (Searching) ImGui.GetWindowDrawList().AddCircleFilled(sp0 + new Vector2(fh - 3f * s, 3f * s), 3f * s, Theme.U32(Theme.Accent));
                }
                else
                {
                    ImGui.SetNextItemWidth(MathF.Max(40f * s, ImGui.GetContentRegionAvail().X - fh - Spacing.Xs * s));
                    if (focusSearch)
                    {
                        ImGui.SetKeyboardFocusHere();
                        focusSearch = false;
                    }

                    if (SharedUi.Widgets.InputHint("##catsearch", Loc.T("Alle Seiten durchsuchen …"), ref search, 64) && !editor) ApplySearch();
                    ImGui.SameLine(0, Spacing.Xs * s);
                    if (Widgets.IconButton("##catnavc", FontAwesomeIcon.AngleDoubleLeft, Loc.T("Seitenleiste einklappen (nur Symbole)"), size: fh) && !editor) SetExpanded(false);
                }

                Spacing.Gap(Spacing.Sm);
                if (NavRow("##catov", null, FontAwesomeIcon.ThLarge, Loc.T("Überblick"), overview, true, true,
                           counts == null ? null : OverviewPages.Sum(p => counts.GetValueOrDefault(p.CommandId) ?? 0), s, compact) && !editor)
                    SetTab(OverviewTab);
                var sy = ImGui.GetCursorScreenPos().Y + Spacing.Xs * s;
                var sx = ImGui.GetCursorScreenPos().X;
                ImGui.GetWindowDrawList().AddLine(new Vector2(sx, sy), new Vector2(sx + ImGui.GetContentRegionAvail().X, sy), Theme.U32(Theme.P.Border));
                Spacing.Gap(Spacing.Sm);
                foreach (var c in Cat.Commands)
                {
                    var page = CategoryUi.PageFor(c.Id);
                    var own = page is { Available: true };
                    int? n = own && counts != null ? counts.GetValueOrDefault(c.Id) : null;
                    if (NavRow("##catrow" + c.Id, c.Icon, FontAwesomeIcon.None, c.Name, own && !overview && page == current, own,
                               MainMenuData.Unlocked(c.Id), n, s, compact))
                        Select(c, editor);
                }
            }
        }

        dl.AddRectFilled(new Vector2(start.X + navW, start.Y), new Vector2(start.X + navW + 1f, start.Y + size.Y), Theme.U32(Theme.P.Border));
        var area = new Vector2(size.X - navW - 1f, size.Y);
        ImGui.SetCursorScreenPos(new Vector2(start.X + navW + 1f, start.Y));
        var pages = overview ? OverviewPages : current != null ? new List<CatPage> { current } : new List<CatPage>();
        if (pages.Count == 0)
        {
            using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Spacing.Lg) * s);
            using var child = ImRaii.Child("##catover", area, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            if (child.Success) DrawTiles(s, editor);
            return;
        }

        if (pages.Count == 1) DrawPage(pages[0], "##catpage", area, s, editor);
        else
        {
            // Zwei Seiten nebeneinander, getrennt durch eine Linie (Breite nach Mindestgrößen verteilt)
            var a = pages[0];
            var b = pages[1];
            var total = a.MinSize.X + b.MinSize.X;
            var w1 = MathF.Round(MathF.Max(a.MinSize.X * s, MathF.Min(area.X * a.MinSize.X / total, area.X - b.MinSize.X * s)));
            w1 = MathF.Min(w1, area.X * 0.7f);
            var origin = ImGui.GetCursorScreenPos();
            DrawPage(a, "##catpage0", new Vector2(w1, area.Y), s, editor);
            dl.AddRectFilled(new Vector2(origin.X + w1, origin.Y), new Vector2(origin.X + w1 + 1f, origin.Y + area.Y), Theme.U32(Theme.P.Border));
            ImGui.SetCursorScreenPos(new Vector2(origin.X + w1 + 1f, origin.Y));
            DrawPage(b, "##catpage1", new Vector2(area.X - w1 - 1f, area.Y), s, editor);
        }

        if (drewItems) ItemSlots.EndFrame(Scale);
    }

    private void DrawPage(CatPage page, string id, Vector2 size, float s, bool editor)
    {
        var padV = page.Padded ? new Vector2(Spacing.Lg) * s : Vector2.Zero;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, padV))
        using (var child = ImRaii.Child(id, size, false, page.Padded ? ImGuiWindowFlags.AlwaysUseWindowPadding : ImGuiWindowFlags.None))
        {
            if (!child.Success) return;
            page.Draw(ImGui.GetContentRegionAvail(), s, editor, Scale);
            if (page is CharCatPage) drewItems = true;
        }
    }

    /// <summary>Zeile der Seitenleiste: Spielsymbol (oder FontAwesome), Name, Treffer der Suche bzw. Pfeil bei Befehlen ohne Simplify-Seite.</summary>
    /// <summary>Breite der eingeklappten Seitenleiste (px bei 100 %): Symbol 22 + Zeilenrand + Innenrand.</summary>
    private const float CollapsedNavW = 56f;

    private bool focusSearch;

    private static void SetExpanded(bool on)
    {
        M.CategoryNavExpanded = on;
        Plugin.Configuration.Save();
    }

    private bool NavRow(string id, uint? gameIcon, FontAwesomeIcon faIcon, string label, bool selected, bool own, bool unlocked, int? hits, float s,
                        bool compact = false)
    {
        var p = Theme.P;
        var w = ImGui.GetContentRegionAvail().X;
        var h = 32f * s;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(w, h)) && unlocked;
        var hovered = ImGui.IsItemHovered();
        var gid = ImGui.GetID(id);
        var st = Motion.Toggle(gid, selected, 0.2f);
        var ht = Motion.Toggle(gid + 1, hovered && unlocked, 0.12f);
        var dl = ImGui.GetWindowDrawList();
        var r = 8f * s;
        var dim = !unlocked || hits == 0;
        if (st > 0f || ht > 0f)
            dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Mix(p.SurfaceHover with { W = ht }, Theme.Alpha(Theme.Accent, 0.28f), st)), r);
        if (st > 0f)
            dl.AddRectFilled(pos + new Vector2(0, h / 2f - (h / 2f - 7f * s) * st), pos + new Vector2(3f * s, h / 2f + (h / 2f - 7f * s) * st),
                             Theme.U32(Theme.Alpha(Theme.Accent, st)), 2f * s);
        Motion.Ripple(dl, gid, clicked, pos, pos + new Vector2(w, h), Theme.Accent, r);

        var icon = 22f * s;
        var ip = Spacing.Snap(pos + new Vector2(compact ? (w - icon) / 2f : Spacing.Sm * s, (h - icon) / 2f));
        if (gameIcon is { } gi)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(gi));
            dl.AddImage(wrap.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One, dim ? 0x70FFFFFFu : 0xFFFFFFFFu);
        }
        else Spacing.Icon(dl, ip + new Vector2(icon / 2f), faIcon, Theme.U32(selected ? Theme.Accent : p.TextDim), Scale * 0.9f);

        if (compact)
        {
            // Nur Symbol: Treffer als Punkt, Name im Tooltip
            if (hits > 0) dl.AddCircleFilled(new Vector2(ip.X + icon, ip.Y), 3.5f * s, Theme.U32(Theme.Accent));
            if (hovered)
                Widgets.Tooltip(!unlocked ? label + " · " + Loc.T("Noch nicht freigeschaltet")
                                : (own ? label : label + " · " + Loc.T("öffnet das Original-Fenster des Spiels")) + (hits is { } hc ? $" ({hc})" : ""));
            ImGui.Dummy(new Vector2(0, 2f * s));
            return clicked;
        }

        string? badge = hits is { } n ? n.ToString() : null;
        var badgeW = badge != null ? ImGui.CalcTextSize(badge).X + 12f * s : own ? 0f : 18f * s;
        var tx = ip.X + icon + Spacing.Sm * s;
        var right = pos.X + w - Spacing.Sm * s - badgeW;
        var name = Widgets.Ellipsize(label, MathF.Max(0f, right - tx));
        var col = dim ? p.TextDim : own ? p.Text : Theme.Alpha(p.Text, 0.82f);
        Spacing.TextLeft(dl, tx, pos.Y, h, name, Theme.U32(col));
        if (badge != null)
        {
            var bmin = new Vector2(pos.X + w - Spacing.Sm * s - badgeW, pos.Y + h / 2f - 9f * s);
            var bmax = new Vector2(pos.X + w - Spacing.Sm * s, pos.Y + h / 2f + 9f * s);
            dl.AddRectFilled(bmin, bmax, Theme.U32(hits > 0 ? Theme.Alpha(Theme.Accent, 0.35f) : Theme.Alpha(p.TextDim, 0.15f)), 9f * s);
            Spacing.TextIn(dl, bmin, bmax, badge, Theme.U32(hits > 0 ? p.Text : p.TextDim));
        }
        else if (!own)
            Spacing.Icon(dl, new Vector2(pos.X + w - Spacing.Sm * s - badgeW / 2f, pos.Y + h / 2f), FontAwesomeIcon.ExternalLinkAlt,
                         Theme.U32(Theme.Alpha(p.TextDim, unlocked ? 0.9f : 0.5f)), Scale * 0.7f);

        if (hovered)
        {
            var tip = !unlocked ? Loc.T("Noch nicht freigeschaltet") : own ? label : label + " · " + Loc.T("öffnet das Original-Fenster des Spiels");
            if (tip != name) Widgets.Tooltip(tip);
        }

        ImGui.Dummy(new Vector2(0, 2f * s));
        return clicked;
    }

    /// <summary>
    /// Überblick ohne gewählte Seiten: Kennzahl-Karten aller Simplify-Seiten der Kategorie (Klick öffnet die Seite), darunter die
    /// übrigen Befehle als Kacheln (öffnen das Original).
    /// </summary>
    private void DrawTiles(float s, bool editor)
    {
        var p = Theme.P;
        var gap = Spacing.Md * s;
        var avail = ImGui.GetContentRegionAvail().X;
        var own = Cat.Commands.Select(c => (Cmd: c, Page: CategoryUi.PageFor(c.Id)))
                     .Where(x => x.Page is { Available: true } && MainMenuData.Unlocked(x.Cmd.Id)).ToList();
        if (own.Count > 0)
        {
            MenuPage.SectionHeader(Loc.T("Deine Seiten"), -1, s);
            Spacing.Gap(Spacing.Sm);
            var card = new Vector2(MathF.Max(200f * s, MathF.Min(260f * s, (avail - gap) / 2f)), 92f * s);
            var cols = Math.Max(1, (int)((avail + gap) / (card.X + gap)));
            card.X = MathF.Floor((avail - gap * (cols - 1)) / cols);
            var i = 0;
            foreach (var (c, page) in own)
            {
                if (i % cols != 0) ImGui.SameLine(0, gap);
                i++;
                if (SummaryCard(c, page!, card, s) && !editor) Select(c, editor);
            }

            Spacing.Gap(Spacing.Lg);
        }

        var rest = Cat.Commands.Where(c => !(CategoryUi.PageFor(c.Id) is { Available: true })).ToList();
        if (rest.Count == 0) return;
        MenuPage.SectionHeader(Loc.T(own.Count > 0 ? "Weitere Befehle (Original-Fenster)" : "Diese Befehle öffnen die Original-Fenster des Spiels."), -1, s);
        Spacing.Gap(Spacing.Sm);
        var tile = new Vector2(150f, 104f) * s;
        var tcols = Math.Max(1, (int)((avail + gap) / (tile.X + gap)));
        var n = 0;
        foreach (var c in rest)
        {
            if (n % tcols != 0) ImGui.SameLine(0, gap);
            n++;
            var unlocked = MainMenuData.Unlocked(c.Id);
            var pos = ImGui.GetCursorScreenPos();
            var clicked = ImGui.InvisibleButton("##cattile" + c.Id, tile);
            var hovered = ImGui.IsItemHovered();
            var gid = ImGui.GetID("##cattile" + c.Id);
            var ht = Motion.Toggle(gid, hovered && unlocked, 0.14f);
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(pos, pos + tile, Theme.U32(Theme.Mix(Theme.Alpha(p.Surface, 0.6f), p.SurfaceHover, ht)), 10f * s);
            Motion.Ripple(dl, gid, clicked && unlocked, pos, pos + tile, Theme.Accent, 10f * s);
            // Symbol hebt sich bei Hover leicht an
            var icon = 40f * s;
            var ip = Spacing.Snap(pos + new Vector2((tile.X - icon) / 2f, Spacing.Md * s - 3f * s * ht));
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(c.Icon));
            dl.AddImage(wrap.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One, unlocked ? 0xFFFFFFFFu : 0x70FFFFFFu);
            var top = ip.Y + icon + Spacing.Xs * s;
            Spacing.TextIn(dl, new Vector2(pos.X, top), new Vector2(pos.X + tile.X, pos.Y + tile.Y - Spacing.Xs * s), c.Name,
                           Theme.U32(unlocked ? p.Text : p.TextDim), Spacing.Sm * s);
            if (hovered) Widgets.Tooltip(unlocked ? c.Name + " · " + Loc.T("öffnet das Original-Fenster des Spiels") : Loc.T("Noch nicht freigeschaltet"));
            if (clicked) Select(c, editor);
        }

        if (own.Count > 0)
        {
            Spacing.Gap(Spacing.Lg);
            ImGui.TextColored(p.TextDim, Loc.T("Im Panel (Layout-Editor) wählst du bis zu zwei Seiten, die hier stattdessen nebeneinander stehen."));
        }
    }

    /// <summary>Karte im Überblick: Spielsymbol, Name, Kennzahl der Seite mit Fortschrittsbalken.</summary>
    private bool SummaryCard(MainMenuData.Command c, CatPage page, Vector2 size, float s)
    {
        var p = Theme.P;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##catcard" + c.Id, size);
        var hovered = ImGui.IsItemHovered();
        var gid = ImGui.GetID("##catcard" + c.Id);
        var ht = Motion.Toggle(gid, hovered, 0.14f);
        var dl = ImGui.GetWindowDrawList();
        var r = 10f * s;
        dl.AddRectFilled(pos, pos + size, Theme.U32(Theme.Mix(Theme.Alpha(p.Surface, 0.7f), p.SurfaceHover, ht)), r);
        dl.AddRect(pos, pos + size, Theme.U32(Theme.Mix(p.Border, Theme.Alpha(Theme.Accent, 0.6f), ht)), r);
        Motion.Ripple(dl, gid, clicked, pos, pos + size, Theme.Accent, r);

        var pad = Spacing.Md * s;
        var icon = 32f * s;
        var ip = Spacing.Snap(pos + new Vector2(pad, pad));
        var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(c.Icon));
        dl.AddImage(wrap.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One, 0xFFFFFFFFu);
        var tx = ip.X + icon + Spacing.Sm * s;
        var right = pos.X + size.X - pad;
        Spacing.TextLeft(dl, tx, ip.Y, icon, Widgets.Ellipsize(c.Name, right - tx), Theme.U32(p.Text));

        PageSummary? sum = null;
        try { sum = page.Summary(); }
        catch (Exception ex) { Plugin.Log.Debug(ex, $"[Simplify] Überblick {page.Key}"); }
        var y = ip.Y + icon + Spacing.Sm * s;
        if (sum != null)
        {
            var big = sum.Value;
            var bw = ImGui.CalcTextSize(big).X;
            dl.AddText(new Vector2(pos.X + pad, y), Theme.U32(Theme.Accent), big);
            var label = sum.Hint is { Length: > 0 } h ? $"{sum.Label} · {h}" : sum.Label;
            dl.AddText(new Vector2(pos.X + pad + bw + Spacing.Sm * s, y), Theme.U32(p.TextDim),
                       Widgets.Ellipsize(label, right - (pos.X + pad + bw + Spacing.Sm * s)));
            if (sum.Progress is { } pr)
            {
                var by = pos.Y + size.Y - pad - 4f * s;
                var a = new Vector2(pos.X + pad, by);
                var b = new Vector2(right, by + 4f * s);
                dl.AddRectFilled(a, b, Theme.U32(Theme.Alpha(p.TextDim, 0.2f)), 2f * s);
                dl.AddRectFilled(a, new Vector2(a.X + (b.X - a.X) * Math.Clamp(pr, 0f, 1f), b.Y), Theme.U32(Theme.Accent), 2f * s);
            }
        }
        else
        {
            dl.AddText(new Vector2(pos.X + pad, y), Theme.U32(p.TextDim), Widgets.Ellipsize(Loc.T("Öffnen"), right - pos.X - pad));
        }

        if (hovered) Widgets.Tooltip(c.Name);
        return clicked;
    }

    protected override IEnumerable<PanelGroup> SettingsGroups()
    {
        yield return new PanelGroup("cat.overview." + Cat.Id, FontAwesomeIcon.ThLarge, "Überblick", () =>
        {
            var changed = false;
            Widgets.Hint(Loc.T("Bis zu zwei Seiten stehen im Reiter „Überblick“ nebeneinander, z. B. Charakter und Inventar. Ohne Auswahl zeigt der Überblick alle Befehle als Kacheln."));
            var ids = OverviewIds.ToList();
            foreach (var page in Pages)
            {
                var on = ids.Contains(page.CommandId);
                var full = !on && ids.Count >= MaxOverview;
                ImGui.PushID("ov" + page.Key);
                ImGui.BeginDisabled(full);
                if (Widgets.Toggle(Loc.T(page.Title), ref on))
                {
                    if (on) ids.Add(page.CommandId);
                    else ids.Remove(page.CommandId);
                    // Reihenfolge wie in der Seitenleiste
                    M.CategoryOverview[Cat.Id] = Cat.Commands.Select(c => c.Id).Where(ids.Contains).ToList();
                    changed = true;
                }

                ImGui.EndDisabled();
                ImGui.PopID();
            }

            return changed;
        }, () => { M.CategoryOverview.Remove(Cat.Id); Plugin.Configuration.Save(); }, OverviewPages.Count > 0 ? string.Join(" + ", OverviewPages.Select(p => Loc.T(p.Title))) : null);

        var seen = new HashSet<string>();
        foreach (var page in Pages)
        foreach (var g in page.Groups())
            if (seen.Add(g.Id)) yield return g;
    }

    protected override void AfterDraw()
    {
        // Angeheftete Gegenstandsfenster zeichnet Plugin.DrawUi
    }
}
