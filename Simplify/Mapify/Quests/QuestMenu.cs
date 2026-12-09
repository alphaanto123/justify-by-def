using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace Mapify.Quests;

/// <summary>
/// Kleines Kontextfenster für einen Auftrag (Klick in der Auftragsliste oder auf ein Auftragssymbol der Karte):
/// „Auf der Karte zeigen“ und „Im Journal öffnen“.
/// </summary>
public static class QuestMenu
{
    private const string PopupId = "##mapifyQuestMenu";
    private static QuestEntry? target;
    private static bool offerMap;

    /// <summary>Öffnet das Fenster im aktuellen ImGui-Fenster. <see cref="Draw"/> muss im selben Fenster aufgerufen werden.</summary>
    public static void Open(QuestEntry quest, bool showOnMap)
    {
        target = quest;
        offerMap = showOnMap && quest.MapId != 0;
        ImGui.OpenPopup(PopupId);
    }

    public static void Draw()
    {
        if (target is not { } q) return;
        var s = ImGuiHelpers.GlobalScale;
        var pushed = Theme.Push(new Vector2(10f, 8f) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 4f) * s);
        if (ImGui.BeginPopup(PopupId))
        {
            if (q.Name.Length > 0)
            {
                ImGui.TextColored(Theme.P.TextDim, q.Name);
                ImGui.Separator();
            }

            if (offerMap && ImGui.Selectable(Loc.T("Auf der Karte zeigen")))
                QuestData.OpenOnMap(q);
            if (ImGui.Selectable(Loc.T("Im Journal öffnen")))
                QuestData.OpenJournal(q);
            if (ImGui.Selectable(Loc.T(Map.MapPin.IsQuestPinned(q.QuestId, q.IsLeve) ? "Hervorhebung aufheben" : "Hervorheben")))
                Map.MapPin.ToggleQuest(q.QuestId, q.IsLeve, q.Name);
            ImGui.EndPopup();
        }

        ImGui.PopStyleVar();
        Theme.Pop(pushed);
    }
}
