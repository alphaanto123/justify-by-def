using System;
using Dalamud.Configuration;

namespace Mapify;

public enum MinimapShape
{
    Round,
    Square,
}

public enum MinimapAnchor
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

public enum MinimapRotation
{
    NorthUp,
    Camera,
    Player,
}

/// <summary>Darstellung der Ortsnamen auf der Karte.</summary>
public enum PlaceNameStyle
{
    /// <summary>Dünne Kontur (bisheriger Stil).</summary>
    Kontur,
    /// <summary>Breite Kontur mit Schatten.</summary>
    Kraeftig,
    /// <summary>Abgerundete Plakette im UI-Design.</summary>
    Plakette,
}

/// <summary>Wo die Info-Zeile (FPS, Welt, Uhrzeit …) an der Minimap steht.</summary>
public enum MinimapInfoPosition
{
    /// <summary>Eigene Zeile unter dem Ortsnamen.</summary>
    UnterOrt,
    /// <summary>Anstelle des Ortsnamens.</summary>
    StattOrt,
    /// <summary>Über der Minimap.</summary>
    Oben,
}

public enum MapLayer
{
    MapMarkers,
    PlaceNames,
    QuestMarkers,
    Fates,
    Party,
    Flag,
}

[Serializable]
/// <summary>
/// Einstellungen von Karte/Minimap/Kompass/Auftragsliste, gespeichert als Teil der Simplify-Konfiguration (Simplify.Configuration.Map).
/// WICHTIG: darf NICHT IPluginConfiguration implementieren. Dalamud (GetPluginConfig) nimmt den ersten Typ der Assembly mit dieser
/// Schnittstelle und hat sonst Simplify.json als Mapify-Konfiguration gelesen – Simplify startete dann bei jedem Laden mit Standardwerten
/// (Bug in 0.1.59–0.1.61).
/// </summary>
public class Configuration
{
    public int Version { get; set; } = 1;

    // ---- Original-UI ----
    /// <summary>Öffnet beim Drücken der Karten-Taste (M) die neue Karte statt der Original-Karte.</summary>
    public bool ReplaceNativeMap { get; set; } = true;

    /// <summary>Hauptschalter der großen Mapify-Karte. Aus = Originalkarte des Spiels, /bigmap und M öffnen die Mapify-Karte nicht.</summary>
    public bool MapEnabled { get; set; } = true;

    /// <summary>Übernimmt Mapify gerade die Karten-Taste (M)? (Methode, damit sie nicht gespeichert wird)</summary>
    public bool MapReplacesNativeMap() => MapEnabled && ReplaceNativeMap;

    /// <summary>Blendet die Original-Minimap (_NaviMap) aus.</summary>
    public bool HideNativeMinimap { get; set; } = true;

    /// <summary>Blendet die Server-Infoleiste oben rechts (_DTR) aus, z. B. wenn die Infos in der Minimap stehen.</summary>
    public bool HideNativeServerInfo { get; set; } = false;

    // ---- Gemeinsame Ebenen ----
    public bool ShowMapMarkers { get; set; } = true;
    public bool ShowPlaceNames { get; set; } = true;
    /// <summary>Stil der Ortsnamen (Lesbarkeit über den eingemalten Glyphen der Kartentextur).</summary>
    public PlaceNameStyle PlaceNameStyle { get; set; } = PlaceNameStyle.Kraeftig;
    /// <summary>Schriftgröße der Ortsnamen relativ zur UI-Schrift (0.8 bis 2.0).</summary>
    public float PlaceNameScale { get; set; } = 1.25f;

    /// <summary>Schrift der Ortsnamen: Stil der gemeinsamen Schriftpalette (Schrift + Größe), null = Spielschrift Axis wie bisher.</summary>
    public string? PlaceNameFontSlot { get; set; } = SharedUi.FontPalette.Label;
    /// <summary>Namen neben Kartensymbolen (Ätheryten, Tore, Dungeons ...) wie im Spiel anzeigen.</summary>
    public bool ShowIconNames { get; set; } = true;
    public bool ShowQuestMarkers { get; set; } = true;
    public bool ShowFates { get; set; } = true;
    public bool ShowParty { get; set; } = true;
    public bool ShowFlag { get; set; } = true;
    public float IconScale { get; set; } = 1.0f;
    /// <summary>Feinjustierung der Gebietsflächen auf Regions-/Weltkarten (1 = Originalgröße).</summary>
    public float AreaScale { get; set; } = 1.0f;

