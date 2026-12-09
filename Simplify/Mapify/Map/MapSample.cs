using System.Collections.Generic;
using System.Numerics;
using SharedUi.Layout;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Mapify.Map;

/// <summary>
/// Beispieldaten im Layout-Editor (Schalter „Beispieldaten“): ein paar Aufträge, eine FATE, ein Gruppenmitglied und eine Flagge rund um
/// den Spieler, damit Minimap, Kompassleiste und große Karte auch ohne echte Ziele zeigen, wie sie aussehen.
/// </summary>
public static class MapSample
{
    public const string MinimapId = "mapify.minimap";
    public const string CompassId = "mapify.compass";
    public const string MapId = "mapify.map";

    /// <summary>Beispiel-Marker für Karte/Minimap (Quest-Ebene)?</summary>
    public static bool Markers => LayoutHub.ShowSample(MinimapId) || LayoutHub.ShowSample(MapId);

    /// <summary>Beispiel-Ziele für Kompass bzw. Minimap-Außenrand?</summary>
    public static bool Targets => LayoutHub.ShowSample(CompassId) || LayoutHub.ShowSample(MinimapId);

    private static (uint MapId, Vector3 Player)? Where()
    {
        var player = MapModule.ObjectTable.LocalPlayer;
        if (player == null) return null;
        unsafe
        {
            var agent = AgentMap.Instance();
            return agent == null ? null : (agent->CurrentMapId, player.Position);
        }
    }

    // Versatz in Yalm (X = Ost, Y = Höhe, Z = Süd); zwei liegen höher bzw. tiefer, damit die Höhenpfeile zu sehen sind
    private static readonly (Vector3 Offset, MarkerKind Kind, string Text)[] SampleQuests =
    {
        (new Vector3(45f, 20f, -60f), MarkerKind.Hauptszenario, "Beispiel: Hauptszenario"),
        (new Vector3(-110f, -15f, 20f), MarkerKind.Nebenauftrag, "Beispiel: Nebenauftrag"),
        (new Vector3(70f, 0f, 95f), MarkerKind.Funktionsauftrag, "Beispiel: Funktionsauftrag"),
    };

    /// <summary>Beispiel-Aufträge an <paramref name="buffer"/> anhängen (QuestSources).</summary>
    public static void AddQuests(List<QuestMarker> buffer)
    {
        if (!Markers || Where() is not { } w) return;
        foreach (var (off, kind, text) in SampleQuests)
            buffer.Add(new QuestMarker(MarkerKinds.Get(kind).SampleIcon, w.Player + off, 0f, w.MapId, SharedUi.Loc.T(text), 0));
    }

    /// <summary>Beispiel-Ziele (FATE, Gruppe, Flagge) für Kompass und Minimap-Außenrand.</summary>
    public static void AddTargets(List<Target> buffer, uint mapId)
    {
        if (!Targets || Where() is not { } w || w.MapId != mapId) return;
        var p = w.Player;
        buffer.Add(new Target(p + new Vector3(-160f, 30f, 140f), MarkerKinds.Get(MarkerKind.Fate).SampleIcon, SharedUi.Loc.T("Beispiel: FATE"), MarkerKind.Fate));
        buffer.Add(new Target(p + new Vector3(25f, 0f, 12f), 0, SharedUi.Loc.T("Beispiel: Gruppenmitglied"), MarkerKind.Gruppe));
        buffer.Add(new Target(new Vector3(p.X + 20f, float.NaN, p.Z - 320f), MapRenderer.FlagIconId, SharedUi.Loc.T("Flagge"), MarkerKind.Flagge));
    }
}
