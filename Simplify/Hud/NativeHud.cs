using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud;

/// <summary>
/// Blendet die Original-Anzeigen des Spiels aus, die Simplify ersetzt, und stellt sie wieder her,
/// sobald die Option aus ist oder das Plugin entladen wird. Das Spiel schaltet seine Addons
/// gelegentlich selbst wieder sichtbar (Zonenwechsel, HUD-Layout), deshalb wird jeden Frame geprüft.
/// Tastenbelegungen der Kommandoleisten funktionieren auch bei ausgeblendeten Original-Leisten.
/// </summary>
public sealed unsafe class NativeHud : IDisposable
{
    private readonly List<(string Addon, Func<bool> Hide)> targets = new();
    private readonly HashSet<string> hiddenByUs = new();

    public NativeHud()
    {
        var cfg = () => Plugin.Configuration;
        targets.Add(("_ParameterWidget", () => Visibility.AnyVitals && cfg().HideNativeVitals));
        targets.Add(("_LimitBreak", () => Visibility.AnyLimitBreak && cfg().HideNativeLimitBreak));
        // ScenarioTree, QuestRedoHud, _ToDoList blendet seit 0.1.41 Mapify aus (Auftragsliste umgezogen)
        // Statuseffekte: _Status = alles zusammen, _StatusCustom0/1/2 = getrennt (positiv/negativ/andere)
        bool HideStatus() => Visibility.CombinedActive && StatusEffects.Active && cfg().HideNativeStatus;
        targets.Add(("_Status", () => HideStatus() && cfg().StatusBuffArea != StatusArea.Off && cfg().StatusDebuffArea != StatusArea.Off
                                      && cfg().StatusOtherArea != StatusArea.Off));
        targets.Add(("_StatusCustom0", () => HideStatus() && cfg().StatusBuffArea != StatusArea.Off));
        targets.Add(("_StatusCustom1", () => HideStatus() && cfg().StatusDebuffArea != StatusArea.Off));
        targets.Add(("_StatusCustom2", () => HideStatus() && cfg().StatusOtherArea != StatusArea.Off));
        targets.Add(("_StatusCustom3", () => HideStatus() && cfg().StatusOtherArea != StatusArea.Off));
        targets.Add(("_Exp", () => Visibility.AnyExp && cfg().HideNativeExp));
        for (var i = 0; i < 10; i++)
        {
            var bar = i;
            var name = i == 0 ? "_ActionBar" : $"_ActionBar{i:00}";
            targets.Add((name, () => Visibility.ReplacesBar(bar) && cfg().HideNativeHotbars));
        }

        // Im HUD-Layout des Spiels die Rahmen genau der Elemente ausblenden, die Simplify gerade ersetzt
        foreach (var (name, hide) in targets)
            SharedUi.NativeHud.HudLayoutFilter.Hide(name, hide);

        // Optional auch Leisten, die im Spiel ausgeschaltet sind (z. B. Kommandomenü 3–10, Kreuz-Kommandomenü ohne Controller).
        // Im HUD-Layout sind alle Leisten-Addons unsichtbar, deshalb zählt der letzte Zustand vor dem Öffnen.
        foreach (var name in InactiveCandidates)
        {
            var n = name;
            SharedUi.NativeHud.HudLayoutFilter.Hide(n, () => Plugin.Configuration.HudLayoutHideInactive && lastVisible.TryGetValue(n, out var v) && !v);
        }

        RegisterCounterparts();
        Plugin.Framework.Update += OnUpdate;
        // Direkt vor dem Zeichnen noch einmal verbergen: das Spiel macht manche Originale zwischen Framework-Update und Zeichnen
        // wieder sichtbar (sonst blitzen sie einen Frame lang auf)
        lifecycleAddons = targets.Select(t => t.Item1).Distinct().ToList();
        NativeHide.Register(lifecycleAddons, OnPreDraw);
    }

