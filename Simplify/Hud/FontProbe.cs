using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud;

/// <summary>
/// Diagnose (vorübergehend): welche Spielschrift (FontType) nutzen die Original-Fenster? Schaut alle 3 s in jedes
/// sichtbare Addon (einmal je Addon) und schreibt die Übersicht nach logs\fontprobe.txt (Schrift → Addons, je Addon Schrift,
/// Größe und Textprobe). Kostet nach dem ersten Blick auf ein Addon nichts mehr.
/// </summary>
internal static unsafe class FontProbe
{
    private static long next;
    private static readonly SortedDictionary<string, List<string>> Seen = new();
    private static int written = -1;
    private static string? file;

    public static void Init(string diagDir) => file = Path.Combine(diagDir, "fontprobe.txt");

    public static void Tick()
    {
        if (file == null) return;
        var now = Environment.TickCount64;
        if (now < next) return;
        next = now + 3000;
        try
        {
            var stage = AtkStage.Instance();
            if (stage == null || stage->RaptureAtkUnitManager == null) return;
            ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.AllLoadedUnitsList;
            for (var i = 0; i < list.Count && i < list.Entries.Length; i++)
            {
                var u = list.Entries[i].Value;
                if (u == null || !u->IsVisible) continue;
                var name = u->NameString;
                if (string.IsNullOrEmpty(name) || Seen.ContainsKey(name)) continue;
                var found = new List<string>();
                Scan(&u->UldManager, found, 0);
                Seen[name] = found;
            }

            if (Seen.Count != written) Write();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Simplify] Schrift-Probe");
            file = null;
        }
    }

    private static void Scan(AtkUldManager* uld, List<string> found, int depth)
    {
        if (uld == null || depth > 3) return;
        for (var n = 0; n < uld->NodeListCount; n++)
        {
            var node = uld->NodeList[n];
            if (node == null) continue;
            if (node->Type == NodeType.Text)
            {
                var t = (AtkTextNode*)node;
                var text = t->NodeText.ToString().Replace("\n", " ");
                if (text.Length > 24) text = text[..24] + "…";
                var key = $"{t->FontType} {t->FontSize}";
                if (found.All(f => !f.StartsWith(key + " ", StringComparison.Ordinal)))
                    found.Add($"{key} '{text}' (Knoten {node->NodeId})");
            }
            else if ((ushort)node->Type >= 1000)
            {
                var c = ((AtkComponentNode*)node)->Component;
                if (c != null) Scan(&c->UldManager, found, depth + 1);
            }
        }
    }

    private static void Write()
    {
        if (file == null) return;
        written = Seen.Count;
        var sb = new StringBuilder();
        sb.AppendLine($"Schrift-Probe {DateTime.Now:yyyy-MM-dd HH:mm:ss}, {Seen.Count} Addons gesehen");
        sb.AppendLine();
        sb.AppendLine("== Schrift → Addons ==");
        var byFont = new SortedDictionary<string, SortedSet<string>>();
        foreach (var (addon, list) in Seen)
            foreach (var f in list)
            {
                var font = f.Split(' ')[0];
                if (!byFont.TryGetValue(font, out var set)) byFont[font] = set = new SortedSet<string>();
                set.Add(addon);
            }

        foreach (var (font, set) in byFont) sb.AppendLine($"{font}: {string.Join(", ", set)}");
        sb.AppendLine();
        sb.AppendLine("== Je Addon (Schrift Größe 'Textprobe') ==");
        foreach (var (addon, list) in Seen)
        {
            sb.AppendLine(addon);
            foreach (var f in list) sb.AppendLine("    " + f);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, sb.ToString());
    }
}
