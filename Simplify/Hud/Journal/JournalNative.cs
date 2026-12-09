using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Hooking;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Journal;

/// <summary>
/// Leitet das Original-Journal (Agent QuestJournal, Addon „Journal“) auf das Simplify-Journal um, solange
/// <see cref="JournalSettings.ReplaceNative"/> an ist. Wie bei der Mapify-Karte: Einblenden verhindern, im nächsten Tick
/// Addon verstecken und Agent deaktivieren, dann unser Fenster umschalten. OpenForQuest (Auftragsliste → „Journal“) wird
/// abgefangen, damit unser Journal den gewünschten Auftrag auswählt. „Im Original öffnen“ lässt das Original einmal durch.
/// </summary>
public sealed unsafe class JournalNative : IDisposable
{
    private sealed class Services
    {
        [PluginService] public IAgentLifecycle AgentLifecycle { get; private set; } = null!;
        [PluginService] public IGameInteropProvider Interop { get; private set; } = null!;
    }

    private const string Addon = "Journal";
    private const string AddonDetail = "JournalDetail";
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private static JournalNative? instance;
    private static long allowUntil;
    /// <summary>Das Original-Journal wurde bewusst geöffnet und ist noch offen: nicht eingreifen, bis es zu ist.</summary>
    private static bool originalSession;

    private readonly Services svc = new();
    private readonly JournalWindow window;
    private string? pending;
    private (ushort Id, bool Leve)? pendingQuest;
    private DateTime lastIntercept = DateTime.MinValue;

    private delegate void OpenForQuestDelegate(AgentQuestJournal* agent, uint questId, uint type, ushort a4, bool keepOpen);
    private Hook<OpenForQuestDelegate>? openHook;

    public JournalNative(JournalWindow window)
    {
        instance = this;
        this.window = window;
        Plugin.PluginInterface.Inject(svc);
        Plugin.Framework.Update += OnUpdate;
        svc.AgentLifecycle.RegisterListener(AgentEvent.PreShow, Dalamud.Game.Agent.AgentId.QuestJournal, OnAgentPreShow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreOpen, Addon, OnAddonPreventable);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreShow, Addon, OnAddonPreventable);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Addon, OnAddonPreDraw);

        try
        {
            openHook = svc.Interop.HookFromAddress<OpenForQuestDelegate>((nint)AgentQuestJournal.MemberFunctionPointers.OpenForQuest, OpenForQuestDetour);
            openHook.Enable();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] OpenForQuest-Hook fehlgeschlagen, Aufträge aus der Auftragsliste werden nicht ausgewählt");
        }
    }

    private static bool Replacing => Plugin.Configuration.Enabled && JournalSettings.Active && Plugin.Configuration.Journal.ReplaceNative
                                     && Environment.TickCount64 > allowUntil && !originalSession;

    /// <summary>Original-Journal einmal durchlassen (Knopf „Im Original öffnen“, /simplify journal original).</summary>
    public static void AllowOriginalOnce() => allowUntil = Environment.TickCount64 + 1500;

    /// <summary>Simplify-Journal mit einem Auftrag öffnen (z. B. von der Auftragsliste in Mapify per IPC).</summary>
    public static void Open(ushort questId, bool leve)
    {
        if (instance == null) return;
        instance.window.Open(questId, leve);
    }

    private void OpenForQuestDetour(AgentQuestJournal* agent, uint questId, uint type, ushort a4, bool keepOpen)
    {
        if (Replacing)
        {
            try
            {
                // Aufträge kommen je nach Aufrufer mit oder ohne 0x10000 (Quest-Zeile), Freibriefe als Leve-Id
                var id = type != 2 ? questId & 0xFFFF : questId;
                pendingQuest = ((ushort)id, type == 2);
                pending ??= "OpenForQuest";
                Plugin.Log.Information($"[Simplify] OpenForQuest abgefangen: Id {questId} (0x{questId:X}), Typ {type}");
                return;
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "[Simplify] OpenForQuest nicht auswertbar");
            }
        }

        openHook!.Original(agent, questId, type, a4, keepOpen);
    }

    private void OnAgentPreShow(AgentEvent type, AgentArgs args)
    {
        if (!Replacing) return;
        args.PreventOriginal();
        pending ??= "Agent.PreShow";
    }

    private void OnAddonPreventable(AddonEvent type, AddonArgs args)
    {
        if (!Replacing) return;
        args.PreventOriginal();
        pending ??= $"Journal.{type}";
    }

    private void OnAddonPreDraw(AddonEvent type, AddonArgs args)
    {
        if (!Replacing) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsVisible) return;
        addon->IsVisible = false;
        pending ??= "Journal.PreDraw";
    }

    private void OnUpdate(IFramework framework)
    {
        // Ist das Original-Journal sichtbar (bewusst geöffnet oder Ersetzen aus), weicht unser Journal aus
        {
            var orig = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Addon).Address;
            var shown = orig != null && orig->IsVisible;
            if (shown && window.IsOpen && !SharedUi.Layout.LayoutHub.IsEditingElement(JournalWindow.ElementId)) window.IsOpen = false;
        }

        if (allowUntil != 0)
        {
            var orig = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Addon).Address;
            var visible = orig != null && orig->IsVisible;
            if (Environment.TickCount64 <= allowUntil)
            {
                if (visible) originalSession = true;
            }
            else
            {
                originalSession &= visible;
                if (!originalSession) allowUntil = 0;
            }
        }

        if (pending == null) return;
        var source = pending;
        var quest = pendingQuest;
        pending = null;
        pendingQuest = null;

        foreach (var name in new[] { Addon, AddonDetail })
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (addon != null && addon->IsVisible) addon->IsVisible = false;
        }

        var agent = AgentQuestJournal.Instance();
        if (agent != null && agent->IsAgentActive()) agent->Hide();

        // Ladebildschirm/Gebietswechsel: das Spiel stellt seine Fenster wieder her – das ist kein Öffnen-Wunsch des Spielers
        if (SharedUi.LoadingScreen.Active)
        {
            Plugin.Log.Debug($"[Simplify] Journal im Ladebildschirm unterdrückt ({source})");
            return;
        }

        var now = DateTime.UtcNow;
        if (now - lastIntercept < Debounce && quest == null) return;
        lastIntercept = now;

        if (quest is { } q)
            window.Open(q.Id, q.Leve);
        else
            window.Toggle();
        Plugin.Log.Debug($"[Simplify] Original-Journal ersetzt ({source}), Journal {(window.IsOpen ? "offen" : "zu")}");
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        svc.AgentLifecycle.UnregisterListener(AgentEvent.PreShow, Dalamud.Game.Agent.AgentId.QuestJournal, OnAgentPreShow);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreOpen, Addon, OnAddonPreventable);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreShow, Addon, OnAddonPreventable);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Addon, OnAddonPreDraw);
        openHook?.Dispose();
        instance = null;
    }
}
