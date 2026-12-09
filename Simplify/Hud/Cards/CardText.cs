using System.Collections.Generic;

namespace Simplify.Hud.Cards;

/// <summary>Englische Texte der Vorschaukarten (Schlüssel = deutscher Text, siehe SharedUi.Loc).</summary>
public static class CardText
{
    public static readonly Dictionary<string, string> English = new()
    {
        ["Hier zu tun"] = "To do here",
        ["Ebenfalls hier"] = "Also here",
        ["Weitere Ziele"] = "Other objectives",
        ["Aktuelle Aufgabe"] = "Current objective",
        ["Klicken: Optionen zum Auftrag"] = "Click: quest options",
        ["Wirkzeit"] = "Cast",
        ["Sofort"] = "Instant",
        ["Abklingzeit"] = "Recast",
        ["Reichweite"] = "Range",
        ["Radius"] = "Radius",
        ["MP"] = "MP",
        ["Ladungen"] = "Charges",
        ["Kosten"] = "Cost",
        ["Makro"] = "Macro",
        ["Schlüsselgegenstand"] = "Key item",
        ["Ausrüstungsset"] = "Gear set",
        ["Stärkender Effekt"] = "Enhancement",
        ["Schwächender Effekt"] = "Enfeeblement",
        ["Effekt"] = "Effect",
        ["Stufe {0}/{1}"] = "Stack {0}/{1}",
        ["Entfernbar"] = "Dispellable",
        ["Dauerhaft"] = "Permanent",
        ["Alt halten: HQ-Variante zeigen"] = "Hold Alt: show HQ version",
        ["Alt halten: NQ-Variante zeigen"] = "Hold Alt: show NQ version",
        ["Alt loslassen: zurück"] = "Release Alt: back",
        ["HQ-Variante zeigen"] = "Show HQ version",
        ["Umschalt+Rechtsklick: als Fenster anheften"] = "Shift+right-click: pin as window",
        ["Doppelklick: benutzen · Rechtsklick: Menü"] = "Double-click: use · Right-click: menu",
        ["Rechtsklick: Menü"] = "Right-click: menu",
    };
}
