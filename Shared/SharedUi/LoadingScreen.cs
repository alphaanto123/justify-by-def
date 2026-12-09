using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SharedUi;

/// <summary>
/// Ladebildschirm / Gebietswechsel erkennen (gemeinsam für Simplify und Immersify, Karte und
/// Charakterfenster poppten im Ladebildschirm auf). Beim Gebietswechsel blendet das Spiel seine Fenster aus und wieder ein;
/// die Umleitungen der Originalfenster hielten das für einen Öffnen-Wunsch. Solange <see cref="Active"/> gilt (Wechsel läuft
/// oder ist erst kurz vorbei), öffnet keine Umleitung ein eigenes Fenster, und <see cref="HideWindows"/> blendet alle
/// ImGui-Fenster der Plugins aus (sie bleiben offen und erscheinen danach wieder).
/// <see cref="Layout.LayoutHub.Init"/> ruft <see cref="Init"/> automatisch auf.
/// </summary>
public static unsafe class LoadingScreen
{
    /// <summary>So lange nach dem Ende des Wechsels gilt der Ladebildschirm noch (das Spiel stellt seine Fenster danach wieder her).</summary>
    private const long GraceMs = 2500;

    /// <summary>Nachlauf nach dem Einloggen (Titel/Charakterauswahl → Spiel): das Spiel stellt dann noch länger Fenster her.</summary>
    private const long LoginGraceMs = 8000;

    private static readonly string[] LoadingAddons = { "NowLoading" };

    private sealed class Services
    {
        [PluginService] public IFramework Framework { get; set; } = null!;
        [PluginService] public ICondition Condition { get; set; } = null!;
        [PluginService] public IClientState ClientState { get; set; } = null!;
        [PluginService] public IObjectTable ObjectTable { get; set; } = null!;
        [PluginService] public IGameGui GameGui { get; set; } = null!;
    }

    private static Services? svc;
    private static long lastLoading;
    private static long lastLoggedOut;

    /// <summary>Ladebildschirm/Gebietswechsel läuft oder ist weniger als <see cref="GraceMs"/> vorbei.</summary>
    public static bool Active
    {
        get
        {
            if (svc == null) return false;
            if (LoadingNow()) lastLoading = Environment.TickCount64;
            var now = Environment.TickCount64;
            return (lastLoading != 0 && now - lastLoading < GraceMs) || (lastLoggedOut != 0 && now - lastLoggedOut < LoginGraceMs);
        }
    }

    /// <summary>Gerade im Wechsel (ohne Nachlauf).</summary>
    public static bool Loading => svc != null && LoadingNow();

    /// <summary>Plugin-Fenster während des Ladebildschirms nicht zeichnen (Nachlauf kürzer, damit nichts unnötig fehlt).</summary>
    public static bool HideWindows => svc != null && (LoadingNow() || (lastLoading != 0 && Environment.TickCount64 - lastLoading < 400));

    /// <summary>Statt <c>WindowSystem.Draw()</c>: zeichnet die Fenster nur außerhalb des Ladebildschirms.</summary>
    public static void Draw(Dalamud.Interface.Windowing.WindowSystem windows)
    {
        if (!HideWindows) windows.Draw();
    }

    public static void Init(IDalamudPluginInterface pluginInterface)
    {
        if (svc != null) return;
        try
        {
            var s = new Services();
            pluginInterface.Inject(s);
            svc = s;
            svc.Framework.Update += OnUpdate;
        }
        catch (Exception)
        {
            svc = null;
        }
    }

    public static void Dispose()
    {
        if (svc == null) return;
        try { svc.Framework.Update -= OnUpdate; }
        catch (Exception) { /* egal */ }
        svc = null;
    }

    private static void OnUpdate(IFramework framework)
    {
        if (LoadingNow()) lastLoading = Environment.TickCount64;
    }

    private static bool LoadingNow()
    {
        var s = svc!;
        try
        {
            if (s.Condition[ConditionFlag.BetweenAreas] || s.Condition[ConditionFlag.BetweenAreas51]) return true;
            // Titel, Charakterauswahl, Einloggen: zählt wie ein Ladebildschirm (Karte und Inventar gingen nach dem Spielstart auf)
            if (!s.ClientState.IsLoggedIn)
            {
                lastLoggedOut = Environment.TickCount64;
                return true;
            }

            if (s.ObjectTable.LocalPlayer == null) return true;
            foreach (var name in LoadingAddons)
            {
                var addon = (AtkUnitBase*)s.GameGui.GetAddonByName(name).Address;
                if (addon != null && addon->IsVisible) return true;
            }
        }
        catch (Exception)
        {
            // im Zweifel: kein Ladebildschirm
        }

        return false;
    }
}
