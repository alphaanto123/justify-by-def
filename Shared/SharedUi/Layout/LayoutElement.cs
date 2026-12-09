using System;
using System.Collections.Generic;
using System.Numerics;

namespace SharedUi.Layout;

/// <summary>
/// Ein verschiebbares Element eines Plugins (z. B. Minimap, Kompass, Kommandoleiste).
/// Das Plugin bleibt Besitzer: es liefert Rechteck und Sperre und speichert Positionen selbst.
/// </summary>
public sealed class LayoutElement
{
    /// <summary>Eindeutige Kennung, mit Plugin-Präfix, z. B. „mapify.minimap“.</summary>
    public required string Id { get; init; }

    /// <summary>Anzeigename (deutsch, wird über Loc übersetzt).</summary>
    public required string Label { get; init; }

    /// <summary>Linke obere Ecke und Größe in Bildschirmpixeln.</summary>
    public required Func<(Vector2 Pos, Vector2 Size)> GetRect { get; init; }

    /// <summary>Neue linke obere Ecke in Bildschirmpixeln. <c>final</c> = Ziehen beendet, jetzt speichern.</summary>
    public required Action<Vector2, bool> Move { get; init; }

    public Func<bool> IsLocked { get; init; } = () => false;
    public Action<bool> SetLocked { get; init; } = _ => { };

    /// <summary>Wird das Element gerade angezeigt (bzw. im Layout-Modus als Platzhalter)?</summary>
    public Func<bool> IsVisible { get; init; } = () => true;

    /// <summary>Element ein-/ausblenden (Schalter in der Komponentenliste des Layout-Editors). Ohne = Schalter gesperrt.</summary>
    public Action<bool>? SetVisible { get; init; }

    /// <summary>
    /// Aktuelle Skalierung (1 = 100 %). Ohne <see cref="GetScale"/> und <see cref="SetScale"/> ist das Element nicht skalierbar.
    /// Der Wert liegt in der Konfiguration des Plugins; ein Regler in den Einstellungen bindet dieselbe Eigenschaft und bleibt so synchron.
    /// </summary>
    public Func<float>? GetScale { get; init; }

    /// <summary>
    /// Neue Skalierung setzen. <c>final</c> = Ziehen beendet, jetzt speichern. <see cref="GetRect"/> muss sofort die neue Größe liefern
    /// (aus der Konfiguration berechnen, nicht aus dem letzten Frame). Die Position setzt der Layout-Modus gleich danach per <see cref="Move"/>.
    /// </summary>
    public Action<float, bool>? SetScale { get; init; }

    public float MinScale { get; init; } = 0.5f;
    public float MaxScale { get; init; } = 2.5f;

    /// <summary>
    /// ImGui-Fenstername (z. B. „###MapifyCompass“), wenn das Element ein eigenes Fenster ist. Damit legt der Blackout die Abdunkelung
    /// unter dieses Fenster statt die Fläche auszusparen, sodass man durch transparente Teile nichts dahinter sieht.
    /// </summary>
    public string? WindowName { get; init; }

    /// <summary>
    /// Element ohne eigenes Fenster, das in der ForegroundDrawList gezeichnet wird (z. B. Fadenkreuz): liegt ohnehin über allem,
    /// der Blackout spart es deshalb nicht aus (sonst sähe man durch das Loch die Fenster dahinter).
    /// </summary>
    public bool DrawnOnTop { get; init; }

    /// <summary>
    /// Wird über <see cref="LayoutHub.OnTopDrawList"/> gezeichnet: im Editor liegt es dann im Zeichenfenster des Plugins über dem
    /// Blackout, aber unter Menü und Panels (statt im Vordergrund über allem).
    /// </summary>
    public bool UsesCanvas { get; init; }

    /// <summary>
    /// Grund, warum sich das Element gerade nicht einschalten lässt (z. B. „In der kombinierten Leiste enthalten“), sonst null.
    /// Der Editor zeigt es dann gesperrt mit diesem Hinweis.
    /// </summary>
    public Func<string?>? BlockedBy { get; init; }

    /// <summary>
    /// Original-Addons des Spiels, die dieses Element ersetzt (z. B. „_NaviMap“ für die Minimap). Im Bereich „HUD“ führt der Editor
    /// das Element mit den gleichnamigen Original-Elementen (<see cref="NativeAddon"/>) zu einem Eintrag mit Anzeige
    /// Original / Plugin / Aus zusammen.
    /// </summary>
    public string[]? Replaces { get; init; }

    /// <summary>Dieses Element IST das Original-Addon mit diesem Namen (Simplify meldet die Spiel-Elemente so an).</summary>
    public string? NativeAddon { get; init; }

    /// <summary>
    /// Kann im Layout-Editor Beispieldaten zeigen (Schalter „Beispieldaten anzeigen“ im Panel). Das Plugin fragt beim
    /// Zeichnen <see cref="LayoutHub.ShowSample"/> ab und füllt das Element dann mit Beispielinhalten statt der echten (leeren) Daten.
    /// </summary>
    public bool HasSample { get; init; }

    /// <summary>Kombiniertes Element aus mehreren Teilen (z. B. Kombi-Leiste, „Ziel und Fokus“): eigener Abschnitt in der Editor-Liste.</summary>
    public bool Combined { get; init; }

    public bool Scalable => GetScale != null && SetScale != null;

