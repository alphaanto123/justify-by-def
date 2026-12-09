using System;
using Dalamud.Hooking;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Mapify;

/// <summary>
/// Leitet die Original-Karte auf Mapify um und blendet die Original-Minimap aus.
///
/// Das Spiel lädt das Karten-Addon (AreaMap) einmal und blendet es danach nur noch ein und aus.
/// Je nach Weg (Taste M, Hauptmenü, Quest-Link) feuern daher unterschiedliche Ereignisse.
/// Wir hören auf alle, die das Einblenden ankündigen, verhindern das Original, merken uns
/// „Karte angefordert“ und reagieren genau einmal im nächsten Framework-Tick:
///   - Original-Addon verstecken und den Karten-Agent deaktivieren, damit der nächste Tastendruck
///     wieder als „Öffnen“ beim Spiel ankommt,
///   - Mapify-Karte umschalten (bzw. die angeforderte Zone öffnen).
/// </summary>
public sealed unsafe class NativeUiController : IDisposable
{
    private const string NaviMap = "_NaviMap";
    private const string AreaMap = "AreaMap";
    /// <summary>Server-Infoleiste oben rechts (FPS, Welt, Uhrzeit, Einträge anderer Plugins).</summary>
    private const string ServerInfo = "_DTR";
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly MapModule plugin;
    private bool naviHiddenByUs;
    private bool dtrHiddenByUs;
    private bool scenarioHiddenByUs, redoHiddenByUs, todoHiddenByUs;
    private string? pendingSource;
    private DateTime lastIntercept = DateTime.MinValue;

    // AgentMap.OpenMap abfangen: Dort steht, ob die Karte für einen Auftrag geöffnet wird (Auftragsliste, Journal, Simplify).
    // CurrentOpenMapInfo ist zum Zeitpunkt unseres Abfangens nicht verlässlich gefüllt.
    private delegate void OpenMapDelegate(AgentMap* agent, OpenMapInfo* info);
    private Hook<OpenMapDelegate>? openMapHook;
    private (MapType Type, uint MapId, uint QuestId, string Title, long Tick)? lastOpen;

    public NativeUiController(MapModule plugin)
    {
        this.plugin = plugin;
        MapModule.Framework.Update += OnFrameworkUpdate;
        MapModule.AgentLifecycle.RegisterListener(AgentEvent.PreShow, Dalamud.Game.Agent.AgentId.Map, OnMapAgentPreShow);
        MapModule.AddonLifecycle.RegisterListener(AddonEvent.PreOpen, AreaMap, OnAreaMapPreventable);
        MapModule.AddonLifecycle.RegisterListener(AddonEvent.PreShow, AreaMap, OnAreaMapPreventable);
        MapModule.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, AreaMap, OnAreaMapPreDraw);

