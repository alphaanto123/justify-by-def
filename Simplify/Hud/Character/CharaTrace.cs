using System;
using System.IO;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Character;

/// <summary>
/// Messprotokoll für das Aufblitzen des Original-Charakterfensters. Wird bei Schließen/Übergabe
/// gestartet und schreibt 150 Bilder lang jede Zeichnung eines Spielfensters (PreDraw aller Addons außer HUD „_…“) und den
/// Zustand je Takt nach logs\charaflash_*.txt (max. 12 Dateien pro Sitzung). Eine Zeile in /xllog nennt den Dateinamen.
/// </summary>
public static unsafe class CharaTrace
{
    private static string? dir;
    private static StringBuilder? log;
    private static int framesLeft, files, tick;
    private static long start;
    private static string reason = "";

    public static void Init(string diagDir)
    {
        dir = diagDir;
        Plugin.Framework.Update += OnUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, OnAnyPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreShow, OnAnyEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreHide, OnAnyEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreOpen, OnAnyEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, OnAnyEvent);
    }

    public static void Dispose()
    {
        if (dir == null) return;
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, OnAnyPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreShow, OnAnyEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreHide, OnAnyEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreOpen, OnAnyEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, OnAnyEvent);
        Flush();
        dir = null;
    }

    /// <summary>Aufzeichnung starten (läuft schon eine, wird nur der Anlass ergänzt).</summary>
    public static void Start(string why)
    {
        if (dir == null || files >= 12) return;
        if (log != null)
        {
            Note("ANLASS " + why);
            framesLeft = Math.Max(framesLeft, 150);
            return;
        }

        log = new StringBuilder();
        reason = why;
        start = Environment.TickCount64;
        framesLeft = 150;
        tick = 0;
        log.AppendLine($"Simplify Charakter-Aufblitzen {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}, Anlass: {why}");
        log.AppendLine("Spalten: ms seit Start | Takt | Ereignis | Addon | sichtbar | Alpha | X,Y | weitere");
    }

    public static bool StatusActive()
    {
        var agent = AgentStatus.Instance();
        return agent != null && agent->IsAgentActive();
    }

    /// <summary>Freie Notiz ins laufende Protokoll.</summary>
    public static void Note(string text)
    {
        if (log == null) return;
        log.AppendLine($"{Environment.TickCount64 - start,5} | {tick,3} | NOTIZ | {text}");
    }

    private static bool Interesting(string name) => name.Length > 0 && name[0] != '_' && !name.StartsWith("Chat", StringComparison.Ordinal);

    private static void OnAnyPreDraw(AddonEvent type, AddonArgs args)
    {
        if (log == null || !Interesting(args.AddonName)) return;
        var a = (AtkUnitBase*)args.Addon.Address;
        if (a == null) return;
        var root = a->RootNode;
        var rootInfo = root == null ? "" : $"root sichtbar {root->IsVisible()} alpha {root->Alpha_2} angewandt {a->AppliedVisibilityState}";
        log.AppendLine($"{Environment.TickCount64 - start,5} | {tick,3} | PreDraw | {args.AddonName} | {a->IsVisible} | {a->Alpha} | {a->X},{a->Y} | {rootInfo} noHideAnim {a->DisableHideTransition}");
    }

    private static void OnAnyEvent(AddonEvent type, AddonArgs args)
    {
        if (log == null || !Interesting(args.AddonName)) return;
        var a = (AtkUnitBase*)args.Addon.Address;
        log.AppendLine($"{Environment.TickCount64 - start,5} | {tick,3} | {type} | {args.AddonName} | {(a == null ? "-" : a->IsVisible.ToString())} | {(a == null ? 0 : a->Alpha)} | {(a == null ? "" : $"{a->X},{a->Y}")}");
    }

    private static void OnUpdate(IFramework fw)
    {
        if (log == null) return;
        tick++;
        var agent = AgentStatus.Instance();
        log.AppendLine($"{Environment.TickCount64 - start,5} | {tick,3} | Takt | Agent Status aktiv {(agent != null && agent->IsAgentActive())} | {CharaPreview.TraceState}");
        if (--framesLeft <= 0) Flush();
    }

    private static void Flush()
    {
        if (log == null || dir == null) return;
        var text = log.ToString();
        log = null;
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"charaflash_{DateTime.Now:yyyyMMdd_HHmmss}_{files}.txt");
            File.WriteAllText(file, text);
            files++;
            Plugin.Log.Information($"[Simplify] Messprotokoll Charakterfenster ({reason}) geschrieben: {file}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Messprotokoll Charakterfenster");
        }
    }
}
