using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SharedUi;

/// <summary>
/// Einheitliche Einstellungsseite für Komponenten in Simplify und Immersify:
/// <code>
/// ComponentList.Begin("Kommandoleisten", "Beschreibung");
/// changed |= ComponentList.Master("Kommandoleisten anzeigen", ref cfg.Enabled);
/// if (cfg.Enabled)
/// {
///     ComponentList.Items();                       // Überschrift „Elemente“
///     changed |= ComponentList.Row("simplify.bar1", "Leiste 1", ref bar1.Enabled, "12 Felder");
///     ...
/// }
/// ComponentList.End();
/// </code>
/// Jede Zeile: Schalter, Name, optional Kurzinfo und „Im Layout-Editor öffnen“. Der Knopf öffnet den Layout-Editor mit
/// genau diesem Element ausgewählt und dessen Einstellungspanel (<see cref="Layout.LayoutElement.DrawSettings"/>).
/// Einstellungen, die ein einzelnes Element betreffen (Form, Aussehen, Aufleuchten …), gehören in dieses Panel, nicht auf die Seite.
/// Auf der Seite stehen nur der Hauptschalter, die Liste und höchstens Vorgaben für neue Elemente.
/// </summary>
public static class ComponentList
{
    private static float S => ImGuiHelpers.GlobalScale;

    public static void Begin(string title, string? description = null)
    {
        Widgets.Section(title, description);
        Widgets.BeginCard();
    }

    public static void End() => Widgets.EndCard();

    /// <summary>Hauptschalter der ganzen Komponente.</summary>
    public static bool Master(string label, ref bool enabled, string? tooltip = null) => Widgets.Toggle(label, ref enabled, tooltip);

    /// <summary>Überschrift über den Zeilen.</summary>
    public static void Items(string title = "Elemente")
    {
        ImGui.Dummy(new Vector2(0, 4f * S));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
        ImGui.TextUnformatted(Loc.T(title));
        ImGui.PopStyleColor();
        var a = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(a, new Vector2(Widgets.RightEdge, a.Y), Theme.U32(Theme.P.Border), 1f);
        ImGui.Dummy(new Vector2(0, 3f * S));
    }

    /// <summary>Zeile mit eigenem Schalter. Gibt true zurück, wenn der Schalter umgelegt wurde.</summary>
    public static bool Row(string layoutId, string label, ref bool enabled, string? info = null)
        => DrawRow(layoutId, label, info, true, ref enabled);

    /// <summary>Zeile ohne eigenen Schalter (Komponente mit nur einem Element; an/aus macht der Hauptschalter).</summary>
    public static void Row(string layoutId, string label, string? info = null)
    {
        var on = true;
        DrawRow(layoutId, label, info, false, ref on);
    }

    private static bool DrawRow(string layoutId, string label, string? info, bool toggle, ref bool enabled)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        var rowH = h + 8f * S;
        var right = Widgets.RightEdge;
        var hoverRow = ImGui.IsMouseHoveringRect(start, new Vector2(right, start.Y + rowH));
        if (hoverRow) dl.AddRectFilled(start - new Vector2(6f * S, 0), new Vector2(right + 6f * S, start.Y + rowH), Theme.U32(p.SurfaceHover with { W = 0.5f }), 6f * S);

        var changed = false;
        ImGui.SetCursorScreenPos(start + new Vector2(0, 4f * S));
        if (toggle)
        {
            changed = Widgets.MiniToggle("cl" + layoutId, ref enabled);
            ImGui.SameLine(0, 10f * S);
        }

        // Knopf rechts
        var btnText = Loc.T("Im Layout-Editor öffnen");
        string icon;
        using (ImRaii.PushFont(UiBuilder.IconFont)) icon = Widgets.EditorIcon.ToIconString();
        float iconW;
        using (ImRaii.PushFont(UiBuilder.IconFont)) iconW = ImGui.CalcTextSize(icon).X;
        var btnW = iconW + 8f * S + ImGui.CalcTextSize(btnText).X + ImGui.GetStyle().FramePadding.X * 2f;
        var hasLayout = !string.IsNullOrEmpty(layoutId) && Layout.LayoutHub.Initialized;

        // Name und Kurzinfo (gekürzt, damit der Knopf Platz hat)
        var textX = ImGui.GetCursorScreenPos().X;
        var avail = right - textX - (hasLayout ? btnW + 12f * S : 0f);
        ImGui.AlignTextToFramePadding();
        var name = Widgets.Ellipsize(Loc.T(label), MathF.Max(40f * S, avail));
        ImGui.PushStyleColor(ImGuiCol.Text, enabled ? p.Text : p.TextDim);
        ImGui.TextUnformatted(name);
        ImGui.PopStyleColor();
        if (!string.IsNullOrEmpty(info))
        {
            var used = ImGui.CalcTextSize(name).X + 10f * S;
            if (avail - used > 40f * S)
            {
                ImGui.SameLine(0, 10f * S);
                ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                ImGui.TextUnformatted(Widgets.Ellipsize(Loc.T(info), avail - used));
                ImGui.PopStyleColor();
            }
        }

        if (hasLayout)
        {
            Widgets.SameLineAtRight(btnW);
            ImGui.BeginDisabled(!enabled);
            var bpos = ImGui.GetCursorScreenPos();
            if (SharedUi.Widgets.Button("##clopen" + layoutId, new Vector2(btnW, h)))
                Layout.LayoutHub.Configure(layoutId);
            var hov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
            var col = Theme.U32(enabled ? (hov ? Theme.Accent : p.Text) : p.TextDim);
            var fp = ImGui.GetStyle().FramePadding.X;
            Spacing.Icon(dl, bpos + new Vector2(fp + iconW / 2f, h / 2f), Widgets.EditorIcon, enabled ? Theme.U32(Theme.EditorColor) : col);
            dl.AddText(Spacing.Snap(bpos + new Vector2(fp + iconW + 8f * S, (h - ImGui.GetTextLineHeight()) / 2f)), col, btnText);
            ImGui.EndDisabled();
            if (hov)
                Widgets.Tooltip(enabled
                    ? "Öffnet den Layout-Editor mit diesem Element: Position, Größe und alle Einstellungen dieses Elements."
                    : "Erst aktivieren, dann im Layout-Editor anpassen.");
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + rowH));
        ImGui.Dummy(new Vector2(0, 0));
        return changed;
    }
}