    public static readonly System.Numerics.Vector4 PlayerGold = new(1.00f, 0.84f, 0.10f, 1f);
    public static readonly System.Numerics.Vector4 PlayerBlue = new(0.15f, 0.55f, 1.00f, 1f);
    /// <summary>Füllfarbe des Spielerpfeils.</summary>
    public System.Numerics.Vector4 PlayerMarkerColor { get; set; } = PlayerGold;
    /// <summary>Palettenplatz des Spielerpfeils (SharedUi.ColorPalette), null = eigene Farbe <see cref="PlayerMarkerColor"/>.</summary>
    public string? PlayerMarkerColorSlot { get; set; }

    /// <summary>Tatsächliche Farbe des Spielerpfeils (Palette oder eigene Farbe).</summary>
    public System.Numerics.Vector4 PlayerColor() => SharedUi.ColorPalette.Resolve(PlayerMarkerColorSlot, PlayerMarkerColor);

    // ---- Vollbild-Karte ----
    public float MapBackgroundAlpha { get; set; } = 0.92f;
    /// <summary>Fensterhintergrund der Karte (und Auftragsleiste) als Farbverlauf.</summary>
    public SharedUi.GradientFill? MapGradient { get; set; }
    public bool MapFollowPlayer { get; set; } = true;
    /// <summary>Wird ein Auftrag auf der Karte geöffnet (z. B. aus der Auftragsliste), leuchtet er auf.</summary>
    public bool HighlightOpenedQuest { get; set; } = true;
    /// <summary>Große Karte ausblenden, solange das Journal des Spiels offen ist (Spielfenster liegen immer unter ImGui).</summary>
    public bool MapYieldToJournal { get; set; } = true;
    /// <summary>Quest-Symbole der Gebiete auch auf Regions- und Weltkarten zeigen (in deren Gebietsflächen).</summary>
    public bool ShowQuestsOnParentMaps { get; set; } = true;
    public bool MapShowCoordinates { get; set; } = true;
    /// <summary>Karte bedeckt den ganzen Bildschirm.</summary>
    public bool MapFullscreen { get; set; } = false;
    /// <summary>Große Karte nicht verschieben/skalieren (Layout-Editor-Schloss).</summary>
    public bool MapLocked { get; set; } = false;
    /// <summary>Nicht über den Kartenrand hinaus verschieben/herauszoomen.</summary>
    public bool MapClampToBounds { get; set; } = true;
    /// <summary>Deckkraft des Hintergrunds im Vollbildmodus.</summary>
    public float MapFullscreenDim { get; set; } = 0.85f;

    // ---- Minimap ----
    public bool MinimapEnabled { get; set; } = true;
    public MinimapShape MinimapShape { get; set; } = MinimapShape.Round;
    /// <summary>Eckenradius der eckigen Minimap in Pixeln.</summary>
    public float MinimapCornerRadius { get; set; } = 8f;
    public MinimapRotation MinimapRotation { get; set; } = MinimapRotation.Camera;
    public float MinimapSize { get; set; } = 220f;
    /// <summary>Bildschirmpixel pro Kartentexturpixel.</summary>
    public float MinimapZoom { get; set; } = 1.5f;
    public float MinimapAlpha { get; set; } = 1.0f;
    /// <summary>Hintergrund der Minimap (Fläche außerhalb der Kartentextur) als Farbverlauf.</summary>
    public SharedUi.GradientFill? MinimapGradient { get; set; }
    public bool MinimapLocked { get; set; } = false;
    /// <summary>Ecke des Bildschirms, an der die Minimap verankert ist.</summary>
    public MinimapAnchor MinimapAnchor { get; set; } = MinimapAnchor.TopRight;
    /// <summary>Abstand (Pixel) von der Anker-Ecke zur Minimap.</summary>
    public System.Numerics.Vector2 MinimapOffset { get; set; } = new(16, 60);
    /// <summary>Beim Loslassen an Rändern/Ecken/Mitte einrasten.</summary>
    public bool MinimapSnap { get; set; } = true;
    public bool MinimapShowCoordinates { get; set; } = true;
    public bool MinimapShowZoneName { get; set; } = true;

