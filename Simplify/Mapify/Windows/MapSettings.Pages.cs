using System.Numerics;
using SharedUi;
using Dalamud.Interface;
using Mapify.Map;

namespace Mapify.Windows;

/// <summary>
/// Menüführung in Simplify: Große Karte = Zeile unter „Fenster“, Minimap/Kompass/Auftragsliste nur als
/// Komponenten im Layout-Editor (Optionen im Panel), „Symbole“ als eigene Seite. Die früheren Seiten Allgemein und Design sind auf die
/// Panels von Karte und Minimap verteilt.
/// </summary>
public sealed partial class MapSettings
{
    /// <summary>Eigenschaften, die die Seite „Symbole“ betrifft (Zurücksetzen, Verlauf).</summary>
    public static string[] SymbolProperties => PageProperties((int)Page.Symbole) ?? System.Array.Empty<string>();

    /// <summary>Seite „Symbole“ in Simplify.</summary>
    public bool DrawSymbolsPage() => DrawIcons(MapModule.Configuration);

    /// <summary>Zeile „Große Karte“ auf der Simplify-Seite „Fenster“ (innerhalb von ComponentList.Items).</summary>
    public bool DrawWindowsRow()
    {
        var cfg = MapModule.Configuration;
        var changed = false;
        var on = cfg.MapEnabled;
        if (ComponentList.Row("mapify.map", "Große Karte", ref on,
                              cfg.MapFullscreen ? Loc.T("Vollbild") : Loc.T("Fenster")))
        {
            cfg.MapEnabled = on;
            if (!on) plugin.MapWindow.IsOpen = false;
            changed = true;
        }

        return changed;
    }

