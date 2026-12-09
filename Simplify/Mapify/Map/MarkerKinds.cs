using System;
using System.Collections.Generic;

namespace Mapify.Map;

/// <summary>Art eines Quest-/Event-Markers (und weiterer Ziele für Kompass und Minimap-Rand).</summary>
public enum MarkerKind
{
    Hauptszenario,
    Nebenauftrag,
    Funktionsauftrag,
    KlassenJob,
    Freibrief,
    Gildenauftrag,
    Grossgesellschaft,
    Volksstamm,
    Saisonal,
    Wiederholbar,
    SonstigesEvent,
    Fate,
    Flagge,
    Gruppe,
}

/// <summary>Sichtbarkeit des Minimap-Außenrands.</summary>
public enum MinimapRingMode
{
    /// <summary>Kein Außenrand.</summary>
    Aus,
    /// <summary>Nur sichtbar, wenn ein Ziel außerhalb des Minimap-Ausschnitts liegt oder die Maus über der Minimap ist.</summary>
    Automatisch,
    /// <summary>Immer sichtbar, alle Ziele (auch die im Ausschnitt).</summary>
    Immer,
}

/// <summary>Wo eine Ebene gilt: große Karte, Minimap oder Kompass (Kompassleiste und Minimap-Außenrand).</summary>
public enum MarkerSurface
{
    Karte,
    Minimap,
    Kompass,
}

/// <summary>
/// Ordnet Quest-/Event-Symbole einer Art zu. Grundlage ist das EventIconType-Sheet: jede Auftragsart hat eine
/// eigene Symbolfamilie (71000er-Bereich, je 20 IDs: +1 verfügbar, +2 wiederholbar, +3 laufend, +5 erledigt,
/// +10 gesperrt). Hauptszenario, Neben- und Funktionsaufträge sind eindeutig; die Namen der übrigen
/// Familien sind aus der Symbolform abgeleitet, in den Einstellungen steht das Symbol daneben.
/// </summary>
public static class MarkerKinds
{
    public sealed record Info(MarkerKind Kind, string Name, uint SampleIcon, bool IsQuest);

    public static readonly IReadOnlyList<Info> All = new[]
    {
        new Info(MarkerKind.Hauptszenario, "Hauptszenario", 71001, true),
        new Info(MarkerKind.Nebenauftrag, "Nebenaufträge", 71021, true),
        new Info(MarkerKind.Funktionsauftrag, "Funktions- und Freischaltaufträge", 71141, true),
        new Info(MarkerKind.KlassenJob, "Klassen- und Jobaufträge", 71061, true),
        new Info(MarkerKind.Freibrief, "Freibriefe", 71041, true),
        new Info(MarkerKind.Gildenauftrag, "Gilden- und Stammkundenaufträge", 71081, true),
        new Info(MarkerKind.Grossgesellschaft, "Großgesellschaft", 71101, true),
        new Info(MarkerKind.Volksstamm, "Volksstämme", 71121, true),
        new Info(MarkerKind.Saisonal, "Saisonale Events", 61721, true),
        new Info(MarkerKind.Wiederholbar, "Wiederholbare Aufträge", 71022, true),
        new Info(MarkerKind.SonstigesEvent, "Sonstige Event-Marker", 0, true),
        new Info(MarkerKind.Fate, "FATEs", 60502, false),
        new Info(MarkerKind.Flagge, "Flagge", MapRenderer.FlagIconId, false),
        new Info(MarkerKind.Gruppe, "Gruppenmitglieder", 0, false),
    };

    public static Info Get(MarkerKind kind) => All[(int)kind];

    /// <summary>Standard: Kompass und Minimap-Rand zeigen nur Quest- und Event-Marker.</summary>
    public static bool DefaultOnCompass(MarkerKind kind) => kind is not (MarkerKind.Flagge or MarkerKind.Gruppe);

    public static MarkerKind Classify(uint iconId)
    {
        // NPC-Varianten (71200er) gehören zur gleichen Familie wie die Kartensymbole (71000er)
        var id = iconId is >= 71200 and < 71360 ? iconId - 200 : iconId;
        if (id is >= 71000 and < 71160)
        {
            if (id % 10 == 2) return MarkerKind.Wiederholbar;
            return ((id - 71000) / 20) switch
            {
                0 => MarkerKind.Hauptszenario,
                1 => MarkerKind.Nebenauftrag,
                2 => MarkerKind.Freibrief,
                3 => MarkerKind.KlassenJob,
                4 => MarkerKind.Gildenauftrag,
                5 => MarkerKind.Grossgesellschaft,
                6 => MarkerKind.Volksstamm,
                _ => MarkerKind.Funktionsauftrag,
            };
        }

        if (iconId is >= 61720 and < 61740) return MarkerKind.Saisonal;
        return MarkerKind.SonstigesEvent;
    }
}
