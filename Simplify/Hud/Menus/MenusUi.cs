using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Simplify.Hud.GameWindows;

namespace Simplify.Hud.Menus;

/// <summary>
/// Übrige Spielmenüs: Kommandoliste, Reittiere, Begleiter, Emotes, Modeaccessoires, Kuriositäten, Erfolge. Jede Seite hat ein
/// eigenes Fenster (gemeinsame Fensterbasis <see cref="GameWindow"/>, Bereich „Menüs“ im Layout-Editor) und leitet ihr Original um.
/// Optional fasst das Bündelfenster „Sammlung“ die Sammlungsseiten (und auf Wunsch die Kommandoliste) als Reiter zusammen.
/// Plugin.cs ruft nur <see cref="Init"/> und <see cref="Dispose"/> auf.
/// </summary>
public static class MenusUi
{
    public const string Area = "Menüs";

    private static readonly List<MenuWindow> Singles = new();
    private static readonly Dictionary<string, NativeRedirect> Redirects = new();
    public static BundleWindow? Bundle { get; private set; }

    public static IReadOnlyList<MenuWindow> Windows => Singles;

    public static void Init(WindowSystem windows)
    {
        Loc.Add(MenuText.English);
        var pages = new MenuPage[]
        {
            new ActionsPage(), new MountsPage(), new MinionsPage(), new EmotesPage(), new OrnamentsPage(), new CuriositiesPage(),
            new AchievementsPage(), new RecipePage(),
            new FacewearPage(), new OrchestrionPage(), new AetherCurrentsPage(), new SightseeingPage(), new FishGuidePage(),
            new BlueMagicPage(), new GatheringLogPage(),
            new FriendsPage(), new FreeCompanyPage(), new BlacklistPage(), new LinkshellsPage(), new TimersPage(),
        };

        for (var i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            var win = new MenuWindow(page, new Vector2(-180f + i * 50f, -120f + i * 35f));
            Singles.Add(win);
            windows.AddWindow(win);
            LayoutHub.Register(win.ToLayoutElement());
            var redirect = new NativeRedirect(page.Title, () => Replaces(page), _ => Intercepted(page), page.Agents, page.Addons);
            redirect.OnOriginalVisible = () =>
            {
                if (LayoutHub.Active) return;
                Categories.CategoryUi.CloseIfShowing(page.Id);
                if (win.IsOpen) win.IsOpen = false;
                if (Bundle is { IsOpen: true } b && b.Current == page) b.IsOpen = false;
            };
            if (page is RecipePage) redirect.Suspended = () => RecipePage.Crafting;
            win.Redirect = redirect;
            Redirects[page.Id] = redirect;
        }

        RecipePage.InitHooks();
        Bundle = new BundleWindow(pages);
        windows.AddWindow(Bundle);
        LayoutHub.Register(Bundle.ToLayoutElement());
    }

    public static void Dispose()
    {
        RecipePage.DisposeHooks();
        foreach (var r in Redirects.Values) r.Dispose();
        Redirects.Clear();
        foreach (var w in Singles) LayoutHub.Unregister(w.ElementId);
        Singles.Clear();
        if (Bundle != null) LayoutHub.Unregister(Bundle.ElementId);
        Bundle = null;
    }

    public static MenuWindow? Single(MenuPage page) => Singles.FirstOrDefault(w => w.Page == page);

    /// <summary>Seite steckt gerade im Bündelfenster (Bündel an, Seite an und gehört zur Sammlung).</summary>
    public static bool InBundle(MenuPage page)
    {
        if (Categories.CategoryUi.On) return false;
        if (page is ActionsPage && Character.CharacterUi.ClaimsActions) return false;
        if (Bundle == null || !Plugin.Configuration.Enabled || !Bundle.W.Enabled) return false;
        if (Single(page) is not { } w || !w.W.Enabled) return false;
        return page.Collection || (page is ActionsPage && Plugin.Configuration.Menus.BundleActions);
    }

    /// <summary>Fenster, das die Seite gerade zeigt (Bündel oder eigenes), null = Simplify übernimmt sie nicht.</summary>
    public static GameWindow? Target(MenuPage page)
    {
        if (Categories.CategoryUi.HostFor(page.Id) is { } host) return host;
        // Kommandoliste als Reiter im Sammelfenster „Charakter & Besitz“
        if (page is ActionsPage && Character.CharacterUi.ClaimsActions) return Character.CharacterUi.BundleWindowInstance;
        if (InBundle(page)) return Bundle;
        return Single(page) is { Active: true } w ? w : null;
    }

    /// <summary>Leitet Simplify das Original der Seite gerade um?</summary>
    private static bool Replaces(MenuPage page)
    {
        if (Categories.CategoryUi.HostFor(page.Id) != null) return Single(page) is { } own && own.W.ReplaceNative;
        return Target(page) is { } t && t.W.ReplaceNative;
    }

