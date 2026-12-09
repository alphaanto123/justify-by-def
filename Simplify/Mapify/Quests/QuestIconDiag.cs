using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Interface.Textures;

namespace Mapify.Quests;

/// <summary>Vorübergehende Diagnose (Platzhalter „MAP ANONC MAIN“ statt Hauptszenario-Symbol):
/// schreibt je Auftrag einmal Symbol-Id und aufgelösten Spielpfad nach logs\questicons.txt und ins /xllog.</summary>
public static class QuestIconDiag
{
    private static readonly HashSet<(uint, uint)> Seen = new();

    /// <summary>
    /// Symbol für die Auftragsliste. Noch nicht angenommene Aufträge liefern die Familien-Basis 71000 + 20·n
    /// (z. B. 71000 Hauptszenario). Deren Textur ist ein SE-Platzhalter („MAP ANONC MAIN“, Log:
    /// „Baumgeflüster“/„Hol's der Geier“ = 71000, angenommen = 71001). Dann das normale Symbol der Familie (+1) nehmen.
    /// </summary>
    public static uint ListIcon(uint iconId)
        => iconId is >= 71000 and < 71360 && (iconId - 71000) % 20 == 0 ? iconId + 1 : iconId;

    private static readonly HashSet<(uint, int, int)> SeenMarkers = new();
    private static long lastSources;
    private static int sourceLines;

    /// <summary>Diagnose: alle 5 s Anzahl der Event-Marker und alle gesammelten Marker (vor jedem Filter) nach logs\mapquests.txt.</summary>
    public static void NoteSources(List<global::Mapify.Map.QuestMarker> list, long agent)
    {
        var now = Environment.TickCount64;
        if (now - lastSources < 5000 || sourceLines > 40) return;
        lastSources = now;
        sourceLines++;
        try
        {
            var me = MapModule.ObjectTable.LocalPlayer?.Position ?? default;
            var sb = new System.Text.StringBuilder($"{DateTime.Now:HH:mm:ss} QUELLEN: EventMarkers {agent}, gesammelt {list.Count}, Karte {MapModule.ClientState.MapId}:");
            unsafe
            {
                var am = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
                if (am != null)
                {
                    sb.Append($" | Ptrs {am->EventMarkersPtrs.Count}, MapMarker {am->MapMarkerCount}, MiniMap {am->MiniMapMarkerCount}, Update 0x{am->UpdateFlags:X}");
                    var ctx = global::Mapify.Map.NeighborQuests.Maps?.Get(MapModule.ClientState.MapId);
                    if (ctx != null) { var t = ctx.WorldToTexture(me); sb.Append($", Spieler tex {t.X:0}/{t.Y:0}"); }
                    var mm = am->MiniMapMarkers;
                    for (var i = 0; i < am->MiniMapMarkerCount && i < mm.Length; i++)
                    {
                        ref var b = ref mm[i].MapMarker;
                        sb.Append($" <{mm[i].DataType}:{b.IconId} {b.X}/{b.Y}>");
                    }
                }
            }
            foreach (var m in list)
                sb.Append($" [{m.IconId} „{m.Text}“ Map {m.MapId} {System.Numerics.Vector2.Distance(new(me.X, me.Z), new(m.Position.X, m.Position.Z)):0}y]");
            var dir = Path.Combine(global::Simplify.Plugin.PluginInterface.AssemblyLocation.Directory?.Parent?.FullName ?? global::Simplify.Plugin.PluginInterface.GetPluginConfigDirectory(), "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "mapquests.txt"), sb + Environment.NewLine);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Vorübergehende Diagnose (Hauptszenario-Symbol fehlt auf der Minimap):
    /// je Auftrags-Marker einmal Symbol, Art, Abstand zum Spieler und Filterergebnis nach logs\mapquests.txt.</summary>
    public static void NoteMarker(uint iconId, string? text, uint mapId, System.Numerics.Vector3 pos, global::Mapify.Map.MarkerKind kind, bool minimap, bool allowed)
    {
        if (SeenMarkers.Count > 300 || !SeenMarkers.Add((iconId, (int)pos.X, (int)pos.Z))) return;
        try
        {
            var me = MapModule.ObjectTable.LocalPlayer?.Position ?? default;
            var dist = System.Numerics.Vector2.Distance(new(me.X, me.Z), new(pos.X, pos.Z));
            var path = MapModule.TextureProvider.TryGetIconPath(new GameIconLookup(iconId), out var p) ? p : "(fehlt)";
            var line = $"{DateTime.Now:HH:mm:ss} Marker „{text}“ Symbol {iconId} → {path}, Art {kind}, Karte {mapId}, {dist:0} Yalm, {(minimap ? "Minimap" : "Karte")}, erlaubt {allowed}";
            var dir = Path.Combine(global::Simplify.Plugin.PluginInterface.AssemblyLocation.Directory?.Parent?.FullName ?? global::Simplify.Plugin.PluginInterface.GetPluginConfigDirectory(), "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "mapquests.txt"), line + Environment.NewLine);
        }
        catch (Exception)
        {
            // Diagnose darf nicht stören
        }
    }

    public static void Note(uint questId, string name, uint iconId)
    {
        if (Seen.Count > 200 || !Seen.Add((questId, iconId))) return;
        try
        {
            var lookup = new GameIconLookup(iconId);
            var path = MapModule.TextureProvider.TryGetIconPath(lookup, out var p) ? p : "(fehlt)";
            var nq = MapModule.TextureProvider.TryGetIconPath(new GameIconLookup(iconId, false, false), out var p2) ? p2 : "(fehlt)";
            var line = $"{DateTime.Now:HH:mm:ss} Auftrag {questId} „{name}“ Symbol {iconId} → {path} | ohne hr1: {nq}";
            MapModule.Log.Information("[Simplify] Auftragssymbol: " + line);
            var dir = Path.Combine(global::Simplify.Plugin.PluginInterface.AssemblyLocation.Directory?.Parent?.FullName ?? global::Simplify.Plugin.PluginInterface.GetPluginConfigDirectory(), "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "questicons.txt"), line + Environment.NewLine);
        }
        catch (Exception)
        {
            // Diagnose darf nicht stören
        }
    }
}
