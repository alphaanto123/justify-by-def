using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi.Layout;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Game;

/// <summary>
/// Verwaltung der zusätzlichen Spiel-UI-Elemente: Anmeldung beim Layout-Editor, Ausblenden der Originale
/// (auch im spieleigenen HUD-Layout) und Elemente, die nur ausgeblendet werden können.
/// </summary>
public static unsafe class GameUi
{
    /// <summary>Elemente, die das Spiel anbietet und Simplify nur ausblenden kann (Schlüssel, Name, Addons).</summary>
    public static readonly (string Key, string Label, string Info, string[] Addons)[] HideOnly =
    {
        ("alliance", "Allianzlisten", "Allianzliste 1 und 2 in Allianz-Inhalten", new[] { "_AllianceList1", "_AllianceList2" }),
        ("notification", "Benachrichtigungen", "Symbole für Gruppensuche, Post, Ausrüstung …", new[] { "_Notification" }),
        ("petbar", "Helfer-Kommandomenü", "Leiste für Begleiter und Haustiere", new[] { "_ActionBarEx" }),
        ("crossbar", "Kreuz-Kommandomenü", "Controller-Leisten (auch die doppelten Kreuz-Menüs)", new[] { "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR" }),
        ("jobgauge", "Jobanzeige", "Job-eigene Anzeigen (z. B. Klingen, Ätherfluss)", Array.Empty<string>()),
    };

    public static readonly List<GameUiWindow> Windows = new();

    private static readonly HashSet<string> HiddenByUs = new();
    private static bool initialized;

    private static Configuration Cfg => Plugin.Configuration;

    /// <summary>Elemente anlegen, ins Fenstersystem hängen und beim Layout-Editor anmelden (nach LayoutHub.Init).</summary>
    public static void Init(WindowSystem windows)
    {
        GameServices.Init();
        SharedUi.Loc.Add(GameUiText.English);
        SharedUi.Loc.Add(Chat.ChatText.English);
        Chat.ChatLog.Init();
        Chat.ChatInput.Init();
        Windows.Clear();
        Windows.Add(new CastBarWindow());
        var target = new TargetWindow(false);
        var focus = new TargetWindow(true);
        var party = new PartyWindow();
        var enemies = new EnemyWindow();
        Windows.Add(target);
        Windows.Add(focus);
        Windows.Add(party);
        Windows.Add(enemies);
        // Kombi-Komponenten: zwei Teile in einem Element, Spalten dynamisch
        Combos.Clear();
        Combos.Add(new ComboWindow(PartyEnemiesId, "Gruppe und Feinde", party, enemies, () => Cfg.GameUi.PartyEnemies));
        Combos.Add(new ComboWindow(TargetFocusId, "Ziel und Fokus", target, focus, () => Cfg.GameUi.TargetFocus));
        Windows.AddRange(Combos);
        Windows.Add(new ChipWindow(ChipKind.Money));
        Windows.Add(new ChipWindow(ChipKind.Inventory));
        Windows.Add(new MainMenuWindow());
        Windows.Add(new Chat.ChatWindow());

        // Hauptmenü war bis 0.1.52 nur ausblendbar: „ausgeblendet“ wird zum Zustand „Aus“ des neuen Elements
        if (Cfg.GameUi.HideOnly.Remove("mainmenu") && Cfg.GameUi.MainMenu.Mode == ElementMode.Original)
        {
            Cfg.GameUi.MainMenu.Mode = ElementMode.Hidden;
            Cfg.Save();
        }

        foreach (var w in Windows)
        {
            windows.AddWindow(w);
            LayoutHub.Register(w.ToGameLayoutElement());
        }

        // Rahmen im HUD-Layout des Spiels ausblenden, solange Simplify das Element ersetzt oder ausblendet
        foreach (var a in AllAddons())
        {
            var addon = a;
            SharedUi.NativeHud.HudLayoutFilter.Hide(addon, () => HideAddon(addon));
        }

        foreach (var (key, _, _, addons) in HideOnly)
        {
            var k = key;
            foreach (var a in addons)
                SharedUi.NativeHud.HudLayoutFilter.Hide(a, () => HideOnlyActive(k));
        }

        // Gegenstücke für den Layout-Editor (Bereich „HUD“): Original an = Simplify-Variante aus
        foreach (var w in Windows)
        {
            var win = w;
            foreach (var a in w.NativeAddons)
                NativeLayout.AddCounterpart(a, () => win.Settings.Mode != ElementMode.Original || ComboOf(win) != null, on =>
                {
                    // Original wieder an: auch die Kombi-Komponente, die das Element zeigt, ausschalten
                    if (!on && ComboOf(win) is { } combo) combo.Settings.Mode = ElementMode.Original;
                    win.Settings.Mode = on ? ElementMode.Simplify : ElementMode.Original;
                    Plugin.Configuration.Save();
                });
        }

        foreach (var (key, _, _, addons) in HideOnly)
        {
            var k = key;
            foreach (var a in addons)
                NativeLayout.AddCounterpart(a, () => HideOnlyActive(k), on =>
                {
                    if (on) Cfg.GameUi.HideOnly.Add(k);
                    else Cfg.GameUi.HideOnly.Remove(k);
                    Plugin.Configuration.Save();
                });
        }

        if (!initialized)
        {
            Plugin.Framework.Update += OnUpdate;
            // Das Spiel schaltet manche Originale zwischen unserem Framework-Update und dem Zeichnen selbst sichtbar
            // (z. B. Ausblend-Animation der Zielinfo beim Abwählen): direkt vor dem Zeichnen noch einmal verbergen
            lifecycleAddons = AllAddons();
            foreach (var (_, _, _, addons) in HideOnly)
                foreach (var a in addons)
                    if (!lifecycleAddons.Contains(a)) lifecycleAddons.Add(a);
            NativeHide.Register(lifecycleAddons, OnPreDraw);
            initialized = true;
        }
    }

