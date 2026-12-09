using System;
using System.Numerics;
using Mapify.Quests;

namespace Mapify.Map;

/// <summary>
/// Per Mittelklick markiertes Fokusziel: ein Symbol der Karte/Minimap ODER ein Auftrag aus
/// Auftragsliste bzw. Journal. Es wird auf Karte, Minimap, Minimap-Rand und Kompass wie die Flagge hervorgehoben
/// (Leuchten, Richtungspfeil) und von der Wegweisung genutzt. Ein markierter Auftrag folgt seinem aktuellen Kartenmarker.
/// Nur für die Sitzung.
/// </summary>
public static class MapPin
{
    private static bool active;
    private static long resolvedFrame = -1;

    public static bool Active
    {
        get
        {
            Resolve();
            return active;
        }
    }

    public static uint MapId { get; private set; }
    public static Vector3 World { get; private set; }
    public static uint IconId { get; private set; }
    public static string Label { get; private set; } = "";

    /// <summary>Markierter Auftrag (Auftragsliste/Journal), sonst null.</summary>
    public static (ushort Id, bool IsLeve, string Name)? Quest { get; private set; }

    /// <summary>Ist genau dieser Auftrag markiert?</summary>
    public static bool IsQuestPinned(ushort id, bool isLeve)
        => Quest is { } q && q.Id == id && q.IsLeve == isLeve;

    /// <summary>Gleiches Symbol an (fast) derselben Stelle?</summary>
    public static bool Matches(uint mapId, Vector3 world, uint iconId)
        => Active && mapId == MapId && iconId == IconId
           && Vector2.Distance(new Vector2(world.X, world.Z), new Vector2(World.X, World.Z)) < 2f;

    /// <summary>Markieren oder, wenn genau dieses Symbol schon markiert ist, aufheben.</summary>
    public static void Toggle(uint mapId, Vector3 world, uint iconId, string label)
    {
        if (Matches(mapId, world, iconId))
        {
            Clear();
            return;
        }

        Quest = null;
        active = true;
        MapId = mapId;
        World = world;
        IconId = iconId;
        Label = label ?? "";
        MapRenderer.FocusStart = Environment.TickCount64 / 1000.0;
    }

    /// <summary>Auftrag markieren oder, wenn er schon markiert ist, aufheben.</summary>
    public static void ToggleQuest(ushort id, bool isLeve, string name)
    {
        if (IsQuestPinned(id, isLeve))
        {
            Clear();
            return;
        }

        Quest = (id, isLeve, name ?? "");
        active = false;
        resolvedFrame = -1;
        MapRenderer.FocusStart = Environment.TickCount64 / 1000.0;
    }

    public static void Clear()
    {
        active = false;
        Quest = null;
    }

    /// <summary>Markierter Auftrag: einmal pro Bild seinen Kartenmarker suchen (aktuelle Karte zuerst).</summary>
    private static void Resolve()
    {
        if (Quest is not { } q) return;
        var frame = Dalamud.Bindings.ImGui.ImGui.GetFrameCount();
        if (frame == resolvedFrame) return;
        resolvedFrame = frame;

        QuestMarker? best = null;
        var bestScore = 0;
        uint here = 0;
        try
        {
            here = MapModule.ClientState.MapId;
        }
        catch
        {
            // ohne aktuelle Karte
        }

        var name = q.Name.Trim();
        foreach (var m in QuestSources.Collect())
        {
            if (m.IsLeve != q.IsLeve) continue;
            var byId = m.ObjectiveId != 0 && (m.ObjectiveId & 0xFFFF) == q.Id;
            var byName = name.Length > 0 && m.Text.Contains(name, StringComparison.OrdinalIgnoreCase);
            if (!byId && !byName) continue;
            var score = (byId ? 2 : 1) + (m.MapId == here ? 4 : 0);
            if (score <= bestScore) continue;
            best = m;
            bestScore = score;
        }

        if (best is not { } b)
        {
            active = false; // Auftrag bleibt markiert, hat aber gerade keinen Marker
            return;
        }

        active = true;
        MapId = b.MapId;
        World = b.Position;
        IconId = b.IconId;
        Label = q.Name.Length > 0 ? q.Name : b.Text;
    }
}
