using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;
using Simplify.Hud;

namespace Simplify;

/// <summary>Was in den Leisten als Text steht.</summary>
public enum ValueText
{
    None,
    Value,
    Percent,
    ValueAndPercent,
}

/// <summary>Anordnung der eigenständigen Vitalleisten.</summary>
public enum VitalsLayout
{
    Stacked,
    SideBySide,
}

/// <summary>Form der Kommandoleisten.</summary>
public enum HotbarForm
{
    /// <summary>Jede Leiste ist ein eigenes Element, Spalten frei wählbar.</summary>
    Classic,
    /// <summary>Hauptelement aus Kommandoleiste(n) mit eingebauter Vital- und Erfahrungsleiste; weitere Leisten wie klassisch.</summary>
    Combined,
}

/// <summary>Ausrichtung eines Textes in einer Leiste.</summary>
/// <summary>Wo ein Statuseffekt-Bereich am kombinierten Element liegt.</summary>
public enum StatusArea
{
    Off,
    Left,
    Right,
    Top,
    /// <summary>Unter dem Element.</summary>
    Bottom,
}

public enum TextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>Position und Sperre eines verschiebbaren Elements.</summary>
[Serializable]
public class LayoutEntry
{
    /// <summary>Linke obere Ecke des Inhalts in Bildschirmpixeln; NaN = Standardposition.</summary>
    public Vector2 Position { get; set; } = new(float.NaN, float.NaN);
    public bool Locked { get; set; }
    /// <summary>Skalierung des Elements (1 = 100 %), im Layout-Editor oder in den Einstellungen.</summary>
    public float Scale { get; set; } = 1f;
    /// <summary>Größe einzelner Teile relativ zum Element (z. B. „bars“, „vitals“, „header“), fehlt = 100 %. Siehe SharedUi.SizeScopes.</summary>
    public Dictionary<string, float> PartScales { get; set; } = new();
    /// <summary>Hintergrund, Rand, Ecken und Innenabstand des Elements.</summary>
    public Hud.PanelStyle Look { get; set; } = new();

    /// <summary>Farbebene der Komponente (null = erbt vom Reiter), Akkordeon „Farben“.</summary>
    public SharedUi.ScopeColors? Colors { get; set; }

    /// <summary>Farbebenen der Teil-Elemente (Teil-Id → Farben), erben von der Komponente.</summary>
    public Dictionary<string, SharedUi.ScopeColors>? PartColors { get; set; }
    /// <summary>0 = Konfiguration von vor 0.1.14 (Look noch nicht übernommen).</summary>
    public int LookVersion { get; set; }
    /// <summary>Nur Kommandoleisten und kombiniertes Element: Felder und Aufleuchten (null = noch aus den alten gemeinsamen Werten übernehmen).</summary>
    public Hud.SlotLook? Slots { get; set; }
}

/// <summary>Einstellungen einer Kommandoleiste (1–10).</summary>
[Serializable]
public class BarConfig
{
    public bool Enabled { get; set; }
    /// <summary>Spalten: 12, 6, 4, 3, 2 oder 1 (Zeilen = 12 / Spalten).</summary>
    public int Columns { get; set; } = 12;
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Hauptschalter für alle Simplify-Anzeigen.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Ausblenden in Zwischensequenzen und im Gruppenposen-Modus.</summary>
    public bool HideInCutscenes { get; set; } = true;

    // ---- Layout (verschoben wird im gemeinsamen Layout-Editor aus SharedUi) ----
    /// <summary>Position und Sperre je Element (Schlüssel = Element-Id).</summary>
    public Dictionary<string, LayoutEntry> Layout { get; set; } = new();
    /// <summary>Raster und Einrasten des gemeinsamen Layout-Editors (SharedUi.Layout).</summary>
    public SharedUi.Layout.LayoutSettings LayoutSettings { get; set; } = new();

