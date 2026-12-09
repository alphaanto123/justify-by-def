using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SharedUi.Layout;

/// <summary>
/// Eigenes Verschieben für Editor-Fenster (Menü, Kontextfenster): Die Position wird jeden Frame VOR Begin gesetzt
/// (SetNextWindowPos), statt das Fenster von ImGui ziehen zu lassen und danach zu korrigieren. So hängt der Inhalt beim Ziehen
/// nicht hinterher, und Einrasten (Bildschirmränder, Mitte, Elemente) sowie die Bildschirmgrenzen greifen ohne Ruckeln.
/// Die Fenster brauchen dazu ImGuiWindowFlags.NoMove.
/// </summary>
internal static class WindowDrag
{
    private sealed class State
    {
        public Vector2 Pos;
        public bool Placed;
        public bool Dragging;
        public Vector2 Grab;
        public Vector2 LastSize;
    }

    private static readonly Dictionary<string, State> States = new();
    private static float S => ImGuiHelpers.GlobalScale;

    public static void Reset(string id) => States.Remove(id);

    public static bool IsDragging(string id) => States.TryGetValue(id, out var st) && st.Dragging;

    /// <summary>Aktuelle (gesetzte) Position, falls schon platziert.</summary>
    public static Vector2? Position(string id) => States.TryGetValue(id, out var st) && st.Placed ? st.Pos : null;

    /// <summary>
    /// Vor Begin aufrufen. <paramref name="initial"/> = Startposition beim ersten Mal; <paramref name="targets"/> = Rechtecke zum
    /// Einrasten. Gibt true zurück, wenn gerade ein Ziehen beendet wurde (Position speichern).
    /// </summary>
    public static bool PreBegin(string id, Vector2 initial, List<(Vector2 Min, Vector2 Max)>? targets = null)
    {
        if (!States.TryGetValue(id, out var st))
        {
            st = new State();
            States[id] = st;
        }

        if (!st.Placed)
        {
            st.Pos = initial;
            st.Placed = true;
        }

        var released = false;
        var io = ImGui.GetIO();
        var size = st.LastSize;
        if (st.Dragging)
        {
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                st.Dragging = false;
                released = true;
            }
            else
            {
                st.Pos = io.MousePos - st.Grab;
                if (!io.KeyAlt) st.Pos = Snap(st.Pos, size, targets);
            }
        }

        st.Pos = Vector2.Round(Clamp(st.Pos, size));
        ImGui.SetNextWindowPos(st.Pos, ImGuiCond.Always);
        return released;
    }

    /// <summary>
    /// Im Fenster (nach dem Inhalt, vor End) aufrufen: Klick auf eine freie Stelle startet das Ziehen. Merkt die Fenstergröße für
    /// Einrasten und Begrenzung im nächsten Frame.
    /// </summary>
    public static void InWindow(string id)
    {
        if (!States.TryGetValue(id, out var st)) return;
        st.LastSize = ImGui.GetWindowSize();
        if (st.Dragging) return;
        // Größenänderung am linken/oberen Rand verschiebt das Fenster: übernehmen
        st.Pos = ImGui.GetWindowPos();
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows)
            && !ImGui.IsAnyItemHovered() && !ImGui.IsAnyItemActive())
            Start(id);
    }

    /// <summary>Ziehen sofort starten (z. B. Griff in der Kopfzeile).</summary>
    public static void Start(string id)
    {
        if (!States.TryGetValue(id, out var st)) return;
        st.Dragging = true;
        st.Grab = ImGui.GetIO().MousePos - st.Pos;
    }

    private static Vector2 Clamp(Vector2 pos, Vector2 size)
    {
        var vp = ImGui.GetMainViewport();
        var m = 6f * S;
        size = Vector2.Min(size, vp.Size - new Vector2(2f * m));
        return Vector2.Clamp(pos, vp.Pos + new Vector2(m), Vector2.Max(vp.Pos + new Vector2(m), vp.Pos + vp.Size - size - new Vector2(m)));
    }

    private static Vector2 Snap(Vector2 pos, Vector2 size, List<(Vector2 Min, Vector2 Max)>? targets)
    {
        var vp = ImGui.GetMainViewport();
        var m = 6f * S;
        var range = 12f * S;
        var gap = 6f * S;

        float Axis(float p0, float len, float lo, float hi, int axis)
        {
            var best = p0;
            var bestD = range;

            void Try(float cand)
            {
                var d = MathF.Abs(cand - p0);
                if (d < bestD)
                {
                    bestD = d;
                    best = cand;
                }
            }

            Try(lo + m);
            Try(hi - m - len);
            Try((lo + hi - len) / 2f);
            if (targets != null)
                foreach (var (mn, mx) in targets)
                {
                    var a = axis == 0 ? mn.X : mn.Y;
                    var b = axis == 0 ? mx.X : mx.Y;
                    Try(b + gap);
                    Try(a - gap - len);
                    Try(a);
                    Try(b - len);
                }

            return best;
        }

        return new Vector2(Axis(pos.X, size.X, vp.Pos.X, vp.Pos.X + vp.Size.X, 0),
                           Axis(pos.Y, size.Y, vp.Pos.Y, vp.Pos.Y + vp.Size.Y, 1));
    }
}
