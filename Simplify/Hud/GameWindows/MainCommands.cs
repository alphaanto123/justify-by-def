using System;
using System.Collections.Generic;
using Dalamud.Game;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Simplify.Hud.GameWindows;

/// <summary>
/// Fängt Hauptmenü-Befehle (UIModule.ExecuteMainCommand: Hauptmenü, Tastenbelegung „Inventar“, „Charakter“ …) ab, damit ein
/// Simplify-Fenster genau den gewählten Befehl bedienen kann (z. B. „Schlüsselgegenstände“ öffnet sonst nur das Inventar).
/// Befehle werden über ihren ENGLISCHEN Namen aus dem Blatt MainCommand angemeldet (sprachunabhängig). Der Rückruf gibt
/// true zurück, wenn er den Befehl übernommen hat; dann läuft das Original nicht.
/// </summary>
public static unsafe class MainCommands
{
    private delegate void ExecuteDelegate(UIModule* module, uint id);

    private static Hook<ExecuteDelegate>? hook;
    private static readonly Dictionary<uint, List<Func<bool>>> Handlers = new();
    private static Dictionary<string, uint>? byName;
    /// <summary>Befehle, die gerade selbst durchgereicht werden (Original öffnen).</summary>
    private static uint passThrough;

    public static void Init()
    {
        if (hook != null) return;
        try
        {
            var vt = UIModule.StaticVirtualTablePointer;
            hook = Plugin.Interop.HookFromAddress<ExecuteDelegate>((nint)vt->ExecuteMainCommand, Detour);
            hook.Enable();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Hauptmenü-Befehle können nicht abgefangen werden");
        }
    }

    public static void Dispose()
    {
        hook?.Dispose();
        hook = null;
        Handlers.Clear();
    }

    /// <summary>Id eines Hauptmenü-Befehls über seinen englischen Namen (z. B. „Inventory“, „Key Items“), 0 = unbekannt.</summary>
    public static uint Find(string englishName)
    {
        if (byName == null)
        {
            byName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.MainCommand>(ClientLanguage.English))
                {
                    var n = row.Name.ExtractText();
                    if (n.Length > 0) byName.TryAdd(n, row.RowId);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "[Simplify] MainCommand-Blatt nicht lesbar");
            }
        }

        return byName.TryGetValue(englishName, out var id) ? id : 0;
    }

    /// <summary>Rückruf für einen Befehl anmelden (mehrere Namen möglich, erster gefundener zählt). Gibt die Id zurück (0 = nicht gefunden).</summary>
    public static uint Register(Func<bool> handler, params string[] englishNames)
    {
        foreach (var n in englishNames)
        {
            var id = Find(n);
            if (id == 0) continue;
            if (!Handlers.TryGetValue(id, out var list)) Handlers[id] = list = new List<Func<bool>>();
            list.Add(handler);
            return id;
        }

        Plugin.Log.Warning($"[Simplify] Hauptmenü-Befehl nicht gefunden: {string.Join(", ", englishNames)}");
        return 0;
    }

    public static void Unregister(Func<bool> handler)
    {
        foreach (var list in Handlers.Values) list.Remove(handler);
    }

    /// <summary>Befehl im Spiel ausführen, ohne dass Simplify ihn abfängt (Original öffnen).</summary>
    public static void ExecuteOriginal(uint id)
    {
        if (id == 0) return;
        var ui = UIModule.Instance();
        if (ui == null) return;
        passThrough = id;
        try
        {
            ui->ExecuteMainCommand(id);
        }
        finally
        {
            passThrough = 0;
        }
    }

    private static void Detour(UIModule* module, uint id)
    {
        try
        {
            if (id != passThrough && Handlers.TryGetValue(id, out var list))
            {
                foreach (var h in list)
                {
                    if (!h()) continue;
                    Plugin.Log.Debug($"[Simplify] Hauptmenü-Befehl {id} übernommen");
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"[Simplify] Hauptmenü-Befehl {id}");
        }

        hook!.Original(module, id);
    }
}
