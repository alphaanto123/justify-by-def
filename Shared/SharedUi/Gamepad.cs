using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;

namespace SharedUi;

/// <summary>
/// Gamecontroller-Steuerung der Plugin-Fenster: Die eigenen ImGui-Fenster ersetzen Spielfenster und
/// brauchen deshalb eine gleichwertige Pad-Steuerung wie im Spiel.
///
/// „Menüsteuerung“: Hat ein Plugin-Fenster den Controller, steuert das Pad nur dieses Fenster (Steuerkreuz/linker Stick wählen,
/// Bestätigen = Klick, Zurück schließt Popups bzw. das Fenster, Kontext = Rechtsklick, L1/R1 Reiter, L2/R2 Unterreiter, rechter Stick
/// scrollt, Fenster-Taste wechselt zwischen den Fenstern). Das Spiel bekommt solange keine Pad-Eingaben (nur Start geht durch und
/// beendet die Menüsteuerung). Maus oder Tastatur beenden sie ebenfalls.
///
/// Die Navigation läuft über ImGuis Tastatur-Navigation (eingespeiste Pfeil-/Esc-/Eingabetasten und Mausklicks auf das gewählte
/// Element). Dalamuds eigener Gamepad-Modus (L1+L3, R3 = Plugin-Installer) bleibt unberührt.
///
/// Über Simplify und Immersify abgestimmt: gemeinsame Daten „SharedUi.Gamepad.v1“ (Zahlen) und „…Windows.v1“ (offene Fenster je
/// Plugin). Abfrage, Sperren und Einspeisen macht nur der Leiter (höchste <see cref="ModuleVersion"/>, bei Gleichstand alphabetisch);
/// jedes Plugin schließt und blättert seine eigenen Fenster selbst. Einstellungen gelten für alle Plugins
/// (pluginConfigs\SharedUi\gamepad.json).
/// </summary>
public static unsafe class Gamepad
{
    public const int ModuleVersion = 1;
    private const string ShareTag = "SharedUi.Gamepad.v1";
    private const string WindowsTag = "SharedUi.Gamepad.Windows.v1";

    // ------------------------------------------------------------------ Einstellungen

    /// <summary>Aktionen der Menüsteuerung (Reihenfolge = Anzeige in den Einstellungen).</summary>
    public enum PadAction
    {
        Confirm,
        Back,
        Context,
        Focus,
        TabPrev,
        TabNext,
        SubPrev,
        SubNext,
    }

    public static readonly string[] ActionNames =
    {
        "Bestätigen / Klicken", "Zurück / Schließen", "Kontextmenü (Rechtsklick)", "Fenster wechseln / Controller an Fenster",
        "Reiter zurück", "Reiter vor", "Unterreiter zurück", "Unterreiter vor",
    };

    private static readonly string[] ActionHints =
    {
        "Wählt das markierte Element (wie ein Linksklick). Bei Schiebereglern stellt das Steuerkreuz links/rechts den Wert ein.",
        "Schließt Auswahllisten und Rückfragen, sonst das Fenster selbst.",
        "Öffnet das Kontextmenü des markierten Elements (wie ein Rechtsklick).",
        "Im Spiel: gibt den Controller an das oberste offene Plugin-Fenster. In der Menüsteuerung: wechselt zum nächsten Fenster.",
        "Vorheriger Reiter bzw. vorherige Seite der Seitenleiste.",
        "Nächster Reiter bzw. nächste Seite der Seitenleiste.",
        "Vorheriger Reiter innerhalb der Seite (wo vorhanden).",
        "Nächster Reiter innerhalb der Seite (wo vorhanden).",
    };

    private static readonly GamepadButtonsFlags[] DefaultBinds =
    {
        GamepadButtonsFlags.South, GamepadButtonsFlags.East, GamepadButtonsFlags.West, GamepadButtonsFlags.Select,
        GamepadButtonsFlags.L1, GamepadButtonsFlags.R1, GamepadButtonsFlags.L2, GamepadButtonsFlags.R2,
    };

    /// <summary>Wählbare Tasten (Belegung); Start bleibt dem Spiel.</summary>
    public static readonly GamepadButtonsFlags[] Buttons =
    {
        GamepadButtonsFlags.None, GamepadButtonsFlags.South, GamepadButtonsFlags.East, GamepadButtonsFlags.West, GamepadButtonsFlags.North,
        GamepadButtonsFlags.L1, GamepadButtonsFlags.R1, GamepadButtonsFlags.L2, GamepadButtonsFlags.R2, GamepadButtonsFlags.L3,
        GamepadButtonsFlags.R3, GamepadButtonsFlags.Select,
    };

    public static readonly string[] LabelStyleNames = { "PlayStation", "Xbox" };

