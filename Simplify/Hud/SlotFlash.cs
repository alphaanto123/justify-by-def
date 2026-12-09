using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using Dalamud.Hooking;

namespace Simplify.Hud;

/// <summary>Art des Aufleuchtens beim Drücken eines Kommandos.</summary>
public enum FlashStyle
{
    /// <summary>Das ganze Feld blitzt hell auf.</summary>
    Flash,
    /// <summary>Ein kräftiger Rahmen leuchtet auf.</summary>
    Border,
    /// <summary>Das Symbol drückt sich kurz ein, ein Ring läuft nach außen.</summary>
    Pulse,
}

/// <summary>
/// Lässt ein Feld der Kommandoleiste kurz aufleuchten, sobald seine Taste gedrückt (oder es angeklickt) wird,
/// unabhängig davon, ob die Aktion ausgeführt werden kann (z. B. ohne Ziel). Erkannt wird der Tastendruck
/// über die Tastenbelegung des Spiels (InputId HOTBAR_n_m), also genau die Belegung aus den Spieleinstellungen.
/// </summary>
public sealed unsafe class SlotFlash : IDisposable
{
    private static readonly double[,] Pressed = new double[10, 12];
    private static readonly bool[,] Held = new bool[10, 12];
    private static readonly InputId?[,] Ids = new InputId?[10, 12];
    private static double now;

    private static Configuration Cfg => Plugin.Configuration;
    private static float S => HudScale.S;

    public SlotFlash()
    {
        for (var b = 0; b < 10; b++)
        for (var s = 0; s < 12; s++)
        {
            Pressed[b, s] = double.MinValue;
            Ids[b, s] = Enum.TryParse<InputId>($"HOTBAR_{b + 1}_{s + 1}", out var id) ? id : null;
        }

        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        foreach (var h in pulseHooks) h.Dispose();
        pulseHooks.Clear();
    }

    // ---- Aufleuchten des Spiels mitlesen ----
    // Das Spiel lässt ein Feld seiner (bei uns verborgenen) Original-Leiste über AddonActionBarBase.PulseActionBarSlot
    // aufblitzen, sobald es das Kommando per Tastenbelegung ausführt. Das kommt auch an, wenn die Taste von einer
    // Maussoftware stammt und Drücken+Loslassen im selben Bild passieren (dann sieht IsInputIdPressed nichts).
    private delegate void PulseDelegate(AddonActionBarBase* addon, int slotIndex);
    private static readonly System.Collections.Generic.List<Hook<PulseDelegate>> pulseHooks = new();
    private static readonly System.Collections.Generic.HashSet<nint> hookedPulse = new();
    private static readonly short[] lastPulsing = new short[10];
    private static int hookTries;
    private const int PulseVtblIndex = 648 / 8; // AddonActionBarBase.PulseActionBarSlot (FieldOffset 648 in der VTable)

    private static readonly string[] BarAddons =
        { "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04", "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09" };

