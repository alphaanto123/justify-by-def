using System.Collections.Generic;

namespace Mapify.Map;

/// <summary>
/// Aufträge in anderen Gebieten: Für jeden angenommenen Auftrag, der nicht auf der gezeigten Karte liegt,
/// wird der Übergang dieser Karte gesucht, über den man auf kürzestem Weg (Breitensuche über die Übergänge der Kartenmarker)
/// zu seiner Karte kommt. Die Minimap zeigt den Auftrag dann am Außenrand in Richtung dieses Übergangs, die Karten zeichnen sein
/// Symbol in die Namensplakette des Nachbarorts (wie die Originalkarte).
/// </summary>
public static class NeighborQuests
{
    /// <summary>Karten-Cache des Plugins (gesetzt von <see cref="MapModule"/>).</summary>
    public static MapCache? Maps { get; set; }

    public readonly record struct Via(int MarkerIndex, StaticMarker Exit, QuestMarker Quest, MarkerKind Kind);

    private const int MaxDepth = 6;
    private static readonly Dictionary<(uint From, uint To), int> PathCache = new();
    private static readonly List<Via> Buffer = new();
    private static long lastFrame = -1;
    private static uint lastMap;

    /// <summary>Aufträge anderer Karten mit dem Übergang auf <paramref name="map"/>, über den man hinkommt (einmal pro Frame und Karte).</summary>
    public static List<Via> For(MapContext map)
    {
        var frame = Dalamud.Bindings.ImGui.ImGui.GetFrameCount();
        if (frame == lastFrame && lastMap == map.MapId) return Buffer;
        lastFrame = frame;
        lastMap = map.MapId;
        Buffer.Clear();
        if (Maps == null) return Buffer;

        foreach (var q in QuestSources.Collect())
        {
            if (q.MapId == 0 || q.MapId == map.MapId) continue;
            var idx = ExitTowards(map, q.MapId);
            if (idx < 0) continue;
            Buffer.Add(new Via(idx, map.Markers[idx], q, MarkerKinds.Classify(q.IconId)));
        }

        return Buffer;
    }

    /// <summary>Öffentlich für die Wegweisung (NavRoute): Index des Übergangs auf <paramref name="map"/> Richtung <paramref name="target"/>, sonst -1.</summary>
    public static int ExitIndex(MapContext map, uint target) => ExitTowards(map, target);

    /// <summary>Index des Übergangs auf <paramref name="map"/> Richtung Karte <paramref name="target"/>, sonst -1.</summary>
    private static int ExitTowards(MapContext map, uint target)
    {
        var key = (map.MapId, target);
        if (PathCache.TryGetValue(key, out var cached)) return cached;
        var result = Search(map, target);
        PathCache[key] = result;
        return result;
    }

    private static int Search(MapContext start, uint target)
    {
        // erster Schritt: jeder Übergang der Startkarte ist ein eigener Zweig
        var queue = new Queue<(uint Map, int FirstExit, int Depth)>();
        var seen = new HashSet<uint> { start.MapId };
        for (var i = 0; i < start.Markers.Count; i++)
        {
            var link = start.Markers[i].LinkMapId;
            if (!IsExit(start.MapId, link) || !seen.Add(link)) continue;
            if (link == target) return i;
            queue.Enqueue((link, i, 1));
        }

        while (queue.Count > 0)
        {
            var (mapId, first, depth) = queue.Dequeue();
            if (depth >= MaxDepth) continue;
            foreach (var link in Links(mapId))
            {
                if (!seen.Add(link)) continue;
                if (link == target) return first;
                queue.Enqueue((link, first, depth + 1));
            }
        }

        return -1;
    }

    private static readonly Dictionary<(uint From, uint To), List<uint>?> ChainCache = new();

    /// <summary>
    /// Kartenkette von <paramref name="from"/> nach <paramref name="to"/> über Übergänge (beide eingeschlossen, kürzeste per Breitensuche,
    /// max. <see cref="MaxDepth"/> Schritte), sonst null. Für die Vorschau der Wegweisung auf fremden Karten.
    /// </summary>
    public static List<uint>? Chain(uint from, uint to)
    {
        if (from == 0 || to == 0) return null;
        var key = (from, to);
        if (ChainCache.TryGetValue(key, out var cached)) return cached;
        List<uint>? result = null;
        if (from == to) result = new List<uint> { from };
        else
        {
            var parent = new Dictionary<uint, uint> { [from] = 0 };
            var queue = new Queue<(uint Map, int Depth)>();
            queue.Enqueue((from, 0));
            while (queue.Count > 0 && result == null)
            {
                var (mapId, depth) = queue.Dequeue();
                if (depth >= MaxDepth) continue;
                foreach (var link in Links(mapId))
                {
                    if (parent.ContainsKey(link)) continue;
                    parent[link] = mapId;
                    if (link == to)
                    {
                        result = new List<uint>();
                        for (var m = to; m != 0; m = parent[m]) result.Insert(0, m);
                        break;
                    }

                    queue.Enqueue((link, depth + 1));
                }
            }
        }

        ChainCache[key] = result;
        return result;
    }

    private static readonly Dictionary<uint, List<uint>> LinkCache = new();
    private static readonly Dictionary<uint, bool> IsAreaCache = new();

    /// <summary>Übergänge einer Karte (nur Marker aus dem Sheet, ohne Textur zu laden).</summary>
    private static List<uint> Links(uint mapId)
    {
        if (LinkCache.TryGetValue(mapId, out var list)) return list;
        list = new List<uint>();
        var sheet = MapModule.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
        if (sheet.TryGetRow(mapId, out var row) && row.MapMarkerRange != 0)
            foreach (var m in MapContext.LoadMarkers(row.MapMarkerRange))
                if (IsExit(mapId, m.LinkMapId) && !list.Contains(m.LinkMapId))
                    list.Add(m.LinkMapId);
        LinkCache[mapId] = list;
        return list;
    }

    /// <summary>
    /// Verweis auf eine andere begehbare Karte (mit Gebiet). Regions- und Weltkarten haben kein Gebiet; über sie läuft die Suche nicht,
    /// sonst wäre jedes Gebiet der Region „benachbart“.
    /// </summary>
    private static bool IsExit(uint mapId, uint link)
    {
        if (link == 0 || link == mapId) return false;
        if (IsAreaCache.TryGetValue(link, out var ok)) return ok;
        var sheet = MapModule.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
        ok = sheet.TryGetRow(link, out var row) && row.TerritoryType.RowId != 0;
        IsAreaCache[link] = ok;
        return ok;
    }
}
