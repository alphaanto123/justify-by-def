using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace SharedUi.Layout;

/// <summary>
/// Diagnose für den Layout-Editor: schreibt kurz nach dem Öffnen und nach jedem Bereichswechsel eine Datei
/// logs\layoutdiag_&lt;Plugin&gt;_*.txt neben den Projektordner (max. 8 je Sitzung und Plugin). Jedes Plugin schreibt seine
/// eigenen Elemente, der Leiter zusätzlich alle Elemente, Löcher und alle ImGui-Fenster in Anzeigereihenfolge.
/// </summary>
internal static class LayoutDiag
{
    private const int MaxFiles = 8;
    private static int written;
    private static int countdown = -1;
    private static bool wasActive;
    private static string lastArea = "";

    /// <summary>Fenster, die der Blackout im letzten Bild ausgesetzt hat (vom Leiter gefüllt).</summary>
    internal static readonly List<string> HiddenByBlackout = new();
    internal static readonly List<LayoutElementInfo> LastHoles = new();

    internal static void Tick()
    {
        try
        {
            if (!LayoutHub.Active)
            {
                wasActive = false;
                countdown = -1;
                return;
            }

            if (!wasActive || lastArea != LayoutHub.CurrentArea) countdown = 45;
            wasActive = true;
            lastArea = LayoutHub.CurrentArea;
            if (countdown < 0) return;
            if (countdown-- > 0) return;
            if (written >= MaxFiles) return;
            written++;
            Write();
        }
        catch (Exception)
        {
            // Diagnose darf nie stören
        }
    }

    private static string? Dir()
    {
        var loc = LayoutHub.AssemblyLocation;
        if (string.IsNullOrEmpty(loc)) return null;
        var dir = Path.GetDirectoryName(loc);
        if (dir == null) return null;
        var parent = Directory.GetParent(dir)?.FullName ?? dir;
        return Path.Combine(parent, "logs");
    }

    private static string V(Vector2 v) => $"{v.X:0},{v.Y:0}";

    private static unsafe void Write()
    {
        var dir = Dir();
        if (dir == null) return;
        Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.AppendLine($"Plugin {LayoutHub.PluginName}, ModuleVersion {LayoutHub.ModuleVersion}, Leiter {LayoutHub.Leader} (selbst: {LayoutHub.IsLeader})");
        sb.Append("Peers:");
        foreach (var kv in LayoutHub.Connected) sb.Append($" {kv.Key}={kv.Value}");
        sb.AppendLine();
        sb.AppendLine($"Active {LayoutHub.Active}, CurrentArea '{LayoutHub.CurrentArea}', Blackout {LayoutHub.Settings.Blackout} ({LayoutHub.Settings.BlackoutAlpha:0.00})");
        sb.AppendLine();
        sb.AppendLine("Eigene Elemente (Id | Area | WindowName | IsHiddenInEditor | Fenster gefunden/aktiv/hidden/pos/size):");
        foreach (var info in LayoutHub.LocalInfos())
        {
            var hidden = LayoutHub.IsHiddenInEditor(info.Id);
            var winTxt = "-";
            if (!string.IsNullOrEmpty(info.WindowName))
            {
                var w = ImGuiP.FindWindowByName(info.WindowName);
                winTxt = w.IsNull ? "nicht gefunden" : $"active {w.Active} wasActive {w.WasActive} hidden {w.Hidden} pos {V(w.Pos)} size {V(w.Size)}";
            }

            sb.AppendLine($"  {info.Id} | {info.Area} | {info.WindowName} | {hidden} | {winTxt} | rect {info.X:0},{info.Y:0} {info.W:0}x{info.H:0} vis {info.Visible} onTop {info.OnTop}");
        }

        if (LayoutHub.IsLeader)
        {
            sb.AppendLine();
            sb.AppendLine("Alle Elemente (Plugin|Id | Area | WindowName | OnTop | rect):");
            foreach (var e in LayoutHub.AllElements())
                sb.AppendLine($"  {e.Plugin}|{e.Id} | {e.Area} | {e.WindowName} | {e.OnTop} | {e.X:0},{e.Y:0} {e.W:0}x{e.H:0} vis {e.Visible}");
            sb.AppendLine();
            sb.AppendLine("Löcher im Blackout:");
            foreach (var h in LastHoles) sb.AppendLine($"  {h.Plugin}|{h.Id} {h.X:0},{h.Y:0} {h.W:0}x{h.H:0}");
            sb.AppendLine("Vom Blackout ausgesetzt: " + string.Join(", ", HiddenByBlackout));
            sb.AppendLine();
            sb.AppendLine("ImGui-Fenster in Anzeigereihenfolge (hinten → vorn): name | active/wasActive | hidden | skip | pos | size | flags | root");
            var ctx = ImGui.GetCurrentContext();
            if (!ctx.IsNull)
            {
                ref var list = ref ctx.Windows;
                for (var i = 0; i < list.Size; i++)
                {
                    var w = list[i];
                    if (w.IsNull) continue;
                    if (!w.Active && !w.WasActive) continue;
                    var name = w.Name != null ? System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)w.Name) ?? "" : "";
                    var root = w.RootWindow.Handle == w.Handle ? "root" : "child";
                    sb.AppendLine($"  [{i}] {name} | {w.Active}/{w.WasActive} | {w.Hidden} | {w.HiddenFramesCanSkipItems} | {V(w.Pos)} | {V(w.Size)} | {w.Flags} | {root}");
                }
            }
        }

        var file = Path.Combine(dir, $"layoutdiag_{LayoutHub.PluginName}_{DateTime.Now:yyyyMMdd_HHmmss}_{written}.txt");
        File.WriteAllText(file, sb.ToString());
    }
}
