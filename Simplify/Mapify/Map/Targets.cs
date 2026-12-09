using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Mapify.Map;

/// <summary>Ein Ziel in der Spielwelt (aktuelle Karte), für Kompassleiste und Minimap-Außenrand.</summary>
/// <param name="Focus">Markiertes Symbol oder Flagge: immer zeigen, größer und mit Leuchten</param>
public readonly record struct Target(Vector3 World, uint IconId, string Label, MarkerKind Kind, QuestMarker? Quest = null, string? Via = null,
                                    bool Focus = false);

/// <summary>Sammelt Quest-/Event-Marker, FATEs, Flagge und Gruppenmitglieder der aktuellen Karte.</summary>
public static class Targets
{
    private static readonly List<Target> Buffer = new();
    private static long lastFrame = -1;

    /// <summary>Alle Ziele, die auf der Fläche <paramref name="surface"/> eingeschaltet sind (einmal pro Frame gesammelt).</summary>
    public static unsafe List<Target> Collect(MapContext map, Configuration cfg, MarkerSurface surface)
    {
        var frame = Dalamud.Bindings.ImGui.ImGui.GetFrameCount();
        if (frame != lastFrame)
        {
            lastFrame = frame;
            Buffer.Clear();
            Gather(map);
        }

        var result = new List<Target>(Buffer.Count);
        foreach (var t in Buffer)
        {
            if (t.Focus)
            {
                result.Add(t);
                continue;
            }

            if (!cfg.KindVisible(t.Kind, surface)) continue;
            // Einzeln ausgeblendete Symbole gelten für Karte und Minimap, der Kompass hat nur die Ebenen
            if (surface != MarkerSurface.Kompass && t.IconId != 0 && !cfg.IconVisible(t.IconId, surface == MarkerSurface.Minimap)) continue;
            result.Add(t);
        }
        return result;
    }

    private static unsafe void Gather(MapContext map)
    {
        var agent = AgentMap.Instance();
        if (agent != null)
        {
            // Quest-/Event-Marker (doppelte schon in QuestSources entfernt)
            foreach (var em in QuestSources.Collect())
            {
                if (em.MapId != map.MapId) continue;
                Buffer.Add(new Target(em.Position, em.IconId, em.Text, MarkerKinds.Classify(em.IconId), em));
            }

            if (agent->FlagMarkerCount > 0)
            {
                var flag = agent->FlagMapMarkers[0];
                if (flag.MapId == map.MapId)
                    Buffer.Add(new Target(new Vector3(flag.XFloat, float.NaN, flag.YFloat), MapRenderer.FlagIconId,
                                          SharedUi.Loc.T("Flagge"), MarkerKind.Flagge, Focus: true));
            }
        }

        foreach (var fate in MapModule.FateTable)
        {
            if (fate.TerritoryType.RowId != map.TerritoryId) continue;
            var icon = fate.MapIconId != 0 ? fate.MapIconId : fate.IconId;
            Buffer.Add(new Target(fate.Position, icon, fate.Name.ToString(), MarkerKind.Fate));
        }

        var player = MapModule.ObjectTable.LocalPlayer;
        foreach (var member in MapModule.PartyList)
        {
            if (player != null && member.EntityId == player.EntityId) continue;
            if (member.Territory.RowId != map.TerritoryId) continue;
            Buffer.Add(new Target(member.Position, 0, member.Name.ToString(), MarkerKind.Gruppe));
        }

        // Aufträge in Nachbargebieten: am Übergang dorthin (Richtung für Kompass und Minimap-Außenrand)
        foreach (var v in NeighborQuests.For(map))
        {
            var exit = map.TextureToWorld(v.Exit.TexPos) with { Y = float.NaN };
            var via = string.IsNullOrEmpty(v.Exit.Label) ? "" : $" ({SharedUi.Loc.T("über")} {v.Exit.Label})";
            Buffer.Add(new Target(exit, v.Quest.IconId, v.Quest.Text + via, v.Kind, v.Quest,
                                  string.IsNullOrEmpty(v.Exit.Label) ? null : $"{SharedUi.Loc.T("über")} {v.Exit.Label}"));
        }

        // Markiertes Symbol (Mittelklick auf der großen Karte): vorhandenes Ziel hervorheben oder neu aufnehmen
        if (MapPin.Active && MapPin.MapId == map.MapId)
        {
            var found = false;
            for (var i = 0; i < Buffer.Count; i++)
            {
                if (!MapPin.Matches(map.MapId, Buffer[i].World, Buffer[i].IconId)) continue;
                Buffer[i] = Buffer[i] with { Focus = true };
                found = true;
                break;
            }

            if (!found)
                Buffer.Add(new Target(MapPin.World, MapPin.IconId, MapPin.Label, MarkerKinds.Classify(MapPin.IconId), Focus: true));
        }

        // Beispieldaten im Layout-Editor
        MapSample.AddTargets(Buffer, map.MapId);
    }

    /// <summary>Horizontale Entfernung (Yalm) vom Spieler.</summary>
    public static float Distance(Vector3 from, Vector3 to)
        => new Vector2(to.X - from.X, to.Z - from.Z).Length();

    /// <summary>Peilung im Bogenmaß: 0 = Norden, im Uhrzeigersinn (Texturraum: X = Ost, Y/Z = Süd).</summary>
    public static float Bearing(Vector3 from, Vector3 to)
        => MathF.Atan2(to.X - from.X, -(to.Z - from.Z));

    /// <summary>Höhenunterschied (positiv = Ziel liegt höher), NaN wenn unbekannt.</summary>
    public static float Height(Vector3 from, Vector3 to) => float.IsNaN(to.Y) ? float.NaN : to.Y - from.Y;

    public static string FormatDistance(float d)
        => d >= 1000f ? string.Format(SharedUi.Loc.Culture, "{0:0.0} km", d / 1000f) : $"{d:0} m";
}