    // ---- Info-Zeile an der Minimap (wie die Server-Infoleiste) ----
    public bool MinimapShowInfo { get; set; } = true;
    public MinimapInfoPosition MinimapInfoPosition { get; set; } = MinimapInfoPosition.UnterOrt;
    public bool MinimapInfoFps { get; set; } = false;
    public bool MinimapInfoWorld { get; set; } = true;
    public bool MinimapInfoMovement { get; set; } = true;
    public bool MinimapInfoEorzeaTime { get; set; } = true;
    public bool MinimapInfoLocalTime { get; set; } = false;

    /// <summary>Falls die Kamera-Ausrichtung im Spiel um 180° verkehrt erscheint.</summary>
    public bool InvertCameraDirection { get; set; } = false;

    // ---- UI-Rework (Design, Rahmen, Farbthemen, Symbolfilter) ----
    public SharedUi.UiThemePreset UiTheme { get; set; } = SharedUi.UiThemePreset.Graphit;
    /// <summary>Akzentfarbe der Fenster; W = 0 bedeutet „Farbe des Schemas“.</summary>
    public System.Numerics.Vector4 UiAccent { get; set; } = System.Numerics.Vector4.Zero;

    /// <summary>Kartenleiste oben transparent (Karte scheint durch) statt in der Fensterfarbe.</summary>
    public bool MapToolbarTransparent { get; set; } = false;

    public Mapify.Map.MapColorTheme MapColorTheme { get; set; } = Mapify.Map.MapColorTheme.Standard;
    /// <summary>Akzentfarbe des Kartenthemas (Wasser); W = 0 bedeutet „Vorgabe des Themas“.</summary>
    public System.Numerics.Vector4 MapThemeAccent { get; set; } = System.Numerics.Vector4.Zero;
    /// <summary>Wie stark das Thema die Originalfarben ersetzt (0..1).</summary>
    public float MapThemeStrength { get; set; } = 1f;
    public bool MinimapUseMapTheme { get; set; } = true;
    public Mapify.Map.MapColorTheme MinimapColorTheme { get; set; } = Mapify.Map.MapColorTheme.Standard;

    public Mapify.Map.FrameStyle MapFrame { get; set; } = Mapify.Map.FrameStyle.Schlicht;
    public Mapify.Map.FrameStyle MinimapFrame { get; set; } = Mapify.Map.FrameStyle.Schlicht;
    public System.Numerics.Vector4 FrameColor { get; set; } = new(0.80f, 0.70f, 0.45f, 1f);
    /// <summary>Palettenplatz der Rahmenfarbe, null = eigene Farbe <see cref="FrameColor"/>.</summary>
    public string? FrameColorSlot { get; set; }

    /// <summary>Tatsächliche Rahmenfarbe (Palette oder eigene Farbe).</summary>
    public System.Numerics.Vector4 FrameColorResolved() => SharedUi.ColorPalette.Resolve(FrameColorSlot, FrameColor);
    public float FrameThickness { get; set; } = 1f;

    // ---- Wegweisung über vnavmesh (optional) ----
    /// <summary>Laufweg zum Fokusziel (markiertes Symbol bzw. Flagge) berechnen und zeigen, wenn vnavmesh geladen ist.</summary>
    public bool NavRouteEnabled { get; set; } = true;
    public bool NavRouteOnMap { get; set; } = true;
    public bool NavRouteOnMinimap { get; set; } = true;
    /// <summary>Zustand bzw. Hinweis „vnavmesh fehlt“ als Plakette in der Kartenleiste.</summary>
    public bool NavRouteToolbar { get; set; } = true;
    /// <summary>Wandernde Punkte in Laufrichtung.</summary>
    public bool NavRouteAnimated { get; set; } = true;
    /// <summary>Beim Fliegen/Tauchen den Flugweg anfragen.</summary>
    public bool NavRouteFly { get; set; } = true;
    /// <summary>Frühestens alle n Sekunden neu berechnen (und nur, wenn du dich bewegt hast).</summary>
    public float NavRouteInterval { get; set; } = 1f;
    public float NavRouteWidth { get; set; } = 1f;
    public System.Numerics.Vector4 NavRouteColor { get; set; } = new(0.30f, 0.80f, 1.00f, 0.95f);
    /// <summary>Palettenplatz der Wegfarbe, null = eigene Farbe <see cref="NavRouteColor"/>.</summary>
    public string? NavRouteColorSlot { get; set; }

