using System.Collections.Generic;

namespace Mapify.Map;

/// <summary>
/// Hält bereits geladene Karten und kennt die Kartenhierarchie (Gebiet → Region → Welt).
/// Die Hierarchie ergibt sich aus den Kartenmarkern: Regions- und Weltkarten enthalten
/// Marker, die auf die untergeordneten Karten verweisen.
/// </summary>
public sealed class MapCache
{
    private readonly Dictionary<uint, MapContext?> cache = new();
    private Dictionary<uint, uint>? parents;

    public MapContext? Get(uint mapId)
    {
        if (!cache.TryGetValue(mapId, out var ctx))
        {
            ctx = MapContext.Create(mapId);
            cache[mapId] = ctx;
        }

        return ctx;
    }

    /// <summary>Übergeordnete Karte oder 0, wenn es keine gibt.</summary>
    public uint GetParent(uint mapId)
    {
        parents ??= BuildParents();
        if (parents.TryGetValue(mapId, out var parent))
            return parent;

        // Fallback: Karte derselben Region suchen, die Verweise enthält (z. B. Stadtteile)
        var map = Get(mapId);
        if (map == null || map.RegionPlaceNameId == 0) return 0;
        foreach (var (child, par) in parents)
        {
            var c = Get(child);
            if (c != null && c.RegionPlaceNameId == map.RegionPlaceNameId && par != mapId)
                return par;
        }

        return 0;
    }

    private static Dictionary<uint, uint> BuildParents()
    {
        var sheet = MapModule.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
        var candidates = new Dictionary<uint, List<uint>>();
        foreach (var map in sheet)
        {
            if (map.MapMarkerRange == 0) continue;
            foreach (var marker in MapContext.LoadMarkers(map.MapMarkerRange))
            {
                if (marker.LinkMapId == 0 || marker.LinkMapId == map.RowId) continue;
                if (!candidates.TryGetValue(marker.LinkMapId, out var list))
                    candidates[marker.LinkMapId] = list = new List<uint>();
                if (!list.Contains(map.RowId))
                    list.Add(map.RowId);
            }
        }

        // Auch Gebietskarten verweisen auf Nachbargebiete. Daher die „echte“ übergeordnete Karte bevorzugen:
        //  3 Punkte: Kandidat heißt wie die Region des Kindes (z. B. Regionskarte „Dunkelwald“)
        //  2 Punkte: Kandidat hat kein begehbares Gebiet (Regions- oder Weltkarte)
        var result = new Dictionary<uint, uint>();
        foreach (var (child, list) in candidates)
        {
            if (!sheet.TryGetRow(child, out var childRow)) continue;
            uint best = 0;
            var bestScore = -1;
            foreach (var cand in list)
            {
                if (!sheet.TryGetRow(cand, out var c)) continue;
                var score = 0;
                if (childRow.PlaceNameRegion.RowId != 0 && c.PlaceName.RowId == childRow.PlaceNameRegion.RowId) score += 3;
                if (c.TerritoryType.RowId == 0) score += 2;
                // Gegenseitige Verweise = Nachbarn (z. B. Thanalan ↔ La Noscea), keine Eltern-Kind-Beziehung
                if (candidates.TryGetValue(cand, out var candParents) && candParents.Contains(child)) score -= 5;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cand;
                }
            }

            if (best != 0 && bestScore >= 0)
                result[child] = best;
        }

        MapModule.Log.Debug($"[Mapify] Kartenhierarchie aufgebaut: {result.Count} Verknüpfungen");
        return result;
    }
}