    /// <summary>
    /// Bereich im Layout-Editor („Komponenten“ = HUD, auch die Original-Elemente, „Karte“, später z. B. „Inventar“). Die Werkzeugleiste schaltet zwischen
    /// den Bereichen um; angezeigt und bearbeitet werden nur die Elemente des aktiven Bereichs. Elemente, die nur im Editor zu sehen
    /// sein sollen (z. B. die große Karte), fragen <see cref="LayoutHub.CurrentArea"/> ab.
    /// </summary>
    public string Area { get; init; } = LayoutHub.DefaultArea;

    /// <summary>
    /// Einstellungen dieses Elements für das Seitenpanel im Layout-Modus (Zahnrad am Element, Doppelklick oder
    /// <see cref="LayoutHub.ConfigureButton"/>). Zeichnet das besitzende Plugin selbst; speichern ebenfalls selbst.
    /// </summary>
    public Action? DrawSettings { get; init; }

    /// <summary>Einstellungen dieses Elements auf Standard setzen (Knopf im Panel, mit Rückfrage). Speichern macht der Aufrufer selbst.</summary>
    public Action? ResetSettings { get; init; }
}

/// <summary>Einstellungen des Layout-Modus; liegt in der Konfiguration jedes Plugins.</summary>
[Serializable]
public sealed class LayoutSettings
{
    public bool ShowGrid { get; set; } = true;
    public int GridSize { get; set; } = 16;
    public bool Snap { get; set; } = true;

    /// <summary>Abstand beim Andocken an andere Elemente (px, 0 = bündig).</summary>
    public int SnapGap { get; set; } = 4;

    /// <summary>Spielbild im Layout-Modus schwärzen.</summary>
    public bool Blackout { get; set; } = false;

    /// <summary>Deckkraft des Blackouts (0,1–1).</summary>
    public float BlackoutAlpha { get; set; } = 1f;

    /// <summary>Werkzeugleiste vom Nutzer verschoben? Dann steht sie an <see cref="ToolbarX"/>/<see cref="ToolbarY"/> und weicht nicht mehr aus.</summary>
    public bool ToolbarMoved { get; set; } = false;

    /// <summary>Position der Werkzeugleiste relativ zum Bildschirm (0–1, linke obere Ecke).</summary>
    public float ToolbarX { get; set; } = 0.5f;
    public float ToolbarY { get; set; } = 0.02f;

    /// <summary>Akkordeon „Einstellungen“ im Editor-Menü aufgeklappt.</summary>
    public bool MenuSettingsOpen { get; set; } = true;

    /// <summary>Akkordeon „Bedienung“ im Editor-Menü aufgeklappt.</summary>
    public bool MenuHelpOpen { get; set; } = false;

    /// <summary>Akkordeon „Farben“ im Editor-Menü aufgeklappt.</summary>
    public bool MenuColorsOpen { get; set; } = false;

    /// <summary>Akkordeon „Schriften“ im Editor-Menü aufgeklappt.</summary>
    public bool MenuFontsOpen { get; set; } = false;

    /// <summary>Akkordeon „Größe“ im Editor-Menü aufgeklappt.</summary>
    public bool MenuSizeOpen { get; set; } = false;

    /// <summary>Gewählte Seite der Seitenleiste im Editor-Menü („list“, „settings“, „colors“, „size“, „fonts“, „help“).</summary>
    public string MenuSection { get; set; } = "list";

    /// <summary>Größe des Editor-Menüs (px bei 100 % Skalierung; 0 = Standard).</summary>
    public float MenuW { get; set; } = 0f;
    public float MenuH { get; set; } = 0f;

    /// <summary>Größe der Einstellungs-Panels der Komponenten (px bei 100 %; 0 = automatisch). Gilt für alle Panels des Plugins.</summary>
    public float PanelW { get; set; } = 0f;
    public float PanelH { get; set; } = 0f;

    /// <summary>Im Layout-Editor per Auge ausgeblendete Elemente („Plugin|Id“); nur im Editor, danach erscheint wieder alles.</summary>
    public List<string> EditorHidden { get; set; } = new();

    /// <summary>Elemente mit Beispieldaten im Editor („Plugin|Id“, „*“ = alle), vom Leiter per IPC verteilt.</summary>
    public List<string> EditorSamples { get; set; } = new();

    /// <summary>Editor-Menü eingeklappt (nur Kopfzeile).</summary>
    public bool MenuCollapsed { get; set; } = false;
}

/// <summary>Element wie es über IPC ausgetauscht wird (nur einfache Typen).</summary>
public sealed class LayoutElementInfo
{
    public string Id { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string Label { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float W { get; set; }
    public float H { get; set; }
    public bool Locked { get; set; }
    public bool Visible { get; set; }
    public bool Scalable { get; set; }
    public float Scale { get; set; } = 1f;
    public float MinScale { get; set; } = 0.5f;
    public float MaxScale { get; set; } = 2.5f;
    public string? WindowName { get; set; }
    public bool HasSettings { get; set; }
    public bool CanHide { get; set; }
    public bool OnTop { get; set; }
    public string? Area { get; set; }
    public string? Blocked { get; set; }
    public string[]? Replaces { get; set; }
    public string? Native { get; set; }
    public bool HasSample { get; set; }
    public bool Combined { get; set; }

    public Vector2 Pos => new(X, Y);
    public Vector2 Size => new(W, H);
}

/// <summary>Knopf im Editor-Menü (siehe <see cref="LayoutHub.AddAction"/>), per IPC als JSON übertragen.</summary>
public sealed class LayoutAction
{
    public string Id { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string Area { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Tooltip { get; set; }
}