    public sealed class GamepadFile
    {
        public bool Enabled { get; set; } = true;
        /// <summary>Neu geöffnete Plugin-Fenster bekommen den Controller, wenn er zuletzt benutzt wurde (wie Spielfenster).</summary>
        public bool AutoFocus { get; set; } = true;
        public int LabelStyle { get; set; }
        public bool StickNavigates { get; set; } = true;
        /// <summary>Scrollgeschwindigkeit des rechten Sticks (px/s bei Vollausschlag, vor Skalierung).</summary>
        public float ScrollSpeed { get; set; } = 1100f;
        public float Deadzone { get; set; } = 0.3f;
        /// <summary>Belegung je <see cref="PadAction"/> (Name → Taste).</summary>
        public Dictionary<string, ushort> Binds { get; set; } = new();
    }

    private static string? file;
    private static GamepadFile data = new();
    private static long nextCheck;
    private static DateTime stamp;

    public static GamepadFile Settings
    {
        get
        {
            var now = Environment.TickCount64;
            if (now >= nextCheck)
            {
                nextCheck = now + 1000;
                Reload();
            }

            return data;
        }
    }

    public static GamepadButtonsFlags Bind(PadAction a)
    {
        var d = Settings;
        return d.Binds.TryGetValue(a.ToString(), out var v) ? (GamepadButtonsFlags)v : DefaultBinds[(int)a];
    }

    private static void Reload()
    {
        try
        {
            if (file == null || !File.Exists(file)) return;
            var t = File.GetLastWriteTimeUtc(file);
            if (t == stamp) return;
            stamp = t;
            var d = JsonSerializer.Deserialize<GamepadFile>(File.ReadAllText(file));
            if (d != null)
            {
                d.Binds ??= new Dictionary<string, ushort>();
                data = d;
            }
        }
        catch (Exception)
        {
            // alter Wert bleibt
        }
    }

    private static void Write()
    {
        try
        {
            if (file == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(data));
            stamp = File.GetLastWriteTimeUtc(file);
        }
        catch (Exception)
        {
            // nur für diese Sitzung
        }
    }

    /// <summary>Anzeigename einer Taste im gewählten Beschriftungsstil.</summary>
    public static string ButtonName(GamepadButtonsFlags b)
    {
        var xbox = data.LabelStyle == 1;
        return b switch
        {
            GamepadButtonsFlags.None => Loc.T("Keine"),
            GamepadButtonsFlags.South => xbox ? "A" : Loc.T("Kreuz"),
            GamepadButtonsFlags.East => xbox ? "B" : Loc.T("Kreis"),
            GamepadButtonsFlags.West => xbox ? "X" : Loc.T("Viereck"),
            GamepadButtonsFlags.North => xbox ? "Y" : Loc.T("Dreieck"),
            GamepadButtonsFlags.L1 => xbox ? "LB" : "L1",
            GamepadButtonsFlags.R1 => xbox ? "RB" : "R1",
            GamepadButtonsFlags.L2 => xbox ? "LT" : "L2",
            GamepadButtonsFlags.R2 => xbox ? "RT" : "R2",
            GamepadButtonsFlags.L3 => xbox ? "LS" : "L3",
            GamepadButtonsFlags.R3 => xbox ? "RS" : "R3",
            GamepadButtonsFlags.Select => xbox ? "View" : "Touchpad/Select",
            GamepadButtonsFlags.Start => xbox ? "Menu" : "Options/Start",
            GamepadButtonsFlags.DPadUp => Loc.T("Steuerkreuz hoch"),
            GamepadButtonsFlags.DPadDown => Loc.T("Steuerkreuz runter"),
            GamepadButtonsFlags.DPadLeft => Loc.T("Steuerkreuz links"),
            GamepadButtonsFlags.DPadRight => Loc.T("Steuerkreuz rechts"),
            _ => b.ToString(),
        };
    }

    /// <summary>Auswahl einer Taste (für Plugin-eigene Belegungen, z. B. die Action Cam).</summary>
    public static bool ButtonCombo(string label, ref GamepadButtonsFlags value, string? tooltip = null, bool allowNone = true)
    {
        var list = allowNone ? Buttons : Buttons.Where(b => b != GamepadButtonsFlags.None).ToArray();
        var names = list.Select(ButtonName).ToArray();
        var idx = Array.IndexOf(list, value);
        if (idx < 0) idx = 0;
        if (!Widgets.Combo(label, ref idx, names, tooltip)) return false;
        value = list[idx];
        return true;
    }

    // ------------------------------------------------------------------ Dienste, gemeinsame Daten

    private sealed class Services
    {
        [PluginService] public IFramework Framework { get; set; } = null!;
        [PluginService] public IGameInteropProvider Interop { get; set; } = null!;
    }

