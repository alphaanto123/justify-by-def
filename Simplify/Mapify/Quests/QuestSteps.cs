using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Mapify.Map;

namespace Mapify.Quests;

/// <summary>Ein Schritt eines Auftrags für die Vorschaukarte; <see cref="Here"/> = gehört zur Markierung/zum Bereich unter der Maus.</summary>
public sealed record MarkerStep(string Text, string Progress, bool Done, bool Here);

/// <summary>
/// Was bei einer Auftragsmarkierung bzw. einem Auftragsbereich zu tun ist (für den Tooltip auf Karte und Minimap).
/// Verfolgte Aufträge: Schritte mit Zähler aus der Auftragsliste des Spiels (QuestTodoList), über die Positionen
/// der Schritte (LevelEntries) der Markierung zugeordnet. Sonst angenommene Aufträge: Schritte der aktuellen
/// Sequenz aus dem Quest-Sheet (ohne Zähler), zugeordnet über ToDoLocation.
/// </summary>
public static unsafe class QuestSteps
{
    private const float Tolerance = 4f;

    private static readonly HashSet<(uint, uint, uint)> Logged = new();

    public static (string? Name, List<MarkerStep> Steps) For(in QuestMarker em)
    {
        var r = Resolve(em);
        // Einmal je Marker ins /xllog, damit falsche Zuordnungen nachvollziehbar sind
        if (Logged.Add((em.ObjectiveId, em.IconId, em.MapId)))
            MapModule.Log.Information($"[Mapify] Auftragsmarker {em.ObjectiveId}/{em.IconId} „{em.Text}“ Map {em.MapId} → „{r.Name ?? em.Text}“, {r.Steps.Count} Schritte");
        return r;
    }

    private static (string? Name, List<MarkerStep> Steps) Resolve(in QuestMarker em)
    {
        var steps = new List<MarkerStep>();
        try
        {
            // 1. verfolgter Auftrag über die Nummer
            var name = em.ObjectiveId != 0 ? FromTracked(em, steps) : null;
            if (name != null) return (name, steps);
            // 2. verfolgter Auftrag, dessen offener Schritt genau hier liegt. Die Nummer der Spiel-Marker ist nicht immer
            //    die Auftragsnummer (Symbol am Ziel von „Sperrt die Augen auf!“ zeigte „Rehabilitierung“)
            name = FromTrackedNear(em, steps);
            if (name != null || em.IsLeve || em.ObjectiveId == 0) return (name, steps);
            // 3. Quest-Sheet über die Nummer – nur wenn sie plausibel ist (angenommen oder Angebotssymbol)
            return (FromSheet(em, steps), steps);
        }
        catch (Exception ex)
        {
            MapModule.Log.Debug(ex, "[Mapify] Auftragsschritte nicht lesbar");
            return (null, steps);
        }
    }

    private static bool Near(in QuestMarker em, float x, float z, float radius)
    {
        var d = Vector2.Distance(new Vector2(em.Position.X, em.Position.Z), new Vector2(x, z));
        return d <= MathF.Max(em.Radius, radius) + Tolerance;
    }

    private static string? FromTracked(in QuestMarker em, List<MarkerStep> steps)
    {
        var ui = UIState.Instance();
        if (ui == null) return null;
        ref var vec = ref ui->QuestTodoList.Todo.TrackedQuests;
        var count = (int)vec.LongCount;
        var shortId = em.ObjectiveId & 0xFFFF;
        for (var i = 0; i < count && i < 16; i++)
        {
            ref var q = ref vec[i];
            var isLeve = q.LeveDataId != 0;
            if (isLeve != em.IsLeve) continue;
            var qName = Text(ref q.Name);
            var match = isLeve
                            ? q.QuestId == em.ObjectiveId || q.LeveDataId == em.ObjectiveId
                              || (qName.Length > 0 && em.Text.Contains(qName, StringComparison.OrdinalIgnoreCase))
                            : q.QuestId == shortId;
            if (!match) continue;

            var objCount = Math.Clamp(q.ObjectivesCount, 0, 24);
            for (var o = 0; o < objCount; o++)
            {
                ref var obj = ref q.Objectives[o];
                var text = Text(ref obj.Objective);
                if (text.Length == 0) continue;
                var here = false;
                if (!obj.IsTodoChecked && obj.MapId == em.MapId)
                    foreach (var lv in obj.LevelEntries)
                        if (lv.LevelId != 0 && Near(em, lv.X, lv.Z, lv.Radius)) { here = true; break; }
                steps.Add(new MarkerStep(text, Text(ref obj.ProgressText), obj.IsTodoChecked, here));
            }

            return qName.Length > 0 ? qName : em.Text;
        }

        return null;
    }

