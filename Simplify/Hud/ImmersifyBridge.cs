using System;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Simplify.Hud;

/// <summary>
/// Optionale Verbindung zu Immersify: Ist dort „Doppeltipp = Sprint“ aktiv, zeigt das Sprint-Feld in den Kommandoleisten
/// die Taste („2×Shift“) und leuchtet beim Doppeltipp auf. Ohne Immersify passiert nichts.
/// </summary>
public sealed class ImmersifyBridge : IDisposable
{
    private readonly ICallGateSubscriber<string> sprintKey;
    private readonly ICallGateSubscriber<object> sprint;
    private DateTime nextPoll = DateTime.MinValue;

    /// <summary>Taste für den Doppeltipp-Sprint, leer = nicht aktiv bzw. Immersify nicht geladen.</summary>
    public static string SprintKey { get; private set; } = string.Empty;

    public ImmersifyBridge()
    {
        sprintKey = Plugin.PluginInterface.GetIpcSubscriber<string>("Immersify.SprintKey.v1");
        sprint = Plugin.PluginInterface.GetIpcSubscriber<object>("Immersify.Sprint.v1");
        sprint.Subscribe(OnSprint);
        Plugin.Framework.Update += OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        if (now < nextPoll) return;
        nextPoll = now.AddSeconds(1);
        try
        {
            SprintKey = sprintKey.InvokeFunc() ?? string.Empty;
        }
        catch (Exception)
        {
            // Immersify nicht geladen oder ältere Version ohne Schnittstelle
            SprintKey = string.Empty;
        }
    }

    private static void OnSprint() => SlotFlash.TriggerSprint();

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        try { sprint.Unsubscribe(OnSprint); }
        catch (Exception) { /* ignorieren */ }
        SprintKey = string.Empty;
    }
}