    public System.Numerics.Vector4 NavRouteColorResolved() => SharedUi.ColorPalette.Resolve(NavRouteColorSlot, NavRouteColor);

    // ---- Höhenpfeile an Symbolen, gemeinsame Gruppe „Höhe“ in Karte, Minimap, Kompass ----
    /// <summary>Pfeil nach oben/unten an Zielen, die deutlich höher oder tiefer liegen als der Spieler.</summary>
    public bool HeightArrows { get; set; } = true;
    /// <summary>Ab diesem Höhenunterschied in Yalm erscheint der Pfeil.</summary>
    public float HeightArrowThreshold { get; set; } = 8f;
    public bool HeightArrowsOnMap { get; set; } = true;
    /// <summary>Minimap und ihr Außenrand.</summary>
    public bool HeightArrowsOnMinimap { get; set; } = true;
    public bool HeightArrowsOnCompass { get; set; } = true;
    public float HeightArrowScale { get; set; } = 1f;
    public System.Numerics.Vector4 HeightArrowColor { get; set; } = new(1.00f, 0.96f, 0.86f, 1f);
    /// <summary>Palettenplatz der Pfeilfarbe, null = eigene Farbe <see cref="HeightArrowColor"/>.</summary>
    public string? HeightArrowColorSlot { get; set; }
    public float MapVignette { get; set; } = 0.35f;
    public float MinimapVignette { get; set; } = 0.25f;

    // Ebenen getrennt für die Minimap (die Felder Show* oben gelten für die große Karte)
    public bool MinimapShowMapMarkers { get; set; } = true;
    public bool MinimapShowPlaceNames { get; set; } = false;
    public bool MinimapShowQuestMarkers { get; set; } = true;
    public bool MinimapShowFates { get; set; } = true;
    public bool MinimapShowParty { get; set; } = true;
    public bool MinimapShowFlag { get; set; } = true;

    /// <summary>Einzelne Symbole (Icon-ID), die auf der Karte bzw. Minimap ausgeblendet sind.</summary>
    public System.Collections.Generic.HashSet<uint> HiddenIconsMap { get; set; } = new();
    public System.Collections.Generic.HashSet<uint> HiddenIconsMinimap { get; set; } = new();

    public bool IconVisible(uint iconId, bool minimap)
        => !(minimap ? HiddenIconsMinimap : HiddenIconsMap).Contains(iconId);

    public bool ShowLayer(MapLayer layer, bool minimap) => layer switch
    {
        MapLayer.MapMarkers => minimap ? MinimapShowMapMarkers : ShowMapMarkers,
        MapLayer.PlaceNames => minimap ? MinimapShowPlaceNames : ShowPlaceNames,
        MapLayer.QuestMarkers => minimap ? MinimapShowQuestMarkers : ShowQuestMarkers,
        MapLayer.Fates => minimap ? MinimapShowFates : ShowFates,
        MapLayer.Party => minimap ? MinimapShowParty : ShowParty,
        MapLayer.Flag => minimap ? MinimapShowFlag : ShowFlag,
        _ => true,
    };

    public void SetLayer(MapLayer layer, bool minimap, bool value)
    {
        switch (layer)
        {
            case MapLayer.MapMarkers: if (minimap) MinimapShowMapMarkers = value; else ShowMapMarkers = value; break;
            case MapLayer.PlaceNames: if (minimap) MinimapShowPlaceNames = value; else ShowPlaceNames = value; break;
            case MapLayer.QuestMarkers: if (minimap) MinimapShowQuestMarkers = value; else ShowQuestMarkers = value; break;
            case MapLayer.Fates: if (minimap) MinimapShowFates = value; else ShowFates = value; break;
            case MapLayer.Party: if (minimap) MinimapShowParty = value; else ShowParty = value; break;
            case MapLayer.Flag: if (minimap) MinimapShowFlag = value; else ShowFlag = value; break;
        }
    }

