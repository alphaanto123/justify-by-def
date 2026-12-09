using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading;
using Dalamud.Game.ClientState.Keys;

namespace Immersify;

/// <summary>
/// Erkennt „echte“ Shift-Drücke. Windows erzeugt bei Ziffernblock-Tasten (z. B. Num 8, auch von einer Maussoftware
/// geschickt) unter Umständen künstliche Shift-Ereignisse („Fake-Shift“, Scancode mit E0-Präfix), und Maus-/Makro-
/// software spielt Tasten per SendInput ein. Beides sieht GetAsyncKeyState als ganz normales Shift, was den
/// Doppeltipp-Sprint auslöste. Ein Low-Level-Tastaturhook (eigener Thread) sieht die Kennzeichen und führt einen
/// eigenen Zustand nur aus echten Tastendrücken. Zusätzlich gilt ein Shift-Druck nicht als Tipp, wenn währenddessen
/// eine andere Taste gedrückt wurde.
/// </summary>
internal static class ShiftFilter
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private const uint LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10, LLKHF_UP = 0x80;
    private const int VK_SHIFT = 0x10, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }

    private delegate nint HookProc(int code, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc fn, nint mod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint h);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint h, int code, nint w, nint l);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(string? name);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }

    private static Thread? thread;
    private static uint threadId;
    private static nint hook;
    private static HookProc? proc; // Referenz halten, sonst sammelt der GC den Delegaten ein

    private static volatile bool realL, realR;     // echter Zustand linkes/rechtes Shift
    private static long otherKeySeq;               // zählt jeden Druck einer anderen Taste
    private static long shiftDownSeq = -1;         // otherKeySeq beim letzten echten Shift-Drücken
    private static volatile bool taintedPress;     // während des aktuellen Shift-Drucks kam eine andere Taste
    public static int Rejected;                    // verworfene Shift-Ereignisse (Diagnose)
    public static bool Running => hook != 0;

    // Diagnose: die letzten Ereignisse
    private static readonly object logLock = new();
    private static readonly Queue<string> recent = new();
    private static int dumps;

    public static void Start()
    {
        if (thread != null) return;
        thread = new Thread(Run) { IsBackground = true, Name = "Immersify ShiftFilter" };
        thread.Start();
    }

    public static void Stop()
    {
        if (thread == null) return;
        if (threadId != 0) PostThreadMessageW(threadId, WM_QUIT, 0, 0);
        thread.Join(500);
        thread = null;
    }

    private static void Run()
    {
        try
        {
            threadId = GetCurrentThreadId();
            proc = Callback;
            hook = SetWindowsHookExW(WH_KEYBOARD_LL, proc, GetModuleHandleW(null), 0);
            if (hook == 0)
            {
                Plugin.Log.Warning($"[Immersify] Tastaturhook nicht möglich (Fehler {Marshal.GetLastWin32Error()}), Shift wird ungefiltert gelesen.");
                return;
            }
            while (GetMessageW(out _, 0, 0, 0) > 0) { }
        }
        catch (Exception e) { Plugin.Log.Warning($"[Immersify] Tastaturhook: {e.Message}"); }
        finally
        {
            if (hook != 0) UnhookWindowsHookEx(hook);
            hook = 0;
            threadId = 0;
        }
    }

    private static nint Callback(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var msg = (int)wParam;
                var up = (k.flags & LLKHF_UP) != 0 || msg is WM_KEYUP or WM_SYSKEYUP;
                var injected = (k.flags & LLKHF_INJECTED) != 0;
                var extended = (k.flags & LLKHF_EXTENDED) != 0;
                var isShift = k.vkCode is VK_SHIFT or VK_LSHIFT or VK_RSHIFT;
                var accepted = true;
                if (isShift)
                {
                    // Echtes Shift hat Scancode 0x2A (links) / 0x36 (rechts) ohne E0. Fake-Shift von Windows: E0 2A / E0 36 (extended).
                    var fake = extended;
                    var ignoreInjected = Plugin.Configuration.ShiftOnlyPhysical && injected;
                    accepted = !fake && !ignoreInjected;
                    if (accepted)
                    {
                        var right = k.scanCode == 0x36 || k.vkCode == VK_RSHIFT;
                        var wasDown = realL || realR;
                        if (right) realR = !up; else realL = !up;
                        if (!up && !wasDown) { shiftDownSeq = Interlocked.Read(ref otherKeySeq); taintedPress = false; }
                    }
                    else if (!up) Interlocked.Increment(ref Rejected);
                }
                else if (!up && !IsModifierVk(k.vkCode))
                {
                    Interlocked.Increment(ref otherKeySeq);
                    if (realL || realR) taintedPress = true;
                }
                Remember($"{DateTime.Now:HH:mm:ss.fff} vk=0x{k.vkCode:X2} sc=0x{k.scanCode:X2} {(up ? "hoch" : "runter")}{(extended ? " E0" : "")}{(injected ? " eingespielt" : "")}{(isShift && !accepted ? " -> verworfen" : "")}");
            }
            catch { /* nie die Eingabe blockieren */ }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static bool IsModifierVk(uint vk) => vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C or 0x14 or 0x90;

    /// <summary>Echter Shift-Zustand für die gewünschte Taste; null, wenn der Hook nicht läuft (dann ungefiltert lesen).</summary>
    public static bool? IsDown(VirtualKey key)
    {
        if (!Running) return null;
        return key switch
        {
            VirtualKey.SHIFT => realL || realR,
            VirtualKey.LSHIFT => realL,
            VirtualKey.RSHIFT => realR,
            _ => null,
        };
    }

    /// <summary>Kam während des aktuellen (bzw. letzten) Shift-Drucks eine andere Taste? Dann ist es kein Tipp für den Sprint.</summary>
    public static bool PressWasCombo => Running && taintedPress;

    public static bool IsShift(VirtualKey key) => key is VirtualKey.SHIFT or VirtualKey.LSHIFT or VirtualKey.RSHIFT;

    private static void Remember(string line)
    {
        lock (logLock)
        {
            recent.Enqueue(line);
            while (recent.Count > 40) recent.Dequeue();
        }
    }

    /// <summary>Die letzten Tastenereignisse in logs\keydiag_*.txt schreiben (höchstens 10 je Sitzung).</summary>
    public static void Dump(string reason)
    {
        if (dumps >= 10) return;
        dumps++;
        try
        {
            var dir = DiagLog.LogDir();
            Directory.CreateDirectory(dir);
            string[] lines;
            lock (logLock) lines = recent.ToArray();
            var file = Path.Combine(dir, $"keydiag_{DateTime.Now:yyyyMMdd_HHmmss}_{dumps}.txt");
            File.WriteAllLines(file, new[] { $"Anlass: {reason}", $"Hook aktiv: {Running}, verworfene Shift-Drücke bisher: {Rejected}", "" }.Concat(lines));
        }
        catch (Exception e) { Plugin.Log.Debug($"[Immersify] keydiag: {e.Message}"); }
    }
}