    /// <summary>Seite öffnen bzw. schließen (Tastenkürzel), wie beim Original-Befehl.</summary>
    public static void Toggle(MenuPage page) => Intercepted(page);

    private static void Intercepted(MenuPage page)
    {
        if (Categories.CategoryUi.TryOpen(page.Id, true)) return;
        if (page is ActionsPage && Character.CharacterUi.ClaimsActions)
        {
            Character.CharacterUi.ToggleActions();
            return;
        }

        switch (Target(page))
        {
            case BundleWindow b:
                if (b.IsOpen && b.Current == page) b.IsOpen = false;
                else b.ShowPage(page);
                break;
            case MenuWindow w:
                w.Toggle();
                break;
        }
    }

    /// <summary>Umleitung der Seite greift gerade (für Hooks wie „Rezept öffnen“).</summary>
    public static bool Replacing(string id) => Redirects.TryGetValue(id, out var r) && r.Replacing;

    /// <summary>Original der Seite einmal durchlassen.</summary>
    public static void AllowOriginal(string id)
    {
        if (Redirects.TryGetValue(id, out var r)) r.AllowOriginalOnce();
    }

    /// <summary>Seite öffnen (eigenes Fenster bzw. Reiter im Bündel) und nach vorn holen.</summary>
    public static void ShowPage(MenuPage page)
    {
        switch (Target(page))
        {
            case BundleWindow b:
                b.ShowPage(page);
                break;
            case MenuWindow w:
                if (!w.IsOpen) page.OnOpen();
                w.Show();
                break;
        }
    }

    /// <summary>Original der Seite öffnen (Knopf in der Kopfzeile).</summary>
    public static void OpenOriginal(MenuPage page)
    {
        if (Redirects.TryGetValue(page.Id, out var r)) r.OpenOriginal();
    }

    /// <summary>Zeilen auf der Seite „Fenster“.</summary>
    public static bool DrawWindowsRows()
    {
        var changed = false;
        foreach (var w in Singles)
        {
            var on = w.W.Enabled;
            var info = w.Page.Info;
            if (InBundle(w.Page)) info = Loc.T("Im Fenster „Sammlung“ enthalten") + " · " + Loc.T(info);
            if (ComponentList.Row(w.ElementId, w.Page.Title, ref on, info))
            {
                w.W.Enabled = on;
                changed = true;
            }
        }

        if (Bundle != null)
        {
            var on = Bundle.W.Enabled;
            if (ComponentList.Row(Bundle.ElementId, "Sammlung (Bündelfenster)", ref on,
                                  "Fasst Reittiere, Begleiter, Emotes, Modeaccessoires, Kuriositäten und Erfolge in einem Fenster mit Reitern zusammen"))
            {
                Bundle.W.Enabled = on;
                changed = true;
            }
        }

        if (changed) Plugin.Configuration.Save();
        return changed;
    }
}

/// <summary>Eigenes Fenster einer Menüseite.</summary>
public sealed class MenuWindow : GameWindow
{
    public MenuPage Page { get; }
    private readonly Vector2 offset;

    public MenuWindow(MenuPage page, Vector2 offset) : base(page.Id, page.Title, page.Icon, MenusUi.Area)
    {
        Page = page;
        this.offset = offset;
    }

    protected override Vector2 DefaultSize => Page.DefaultSize;
    protected override Vector2 DefaultOffset => offset;
    protected override Vector2 MinSize => new(380f, 280f);
    protected override Vector2 BodyPadding => Vector2.Zero;
    protected override string? OriginalTooltip => "Original-Fenster des Spiels öffnen";

    public override string? BlockedReason() =>
        Categories.CategoryUi.HostLabel(Page.Id) is { } cat ? string.Format(Loc.T("Im Hauptmenü-Fenster „{0}“ enthalten"), cat)
        : Page is ActionsPage && Character.CharacterUi.ClaimsActions ? "Im Sammelfenster „Charakter & Besitz“ enthalten"
        : MenusUi.InBundle(Page) ? "Im Fenster „Sammlung“ enthalten" : null;

    public override void OnOpen()
    {
        base.OnOpen();
        Page.OnOpen();
    }

    protected override void OpenOriginal() => MenusUi.OpenOriginal(Page);

    protected override void DrawBody(float s, bool editor) => Page.Draw(ImGui.GetContentRegionAvail(), s, editor);

    protected override IEnumerable<PanelGroup> SettingsGroups() => Page.PanelGroups();
}

/// <summary>
/// Bündelfenster „Sammlung“ (optional, Standard aus): links die Seiten als Navigation, rechts die gewählte Seite.
/// Ist es an, öffnen die Originale der enthaltenen Seiten dieses Fenster auf dem passenden Reiter.
/// </summary>
public sealed class BundleWindow : GameWindow
{
    public const string BundleId = "simplify.collection";
    private readonly MenuPage[] pages;

