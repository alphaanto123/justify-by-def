using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Simplify.Hud.Hotkeys;

/// <summary>Tastenkürzel einer Simplify-Aktion (Windows-Tastencode + Modifikatoren), gespeichert in cfg.Hotkeys[Aktions-Id].</summary>
[Serializable]
public class HotkeyBinding
{
    public int Key { get; set; }
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }

    public bool IsSet => Key != 0;

    public bool Same(int key, bool ctrl, bool shift, bool alt) => Key == key && Ctrl == ctrl && Shift == shift && Alt == alt;
}

/// <summary>
/// Eigene Tastenkürzel von Simplify: eigene Zeilen in der Tastaturbelegung des Spiels kann ein Plugin
/// nicht anlegen. Menüs mit Spieltaste laufen ohnehin über den Hauptmenü-Hook in die Simplify-Fenster; hier lassen sich zusätzlich
/// Hauptmenü-Fenster und Einzelfenster belegen. Warnt, wenn das Spiel die Taste schon nutzt,
/// und löst nicht aus, solange im Spiel oder in einem Plugin Text eingegeben wird.
/// </summary>
public static unsafe class Hotkeys
{
    public sealed record HotkeyAction(string Id, string Group, string Label, Action Run, Func<bool>? Visible = null);

    private static readonly List<HotkeyAction> Actions = new();
    private static readonly HashSet<int> Down = new();
    private static string? capturing;
    private static Dictionary<string, HotkeyBinding> Map => Plugin.Configuration.Hotkeys;

    public static IReadOnlyList<HotkeyAction> All => Actions;

    public static void Register(string id, string group, string label, Action run, Func<bool>? visible = null)
    {
        Actions.RemoveAll(a => a.Id == id);
        Actions.Add(new HotkeyAction(id, group, label, run, visible));
    }

    public static void Clear() => Actions.Clear();

    public static HotkeyBinding? Get(string id) => Map.TryGetValue(id, out var b) && b.IsSet ? b : null;

