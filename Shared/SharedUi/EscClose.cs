using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SharedUi;

/// <summary>
/// Esc schließt Plugin-Fenster wie Spielfenster: das zuletzt geöffnete bzw. benutzte Fenster zuerst, auch wenn gerade das Spiel
/// den Fokus hat. Ist ein Spielfenster neuer, bekommt das Spiel die Taste. Über Simplify und Immersify abgestimmt (gemeinsame Daten
/// „SharedUi.Esc.v1“), damit ein Tastendruck genau ein Fenster schließt.
///
/// Angemeldet werden Fenster mit <see cref="Register"/> (ModernWindow macht das selbst) oder alle Fenster eines WindowSystems mit
/// <see cref="Track"/>; Fenster mit RespectCloseHotkey = false (Minimap, Kompass, HUD-Elemente) bleiben außen vor.
/// Hat ein ImGui-Fenster den Tastaturfokus, schließt Dalamud selbst (RespectCloseHotkey).
/// </summary>
public static unsafe class EscClose
{
    private const string ShareTag = "SharedUi.Esc.v1";

    private sealed class Services
    {
        [PluginService] public IFramework Framework { get; set; } = null!;
        [PluginService] public IKeyState KeyState { get; set; } = null!;
    }

    private static IDalamudPluginInterface? pi;
    private static Services? svc;
    private static string plugin = "";
    private static Dictionary<string, long>? shared;

    private static readonly List<Window> Windows = new();
    private static readonly List<WindowSystem> Systems = new();
    private static readonly Dictionary<Window, long> Stamps = new();
    /// <summary>Fokussierte Spielfenster → seit wann (neuestes offenes bestimmt, ob das Spiel die Taste bekommt).</summary>
    private static readonly Dictionary<nint, long> GameFocus = new();
    private static long gameStamp;
    private static bool escWas;
    private static bool imguiKeyboard;

    /// <summary>Gilt nicht, solange das true liefert (z. B. Layout-Editor mit eigener Esc-Logik).</summary>
    public static Func<bool>? Suspended;

    /// <summary>
    /// Layout-Editor offen und von diesem Plugin gezeichnet? Dann wird Esc auch ohne ImGui-Fokus an den Editor weitergereicht
    /// (<see cref="TakeEditorEscape"/>), sonst sähe er die Taste nur, wenn eines seiner Fenster den Tastaturfokus hat.
    /// </summary>
    public static Func<bool>? EditorOwnsEscape;

    private static bool editorEsc;

    /// <summary>Layout-Editor hat verschiebbare Elemente ausgewählt: Pfeiltasten gehören ihm (nicht der Kamera).</summary>
    public static Func<bool>? EditorWantsArrows;

    private static Vector2 arrowStep;
    private static readonly long[] ArrowNext = new long[4];
    private static readonly VirtualKey[] ArrowKeys = { VirtualKey.LEFT, VirtualKey.RIGHT, VirtualKey.UP, VirtualKey.DOWN };
    private static readonly Vector2[] ArrowDirs = { new(-1, 0), new(1, 0), new(0, -1), new(0, 1) };

    /// <summary>Gesammelte Pfeiltasten-Schritte für den Layout-Editor abholen (px, Umschalt = 10 px je Druck).</summary>
    public static Vector2 TakeEditorArrows()
    {
        var s = arrowStep;
        arrowStep = Vector2.Zero;
        return s;
    }

    /// <summary>Pfeiltasten von der Spieltastatur lesen und dem Spiel wegnehmen, solange der Editor sie braucht.</summary>
    private static void PollArrows()
    {
        if (svc == null) return;
        if (!(EditorOwnsEscape?.Invoke() ?? false) || !(EditorWantsArrows?.Invoke() ?? false) || imguiKeyboard || IsTyping())
        {
            arrowStep = Vector2.Zero;
            Array.Clear(ArrowNext);
            return;
        }

        var now = Environment.TickCount64;
        var step = svc.KeyState[VirtualKey.SHIFT] ? 10f : 1f;
        for (var i = 0; i < 4; i++)
        {
            if (!svc.KeyState[ArrowKeys[i]])
            {
                ArrowNext[i] = 0;
                continue;
            }

            svc.KeyState[ArrowKeys[i]] = false; // Kamera dreht sich nicht
            if (ArrowNext[i] == 0)
            {
                arrowStep += ArrowDirs[i] * step;
                ArrowNext[i] = now + 350;
            }
            else if (now >= ArrowNext[i])
            {
                arrowStep += ArrowDirs[i] * step;
                ArrowNext[i] = now + 35;
            }
        }
    }

    /// <summary>Esc für den Layout-Editor abholen (einmal je Tastendruck).</summary>
    public static bool TakeEditorEscape()
    {
        if (!editorEsc) return false;
        editorEsc = false;
        return true;
    }

