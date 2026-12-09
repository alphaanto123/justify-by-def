using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Simplify.Hud;

/// <summary>
/// Diagnose (im NPC-Gespräch kein Fenster, festgesteckt): Dauert ein Gespräch/Ereignis länger als
/// 3 s, wird einmal eine Liste aller geladenen Spielfenster mit Sichtbarkeit, Deckkraft, Position und den Besitzern
/// unseres Verbergens geschrieben (logs\stuckdump_*.txt), dazu alle offenen Simplify-Fenster. Auch per /simplify fenster.
/// </summary>
public static unsafe class StuckDiag
{
    private static string dir = "";
    private static WindowSystem? windows;
    private static long occupiedSince;
    private static bool dumpedThisEvent;
    private static int dumps;
    private static string lastWatched = "";
    private static long watchedChanged;
    private const int MaxDumps = 8;

    public static void Init(string diagDir, WindowSystem ws)
    {
        dir = diagDir;
        windows = ws;
        Plugin.Framework.Update += OnUpdate;
    }

    public static void Dispose() => Plugin.Framework.Update -= OnUpdate;

    private static bool Occupied()
    {
        var c = Plugin.Condition;
        if (c[ConditionFlag.OccupiedInEvent] || c[ConditionFlag.OccupiedInQuestEvent] || c[ConditionFlag.OccupiedInCutSceneEvent]) return true;
        foreach (var n in Watched)
            if (Plugin.GameGui.GetAddonByName(n).Address != 0) return true;
        return false;
    }

    /// <summary>Gesprächs- und Auftragsfenster: solange eines geladen ist, zählt es als Gespräch.</summary>
    private static readonly string[] Watched = { "JournalAccept", "JournalResult", "Talk", "SelectString", "SelectIconString", "Request" };

    private static void OnUpdate(Dalamud.Plugin.Services.IFramework fw)
    {
        try
        {
            if (!Occupied())
            {
                lastWatched = "";
                occupiedSince = 0;
                dumpedThisEvent = false;
                return;
            }

            var now = Environment.TickCount64;
            if (occupiedSince == 0) occupiedSince = now;
            // Neues Gesprächs-/Auftragsfenster dazugekommen: 1 s später erneut schreiben
            var w = string.Join(",", Watched.Where(n => Plugin.GameGui.GetAddonByName(n).Address != 0));
            if (w != lastWatched)
            {
                lastWatched = w;
                watchedChanged = now;
                if (w.Length > 0) dumpedThisEvent = false;
                occupiedSince = Math.Min(occupiedSince, now - 2000);
            }
            if (dumpedThisEvent || now - occupiedSince < 3000 || dumps >= MaxDumps) return;
            dumpedThisEvent = true;
            Dump("Ereignis > 3 s");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Fenster-Diagnose fehlgeschlagen");
            dumps = MaxDumps;
        }
    }

    /// <summary>Messdatei schreiben; gibt den Pfad zurück.</summary>
    public static string Dump(string reason)
    {
        dumps++;
        var sb = new StringBuilder();
        sb.AppendLine($"Simplify {typeof(StuckDiag).Assembly.GetName().Version} – Fensterliste ({reason}) {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        var c = Plugin.Condition;
        var flags = Enum.GetValues<ConditionFlag>().Where(f => { try { return c[f]; } catch { return false; } }).Select(f => f.ToString());
        sb.AppendLine("Bedingungen: " + string.Join(", ", flags));
        sb.AppendLine($"Simplify aktiv: {Plugin.Configuration.Enabled}, Auftragsfenster ersetzen: {Plugin.Configuration.Journal.ReplaceQuestDialogs}, Spiel-UI verborgen: {Plugin.GameGui.GameUiHidden}");
        sb.AppendLine("Verborgen durch uns (NativeHide): " + NativeHide.DescribeOwners());
        sb.AppendLine();
        sb.AppendLine("Geladene Spielfenster: Name | sichtbar | bereit | Wurzel sichtbar/Alpha | x,y | Größe | Skal. | Flags | Besitzer");
        var mgr = RaptureAtkUnitManager.Instance();
        if (mgr != null)
        {
            ref var list = ref mgr->AtkUnitManager.AllLoadedUnitsList;
            var rows = new List<string>();
            for (var i = 0; i < list.Count; i++)
            {
                var a = list.Entries[i].Value;
                if (a == null) continue;
                var name = a->NameString;
                var r = a->RootNode;
                var root = r == null ? "-" : $"{(r->IsVisible() ? 1 : 0)}/{r->Alpha_2}";
                var size = r == null ? "-" : $"{r->Width}x{r->Height}";
                rows.Add($"{name} | {(a->IsVisible ? 1 : 0)} | {(a->IsReady ? 1 : 0)} | {root} | {a->X},{a->Y} | {size} | {a->Scale:0.##} | 0x{a->VisibilityFlags:X} | {NativeHide.OwnersOf(name)}");
            }

            // Sichtbare Nicht-HUD-Fenster zuerst
            foreach (var row in rows.OrderBy(x => x.StartsWith("_") ? 1 : 0).ThenBy(x => x)) sb.AppendLine(row);
        }

        // Knoten der Gesprächs-/Auftragsfenster
        foreach (var n in Watched)
        {
            var a = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)Plugin.GameGui.GetAddonByName(n).Address;
            if (a == null) continue;
            sb.AppendLine();
            sb.AppendLine($"Knoten {n}: Id | Typ | sichtbar | Alpha | x,y | Größe | Skal. | Bildschirm");
            var count = Math.Min((int)a->UldManager.NodeListCount, 80);
            for (var i = 0; i < count; i++)
            {
                var nd = a->UldManager.NodeList[i];
                if (nd == null) continue;
                sb.AppendLine($"  {nd->NodeId} | {nd->Type} | {(nd->IsVisible() ? 1 : 0)} | {nd->Alpha_2} | {nd->X:0},{nd->Y:0} | {nd->Width}x{nd->Height} | {nd->ScaleX:0.##} | {nd->ScreenX:0},{nd->ScreenY:0}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("Offene Simplify-Fenster:");
        if (windows != null)
            foreach (var w in windows.Windows.Where(w => w.IsOpen))
                sb.AppendLine($"  {w.WindowName}");

        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"stuckdump_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(path, sb.ToString());
        Plugin.Log.Information($"[Simplify] Fenster-Diagnose geschrieben: {path}");
        return path;
    }
}