    private List<string> lifecycleAddons = new();

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null) return;
        var name = args.AddonName;
        foreach (var (n, hide) in targets)
        {
            if (n != name || !hide()) continue;
            if (NativeHide.Hide(addon, name, "nativehud")) hiddenByUs.Add(name);
            return;
        }
    }

    /// <summary>
    /// Simplify-Gegenstücke der Originale für den Layout-Editor (Bereich „HUD“): Original einschalten = Simplify-Variante
    /// aus. Leisten im kombinierten Element und Statuseffekte lassen sich dort nicht einzeln umschalten.
    /// </summary>
    private static void RegisterCounterparts()
    {
        var cfg = () => Plugin.Configuration;
        for (var i = 0; i < 10; i++)
        {
            var bar = i;
            NativeLayout.AddCounterpart(i == 0 ? "_ActionBar" : $"_ActionBar{i:00}",
                () => Visibility.ReplacesBar(bar) && cfg().HideNativeHotbars,
                on =>
                {
                    cfg().Bars[bar].Enabled = on;
                    if (on) cfg().HotbarsEnabled = cfg().HideNativeHotbars = true;
                },
                () => !Visibility.InCombined(bar) && bar < cfg().Bars.Count);
        }

        NativeLayout.AddCounterpart("_ParameterWidget", () => Visibility.AnyVitals && cfg().HideNativeVitals, on =>
        {
            if (Visibility.CombinedActive) cfg().CombinedVitals = on;
            if (!on || !Visibility.CombinedActive) cfg().VitalsEnabled = on;
            if (on) cfg().HideNativeVitals = true;
        });
        NativeLayout.AddCounterpart("_Exp", () => Visibility.AnyExp && cfg().HideNativeExp, on =>
        {
            if (Visibility.CombinedActive) cfg().CombinedExp = on;
            if (!on || !Visibility.CombinedActive) cfg().ExpEnabled = on;
            if (on) cfg().HideNativeExp = true;
        });
        NativeLayout.AddCounterpart("_LimitBreak", () => Visibility.AnyLimitBreak && cfg().HideNativeLimitBreak, on =>
        {
            cfg().VitalsShowLimitBreak = on;
            if (Visibility.CombinedActive) cfg().CombinedLimitBreak = on;
            if (on) cfg().HideNativeLimitBreak = true;
        }, () => Visibility.AnyVitals);
    }

    /// <summary>Ersetzt Simplify dieses Original-Addon gerade (Bedingung aus <see cref="targets"/>)?</summary>
    public bool Replaces(string addon)
    {
        foreach (var (name, hide) in targets)
        {
            if (name != addon) continue;
            try
            {
                if (hide()) return true;
            }
            catch (Exception)
            {
                // ignorieren
            }
        }

        return false;
    }

    /// <summary>Für die Einstellungsseite: welche Original-Anzeigen gerade von Simplify versteckt werden.</summary>
    public IReadOnlyCollection<string> Hidden => hiddenByUs;

    private static readonly string[] InactiveCandidates =
    {
        "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04", "_ActionBar05", "_ActionBar06", "_ActionBar07",
        "_ActionBar08", "_ActionBar09", "_ActionBarEx", "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR",
    };

    /// <summary>Sichtbarkeit der Leisten-Addons im normalen Spiel (zuletzt gesehen, außerhalb des HUD-Layouts).</summary>
    private readonly Dictionary<string, bool> lastVisible = new();

    private void TrackVisibility()
    {
        var layout = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("_HudLayoutScreen").Address;
        if (layout != null && layout->IsVisible) return;
        if (Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.OccupiedInCutSceneEvent] ||
            Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.WatchingCutscene78] ||
            Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || Plugin.ClientState.IsGPosing)
            return;
        foreach (var name in InactiveCandidates)
        {
            if (hiddenByUs.Contains(name)) continue; // von Simplify versteckt: nicht als „aus“ werten
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            lastVisible[name] = a != null && a->IsVisible;
        }
    }

    private void OnUpdate(IFramework framework)
    {
        TrackVisibility();
        foreach (var (name, hide) in targets)
            Apply(name, hide());
    }

    private void Apply(string name, bool hide)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        if (addon == null)
        {
            if (!hide)
            {
                hiddenByUs.Remove(name);
                NativeHide.Forget(name, "nativehud");
            }
            return;
        }

        if (hide)
        {
            if (NativeHide.Hide(addon, name, "nativehud")) hiddenByUs.Add(name);
        }
        else
        {
            NativeHide.Release(addon, name, "nativehud");
            if (hiddenByUs.Remove(name))
                addon->IsVisible = true;
        }
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        NativeHide.Unregister(lifecycleAddons, OnPreDraw);
        foreach (var (name, _) in targets)
            Apply(name, false);
    }
}
