using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace SharedUi;

/// <summary>
/// Knöpfe und Eingabefelder mit optisch zentrierter Beschriftung („Innenabstand inkorrekt, Zentrierung
/// falsch“). ImGui setzt Text nach Zeilenhöhe (Oberkante + FramePadding); bei den Spielschriften sitzt die sichtbare Schrift
/// dadurch zu hoch bzw. zu tief. Hier zählt die Spanne Großbuchstaben-Oberkante bis Grundlinie (<see cref="TextRenderer.InkOfCurrent"/>).
/// Neue Knöpfe/Eingabefelder immer über <see cref="Widgets.Button"/> / <see cref="Widgets.InputHint"/>, nicht ImGui.Button/InputTextWithHint.
/// </summary>
public static partial class Widgets
{
    /// <summary>Sichtbarer Teil einer ImGui-Beschriftung (vor „##“).</summary>
    private static string VisibleLabel(string label)
    {
        var i = label.IndexOf("##", StringComparison.Ordinal);
        return i < 0 ? label : label[..i];
    }

    /// <summary>
    /// Ersatz für ImGui.Button: gleiche Farben (ImGuiCol.Button/-Hovered/-Active, Text) und Größenregeln (Breite &lt; 0 = bis zum
    /// rechten Rand minus Betrag, Höhe 0 = Rahmenhöhe), Beschriftung nach sichtbarer Schrift zentriert und auf die Breite gekürzt.
    /// </summary>
    public static bool Button(string label, Vector2? size = null)
    {
        var style = ImGui.GetStyle();
        var text = VisibleLabel(label);
        var ts = ImGui.CalcTextSize(text);
        var sz = size ?? Vector2.Zero;
        var avail = ImGui.GetContentRegionAvail().X;
        var w = sz.X > 0 ? sz.X : sz.X < 0 ? MathF.Max(4f, avail + sz.X + 1f) : ts.X + style.FramePadding.X * 2f;
        var h = sz.Y > 0 ? sz.Y : ImGui.GetFrameHeight();
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(label.Length == 0 ? "##btn" : label, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var dl = ImGui.GetWindowDrawList();
        var bg = ImGui.GetColorU32(held && hovered ? ImGuiCol.ButtonActive : hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button);
        dl.AddRectFilled(pos, pos + new Vector2(w, h), bg, style.FrameRounding);
        if (style.FrameBorderSize > 0f)
            dl.AddRect(pos, pos + new Vector2(w, h), ImGui.GetColorU32(ImGuiCol.Border), style.FrameRounding, ImDrawFlags.None, style.FrameBorderSize);
        if (text.Length > 0)
        {
            var shown = Ellipsize(text, w - style.FramePadding.X * 2f);
            TextRenderer.AddTextAt(dl, pos + new Vector2(w / 2f, h / 2f), shown, ImGui.GetColorU32(ImGuiCol.Text));
        }

        return clicked;
    }

    /// <summary>
    /// Ersatz für ImGui.InputTextWithHint (einzeilig): Breite aus SetNextItemWidth/PushItemWidth wie gewohnt, Rahmen in voller
    /// Rahmenhöhe, Text und Platzhalter senkrecht nach sichtbarer Schrift mittig. Danach steht der Cursor wie nach einem normalen
    /// Eingabefeld (SameLine bleibt bündig); der Rückgabewert ist der von ImGui (true = geändert bzw. Enter mit EnterReturnsTrue).
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<uint, int> InputState = new();

    public static bool InputHint(string id, string hint, ref string value, int maxLength, ImGuiInputTextFlags flags = ImGuiInputTextFlags.None)
    {
        var style = ImGui.GetStyle();
        var w = ImGui.CalcItemWidth();
        var H = ImGui.GetFrameHeight();
        var fs = ImGui.GetFontSize();
        var ink = TextRenderer.InkOfCurrent("H");
        // Ziel: sichtbare Mitte bei H/2 → Textoberkante t; ImGui zeichnet bei Rahmenoberkante a + Innenabstand b
        var t = H / 2f - (ink.CapTop + ink.Baseline) / 2f;
        var b = H - fs - t;
        var a = t - b;
        if (a < 0f) { a = 0f; b = t; }
        if (b < 0f) { b = 0f; a = t; }
        a = MathF.Round(a);
        b = MathF.Max(0f, MathF.Round(t) - a);

        var start = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        // Grund vor dem Feld zeichnen, Zustand aus dem letzten Bild (kein ChannelsSplit: Felder stehen oft in Karten, die schon teilen)
        var gid = ImGui.GetID(id);
        InputState.TryGetValue(gid, out var last);
        dl.AddRectFilled(start, start + new Vector2(w, H),
                         ImGui.GetColorU32(last == 2 ? ImGuiCol.FrameBgActive : last == 1 ? ImGuiCol.FrameBgHovered : ImGuiCol.FrameBg), style.FrameRounding);
        if (style.FrameBorderSize > 0f)
            dl.AddRect(start, start + new Vector2(w, H), ImGui.GetColorU32(ImGuiCol.Border), style.FrameRounding, ImDrawFlags.None, style.FrameBorderSize);
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + a));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Vector4.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(style.FramePadding.X, b));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.SetNextItemWidth(w);
        var r = ImGui.InputTextWithHint(id, hint, ref value, maxLength, flags);
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(3);
        InputState[gid] = ImGui.IsItemActive() ? 2 : ImGui.IsItemHovered() || ImGui.IsMouseHoveringRect(start, start + new Vector2(w, H)) ? 1 : 0;

        // Layout wie ein normales Feld der Höhe H (SameLine-Nachbarn stehen bündig mit der Oberkante)
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(w, H));
        return r;
    }
}