    public static GameUiWindow? Find(string id) => Windows.Find(w => w.Id == id);

    public const string PartyEnemiesId = "simplify.partyenemies";
    public const string TargetFocusId = "simplify.targetfocus";

    /// <summary>Kombi-Komponenten (Gruppe + Feinde, Ziel + Fokus).</summary>
    public static readonly List<ComboWindow> Combos = new();

    /// <summary>Eingeschaltete Kombi-Komponente, die <paramref name="w"/> als Teil zeigt, sonst null.</summary>
    public static ComboWindow? ComboOf(GameUiWindow w)
    {
        foreach (var c in Combos)
            if (c.Contains(w) && c.Active)
                return c;
        return null;
    }

    /// <summary>Alle Simplify-Elemente, an die man anheften kann (Id, Name).</summary>
    public static IEnumerable<(string Id, string Label)> DockHosts(string self)
    {
        foreach (var e in LayoutMode.Elements)
            if (e.Id != self) yield return (e.Id, e.DisplayName);
        foreach (var e in Windows)
            if (e.Id != self) yield return (e.Id, e.DisplayName);
    }

    private static int rectDepth;

    /// <summary>Rechteck eines sichtbaren Simplify-Elements (für das Anheften), sonst null.</summary>
    public static (Vector2 Pos, Vector2 Size)? RectOf(string id)
    {
        if (rectDepth > 4) return null; // Ketten/Kreise beim Anheften abfangen
        rectDepth++;
        try
        {
            foreach (var e in LayoutMode.Elements)
                if (e.Id == id)
                    return e.Shown && e.LastSize != Vector2.Zero ? (e.ContentPosition, e.LastSize) : null;
            foreach (var e in Windows)
                if (e.Id == id)
                    return e.Shown && e.LastSize != Vector2.Zero ? (e.EffectivePosition, e.LastSize) : null;
            return null;
        }
        finally
        {
            rectDepth--;
        }
    }

    /// <summary>Blendet die Spiel-UI von Simplify dieses Original-Addon gerade aus (ersetzt oder „Aus“)? JobHud* zählt als Jobanzeige.</summary>
    public static bool Hides(string addon)
    {
        foreach (var w in Windows)
            if (Array.IndexOf(w.NativeAddons, addon) >= 0)
                return HideAddon(addon);
        foreach (var (key, _, _, addons) in HideOnly)
            if (Array.IndexOf(addons, addon) >= 0 || (key == "jobgauge" && addon.StartsWith("JobHud", StringComparison.Ordinal)))
                return HideOnlyActive(key);
        return false;
    }

