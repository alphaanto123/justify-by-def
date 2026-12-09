using System;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Ipc;

namespace Immersify;

/// <summary>
/// IPC für andere Plugins (z. B. Simplify): welche Taste per Doppeltipp sprintet und wann es passiert ist.
/// <list type="bullet">
/// <item>Func „Immersify.SprintKey.v1“ → kurzer Tastenname in der UI-Sprache, leer wenn Gehen-per-Taste oder Doppeltipp-Sprint aus ist.</item>
/// <item>Message „Immersify.Sprint.v1“ (ohne Argumente) im Moment, in dem der Doppeltipp Sprint auslöst.</item>
/// </list>
/// </summary>
internal static class SprintIpc
{
    private static ICallGateProvider<string>? keyP;
    private static ICallGateProvider<object>? sprintP;

    public static void Init()
    {
        try
        {
            keyP = Plugin.PluginInterface.GetIpcProvider<string>("Immersify.SprintKey.v1");
            keyP.RegisterFunc(SprintKey);
            sprintP = Plugin.PluginInterface.GetIpcProvider<object>("Immersify.Sprint.v1");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Immersify] Sprint-IPC nicht verfügbar");
        }
    }

    public static void Dispose()
    {
        try { keyP?.UnregisterFunc(); }
        catch (Exception) { /* ignorieren */ }
        keyP = null;
        sprintP = null;
    }

    public static void NotifySprint()
    {
        try { sprintP?.SendMessage(); }
        catch (Exception) { /* niemand hört zu */ }
    }

    private static string SprintKey()
    {
        var cfg = Plugin.Configuration;
        if (!cfg.Enabled || !cfg.DoubleTapSprint || cfg.HoldKey == VirtualKey.NO_KEY) return "";
        return KeyName(cfg.HoldKey);
    }

    internal static string KeyName(VirtualKey key)
    {
        var en = SharedUi.Loc.English;
        return key switch
        {
            VirtualKey.SHIFT or VirtualKey.LSHIFT or VirtualKey.RSHIFT => "Shift",
            VirtualKey.CONTROL or VirtualKey.LCONTROL or VirtualKey.RCONTROL => en ? "Ctrl" : "Strg",
            VirtualKey.MENU or VirtualKey.LMENU or VirtualKey.RMENU => "Alt",
            VirtualKey.CAPITAL => en ? "Caps" : "Feststell",
            VirtualKey.SPACE => en ? "Space" : "Leertaste",
            VirtualKey.TAB => "Tab",
            _ => key.GetFancyName(),
        };
    }
}