    /// <summary>Einmal beim Start (macht <see cref="Layout.LayoutHub.Init"/> automatisch).</summary>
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
            try { shared = pluginInterface.GetOrCreateData(ShareTag, () => new Dictionary<string, long>()); }
            catch (Exception) { shared = null; }
            svc.Framework.Update += OnUpdate;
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
            svc!.Framework.Update -= OnUpdate;
            pi.UiBuilder.Draw -= OnDraw;
            if (shared != null)
            {
                lock (shared) shared.Remove(plugin);
                pi.RelinquishData(ShareTag);
            }
        }
        catch (Exception) { /* ignorieren */ }

        Windows.Clear();
        Systems.Clear();
        Stamps.Clear();
        pi = null;
        svc = null;
        shared = null;
    }

    /// <summary>Ein Fenster für Esc anmelden.</summary>
    public static void Register(Window window)
    {
        if (!Windows.Contains(window)) Windows.Add(window);
    }

    /// <summary>Alle Fenster eines WindowSystems für Esc anmelden (auch später hinzugefügte).</summary>
    public static void Track(WindowSystem system)
    {
        if (!Systems.Contains(system)) Systems.Add(system);
    }

    /// <summary>Alle angemeldeten Fenster (für <see cref="Gamepad"/>).</summary>
    internal static IEnumerable<Window> TrackedWindows() => All();

    private static IEnumerable<Window> All()
    {
        foreach (var w in Windows) yield return w;
        foreach (var s in Systems)
            foreach (var iw in s.Windows)
                if (iw is Window w && !Windows.Contains(w))
                    yield return w;
    }

    private static void OnDraw()
    {
        // Texteingabe in ImGui: Esc gehört dem Eingabefeld
        imguiKeyboard = ImGui.GetIO().WantTextInput;

        var now = Environment.TickCount64;
        foreach (var w in All())
        {
            if (!w.RespectCloseHotkey) continue;
            if (!w.IsOpen)
            {
                Stamps.Remove(w);
                continue;
            }

            if (!Stamps.ContainsKey(w) || w.IsFocused) Stamps[w] = now;
        }

        long newest = 0;
        foreach (var (w, t) in Stamps)
            if (w.IsOpen && t > newest)
                newest = t;
        if (shared != null)
            lock (shared) shared[plugin] = newest;
    }

    private static void OnUpdate(IFramework framework)
    {
        if (svc == null) return;
        try
        {
            TrackGameFocus();
            PollArrows();
            bool esc;
            try { esc = svc.KeyState[VirtualKey.ESCAPE]; }
            catch (Exception) { return; }
            var pressed = esc && !escWas;
            escWas = esc;
            if (!pressed || imguiKeyboard || IsTyping())
            {
                if (!(EditorOwnsEscape?.Invoke() ?? false)) editorEsc = false;
                return;
            }

            // Layout-Editor: Esc gehört ihm (Panel → Auswahl → Editor schließen), das Spiel bekommt die Taste nicht
            if (EditorOwnsEscape?.Invoke() ?? false)
            {
                editorEsc = true;
                svc.KeyState[VirtualKey.ESCAPE] = false;
                return;
            }

            editorEsc = false;
            if (Suspended?.Invoke() ?? false) return;

            // Neuestes eigenes Fenster
            Window? mine = null;
            long mineT = 0;
            foreach (var (w, t) in Stamps)
                if (w.IsOpen && w.RespectCloseHotkey && t > mineT)
                {
                    mine = w;
                    mineT = t;
                }

            if (mine == null || mineT <= gameStamp) return;

            // Hat ein anderes Plugin ein neueres Fenster, schließt es dieses (es sieht die Taste noch)
            if (shared != null)
                lock (shared)
                    foreach (var (p, t) in shared)
                        if (p != plugin && t > mineT)
                            return;

            mine.IsOpen = false;
            Stamps.Remove(mine);
            svc.KeyState[VirtualKey.ESCAPE] = false; // Spiel soll die Taste nicht mehr sehen (kein Systemmenü)
        }
        catch (Exception)
        {
            // nie das Spiel stören
        }
    }

    /// <summary>Merkt sich, seit wann jedes fokussierte Spielfenster offen ist (HUD-Elemente und Chat zählen nicht).</summary>
    private static void TrackGameFocus()
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return;
        ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.FocusedUnitsList;
        var count = Math.Min((int)list.Count, list.Entries.Length);
        var seen = new HashSet<nint>();
        var now = Environment.TickCount64;
        for (var i = 0; i < count; i++)
        {
            var unit = list.Entries[i].Value;
            if (unit == null || !unit->IsVisible) continue;
            var name = unit->NameString;
            if (name.StartsWith('_') || name.StartsWith("ChatLog", StringComparison.Ordinal)) continue;
            seen.Add((nint)unit);
            if (!GameFocus.ContainsKey((nint)unit)) GameFocus[(nint)unit] = now;
        }

        gameStamp = 0;
        foreach (var k in new List<nint>(GameFocus.Keys))
        {
            if (!seen.Contains(k)) GameFocus.Remove(k);
            else if (GameFocus[k] > gameStamp) gameStamp = GameFocus[k];
        }
    }

    private static bool IsTyping()
    {
        var atk = RaptureAtkModule.Instance();
        return atk != null && atk->AtkModule.IsTextInputActive();
    }
}
