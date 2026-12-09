using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Simplify.Hud.Game.Chat;

/// <summary>
/// Messprotokoll der Chat-Eingabe (Fehler: Eingabe bekommt Fokus, Tippen kommt nicht an). Beim Öffnen der Eingabe
/// werden 40 Bilder mitgeschrieben (aktive ImGui-Id, Fokusfenster, WantTextInput, Zeichen im Eingang, Spiel-Texteingabe)
/// nach …\Simplify\logs\chatinput_*.txt, höchstens 3 Dateien je Sitzung.
/// </summary>
public static unsafe class ChatDiag
{
    private static StringBuilder? sb;
    private static int left;
    private static int files;

    public static void Start(string text)
    {
        if (files >= 3 || sb != null) return;
        sb = new StringBuilder();
        sb.AppendLine($"Simplify {Plugin.VersionString}, Chat-Eingabe geöffnet mit „{text}“, {DateTime.Now:HH:mm:ss}");
        sb.AppendLine("frame | pending | itemActive | activeId | activeWin | navWin | wantText | wantKbd | chars | gameTextInput | len");
        left = 40;
    }

    private static string Name(ImGuiWindowPtr w) => w.IsNull ? "-" : Marshal.PtrToStringUTF8((nint)w.Name) ?? "?";

    public static void Frame(int pending, bool active, string input)
    {
        if (sb == null) return;
        try
        {
            var ctx = ImGui.GetCurrentContext();
            var io = ImGui.GetIO();
            var module = RaptureAtkModule.Instance();
            sb.AppendLine($"{ImGui.GetFrameCount()} | {pending} | {active} | {ctx.ActiveId:X8} | {Name(ctx.ActiveIdWindow)} | {Name(ctx.NavWindow)} | " +
                          $"{io.WantTextInput} | {io.WantCaptureKeyboard} | {io.InputQueueCharacters.Size} | {(module != null && module->IsTextInputActive())} | {input.Length}");
        }
        catch (Exception ex)
        {
            sb.AppendLine("Fehler: " + ex.Message);
        }

        if (--left > 0) return;
        try
        {
            var dir = Path.Combine(Plugin.PluginInterface.AssemblyLocation.Directory?.Parent?.FullName ?? Plugin.PluginInterface.GetPluginConfigDirectory(), "logs");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"chatinput_{DateTime.Now:yyyyMMdd_HHmmss}_{files}.txt"), sb.ToString());
        }
        catch (Exception)
        {
            // Messung ist optional
        }

        files++;
        sb = null;
    }
}
