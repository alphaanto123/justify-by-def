using SharedUi;

namespace Simplify.Hud;

/// <summary>
/// Einstellungsseite „Fenster“: je Spielfenster ein Schalter, ob Simplify es übernimmt (jetzt Journal und große Karte, später
/// Inventar usw.). Alle Optionen eines Fensters stehen im Layout-Editor (Panel des Fensters, eigener Bereich).
/// Neues Fenster: eine Zeile mit ComponentList.Row(elementId, Name, ref Enabled, Info) ergänzen.
/// </summary>
public static class WindowsPage
{
    public static bool DrawPage(Configuration cfg)
    {
        var changed = false;
        ComponentList.Begin("Fenster",
                            "Spielfenster, die Simplify übernimmt. Eingeschaltet ersetzt das Simplify-Fenster das Original, ausgeschaltet gilt wieder das Fenster des Spiels. Position, Größe und alle Optionen im Layout-Editor.");
        ComponentList.Items("Spielfenster");
        var on = cfg.Journal.Enabled;
        if (ComponentList.Row(Journal.JournalWindow.ElementId, "Journal", ref on,
                              "Aufträge mit Suche, Zielen, Verlauf und Belohnungen; „Auf Karte zeigen“ öffnet die Karte"))
        {
            cfg.Journal.Enabled = on;
            changed = true;
        }

        // Große Karte (früher Mapify): Zeile mit Schalter, Optionen im Layout-Editor (Bereich „Karte“)
        if (Mapify.MapModule.Active && Plugin.Instance?.Map.Settings is { } map)
            changed |= map.DrawWindowsRow();

        // Übrige Spielmenüs (Hud/Menus)
        changed |= Menus.MenusUi.DrawWindowsRows();

        // Charakter, Inventar, Arsenal, Vermögen, Schlüsselgegenstände, Sammelfenster (Hud/Character)
        changed |= Character.CharacterUi.DrawWindowsRows();
        ComponentList.End();

        // Auftragsfenster (Annahme/Abschluss) – kein eigenes Layout-Element, erscheint mittig
        Widgets.BeginCard();
        var qd = cfg.Journal.ReplaceQuestDialogs;
        if (Widgets.Toggle("Auftragsfenster ersetzen", ref qd,
                           "Annahme- und Abschlussfenster von Aufträgen im Simplify-Stil: Belohnungen mit Gegenstandsinfo, Wahlbelohnung per Klick, Annehmen/Abschließen/Ablehnen."))
        {
            cfg.Journal.ReplaceQuestDialogs = qd;
            changed = true;
        }

        Widgets.EndCard();
        changed |= SizeScopes.DrawAreaGroup("winpage", SizeScopes.Windows);
        return changed;
    }
}
