using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using GameMap = FFXIVClientStructs.FFXIV.Client.Game.UI.Map;
using MapMarkerData = FFXIVClientStructs.FFXIV.Client.Game.UI.MapMarkerData;

namespace Mapify.Map;

/// <summary>Ein Quest-/Event-Marker mit Weltposition und Karte.</summary>
public readonly record struct QuestMarker(uint IconId, Vector3 Position, float Radius, uint MapId, string Text, uint ObjectiveId, bool IsLeve = false)
{
    /// <summary>Gehört der Marker zum Auftrag? Vergleicht die Quest-Nummer ohne den Zeilen-Versatz 0x10000.</summary>
    public bool IsQuest(uint questId) => questId != 0 && ObjectiveId != 0 && (ObjectiveId & 0xFFFF) == (questId & 0xFFFF);

    /// <summary>Auftrag über Nummer oder, falls die nicht passt, über den Namen (Titel beim Öffnen der Karte).</summary>
    public bool Matches(uint questId, string? title)
        => IsQuest(questId)
           || (questId != 0 && !string.IsNullOrWhiteSpace(title) && Text.Contains(title.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Sammelt Quest- und Event-Marker aus allen Quellen des Spiels, einmal pro Frame:
/// AgentMap.EventMarkers (aktuelles Gebiet, Events, Sequenzen) und UI-Map (angenommene Aufträge und Freibriefe
/// in ALLEN Gebieten). Die zweite Quelle ist nötig, damit Aufträge auch auf fremden Karten erscheinen
/// (z. B. wenn die Karte über einen Auftrag geöffnet wird), und füllt sich unabhängig von der Originalkarte.
/// </summary>
public static unsafe class QuestSources
{
    private static readonly List<QuestMarker> Buffer = new();
    private static readonly HashSet<(uint, uint, int, int)> Seen = new();
    private static long lastFrame = -1;

    public static List<QuestMarker> Collect()
    {
        var frame = Dalamud.Bindings.ImGui.ImGui.GetFrameCount();
        if (frame == lastFrame) return Buffer;
        lastFrame = frame;
        Buffer.Clear();
        Seen.Clear();

        try
        {
            var agent = AgentMap.Instance();
            if (agent != null)
                foreach (ref var em in agent->EventMarkers.AsSpan())
                    Add(in em, null, 0);

            var map = GameMap.Instance();
            if (map != null)
            {
                foreach (ref var q in map->QuestMarkers)
                    AddInfo(ref q);
                foreach (ref var q in map->LevequestMarkers)
                    AddInfo(ref q, true);
                AddInfo(ref map->ActiveLevequestMarker, true);
                // Noch nicht angenommene Aufträge (NPC mit „!“) und Freibrief-Auftraggeber: AgentMap.EventMarkers ist dafür
                // oft leer, solange die Originalkarte nicht offen war (Lothaire fehlte auf der Minimap)
                foreach (var q in map->UnacceptedQuestMarkers)
                {
                    var info = q;
                    AddInfo(ref info);
                }
                foreach (var q in map->GuildLeveAssignmentMarkers)
                {
                    var info = q;
                    AddInfo(ref info);
                }
            }
        }
        catch (Exception ex)
        {
            MapModule.Log.Warning(ex, "[Mapify] Quest-Marker nicht lesbar");
        }

        // Beispieldaten im Layout-Editor
        MapSample.AddQuests(Buffer);
        return Buffer;
    }

    /// <summary>Erster Marker des Auftrags auf der Karte <paramref name="mapId"/> (0 = beliebige Karte).</summary>
    public static QuestMarker? Find(uint questId, string? title, uint mapId)
    {
        foreach (var m in Collect())
            if (m.IsQuest(questId) && (mapId == 0 || m.MapId == mapId))
                return m;
        foreach (var m in Collect())
            if (m.Matches(questId, title) && (mapId == 0 || m.MapId == mapId))
                return m;
        return null;
    }

    /// <summary>Für /xllog: alle Marker einer Karte mit Nummer und Text.</summary>
    public static string Describe(uint mapId)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var m in Collect())
            if (mapId == 0 || m.MapId == mapId)
                sb.Append($" [{m.ObjectiveId}/{m.IconId} „{m.Text}“ Map {m.MapId}]");
        return sb.Length == 0 ? " (keine)" : sb.ToString();
    }

    private static void AddInfo(ref FFXIVClientStructs.FFXIV.Client.Game.UI.MarkerInfo info, bool leve = false)
    {
        if (info.MarkerData.LongCount == 0) return;
        string? label = null;
        foreach (ref var d in info.MarkerData.AsSpan())
        {
            label ??= info.Label.ToString();
            Add(in d, label, info.ObjectiveId, leve);
        }
    }

    private static void Add(in MapMarkerData d, string? fallback, uint objective = 0, bool leve = false)
    {
        if (d.IconId == 0 || d.MapId == 0) return;
        // Gleiche Markierung aus mehreren Quellen (oder Bereich + Symbol): nur einmal
        if (!Seen.Add((d.MapId, d.IconId, (int)MathF.Round(d.Position.X), (int)MathF.Round(d.Position.Z)))) return;
        var text = d.TooltipString != null ? d.TooltipString->ToString() : string.Empty;
        if (string.IsNullOrWhiteSpace(text)) text = fallback ?? string.Empty;
        Buffer.Add(new QuestMarker(d.IconId, d.Position, d.Radius, d.MapId, text, d.ObjectiveId != 0 ? d.ObjectiveId : objective, leve));
    }
}