    // ---- Auftragsliste (Hud/QuestListSettings.cs) ----
    public Hud.QuestListSettings Quests { get; set; } = new();

    // ---- Journal (Hud/Journal) ----
    public Hud.Journal.JournalSettings Journal { get; set; } = new();

    // ---- Ersetzte Spielfenster (Hud/GameWindows): Größe, Deckkraft, Original ersetzen je Element-Id ----
    public Dictionary<string, Hud.GameWindows.GameWindowSettings> GameWindows { get; set; } = new();

    // ---- Charakter, Inventar, Arsenal, Vermögen, Schlüsselgegenstände (Hud/Character) ----
    public Hud.Character.CharacterSettings Character { get; set; } = new();

    // ---- Übrige Spielmenüs (Hud/Menus): Kommandoliste, Sammlung, Erfolge ----
    public Hud.Menus.MenuSettings Menus { get; set; } = new();

    /// <summary>Eigene Tastenkürzel (Seite „Tastenkürzel“): Aktions-Id → Belegung.</summary>
    public Dictionary<string, Hud.Hotkeys.HotkeyBinding> Hotkeys { get; set; } = new();

    // ---- Weitere Spiel-UI (Hud/Game: Fortschrittsbalken, Zielinfo, Gruppenliste …) ----
    public Hud.Game.GameUiSettings GameUi { get; set; } = new();

    // ---- Karte, Minimap, Kompass, Auftragsliste (früher Plugin „Mapify“, Ordner Mapify\) ----
    public Mapify.Configuration Map { get; set; } = new();
    /// <summary>Mapify.json wurde einmalig übernommen (bzw. es gab keine).</summary>
    public bool MapImported { get; set; }

    // ---- Vitalleiste als Kreis (Hud/VitalRing.cs) ----
    public Hud.VitalRingSettings Ring { get; set; } = new();

    // ---- Kommandoleisten ----
    public bool HotbarsEnabled { get; set; } = true;
    public HotbarForm HotbarForm { get; set; } = HotbarForm.Combined;
    public List<BarConfig> Bars { get; set; } = new();
    /// <summary>Wie viele Leisten (ab Leiste 1) im kombinierten Element stecken.</summary>
    public int CombinedRows { get; set; } = 2;
    public bool CombinedVitals { get; set; } = true;
    public bool CombinedExp { get; set; } = true;
    /// <summary>Erfahrungsleiste im kombinierten Element oben statt unten.</summary>
    public bool CombinedExpTop { get; set; } = false;
    public bool CombinedLimitBreak { get; set; } = true;
    public bool CombinedPanel { get; set; } = true;
    /// <summary>Gil unter der Erfahrungsleiste im kombinierten Element (blendet die Original-Gil-Anzeige aus).</summary>
    public bool CombinedGil { get; set; } = false;