        try
        {
            openMapHook = MapModule.Interop.HookFromAddress<OpenMapDelegate>((nint)AgentMap.MemberFunctionPointers.OpenMap, OpenMapDetour);
            openMapHook.Enable();
        }
        catch (Exception ex)
        {
            MapModule.Log.Warning(ex, "[Mapify] OpenMap-Hook fehlgeschlagen, Aufträge werden nicht zentriert");
        }
    }

    private void OpenMapDetour(AgentMap* agent, OpenMapInfo* info)
    {
        try
        {
            if (info != null)
            {
                lastOpen = (info->Type, info->MapId, info->QuestId, info->TitleString.ToString(), Environment.TickCount64);
                MapModule.Log.Debug($"[Mapify] OpenMap: Typ {info->Type}, Map {info->MapId}, Auftrag {info->QuestId}, „{info->TitleString}“");
            }
        }
        catch (Exception ex)
        {
            MapModule.Log.Debug(ex, "[Mapify] OpenMap-Daten nicht lesbar");
        }

        openMapHook!.Original(agent, info);
    }

    public void Dispose()
    {
        MapModule.Framework.Update -= OnFrameworkUpdate;
        MapModule.AgentLifecycle.UnregisterListener(AgentEvent.PreShow, Dalamud.Game.Agent.AgentId.Map, OnMapAgentPreShow);
        MapModule.AddonLifecycle.UnregisterListener(AddonEvent.PreOpen, AreaMap, OnAreaMapPreventable);
        MapModule.AddonLifecycle.UnregisterListener(AddonEvent.PreShow, AreaMap, OnAreaMapPreventable);
        MapModule.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, AreaMap, OnAreaMapPreDraw);
        openMapHook?.Dispose();
        SetAddonVisible(NaviMap, true, ref naviHiddenByUs);
        SetAddonVisible(ServerInfo, true, ref dtrHiddenByUs);
        SetAddonVisible("ScenarioTree", true, ref scenarioHiddenByUs);
        SetAddonVisible("QuestRedoHud", true, ref redoHiddenByUs);
        SetAddonVisible("_ToDoList", true, ref todoHiddenByUs);
    }

    private void OnMapAgentPreShow(AgentEvent type, AgentArgs args)
    {
        if (!MapModule.Configuration.MapReplacesNativeMap()) return;
        args.PreventOriginal();
        Request("Agent.PreShow");
    }

    private void OnAreaMapPreventable(AddonEvent type, AddonArgs args)
    {
        if (!MapModule.Configuration.MapReplacesNativeMap()) return;
        args.PreventOriginal();
        Request($"AreaMap.{type}");
    }

    private void OnAreaMapPreDraw(AddonEvent type, AddonArgs args)
    {
        if (!MapModule.Configuration.MapReplacesNativeMap()) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsVisible) return;

        // Letztes Sicherheitsnetz: Das Addon will gezeichnet werden → verstecken und übernehmen.
        addon->IsVisible = false;
        Request("AreaMap.PreDraw");
    }

    private void Request(string source)
    {
        pendingSource ??= source;
        MapModule.Log.Debug($"[Mapify] Karten-Anfrage abgefangen über {source}");
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        // Original-Minimap (nur solange unsere Minimap an ist; Layout-Editor „Original“ = unsere aus → Spiel-Minimap wieder sichtbar)
        SetAddonVisible(NaviMap, !MapModule.Configuration.MinimapEnabled, ref naviHiddenByUs);
        // Original-Infoleiste (die Infos stehen dann in der Info-Zeile der Minimap)
        SetAddonVisible(ServerInfo, !(MapModule.Configuration.MinimapEnabled && MapModule.Configuration.MinimapShowInfo), ref dtrHiddenByUs);
        // Auftragsliste ersetzt „Aktueller Hauptszenario-Auftrag“ und die Original-Auftragsliste
        var hideScenario = Quests.QuestListSettings.HideScenarioTree;
        SetAddonVisible("ScenarioTree", !hideScenario, ref scenarioHiddenByUs);
        SetAddonVisible("QuestRedoHud", !hideScenario, ref redoHiddenByUs);
        SetAddonVisible("_ToDoList", !Quests.QuestListSettings.HideToDoList, ref todoHiddenByUs);

        if (pendingSource == null) return;
        var source = pendingSource;
        pendingSource = null;

        var addon = (AtkUnitBase*)MapModule.GameGui.GetAddonByName(AreaMap).Address;
        if (addon != null && addon->IsVisible)
            addon->IsVisible = false;

        // Agent deaktivieren, damit das Spiel die Karte als „geschlossen“ betrachtet.
        var agent = AgentMap.Instance();
        var requested = agent != null ? agent->SelectedMapId : 0u;
        // Über einen Auftrag geöffnet (Auftragsliste, Journal …)? Dann zentrieren und hervorheben.
        uint questId = 0;
        string? questTitle = null;
        if (lastOpen is { } lo && Environment.TickCount64 - lo.Tick < 1500)
        {
            if (lo.MapId != 0) requested = lo.MapId;
            if (lo.QuestId != 0 && lo.Type is MapType.QuestLog or MapType.Centered)
            {
                questId = lo.QuestId;
                questTitle = lo.Title;
            }
        }
        else if (agent != null && agent->CurrentOpenMapInfo.Type is MapType.QuestLog or MapType.Centered)
            questId = agent->CurrentOpenMapInfo.QuestId;
        lastOpen = null;
        if (questId != 0)
            MapModule.Log.Information($"[Mapify] Karte für Auftrag {questId} „{questTitle}“ geöffnet, Map {requested}");
        if (agent != null && agent->IsAgentActive())
            agent->Hide();

        // Ladebildschirm/Gebietswechsel: das Spiel stellt seine Fenster wieder her – das ist kein Öffnen-Wunsch des Spielers
        if (SharedUi.LoadingScreen.Active)
        {
            MapModule.Log.Debug($"[Simplify] Karte im Ladebildschirm unterdrückt ({source})");
            return;
        }

        // Mehrere Ereignisse desselben Tastendrucks zählen nur einmal.
        var now = DateTime.UtcNow;
        if (now - lastIntercept < Debounce) return;
        lastIntercept = now;

        var window = plugin.MapWindow;
        var sameMap = requested == 0 || requested == MapModule.ClientState.MapId || requested == window.ShownMapId;
        if (window.IsOpen && sameMap && questId == 0)
            window.IsOpen = false;
        else
            window.Open(requested, questId, questTitle);

        MapModule.Log.Information($"[Mapify] Original-Karte ersetzt ({source}), Karte {(window.IsOpen ? "geöffnet" : "geschlossen")}, Map {requested}");
    }

    /// <summary>Addon aus- bzw. wieder einblenden; eingeblendet wird nur, was wir selbst versteckt haben.</summary>
    private static void SetAddonVisible(string name, bool visible, ref bool hiddenByUs)
    {
        if (visible && !hiddenByUs) return;
        var addon = (AtkUnitBase*)MapModule.GameGui.GetAddonByName(name).Address;
        if (addon == null) return;

        if (!visible)
        {
            if (addon->IsVisible)
            {
                addon->IsVisible = false;
                hiddenByUs = true;
            }
        }
        else
        {
            addon->IsVisible = true;
            hiddenByUs = false;
        }
    }
}