    /// <summary>Jedes Bild (UI-Thread): gedrückte Kürzel auslösen.</summary>
    public static void Tick()
    {
        var ks = Plugin.KeyState;
        var ctrl = ks[VirtualKey.CONTROL];
        var shift = ks[VirtualKey.SHIFT];
        var alt = ks[VirtualKey.MENU];
        if (capturing != null)
        {
            Capture(ctrl, shift, alt);
            return;
        }

        if (Map.Count == 0 || !Plugin.Configuration.Enabled || Plugin.ObjectTable.LocalPlayer == null) return;
        var typing = ImGui.GetIO().WantTextInput || TextInputActive();
        // Gerade neu gedrückte Tasten (Flanke) einmal je Taste bestimmen, damit „I“ und „Strg+I“ beide funktionieren
        var pressed = new HashSet<int>();
        foreach (var key in Map.Values.Where(b => b.IsSet).Select(b => b.Key).Distinct())
        {
            if (!ks.IsVirtualKeyValid(key)) continue;
            if (!ks[key]) Down.Remove(key);
            else if (Down.Add(key)) pressed.Add(key);
        }

        if (pressed.Count == 0 || typing) return;
        foreach (var (id, b) in Map.ToList())
        {
            if (!b.IsSet || !pressed.Contains(b.Key) || !b.Same(b.Key, ctrl, shift, alt)) continue;
            var a = Actions.FirstOrDefault(x => x.Id == id);
            if (a == null || a.Visible?.Invoke() == false) continue;
            try
            {
                a.Run();
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"[Simplify] Tastenkürzel {id}");
            }
        }
    }

    private static bool TextInputActive()
    {
        var m = RaptureAtkModule.Instance();
        return m != null && m->IsTextInputActive();
    }

    private static readonly int[] SkipKeys =
    {
        (int)VirtualKey.CONTROL, (int)VirtualKey.SHIFT, (int)VirtualKey.MENU, (int)VirtualKey.LCONTROL, (int)VirtualKey.RCONTROL,
        (int)VirtualKey.LSHIFT, (int)VirtualKey.RSHIFT, (int)VirtualKey.LMENU, (int)VirtualKey.RMENU, (int)VirtualKey.LBUTTON,
        (int)VirtualKey.RBUTTON, (int)VirtualKey.MBUTTON, (int)VirtualKey.XBUTTON1, (int)VirtualKey.XBUTTON2, (int)VirtualKey.LWIN, (int)VirtualKey.RWIN,
    };

    private static void Capture(bool ctrl, bool shift, bool alt)
    {
        var ks = Plugin.KeyState;
        foreach (var vk in ks.GetValidVirtualKeys())
        {
            var code = (int)vk;
            if (SkipKeys.Contains(code) || !ks[vk]) continue;
            if (vk == VirtualKey.ESCAPE)
            {
                capturing = null;
                return;
            }

            if (vk is VirtualKey.BACK or VirtualKey.DELETE)
                Map.Remove(capturing!);
            else
                Map[capturing!] = new HotkeyBinding { Key = code, Ctrl = ctrl, Shift = shift, Alt = alt };
            // Taste gilt als schon gedrückt, damit sie nicht sofort auslöst
            Down.Add(code);
            ks[vk] = false;
            capturing = null;
            Plugin.Configuration.Save();
            return;
        }
    }

    // ------------------------------------------------------------------ Anzeige

    private static string KeyName(int key)
    {
        var vk = (VirtualKey)key;
        var n = vk.GetFancyName();
        return string.IsNullOrEmpty(n) ? vk.ToString() : n;
    }

    /// <summary>Lesbarer Name, z. B. „Strg+Umschalt+I“; <paramref name="shortForm"/> = „S+I“ (für Knöpfe).</summary>
    public static string Format(int key, bool ctrl, bool shift, bool alt, bool shortForm = false)
    {
        var parts = new List<string>();
        if (ctrl) parts.Add(shortForm ? "C" : Loc.T("Strg"));
        if (shift) parts.Add(shortForm ? "S" : Loc.T("Umschalt"));
        if (alt) parts.Add(shortForm ? "A" : "Alt");
        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    public static string Format(HotkeyBinding b, bool shortForm = false) => Format(b.Key, b.Ctrl, b.Shift, b.Alt, shortForm);

    /// <summary>Tastenbelegung des Spiels für einen Hauptmenü-Befehl (erste Belegung), null = keine.</summary>
    public static string? GameKeyForMainCommand(uint mainCommand, bool shortForm = true)
    {
        try
        {
            var input = UIGlobals.GetMainCommandInputId((ushort)mainCommand);
            if ((int)input <= 0) return null;
            var data = UIInputData.Instance();
            if (data == null) return null;
            var kb = data->GetKeybind(input);
            if (kb == null) return null;
            foreach (var ks in kb->KeySettings)
            {
                if (ks.Key == SeVirtualKey.NO_KEY || (int)ks.Key == 0) continue;
                return Format((int)ks.Key, ks.KeyModifier.HasFlag(KeyModifierFlag.Ctrl), ks.KeyModifier.HasFlag(KeyModifierFlag.Shift),
                              ks.KeyModifier.HasFlag(KeyModifierFlag.Alt), shortForm);
            }
        }
        catch
        {
            // Tastenbelegung nicht lesbar: nichts anzeigen
        }

        return null;
    }

    /// <summary>Wie viele Tastenbelegungen des Spiels nutzen genau diese Kombination?</summary>
    public static int GameConflicts(HotkeyBinding b)
    {
        var data = UIInputData.Instance();
        if (data == null || !b.IsSet) return 0;
        var n = 0;
        try
        {
            foreach (ref var kb in data->GetKeybindSpan())
            foreach (var ks in kb.KeySettings)
            {
                if ((int)ks.Key != b.Key) continue;
                var m = ks.KeyModifier;
                if (m.HasFlag(KeyModifierFlag.Ctrl) == b.Ctrl && m.HasFlag(KeyModifierFlag.Shift) == b.Shift && m.HasFlag(KeyModifierFlag.Alt) == b.Alt)
                    n++;
            }
        }
        catch
        {
            return 0;
        }

        return n;
    }

    // ------------------------------------------------------------------ Einstellungsseite „Tastenkürzel“

    public static bool DrawPage()
    {
        var changed = false;
        Widgets.Hint(Loc.T("Menüs, die im Spiel eine Taste haben (Inventar, Charakter, Kommandoliste …), öffnen über die Tastaturbelegung des Spiels das Simplify-Fenster und stehen deshalb nicht hier. Hier belegst du nur, was keine Spieltaste hat, z. B. die Hauptmenü-Fenster. Klick auf das Feld, dann Taste drücken (mit Strg/Umschalt/Alt). Esc bricht ab, Rücktaste löscht."));
        foreach (var group in Actions.Where(a => a.Visible?.Invoke() != false).GroupBy(a => a.Group))
        {
            Widgets.Section(group.Key);
            Widgets.BeginCard();
            foreach (var a in group) changed |= Row(a);
            Widgets.EndCard();
        }

        return changed;
    }

    private static bool Row(HotkeyAction a)
    {
        var changed = false;
        var s = ImGuiHelpersScale;
        var b = Get(a.Id);
        var w = ImGui.GetContentRegionAvail().X;
        var fieldW = 170f * s;
        var start = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        var dl = ImGui.GetWindowDrawList();
        Spacing.TextLeft(dl, start.X, start.Y, h, Widgets.Ellipsize(Loc.T(a.Label), w - fieldW - 2f * h - 24f * s), Theme.U32(Theme.P.Text));

        ImGui.SetCursorScreenPos(new Vector2(start.X + w - fieldW - h - 6f * s, start.Y));
        var isCap = capturing == a.Id;
        var text = isCap ? Loc.T("Taste drücken …") : b != null ? Format(b) : "—";
        using (ImRaii(isCap))
        {
            if (SharedUi.Widgets.Button(text + "##hk" + a.Id, new Vector2(fieldW, h))) capturing = isCap ? null : a.Id;
        }

        ImGui.SameLine(0, 6f * s);
        ImGui.BeginDisabled(b == null);
        if (Widgets.IconButton("##hkdel" + a.Id, FontAwesomeIcon.Times, Loc.T("Kürzel löschen"), size: h))
        {
            Map.Remove(a.Id);
            changed = true;
        }

        ImGui.EndDisabled();

        if (b != null && GameConflicts(b) is var n and > 0)
            Widgets.Hint(string.Format(Loc.T("Achtung: {0} ist im Spiel schon belegt ({1}×). Beides löst dann aus."), Format(b), n));
        Spacing.Gap(Spacing.Xs);
        return changed;
    }

    private static float ImGuiHelpersScale => Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;

    private static IDisposable ImRaii(bool accent) =>
        accent ? Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.Button, Theme.Alpha(Theme.Accent, 0.45f)) : new Noop();

    private sealed class Noop : IDisposable
    {
        public void Dispose() { }
    }
}