    public BundleWindow(MenuPage[] pages) : base(BundleId, "Sammlung", FontAwesomeIcon.BoxOpen, MenusUi.Area)
    {
        this.pages = pages;
    }

    protected override Vector2 DefaultSize => new(900, 600);
    protected override Vector2 MinSize => new(520f, 320f);
    protected override bool EnabledByDefault => false;
    protected override Vector2 BodyPadding => Vector2.Zero;
    protected override string? OriginalTooltip => "Original-Fenster des Spiels öffnen";

    public override string? BlockedReason() => Categories.CategoryUi.On ? Loc.T("Durch die Hauptmenü-Fenster ersetzt") : null;

    public IEnumerable<MenuPage> Pages => pages.Where(MenusUi.InBundle);

    public MenuPage? Current
    {
        get
        {
            var id = Plugin.Configuration.Menus.BundleTab;
            return Pages.FirstOrDefault(p => p.Id == id) ?? Pages.FirstOrDefault();
        }
    }

    protected override void OnGamepadTab(int dir)
    {
        var list = Pages.ToList();
        if (list.Count < 2)
        {
            base.OnGamepadTab(dir);
            return;
        }

        var idx = Current is { } cur ? Math.Max(0, list.IndexOf(cur)) : 0;
        ShowPage(list[Gamepad.Cycle(idx, list.Count, dir)]);
    }

    public void ShowPage(MenuPage page)
    {
        Plugin.Configuration.Menus.BundleTab = page.Id;
        page.OnOpen();
        Show();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        Current?.OnOpen();
    }

    protected override void OpenOriginal()
    {
        if (Current is { } p) MenusUi.OpenOriginal(p);
    }

    protected override void DrawBody(float s, bool editor)
    {
        var size = ImGui.GetContentRegionAvail();
        var start = ImGui.GetCursorScreenPos();
        var navW = 190f * s;
        var dl = ImGui.GetWindowDrawList();
        var p = Theme.P;
        var current = Current;

        ImGui.SetCursorScreenPos(start);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(10f, 10f) * s))
        using (var child = ImRaii.Child("##bundlenav", new Vector2(navW, size.Y), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success)
            {
                foreach (var page in Pages)
                {
                    if (Widgets.NavItem(page.Icon, Loc.T(page.Title), page == current) && !editor)
                    {
                        Plugin.Configuration.Menus.BundleTab = page.Id;
                        page.OnOpen();
                        Plugin.Configuration.Save();
                    }

                    if (page is EntryPage ep && ImGui.IsItemHovered())
                        Widgets.Tooltip(string.Format(Loc.T("{0} von {1} erhalten"), ep.UnlockedCount, ep.Entries.Count));
                }
            }
        }

        dl.AddRectFilled(new Vector2(start.X + navW, start.Y), new Vector2(start.X + navW + 1f, start.Y + size.Y), Theme.U32(p.Border));
        ImGui.SetCursorScreenPos(new Vector2(start.X + navW + 1f, start.Y));
        using (var child = ImRaii.Child("##bundlepage", new Vector2(size.X - navW - 1f, size.Y), false))
        {
            if (child.Success && current != null)
                current.Draw(ImGui.GetContentRegionAvail(), s, editor);
        }
    }

    protected override IEnumerable<PanelGroup> SettingsGroups()
    {
        var m = Plugin.Configuration.Menus;
        yield return new PanelGroup("bundle.content", FontAwesomeIcon.LayerGroup, "Inhalt", () =>
        {
            var changed = false;
            var w = W;
            var v = w.ReplaceNative;
            if (Widgets.Toggle("Original-Fenster ersetzen", ref v,
                               "Taste und Hauptmenü öffnen dieses Fenster auf dem passenden Reiter statt des Originals."))
            {
                w.ReplaceNative = v;
                changed = true;
            }

            var a = m.BundleActions;
            if (Widgets.Toggle("Kommandoliste aufnehmen", ref a, "Die Kommandoliste ist dann ein Reiter dieses Fensters statt eines eigenen Fensters."))
            {
                m.BundleActions = a;
                changed = true;
            }

            Widgets.Hint(Loc.T("Welche Fenster Simplify übernimmt, stellst du auf der Seite „Fenster“ ein; alle übernommenen Sammlungsfenster erscheinen hier als Reiter."));
            return changed;
        }, () =>
        {
            W.ReplaceNative = true;
            m.BundleActions = false;
        }, null, true);

        foreach (var page in pages)
        foreach (var g in page.PanelGroups("Ansicht"))
            yield return g with { Visible = () => MenusUi.InBundle(page) };
    }
}