    // Statuseffekte am kombinierten Element
    public bool CombinedStatus { get; set; } = false;
    public StatusArea StatusBuffArea { get; set; } = StatusArea.Left;
    public StatusArea StatusDebuffArea { get; set; } = StatusArea.Right;
    public StatusArea StatusOtherArea { get; set; } = StatusArea.Top;
    /// <summary>Höhe eines Statussymbols in Pixeln (Breite = ¾).</summary>
    public float StatusIconSize { get; set; } = 30f;
    public int StatusSideColumns { get; set; } = 4;
    public int StatusTopRows { get; set; } = 1;
    public bool StatusShowTimer { get; set; } = true;
    public bool StatusShowPlaceholder { get; set; } = false;
    public bool HideNativeStatus { get; set; } = true;
    /// <summary>Anordnung der Symbole je Statusbereich (links, rechts, oben).</summary>
    public StatusFlow StatusLeftFlow { get; set; } = new();
    public StatusFlow StatusRightFlow { get; set; } = new();
    public StatusFlow StatusTopFlow { get; set; } = new();
    public StatusFlow StatusBottomFlow { get; set; } = new();
    public int StatusBottomRows { get; set; } = 1;
    public float SlotSize { get; set; } = 40f;
    public float SlotSpacing { get; set; } = 4f;
    public float SlotRounding { get; set; } = 0.2f;
    public bool ShowEmptySlots { get; set; } = true;
    public bool ShowProcGlow { get; set; } = true;
    public bool DimUnusable { get; set; } = true;
    /// <summary>Feld leuchtet beim Drücken seiner Taste oder beim Klick kurz auf.</summary>
    public bool FlashEnabled { get; set; } = true;
    public FlashStyle FlashStyle { get; set; } = FlashStyle.Flash;
    /// <summary>Dauer des Aufleuchtens in Sekunden.</summary>
    public float FlashDuration { get; set; } = 0.25f;
    /// <summary>0..1</summary>
    public float FlashStrength { get; set; } = 0.8f;
    /// <summary>W = 0 bedeutet „Akzentfarbe“.</summary>
    public Vector4 FlashColor { get; set; } = Vector4.Zero;
    public string? FlashColorSlot { get; set; }
    /// <summary>Solange die Taste gehalten wird, leuchtet das Feld weiter.</summary>
    public bool FlashWhileHeld { get; set; }
    /// <summary>Immersify: Taste für Sprint per Doppeltipp am Sprint-Feld anzeigen.</summary>
    public bool ShowImmersifySprintKey { get; set; } = true;
    public bool HideNativeHotbars { get; set; } = true;
    /// <summary>Im HUD-Layout des Spiels auch die Rahmen von Leisten verbergen, die im Spiel ausgeschaltet sind.</summary>
    public bool HudLayoutHideInactive { get; set; } = true;

    /// <summary>Nicht ersetzte Spiel-Elemente im Layout-Editor verschieben/skalieren (Bereich „HUD“).</summary>
    public bool NativeLayoutEnabled { get; set; } = true;

    /// <summary>Spieleigenes HUD-Layout öffnet stattdessen den Layout-Editor (nur wenn alle Spiel-Elemente erkannt sind).</summary>
    public bool HudLayoutUseEditor { get; set; } = true;

    /// <summary>Im Layout-Editor ausgeschaltete Original-Elemente (Addon-Namen), die Simplify ausblendet, ohne sie zu ersetzen.</summary>
    public List<string> NativeHidden { get; set; } = new();

    // ---- Layouts (Seite „Allgemein“, Hud/LayoutPresets) ----
    /// <summary>Eigene, gespeicherte Layouts.</summary>
    public List<Hud.SavedLayout> SavedLayouts { get; set; } = new();
    /// <summary>Zuletzt angewendetes Layout („preset:…“ oder „own:…“).</summary>
    public string? ActiveLayout { get; set; }
    /// <summary>Stand vor dem letzten Anwenden (Knopf „Rückgängig“).</summary>
    public Hud.SavedLayout? LayoutUndo { get; set; }

    /// <summary>
    /// Von Simplify gespeicherte Positionen nativer Elemente (Pixel + geschriebener HUD-Layout-Eintrag). Das Spiel setzt sie beim
    /// Schließen seines HUD-Layouts ohne Speichern auf die Grundposition zurück; Simplify stellt sie danach wieder her.
    /// </summary>
    public Dictionary<string, NativePos> NativePositions { get; set; } = new();

    // ---- Vitalleisten (eigenständig) ----
    public bool VitalsEnabled { get; set; } = true;
    public bool HideNativeVitals { get; set; } = true;
    public bool HideNativeLimitBreak { get; set; } = true;
    public VitalsLayout VitalsLayout { get; set; } = VitalsLayout.Stacked;
    public float VitalsWidth { get; set; } = 340f;
    public float VitalsBarHeight { get; set; } = 18f;
    public float VitalsSpacing { get; set; } = 5f;
    public float VitalsRounding { get; set; } = 0.5f;
    public float VitalsBackgroundAlpha { get; set; } = 0.55f;
    public ValueText VitalsText { get; set; } = ValueText.ValueAndPercent;
    public bool VitalsShowShield { get; set; } = true;
    public bool VitalsDamageTrail { get; set; } = true;
    public bool VitalsGloss { get; set; } = true;
    public bool VitalsShowLimitBreak { get; set; } = true;
    public bool VitalsLimitBreakAlways { get; set; }
    /// <summary>Zweite Leiste (MP, bei Sammlern SP, bei Handwerkern HP) anzeigen.</summary>
    public bool VitalsShowResource { get; set; } = true;

