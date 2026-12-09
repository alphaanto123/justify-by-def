using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace Simplify.Hud;

/// <summary>Ein Schritt (Ziel) eines Auftrags, wie in der Auftragsliste des Spiels.</summary>
public sealed record QuestStep(string Text, string Progress, bool Done);

/// <summary>Ein Auftrag mit seinen aktuellen Schritten.</summary>
public sealed record QuestEntry(
    ushort QuestId,
    bool IsLeve,
    string Name,
    uint IconId,
    string Location,
    List<QuestStep> Steps,
    uint TerritoryId,
    uint MapId,
    bool Accepted);

/// <summary>
/// Liest den aktuellen Hauptszenario-Auftrag (AgentScenarioTree, wie das Fenster „Aktueller Hauptszenario-Auftrag“)
/// und die im Journal verfolgten Aufträge (UIState.QuestTodoList, dieselben Daten wie die Auftragsliste _ToDoList).
/// Wird gedrosselt aktualisiert, damit das Zeichnen nicht jedes Frame Spieldaten durchsucht.
/// </summary>
public static unsafe class QuestData
{
    public static QuestEntry? Msq { get; private set; }

    /// <summary>Hauptszenario komplett abgeschlossen (kein weiterer Auftrag).</summary>
    public static bool MsqComplete { get; private set; }

    public static List<QuestEntry> Tracked { get; private set; } = new();

    /// <summary>Für die Einstellungsseite: was die Quellen zuletzt geliefert haben.</summary>
    public static string Diagnostics { get; private set; } = "";

    private static DateTime nextRefresh = DateTime.MinValue;
    private static readonly Dictionary<ushort, Dictionary<string, string>> QuestTextCache = new();

    /// <summary>Daten neu einlesen, höchstens alle 250 ms.</summary>
    public static void Refresh()
    {
        var now = DateTime.UtcNow;
        if (now < nextRefresh) return;
        nextRefresh = now.AddMilliseconds(250);

        try
        {
            Tracked = ReadTracked();
            (Msq, MsqComplete) = ReadMsq();
        }
        catch (Exception ex)
        {
            Diagnostics = "Fehler: " + ex.Message;
            Plugin.Log.Warning(ex, "[Simplify] Auftragsliste konnte nicht gelesen werden");
        }
    }

    /// <summary>In Inhalten, FATEs oder der Inhaltssuche zeigt die Original-Auftragsliste wichtige Zusatzinfos.</summary>
    public static bool InDutyOrFate
    {
        get
        {
            var c = Plugin.Condition;
            if (c[ConditionFlag.BoundByDuty] || c[ConditionFlag.BoundByDuty56] || c[ConditionFlag.BoundByDuty95] ||
                c[ConditionFlag.InDutyQueue] || c[ConditionFlag.WaitingForDuty] || c[ConditionFlag.WaitingForDutyFinder])
                return true;
            var fm = FateManager.Instance();
            return fm != null && fm->CurrentFate != null;
        }
    }

    // ---------------- Verfolgte Aufträge ----------------

    private static List<QuestEntry> ReadTracked()
    {
        var list = new List<QuestEntry>();
        var ui = UIState.Instance();
        if (ui == null) return list;

        ref var vec = ref ui->QuestTodoList.Todo.TrackedQuests;
        var count = (int)vec.LongCount;
        for (var i = 0; i < count && i < 16; i++)
        {
            ref var q = ref vec[i];
            var steps = new List<QuestStep>();
            uint terr = 0, map = 0;
            var objCount = Math.Clamp(q.ObjectivesCount, 0, 24);
            var current = q.CurrentObjective;
            for (var o = 0; o < objCount; o++)
            {
                ref var obj = ref q.Objectives[o];
                var text = Text(ref obj.Objective);
                if (text.Length == 0) continue;
                steps.Add(new QuestStep(text, Text(ref obj.ProgressText), obj.IsTodoChecked));
                if ((o == current || terr == 0) && obj.MapId != 0 && !obj.IsTodoChecked)
                {
                    terr = obj.TerritoryTypeId;
                    map = obj.MapId;
                }
            }

            var isLeve = q.LeveDataId != 0;
            list.Add(new QuestEntry(q.QuestId, isLeve, Text(ref q.Name), q.IconId, "", steps, terr, map, true));
        }

        var arr = FFXIVClientStructs.FFXIV.Client.UI.Arrays.ToDoListNumberArray.Instance();
        Diagnostics = $"Journal-Liste: {count} verfolgt, Spiel-Auftragsliste: {(arr != null ? arr->QuestCount : -1)} Einträge";
        return list;
    }

    // ---------------- Hauptszenario ----------------

