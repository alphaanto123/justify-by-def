using System.Collections.Generic;

namespace Simplify.Hud;

/// <summary>Englische Texte der Auftragsliste (Schlüssel = deutscher Text, siehe SharedUi.Loc).</summary>
public static class QuestListText
{
    public static readonly Dictionary<string, string> English = new()
    {
        ["Auftragsliste"] = "Quest list",
        ["Hauptszenario"] = "Main scenario",
        ["Aufträge"] = "Quests",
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
    };
}
