using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace SharedUi;

/// <summary>
/// Gemeinsame Animationen von Simplify und Immersify („jede Aktion bekommt eine Animation“).
/// Werte gleiten pro Id zu ihrem Ziel (<see cref="To"/>), Dinge blenden beim Erscheinen ein (<see cref="Appear"/>),
/// Klicks lösen einen kurzen Impuls aus (<see cref="Ripple"/>). Abschalten und Tempo gelten für alle Plugins
/// (pluginConfigs\SharedUi\motion.json, wie <see cref="SizeUnits"/> höchstens einmal pro Sekunde neu gelesen).
/// Ausgeschaltet springen alle Werte sofort ans Ziel.
/// </summary>
public static class Motion
{
    private sealed class MotionFile
    {
        public bool Enabled { get; set; } = true;
        public float Speed { get; set; } = 1f;
    }

    public static readonly string[] SpeedNames = { "Langsam", "Normal", "Schnell" };
    private static readonly float[] SpeedValues = { 0.6f, 1f, 1.6f };

    private static string? file;
    private static MotionFile data = new();
    private static long nextCheck;
    private static DateTime stamp;

    public static void Init(IDalamudPluginInterface pluginInterface)
    {
        if (file != null) return;
        try
        {
            var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
            file = Path.Combine(SharedConfig.Dir(root), "motion.json");
        }
        catch (Exception)
        {
            file = null;
        }

        Reload();
        // Sicherheitsnetz: nach einer Ausnahme mitten im Fenster bliebe die Deckkraft sonst stehen
        try { pluginInterface.UiBuilder.Draw += () => FadeStack.Clear(); }
        catch (Exception) { /* ohne */ }
    }

    private static void Check()
    {
        var now = Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 1000;
        Reload();
    }

    /// <summary>Animationen an (Standard).</summary>
    public static bool Enabled
    {
        get
        {
            Check();
            return data.Enabled;
        }
        set
        {
            data.Enabled = value;
            Write();
        }
    }

    /// <summary>Tempo-Faktor (0,6 langsam, 1 normal, 1,6 schnell).</summary>
    public static float Speed
    {
        get
        {
            Check();
            return Math.Clamp(data.Speed, 0.3f, 3f);
        }
        set
        {
            data.Speed = value;
            Write();
        }
    }

    private static void Reload()
    {
        try
        {
            if (file == null || !File.Exists(file)) return;
            var t = File.GetLastWriteTimeUtc(file);
            if (t == stamp) return;
            stamp = t;
            var d = JsonSerializer.Deserialize<MotionFile>(File.ReadAllText(file));
            if (d != null) data = d;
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

    // ------------------------------------------------------------------ Easing

    public static float OutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var u = 1f - t;
        return 1f - u * u * u;
    }

    public static float InOutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t < 0.5f ? 4f * t * t * t : 1f - MathF.Pow(-2f * t + 2f, 3f) / 2f;
    }