    /// <summary>Verfolgter Auftrag, von dem ein offener Schritt an der Stelle des Markers liegt.</summary>
    private static string? FromTrackedNear(in QuestMarker em, List<MarkerStep> steps)
    {
        var ui = UIState.Instance();
        if (ui == null) return null;
        ref var vec = ref ui->QuestTodoList.Todo.TrackedQuests;
        var count = (int)vec.LongCount;
        for (var i = 0; i < count && i < 16; i++)
        {
            ref var q = ref vec[i];
            if ((q.LeveDataId != 0) != em.IsLeve) continue;
            var objCount = Math.Clamp(q.ObjectivesCount, 0, 24);
            var found = false;
            for (var o = 0; o < objCount && !found; o++)
            {
                ref var obj = ref q.Objectives[o];
                if (obj.IsTodoChecked || obj.MapId != em.MapId) continue;
                foreach (var lv in obj.LevelEntries)
                    if (lv.LevelId != 0 && Near(em, lv.X, lv.Z, lv.Radius)) { found = true; break; }
            }

            if (!found) continue;
            for (var o = 0; o < objCount; o++)
            {
                ref var obj = ref q.Objectives[o];
                var text = Text(ref obj.Objective);
                if (text.Length == 0) continue;
                var here = false;
                if (!obj.IsTodoChecked && obj.MapId == em.MapId)
                    foreach (var lv in obj.LevelEntries)
                        if (lv.LevelId != 0 && Near(em, lv.X, lv.Z, lv.Radius)) { here = true; break; }
                steps.Add(new MarkerStep(text, Text(ref obj.ProgressText), obj.IsTodoChecked, here));
            }

            var qName = Text(ref q.Name);
            return qName.Length > 0 ? qName : em.Text;
        }

        return null;
    }

    /// <summary>Angebotssymbol (Auftrag verfügbar/wiederholbar/gesperrt) der 71000er-Familien.</summary>
    private static bool IsOfferIcon(uint icon)
    {
        if (icon < 71000 || icon >= 72000) return false;
        var v = (icon - 71000) % 20;
        return v is 1 or 2 or 10 or 11 or 12;
    }

    private static string? FromSheet(in QuestMarker em, List<MarkerStep> steps)
    {
        var id = (ushort)(em.ObjectiveId & 0xFFFF);
        var sheet = MapModule.DataManager.GetExcelSheet<Quest>();
        if (!sheet.TryGetRow(0x10000u + id, out var quest)) return null;
        var name = quest.Name.ExtractText();
        var qm = QuestManager.Instance();
        if (qm == null) return null;
        // Nicht angenommen: Name nur bei Angebotssymbolen glauben, sonst ist die Nummer kein Auftrag (dann Text des Markers)
        if (!qm->IsQuestAccepted(id)) return IsOfferIcon(em.IconId) ? name : null;

        var seq = QuestManager.GetQuestSequence(id);
        var first = QuestData.TodoIndex(quest, seq);
        if (first < 0) return name;
        // Mehrere Ziele können zur selben Sequenz gehören
        for (var i = first; i < quest.TodoParams.Count; i++)
        {
            var todo = quest.TodoParams[i];
            if (i > first && (todo.ToDoCompleteSeq != quest.TodoParams[first].ToDoCompleteSeq || todo.ToDoCompleteSeq == 0)) break;
            var text = QuestData.TodoText(id, quest, i);
            if (text.Length == 0) continue;
            var here = false;
            foreach (var loc in todo.ToDoLocation)
            {
                if (loc.RowId == 0 || !loc.IsValid) continue;
                var lv = loc.Value;
                if (lv.Map.RowId == em.MapId && Near(em, lv.X, lv.Z, lv.Radius)) { here = true; break; }
            }

            steps.Add(new MarkerStep(text, "", false, here));
        }

        return name;
    }

    private static string Text(ref FFXIVClientStructs.FFXIV.Client.System.String.Utf8String s)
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
}
