using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Newtonsoft.Json;

namespace Simplify.Hud.Game;

/// <summary>Was mit einem Original-Element des Spiels passiert.</summary>
public enum ElementMode
{
    /// <summary>Original des Spiels bleibt, Simplify zeigt nichts.</summary>
    Original,
    /// <summary>Simplify ersetzt das Original.</summary>
    Simplify,
    /// <summary>Original ausgeblendet, kein Ersatz („deaktiviert“).</summary>
    Hidden,
}

/// <summary>An welcher Seite eines anderen Elements ein Element angeheftet ist.</summary>
public enum DockSide
{
    Top,
    Bottom,
    Left,
    Right,
}

public enum DockAlign
{
    Start,
    Center,
    End,
}

/// <summary>Anheften an ein anderes Simplify-Element: das Element bewegt sich mit und kann dessen Breite bzw. Höhe übernehmen.</summary>
[Serializable]
public class DockSettings
{
    /// <summary>Layout-Id des Gastgebers (z. B. „simplify.combined“), leer = frei positioniert.</summary>
    public string? Host { get; set; }
    public DockSide Side { get; set; } = DockSide.Top;
    public DockAlign Align { get; set; } = DockAlign.Center;
    public float Gap { get; set; } = 4f;
    /// <summary>Oben/unten: Breite des Gastgebers übernehmen; links/rechts: Höhe.</summary>
    public bool MatchSize { get; set; } = true;

    [JsonIgnore] public bool Active => !string.IsNullOrEmpty(Host);
}

/// <summary>Gemeinsame Einstellungen aller Spiel-UI-Elemente.</summary>
[Serializable]
public class ElementSettings
{
    public ElementMode Mode { get; set; } = ElementMode.Original;
    public DockSettings Dock { get; set; } = new();
}

/// <summary>Fortschrittsbalken (Wirken, Teleport, Reittier …).</summary>
[Serializable]
public class CastBarSettings : ElementSettings
{
    public float Width { get; set; } = 300f;
    public float Height { get; set; } = 14f;
    public bool ShowIcon { get; set; } = true;
    public bool ShowName { get; set; } = true;
    public bool ShowTime { get; set; } = true;
    /// <summary>Im Layout-Editor und zum Ausrichten: Balken auch ohne Wirken als leere Fläche zeigen.</summary>
    public bool AlwaysShow { get; set; }
    public Vector4 Color { get; set; } = new(0.95f, 0.78f, 0.35f, 1f);
    public string? ColorSlot { get; set; } = ColorPalette.Gold;
    public TextStyle TextName { get; set; } = new() { StyleSlot = FontPalette.Text };
    public TextStyle TextTime { get; set; } = new() { StyleSlot = FontPalette.Number };
}

/// <summary>Zielinfo und Fokusziel.</summary>
[Serializable]
public class TargetSettings : ElementSettings
{
    public float Width { get; set; } = 320f;
    public float BarHeight { get; set; } = 16f;
    public bool ShowLevel { get; set; } = true;
    public bool ShowDistance { get; set; } = true;
    public bool ShowCast { get; set; } = true;
    public bool ShowTargetOfTarget { get; set; } = true;
    public bool ShowStatus { get; set; } = true;
    /// <summary>Nur eigene Statuseffekte am Ziel.</summary>
    public bool OwnStatusOnly { get; set; }
    public float StatusIconSize { get; set; } = 26f;
    public int MaxStatus { get; set; } = 15;
    public ValueText HpText { get; set; } = ValueText.ValueAndPercent;
    public Vector4 ColorEnemy { get; set; } = new(0.90f, 0.36f, 0.33f, 1f);
    public string? ColorEnemySlot { get; set; } = ColorPalette.Negative;
    public Vector4 ColorFriend { get; set; } = new(0.40f, 0.82f, 0.45f, 1f);
    public string? ColorFriendSlot { get; set; } = ColorPalette.Positive;
    public Vector4 ColorNeutral { get; set; } = new(0.95f, 0.80f, 0.40f, 1f);
    public string? ColorNeutralSlot { get; set; } = ColorPalette.Warning;
    public Vector4 ColorCast { get; set; } = new(0.95f, 0.78f, 0.35f, 1f);
    public string? ColorCastSlot { get; set; } = ColorPalette.Gold;
    public TextStyle TextName { get; set; } = new() { StyleSlot = FontPalette.Title };
    public TextStyle TextValue { get; set; } = new() { StyleSlot = FontPalette.Number };
    public TextStyle TextSmall { get; set; } = new() { StyleSlot = FontPalette.Small };
}