    private static IDalamudPluginInterface? pi;
    private static Services? svc;
    private static string plugin = "";
    private static Dictionary<string, long>? shared;
    private static Dictionary<string, string>? sharedWindows;
    private static Hook<PadDevice.Delegates.Update>? padHook;
    private static bool leader;

    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName)
    {
        if (pi != null) return;
        try
        {
            var s = new Services();
            pluginInterface.Inject(s);
            svc = s;
            pi = pluginInterface;
            plugin = pluginName;
            try
            {
                var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
                file = Path.Combine(SharedConfig.Dir(root), "gamepad.json");
            }
            catch (Exception)
            {
                file = null;
            }

            Reload();
            try { shared = pluginInterface.GetOrCreateData(ShareTag, () => new Dictionary<string, long>()); }
            catch (Exception) { shared = null; }
            try { sharedWindows = pluginInterface.GetOrCreateData(WindowsTag, () => new Dictionary<string, string>()); }
            catch (Exception) { sharedWindows = null; }

            try
            {
                padHook = svc.Interop.HookFromAddress<PadDevice.Delegates.Update>((nint)PadDevice.StaticVirtualTablePointer->Update, PadDetour);
                padHook.Enable();
            }
            catch (Exception)
            {
                padHook = null;
            }

            pluginInterface.UiBuilder.Draw += OnDraw;
        }
        catch (Exception)
        {
            pi = null;
            svc = null;
        }
    }

    public static void Dispose()
    {
        if (pi == null) return;
        try
        {
            if (leader && menuMode) ExitMenu();
            pi.UiBuilder.Draw -= OnDraw;
            padHook?.Dispose();
            if (shared != null)
            {
                lock (shared)
                {
                    shared.Remove("v:" + plugin);
                    shared.Remove("t:" + plugin);
                    shared.Remove("strip:" + plugin);
                    if (leader) shared["mode"] = 0;
                }

                pi.RelinquishData(ShareTag);
            }

            if (sharedWindows != null)
            {
                lock (sharedWindows) sharedWindows.Remove(plugin);
                pi.RelinquishData(WindowsTag);
            }
        }
        catch (Exception) { /* ignorieren */ }

        padHook = null;
        pi = null;
        svc = null;
        shared = null;
        sharedWindows = null;
        leader = false;
    }

    private static long Get(string key)
    {
        if (shared == null) return 0;
        lock (shared) return shared.TryGetValue(key, out var v) ? v : 0;
    }

    private static void Set(string key, long value)
    {
        if (shared == null) return;
        lock (shared) shared[key] = value;
    }

    private static int Frame => ImGui.GetFrameCount();

    /// <summary>Hat gerade ein Plugin-Fenster den Controller (Menüsteuerung)? Gilt für alle Plugins.</summary>
    public static bool MenuActive => shared != null ? Get("mode") == 1 : menuMode;

    /// <summary>
    /// Diese Tasten dem Spiel wegnehmen (bis zum nächsten Aufruf; 0 = keine). Für Plugin-eigene Pad-Belegungen, z. B. die
    /// Umschalttaste der Action Cam. Gilt ab der nächsten Pad-Abfrage.
    /// </summary>
    public static void SetStrip(GamepadButtonsFlags mask) => Set("strip:" + plugin, (long)mask);

    // ------------------------------------------------------------------ Pad-Abfrage (nur Leiter)

    private static ushort rawButtons, prevRaw;
    private static int pressedEdges; // Flanken seit dem letzten Zeichnen (ushort-Bits)
    private static Vector2 leftStick, rightStick; // -1..1, y nach oben positiv
    private static uint lastPadTick;
    private static volatile bool menuMode;
    private static volatile bool stripFocus;

    private static void PadDetour(PadDevice* pad)
    {
        padHook!.Original(pad);
        try
        {
            if (!leader) return;
            ref var d = ref pad->GamepadInputData;
            var raw = (ushort)d.Buttons;
            var ls = new Vector2(d.LeftStickX, d.LeftStickY) / 99f;
            var rs = new Vector2(d.RightStickX, d.RightStickY) / 99f;
            var dz = Math.Clamp(data.Deadzone, 0.05f, 0.8f);
            if (raw != prevRaw || ls.Length() > dz || rs.Length() > dz) lastPadTick = (uint)Environment.TickCount;
            Interlocked.Or(ref pressedEdges, raw & ~prevRaw);
            prevRaw = raw;
            rawButtons = raw;
            leftStick = ls;
            rightStick = rs;

            if (!data.Enabled) return;
            if (menuMode)
            {
                // Spiel bekommt nichts außer Start (Systemmenü; beendet die Menüsteuerung)
                const GamepadButtonsFlags keep = GamepadButtonsFlags.Start;
                d.Buttons &= keep;
                d.ButtonsPressed &= keep;
                d.ButtonsReleased &= keep;
                d.ButtonsRepeat &= keep;
                d.LeftStickX = d.LeftStickY = d.RightStickX = d.RightStickY = 0;
                return;
            }

            long strip = 0;
            if (shared != null)
                lock (shared)
                    foreach (var (k, v) in shared)
                        if (k.StartsWith("strip:", StringComparison.Ordinal))
                            strip |= v;
            if (stripFocus) strip |= (long)Bind(PadAction.Focus);
            if (strip == 0) return;
            var m = (GamepadButtonsFlags)(ushort)~strip;
            d.Buttons &= m;
            d.ButtonsPressed &= m;
            d.ButtonsReleased &= m;
            d.ButtonsRepeat &= m;
        }
        catch (Exception)
        {
            // nie das Spiel stören
        }
    }

    // ------------------------------------------------------------------ Zeichnen (jedes Plugin)

    private static readonly Dictionary<Window, bool> WasOpen = new();
    private static bool primed;
    private static readonly List<(string Name, int Until)> PendingFocus = new();

    private static IEnumerable<Window> MyWindows()
    {
        foreach (var w in EscClose.TrackedWindows())
        {
            if (!w.IsOpen || !w.RespectCloseHotkey) continue;
            if ((w.Flags & (ImGuiWindowFlags.NoNavInputs | ImGuiWindowFlags.NoNavFocus)) != 0) continue;
            yield return w;
        }
    }

    private static void OnDraw()
    {
        if (pi == null) return;
        try
        {
            var now = Environment.TickCount64;
            var frame = Frame;
            Set("v:" + plugin, ModuleVersion);
            Set("t:" + plugin, now);
            leader = ComputeLeader(now);

            // Eigene offene Fenster veröffentlichen; neu geöffnete bekommen den Controller, wenn er zuletzt benutzt wurde
            var mine = MyWindows().ToList();
            if (sharedWindows != null)
                lock (sharedWindows) sharedWindows[plugin] = string.Join('\n', mine.Select(w => w.WindowName));

            var padLast = PadWasLast();
            foreach (var w in EscClose.TrackedWindows())
            {
                var open = w.IsOpen;
                WasOpen.TryGetValue(w, out var was);
                WasOpen[w] = open;
                if (primed && open && !was && padLast && Settings.Enabled && Settings.AutoFocus && mine.Contains(w))
                    PendingFocus.Add((w.WindowName, frame + 20));
            }

            primed = true;
            for (var i = PendingFocus.Count - 1; i >= 0; i--)
            {
                var (name, until) = PendingFocus[i];
                var win = ImGuiP.FindWindowByName(name);
                if (!win.IsNull && win.WasActive)
                {
                    ImGuiP.FocusWindow(win);
                    Set("enter", frame);
                    PendingFocus.RemoveAt(i);
                }
                else if (frame > until) PendingFocus.RemoveAt(i);
            }

            // Schließen-Wunsch für das fokussierte Fenster: das besitzende Plugin schließt es
            var close = Get("close");
            if (close != 0)
            {
                if (frame - close > 3) Set("close", 0);
                else if (FocusedRoot() is { } root)
                    foreach (var w in mine)
                    {
                        var win = ImGuiP.FindWindowByName(w.WindowName);
                        if (win.IsNull || win.Handle != root.Handle) continue;
                        w.IsOpen = false;
                        Set("close", 0);
                        break;
                    }
            }

            if (leader) LeaderDraw(mine);
        }
        catch (Exception)
        {
            // ohne Controller weiter
        }
    }

    private static bool ComputeLeader(long now)
    {
        if (shared == null) return true;
        string? best = null;
        long bestV = -1;
        lock (shared)
            foreach (var (k, v) in shared)
            {
                if (!k.StartsWith("v:", StringComparison.Ordinal)) continue;
                var name = k[2..];
                if (!shared.TryGetValue("t:" + name, out var t) || now - t > 3000) continue;
                if (v > bestV || (v == bestV && string.CompareOrdinal(name, best) < 0))
                {
                    best = name;
                    bestV = v;
                }
            }

        return best == null || best == plugin;
    }

    /// <summary>Wurde der Controller zuletzt benutzt (nach Maus und Tastatur)? Nur verlässlich, solange ein Leiter läuft.</summary>
    public static bool PadWasLast()
    {
        var pad = leader ? lastPadTick : (uint)Get("padlast");
        if (pad == 0) return false;
        return (int)(pad - LastKbmTick()) >= 0;
    }

    private static uint LastKbmTick()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : 0;
    }

    private static ImGuiWindowPtr? FocusedRoot()
    {
        var nav = ImGui.GetCurrentContext().NavWindow;
        if (nav.IsNull) return null;
        var root = nav.RootWindow;
        return root.IsNull ? nav : root;
    }

    // ------------------------------------------------------------------ Leiter: Menüsteuerung

    private static bool hadNavKeyboard;
    private static bool hadSetMousePos;
    private static int retryDir = -1;      // Pfeil, der im Unterbereich nichts bewegt hat
    private static uint retryNavId;
    private static int retryFrame;
    private static int notOursFrames;
    private static readonly bool[] ArrowDown = new bool[4];
    private static readonly ImGuiKey[] ArrowKeys = { ImGuiKey.LeftArrow, ImGuiKey.RightArrow, ImGuiKey.UpArrow, ImGuiKey.DownArrow };
    private static int clickPhase; // 0 nichts, 1 Position gesetzt, 2 Taste unten
    private static int clickButton;
    private static GamepadButtonsFlags clickHeldBy;
    private static long adjustNext;
    private static int adjustDir;

    private static List<ImGuiWindowPtr> OurWindows()
    {
        var result = new List<ImGuiWindowPtr>();
        if (sharedWindows == null) return result;
        List<string> names;
        lock (sharedWindows) names = sharedWindows.Values.SelectMany(v => v.Split('\n', StringSplitOptions.RemoveEmptyEntries)).ToList();
        foreach (var n in names)
        {
            var w = ImGuiP.FindWindowByName(n);
            if (!w.IsNull && (w.Active || w.WasActive) && !w.Hidden) result.Add(w);
        }

        return result;
    }

    /// <summary>Oberstes (zuletzt fokussiertes) unserer Fenster.</summary>
    private static ImGuiWindowPtr? Topmost(List<ImGuiWindowPtr> ours)
    {
        var list = ImGui.GetCurrentContext().Windows;
        for (var i = list.Size - 1; i >= 0; i--)
        {
            var w = list[i];
            foreach (var o in ours)
                if (o.Handle == w.Handle)
                    return o;
        }

        return ours.Count > 0 ? ours[0] : null;
    }

    private static void LeaderDraw(List<Window> mine)
    {
        Set("padlast", lastPadTick);
        var cfg = Settings;
        var edges = (GamepadButtonsFlags)(ushort)Interlocked.Exchange(ref pressedEdges, 0);
        var ours = OurWindows();
        stripFocus = cfg.Enabled && !menuMode && ours.Count > 0 && Bind(PadAction.Focus) != GamepadButtonsFlags.None;

        if (!cfg.Enabled)
        {
            if (menuMode) ExitMenu();
            return;
        }

        if (!menuMode)
        {
            var enter = Get("enter");
            if (enter != 0 && Frame - enter <= 3)
            {
                Set("enter", 0);
                if (FocusedRoot() is { } fr && ours.Any(o => o.Handle == fr.Handle)) EnterMenu(fr);
            }
            else if (Has(edges, Bind(PadAction.Focus)) && Topmost(ours) is { } top)
                EnterMenu(top);

            if (!menuMode) return;
        }

        // ---- Menüsteuerung beenden?
        var root = FocusedRoot();
        var isOurs = root is { } r && ours.Any(o => o.Handle == r.Handle);
        notOursFrames = isOurs ? 0 : notOursFrames + 1;
        var kbm = (int)(LastKbmTick() - lastPadTick) > 0;
        if (ours.Count == 0 || notOursFrames > 2 || kbm || Has(edges, GamepadButtonsFlags.Start))
        {
            ExitMenu();
            return;
        }

        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        var ctx = ImGui.GetCurrentContext();

        // ---- Laufender Klick: Position → Taste unten → (Taste losgelassen) Taste oben
        if (clickPhase == 1)
        {
            io.AddMouseButtonEvent(clickButton, true);
            clickPhase = 2;
        }
        else if (clickPhase == 2 && (rawButtons & (ushort)clickHeldBy) == 0)
        {
            io.AddMouseButtonEvent(clickButton, false);
            clickPhase = 0;
        }

        // ---- Bewegen: Steuerkreuz bzw. linker Stick → Pfeiltasten (ImGui wiederholt selbst)
        var dz = Math.Clamp(cfg.Deadzone, 0.05f, 0.8f);
        var stick = cfg.StickNavigates ? leftStick : Vector2.Zero;
        var dirs = new[]
        {
            (rawButtons & (ushort)GamepadButtonsFlags.DPadLeft) != 0 || stick.X < -0.5f,
            (rawButtons & (ushort)GamepadButtonsFlags.DPadRight) != 0 || stick.X > 0.5f,
            (rawButtons & (ushort)GamepadButtonsFlags.DPadUp) != 0 || stick.Y > 0.5f,
            (rawButtons & (ushort)GamepadButtonsFlags.DPadDown) != 0 || stick.Y < -0.5f,
        };

        // Schieberegler unter der Markierung: links/rechts stellen den Wert ein statt weiterzuspringen
        var adjusting = Get("adj.id") == ctx.NavId && ctx.NavId != 0 && Frame - Get("adj.f") <= 2;
        if (adjusting)
        {
            var dir = dirs[0] ? -1 : dirs[1] ? 1 : 0;
            var nowMs = Environment.TickCount64;
            if (dir == 0) adjustDir = 0;
            else if (dir != adjustDir)
            {
                adjustDir = dir;
                adjustNext = nowMs + 350;
                Set("adj.steps", Get("adj.steps") + dir);
            }
            else if (nowMs >= adjustNext)
            {
                adjustNext = nowMs + 50;
                Set("adj.steps", Get("adj.steps") + dir);
            }

            dirs[0] = dirs[1] = false;
        }
        else adjustDir = 0;

        // Hat ein Pfeil in einem Unterbereich (Child-Fenster) nichts bewegt, zurück in das umgebende Fenster und dort weiter
        if (retryDir >= 0 && Frame - retryFrame >= 3)
        {
            var nw = ctx.NavWindow;
            if (ctx.NavId == retryNavId && !nw.IsNull && nw.Handle != nw.RootWindow.Handle && (nw.Flags & ImGuiWindowFlags.ChildWindow) != 0
                && ctx.OpenPopupStack.Size == 0)
            {
                Tap(ImGuiKey.Escape);
                io.AddKeyEvent(ArrowKeys[retryDir], true);
                if (!ArrowDown[retryDir]) io.AddKeyEvent(ArrowKeys[retryDir], false);
            }

            retryDir = -1;
        }

        for (var i = 0; i < 4; i++)
            if (dirs[i] != ArrowDown[i])
            {
                ArrowDown[i] = dirs[i];
                io.AddKeyEvent(ArrowKeys[i], dirs[i]);
                if (dirs[i])
                {
                    ctx.NavDisableHighlight = false;
                    ctx.NavDisableMouseHover = true;
                    retryDir = i;
                    retryNavId = ctx.NavId;
                    retryFrame = Frame;
                }
            }

        // ---- Tasten
        var popup = ctx.OpenPopupStack.Size > 0;
        if (Has(edges, Bind(PadAction.Confirm)))
        {
            if (io.WantTextInput) Tap(ImGuiKey.Enter);
            else if (NavChild() is { } child && child.Size.Y > ImGui.GetFrameHeight() * 2.5f)
            {
                // Markiert ist ein größerer Unterbereich (Liste o. ä.): hineingehen statt mitten hinein zu klicken
                ImGuiP.FocusWindow(child);
                FocusNav(child);
            }
            else if (!adjusting) StartClick(0, Bind(PadAction.Confirm));
        }

        if (Has(edges, Bind(PadAction.Back)))
        {
            var inChild = !ctx.NavWindow.IsNull && (ctx.NavWindow.Flags & ImGuiWindowFlags.ChildWindow) != 0
                          && (ctx.NavWindow.Flags & ImGuiWindowFlags.Popup) == 0 && ChildNavItems(ctx.NavWindow) > 1;
            if (io.WantTextInput || popup || ctx.ActiveId != 0 || inChild) Tap(ImGuiKey.Escape);
            else Set("close", Frame);
        }

        if (Has(edges, Bind(PadAction.Context)) && !io.WantTextInput) StartClick(1, Bind(PadAction.Context));
        if (Has(edges, Bind(PadAction.TabPrev))) SetTab(-1);
        if (Has(edges, Bind(PadAction.TabNext))) SetTab(1);
        if (Has(edges, Bind(PadAction.SubPrev))) SetTab(-2);
        if (Has(edges, Bind(PadAction.SubNext))) SetTab(2);

        if (Has(edges, Bind(PadAction.Focus)) && ours.Count > 1 && root is { } cur)
        {
            // Nächstes Fenster in fester Reihenfolge (nach Name), damit wiederholtes Drücken alle durchläuft
            var sorted = ours.OrderBy(o => Marshal.PtrToStringUTF8((nint)o.Name) ?? "", StringComparer.Ordinal).ToList();
            var idx = sorted.FindIndex(o => o.Handle == cur.Handle);
            var next = sorted[(idx + 1) % sorted.Count];
            ImGuiP.FocusWindow(next);
            FocusNav(next);
        }

        var tab = Get("tab");
        if (tab != 0 && Frame - Get("tab.f") > 3) Set("tab", 0);

        // ---- Rechter Stick scrollt das markierte Fenster (bzw. das nächste scrollbare darüber)
        if (MathF.Abs(rightStick.Y) > dz && !ctx.NavWindow.IsNull)
        {
            var w = ctx.NavWindow;
            while (!w.IsNull && w.ScrollMax.Y <= 0f && w.Handle != w.RootWindow.Handle) w = w.ParentWindow;
            if (!w.IsNull && w.ScrollMax.Y > 0f)
            {
                var v = (MathF.Abs(rightStick.Y) - dz) / (1f - dz) * MathF.Sign(rightStick.Y);
                var y = Math.Clamp(w.Scroll.Y - v * cfg.ScrollSpeed * Theme.S * io.DeltaTime, 0f, w.ScrollMax.Y);
                ImGuiP.SetScrollY(w, y);
            }
        }
    }

    /// <summary>Ist das markierte Element ein Unterbereich (Child-Fenster) des Navigationsfensters?</summary>
    private static ImGuiWindowPtr? NavChild()
    {
        var ctx = ImGui.GetCurrentContext();
        if (ctx.NavId == 0 || ctx.NavWindow.IsNull) return null;
        var list = ctx.Windows;
        for (var i = 0; i < list.Size; i++)
        {
            var w = list[i];
            if (w.ParentWindow.Handle == ctx.NavWindow.Handle && w.ChildId == ctx.NavId && (w.Flags & ImGuiWindowFlags.ChildWindow) != 0)
                return w;
        }

        return null;
    }

    /// <summary>Grob: hat das Child-Fenster mehr als ein Element (sonst ist Zurück = Fenster schließen sinnvoller)?</summary>
    private static int ChildNavItems(ImGuiWindowPtr w) => w.Size.Y > ImGui.GetFrameHeight() * 2.5f ? 2 : 1;

    private static bool Has(GamepadButtonsFlags edges, GamepadButtonsFlags b) => b != GamepadButtonsFlags.None && (edges & b) == b;

    private static void Tap(ImGuiKey key)
    {
        var io = ImGui.GetIO();
        io.AddKeyEvent(key, true);
        io.AddKeyEvent(key, false);
    }

    private static void SetTab(int dir)
    {
        Set("tab", dir);
        Set("tab.f", Frame);
    }

    /// <summary>Klick (0 links, 1 rechts) auf die Mitte des markierten Elements, ohne den echten Mauszeiger zu bewegen.</summary>
    private static void StartClick(int button, GamepadButtonsFlags heldBy)
    {
        var ctx = ImGui.GetCurrentContext();
        var nav = ctx.NavWindow;
        if (nav.IsNull || ctx.NavId == 0)
        {
            // Noch nichts markiert: erstes Element wählen
            if (!nav.IsNull) FocusNav(nav);
            return;
        }

        var rect = ImGuiP.WindowRectRelToAbs(nav, nav.NavRectRel[0]);
        var center = (rect.Min + rect.Max) / 2f;
        var io = ImGui.GetIO();
        if (clickPhase == 2) io.AddMouseButtonEvent(clickButton, false);
        io.AddMousePosEvent(center.X, center.Y);
        clickButton = button;
        clickHeldBy = heldBy;
        clickPhase = 1;
    }

    private static void FocusNav(ImGuiWindowPtr win)
    {
        var ctx = ImGui.GetCurrentContext();
        ctx.NavDisableHighlight = false;
        ctx.NavDisableMouseHover = true;
        try { ImGuiP.NavInitWindow(win, false); }
        catch (Exception) { /* ältere Bindung */ }
    }

    private static void EnterMenu(ImGuiWindowPtr win)
    {
        var io = ImGui.GetIO();
        if (!menuMode)
        {
            hadNavKeyboard = (io.ConfigFlags & ImGuiConfigFlags.NavEnableKeyboard) != 0;
            hadSetMousePos = (io.ConfigFlags & ImGuiConfigFlags.NavEnableSetMousePos) != 0;
        }

        // Kein Springen des echten Mauszeigers (zählte sonst als Mausbenutzung und beendete die Menüsteuerung)
        io.ConfigFlags &= ~ImGuiConfigFlags.NavEnableSetMousePos;
        menuMode = true;
        stripFocus = false;
        notOursFrames = 0;
        // Gedrückt gehaltene Tasten zählen nicht als neuer Druck
        Interlocked.Exchange(ref pressedEdges, 0);
        Set("mode", 1);
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        ImGuiP.FocusWindow(win);
        FocusNav(win);
    }

    private static void ExitMenu()
    {
        menuMode = false;
        Set("mode", 0);
        try
        {
            var io = ImGui.GetIO();
            for (var i = 0; i < 4; i++)
                if (ArrowDown[i])
                {
                    ArrowDown[i] = false;
                    io.AddKeyEvent(ArrowKeys[i], false);
                }

            if (clickPhase == 2) io.AddMouseButtonEvent(clickButton, false);
            clickPhase = 0;
            if (!hadNavKeyboard) io.ConfigFlags &= ~ImGuiConfigFlags.NavEnableKeyboard;
            if (hadSetMousePos) io.ConfigFlags |= ImGuiConfigFlags.NavEnableSetMousePos;
            retryDir = -1;
            ImGui.GetCurrentContext().NavDisableHighlight = true;
        }
        catch (Exception) { /* ignorieren */ }
    }

    // ------------------------------------------------------------------ API für Fenster und Bedienelemente

    /// <summary>
    /// Im Fenster (zwischen Begin/End) aufrufen: Reiterwechsel für dieses Fenster abholen. <paramref name="level"/> 1 = nur L1/R1
    /// (dir ±1), 2 = nur L2/R2 (Unterreiter, dir ±1), 0 = beides (dir ±1 bzw. ±2). Nur das fokussierte Fenster bekommt ihn.
    /// </summary>
    public static bool TakeTab(out int dir, int level = 0)
    {
        dir = 0;
        if (shared == null || !MenuActive) return false;
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)) return false;
        lock (shared)
        {
            if (!shared.TryGetValue("tab", out var t) || t == 0) return false;
            if (shared.TryGetValue("tab.f", out var f) && Frame - f > 3) return false;
            var lv = Math.Abs(t) >= 2 ? 2 : 1;
            if (level != 0 && level != lv) return false;
            shared["tab"] = 0;
            dir = level == 0 ? (int)t : Math.Sign(t);
        }

        return true;
    }

    /// <summary>
    /// Abgeholten Reiterwechsel weiterreichen (z. B. ein Fenster ohne eigene Reiter gibt L1/R1 an die Unterreiter seiner Seite):
    /// <paramref name="level"/> 2 = als Unterreiter.
    /// </summary>
    public static void Repost(int dir, int level)
    {
        if (shared == null || dir == 0) return;
        lock (shared)
        {
            shared["tab"] = Math.Sign(dir) * level;
            shared["tab.f"] = Frame;
        }
    }

    /// <summary>Reiterwechsel auf eine Liste anwenden (umlaufend). ±2 (Unterreiter) zählt hier wie ±1.</summary>
    public static int Cycle(int index, int count, int dir) => count <= 0 ? index : ((index + Math.Sign(dir)) % count + count) % count;

    /// <summary>
    /// Direkt nach einem Schieberegler-Element aufrufen: ist es markiert, stellen links/rechts den Wert ein. Liefert die Schritte
    /// (−n … +n) seit dem letzten Bild.
    /// </summary>
    public static int AdjustSteps()
    {
        if (shared == null || !MenuActive || !ImGui.IsItemFocused()) return 0;
        var id = ImGuiP.GetItemID();
        lock (shared)
        {
            shared["adj.id"] = id;
            shared["adj.f"] = Frame;
            if (!shared.TryGetValue("adj.steps", out var s) || s == 0) return 0;
            shared["adj.steps"] = 0;
            return (int)s;
        }
    }

    // ------------------------------------------------------------------ Einstellungen zeichnen

    /// <summary>Einstellungen der Menüsteuerung (gelten für Simplify und Immersify). In eine Karte zeichnen.</summary>
    public static bool DrawSettings()
    {
        var d = Settings;
        var changed = false;
        var on = d.Enabled;
        if (Widgets.Toggle("Gamecontroller in Plugin-Fenstern", ref on,
                           "Steuerkreuz/linker Stick wählen, Bestätigen klickt, Zurück schließt. Solange ein Fenster den Controller hat, bekommt das Spiel keine Pad-Eingaben (Start geht durch). Maus oder Tastatur geben ihn ans Spiel zurück. Gilt für Simplify und Immersify."))
        {
            d.Enabled = on;
            changed = true;
        }

        if (on)
        {
            var auto = d.AutoFocus;
            if (Widgets.Toggle("Neue Fenster bekommen den Controller", ref auto,
                               "Wie bei Spielfenstern: Öffnest du ein Fenster und hast zuletzt den Controller benutzt, steuert er gleich dieses Fenster."))
            {
                d.AutoFocus = auto;
                changed = true;
            }

            var stick = d.StickNavigates;
            if (Widgets.Toggle("Linker Stick wählt wie das Steuerkreuz", ref stick))
            {
                d.StickNavigates = stick;
                changed = true;
            }

            var style = d.LabelStyle;
            if (Widgets.Choice("Tastenbeschriftung", "padlabels", ref style, LabelStyleNames))
            {
                d.LabelStyle = style;
                changed = true;
            }

            var scroll = d.ScrollSpeed;
            if (Widgets.Slider("Scrollen (rechter Stick)", ref scroll, 300f, 3000f, "%.0f px/s"))
            {
                d.ScrollSpeed = scroll;
                changed = true;
            }

            var dzv = d.Deadzone * 100f;
            if (Widgets.Slider("Totzone der Sticks", ref dzv, 5f, 60f, "%.0f %%"))
            {
                d.Deadzone = dzv / 100f;
                changed = true;
            }

            for (var i = 0; i < ActionNames.Length; i++)
            {
                var a = (PadAction)i;
                var b = Bind(a);
                if (ButtonCombo(ActionNames[i], ref b, ActionHints[i], a != PadAction.Confirm && a != PadAction.Back))
                {
                    d.Binds[a.ToString()] = (ushort)b;
                    changed = true;
                }
            }

            if (Widgets.Button(Loc.T("Belegung zurücksetzen") + "##padreset"))
            {
                d.Binds.Clear();
                changed = true;
            }
        }

        if (changed) Write();
        return changed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}