    /// <summary>Alle Original-Addons, die die Spiel-UI-Elemente ausblenden können (ohne Doppelte).</summary>
    private static List<string> AllAddons()
    {
        var list = new List<string>();
        foreach (var w in Windows)
            foreach (var a in w.NativeAddons)
                if (!list.Contains(a)) list.Add(a);
        return list;
    }

    /// <summary>Gil in der kombinierten Kommandoleiste aktiv (blendet die Original-Gil-Anzeige aus)?</summary>
    public static bool CombinedGilActive => Cfg.Enabled && Visibility.CombinedActive && Cfg.CombinedGil;

    /// <summary>
    /// Soll das Original-Addon gerade ausgeblendet sein? Das eigene Element ersetzt es oder ist „Aus“, oder eine Kombi-Variante
    /// zeigt den Inhalt mit (Gil im Hauptmenü bzw. in der kombinierten Leiste, Inventar im Hauptmenü).
    /// </summary>
    public static bool HideAddon(string addon)
    {
        foreach (var w in Windows)
            if (Array.IndexOf(w.NativeAddons, addon) >= 0 && (HideNative(w) || ComboOf(w) != null))
                return true;
        return addon switch
        {
            "_Money" => MainMenuWindow.CombinesGil || CombinedGilActive,
            "_BagWidget" => MainMenuWindow.CombinesInventory,
            _ => false,
        };
    }

    public static bool HideNative(GameUiWindow w) => Cfg.Enabled && w.Settings.Mode != ElementMode.Original;

    public static bool HideOnlyActive(string key) => Cfg.Enabled && Cfg.GameUi.HideOnly.Contains(key);

    private static List<string> lifecycleAddons = new();

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null) return;
        var name = args.AddonName;
        if (!Hides(name)) return;
        if (NativeHide.Hide(addon, name, "gameui")) HiddenByUs.Add(name);
    }

    private static void OnUpdate(IFramework framework)
    {
        foreach (var w in Windows)
            foreach (var a in w.NativeAddons)
                Apply(a, HideAddon(a), w.NativeRestorable);

        foreach (var (key, _, _, addons) in HideOnly)
        {
            var hide = HideOnlyActive(key);
            if (key == "jobgauge")
                ApplyJobGauges(hide);
            else
                foreach (var a in addons)
                    Apply(a, hide, true);
        }
    }

    private static void Apply(string name, bool hide, bool restorable)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        Apply(addon, name, hide, restorable);
    }

    private static void Apply(AtkUnitBase* addon, string name, bool hide, bool restorable)
    {
        if (addon == null)
        {
            if (!hide)
            {
                HiddenByUs.Remove(name);
                NativeHide.Forget(name, "gameui");
            }
            return;
        }

        if (hide)
        {
            if (NativeHide.Hide(addon, name, "gameui")) HiddenByUs.Add(name);
        }
        else
        {
            NativeHide.Release(addon, name, "gameui");
            if (HiddenByUs.Remove(name) && restorable)
                addon->IsVisible = true;
        }
    }

    /// <summary>Jobanzeigen heißen je Job anders (JobHudPLD0, JobHudWHM0 …): alle geladenen Addons mit diesem Namensanfang.</summary>
    private static void ApplyJobGauges(bool hide)
    {
        if (!hide && HiddenByUs.Count == 0) return;
        var mgr = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
        if (mgr == null) return;
        var list = mgr->AllLoadedUnitsList;
        for (var i = 0; i < list.Count; i++)
        {
            var a = list.Entries[i].Value;
            if (a == null) continue;
            var name = a->NameString;
            if (!name.StartsWith("JobHud", StringComparison.Ordinal)) continue;
            Apply(a, name, hide, true);
        }
    }

    public static void Dispose()
    {
        if (initialized)
        {
            Plugin.Framework.Update -= OnUpdate;
            NativeHide.Unregister(lifecycleAddons, OnPreDraw);
        }
        initialized = false;
        foreach (var w in Windows)
            foreach (var a in w.NativeAddons)
                Apply(a, false, w.NativeRestorable);
        foreach (var (key, _, _, addons) in HideOnly)
        {
            if (key == "jobgauge") ApplyJobGauges(false);
            foreach (var a in addons) Apply(a, false, true);
        }

        Chat.ChatInput.Dispose();
        Chat.ChatLog.Dispose();
        Windows.Clear();
        Combos.Clear();
    }
}
