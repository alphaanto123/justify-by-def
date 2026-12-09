using System;

namespace Simplify.Hud.Character;

/// <summary>Einstellungen der Charakter-/Besitzfenster (in <see cref="Configuration.Character"/>). Größe, Deckkraft usw. je Fenster in cfg.GameWindows.</summary>
[Serializable]
public class CharacterSettings
{
    /// <summary>Welche Seiten das Sammelfenster „Charakter &amp; Besitz“ enthält (an/aus = cfg.GameWindows[simplify.char.bundle].Enabled, Standard aus) (Seiten-Ids). Nicht enthaltene Seiten bleiben eigene Fenster.</summary>
    public System.Collections.Generic.List<string> BundlePages { get; set; } = new() { "character", "inventory", "armoury", "actions", "currency", "keyitems" };
    /// <summary>Einmalig: Kommandoliste nach Arsenal ins Sammelfenster aufgenommen.</summary>
    public bool BundleActionsAdded { get; set; }

    /// <summary>Im Sammelfenster Charakter und Inventar nebeneinander zeigen (wenn breit genug).</summary>
    public bool BundleSideBySide { get; set; } = true;

    /// <summary>Zuletzt gewählter Reiter im Sammelfenster.</summary>
    public string BundleTab { get; set; } = "character";

    // ---- Gegenstandsfelder (alle Fenster) ----
    public float SlotSize { get; set; } = 42f;
    public float SlotGap { get; set; } = 4f;
    public bool RarityBorder { get; set; } = true;
    /// <summary>HQ-Gegenstände als HQ zeigen: HQ-Symbol, HQ-Zeichen und HQ-Werte in der Gegenstandskarte.</summary>
    public bool ShowHq { get; set; } = true;
    /// <summary>Grüner Pfeil, wenn im Arsenal/in den Taschen bessere Ausrüstung für einen Platz liegt.</summary>
    public bool ShowUpgrades { get; set; } = true;
    public bool AllowMove { get; set; } = true;
    public bool DoubleClickUse { get; set; } = true;

    // ---- Inventar ----
    /// <summary>0 = vier Taschen einzeln, 1 = eine durchgehende Liste.</summary>
    public int InventoryLayout { get; set; }
    public bool ShowCrystals { get; set; } = true;
    public bool ShowGil { get; set; } = true;
    public bool ShowSaddlebag { get; set; } = true;

    // ---- Charakter ----
    public bool ShowAttributes { get; set; } = true;
    /// <summary>3D-Ansicht des Charakters (Original läuft unsichtbar im Hintergrund).</summary>
    public bool ShowModel { get; set; } = true;
    /// <summary>Drehschritt je Pixel Mausbewegung (das Spiel nimmt den Wert als Schritt pro Bild).</summary>
    public float ModelRotateSpeed { get; set; } = 0.4f;
    /// <summary>Verschiebeschritt je Pixel (hoch/runter). Seit 0.1.92 ungenutzt (Kamera kreist fest um die Bildmitte).</summary>
    public float ModelPanSpeed { get; set; } = 0.01f;
    /// <summary>Grauen Hintergrund des Spielbilds entfernen, Modell steht direkt auf dem Simplify-Fenster.</summary>
    public bool ModelCutout { get; set; } = true;
    /// <summary>Wie stark ein Pixel vom geschätzten Hintergrund abweichen darf, um noch als Hintergrund zu gelten (0–255).</summary>
    public float ModelCutoutTolerance { get; set; } = 10f;
    public bool ShowItemLevel { get; set; } = true;

    // ---- Arsenal ----
    public int ArmouryTab { get; set; }

    // ---- Vermögen ----
    public bool CurrencyShowCaps { get; set; } = true;
    public bool CurrencyHideEmpty { get; set; } = true;

    // ---- Schlüsselgegenstände ----
    /// <summary>0 = Liste mit Beschreibung, 1 = Raster.</summary>
    public int KeyItemsLayout { get; set; }
}