    // ---- Symbolgrößen (getrennt für Karte und Minimap, zusätzlich je Symbol) ----
    /// <summary>Grundgröße der Symbole auf der Minimap (IconScale gilt für die große Karte).</summary>
    public float MinimapIconScale { get; set; } = 1.0f;
    /// <summary>Faktor je Symbol (Icon-ID) auf der Karte bzw. Minimap; fehlt = 1.</summary>
    public System.Collections.Generic.Dictionary<uint, float> IconScaleMap { get; set; } = new();
    public System.Collections.Generic.Dictionary<uint, float> IconScaleMinimap { get; set; } = new();

    public float BaseIconScale(bool minimap) => minimap ? MinimapIconScale : IconScale;

    public float IconSizeFactor(uint iconId, bool minimap)
        => (minimap ? IconScaleMinimap : IconScaleMap).TryGetValue(iconId, out var f) ? f : 1f;

    public void SetIconSizeFactor(uint iconId, bool minimap, float factor)
    {
        var dict = minimap ? IconScaleMinimap : IconScaleMap;
        if (System.MathF.Abs(factor - 1f) < 0.01f) dict.Remove(iconId);
        else dict[iconId] = factor;
    }

    // ---- Spielerpfeil (unabhängig von den Symbolgrößen) ----
    public float PlayerArrowScale { get; set; } = 1.0f;
    /// <summary>Deckkraft des Spielerpfeils auf fremden Karten, wo er nur den Weg zum Spieler zeigt (Übergang statt echter Position).</summary>
    public float PlayerProxyAlpha { get; set; } = 0.45f;
    public float MinimapPlayerArrowScale { get; set; } = 1.0f;

    public float PlayerArrowScaleFor(bool minimap) => minimap ? MinimapPlayerArrowScale : PlayerArrowScale;

    // ---- Feine Ebenen für Quest-/Event-Marker (getrennt für Karte, Minimap, Kompass) ----
    /// <summary>Ausgeblendete Marker-Arten je Fläche. Kompass gilt für Kompassleiste und Minimap-Außenrand.</summary>
    public System.Collections.Generic.HashSet<Mapify.Map.MarkerKind> HiddenKindsMap { get; set; } = new();
    public System.Collections.Generic.HashSet<Mapify.Map.MarkerKind> HiddenKindsMinimap { get; set; } = new();
    public System.Collections.Generic.HashSet<Mapify.Map.MarkerKind> HiddenKindsCompass { get; set; } =
        new() { Mapify.Map.MarkerKind.Flagge, Mapify.Map.MarkerKind.Gruppe };

    private System.Collections.Generic.HashSet<Mapify.Map.MarkerKind> HiddenKinds(Mapify.Map.MarkerSurface s) => s switch
    {
        Mapify.Map.MarkerSurface.Minimap => HiddenKindsMinimap,
        Mapify.Map.MarkerSurface.Kompass => HiddenKindsCompass,
        _ => HiddenKindsMap,
    };

    public bool KindVisible(Mapify.Map.MarkerKind kind, Mapify.Map.MarkerSurface surface) => !HiddenKinds(surface).Contains(kind);

    public void SetKindVisible(Mapify.Map.MarkerKind kind, Mapify.Map.MarkerSurface surface, bool visible)
    {
        if (visible) HiddenKinds(surface).Remove(kind);
        else HiddenKinds(surface).Add(kind);
    }

    // ---- Größe je Ebene (Symbole → Ebenen), Faktor; fehlt = 1. Wirkt zusätzlich zur Größe einzelner Symbole. ----
    public System.Collections.Generic.Dictionary<MapLayer, float> LayerScaleMap { get; set; } = new();
    public System.Collections.Generic.Dictionary<MapLayer, float> LayerScaleMinimap { get; set; } = new();
    public System.Collections.Generic.Dictionary<Mapify.Map.MarkerKind, float> KindScaleMap { get; set; } = new();
    public System.Collections.Generic.Dictionary<Mapify.Map.MarkerKind, float> KindScaleMinimap { get; set; } = new();
    /// <summary>Kompassleiste und Minimap-Außenrand.</summary>
    public System.Collections.Generic.Dictionary<Mapify.Map.MarkerKind, float> KindScaleCompass { get; set; } = new();