    /// <summary>Leichtes Überschwingen am Ende (für Schalterknöpfe, Popups).</summary>
    public static float OutBack(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        const float c1 = 1.70158f * 0.6f;
        const float c3 = c1 + 1f;
        var u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    // ------------------------------------------------------------------ Zustand je Id

    private struct Track
    {
        public float Value;
        public int Frame;
        public double Start;
    }

    private static readonly Dictionary<uint, Track> Values = new();
    private static readonly Dictionary<string, Track> Appears = new();
    private static readonly Dictionary<uint, double> Pulses = new();
    private static int lastPrune;

    private static int Frame => ImGui.GetFrameCount();
    private static double Now => ImGui.GetTime();

    /// <summary>Wie weit sich ein Wert in diesem Bild bewegen darf, wenn er in <paramref name="duration"/> s von 0 nach 1 laufen soll.</summary>
    public static float Step(float duration) =>
        Enabled ? ImGui.GetIO().DeltaTime * Speed / MathF.Max(0.01f, duration) : 1f;

    /// <summary>
    /// Wert der Id <paramref name="id"/> läuft linear zu <paramref name="goal"/> (Strecke 1 in <paramref name="duration"/> s).
    /// Beim ersten Aufruf steht er sofort am Ziel. Ergebnis ungeglättet (für Easing selbst <see cref="OutCubic"/> o. Ä. nutzen).
    /// </summary>
    public static float To(uint id, float goal, float duration = 0.15f)
    {
        Prune();
        var f = Frame;
        if (!Values.TryGetValue(id, out var tr) || f - tr.Frame > 2 || !Enabled)
        {
            // neu oder länger nicht gezeichnet (Fenster war zu): ohne Animation am Ziel
            Values[id] = new Track { Value = goal, Frame = f };
            return goal;
        }

        if (tr.Frame != f)
        {
            var step = Step(duration);
            tr.Value = tr.Value < goal ? MathF.Min(goal, tr.Value + step) : MathF.Max(goal, tr.Value - step);
            tr.Frame = f;
            Values[id] = tr;
        }

        return tr.Value;
    }

    /// <summary>Wie <see cref="To"/> für einen An/Aus-Zustand, mit Easing (Standard OutCubic).</summary>
    public static float Toggle(uint id, bool on, float duration = 0.15f, Func<float, float>? ease = null)
    {
        var v = To(id, on ? 1f : 0f, duration);
        return (ease ?? OutCubic)(v);
    }

    /// <summary>Wie <see cref="Toggle(uint,bool,float,Func{float,float})"/> mit Text-Id im aktuellen ImGui-Id-Stapel.</summary>
    public static float Toggle(string id, bool on, float duration = 0.15f, Func<float, float>? ease = null) =>
        Toggle(ImGui.GetID(id), on, duration, ease);

    /// <summary>Letzter Wert einer Id ohne Fortschreiben (z. B. Hover aus dem letzten Bild, bevor das Element gezeichnet ist).</summary>
    public static float Peek(uint id, float fallback = 0f) => Values.TryGetValue(id, out var tr) ? tr.Value : fallback;

    /// <summary>
    /// Fortschritt 0 → 1 (OutCubic) seit dem Erscheinen von <paramref name="key"/>: war der Schlüssel im letzten Bild nicht da
    /// (Fenster/Popup/Tooltip gerade geöffnet), beginnt die Animation neu.
    /// </summary>
    public static float Appear(string key, float duration = 0.18f)
    {
        Prune();
        var f = Frame;
        if (!Enabled) return 1f;
        if (!Appears.TryGetValue(key, out var tr) || f - tr.Frame > 1)
            tr = new Track { Start = Now };
        tr.Frame = f;
        Appears[key] = tr;
        var t = (float)((Now - tr.Start) * Speed / MathF.Max(0.01f, duration));
        return OutCubic(t);
    }

    /// <summary>Startet <see cref="Appear"/> für den Schlüssel neu (z. B. beim Seitenwechsel).</summary>
    public static void Restart(string key)
    {
        Appears[key] = new Track { Start = Now, Frame = Frame };
    }

    /// <summary>Startet einen Impuls (Klick) für die Id.</summary>
    public static void Pulse(uint id)
    {
        if (Enabled) Pulses[id] = Now;
    }

    /// <summary>Fortschritt eines Impulses 0 → 1, danach -1 (vorbei).</summary>
    public static float PulseProgress(uint id, float duration = 0.35f)
    {
        if (!Pulses.TryGetValue(id, out var start)) return -1f;
        var t = (float)((Now - start) * Speed / duration);
        if (t >= 1f || t < 0f)
        {
            Pulses.Remove(id);
            return -1f;
        }

        return t;
    }

    /// <summary>
    /// Klick-Rückmeldung für eine rechteckige Fläche: kurz aufhellen und ein Rahmen, der nach außen wandert und ausblendet.
    /// Bei <paramref name="clicked"/> startet der Impuls, danach in jedem Bild aufrufen.
    /// </summary>
    public static void Ripple(ImDrawListPtr dl, uint id, bool clicked, Vector2 min, Vector2 max, Vector4 color, float rounding)
    {
        if (clicked) Pulse(id);
        var t = PulseProgress(id);
        if (t < 0f) return;
        var e = OutCubic(t);
        var grow = 4f * Theme.S * e;
        dl.AddRectFilled(min, max, Theme.U32(color with { W = color.W * 0.30f * (1f - t) }), rounding);
        dl.AddRect(min - new Vector2(grow), max + new Vector2(grow), Theme.U32(color with { W = color.W * 0.8f * (1f - e) }),
                   rounding + grow, ImDrawFlags.None, 1.5f * Theme.S);
    }

    /// <summary>Klick-Rückmeldung für einen Kreis (Knopf eines Schalters, Farbfeld).</summary>
    public static void RippleCircle(ImDrawListPtr dl, uint id, bool clicked, Vector2 center, float radius, Vector4 color)
    {
        if (clicked) Pulse(id);
        var t = PulseProgress(id);
        if (t < 0f) return;
        var e = OutCubic(t);
        dl.AddCircle(center, radius + 6f * Theme.S * e, Theme.U32(color with { W = color.W * 0.7f * (1f - e) }), 32, 1.5f * Theme.S);
    }

    /// <summary>Verkleinerung beim Drücken (1 = normal, gedrückt etwas kleiner).</summary>
    public static float Press(uint id, bool held, float amount = 0.08f) => 1f - amount * Toggle(id + 0x5eed, held, 0.08f);

    // ------------------------------------------------------------------ Einblenden (Deckkraft)

    private static readonly Stack<float> FadeStack = new();

    /// <summary>
    /// Aktuelle Deckkraft für eigene Zeichnungen (<see cref="Theme.U32"/> rechnet sie ein), passend zu ImGuis Style-Alpha,
    /// das <see cref="PushFade"/> mitsetzt.
    /// </summary>
    public static float Fade => FadeStack.Count > 0 ? FadeStack.Peek() : 1f;

    /// <summary>
    /// Blendet alles Folgende mit Deckkraft <paramref name="alpha"/> ein (multipliziert mit der aktuellen, außer
    /// <paramref name="absolute"/>). Wirkt auf ImGui-Bedienelemente (Style-Alpha) und auf alles, was über
    /// <see cref="Theme.U32"/> gezeichnet wird. Mit <c>using</c> freigeben.
    /// </summary>
    public static IDisposable PushFade(float alpha, bool absolute = false)
    {
        var a = Math.Clamp(absolute ? alpha : alpha * Fade, 0f, 1f);
        FadeStack.Push(a);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, MathF.Max(a, 0.001f));
        return new FadeScope();
    }