    // ---- Erfahrungsleiste („Routineleiste“) ----
    public bool ExpEnabled { get; set; } = true;
    public bool HideNativeExp { get; set; } = true;
    public float ExpWidth { get; set; } = 420f;
    public float ExpHeight { get; set; } = 10f;
    public bool ExpShowRested { get; set; } = true;

    // ---- Texte (Seite „Text“) ----
    public SharedUi.TextStyle TextVitalsLabel { get; set; } = new() { Color = new Vector4(1f, 1f, 1f, 0.85f) };
    public SharedUi.TextStyle TextVitalsValue { get; set; } = new();
    public SharedUi.NumberFormat VitalsNumberFormat { get; set; } = SharedUi.NumberFormat.Full;
    public TextAlign VitalsValueAlign { get; set; } = TextAlign.Right;
    public SharedUi.TextStyle TextExpLevel { get; set; } = new() { Color = new Vector4(1f, 1f, 1f, 0.9f) };
    public SharedUi.TextStyle TextExpValue { get; set; } = new();
    public SharedUi.NumberFormat ExpNumberFormat { get; set; } = SharedUi.NumberFormat.Full;
    public SharedUi.TextStyle TextCooldown { get; set; } = new() { Color = Vector4.One };
    public SharedUi.TextStyle TextKeybind { get; set; } = new() { Color = new Vector4(1f, 1f, 1f, 0.9f) };
    public SharedUi.TextStyle TextCharges { get; set; } = new() { Color = Vector4.One };
    public SharedUi.TextStyle TextStatusTimer { get; set; } = new() { Color = Vector4.One, Effect = SharedUi.TextEffect.Outline };

    // ---- Farben ----
    public Vector4 ColorHp { get; set; } = new(0.40f, 0.82f, 0.45f, 1f);
    public string? ColorHpSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorHpResolved => SharedUi.ColorPalette.Resolve(ColorHpSlot, ColorHp);
    public Vector4 ColorHpLow { get; set; } = new(0.92f, 0.32f, 0.30f, 1f);
    public string? ColorHpLowSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorHpLowResolved => SharedUi.ColorPalette.Resolve(ColorHpLowSlot, ColorHpLow);
    public float HpLowThreshold { get; set; } = 0.3f;
    public Vector4 ColorShield { get; set; } = new(1f, 0.86f, 0.40f, 0.85f);
    public string? ColorShieldSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorShieldResolved => SharedUi.ColorPalette.Resolve(ColorShieldSlot, ColorShield);
    public Vector4 ColorMp { get; set; } = new(0.36f, 0.62f, 0.98f, 1f);
    public string? ColorMpSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorMpResolved => SharedUi.ColorPalette.Resolve(ColorMpSlot, ColorMp);
    public Vector4 ColorGp { get; set; } = new(0.40f, 0.78f, 0.86f, 1f);
    public string? ColorGpSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorGpResolved => SharedUi.ColorPalette.Resolve(ColorGpSlot, ColorGp);
    public Vector4 ColorCp { get; set; } = new(0.78f, 0.56f, 0.95f, 1f);
    public string? ColorCpSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorCpResolved => SharedUi.ColorPalette.Resolve(ColorCpSlot, ColorCp);
    public Vector4 ColorLimitBreak { get; set; } = new(0.36f, 0.70f, 1f, 1f);
    public string? ColorLimitBreakSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorLimitBreakResolved => SharedUi.ColorPalette.Resolve(ColorLimitBreakSlot, ColorLimitBreak);
    public Vector4 ColorTrail { get; set; } = new(1f, 0.95f, 0.85f, 0.75f);
    public string? ColorTrailSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorTrailResolved => SharedUi.ColorPalette.Resolve(ColorTrailSlot, ColorTrail);
    public Vector4 ColorExp { get; set; } = new(0.95f, 0.75f, 0.30f, 1f);
    public string? ColorExpSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorExpResolved => SharedUi.ColorPalette.Resolve(ColorExpSlot, ColorExp);
    public Vector4 ColorRested { get; set; } = new(0.55f, 0.45f, 0.95f, 0.6f);
    public string? ColorRestedSlot { get; set; }
    [Newtonsoft.Json.JsonIgnore] public Vector4 ColorRestedResolved => SharedUi.ColorPalette.Resolve(ColorRestedSlot, ColorRested);

