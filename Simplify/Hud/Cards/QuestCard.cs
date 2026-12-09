using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Mapify.Map;
using Mapify.Quests;

namespace Simplify.Hud.Cards;

/// <summary>
/// DIE Vorschaukarte für Auftragsmarkierungen und Auftragsbereiche (große Karte, Minimap, Minimap-Rand):
/// Symbol, Auftragsname, Art und vor allem, was dort zu tun ist (Schritte mit Zähler).
/// </summary>
public static class QuestCard
{
    /// <param name="extra">Zusatz in der Unterzeile, z. B. „über Ort“ oder die Entfernung</param>
    /// <param name="clickHint">Hinweis zum Klicken (nur wo ein Klick etwas tut)</param>
    /// <param name="others">Weitere Aufträge an derselben Stelle (überlappende Bereiche)</param>
    public static void Tooltip(in QuestMarker em, string? extra = null, string? clickHint = null, float scale = 1f,
                               System.Collections.Generic.IReadOnlyList<string>? others = null)
    {
        var (name, steps) = QuestSteps.For(em);
        var p = Theme.P;
        using (Card.Tooltip(scale))
        {
            var s = Card.Px(scale);
            var kind = MarkerKinds.Get(MarkerKinds.Classify(em.IconId));
            var sub = Loc.T(kind.Name);
            if (!string.IsNullOrEmpty(extra)) sub += " · " + extra;
            Card.Header(em.IconId, string.IsNullOrWhiteSpace(name) ? em.Text : name!, p.Text, sub, null, s, 32f * s);

            var here = steps.FindAll(x => x.Here);
            var open = steps.FindAll(x => !x.Here && !x.Done);
            if (here.Count > 0)
            {
                Heading(Loc.T("Hier zu tun"), s);
                foreach (var st in here) Step(st, true, s);
                if (open.Count > 0)
                {
                    Heading(Loc.T("Weitere Ziele"), s);
                    foreach (var st in open) Step(st, false, s);
                }
            }
            else if (open.Count > 0)
            {
                Heading(Loc.T("Aktuelle Aufgabe"), s);
                foreach (var st in open) Step(st, true, s);
            }
            else if (steps.Count > 0)
            {
                Heading(Loc.T("Aktuelle Aufgabe"), s);
                foreach (var st in steps) Step(st, false, s);
            }

            if (others is { Count: > 0 })
            {
                Heading(Loc.T("Ebenfalls hier"), s);
                foreach (var o in others) Card.Text(o, Theme.Mix(p.TextDim, p.Text, 0.4f), s, 2f);
            }

            Card.Hint(clickHint, s);
        }
    }

    private static void Heading(string text, float s)
    {
        ImGui.Dummy(new Vector2(0, 6f * s));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Alpha(Theme.Accent, 0.95f));
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    /// <summary>Ein Schritt: Punkt links (gefüllt = aktuell, Haken-Farbe = erledigt), umbrochener Text, Zähler rechts.</summary>
    private static void Step(MarkerStep st, bool strong, float s)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var w = Card.Width(s);
        var indent = 16f * s;
        var progress = st.Progress;
        var progW = progress.Length > 0 ? ImGui.CalcTextSize(progress).X + Spacing.Md * s : 0f;
        ImGui.Dummy(new Vector2(0, 2f * s));
        var start = ImGui.GetCursorScreenPos();
        var lh = ImGui.GetTextLineHeight();
        var dot = start + new Vector2(5f * s, lh / 2f);
        var col = st.Done ? Theme.Alpha(p.TextDim, 0.8f) : strong ? Theme.Accent : p.TextDim;
        if (st.Done || strong) dl.AddCircleFilled(dot, 3.5f * s, Theme.U32(col), 12);
        else dl.AddCircle(dot, 3.5f * s, Theme.U32(col), 12, 1.2f * s);

        ImGui.SetCursorScreenPos(start + new Vector2(indent, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, st.Done ? p.TextDim : strong ? p.Text : Theme.Mix(p.TextDim, p.Text, 0.4f));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w - indent - progW);
        ImGui.TextUnformatted(st.Text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
        var end = ImGui.GetCursorScreenPos();
        if (progress.Length > 0)
        {
            var pw = ImGui.CalcTextSize(progress).X;
            dl.AddText(Spacing.Snap(new Vector2(start.X + w - pw, start.Y)), Theme.U32(st.Done ? p.TextDim : Theme.Accent), progress);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y));
        ImGui.Dummy(new Vector2(w, 0));
    }
}
