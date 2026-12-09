using System;
using System.Collections.Generic;
using System.Globalization;

namespace SharedUi;

/// <summary>Sprache der Plugin-Oberfläche. Auto = Sprache von Dalamud/Spiel (Deutsch, sonst Englisch).</summary>
public enum UiLanguage
{
    Auto,
    Deutsch,
    English,
}

/// <summary>
/// Einfache Übersetzung für Simplify und Immersify. Schlüssel ist der deutsche Text, die Tabellen liefern die
/// englische Fassung. Fehlt ein Eintrag, bleibt der deutsche Text stehen. Die Widgets übersetzen ihre
/// Beschriftungen, Tooltips und Auswahlpunkte selbst; direkte ImGui-Aufrufe nutzen <see cref="T"/>.
/// </summary>
public static class Loc
{
    /// <summary>Vom Plugin gesetzt: gewählte Sprache aus der Konfiguration.</summary>
    public static Func<UiLanguage>? Setting;

    /// <summary>Vom Plugin gesetzt: Sprachkürzel von Dalamud (z. B. „de“, „en“, „fr“, „ja“).</summary>
    public static Func<string>? AutoLanguage;

    /// <summary>Auswahlpunkte für die Spracheinstellung (Reihenfolge wie <see cref="UiLanguage"/>).</summary>
    public static readonly string[] LanguageNames = { "Automatisch", "Deutsch", "English" };

    private static readonly Dictionary<string, string> En = new(StringComparer.Ordinal);

    /// <summary>Die tatsächlich verwendete Sprache (Auto aufgelöst).</summary>
    public static UiLanguage Effective
    {
        get
        {
            var s = Setting?.Invoke() ?? UiLanguage.Auto;
            if (s != UiLanguage.Auto) return s;
            string code;
            try { code = AutoLanguage?.Invoke() ?? "de"; }
            catch { code = "de"; }
            return code.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? UiLanguage.Deutsch : UiLanguage.English;
        }
    }

    public static bool English => Effective == UiLanguage.English;

