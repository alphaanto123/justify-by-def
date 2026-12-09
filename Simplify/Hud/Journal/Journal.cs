using SharedUi;
using SharedUi.Layout;
using Dalamud.Interface.Windowing;

namespace Simplify.Hud.Journal;

/// <summary>
/// Einstieg des Simplify-Journals: Fenster, Anmeldung im Layout-Editor (Bereich „Journal“), Umleitung des Original-Journals
/// und Einstellungsseite. Plugin.cs ruft nur <see cref="Init"/> und <see cref="Dispose"/> auf.
/// </summary>
public static class JournalUi
{
    public static JournalWindow? Window { get; private set; }
    private static JournalNative? native;
    private static Dalamud.Plugin.Ipc.ICallGateProvider<uint[]>? hiddenIpc;

    /// <summary>
    /// IPC für Mapify (Auftragsliste): im Journal ausgeblendete Aufträge, inkl. im Spiel ausgeblendeter.
    /// Auftrag = kurze Quest-Id (RowId − 0x10000), Freibrief = 0x80000000 | LeveId. Journal aus = leeres Array.
    /// </summary>
    public const string HiddenQuestsIpc = "Simplify.Journal.HiddenQuests.v1";

    public static void Init(WindowSystem windows)
    {
        Loc.Add(JournalText.English);
        Window = new JournalWindow();
        windows.AddWindow(Window);
        GameWindows.QuestDialogs.Init(windows); // Auftragsfenster (Annahme/Abschluss)
        LayoutHub.Register(Window.ToLayoutElement());
        native = new JournalNative(Window);
        try
        {
            hiddenIpc = Plugin.PluginInterface.GetIpcProvider<uint[]>(HiddenQuestsIpc);
            hiddenIpc.RegisterFunc(HiddenQuests);
        }
        catch (System.Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] IPC für ausgeblendete Aufträge nicht verfügbar");
        }
    }

    /// <summary>Wird bei jedem Ein-/Ausblenden erhöht; die Auftragsliste liest dann sofort neu.</summary>
    public static int HiddenRevision { get; private set; }

    public static void MarkHiddenChanged() => HiddenRevision++;

    /// <summary>Ausgeblendete Aufträge für die Auftragsliste (direkt im selben Plugin, ohne IPC).</summary>
    public static uint[] HiddenQuestIds() => HiddenQuests();

    /// <summary>
    /// Namen ausgeblendeter Freibriefe (kleingeschrieben): In der Auftragsliste trägt ein Freibrief nicht die Leve-Id, deshalb
    /// gleicht sie Freibriefe zusätzlich über den Namen ab.
    /// </summary>
    public static System.Collections.Generic.HashSet<string> HiddenLeveNames()
    {
        var set = new System.Collections.Generic.HashSet<string>();
        var cfg = Plugin.Configuration;
        if (!cfg.Enabled || !cfg.Journal.Enabled) return set;
        JournalData.Refresh();
        foreach (var q in JournalData.Active)
            if (q.IsLeve && q.Hidden && q.NameLower.Length > 0) set.Add(q.NameLower.Trim());
        return set;
    }

    private static uint[] HiddenQuests()
    {
        var cfg = Plugin.Configuration;
        if (!cfg.Enabled || !cfg.Journal.Enabled) return System.Array.Empty<uint>();
        var list = new System.Collections.Generic.List<uint>();
        foreach (var key in cfg.Journal.HiddenQuests)
        {
            if (key.Length < 2 || !uint.TryParse(key[1..], out var id)) continue;
            list.Add(key[0] == 'l' ? 0x80000000u | id : id);
        }

        JournalData.Refresh();
        foreach (var q in JournalData.Active)
        {
            if (!q.GameHidden) continue;
            var v = q.IsLeve ? 0x80000000u | q.Id : q.Id;
            if (!list.Contains(v)) list.Add(v);
        }

        return list.ToArray();
    }

    public static void Dispose()
    {
        GameWindows.QuestDialogs.Dispose();
        hiddenIpc?.UnregisterFunc();
        hiddenIpc = null;
        native?.Dispose();
        native = null;
        LayoutHub.Unregister(JournalWindow.ElementId);
        Window = null;
    }

    public static void Toggle()
    {
        if (Window != null) Window.IsOpen = !Window.IsOpen;
    }
}
