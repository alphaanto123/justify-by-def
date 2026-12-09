using System;
using System.Collections.Generic;
using System.Linq;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Simplify.Hud.GameWindows;

namespace Simplify.Hud.Character;

/// <summary>
/// Einstieg der Charakter-/Besitzfenster: Charakter, Inventar, Arsenal, Vermögen, Schlüsselgegenstände als
/// Simplify-Fenster (Bereich „Charakter“ im Layout-Editor) plus optionales Sammelfenster „Charakter &amp; Besitz“.
/// Originale werden über den Hauptmenü-Befehl (MainCommands) und – außer Schlüsselgegenständen – über Agent/Addon (NativeRedirect)
/// umgeleitet. Plugin.cs ruft nur Init/Dispose, WindowsPage ruft DrawWindowsRows.
/// </summary>
public static class CharacterUi
{
    public const string Area = "Charakter";

    private static readonly List<CharPage> Pages = new();
    private static readonly Dictionary<string, PageWindow> Windows = new();
    private static readonly Dictionary<string, NativeRedirect> Redirects = new();
    private static readonly Dictionary<string, uint> CommandIds = new();
    private static readonly List<Func<bool>> Handlers = new();
    private static BundleWindow? bundle;
    private static WindowSystem? windowSystem;

    private static CharacterSettings C => Plugin.Configuration.Character;

    public static IReadOnlyList<CharPage> AllPages => Pages;
    public static PageWindow? WindowOf(string id) => Windows.GetValueOrDefault(id);

    public static void Init(WindowSystem ws)
    {
        Loc.Add(CharText.English);
        Pages.Clear();
        Pages.AddRange(new CharPage[] { new CharacterPage(), new InventoryPage(), new ArmouryPage(), new ActionsCharPage(), new CurrencyPage(), new KeyItemsPage() });
        if (!C.BundleActionsAdded)
        {
            // Kommandoliste einmalig nach Arsenal einfügen
            C.BundleActionsAdded = true;
            if (!C.BundlePages.Contains(ActionsCharPage.PageId))
            {
                var at = C.BundlePages.IndexOf("armoury");
                C.BundlePages.Insert(at >= 0 ? at + 1 : C.BundlePages.Count, ActionsCharPage.PageId);
            }

            Plugin.Configuration.Save();
        }

        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            if (page.BundleOnly) continue;
            var w = new PageWindow(page, i);
            Windows[page.Id] = w;
            ws.AddWindow(w);
            LayoutHub.Register(w.ToLayoutElement());
        }

        // Messprotokoll zum Aufblitzen nur bei Bedarf: CharaTrace.Init(<logs-Ordner>) wieder einkommentieren (Aufblitzen seit 0.1.111 behoben)
        CharaPreview.Init(); // nach dem Protokoll anmelden: Protokoll sieht so den Zustand VOR dem Verbergen
        SlotMenu.Init();
        windowSystem = ws;
        GameDialogs.Init(ws);
        ItemFinder.Init(ws);
        bundle = new BundleWindow(Pages);
        ws.AddWindow(bundle);
        LayoutHub.Register(bundle.ToLayoutElement());

