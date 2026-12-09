using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Immersify;

internal static unsafe class Util
{
    /// <summary>Fokussierte Addons, die die Action Cam nicht pausieren sollen (z. B. der Chat, der oft fokussiert bleibt).</summary>
    public static readonly HashSet<string> IgnoredFocusAddons = new()
    {
        "ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3",
        "_NaviMap", "_ParameterWidget", "_TargetInfo", "_TargetInfoMainTarget", "_ActionBar",
    };

    /// <summary>
    /// Zeichenfläche für HUD-Elemente (Fadenkreuz, Symbole): im Layout-Editor dessen Zeichenfläche, sonst der Hintergrund
    /// von ImGui, damit alle Dalamud-/Plugin-Fenster darüber liegen.
    /// </summary>
    public static ImDrawListPtr HudDrawList()
        => SharedUi.Layout.LayoutHub.Active ? SharedUi.Layout.LayoutHub.OnTopDrawList() : ImGui.GetBackgroundDrawList();

    // Immer sichtbare Spiel-Addons, die kein „Fenster“ sind (Namensschilder, Chat, Einblendungen …)
    private static readonly string[] HudAddonPrefixes = { "_", "NamePlate", "ChatLog", "Fade", "Screen", "Hud", "Tooltip", "ActionDetail", "ItemDetail" };

    /// <summary>
    /// Liegt ein sichtbares Spielfenster (Inventar, Charakter, Karte …) über diesem Bildschirmbereich? ImGui zeichnet immer
    /// über dem Spiel, deshalb blenden wir HUD-Elemente dort aus, damit sie nicht über Spielfenstern liegen.
    /// </summary>
    public static bool GameWindowCovers(System.Numerics.Vector2 min, System.Numerics.Vector2 max)
        => GameWindowCovers(min, max, out _);

    public static bool GameWindowCovers(System.Numerics.Vector2 min, System.Numerics.Vector2 max, out string? by)
    {
        by = null;
        if (SharedUi.Layout.LayoutHub.Active) return false;
        var mgr = FFXIVClientStructs.FFXIV.Component.GUI.AtkStage.Instance() == null ? null
            : FFXIVClientStructs.FFXIV.Component.GUI.AtkStage.Instance()->RaptureAtkUnitManager;
        if (mgr == null) return false;
        var screen = ImGui.GetMainViewport().Size;
        ref var list = ref mgr->AtkUnitManager.AllLoadedUnitsList;
        var count = Math.Min((int)list.Count, list.Entries.Length);
        for (var i = 0; i < count; i++)
        {
            var u = list.Entries[i].Value;
            if (u == null || !u->IsVisible || u->RootNode == null || u->RootNode->Alpha_2 == 0) continue;
            var name = u->NameString;
            var hud = false;
            foreach (var pre in HudAddonPrefixes) if (name.StartsWith(pre, StringComparison.Ordinal)) { hud = true; break; }
            if (hud || IgnoredFocusAddons.Contains(name)) continue;
            var sc = u->Scale <= 0 ? 1f : u->Scale;
            var w = u->RootNode->Width * sc;
            var h = u->RootNode->Height * sc;
            if (w <= 1 || h <= 1 || (w >= screen.X * 0.9f && h >= screen.Y * 0.9f)) continue; // Vollbild-Ebenen
            var x = u->X;
            var y = u->Y;
            if (x < max.X && x + w > min.X && y < max.Y && y + h > min.Y) { by = $"{name} ({x:0},{y:0} {w:0}x{h:0})"; return true; }
        }
        return false;
    }

    /// <summary>
    /// Ist die Taste wirklich gedrückt? Dalamuds KeyState lebt von Fensternachrichten und kann „hängen“, wenn das Loslassen
    /// woanders ankommt (z. B. Win+Shift+S für Screenshots, Alt+Tab). Deshalb zusätzlich den echten Tastenzustand von Windows
    /// prüfen und nur reagieren, solange das Spiel im Vordergrund ist.
    /// </summary>
    public static bool IsKeyDown(VirtualKey key)
    {
        if (key == VirtualKey.NO_KEY || !Plugin.KeyState.IsVirtualKeyValid(key)) return false;
        var physical = (GetAsyncKeyState((int)key) & 0x8000) != 0;
        if (!physical)
        {
            // hängenden Zustand in Dalamud gleich mit zurücksetzen
            if (Plugin.KeyState[key]) Plugin.KeyState[key] = false;
            return false;
        }
        return GameIsForeground();
    }

    /// <summary>
    /// Wie <see cref="IsKeyDown"/>, für die Geh-/Sprint-Taste: Bei Shift zählen nur echte Drücke (ohne künstliches
    /// Fake-Shift von Windows bei Ziffernblock-Tasten und ohne von Software eingespielte Ereignisse), siehe <see cref="ShiftFilter"/>.
    /// </summary>
    public static bool IsHoldKeyDown(VirtualKey key)
    {
        if (!IsKeyDown(key)) return false;
        return ShiftFilter.IsDown(key) ?? true;
    }

    private static bool GameIsForeground()
    {
        var fg = GetForegroundWindow();
        if (fg == 0) return false;
        GetWindowThreadProcessId(fg, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

    public static bool IsTyping()
    {
        if (ImGui.GetIO().WantTextInput) return true;
        var atk = RaptureAtkModule.Instance();
        return atk != null && atk->AtkModule.IsTextInputActive();
    }

    public static string KeyName(VirtualKey k) => k switch
    {
        VirtualKey.NO_KEY => "(keine)",
        VirtualKey.SHIFT => "Shift (beide)",
        VirtualKey.LSHIFT => "Shift links",
        VirtualKey.RSHIFT => "Shift rechts",
        VirtualKey.CONTROL => "Strg (beide)",
        VirtualKey.LCONTROL => "Strg links",
        VirtualKey.RCONTROL => "Strg rechts",
        VirtualKey.MENU => "Alt",
        VirtualKey.CAPITAL => "Feststelltaste",
        VirtualKey.MBUTTON => "Mittlere Maustaste",
        VirtualKey.XBUTTON1 => "Maus-Seitentaste 1",
        VirtualKey.XBUTTON2 => "Maus-Seitentaste 2",
        _ => k.ToString(),
    };
}