    /// <summary>Zusätzliche Abschnitte im Panel der großen Karte (früher Seiten „Allgemein“ und „Design“).</summary>
    private static bool DrawMapLook(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("map.key", FontAwesomeIcon.Keyboard, "Karten-Taste", null, false, () => MapReset(nameof(Configuration.ReplaceNativeMap))))
        {
            changed |= Toggle("Karten-Taste (M) öffnet diese Karte", () => cfg.ReplaceNativeMap, v => cfg.ReplaceNativeMap = v,
                              "Aus = M öffnet die Originalkarte, diese Karte gibt es dann per /simplify map.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("map.player", FontAwesomeIcon.LocationArrow, "Spieler und Symbole", null, false, () => MapReset(nameof(Configuration.PlayerMarkerColor), nameof(Configuration.PlayerMarkerColorSlot), nameof(Configuration.PlayerArrowScale), nameof(Configuration.PlayerProxyAlpha), nameof(Configuration.IconScale), nameof(Configuration.InvertCameraDirection))))
        {
            changed |= DrawPlayerColor(cfg);
            var arrow = cfg.PlayerArrowScale;
            if (Widgets.Slider("Spielerpfeil", ref arrow, 0.5f, 3.0f, "%.1fx", "Größe des Spielerpfeils und des Blickkegels auf der großen Karte, unabhängig von den Symbolen."))
            {
                cfg.PlayerArrowScale = arrow;
                changed = true;
            }

            var proxy = cfg.PlayerProxyAlpha;
            if (Widgets.SliderPercent("Spielerpfeil auf anderen Karten", ref proxy, 0.1f, 1f,
                                      "Auf der Karte eines anderen Gebiets steht dein Pfeil am Übergang zu deinem Gebiet. Er ist dann durchscheinend und zeigt nur den Weg zu dir."))
            {
                cfg.PlayerProxyAlpha = proxy;
                changed = true;
            }

            var iconScale = cfg.IconScale;
            if (Widgets.Slider("Symbolgröße", ref iconScale, 0.5f, 2.5f, "%.1fx", "Grundgröße aller Symbole auf der großen Karte. Einzelne Symbole und Ebenen stellst du auf der Seite „Symbole“ ein."))
            {
                cfg.IconScale = iconScale;
                changed = true;
            }

            changed |= DrawInvertCamera(cfg);
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("map.colors", FontAwesomeIcon.Palette, "Kartenfarben", "Färbt die Kartentextur um, z. B. Schwarz mit weißen Linien und farbigem Wasser.", false, () => MapReset(nameof(Configuration.MapColorTheme), nameof(Configuration.MapThemeAccent), nameof(Configuration.MapThemeStrength))))
        {
            var mt = (int)cfg.MapColorTheme;
            if (Widgets.Choice("Thema", "maptheme", ref mt, MapStyle.ThemeNames))
            {
                cfg.MapColorTheme = (MapColorTheme)mt;
                cfg.MapThemeAccent = Vector4.Zero;
                changed = true;
            }

            if (cfg.MapColorTheme != MapColorTheme.Standard)
            {
                var mAcc = cfg.MapThemeAccent is { W: > 0 } a ? a : MapStyle.DefaultAccent(cfg.MapColorTheme);
                if (Widgets.ColorRow("Akzentfarbe (Wasser)", ref mAcc))
                {
                    cfg.MapThemeAccent = mAcc with { W = 1f };
                    changed = true;
                }

                var strength = cfg.MapThemeStrength;
                if (Widgets.SliderPercent("Stärke", ref strength, 0.3f, 1f, "Bei weniger als 100 % schimmern die Originalfarben durch."))
                {
                    cfg.MapThemeStrength = strength;
                    changed = true;
                }
            }

            Widgets.Hint("Beim ersten Anzeigen einer Karte wird sie kurz im Hintergrund umgefärbt; so lange erscheint das Original.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("map.frame", FontAwesomeIcon.BorderAll, "Rahmen und Effekte", null, false, () => MapReset(nameof(Configuration.MapFrame), nameof(Configuration.FrameColor), nameof(Configuration.FrameColorSlot), nameof(Configuration.FrameThickness), nameof(Configuration.MapVignette))))
        {
            var mf = (int)cfg.MapFrame;
            if (Widgets.Choice("Rahmen", "mapframe", ref mf, MapFrames.StyleNames))
            {
                cfg.MapFrame = (FrameStyle)mf;
                changed = true;
            }

            changed |= DrawFrameColor(cfg);
            var vm = cfg.MapVignette;
            if (Widgets.SliderPercent("Innenschatten", ref vm, 0f, 1f, "Dunkler Verlauf vom Rand nach innen (Vignette)."))
            {
                cfg.MapVignette = vm;
                changed = true;
            }

        }

        Widgets.EndCardGroup();
        return changed;
    }

    /// <summary>Zusätzliche Abschnitte im Panel der Minimap (früher Seiten „Allgemein“ und „Design“).</summary>
    private static bool DrawMinimapLook(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("mini.player", FontAwesomeIcon.LocationArrow, "Spieler und Symbole", null, false, () => MapReset(nameof(Configuration.PlayerMarkerColor), nameof(Configuration.PlayerMarkerColorSlot), nameof(Configuration.MinimapPlayerArrowScale), nameof(Configuration.MinimapIconScale), nameof(Configuration.InvertCameraDirection))))
        {
            changed |= DrawPlayerColor(cfg);
            var miniArrow = cfg.MinimapPlayerArrowScale;
            if (Widgets.Slider("Spielerpfeil", ref miniArrow, 0.5f, 3.0f, "%.1fx", "Größe des Spielerpfeils und des Blickkegels auf der Minimap."))
            {
                cfg.MinimapPlayerArrowScale = miniArrow;
                changed = true;
            }

            var miniScale = cfg.MinimapIconScale;
            if (Widgets.Slider("Symbolgröße", ref miniScale, 0.5f, 2.5f, "%.1fx", "Grundgröße aller Symbole auf der Minimap. Einzelne Symbole und Ebenen stellst du auf der Seite „Symbole“ ein."))
            {
                cfg.MinimapIconScale = miniScale;
                changed = true;
            }

            changed |= DrawInvertCamera(cfg);
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("mini.frame", FontAwesomeIcon.BorderAll, "Farben und Rahmen", null, false, () => MapReset(nameof(Configuration.MinimapUseMapTheme), nameof(Configuration.MinimapColorTheme), nameof(Configuration.MinimapFrame), nameof(Configuration.FrameColor), nameof(Configuration.FrameColorSlot), nameof(Configuration.FrameThickness), nameof(Configuration.MinimapVignette))))
        {
            changed |= Toggle("Kartenthema der großen Karte übernehmen", () => cfg.MinimapUseMapTheme, v => cfg.MinimapUseMapTheme = v);
            if (!cfg.MinimapUseMapTheme)
            {
                var mm = (int)cfg.MinimapColorTheme;
                if (Widgets.Combo("Thema der Minimap", ref mm, MapStyle.ThemeNames))
                {
                    cfg.MinimapColorTheme = (MapColorTheme)mm;
                    changed = true;
                }
            }

            var nf = (int)cfg.MinimapFrame;
            if (Widgets.Choice("Rahmen", "miniframe", ref nf, MapFrames.StyleNames))
            {
                cfg.MinimapFrame = (FrameStyle)nf;
                changed = true;
            }

            changed |= DrawFrameColor(cfg);
            var vn = cfg.MinimapVignette;
            if (Widgets.SliderPercent("Innenschatten", ref vn, 0f, 1f, "Dunkler Verlauf vom Rand nach innen (Vignette)."))
            {
                cfg.MinimapVignette = vn;
                changed = true;
            }

        }

        Widgets.EndCardGroup();

        // „Original-Minimap ausblenden“ gibt es nicht mehr: eigene Minimap an = Original aus
        return changed;
    }

    private static bool DrawPlayerColor(Configuration cfg)
    {
        var pc = cfg.PlayerMarkerColor;
        var pcSlot = cfg.PlayerMarkerColorSlot;
        if (!Widgets.ColorSlotRow("Farbe des Spielerpfeils", ref pcSlot, ref pc)) return false;
        cfg.PlayerMarkerColor = pc with { W = 1f };
        cfg.PlayerMarkerColorSlot = pcSlot;
        return true;
    }

    private static bool DrawInvertCamera(Configuration cfg) =>
        Toggle("Kamera-Ausrichtung um 180° drehen", () => cfg.InvertCameraDirection, v => cfg.InvertCameraDirection = v,
               "Nur nötig, falls der Blickkegel bzw. die Minimap-Drehung verkehrt herum ist.");

    private static bool DrawFrameColor(Configuration cfg)
    {
        var changed = false;
        var frameCol = cfg.FrameColor;
        var frameSlot = cfg.FrameColorSlot;
        if (Widgets.ColorSlotRow("Rahmenfarbe", ref frameSlot, ref frameCol, alpha: true))
        {
            cfg.FrameColor = frameCol;
            cfg.FrameColorSlot = frameSlot;
            changed = true;
        }

        var th = cfg.FrameThickness;
        if (Widgets.Slider("Rahmenstärke", ref th, 0.5f, 2.5f, "%.1fx"))
        {
            cfg.FrameThickness = th;
            changed = true;
        }

        return changed;
    }
}