    public float LayerScale(MapLayer layer, bool minimap)
        => (minimap ? LayerScaleMinimap : LayerScaleMap).TryGetValue(layer, out var f) ? f : 1f;

    public void SetLayerScale(MapLayer layer, bool minimap, float factor)
    {
        var dict = minimap ? LayerScaleMinimap : LayerScaleMap;
        if (System.MathF.Abs(factor - 1f) < 0.01f) dict.Remove(layer);
        else dict[layer] = factor;
    }

    private System.Collections.Generic.Dictionary<Mapify.Map.MarkerKind, float> KindScales(Mapify.Map.MarkerSurface s) => s switch
    {
        Mapify.Map.MarkerSurface.Minimap => KindScaleMinimap,
        Mapify.Map.MarkerSurface.Kompass => KindScaleCompass,
        _ => KindScaleMap,
    };

    public float KindScale(Mapify.Map.MarkerKind kind, Mapify.Map.MarkerSurface surface)
        => KindScales(surface).TryGetValue(kind, out var f) ? f : 1f;

    public void SetKindScale(Mapify.Map.MarkerKind kind, Mapify.Map.MarkerSurface surface, float factor)
    {
        var dict = KindScales(surface);
        if (System.MathF.Abs(factor - 1f) < 0.01f) dict.Remove(kind);
        else dict[kind] = factor;
    }

    // ---- Kompassleiste ----
    public bool CompassEnabled { get; set; } = false;
    /// <summary>Breite der Leiste in Pixeln (unskaliert).</summary>
    public float CompassWidth { get; set; } = 560f;
    /// <summary>Abstand vom oberen Bildschirmrand in Pixeln (unskaliert).</summary>
    public float CompassOffsetY { get; set; } = 12f;
    /// <summary>Waagrechter Versatz der Kompassleiste von der Bildschirmmitte (unskaliert, px).</summary>
    public float CompassOffsetX { get; set; } = 0f;
    public bool CompassLocked { get; set; } = false;
    /// <summary>Skalierung der Kompassleiste (Breite, Höhe, Schrift); auch im Layout-Modus per Griff.</summary>
    public float CompassScale { get; set; } = 1f;

    // ---- Gemeinsamer Layout-Modus (SharedUi.Layout) ----
    public SharedUi.Layout.LayoutSettings Layout { get; set; } = new();
    /// <summary>Sichtbarer Winkel der Leiste in Grad (90 bis 360).</summary>
    public float CompassFov { get; set; } = 180f;
    public bool CompassShowDistance { get; set; } = true;
    /// <summary>Ziele außerhalb des sichtbaren Winkels am Rand der Leiste andeuten.</summary>
    public bool CompassShowOffscreen { get; set; } = true;
    public float CompassAlpha { get; set; } = 1f;
    /// <summary>Fläche der Kompassleiste als Farbverlauf.</summary>
    public SharedUi.GradientFill? CompassGradient { get; set; }
    /// <summary>Kamera- statt Charakterblickrichtung.</summary>
    public bool CompassFollowCamera { get; set; } = true;

    // ---- Minimap-Außenrand (Richtung + Entfernung zu Zielen) ----
    public Mapify.Map.MinimapRingMode MinimapRingMode { get; set; } = Mapify.Map.MinimapRingMode.Automatisch;
    public bool MinimapRingShowDistance { get; set; } = true;
    /// <summary>Band/Rahmen des Außenrands zeichnen (aus: nur Symbole, Pfeile und Entfernungen).</summary>
    public bool MinimapRingShowBand { get; set; } = true;

    // ---- Auftragsliste (Quests/, bis Simplify 0.1.40 in Simplify) ----
    public Mapify.Quests.QuestListSettings Quests { get; set; } = new();
    /// <summary>Einstellungen der Auftragsliste wurden (einmalig) aus Simplify.json übernommen.</summary>
    public bool QuestsMigrated { get; set; }

    // ---- Sprache der Oberfläche (SharedUi.Loc) ----
    public SharedUi.UiLanguage Language { get; set; } = SharedUi.UiLanguage.Auto;

    /// <summary>Speichert die Simplify-Einstellungen (Karte liegt seit Simplify 0.1.59 in Simplify.Configuration.Map).</summary>
    public void Save() => Simplify.Plugin.Configuration.Save();
}
