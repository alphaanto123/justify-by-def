using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using DalamudAgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.GameWindows;

/// <summary>
/// Leitet ein Original-Spielfenster auf ein Simplify-Fenster um (verallgemeinert aus dem Journal): Agent-PreShow und
/// Addon-PreOpen/PreShow werden verhindert, sichtbare Addons in PreDraw versteckt, im nächsten Tick Addons versteckt und
/// Agents deaktiviert; dann <c>onIntercept</c>. <see cref="AllowOriginalOnce"/> lässt das Original einmal durch (Rückweg),
/// solange es danach offen bleibt, greift die Umleitung nicht ein. <c>skip</c> (optional) erlaubt Ausnahmen, z. B. wenn
/// ein Händlerfenster das Inventar öffnet.
/// </summary>
public sealed unsafe class NativeRedirect : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly Func<bool> replacing;
    private readonly Action<string> onIntercept;
    private readonly DalamudAgentId[] agents;
    private readonly string[] addons;
    private readonly Func<bool>? skip;
    private readonly string name;
    private long allowUntil;
    private bool originalSession;
    private string? pending;
    private DateTime lastIntercept = DateTime.MinValue;

    /// <summary>Solange true, greift die Umleitung nicht (z. B. das Original läuft bewusst unsichtbar im Hintergrund).</summary>
    public Func<bool>? Suspended { get; set; }

    /// <summary>Wird aufgerufen, solange das Original sichtbar ist (z. B. eigenes Fenster schließen).</summary>
    public Action? OnOriginalVisible { get; set; }

    public NativeRedirect(string name, Func<bool> replacing, Action<string> onIntercept, DalamudAgentId[] agents, string[] addons, Func<bool>? skip = null)
    {
        this.name = name;
        this.replacing = replacing;
        this.onIntercept = onIntercept;
        this.agents = agents;
        this.addons = addons;
        this.skip = skip;
        Plugin.Framework.Update += OnUpdate;
        foreach (var a in agents) Plugin.AgentLifecycle.RegisterListener(AgentEvent.PreShow, a, OnAgentPreShow);
        foreach (var a in addons)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreOpen, a, OnAddonPreventable);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreShow, a, OnAddonPreventable);
        }

        // PreDraw global anmelden: namensgebundene Listener sehen das ERSTE Bild eines neu erzeugten Addons nicht
        // (Messprotokoll Charakterfenster) – genau dieses Bild blitzte auf
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, OnAddonPreDraw);
    }

    /// <summary>Umleitung greift gerade (eingeschaltet, kein Rückweg offen, keine Ausnahme).</summary>
    public bool Replacing => !(Suspended?.Invoke() ?? false) && replacing() && Environment.TickCount64 > allowUntil && !originalSession && !(skip?.Invoke() ?? false);

    /// <summary>Original einmal durchlassen (Knopf „Original öffnen“).</summary>
    public void AllowOriginalOnce() => allowUntil = Environment.TickCount64 + 1500;

    /// <summary>Original öffnen: einmal durchlassen und den ersten Agent zeigen.</summary>
    public void OpenOriginal()
    {
        AllowOriginalOnce();
        if (agents.Length == 0) return;
        var agent = Agent(agents[0]);
        if (agent != null) agent->Show();
    }

    /// <summary>Ist eines der Original-Addons sichtbar?</summary>
    public bool OriginalVisible()
    {
        foreach (var a in addons)
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(a).Address;
            if (addon != null && addon->IsVisible) return true;
        }

        return false;
    }

    internal static AgentInterface* Agent(DalamudAgentId id)
    {
        if (!Enum.TryParse<FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentId>(id.ToString(), out var cs)) return null;
        var module = AgentModule.Instance();
        return module == null ? null : module->GetAgentByInternalId(cs);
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
        pending ??= $"{args.AddonName}.{type}";
    }

    private void OnAddonPreDraw(AddonEvent type, AddonArgs args)
    {
        if (Array.IndexOf(addons, args.AddonName) < 0 || !Replacing) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsVisible) return;
        addon->IsVisible = false;
        pending ??= $"{args.AddonName}.PreDraw";
    }

    private void OnUpdate(IFramework framework)
    {
        var visible = OriginalVisible();
        if (visible) OnOriginalVisible?.Invoke();

        if (allowUntil != 0)
        {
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
        pending = null;

        foreach (var a in addons)
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(a).Address;
            if (addon != null && addon->IsVisible) addon->IsVisible = false;
        }

        foreach (var id in agents)
        {
            var agent = Agent(id);
            if (agent != null && agent->IsAgentActive()) agent->Hide();
        }

        // Ladebildschirm/Gebietswechsel: das Spiel stellt seine Fenster wieder her – das ist kein Öffnen-Wunsch des Spielers
        if (SharedUi.LoadingScreen.Active)
        {
            Plugin.Log.Debug($"[Simplify] Original „{name}“ im Ladebildschirm unterdrückt ({source})");
            return;
        }

        var now = DateTime.UtcNow;
        if (now - lastIntercept < Debounce) return;
        lastIntercept = now;
        Plugin.Log.Debug($"[Simplify] Original „{name}“ ersetzt ({source})");
        onIntercept(source);
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        foreach (var a in agents) Plugin.AgentLifecycle.UnregisterListener(AgentEvent.PreShow, a, OnAgentPreShow);
        foreach (var a in addons)
        {
            Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreOpen, a, OnAddonPreventable);
            Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreShow, a, OnAddonPreventable);
        }

        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, OnAddonPreDraw);
    }

    /// <summary>Ist eines der Addons geladen und sichtbar? (für <c>skip</c>-Ausnahmen)</summary>
    public static bool AnyVisible(IEnumerable<string> names)
    {
        foreach (var n in names)
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(n).Address;
            if (addon != null && addon->IsVisible) return true;
        }

        return false;
    }
}
