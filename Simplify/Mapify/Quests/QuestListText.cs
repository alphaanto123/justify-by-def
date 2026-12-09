using System.Collections.Generic;

namespace Mapify.Quests;

/// <summary>Englische Texte der Auftragsliste (Schlüssel = deutscher Text, siehe SharedUi.Loc).</summary>
public static class QuestListText
{
    public static readonly Dictionary<string, string> English = new()
    {
        ["Auftragsliste"] = "Quest list",
        ["Hauptszenario"] = "Main scenario",
        ["Aufträge"] = "Quests",
        ["Freibrief"] = "Leve",
        ["FATE"] = "FATE",
        ["Stufe anpassen"] = "Level sync",
        ["Stufe angepasst"] = "Level synced",
        ["In Inhalten Original zeigen"] = "Show original in duties",
        ["Verbleibend"] = "Remaining",
        ["St."] = "Lv.",
        ["Hauptszenario abgeschlossen"] = "Main scenario complete",
        ["Kein Hauptszenario-Auftrag"] = "No main scenario quest",
        ["Keine verfolgten Aufträge"] = "No tracked quests",
        ["Linksklick: auf der Karte zeigen · Rechtsklick: im Journal öffnen"] = "Left click: show on map · Right click: open in journal",
        ["Klick: im Journal öffnen"] = "Click: open in journal",
        ["Oben der aktuelle Hauptszenario-Auftrag, darunter die im Journal verfolgten Aufträge mit ihren Schritten."]
            = "The current main scenario quest at the top, below it the quests tracked in your journal with their steps.",
        ["Eigene Auftragsliste"] = "Custom quest list",
        ["Hauptszenario-Auftrag oben anzeigen"] = "Show main scenario quest at the top",
        ["Verfolgte Aufträge anzeigen"] = "Show tracked quests",
        ["Erledigte Schritte anzeigen"] = "Show completed steps",
        ["Hinweis, wenn nichts verfolgt wird"] = "Hint when nothing is tracked",
        ["Linksklick auf einen Auftrag zeigt ihn auf der Karte, Rechtsklick öffnet ihn im Journal. Verschieben, Skalieren und Sperren im Layout-Editor."]
            = "Left click a quest to show it on the map, right click to open it in the journal. Move, scale and lock it in the layout editor.",
        ["Original-Fenster"] = "Original windows",
        ["Hauptszenario-Fenster ausblenden"] = "Hide main scenario window",
        ["Das Original-Fenster „Aktueller Hauptszenario-Auftrag“."] = "The original “Current Main Scenario Quest” window.",
        ["Original-Auftragsliste ausblenden"] = "Hide original duty list",
        ["In Inhalten und FATEs Original zeigen"] = "Show original in duties and FATEs",
        ["Die Original-Auftragsliste zeigt dort Ziele, Zeiten und die Inhaltssuche. Die eigene Liste kann das noch nicht."]
            = "There the original list shows objectives, timers and the duty finder. The custom list cannot do that yet.",
        ["Darstellung"] = "Appearance",
        ["Breite"] = "Width",
        ["Schriftgröße"] = "Font size",
        ["Hintergrundfläche"] = "Background panel",
        ["Deckkraft"] = "Opacity",
        ["Hauptszenario hervorheben"] = "Highlight main scenario",
        ["Eigene Karte mit getönter Fläche, farbigem Rand und größerem Namen."] = "Own card with a tinted background, colored border and larger name.",
        ["Hervorhebungsfarbe"] = "Highlight color",
        ["Standard: Platz „Hauptszenario“ der gemeinsamen Farbpalette."] = "Default: the “Main scenario” slot of the shared color palette.",
        ["Tönung"] = "Tint",
        ["Namensgröße"] = "Name size",
        ["Texte"] = "Text",
        ["Auch auf der Seite „Text“. Größe 0 = automatisch nach der Schriftgröße oben."] = "Also on the “Text” page. Size 0 = automatic, based on the font size above.",
        ["Überschriften"] = "Headings",
        ["Name Hauptszenario"] = "Main scenario name",
        ["Auftragsnamen"] = "Quest names",
        ["Schritte und Ort"] = "Steps and location",
        ["Fortschritt (2/3)"] = "Progress (2/3)",
        ["Diagnose"] = "Diagnostics",
        ["Ein Klick auf einen Auftrag öffnet ein kleines Fenster: auf der Karte zeigen oder im Journal öffnen. Verschieben, Skalieren und Sperren im Layout-Editor."]
            = "Clicking a quest opens a small window: show on map or open in journal. Move, scale and lock it in the layout editor.",
        ["Die Auftragsliste als Leiste neben der Mapify-Karte."] = "The quest list as a sidebar next to the Mapify map.",
        ["Die Leiste an der großen Karte (aus, links, rechts) stellst du im Panel der Auftragsliste ein. Ein Klick auf einen Auftrag (in der Liste oder auf der Karte) öffnet ein kleines Fenster mit Karte und Journal."]
            = "Set the sidebar on the big map (off, left, right) in the quest list's panel. Clicking a quest (in the list or on the map) opens a small window with map and journal.",
        ["Klick: Optionen (Karte, Journal)"] = "Click: options (map, journal)",
        ["Klick: Optionen (Karte, Journal) · Mittelklick: hervorheben"] = "Click: options (map, journal) · Middle click: highlight",
        ["Hervorheben"] = "Highlight",
        ["Hervorhebung aufheben"] = "Remove highlight",
        ["Mittelklick: hervorheben"] = "Middle click: highlight",
        ["Auf der Karte zeigen"] = "Show on map",
        ["Im Journal öffnen"] = "Open in journal",
        ["Klick: Optionen"] = "Click: options",
        ["Karte weicht dem Journal aus"] = "Map makes way for the journal",
        ["Solange das Journal des Spiels offen ist, blendet sich die Karte aus (das Spiel zeichnet seine Fenster immer unter Plugin-Fenstern)."]
            = "While the game's journal is open, the map hides itself (the game always draws its windows below plugin windows).",
        ["An der großen Karte"] = "On the big map",
        ["Die Auftragsliste als Leiste neben der Mapify-Karte. Ein Klick auf einen Auftrag zeigt ihn direkt auf der Karte."]
            = "The quest list as a sidebar next to the Mapify map. Clicking a quest shows it right on the map.",
        ["Leiste an der Karte"] = "Sidebar on the map",
        ["Aus"] = "Off",
        ["Links"] = "Left",
        ["Rechts"] = "Right",
        ["Breite der Leiste"] = "Sidebar width",
        ["Eigenständige Liste bei offener Karte ausblenden"] = "Hide standalone list while the map is open",
        ["Die Mapify-Karte ist ausgeschaltet (Seite „Karte“). Die Leiste erscheint nur an der Mapify-Karte."]
            = "The Mapify map is turned off (page “Map”). The sidebar only appears on the Mapify map.",
        ["Mit dem Listen-Knopf oben in der Kartenleiste klappst du die Leiste ein und aus."]
            = "Use the list button in the map's toolbar to collapse and expand the sidebar.",
        ["Breite (eigenständig)"] = "Width (standalone)",
        ["Hintergrundfläche (eigenständig)"] = "Background panel (standalone)",
        ["Größe 0 = automatisch nach der Schriftgröße oben."] = "Size 0 = automatic, based on the font size above.",
        ["Auftragsliste einklappen"] = "Collapse quest list",
        ["Auftragsliste zeigen"] = "Show quest list",
        ["Auch links an der Karte"] = "Also left of the map",
        ["Auch rechts an der Karte"] = "Also right of the map",
        ["Oben der aktuelle Hauptszenario-Auftrag, darunter die im Journal verfolgten Aufträge mit ihren Schritten. Als eigenes Element am Bildschirm und/oder als Leiste an der großen Karte. Alles Weitere stellst du im Layout-Editor direkt an der Liste ein."]
            = "The current main scenario quest at the top, below it the quests tracked in your journal with their steps. As its own element on screen and/or as a sidebar on the big map. Everything else is set in the layout editor right at the list.",
        ["Die Leiste an der großen Karte (aus, links, rechts) stellst du im Panel der Auftragsliste ein. Linksklick auf einen Auftrag zeigt ihn auf der Karte, Rechtsklick öffnet das Journal."]
            = "Set the sidebar on the big map (off, left, right) in the quest list's panel. Left click a quest to show it on the map, right click opens the journal.",
    };
}