    private static void TryHookPulse()
    {
        if (hookTries > 600 || hookedPulse.Count >= 2) return; // _ActionBar und _ActionBarXX haben je eigene Klassen
        hookTries++;
        foreach (var name in BarAddons)
        {
            var addon = (AddonActionBarBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (addon == null) continue;
            var vtbl = *(nint**)addon;
            if (vtbl == null) continue;
            var fn = vtbl[PulseVtblIndex];
            if (fn == 0 || !hookedPulse.Add(fn)) continue;
            try
            {
                var h = Plugin.Interop.HookFromAddress<PulseDelegate>(fn, PulseDetour);
                h.Enable();
                pulseHooks.Add(h);
                Plugin.Log.Debug($"[Simplify] Aufleuchten: PulseActionBarSlot von {name} eingehängt ({fn:X})");
            }
            catch (Exception e) { Plugin.Log.Warning($"[Simplify] PulseActionBarSlot nicht einhängbar: {e.Message}"); }
        }
    }

    private static void PulseDetour(AddonActionBarBase* addon, int slotIndex)
    {
        try
        {
            if (addon != null) Trigger(addon->RaptureHotbarId, (uint)slotIndex);
        }
        catch { /* nie das Spiel stören */ }
        var fn = addon != null ? (*(nint**)addon)[PulseVtblIndex] : 0;
        foreach (var h in pulseHooks)
        {
            if (h.Address != fn) continue;
            h.Original(addon, slotIndex);
            return;
        }
        pulseHooks[0].Original(addon, slotIndex);
    }

    /// <summary>Rückfall ohne Hook: Bitmaske der gerade pulsierenden Felder der Original-Leisten mitlesen.</summary>
    private static void PollPulsing()
    {
        foreach (var name in BarAddons)
        {
            var addon = (AddonActionBarBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (addon == null) continue;
            var bar = addon->RaptureHotbarId;
            if (bar >= 10) continue;
            var bits = addon->CurrentPulsingSlots;
            var rising = (short)(bits & ~lastPulsing[bar]);
            lastPulsing[bar] = bits;
            if (rising == 0) continue;
            for (var s = 0; s < 12; s++)
                if ((rising & (1 << s)) != 0) Pressed[bar, s] = now;
        }
    }

    private static double sprintPressed = double.MinValue;

    /// <summary>Sprint per Doppeltipp in Immersify ausgelöst: alle Sprint-Felder leuchten auf.</summary>
    public static void TriggerSprint() => sprintPressed = ImGui.GetTime();

    /// <summary>Wie <see cref="Amount"/>, für die Sprint-Felder nach einem Doppeltipp in Immersify.</summary>
    public static float SprintAmount(uint bar)
    {
        var l = Cfg.SlotsFor((int)bar);
        if (!l.FlashEnabled) return 0f;
        return Fade(ImGui.GetTime() - sprintPressed, l);
    }

    private static float Fade(double since, SlotLook l)
    {
        var t = (float)since;
        var d = MathF.Max(0.05f, l.FlashDuration);
        if (t < 0 || t > d) return 0f;
        var p = 1f - t / d;
        return p * p;
    }

    /// <summary>Aufleuchten auslösen (z. B. bei Mausklick).</summary>
    public static void Trigger(uint bar, uint slot)
    {
        if (bar < 10 && slot < 12) Pressed[bar, slot] = ImGui.GetTime();
    }

    private static void OnUpdate(IFramework framework)
    {
        now = ImGui.GetTime();
        var cfg = Cfg;
        if (!cfg.Enabled || !cfg.HotbarsEnabled) return;
        TryHookPulse();
        PollPulsing();
        var input = UIInputData.Instance();
        if (input == null) return;

        for (var b = 0; b < 10; b++)
        {
            if (!Visibility.ReplacesBar(b) || !cfg.SlotsFor(b).FlashEnabled) continue;
            for (var s = 0; s < 12; s++)
            {
                if (Ids[b, s] is not { } id) continue;
                if (input->IsInputIdPressed(id)) Pressed[b, s] = now;
                Held[b, s] = input->IsInputIdDown(id);
            }
        }
    }

    /// <summary>Stärke 0..1 des Aufleuchtens für dieses Feld (1 = gerade gedrückt).</summary>
    public static float Amount(uint bar, uint slot)
    {
        if (bar >= 10 || slot >= 12) return 0f;
        var l = Cfg.SlotsFor((int)bar);
        if (!l.FlashEnabled) return 0f;
        if (l.FlashWhileHeld && Held[bar, slot]) return 1f;
        return Fade(ImGui.GetTime() - Pressed[bar, slot], l); // weich ausklingen
    }

    /// <summary>Wie weit das Symbol beim Stil „Pulsieren“ eingedrückt wird (Pixel).</summary>
    public static float Inset(SlotLook l, float amount, float size) =>
        l.FlashStyle == FlashStyle.Pulse ? amount * l.FlashStrength * size * 0.08f : 0f;

    public static Vector4 ColorOf(SlotLook l)
    {
        if (!string.IsNullOrEmpty(l.FlashColorSlot)) return SharedUi.ColorPalette.Resolve(l.FlashColorSlot, l.FlashColor with { W = 1f });
        return l.FlashColor is { W: > 0 } c ? c : Theme.Mix(Theme.Accent, Vector4.One, 0.35f);
    }

    /// <summary>Aufleuchten über das Feld zeichnen.</summary>
    public static void Draw(ImDrawListPtr dl, Vector2 pos, float size, float rounding, float amount, SlotLook cfg)
    {
        if (amount <= 0.001f) return;
        var col = ColorOf(cfg);
        var a = Math.Clamp(amount * cfg.FlashStrength, 0f, 1f);
        var end = pos + new Vector2(size);
        switch (cfg.FlashStyle)
        {
            case FlashStyle.Flash:
                dl.AddRectFilled(pos, end, Theme.U32(Theme.Alpha(col, 0.65f * a)), rounding);
                dl.AddRect(pos, end, Theme.U32(Theme.Alpha(col, a)), rounding, ImDrawFlags.None, 2f * S);
                break;
            case FlashStyle.Border:
                var g = 3f * S;
                dl.AddRect(pos - new Vector2(g), end + new Vector2(g), Theme.U32(Theme.Alpha(col, 0.45f * a)), rounding + g, ImDrawFlags.None, 4f * S);
                dl.AddRect(pos, end, Theme.U32(Theme.Alpha(col, a)), rounding, ImDrawFlags.None, 3f * S);
                break;
            case FlashStyle.Pulse:
                var grow = (1f - amount) * size * 0.25f;
                dl.AddRect(pos - new Vector2(grow), end + new Vector2(grow), Theme.U32(Theme.Alpha(col, a)), rounding + grow, ImDrawFlags.None, 2.5f * S);
                dl.AddRectFilled(pos, end, Theme.U32(Theme.Alpha(col, 0.25f * a)), rounding);
                break;
        }
    }
}