/// <summary>Gruppenliste.</summary>
[Serializable]
public class PartySettings : ElementSettings
{
    public float Width { get; set; } = 230f;
    public float RowHeight { get; set; } = 36f;
    public float Spacing { get; set; } = 4f;
    public bool ShowJobIcon { get; set; } = true;
    public bool ShowResource { get; set; } = true;
    public bool ShowCast { get; set; } = true;
    public bool ShowStatus { get; set; } = true;
    public int MaxStatus { get; set; } = 6;
    /// <summary>Alleine: sich selbst als einziges Mitglied zeigen.</summary>
    public bool ShowWhenSolo { get; set; }
    /// <summary>Linksklick wählt das Mitglied als Ziel, Rechtsklick öffnet das Menü des Spiels.</summary>
    public bool Clickable { get; set; } = true;
    public bool HighlightTarget { get; set; } = true;
    public Vector4 ColorHp { get; set; } = new(0.40f, 0.82f, 0.45f, 1f);
    public string? ColorHpSlot { get; set; } = ColorPalette.Positive;
    public Vector4 ColorMp { get; set; } = new(0.36f, 0.62f, 0.98f, 1f);
    public string? ColorMpSlot { get; set; } = ColorPalette.Info;
    public TextStyle TextName { get; set; } = new() { StyleSlot = FontPalette.Text };
    public TextStyle TextValue { get; set; } = new() { StyleSlot = FontPalette.Small };
}

/// <summary>Feindliste.</summary>
[Serializable]
public class EnemySettings : ElementSettings
{
    public float Width { get; set; } = 220f;
    public float RowHeight { get; set; } = 24f;
    public float Spacing { get; set; } = 3f;
    public int MaxRows { get; set; } = 8;
    public bool ShowEnmity { get; set; } = true;
    public bool ShowCast { get; set; } = true;
    public bool Clickable { get; set; } = true;
    public Vector4 ColorHp { get; set; } = new(0.90f, 0.36f, 0.33f, 1f);
    public string? ColorHpSlot { get; set; } = ColorPalette.Negative;
    public TextStyle TextName { get; set; } = new() { StyleSlot = FontPalette.Small };
}

/// <summary>Anordnung der beiden Teile einer Kombi-Komponente (Gruppe + Feinde, Ziel + Fokus).</summary>
public enum ComboArrange
{
    /// <summary>Zwei Spalten nebeneinander.</summary>
    Columns,
    /// <summary>Untereinander.</summary>
    Rows,
}

/// <summary>
/// Kombi-Komponente aus zwei Spiel-UI-Elementen. Die Teile zeichnen sich mit IHREN Einstellungen
/// (geteilte Komponenten: eine Einstellung überall); hier steht nur, wie sie angeordnet werden.
/// </summary>
[Serializable]
public class ComboSettings : ElementSettings
{
    public ComboArrange Arrange { get; set; } = ComboArrange.Columns;
    /// <summary>Gesamtbreite (px bei 100 %).</summary>
    public float Width { get; set; } = 560f;
    /// <summary>Abstand zwischen den Teilen (px bei 100 %).</summary>
    public float Gap { get; set; } = 12f;
    /// <summary>Anteil des ersten Teils (Gruppenliste bzw. Zielinfo) an der Breite, wenn beide da sind.</summary>
    public float Split { get; set; } = 0.6f;
    /// <summary>Zweiten Teil zuerst (links bzw. oben).</summary>
    public bool Swap { get; set; }
    /// <summary>Ist nur ein Teil da, nimmt er den ganzen Platz ein (dynamische Spalten).</summary>
    public bool Dynamic { get; set; } = true;
}