        foreach (var page in Pages)
        {
            var p = page;
            if (p.BundleOnly) continue;
            if (p.Agents.Length > 0 || p.Addons.Length > 0)
            {
                Func<bool>? skip = p is InventoryPage ? () => NativeRedirect.AnyVisible(InventoryPage.Companions) : null;
                var r = new NativeRedirect(p.Label, () => Replacing(p), src => Open(p, true, src), p.Agents, p.Addons, skip);
                if (p is CharacterPage) r.Suspended = () => CharaPreview.Hosting;
                Redirects[p.Id] = r;
                Windows[p.Id].Redirect = r;
            }

            Func<bool> handler = () =>
            {
                if (!Replacing(p)) return false;
                // Inventar-Befehl, während ein Händler o. Ä. offen ist: Original
                if (p is InventoryPage or KeyItemsPage && NativeRedirect.AnyVisible(InventoryPage.Companions)) return false;
                Open(p, true, "Hauptmenü");
                return true;
            };
            Handlers.Add(handler);
            var id = MainCommands.Register(handler, p.Commands);
            if (id != 0) CommandIds[p.Id] = id;
        }
    }

    public static void Dispose()
    {
        CharaPreview.Dispose();
        SlotMenu.Dispose();
        if (windowSystem != null)
        {
            GameDialogs.Dispose(windowSystem);
            ItemFinder.Dispose(windowSystem);
        }
        CharaTrace.Dispose();
        foreach (var h in Handlers) MainCommands.Unregister(h);
        Handlers.Clear();
        foreach (var r in Redirects.Values) r.Dispose();
        Redirects.Clear();
        foreach (var w in Windows.Values) LayoutHub.Unregister(w.ElementId);
        Windows.Clear();
        LayoutHub.Unregister(BundleWindow.BundleId);
        bundle = null;
        CommandIds.Clear();
    }

    /// <summary>Kommandoliste steckt im Sammelfenster „Charakter &amp; Besitz“ (dann öffnet ihr Original dieses).</summary>
    public static bool ClaimsActions =>
        bundle != null && Plugin.Configuration.Enabled && bundle.W.Enabled && !Categories.CategoryUi.On && C.BundlePages.Contains(ActionsCharPage.PageId);

    public static GameWindow? BundleWindowInstance => bundle;

    /// <summary>Kommandoliste im Sammelfenster öffnen bzw. (ist sie dort schon offen) schließen.</summary>
    public static void ToggleActions()
    {
        if (bundle == null) return;
        bundle.OpenPage(ActionsCharPage.PageId, true);
    }

    /// <summary>Gehört die Seite gerade zum (eingeschalteten) Sammelfenster?</summary>
    public static bool InBundle(CharPage p) =>
        bundle != null && Plugin.Configuration.Enabled && bundle.W.Enabled && !Categories.CategoryUi.On && C.BundlePages.Contains(p.Id);

    private static GameWindow? Target(CharPage p) =>
        Categories.CategoryUi.HostFor(p.Id) is { } host ? host : InBundle(p) ? bundle : Windows.GetValueOrDefault(p.Id);

    private static bool Replacing(CharPage p)
    {
        // Im Hauptmenü-Fenster: „Original ersetzen“ des eigenen Fensters der Seite gilt
        if (Categories.CategoryUi.HostFor(p.Id) != null) return Windows.TryGetValue(p.Id, out var own) && own.W.ReplaceNative;
        return Target(p) is { } w && w.Active && w.W.ReplaceNative;
    }

    /// <summary>Seite öffnen (im Sammelfenster oder als eigenes Fenster); <paramref name="toggle"/> schließt, wenn sie schon offen ist.</summary>
    public static void Open(CharPage p, bool toggle, string source = "")
    {
        if (Categories.CategoryUi.TryOpen(p.Id, toggle)) { }
        else if (InBundle(p)) bundle!.OpenPage(p.Id, toggle);
        else if (Windows.TryGetValue(p.Id, out var w))
        {
            if (toggle) w.Toggle();
            else w.Show();
        }

        if (source.Length > 0) Plugin.Log.Debug($"[Simplify] {p.Label} geöffnet ({source})");
    }

    /// <summary>Spiel will das (für die 3D-Ansicht versteckt laufende) Original-Charakterfenster schließen (Taste C, Esc …):
    /// dann auch unser Charakterfenster schließen. Nur schließen, nie öffnen – sonst öffnet ein Esc/C, das unser Fenster
    /// gerade schon geschlossen hat, es gleich wieder (Messprotokoll).</summary>
    public static void CloseCharacterFromGame()
    {
        var p = Pages.FirstOrDefault(x => x is CharacterPage);
        if (p == null) return;
        if (Categories.CategoryUi.CloseIfShowing(p.Id)) { }
        else if (InBundle(p))
        {
            if (bundle != null && bundle.IsOpen && C.BundleTab == p.Id) bundle.IsOpen = false;
        }
        else if (Windows.TryGetValue(p.Id, out var w) && w.IsOpen) w.IsOpen = false;
        Plugin.Log.Debug("[Simplify] Charakterfenster vom Spiel geschlossen");
    }

    /// <summary>/simplify charakter|inventar|arsenal|vermoegen|schluessel</summary>
    public static bool Command(string arg)
    {
        var id = arg switch
        {
            "charakter" or "character" => "character",
            "inventar" or "inventory" => "inventory",
            "arsenal" or "armoury" => "armoury",
            "vermoegen" or "vermögen" or "currency" => "currency",
            "schluessel" or "schlüssel" or "keyitems" => "keyitems",
            "besitz" or "bundle" => "bundle",
            _ => null,
        };
        if (id == null) return false;
        if (id == "bundle")
        {
            if (bundle != null) bundle.Toggle();
            return true;
        }

        var p = Pages.FirstOrDefault(x => x.Id == id);
        if (p != null) Open(p, true);
        return true;
    }

    /// <summary>Original des Spiels öffnen (Rückweg). Über den Hauptmenü-Befehl, sonst über den Agent.</summary>
    public static void OpenOriginal(CharPage p)
    {
        Plugin.Log.Information($"[Simplify] Original öffnen: {p.Id}");
        if (p is ActionsCharPage)
        {
            if (ActionsCharPage.Menu is { } m) Plugin.Framework.RunOnTick(() => Menus.MenusUi.OpenOriginal(m));
            return;
        }

        // Schlüsselgegenstände öffnen das Original-Inventar: dessen Umleitung ebenfalls einmal durchlassen
        if (p is KeyItemsPage && Redirects.TryGetValue("inventory", out var inv)) inv.AllowOriginalOnce();
        if (Redirects.TryGetValue(p.Id, out var r)) r.AllowOriginalOnce();
        // Spielfunktionen nicht aus dem Zeichnen heraus aufrufen, sondern im Spieltakt. Charakter: das für die 3D-Ansicht
        // versteckt laufende Original erst leise schließen, ein paar Takte später normal öffnen.
        CommandIds.TryGetValue(p.Id, out var cmd);
        if (p is CharacterPage) CharaTrace.Start("Original öffnen (Charakter)");
        Plugin.Framework.RunOnTick(() =>
        {
            if (p is CharacterPage) CharaPreview.HandOver();
            Plugin.Framework.RunOnTick(() =>
            {
                r?.AllowOriginalOnce();
                CharaTrace.Note($"Original öffnen: Befehl {cmd}, Agent Status vorher aktiv {CharaTrace.StatusActive()}");
                if (cmd != 0) MainCommands.ExecuteOriginal(cmd);
                else r?.OpenOriginal();
                CharaTrace.Note($"Original öffnen: Agent Status nachher aktiv {CharaTrace.StatusActive()}");
            }, delayTicks: 3);
        });
    }

    // ------------------------------------------------------------------ Einstellungsseite „Fenster“ und gemeinsame Panel-Gruppe

    /// <summary>Zeilen auf der Seite „Fenster“ (Schalter = Simplify übernimmt das Fenster).</summary>
    public static bool DrawWindowsRows()
    {
        var changed = false;
        foreach (var p in Pages)
        {
            if (!Windows.TryGetValue(p.Id, out var w)) continue;
            var on = w.W.Enabled;
            if (ComponentList.Row(p.ElementId, p.Label, ref on, Loc.T(p.Info)))
            {
                w.W.Enabled = on;
                changed = true;
            }
        }

        if (bundle != null)
        {
            var on = bundle.W.Enabled;
            if (ComponentList.Row(BundleWindow.BundleId, "Charakter & Besitz (Sammelfenster)", ref on,
                                  Loc.T("Charakter, Inventar, Arsenal, Vermögen und Schlüsselgegenstände gebündelt in einem Fenster mit Reitern (welche Seiten: im Layout-Editor)")))
            {
                bundle.W.Enabled = on;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Gemeinsame Gruppe „Gegenstandsfelder“ (gilt für alle Charakter-/Besitzfenster).</summary>
    public static PanelGroup SlotGroup() => new("char.slots", FontAwesomeIcon.ThLarge, "Gegenstandsfelder", () =>
    {
        var changed = false;
        var v = C.SlotSize;
        if (Widgets.Slider("Feldgröße", ref v, 28f, 72f, "%.0f px")) { C.SlotSize = v; changed = true; }
        v = C.SlotGap;
        if (Widgets.Slider("Abstand", ref v, 0f, 12f, "%.0f px")) { C.SlotGap = v; changed = true; }
        var b = C.RarityBorder;
        if (Widgets.Toggle("Seltenheit als Rahmen", ref b)) { C.RarityBorder = b; changed = true; }
        b = C.ShowHq;
        if (Widgets.Toggle("HQ-Variante anzeigen", ref b, "HQ-Gegenstände mit HQ-Symbol und HQ-Zeichen im Feld, die Gegenstandskarte zeigt die HQ-Werte.")) { C.ShowHq = b; changed = true; }
        b = C.ShowUpgrades;
        if (Widgets.Toggle("Bessere Ausrüstung markieren", ref b, "Grüner Pfeil nach oben am Ausrüstungsplatz und am besseren Gegenstand, wenn im Arsenal oder in den Taschen ein tragbares Teil mit höherer Gegenstandsstufe liegt.")) { C.ShowUpgrades = b; changed = true; }
        b = C.DoubleClickUse;
        if (Widgets.Toggle("Doppelklick benutzt bzw. legt an", ref b)) { C.DoubleClickUse = b; changed = true; }
        b = C.AllowMove;
        if (Widgets.Toggle("Verschieben per Ziehen", ref b, "Gegenstände zwischen Taschen bzw. innerhalb eines Arsenal-Fachs verschieben, wie im Spiel.")) { C.AllowMove = b; changed = true; }
        return changed;
    }, PanelGroups.Copy(() => C, () => new CharacterSettings(), nameof(CharacterSettings.SlotSize), nameof(CharacterSettings.SlotGap),
                        nameof(CharacterSettings.RarityBorder), nameof(CharacterSettings.ShowHq), nameof(CharacterSettings.ShowUpgrades), nameof(CharacterSettings.DoubleClickUse), nameof(CharacterSettings.AllowMove)),
       $"{C.SlotSize:0} px", false, "Gilt für alle Charakter- und Besitzfenster.");
}