    private sealed class FadeScope : IDisposable
    {
        private bool done;

        public void Dispose()
        {
            if (done) return;
            done = true;
            ImGui.PopStyleVar();
            if (FadeStack.Count > 0) FadeStack.Pop();
        }
    }

    /// <summary>
    /// Für Fenster: Deckkraft in PreDraw setzen (vor ImGui.Begin, damit auch der Fensterhintergrund einblendet) und in PostDraw
    /// mit <see cref="EndWindowFade"/> wieder entfernen. Gibt den Fortschritt (0–1) zurück.
    /// </summary>
    public static float BeginWindowFade(string key, float duration = 0.2f)
    {
        var t = Appear(key, duration);
        FadeStack.Push(Math.Clamp(t * Fade, 0f, 1f));
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, MathF.Max(FadeStack.Peek(), 0.001f));
        return t;
    }

    public static void EndWindowFade()
    {
        ImGui.PopStyleVar();
        if (FadeStack.Count > 0) FadeStack.Pop();
    }

    /// <summary>
    /// Für Seiten-/Reiterwechsel: gibt den Fortschritt seit dem letzten Wechsel von <paramref name="page"/> zurück
    /// (Schlüssel <paramref name="key"/>). Inhalt damit einblenden und von unten heranschieben, siehe <see cref="PageReveal"/>.
    /// </summary>
    public static float PageChange(string key, string page, float duration = 0.22f)
    {
        if (!Pages.TryGetValue(key, out var last) || last != page)
        {
            var first = last == null;
            Pages[key] = page;
            if (!first) Restart("page:" + key);
        }

        return Appear("page:" + key, duration);
    }

    private static readonly Dictionary<string, string?> Pages = new();

    /// <summary>
    /// Blendet den folgenden Inhalt nach einem Seitenwechsel ein (Deckkraft + kleiner Versatz nach unten, der ausläuft).
    /// Im Kindfenster bzw. vor dem Inhalt aufrufen, mit <c>using</c> freigeben.
    /// </summary>
    public static IDisposable PageReveal(string key, string page, float offset = 10f)
    {
        var t = PageChange(key, page);
        if (t < 1f) ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (1f - t) * offset * Theme.S);
        return PushFade(0.15f + 0.85f * t);
    }

    private static void Prune()
    {
        var f = Frame;
        if (f - lastPrune < 600) return;
        lastPrune = f;
        List<uint>? dead = null;
        foreach (var (k, v) in Values)
            if (f - v.Frame > 600) (dead ??= new()).Add(k);
        if (dead != null) foreach (var k in dead) Values.Remove(k);
        List<string>? deadS = null;
        foreach (var (k, v) in Appears)
            if (f - v.Frame > 600) (deadS ??= new()).Add(k);
        if (deadS != null) foreach (var k in deadS) Appears.Remove(k);
    }

    // ------------------------------------------------------------------ Einstellungen

    /// <summary>Schalter „Animationen“ und Tempo (für die Einstellungen des Layout-Editors und die Seite „Allgemein“).</summary>
    public static bool DrawSettings()
    {
        var changed = false;
        var on = Enabled;
        if (Widgets.Toggle("Animationen", ref on,
                           "Fenster, Knöpfe, Schalter, Gruppen, Reiter, Auswahllisten und Hinweise bewegen sich weich. Gilt für Simplify und Immersify."))
        {
            Enabled = on;
            changed = true;
        }

        if (on)
        {
            var sp = Speed;
            var idx = sp < 0.8f ? 0 : sp > 1.3f ? 2 : 1;
            if (Widgets.Choice("Tempo", "motionspeed", ref idx, SpeedNames, "Wie schnell Animationen ablaufen. Gilt für Simplify und Immersify."))
            {
                Speed = SpeedValues[idx];
                changed = true;
            }
        }

        return changed;
    }
}