    /// <summary>Kultur für Zahlen (Dezimalkomma im Deutschen, Punkt im Englischen).</summary>
    public static CultureInfo Culture => English ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Übersetzt einen deutschen Text. Eine ImGui-ID („Text##id“) bleibt erhalten.</summary>
    public static string T(string german)
    {
        if (string.IsNullOrEmpty(german) || !English) return german;
        var i = german.IndexOf("##", StringComparison.Ordinal);
        if (i > 0)
            return Lookup(german[..i]) + german[i..];
        return Lookup(german);
    }

    /// <summary>Übersetzt eine Liste (z. B. Auswahlpunkte).</summary>
    public static string[] T(string[] german)
    {
        if (!English) return german;
        var r = new string[german.Length];
        for (var i = 0; i < german.Length; i++) r[i] = T(german[i]);
        return r;
    }

    private static string Lookup(string german)
    {
        if (En.TryGetValue(german, out var en)) return en;
        // Führende/folgende Leerzeichen (z. B. „  Karte öffnen  “) erhalten
        var trimmed = german.Trim();
        if (trimmed.Length != german.Length && trimmed.Length > 0 && En.TryGetValue(trimmed, out en))
            return german.Replace(trimmed, en);
        return german;
    }

    /// <summary>Weitere Übersetzungen registrieren (je Plugin).</summary>
    public static void Add(IReadOnlyDictionary<string, string> english)
    {
        foreach (var (k, v) in english) En[k] = v;
    }

    static Loc()
    {
        Add(new Dictionary<string, string>
        {
            // Gemeinsame Bedienelemente
            ["Schließen (Esc)"] = "Close (Esc)",
            ["Größenangaben"] = "Sizes shown as",
            ["Beispieldaten anzeigen"] = "Show sample data",
            ["HUD: alle Anzeigen im Spielbild. Fenster: ein einzelnes Fenster wie Karte, Journal oder Inventar anpassen."] = "HUD: everything shown over the game. Windows: adjust a single window such as the map, journal or inventory.",
            ["Wähle ein Fenster aus der Liste. Nur dieses Fenster erscheint dann im Editor."] = "Pick a window from the list. Only that window then appears in the editor.",
            ["Diesen Teil auf Standard zurücksetzen"] = "Reset this part to default",
            ["„{0}“ zurücksetzen?"] = "Reset “{0}”?",
            ["Nur die Einstellungen dieses Teils werden auf den Standard gesetzt."] = "Only the settings of this part are set back to default.",
            ["Gilt für alle Kommandoleisten."] = "Applies to all hotbars.",
            ["Inhalt und Form"] = "Content and shape",
            ["Hintergrund und Rahmen"] = "Background and border",
            ["Füllt die Komponente im Layout-Editor mit Beispielinhalten, damit du siehst, wie sie später aussieht. Gilt nur im Editor."] =
                "Fills the component with sample content in the layout editor so you can see how it will look. Only in the editor.",
            ["Im Editor-Menü ist „Beispieldaten in allen Komponenten“ eingeschaltet."] = "“Sample data in all components” is switched on in the editor menu.",
            ["Beispieldaten in allen Komponenten"] = "Sample data in all components",
            ["Füllt alle Komponenten im Layout-Editor mit Beispielinhalten (z. B. Gruppe, Ziel, Allianzliste), damit du siehst, wie sie später aussehen. Einzeln im Panel einer Komponente."] =
                "Fills all components in the layout editor with sample content (e.g. party, target, alliance list) so you can see how they will look. Per component in its panel.",
            ["Prozent"] = "Percent",
            ["Wie die Größe von Elementen im Layout-Editor und in den Panels angezeigt wird: in Prozent der Standardgröße oder in Pixeln. Gilt für Simplify und Immersify."] = "How element sizes are shown in the layout editor and panels: as a percentage of the default size or in pixels. Applies to Simplify and Immersify.",
            ["Klicken für exakte Eingabe"] = "Click for exact input",
            ["Eigene Farbe"] = "Custom color",
            ["Schema"] = "Scheme",
            ["Akzentfarbe"] = "Accent color",
            ["Farbe des Schemas verwenden"] = "Use the scheme's color",
            ["Größe dieses Symbols"] = "Size of this icon",
            ["Zurücksetzen (1,0×)"] = "Reset (1.0×)",
            ["Graphit"] = "Graphite",
            ["Mitternacht"] = "Midnight",
            ["Eorzea"] = "Eorzea",
            ["Wald"] = "Forest",
            ["Automatisch"] = "Automatic",
            ["Sprache"] = "Language",
            ["Automatisch folgt der Sprache von Dalamud (Deutsch, sonst Englisch). Namen aus den Spieldaten bleiben in der Sprache des Spiels."]
                = "Automatic follows Dalamud's language (German, otherwise English). Names from the game data stay in the game's language.",
            ["Design"] = "Design",
            ["Fenster"] = "Window",
            ["Allgemein"] = "General",

            // Layout-Modus
            ["Layout"] = "Layout",
            ["Elemente von Simplify und Immersify gemeinsam verschieben, ausrichten und sperren."] = "Move, align and lock the elements of Simplify and Immersify together.",
            ["Layout-Editor öffnen"] = "Open layout editor",
            ["Layout-Editor beenden"] = "Close layout editor",
            ["Layout-Editor"] = "Layout editor",
            ["Komponenten"] = "Components",
            ["Custom Komponenten"] = "Custom components",
            ["Native Komponenten"] = "Native components",
            ["Gesperrt"] = "Locked",
            ["Original"] = "Original",
            ["Aus"] = "Off",
            ["Anzeige"] = "Display",
            ["Original (Spiel)"] = "Original (game)",
            ["Bereich des Layout-Editors"] = "Layout editor area",
            ["Im Editor wieder anzeigen"] = "Show again in the editor",
            ["Im Editor ausblenden (bleibt aktiv, nach dem Editor wieder sichtbar)"] = "Hide in the editor (stays active, visible again after the editor)",
            ["Element ausschalten"] = "Turn element off",
            ["Element einschalten"] = "Turn element on",
            ["Dieses Element lässt sich hier nicht ausschalten (Einstellungen des Plugins)."] = "This element can't be turned off here (see the plugin's settings).",
            ["Akzent"] = "Accent",
            ["Hintergrund"] = "Background",
            ["Fläche"] = "Surface",
            ["Rahmen"] = "Border",
            ["Text"] = "Text",
            ["Text gedimmt"] = "Dimmed text",
            ["Positiv"] = "Positive",
            ["Negativ"] = "Negative",
            ["Warnung"] = "Warning",
            ["Info"] = "Info",
            ["Gold"] = "Gold",
            ["Hauptszenario"] = "Main scenario",
            ["Hell"] = "Light",
            ["Farben"] = "Colors",
            ["Schrift"] = "Font",
            ["Stil aus der gemeinsamen Schriftpalette (Layout-Editor → Schriften): bestimmt Schriftart und Grundgröße. Kontur bzw. Plakette bleiben wie oben gewählt."] = "Style from the shared font palette (layout editor → Fonts): sets font and base size. Outline or plaque stay as chosen above.",
            ["Schriften"] = "Fonts",
            ["Titel"] = "Title",
            ["Zahlen"] = "Numbers",
            ["Klein"] = "Small",
            ["Tastenhinweis"] = "Key hint",
            ["Beschriftung"] = "Label",
            ["Text 123"] = "Text 123",
            ["Kleiner Text"] = "Small text",
            ["Stil"] = "Style",
            ["Eigener Stil"] = "Custom style",
            ["Schriftpalette nicht verfügbar."] = "Font palette not available.",
            ["Gilt für Simplify und Immersify. Texte, die einen dieser Stile nutzen, ändern sich mit."] = "Applies to Simplify and Immersify. Texts using one of these styles change along.",
            ["Werksstil verwenden"] = "Use default style",
            ["Alle Schriften zurücksetzen"] = "Reset all fonts",
            ["Stil aus der gemeinsamen Schriftpalette (im Layout-Editor unter „Schriften“ für alle Plugins einstellbar) oder ein eigener Stil nur für diesen Text."] = "Style from the shared font palette (set for all plugins in the layout editor under “Fonts”) or a custom style for this text only.",
            ["Schriftart"] = "Font",
            ["Größe"] = "Size",
            ["Umrandung"] = "Outline",
            ["Farbe der Umrandung"] = "Outline color",
            ["Keiner"] = "None",
            ["Schatten"] = "Shadow",
            ["Kontur"] = "Outline",
            ["automatisch"] = "auto",
            ["0 = automatisch, passend zur Komponente"] = "0 = automatic, matching the component",
            ["Standard"] = "Standard",
            ["Spielschrift (Axis)"] = "Game font (Axis)",
            ["Überschrift (Jupiter)"] = "Heading (Jupiter)",
            ["Zahlen (Meidinger)"] = "Numbers (Meidinger)",
            ["Schmal (Trump Gothic)"] = "Narrow (Trump Gothic)",
            ["Breit (Miedinger Mid)"] = "Wide (Miedinger Mid)",
            ["Große Ziffern (Jupiter, nur Zahlen)"] = "Large digits (Jupiter, numbers only)",
            ["Limsa Lominsa"] = "Limsa Lominsa",
            ["Speichern"] = "Save",
            ["Name"] = "Name",
            ["Eigene Themes"] = "Custom themes",
            ["Theme anwenden"] = "Apply theme",
            ["Theme löschen"] = "Delete theme",
            ["Leistenhintergrund"] = "Bar background",
            ["Leistenfüllung"] = "Bar fill",
            ["Leisten"] = "bars",
            ["Leistenfarbe heller"] = "Bar color lighter",
            ["Leistenfarbe"] = "Bar color",
            ["Leistenfarbe dunkler"] = "Bar color darker",
            ["Andere Farbe"] = "Other color",
            ["Leuchtend"] = "Bright",
            ["Tiefe"] = "Depth",
            ["Glanz"] = "Sheen",
            ["Lauf"] = "Sweep",
            ["Gilt für"] = "Applies to",
            ["Alle Reiter"] = "All tabs",
            ["Reiter HUD"] = "HUD tab",
            ["Reiter Fenster"] = "Windows tab",
            ["Komponente"] = "Component",
            ["Ganze Komponente"] = "Whole component",
            ["Palette"] = "Palette",
            ["erbt"] = "inherits",
            ["eigene"] = "own",
            ["Teile"] = "parts",
            ["Signalfarben"] = "Signal colors",
            ["Fläche"] = "Surface",
            ["Vollfarbe"] = "Solid color",
            ["Verlauf"] = "Gradient",
            ["Wie oben"] = "As above",
            ["Wieder erben von: {0}"] = "Inherit again from: {0}",
            ["Erbt von: {0}. Geänderte Farben gelten hier und für alles darunter, bis eine tiefere Ebene sie wieder ändert."] = "Inherits from: {0}. Changed colors apply here and to everything below, until a deeper level changes them again.",
            ["Alle Farben dieses Reiters zurücksetzen"] = "Reset all colors of this tab",
            ["Alle Farben dieser Komponente und ihrer Teile erben wieder vom Reiter."] = "All colors of this component and its parts inherit from the tab again.",
            ["Kopfzeile"] = "Header",
            ["Inhalt"] = "Content",
            ["Liste"] = "List",
            ["Kommandoleisten"] = "Hotbars",
            ["Vitalleiste"] = "Vitals bar",
            ["Erfahrungsleiste"] = "Experience bar",
            ["Statuseffekte"] = "Status effects",
            ["Farben"] = "Colors",
            ["Farbverlauf"] = "Gradient",
            ["Farbverlauf statt Vollfarbe"] = "Gradient instead of solid color",
            ["Die Fläche bekommt einen Verlauf zwischen zwei Farben. Die Deckkraft bleibt wie eingestellt."] = "The surface gets a gradient between two colors. Opacity stays as set.",
            ["Vorlagen"] = "Presets",
            ["Richtung"] = "Direction",
            ["Senkrecht"] = "Vertical",
            ["Waagerecht"] = "Horizontal",
            ["Diagonal abwärts"] = "Diagonal down",
            ["Diagonal aufwärts"] = "Diagonal up",
            ["Von der Mitte"] = "From the center",
            ["Farbe Anfang"] = "Start color",
            ["Farbe Ende"] = "End color",
            ["Farbe innen"] = "Inner color",
            ["Farbe außen"] = "Outer color",
            ["Farben tauschen"] = "Swap colors",
            ["Übergang"] = "Transition",
            ["Wo die Mitte des Übergangs liegt."] = "Where the middle of the transition lies.",
            ["Deckkraft am Ende"] = "Opacity at the end",
            ["Unter 100 % läuft die Fläche zum Ende hin ins Durchsichtige aus."] = "Below 100 % the surface fades out towards the end.",
            ["Name der Vorlage"] = "Preset name",
            ["Als Vorlage speichern"] = "Save as preset",
            ["Rechtsklick: Vorlage löschen"] = "Right-click: delete preset",
            ["Eigene Vorlagen gelten für Simplify und Immersify. Löschen mit Rechtsklick auf die Vorlage."] = "Custom presets apply to Simplify and Immersify. Right-click a preset to delete it.",
            ["Übernimmt diesen Verlauf (an/aus, Vorlage, Farben) für alle Komponenten dieser Art."] = "Copies this gradient (on/off, preset, colors) to all components of this kind.",
            ["Auf alle HUD-Komponenten übertragen"] = "Apply to all HUD components",
            ["Auf alle Fenster übertragen"] = "Apply to all windows",
            ["eigener"] = "custom",
            ["Schema"] = "Scheme",
            ["Akzent"] = "Accent",
            ["Ausblenden"] = "Fade out",
            ["Vignette"] = "Vignette",
            ["Mitternacht"] = "Midnight",
            ["Dämmerung"] = "Dusk",
            ["Glut"] = "Ember",
            ["Eorzea"] = "Eorzea",
            ["Wald"] = "Forest",
            ["Ozean"] = "Ocean",
            ["Verlauf der Hintergrundfläche statt einer Farbe. Wirkt, wenn unter „Hintergrund und Rahmen“ die Fläche an ist."] = "Gradient for the background surface instead of one color. Takes effect when the surface is on under “Background and border”.",
            ["Fensterhintergrund als Verlauf statt einer Farbe. Die Deckkraft unter „Fenster“ gilt weiter."] = "Window background as a gradient instead of one color. The opacity under “Window” still applies.",
            ["Fensterhintergrund als Verlauf statt einer Farbe. Die Deckkraft unter „Größe“ gilt weiter."] = "Window background as a gradient instead of one color. The opacity under “Size” still applies.",
            ["Verlauf der Hintergrundfläche statt einer Farbe. Wirkt, wenn unter „Darstellung“ die Fläche an ist."] = "Gradient for the background surface instead of one color. Takes effect when the surface is on under “Appearance”.",
            ["Fensterhintergrund der Karte und der Auftragsleiste als Verlauf. Die Fenster-Deckkraft gilt weiter, im Vollbild bleibt der Hintergrund einfarbig."] = "Map window and quest sidebar background as a gradient. Window opacity still applies; in fullscreen the background stays solid.",
            ["Hintergrund der Minimap als Verlauf. Sichtbar, wo die Kartentextur endet oder durchscheint."] = "Minimap background as a gradient. Visible where the map texture ends or shows through.",
            ["Fläche der Kompassleiste als Verlauf statt einer Farbe."] = "Compass bar surface as a gradient instead of one color.",
            ["Alle Farben auf das Schema zurücksetzen"] = "Reset all colors to the scheme",
            ["Palette nicht verfügbar."] = "Palette not available.",
            ["Palette (gilt für Simplify und Immersify)"] = "Palette (applies to Simplify and Immersify)",
            ["Gilt für Simplify und Immersify. Farboptionen, die einen Palettenplatz nutzen, ändern sich mit."]
                = "Applies to Simplify and Immersify. Color options that use a palette slot change along.",
            ["Schema, Akzent und alle Palettenfarben gelten für Simplify und Immersify. Die ganze Palette bearbeitest du im Layout-Editor unter „Farben“."]
                = "Scheme, accent and all palette colors apply to Simplify and Immersify. Edit the whole palette in the layout editor under \"Colors\".",
            ["Ausklappen"] = "Expand",
            ["Einklappen (auch Doppelklick auf den Titel)"] = "Collapse (also double-click the title)",
            ["Menü: Rand ziehen = Größe ändern, Doppelklick auf den Titel = einklappen"] = "Menu: drag the edge = resize, double-click the title = collapse",
            ["Bedienung"] = "Controls",
            ["Deckkraft"] = "Opacity",
            ["Ausblenden"] = "Hide",
            ["Einblenden"] = "Show",
            ["Ziehen = Menü verschieben (an jeder freien Stelle), Doppelklick = automatisch platzieren"]
                = "Drag = move menu (from any empty spot), double-click = place automatically",
            ["Dieses Element lässt sich hier nicht ausblenden (Einstellungen des Plugins)."]
                = "This element can't be hidden here (see the plugin's settings).",
            ["Spielbild hinter dem Layout abdunkeln bzw. schwärzen. Elemente, Raster und dieses Menü bleiben sichtbar."]
                = "Darken or black out the game behind the layout. Elements, grid and this menu stay visible.",
            ["Ziehen = verschieben, Alt gedrückt = ohne Einrasten"] = "Drag = move, hold Alt = no snapping",
            ["Ränder und Ecken ziehen = skalieren, Doppelklick auf einen Griff = 100 %"] = "Drag edges and corners = scale, double-click a handle = 100 %",
            ["Strg+Klick oder Rahmen aufziehen = mehrere auswählen"] = "Ctrl+click or drag a frame = select several",
            ["Rechtsklick = sperren/entsperren"] = "Right-click = lock/unlock",
            ["Rechtsklick, Zahnrad oder Doppelklick = Einstellungen des Elements"] = "Right-click, gear or double-click = element settings",
            ["Umschalt+Rechtsklick = sperren/entsperren"] = "Shift+right-click = lock/unlock",
            ["Ziehen = verschieben, Strg+Klick = auswählen, Rechtsklick = Einstellungen, Umschalt+Rechtsklick = sperren, Alt = ohne Einrasten"] = "Drag = move, Ctrl+click = select, right-click = settings, Shift+right-click = lock, Alt = no snapping",
            ["Zahnrad oder Doppelklick = Einstellungen des Elements"] = "Gear or double-click = element settings",
            ["Esc = Einstellungen schließen, Auswahl aufheben, Editor beenden"] = "Esc = close settings, clear selection, close editor",
            ["Karte"] = "Map",
            ["Layout-Editor öffnen: Elemente von Simplify und Immersify verschieben, skalieren und einstellen"]
                = "Open layout editor: move, scale and configure elements of Simplify and Immersify",
            ["Im Layout-Editor anpassen"] = "Adjust in layout editor",
            ["Im Layout-Editor öffnen"] = "Open in layout editor",
            ["Elemente"] = "Elements",
            ["Standardeinstellungen dieses Elements wiederherstellen"] = "Restore this element's default settings",
            ["Alle Einstellungen dieses Elements werden auf den Standard gesetzt."] = "All settings of this element will be reset to their defaults.",
            ["Öffnet den Layout-Editor mit diesem Element: Position, Größe und alle Einstellungen dieses Elements."]
                = "Opens the layout editor with this element: position, size and all of this element's settings.",
            ["Erst aktivieren, dann im Layout-Editor anpassen."] = "Enable it first, then adjust it in the layout editor.",
            ["Im Layout-Editor anpassen: Position, Größe und diese Einstellungen direkt am Element"]
                = "Adjust in layout editor: position, size and these settings right at the element",
            ["Einstellungen"] = "Settings",
            ["Einstellungen schließen"] = "Close settings",
            ["Schließen"] = "Close",
            ["Raster anzeigen"] = "Show grid",
            ["Raster"] = "Grid",
            ["Einrasten"] = "Snap",
            ["An Bildschirmrändern, der Bildschirmmitte, anderen Elementen und am Raster. Alt gedrückt halten = frei verschieben."]
                = "To screen edges, the screen center, other elements and the grid. Hold Alt = move freely.",
            ["Rastergröße"] = "Grid size",
            ["Raster feiner"] = "Finer grid",
            ["Raster gröber"] = "Coarser grid",
            ["Verbunden:"] = "Connected:",
            ["Steuerung:"] = "Control:",
            ["Alle sperren"] = "Lock all",
            ["Alle entsperren"] = "Unlock all",
            ["Fertig"] = "Done",
            ["Blackout"] = "Blackout",
            ["Blackout-Deckkraft"] = "Blackout opacity",
            ["Spielbild hinter dem Layout abdunkeln bzw. schwärzen. Elemente, Raster und diese Leiste bleiben sichtbar. Deckkraft unter Allgemein → Layout."]
                = "Darken or black out the game behind the layout. Elements, grid and this bar stay visible. Opacity under General → Layout.",
            ["Spielbild hinter dem Layout abdunkeln bzw. schwärzen. Elemente, Raster und Werkzeugleiste bleiben sichtbar."]
                = "Darken or black out the game behind the layout. Elements, grid and toolbar stay visible.",
            ["Sperren"] = "Lock",
            ["Entsperren"] = "Unlock",
            ["(ausgeblendet)"] = "(hidden)",
            ["Ziehen = verschieben, Strg+Klick = auswählen, Rechtsklick = sperren, Alt = ohne Einrasten"] = "Drag = move, Ctrl+click = select, right-click = lock, Alt = no snapping",
            ["Ziehen = verschieben, Strg+Klick oder Rahmen ziehen = mehrere auswählen, Rechtsklick = sperren, Alt = ohne Einrasten, Esc = fertig"]
                = "Drag = move, Ctrl+click or drag a frame = select several, right-click = lock, Alt = no snapping, Esc = done",
            ["Keine verschiebbaren Elemente gefunden."] = "No movable elements found.",
            ["Ziehen = verschieben, Ränder/Ecken = skalieren, Strg+Klick oder Rahmen = mehrere auswählen, Rechtsklick = sperren, Alt = ohne Einrasten, Umschalt+Ziehen = Leiste verschieben, Esc = fertig"]
                = "Drag = move, edges/corners = scale, Ctrl+click or frame = select several, right-click = lock, Alt = no snapping, Shift+drag = move bar, Esc = done",
            ["Ziehen = skalieren (rastet an anderen Elementen ein), Doppelklick = 100 %, Alt = ohne Einrasten"]
                = "Drag = scale (snaps to other elements), double-click = 100 %, Alt = no snapping",
            ["Ziehen = Leiste verschieben (auch Umschalt+Ziehen auf der Leiste), Doppelklick = automatisch platzieren"]
                = "Drag = move bar (also Shift+drag on the bar), double-click = place automatically",
            ["Werkzeugleiste zurücksetzen"] = "Reset toolbar position",
            ["An Bildschirmrändern, der Bildschirmmitte, anderen Elementen und am Raster, auch beim Skalieren. Alt gedrückt halten = frei verschieben."]
                = "At screen edges, the screen center, other elements and the grid, also when scaling. Hold Alt = move freely.",
            ["Skalierung"] = "Scale",
            ["Größe des Elements. Auch im Layout-Editor an den Rändern und Ecken des Elements einstellbar."]
                = "Size of the element. Can also be adjusted in the layout editor at the element's edges and corners.",
            ["Kompassleiste"] = "Compass bar",

            // Seite zurücksetzen
            ["Standardeinstellungen dieser Seite wiederherstellen"] = "Restore this page's default settings",
            ["Standardeinstellungen zurücksetzen?"] = "Reset to default settings?",
            ["Alle Einstellungen der Seite „{0}“ werden auf den Standard zurückgesetzt. Andere Seiten bleiben unverändert."]
                = "All settings on the “{0}” page will be reset to their defaults. Other pages stay unchanged.",
            ["Zurücksetzen"] = "Reset",
            ["Abbrechen"] = "Cancel",

            // Erweitert / Verlauf
            ["Erweitert"] = "Advanced",
            ["Erweiterte Optionen"] = "Advanced options",
            ["Blendet zusätzliche Funktionen für Fortgeschrittene ein, z. B. den Änderungsverlauf."] = "Shows extra features for advanced users, e.g. the change history.",
            ["Änderungsverlauf"] = "Change history",
            ["Merkt sich jede Änderung der Einstellungen (bis zu 200) mit altem und neuem Wert. Auf der Seite „Verlauf“ lassen sich einzelne Änderungen rückgängig machen oder ein früherer Stand wiederherstellen."]
                = "Remembers every settings change (up to 200) with old and new value. On the “History” page you can undo single changes or restore an earlier state.",
            ["Verlauf"] = "History",
            ["Neueste Änderung oben. „Rückgängig“ setzt nur diese Änderung zurück, „Stand wiederherstellen“ macht alles danach rückgängig. Jede Rücknahme erscheint selbst wieder im Verlauf."]
                = "Newest change first. “Undo” reverts only this change, “Restore state” undoes everything after it. Every revert shows up in the history itself.",
            ["Noch keine Änderungen aufgezeichnet."] = "No changes recorded yet.",
            ["Verlauf leeren"] = "Clear history",
            ["Gesamten Verlauf löschen?"] = "Delete the entire history?",
            ["Löschen"] = "Delete",
            ["Rückgängig (nur diese Änderung)"] = "Undo (only this change)",
            ["Stand wiederherstellen (alles danach rückgängig)"] = "Restore state (undo everything after)",
            ["… und {0} weitere"] = "… and {0} more",
            ["{0} Einträge"] = "{0} entries",
            ["an"] = "on",
            ["aus"] = "off",
            ["Kombinierte Komponenten"] = "Combined components",
            ["Symbole links im Menü und im Panel = Seiten wechseln"] = "Icons on the left of the menu and the panel = switch pages",
            ["Pfeiltasten = Auswahl um 1 px verschieben, mit Umschalt um 10 px"] = "Arrow keys = move selection by 1 px, with Shift by 10 px",
        });
    }
}