/// <summary>Kleine Anzeigen (Gil, Inventarplätze).</summary>
[Serializable]
public class ChipSettings : ElementSettings
{
    public bool ShowIcon { get; set; } = true;
    public NumberFormat Format { get; set; } = NumberFormat.Full;
    public TextStyle Text { get; set; } = new() { StyleSlot = FontPalette.Number };
    /// <summary>Einheitliche Höhe an allen Orten (px bei 100 %, × Skalierung des Ortes), siehe SharedChips.</summary>
    public float Size { get; set; } = 18f;
}

/// <summary>Hauptmenü (Leiste mit Charakter, Inventar, Logbuch …), optional mit Gil und Inventarbelegung.</summary>
[Serializable]
public class MainMenuSettings : ElementSettings
{
    public float ButtonSize { get; set; } = 34f;
    public float Spacing { get; set; } = 4f;
    public bool Vertical { get; set; }
    /// <summary>Kombi-Variante: Gil vor den Knöpfen (blendet auch die Original-Gil-Anzeige aus).</summary>
    public bool ShowGil { get; set; }
    /// <summary>Kombi-Variante: belegte Inventarplätze vor den Knöpfen (blendet auch das Original-Inventarschema aus).</summary>
    public bool ShowInventory { get; set; }
    /// <summary>Gil und Inventarbelegung in einer eigenen Zeile über den Knöpfen statt davor.</summary>
    public bool InfoRowAbove { get; set; }
    /// <summary>Zusätzlich direkt angezeigte Befehle (MainCommand-Ids) hinter den Kategorien.</summary>
    public List<uint> Pinned { get; set; } = new();
    public bool ShowCategories { get; set; } = true;
    /// <summary>Kategorie-Knöpfe (und Spieltasten der Befehle) öffnen je Kategorie ein Sammelfenster mit Seitenleiste.</summary>
    public bool CategoryWindows { get; set; }
    /// <summary>Tastenkürzel an den Knöpfen anzeigen (Spieltaste des Befehls bzw. eigenes Simplify-Kürzel).</summary>
    public bool ShowKeys { get; set; }
    /// <summary>Knopf „Simplify“ am Ende der Leiste (öffnet die Simplify-Einstellungen).</summary>
    public bool ShowSimplify { get; set; } = true;
    /// <summary>Zuletzt gewählter Befehl je Kategorie-Fenster (Kategorie-Id → MainCommand-Id).</summary>
    public Dictionary<uint, uint> CategoryTabs { get; set; } = new();
    /// <summary>Seitenleiste der Hauptmenü-Fenster ausgeklappt (Namen) statt nur Symbole; Standard eingeklappt.</summary>
    public bool CategoryNavExpanded { get; set; }
    /// <summary>Reiter „Überblick“ je Kategorie: bis zu zwei Befehle nebeneinander (fehlt = Standard Charakter + Inventar).</summary>
    public Dictionary<uint, List<uint>> CategoryOverview { get; set; } = new();
    public TextStyle TextMenu { get; set; } = new() { StyleSlot = FontPalette.Text };
}

/// <summary>Alle Spiel-UI-Elemente, die Simplify zusätzlich ersetzen oder ausblenden kann.</summary>
[Serializable]
public class GameUiSettings
{
    public CastBarSettings CastBar { get; set; } = new();
    public TargetSettings Target { get; set; } = new();
    public TargetSettings Focus { get; set; } = new() { Width = 220f, BarHeight = 12f, ShowStatus = false, ShowTargetOfTarget = false, HpText = ValueText.Percent };
    public PartySettings Party { get; set; } = new();
    public EnemySettings Enemies { get; set; } = new();
    /// <summary>Kombi-Komponente Gruppenliste + Feindliste.</summary>
    public ComboSettings PartyEnemies { get; set; } = new();
    /// <summary>Kombi-Komponente Zielinfo + Fokusziel.</summary>
    public ComboSettings TargetFocus { get; set; } = new() { Width = 560f, Split = 0.6f };
    public ChipSettings Money { get; set; } = new();
    public ChipSettings Inventory { get; set; } = new();
    public MainMenuSettings MainMenu { get; set; } = new();
    /// <summary>Simplify-Chat (ersetzt das Chatfenster).</summary>
    public Chat.ChatSettings Chat { get; set; } = new();
    /// <summary>Nur ausblenden (ohne Ersatz): Schlüssel aus <see cref="GameUi.HideOnly"/>.</summary>
    public HashSet<string> HideOnly { get; set; } = new();
}