    // ---- Design (gemeinsam mit Mapify, siehe SharedUi) ----
    public SharedUi.UiThemePreset UiTheme { get; set; } = SharedUi.UiThemePreset.Graphit;
    /// <summary>Akzentfarbe der Fenster; W = 0 bedeutet „Farbe des Schemas“.</summary>
    public Vector4 UiAccent { get; set; } = Vector4.Zero;

    // ---- Sprache der Oberfläche (SharedUi.Loc) ----
    public SharedUi.UiLanguage Language { get; set; } = SharedUi.UiLanguage.Auto;

    /// <summary>Fehlende Einträge ergänzen (neue Konfiguration oder ältere Datei).</summary>
    public void Normalize()
    {
        while (Bars.Count < 10) Bars.Add(new BarConfig { Enabled = Bars.Count < 2 });
        if (Bars.Count > 10) Bars.RemoveRange(10, Bars.Count - 10);
        foreach (var b in Bars)
            if (b.Columns is not (12 or 6 or 4 or 3 or 2 or 1)) b.Columns = 12;
        CombinedRows = Math.Clamp(CombinedRows, 1, 3);

        // Ab 0.1.14: Hintergrund je Element; das kombinierte Element übernimmt den alten Schalter
        foreach (var (id, e) in Layout)
        {
            e.Look ??= new Hud.PanelStyle();
            if (e.LookVersion == 0)
            {
                if (id == "simplify.combined") e.Look.Enabled = CombinedPanel;
                e.LookVersion = 1;
            }
        }
    }

    public LayoutEntry Entry(string id)
    {
        if (!Layout.TryGetValue(id, out var e))
            Layout[id] = e = new LayoutEntry { LookVersion = 1, Look = new Hud.PanelStyle { Enabled = (id == "simplify.combined" && CombinedPanel) || id == "simplify.chat" } };
        return e;
    }

    /// <summary>Feld-Einstellungen eines Elements (beim ersten Zugriff aus den bisherigen gemeinsamen Werten übernommen).</summary>
    public Hud.SlotLook SlotsFor(string id)
    {
        var e = Entry(id);
        return e.Slots ??= Hud.SlotLook.From(this);
    }

    /// <summary>Feld-Einstellungen für Leiste 0–9: im kombinierten Element dessen Werte, sonst die der Leiste.</summary>
    public Hud.SlotLook SlotsFor(int bar) =>
        SlotsFor(Hud.Visibility.InCombined(bar) ? "simplify.combined" : $"simplify.bar{bar + 1}");

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}

/// <summary>Gespeicherte Position eines nativen Elements (siehe <see cref="Configuration.NativePositions"/>).</summary>
public sealed class NativePos
{
    public short X { get; set; }
    public short Y { get; set; }
    public float Scale { get; set; } = 1f;
    public float EntryX { get; set; }
    public float EntryY { get; set; }
    public int Slot { get; set; }
}