    private static (QuestEntry?, bool) ReadMsq()
    {
        var agent = AgentScenarioTree.Instance();
        if (agent == null || agent->Data == null) return (null, false);
        var data = agent->Data;
        if (data->DisplayMode == 2) return (null, true);

        var path = data->MSQPathIndex < 3 ? data->MSQPathIndex : 0;
        var id = data->MainScenarioQuestIds[path];
        if (id == 0) id = data->MainScenarioQuestIds[0];
        if (id == 0) return (null, false);

        var sheet = Plugin.DataManager.GetExcelSheet<Quest>();
        if (!sheet.TryGetRow(0x10000u + id, out var quest)) return (null, false);

        var qm = QuestManager.Instance();
        var accepted = qm != null && qm->IsQuestAccepted(id);
        var name = quest.Name.ExtractText();

        // Wird der Auftrag ohnehin verfolgt, stammen die Schritte aus der Liste des Spiels (genau wie in _ToDoList).
        var tracked = Tracked.Find(t => !t.IsLeve && t.QuestId == id);

        List<QuestStep> steps;
        uint terr = 0, map = 0;
        var location = "";
        if (tracked != null)
        {
            steps = tracked.Steps;
            terr = tracked.TerritoryId;
            map = tracked.MapId;
        }
        else
        {
            steps = new List<QuestStep>();
            Level? level = null;
            if (accepted)
            {
                var seq = QuestManager.GetQuestSequence(id);
                var todo = TodoIndex(quest, seq);
                if (todo >= 0)
                {
                    var text = TodoText(id, quest, todo);
                    if (text.Length > 0) steps.Add(new QuestStep(text, "", false));
                    var loc = quest.TodoParams[todo].ToDoLocation[0];
                    if (loc.RowId != 0 && loc.IsValid) level = loc.Value;
                }
            }
            else if (quest.IssuerLocation.RowId != 0 && quest.IssuerLocation.IsValid)
            {
                level = quest.IssuerLocation.Value;
            }

            if (level is { } lv)
            {
                terr = lv.Territory.RowId;
                map = lv.Map.RowId;
                if (lv.Territory.IsValid && lv.Territory.Value.PlaceName.IsValid)
                    location = lv.Territory.Value.PlaceName.Value.Name.ExtractText();
            }
        }

        if (!accepted)
        {
            var lvl = quest.ClassJobLevel[0];
            var lvText = lvl > 0 ? $"{SharedUi.Loc.T("St.")} {lvl}" : "";
            location = string.Join(" · ", new[] { lvText, location }.Where(s => s.Length > 0));
        }

        uint icon = 0;
        if (quest.EventIconType.IsValid) icon = quest.EventIconType.Value.MapIconAvailable + (accepted ? 1u : 0u);
        return (new QuestEntry(id, false, name, icon, location, steps, terr, map, accepted), false);
    }

    /// <summary>Welcher Todo-Eintrag des Quest-Sheets zur aktuellen Sequenz gehört.</summary>
    private static int TodoIndex(Quest quest, byte seq)
    {
        var last = -1;
        for (var i = 0; i < quest.TodoParams.Count; i++)
        {
            var s = quest.TodoParams[i].ToDoCompleteSeq;
            if (s == 0 && i > 0) break;
            last = i;
            if (s == seq) return i;
        }

        return seq == 0xFF ? last : -1;
    }

    /// <summary>Schritttext aus quest/xxx/&lt;Id&gt; (Schlüssel …_TODO_nn).</summary>
    private static string TodoText(ushort id, Quest quest, int todo)
    {
        if (!QuestTextCache.TryGetValue(id, out var texts))
        {
            texts = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var key = quest.Id.ExtractText();
                var sheet = Plugin.DataManager.GetExcelSheet<RawRow>(name: $"quest/{id / 100:000}/{key}");
                foreach (var row in sheet)
                {
                    var k = row.ReadStringColumn(0).ExtractText();
                    if (k.Contains("_TODO_", StringComparison.Ordinal))
                        texts[k[(k.LastIndexOf("_TODO_", StringComparison.Ordinal) + 6)..]] = row.ReadStringColumn(1).ExtractText();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, $"[Simplify] Quest-Texte für {id} nicht lesbar");
            }

            QuestTextCache[id] = texts;
        }

        return texts.TryGetValue(todo.ToString("00"), out var t) ? t : "";
    }

    private static string Text(ref Utf8String s)
    {
        if (s.Length == 0) return "";
        try
        {
            return new ReadOnlySeStringSpan(s.AsSpan()).ExtractText().Trim();
        }
        catch
        {
            return s.ToString().Trim();
        }
    }

    // ---------------- Aktionen ----------------

    /// <summary>Karte am Ort des Auftrags öffnen (wie Linksklick in der Original-Auftragsliste).</summary>
    public static void OpenOnMap(QuestEntry q)
    {
        try
        {
            var agent = AgentMap.Instance();
            if (agent == null) return;
            if (q.MapId == 0)
            {
                OpenJournal(q);
                return;
            }

            var title = Utf8String.FromString(q.Name);
            var info = stackalloc OpenMapInfo[1];
            // Wie VanillaPlus „BetterQuestMapLink“: Liegt der Auftrag auf einer anderen Karte als der aktuellen,
            // öffnet QuestLog sonst die falsche Karte; dann zentriert auf die Zielkarte öffnen.
            var sameMap = agent->CurrentMapId == q.MapId;
            info->Type = sameMap ? FFXIVClientStructs.FFXIV.Client.UI.Agent.MapType.QuestLog
                                 : FFXIVClientStructs.FFXIV.Client.UI.Agent.MapType.Centered;
            info->MapId = q.MapId;
            info->TerritoryId = sameMap ? q.TerritoryId : 0;
            info->QuestId = q.IsLeve ? 0 : 0x10000u + q.QuestId;
            info->TitleString = *title;
            agent->OpenMap(info);
            title->Dtor(true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Karte für Auftrag konnte nicht geöffnet werden");
        }
    }

    /// <summary>Auftrag im Journal öffnen (wie Rechtsklick → Journal in der Original-Auftragsliste).</summary>
    public static void OpenJournal(QuestEntry q)
    {
        try
        {
            var agent = AgentQuestJournal.Instance();
            if (agent == null) return;
            agent->OpenForQuest(q.QuestId, q.IsLeve ? 2u : 1u);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Journal konnte nicht geöffnet werden");
        }
    }
}
