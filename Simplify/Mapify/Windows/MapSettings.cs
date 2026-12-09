using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Mapify.Map;
using SharedUi;

namespace Mapify.Windows;

/// <summary>Einstellungen von Karte, Minimap, Kompass und Auftragsliste (Panels im Layout-Editor, Seite „Symbole“, Zeile unter „Fenster“).</summary>
public sealed partial class MapSettings
{
    private enum Page
    {
        Allgemein,
        Karte,
        Minimap,
        Kompass,
        Design,
        Symbole,
        Auftragsliste,
    }

    private static readonly (FontAwesomeIcon Icon, string Label)[] PageList =
    {
        (FontAwesomeIcon.SlidersH, "Allgemein"),
        (FontAwesomeIcon.Map, "Karte"),
        (FontAwesomeIcon.DotCircle, "Minimap"),
        (FontAwesomeIcon.Compass, "Kompass"),
        (FontAwesomeIcon.Palette, "Design"),
        (FontAwesomeIcon.MapMarkerAlt, "Symbole"),
        (FontAwesomeIcon.ListUl, "Auftragsliste"),
    };

    private static readonly Vector4[] FrameSwatches =
    {
        new(0.80f, 0.70f, 0.45f, 1f), new(0.92f, 0.92f, 0.94f, 1f), new(0.10f, 0.10f, 0.12f, 1f), new(0.36f, 0.78f, 1.00f, 1f),
        new(0.44f, 0.84f, 0.61f, 1f), new(0.86f, 0.35f, 0.35f, 1f), new(0.69f, 0.53f, 0.96f, 1f),
    };

    /// <summary>Bereich des Layout-Editors für die große Karte.</summary>
    public const string MapArea = "Karte";

    /// <summary>Einstellungen der großen Karte, die das Panel zurücksetzt (ohne Hauptschalter und M-Taste).</summary>
    private static readonly string[] MapPanelProperties =
    {
        nameof(Configuration.MapFollowPlayer), nameof(Configuration.MapShowCoordinates), nameof(Configuration.MapClampToBounds),
        nameof(Configuration.PlaceNameStyle), nameof(Configuration.PlaceNameScale), nameof(Configuration.PlaceNameFontSlot), nameof(Configuration.ShowIconNames),
        nameof(Configuration.MapFullscreen), nameof(Configuration.MapToolbarTransparent), nameof(Configuration.MapBackgroundAlpha),
        nameof(Configuration.MapFullscreenDim), nameof(Configuration.HighlightOpenedQuest), nameof(Configuration.ShowQuestsOnParentMaps), nameof(Configuration.MapYieldToJournal),
        nameof(Configuration.ReplaceNativeMap), nameof(Configuration.PlayerMarkerColor), nameof(Configuration.PlayerMarkerColorSlot), nameof(Configuration.PlayerArrowScale), nameof(Configuration.PlayerProxyAlpha),
        nameof(Configuration.IconScale), nameof(Configuration.InvertCameraDirection), nameof(Configuration.MapColorTheme), nameof(Configuration.MapThemeAccent), nameof(Configuration.MapThemeStrength),
        nameof(Configuration.MapFrame), nameof(Configuration.FrameColor), nameof(Configuration.FrameColorSlot), nameof(Configuration.FrameThickness), nameof(Configuration.MapVignette),
        nameof(Configuration.MapGradient),
    };

    private readonly MapModule plugin;
    private string iconSearch = string.Empty;

    public MapSettings(MapModule plugin)
    {
        this.plugin = plugin;
    }

    private static bool initDone;

    /// <summary>Einmalig beim Laden von Simplify: Texte und Ausblenden im Spiel-HUD-Layout (gilt nur, solange der Kartenteil aktiv ist).</summary>
    public static void InitOnce()
    {
        if (initDone) return;
        initDone = true;
        Loc.Add(MapifyText.English);
        Loc.Add(Quests.QuestListText.English);
        SharedUi.NativeHud.HudLayoutFilter.Hide("_NaviMap", () => MapModule.Active && MapModule.Configuration.MinimapEnabled);
        SharedUi.NativeHud.HudLayoutFilter.Hide("_DTR", () => MapModule.Active && MapModule.Configuration.MinimapEnabled && MapModule.Configuration.MinimapShowInfo);
        SharedUi.NativeHud.HudLayoutFilter.Hide("ScenarioTree", () => MapModule.Active && Quests.QuestListSettings.HideScenarioTree);
        SharedUi.NativeHud.HudLayoutFilter.Hide("QuestRedoHud", () => MapModule.Active && Quests.QuestListSettings.HideScenarioTree);
        SharedUi.NativeHud.HudLayoutFilter.Hide("_ToDoList", () => MapModule.Active && Quests.QuestListSettings.HideToDoList);
    }

    private static readonly string[] LayoutIds = { Quests.QuestListWindow.LayoutId, "mapify.minimap", "mapify.compass", "mapify.map" };

    public void UnregisterLayout()
    {
        foreach (var id in LayoutIds) SharedUi.Layout.LayoutHub.Unregister(id);
    }

    /// <summary>Elemente im Layout-Editor anmelden: Minimap, Kompass, Auftragsliste (HUD) und große Karte (Bereich „Karte“).</summary>
    public void RegisterLayout()
    {
        SharedUi.Layout.LayoutHub.Register(plugin.QuestListWindow.ToLayoutElement(
            () => { if (MapModule.Configuration.Quests.DrawSettings()) MapModule.Configuration.Save(); },
            () => { ResetQuestSettings(); MapModule.Configuration.Save(); }));
        SharedUi.Layout.LayoutHub.Register(new SharedUi.Layout.LayoutElement
        {
            Id = "mapify.minimap",
            HasSample = true,
            Label = "Minimap",
            GetRect = () => plugin.MinimapWindow.LayoutRect(),
            Move = (p, final) => plugin.MinimapWindow.LayoutMove(p, final),
            IsLocked = () => MapModule.Configuration.MinimapLocked,
            SetLocked = v => { MapModule.Configuration.MinimapLocked = v; MapModule.Configuration.Save(); },
            IsVisible = () => MapModule.Configuration.MinimapEnabled,
            SetVisible = v => { MapModule.Configuration.MinimapEnabled = v; MapModule.Configuration.Save(); },
            WindowName = "###MapPlusMinimap",
            // Layout-Editor (Bereich HUD): ein Eintrag mit der Spiel-Minimap, Anzeige Original / Mapify / Aus
            Replaces = new[] { "_NaviMap" },
            // Skalierung = Größenregler der Minimap (220 px = 100 %)
            GetScale = () => MapModule.Configuration.MinimapSize / 220f,
            SetScale = (s, final) =>
            {
                MapModule.Configuration.MinimapSize = MathF.Round(Math.Clamp(s * 220f, 120f, 500f));
                if (final) MapModule.Configuration.Save();
            },
            MinScale = 120f / 220f,
            MaxScale = 500f / 220f,
            DrawSettings = () => { if (DrawMinimapSettings(MapModule.Configuration)) MapModule.Configuration.Save(); },
            ResetSettings = () => { ResetPage((int)Page.Minimap); Simplify.Hud.ColorLevels.ResetAll("mapify.minimap"); MapModule.Configuration.Save(); },
        });
        SharedUi.Layout.LayoutHub.Register(new SharedUi.Layout.LayoutElement
        {
            Id = "mapify.compass",
            HasSample = true,
            Label = "Kompassleiste",
            GetRect = CompassWindow.LayoutRect,
            Move = CompassWindow.LayoutMove,
            IsLocked = () => MapModule.Configuration.CompassLocked,
            SetLocked = v => { MapModule.Configuration.CompassLocked = v; MapModule.Configuration.Save(); },
            IsVisible = () => MapModule.Configuration.CompassEnabled,
            SetVisible = v => { MapModule.Configuration.CompassEnabled = v; MapModule.Configuration.Save(); },
            WindowName = "###MapifyCompass",
            GetScale = () => MapModule.Configuration.CompassScale,
            SetScale = (s, final) =>
            {
                MapModule.Configuration.CompassScale = s;
                if (final) MapModule.Configuration.Save();
            },
            DrawSettings = () => { if (DrawCompassSettings(MapModule.Configuration)) MapModule.Configuration.Save(); },
            ResetSettings = () => { ResetPage((int)Page.Kompass); Simplify.Hud.ColorLevels.ResetAll("mapify.compass"); MapModule.Configuration.Save(); },
        });
        SharedUi.Layout.LayoutHub.Register(new SharedUi.Layout.LayoutElement
        {
            Id = "mapify.map",
            HasSample = true,
            Label = "Große Karte",
            Area = MapArea,
            GetRect = () => plugin.MapWindow.LayoutRect(),
            Move = (p, _) => plugin.MapWindow.LayoutMove(p, true),
            // Vollbild gilt als gesperrt; Entsperren beendet das Vollbild.
            IsLocked = () => MapModule.Configuration.MapLocked || MapModule.Configuration.MapFullscreen,
            SetLocked = v =>
            {
                if (!v) MapModule.Configuration.MapFullscreen = false;
                MapModule.Configuration.MapLocked = v;
                MapModule.Configuration.Save();
            },
            IsVisible = () => MapModule.Configuration.MapEnabled,
            WindowName = "###MapPlusMap",
            GetScale = () => plugin.MapWindow.LayoutScale(),
            SetScale = (s, final) => plugin.MapWindow.LayoutSetScale(s, final),
            MinScale = 0.35f,
            MaxScale = 4f,
            DrawSettings = () => { if (DrawMapSettings(MapModule.Configuration)) MapModule.Configuration.Save(); },
            ResetSettings = () =>
            {
                if (NewDefaultConfig() is Configuration def) ConfigReset.Copy(MapModule.Configuration, def, MapPanelProperties);
                Simplify.Hud.ColorLevels.ResetAll("mapify.map");
                MapModule.Configuration.Save();
            },
        });
    }

    private static Configuration NewDefaultConfig() => new();

    /// <summary>Zurücksetzen einer Panel-Gruppe (jede Gruppe einzeln, Knopf oben = ganzes Element).</summary>
    private static void MapReset(params string[] names)
    {
        ConfigReset.Copy(MapModule.Configuration, NewDefaultConfig(), names);
        MapModule.Configuration.Save();
    }

    /// <summary>Einstellungen einer früheren Mapify-Seite auf Standard setzen (Panels „Zurücksetzen“).</summary>
    private static void ResetPage(int index)
    {
        if (PageProperties(index) is { Length: > 0 } names)
            ConfigReset.Copy(MapModule.Configuration, NewDefaultConfig(), names);
    }

    /// <summary>Seite „Symbole“ zurücksetzen.</summary>
    public static void ResetSymbols() => ResetPage((int)Page.Symbole);

    /// <summary>Einstellungen je Seite (für „Standardeinstellungen zurücksetzen“ und den Verlauf).</summary>
    private static string[]? PageProperties(int index) => (Page)index switch
    {
        Page.Allgemein => new[]
        {
            nameof(Configuration.HideNativeMinimap), nameof(Configuration.PlayerMarkerColor), nameof(Configuration.PlayerMarkerColorSlot),
            nameof(Configuration.PlayerArrowScale), nameof(Configuration.MinimapPlayerArrowScale), nameof(Configuration.PlayerProxyAlpha), nameof(Configuration.IconScale),
            nameof(Configuration.MinimapIconScale), nameof(Configuration.InvertCameraDirection), nameof(Configuration.Layout),
        },
        Page.Karte => new[]
        {
            nameof(Configuration.MapEnabled), nameof(Configuration.ReplaceNativeMap),
            nameof(Configuration.MapFollowPlayer), nameof(Configuration.MapShowCoordinates), nameof(Configuration.MapClampToBounds),
            nameof(Configuration.PlaceNameStyle), nameof(Configuration.PlaceNameScale), nameof(Configuration.PlaceNameFontSlot), nameof(Configuration.ShowIconNames),
            nameof(Configuration.MapFullscreen), nameof(Configuration.MapToolbarTransparent), nameof(Configuration.MapBackgroundAlpha), nameof(Configuration.MapGradient),
            nameof(Configuration.MapFullscreenDim), nameof(Configuration.MapLocked), nameof(Configuration.HighlightOpenedQuest), nameof(Configuration.ShowQuestsOnParentMaps), nameof(Configuration.MapYieldToJournal),
        },
        Page.Minimap => new[]
        {
            nameof(Configuration.MinimapEnabled), nameof(Configuration.MinimapShowZoneName), nameof(Configuration.MinimapShowCoordinates),
            nameof(Configuration.MinimapShape), nameof(Configuration.MinimapCornerRadius), nameof(Configuration.MinimapRotation),
            nameof(Configuration.MinimapSize), nameof(Configuration.MinimapZoom), nameof(Configuration.MinimapAlpha), nameof(Configuration.MinimapGradient),
            nameof(Configuration.MinimapRingMode), nameof(Configuration.MinimapRingShowDistance), nameof(Configuration.MinimapRingShowBand), nameof(Configuration.MinimapLocked),
            nameof(Configuration.MinimapSnap), nameof(Configuration.MinimapAnchor), nameof(Configuration.MinimapOffset),
            nameof(Configuration.MinimapShowInfo), nameof(Configuration.MinimapInfoPosition), nameof(Configuration.MinimapInfoWorld),
            nameof(Configuration.MinimapInfoMovement), nameof(Configuration.MinimapInfoEorzeaTime), nameof(Configuration.MinimapInfoLocalTime),
            nameof(Configuration.MinimapInfoFps), nameof(Configuration.HideNativeServerInfo),
            nameof(Configuration.HideNativeMinimap), nameof(Configuration.PlayerMarkerColor), nameof(Configuration.PlayerMarkerColorSlot), nameof(Configuration.MinimapPlayerArrowScale), nameof(Configuration.MinimapIconScale),
            nameof(Configuration.InvertCameraDirection), nameof(Configuration.MinimapUseMapTheme), nameof(Configuration.MinimapColorTheme), nameof(Configuration.MinimapFrame), nameof(Configuration.FrameColor), nameof(Configuration.FrameColorSlot), nameof(Configuration.FrameThickness), nameof(Configuration.MinimapVignette),
        },
        Page.Kompass => new[]
        {
            nameof(Configuration.CompassEnabled), nameof(Configuration.CompassFollowCamera), nameof(Configuration.CompassWidth),
            nameof(Configuration.CompassOffsetX), nameof(Configuration.CompassOffsetY), nameof(Configuration.CompassFov),
            nameof(Configuration.CompassAlpha), nameof(Configuration.CompassGradient), nameof(Configuration.CompassShowDistance), nameof(Configuration.CompassShowOffscreen),
            nameof(Configuration.CompassLocked), nameof(Configuration.CompassScale),
        },
        Page.Design => new[]
        {
            nameof(Configuration.UiTheme), nameof(Configuration.UiAccent), nameof(Configuration.MapColorTheme),
            nameof(Configuration.MapThemeAccent), nameof(Configuration.MapThemeStrength), nameof(Configuration.MinimapUseMapTheme),
            nameof(Configuration.MinimapColorTheme), nameof(Configuration.MapFrame), nameof(Configuration.MinimapFrame),
            nameof(Configuration.FrameColor), nameof(Configuration.FrameColorSlot), nameof(Configuration.FrameThickness), nameof(Configuration.MapVignette),
            nameof(Configuration.MinimapVignette),
        },
        Page.Auftragsliste => new[] { nameof(Configuration.Quests) },
        Page.Symbole => new[]
        {
            nameof(Configuration.ShowMapMarkers), nameof(Configuration.ShowPlaceNames), nameof(Configuration.ShowQuestMarkers),
            nameof(Configuration.ShowFates), nameof(Configuration.ShowParty), nameof(Configuration.ShowFlag),
            nameof(Configuration.MinimapShowMapMarkers), nameof(Configuration.MinimapShowPlaceNames), nameof(Configuration.MinimapShowQuestMarkers),
            nameof(Configuration.MinimapShowFates), nameof(Configuration.MinimapShowParty), nameof(Configuration.MinimapShowFlag),
            nameof(Configuration.HiddenIconsMap), nameof(Configuration.HiddenIconsMinimap), nameof(Configuration.IconScaleMap),
            nameof(Configuration.IconScaleMinimap), nameof(Configuration.HiddenKindsMap), nameof(Configuration.HiddenKindsMinimap),
            nameof(Configuration.HiddenKindsCompass), nameof(Configuration.LayerScaleMap), nameof(Configuration.LayerScaleMinimap),
            nameof(Configuration.KindScaleMap), nameof(Configuration.KindScaleMinimap), nameof(Configuration.KindScaleCompass),
        },
        _ => null,
    };

    private static float S => ImGuiHelpers.GlobalScale;

    // ------------------------------------------------------------------ Seiten

    /// <summary>Einstellungen der großen Karte (Panel im Layout-Editor, Bereich „Karte“).</summary>
    private bool DrawMapSettings(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("map.behave", FontAwesomeIcon.SlidersH, "Verhalten", null, true, () => MapReset(nameof(Configuration.MapFollowPlayer), nameof(Configuration.HighlightOpenedQuest), nameof(Configuration.ShowQuestsOnParentMaps), nameof(Configuration.MapYieldToJournal), nameof(Configuration.MapShowCoordinates), nameof(Configuration.MapClampToBounds))))
        {
            changed |= Toggle("Spieler standardmäßig verfolgen", () => cfg.MapFollowPlayer, v => cfg.MapFollowPlayer = v);
            changed |= Toggle("Geöffnete Aufträge aufleuchten lassen", () => cfg.HighlightOpenedQuest, v => cfg.HighlightOpenedQuest = v,
                              "Öffnest du einen Auftrag auf der Karte (z. B. aus der Auftragsliste), wird er zentriert und leuchtet auf, auch wenn seine Ebene ausgeblendet ist.");
            changed |= Toggle("Quest-Symbole auf Regions- und Weltkarten", () => cfg.ShowQuestsOnParentMaps, v => cfg.ShowQuestsOnParentMaps = v,
                              "Zeigt die Aufträge der Gebiete auch auf den übergeordneten Karten, an ihrer Stelle in der Gebietsfläche. Welche Arten erscheinen, folgt der Spalte „Karte“ unter „Symbole“.");
            changed |= Toggle("Karte weicht dem Journal aus", () => cfg.MapYieldToJournal, v => cfg.MapYieldToJournal = v,
                              "Solange das Journal des Spiels offen ist, blendet sich die Karte aus (das Spiel zeichnet seine Fenster immer unter Plugin-Fenstern).");
            changed |= Toggle("Koordinaten unter dem Mauszeiger", () => cfg.MapShowCoordinates, v => cfg.MapShowCoordinates = v);
            changed |= Toggle("Ansicht auf die Kartenfläche begrenzen", () => cfg.MapClampToBounds, v => cfg.MapClampToBounds = v,
                              "Man kann nicht über den Kartenrand hinaus verschieben oder herauszoomen, es entsteht kein leerer Rand.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("map.names", FontAwesomeIcon.Font, "Ortsnamen", "Lesbarkeit der Namen auf der Karte (die Minimap nutzt 90 % der Größe).", false, () => MapReset(nameof(Configuration.PlaceNameStyle), nameof(Configuration.PlaceNameFontSlot), nameof(Configuration.PlaceNameScale), nameof(Configuration.ShowIconNames))))
        {
            var pns = (int)cfg.PlaceNameStyle;
            if (Widgets.Choice("Stil", "pnstyle", ref pns, new[] { "Dünne Kontur", "Kräftig (Kontur + Schatten)", "Plakette" }))
            {
                cfg.PlaceNameStyle = (PlaceNameStyle)pns;
                changed = true;
            }

            var pnFonts = new[] { "Spielschrift (Axis)" }.Concat(FontPalette.Slots.Select(x => x.Label)).ToArray();
            var pnf = cfg.PlaceNameFontSlot != null ? Array.FindIndex(FontPalette.Slots, x => x.Id == cfg.PlaceNameFontSlot) + 1 : 0;
            if (Widgets.Combo("Schrift", ref pnf, pnFonts,
                              "Stil aus der gemeinsamen Schriftpalette (Layout-Editor → Schriften): bestimmt Schriftart und Grundgröße. Kontur bzw. Plakette bleiben wie oben gewählt."))
            {
                cfg.PlaceNameFontSlot = pnf <= 0 ? null : FontPalette.Slots[pnf - 1].Id;
                changed = true;
            }

            var pnScale = cfg.PlaceNameScale;
            if (Widgets.Slider("Schriftgröße", ref pnScale, 0.8f, 2.0f, "%.2fx"))
            {
                cfg.PlaceNameScale = pnScale;
                changed = true;
            }

            changed |= Toggle("Namen neben Kartensymbolen", () => cfg.ShowIconNames, v => cfg.ShowIconNames = v,
                              "Zeigt z. B. Ätheryten- und Händlernamen neben dem Symbol, sobald weit genug hineingezoomt ist und kein anderer Name verdeckt wird. Nur wenn die Ebene „Ortsnamen“ an ist.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("map.window", FontAwesomeIcon.WindowMaximize, "Fenster", null, false, () => MapReset(nameof(Configuration.MapFullscreen), nameof(Configuration.MapToolbarTransparent), nameof(Configuration.MapBackgroundAlpha), nameof(Configuration.MapFullscreenDim))))
        {
            changed |= Toggle("Vollbild (Karte bedeckt den ganzen Bildschirm)", () => cfg.MapFullscreen, v => cfg.MapFullscreen = v,
                              "Im Vollbild ist die Karte im Layout-Editor gesperrt. Entsperren beendet das Vollbild.");
            if (!cfg.MapFullscreen)
            {
                var sc = plugin.MapWindow.LayoutScale();
                if (SharedUi.Layout.LayoutHub.ScaleSlider("Größe", ref sc, 0.35f, 4f, "Auch im Layout-Editor an den Rändern und Ecken der Karte einstellbar (100 % = 1000 px breit).", 1000f))
                    plugin.MapWindow.LayoutSetScale(sc, true);
            }

            changed |= Toggle("Leiste oben transparent", () => cfg.MapToolbarTransparent, v => cfg.MapToolbarTransparent = v,
                              "Aus: Die Leiste hat die Fensterfarbe des Designs. An: Die Karte reicht bis an den oberen Rand und scheint durch die Leiste.");
            var alpha = cfg.MapBackgroundAlpha;
            if (Widgets.SliderPercent("Fenster-Deckkraft", ref alpha, 0.2f, 1f))
            {
                cfg.MapBackgroundAlpha = alpha;
                changed = true;
            }

            var dim = cfg.MapFullscreenDim;
            if (Widgets.SliderPercent("Hintergrund im Vollbild", ref dim, 0f, 1f))
            {
                cfg.MapFullscreenDim = dim;
                changed = true;
            }

        }

        Widgets.EndCardGroup();

        changed |= DrawRouteGroup(cfg, "map.route", false);
        changed |= DrawHeightGroup(cfg, "map.height");

        if (Widgets.BeginCardGroup("mapify.map.colors", FontAwesomeIcon.Palette, "Farben", Simplify.Hud.ColorLevels.Summary("mapify.map"), false,
                                   () => { Simplify.Hud.ColorLevels.ResetAll("mapify.map"); Simplify.Plugin.Configuration.Save(); }))
            changed |= Simplify.Hud.ColorLevels.Draw("mapify.map", true);

        Widgets.EndCardGroup();
        changed |= DrawMapLook(cfg);
        return changed;
    }

    /// <summary>Panel „Zurücksetzen“: alles außer Hauptschalter, Position und Sperre.</summary>
    private static void ResetQuestSettings()
    {
        var old = MapModule.Configuration.Quests;
        Simplify.Hud.ColorLevels.ResetAll(Quests.QuestListWindow.LayoutId);
        MapModule.Configuration.Quests = new Quests.QuestListSettings
        {
            Enabled = old.Enabled, Floating = old.Floating, Position = old.Position, Locked = old.Locked,
        };
    }

    /// <summary>Einstellungen der Minimap (Panel im Layout-Editor).</summary>
    private bool DrawMinimapSettings(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("mini.view", FontAwesomeIcon.Eye, "Anzeige", null, true, () => MapReset(nameof(Configuration.MinimapShowZoneName), nameof(Configuration.MinimapShowCoordinates), nameof(Configuration.MinimapShape), nameof(Configuration.MinimapCornerRadius), nameof(Configuration.MinimapRotation), nameof(Configuration.MinimapSize), nameof(Configuration.MinimapZoom), nameof(Configuration.MinimapAlpha))))
        {
            changed |= Toggle("Gebietsname anzeigen", () => cfg.MinimapShowZoneName, v => cfg.MinimapShowZoneName = v);
            changed |= Toggle("Koordinaten anzeigen", () => cfg.MinimapShowCoordinates, v => cfg.MinimapShowCoordinates = v);

            var shape = (int)cfg.MinimapShape;
            if (Widgets.Choice("Form", "shape", ref shape, new[] { "Rund", "Eckig" }))
            {
                cfg.MinimapShape = (MinimapShape)shape;
                changed = true;
            }

            if (cfg.MinimapShape == MinimapShape.Square)
            {
                var radius = cfg.MinimapCornerRadius;
                if (Widgets.Slider("Eckenradius", ref radius, 0f, 80f, "%.0f px"))
                {
                    cfg.MinimapCornerRadius = radius;
                    changed = true;
                }
            }

            var rot = (int)cfg.MinimapRotation;
            if (Widgets.Choice("Ausrichtung", "rot", ref rot, new[] { "Norden oben", "Mit Kamera", "Mit Charakter" }))
            {
                cfg.MinimapRotation = (MinimapRotation)rot;
                changed = true;
            }

            var size = cfg.MinimapSize;
            SharedUi.SizeScopes.InheritLine(SharedUi.SizeScopes.Hud, size / 220f);
            // Größenangaben je nach Vorgabe in Pixeln oder Prozent (100 % = 220 px, wie im Layout-Editor)
            if (SizeUnits.PixelSlider("Größe", ref size, 120f, 500f, 220f, "Auch im Layout-Editor an den Rändern und Ecken der Minimap einstellbar."))
            {
                cfg.MinimapSize = size;
                changed = true;
            }

            var zoom = cfg.MinimapZoom;
            if (Widgets.Slider("Zoom", ref zoom, 0.3f, 6f, "%.2fx"))
            {
                cfg.MinimapZoom = zoom;
                changed = true;
            }

            var alpha = cfg.MinimapAlpha;
            if (Widgets.SliderPercent("Deckkraft", ref alpha, 0.2f, 1f))
            {
                cfg.MinimapAlpha = alpha;
                changed = true;
            }

        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("mini.info", FontAwesomeIcon.InfoCircle, "Info-Zeile", "Angaben wie in der Server-Infoleiste des Spiels, direkt an der Minimap.", false, () => MapReset(nameof(Configuration.MinimapShowInfo), nameof(Configuration.MinimapInfoPosition), nameof(Configuration.MinimapInfoWorld), nameof(Configuration.MinimapInfoMovement), nameof(Configuration.MinimapInfoEorzeaTime), nameof(Configuration.MinimapInfoLocalTime), nameof(Configuration.MinimapInfoFps))))
        {
            changed |= Toggle("Info-Zeile anzeigen", () => cfg.MinimapShowInfo, v => cfg.MinimapShowInfo = v);
            if (cfg.MinimapShowInfo)
            {
                var ip = (int)cfg.MinimapInfoPosition;
                if (Widgets.Choice("Position", "infopos", ref ip, new[] { "Zusammen mit dem Ortsnamen", "Statt des Ortsnamens", "Eigene Leiste über der Minimap" },
                                  "Zusammen: eine Leiste, Ortsname zuerst. Bei Platzmangel wird der Ortsname mit „…“ gekürzt."))
                {
                    cfg.MinimapInfoPosition = (MinimapInfoPosition)ip;
                    changed = true;
                }

                changed |= Toggle("Welt (Server)", () => cfg.MinimapInfoWorld, v => cfg.MinimapInfoWorld = v);
                changed |= Toggle("Gehen / Rennen", () => cfg.MinimapInfoMovement, v => cfg.MinimapInfoMovement = v, "Wie im Original erscheint die Figur nur, solange du gehst.");
                changed |= Toggle("Eorzea-Zeit (OZ)", () => cfg.MinimapInfoEorzeaTime, v => cfg.MinimapInfoEorzeaTime = v);
                changed |= Toggle("Ortszeit (LZ)", () => cfg.MinimapInfoLocalTime, v => cfg.MinimapInfoLocalTime = v);
                changed |= Toggle("Bilder pro Sekunde (FPS)", () => cfg.MinimapInfoFps, v => cfg.MinimapInfoFps = v);
            }


            Widgets.Hint("Ping bzw. Verbindungsqualität stellt das Spiel Plugins nicht zur Verfügung und fehlt daher.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("mini.ring", FontAwesomeIcon.CircleNotch, "Außenrand", "Ein zweiter Rahmen um die Minimap zeigt Ziele außerhalb des Ausschnitts in ihrer Richtung, mit Entfernung.", false, () => MapReset(nameof(Configuration.MinimapRingMode), nameof(Configuration.MinimapRingShowDistance), nameof(Configuration.MinimapRingShowBand))))
        {
            var ring = (int)cfg.MinimapRingMode;
            if (Widgets.Choice("Außenrand", "ring", ref ring, new[] { "Aus", "Automatisch", "Immer" },
                               "Automatisch: nur sichtbar, wenn ein Ziel außerhalb des Ausschnitts liegt oder die Maus über der Minimap ist. Immer: dauerhaft, mit allen Zielen."))
            {
                cfg.MinimapRingMode = (MinimapRingMode)ring;
                changed = true;
            }

            if (cfg.MinimapRingMode != MinimapRingMode.Aus)
            {
                changed |= Toggle("Entfernung anzeigen", () => cfg.MinimapRingShowDistance, v => cfg.MinimapRingShowDistance = v);
                changed |= Toggle("Rahmen des Außenrands zeichnen", () => cfg.MinimapRingShowBand, v => cfg.MinimapRingShowBand = v,
                                  "Aus: Der Außenrand bleibt unsichtbar, nur die Symbole der Ziele mit Richtungspfeil und Entfernung erscheinen um die Minimap.");
            }
            Widgets.Hint("Welche Ziele auf dem Außenrand erscheinen, stellst du unter „Symbole“ in der Spalte „Kompass“ ein.");
        }

        Widgets.EndCardGroup();

        changed |= DrawRouteGroup(cfg, "mini.route", true);
        changed |= DrawHeightGroup(cfg, "mini.height");

        if (Widgets.BeginCardGroup("mapify.minimap.colors", FontAwesomeIcon.Palette, "Farben", Simplify.Hud.ColorLevels.Summary("mapify.minimap"), false,
                                   () => { Simplify.Hud.ColorLevels.ResetAll("mapify.minimap"); Simplify.Plugin.Configuration.Save(); }))
            changed |= Simplify.Hud.ColorLevels.Draw("mapify.minimap", false);

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("mini.pos", FontAwesomeIcon.ArrowsAlt, "Position", null, false, () => MapReset(nameof(Configuration.MinimapLocked), nameof(Configuration.MinimapSnap), nameof(Configuration.MinimapAnchor), nameof(Configuration.MinimapOffset))))
        {
            changed |= Toggle("Position sperren", () => cfg.MinimapLocked, v => cfg.MinimapLocked = v,
                              "Die Minimap lässt sich dann nicht mehr verschieben. Zoomen per Mausrad und Doppelklick funktionieren weiter.");
            changed |= Toggle("An Rändern und Ecken einrasten", () => cfg.MinimapSnap, v => cfg.MinimapSnap = v);
            var anchor = (int)cfg.MinimapAnchor;
            if (Widgets.Combo("Ecke", ref anchor, new[] { "Oben links", "Oben rechts", "Unten links", "Unten rechts" }))
            {
                cfg.MinimapAnchor = (MinimapAnchor)anchor;
                cfg.MinimapOffset = new Vector2(16, 16);
                changed = true;
            }

        }

        Widgets.EndCardGroup();
        changed |= DrawMinimapLook(cfg);
        return changed;
    }

    /// <summary>Einstellungen der Kompassleiste (Panel im Layout-Editor).</summary>
    private bool DrawCompassSettings(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("comp.bar", FontAwesomeIcon.Compass, "Kompassleiste", null, true, () => MapReset(nameof(Configuration.CompassFollowCamera), nameof(Configuration.CompassScale), nameof(Configuration.CompassWidth), nameof(Configuration.CompassOffsetY), nameof(Configuration.CompassFov), nameof(Configuration.CompassAlpha))))
        {
            {
                var dir = cfg.CompassFollowCamera ? 0 : 1;
                if (Widgets.Choice("Ausrichtung", "cdir", ref dir, new[] { "Mit Kamera", "Mit Charakter" }))
                {
                    cfg.CompassFollowCamera = dir == 0;
                    changed = true;
                }

                var k = cfg.CompassScale;
                SharedUi.SizeScopes.InheritLine(SharedUi.SizeScopes.Hud, k);
                if (SharedUi.Layout.LayoutHub.ScaleSlider("Skalierung", ref k, basePixels: SharedUi.Layout.LayoutHub.BaseWidth("mapify.compass")))
                {
                    cfg.CompassScale = k;
                    changed = true;
                }

                var w = cfg.CompassWidth;
                if (Widgets.Slider("Breite", ref w, 200f, 2000f, "%.0f px"))
                {
                    cfg.CompassWidth = w;
                    changed = true;
                }

                var y = cfg.CompassOffsetY;
                if (Widgets.Slider("Abstand von oben", ref y, 0f, 400f, "%.0f px"))
                {
                    cfg.CompassOffsetY = y;
                    changed = true;
                }

                var fov = cfg.CompassFov;
                if (Widgets.Slider("Sichtfeld", ref fov, 90f, 360f, "%.0f°", "Welcher Winkel um die Blickrichtung auf der Leiste Platz hat. 360° = einmal rundherum."))
                {
                    cfg.CompassFov = fov;
                    changed = true;
                }

                var a = cfg.CompassAlpha;
                if (Widgets.SliderPercent("Deckkraft", ref a, 0.1f, 1f))
                {
                    cfg.CompassAlpha = a;
                    changed = true;
                }
            }

        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("mapify.compass.colors", FontAwesomeIcon.Palette, "Farben", Simplify.Hud.ColorLevels.Summary("mapify.compass"), false,
                                   () => { Simplify.Hud.ColorLevels.ResetAll("mapify.compass"); Simplify.Plugin.Configuration.Save(); }))
            changed |= Simplify.Hud.ColorLevels.Draw("mapify.compass", false);

        Widgets.EndCardGroup();

        {
            if (Widgets.BeginCardGroup("comp.targets", FontAwesomeIcon.Crosshairs, "Ziele", null, false, () => MapReset(nameof(Configuration.CompassShowDistance), nameof(Configuration.CompassShowOffscreen))))
            {
                changed |= Toggle("Entfernung anzeigen", () => cfg.CompassShowDistance, v => cfg.CompassShowDistance = v,
                                  "Entfernung in Yalm unter dem Ziel. Ob ein Ziel höher oder tiefer liegt, zeigt der Pfeil am Symbol (Gruppe „Höhe“).");
                changed |= Toggle("Ziele außerhalb des Sichtfelds am Rand zeigen", () => cfg.CompassShowOffscreen, v => cfg.CompassShowOffscreen = v);
            }

            Widgets.EndCardGroup();
        }

        changed |= DrawHeightGroup(cfg, "comp.height");

        Widgets.Hint("Welche Ziele erscheinen, stellst du unter „Symbole“ in der Spalte „Kompass“ ein. Sie gilt für die Kompassleiste und den Außenrand der Minimap.");
        return changed;
    }

    /// <summary>Zeilen der Ebenen-Liste: Hauptschalter (Layer) und darunter eingerückte Marker-Arten.</summary>
    private static readonly (MapLayer? Layer, MarkerKind? Kind, string Label, string? Tip)[] LayerRows =
    {
        (MapLayer.MapMarkers, null, "Kartensymbole", "Ätheryten, Händler, Gilden … (einzelne Symbole siehe unten)"),
        (MapLayer.PlaceNames, null, "Ortsnamen", null),
        (MapLayer.QuestMarkers, null, "Quest- und Event-Marker", "Hauptschalter für alle Quest- und Event-Arten darunter."),
        (null, MarkerKind.Hauptszenario, "", null),
        (null, MarkerKind.Nebenauftrag, "", null),
        (null, MarkerKind.Funktionsauftrag, "", null),
        (null, MarkerKind.KlassenJob, "", null),
        (null, MarkerKind.Freibrief, "", null),
        (null, MarkerKind.Gildenauftrag, "", null),
        (null, MarkerKind.Grossgesellschaft, "", null),
        (null, MarkerKind.Volksstamm, "", null),
        (null, MarkerKind.Saisonal, "", null),
        (null, MarkerKind.Wiederholbar, "", null),
        (null, MarkerKind.SonstigesEvent, "", null),
        (MapLayer.Fates, MarkerKind.Fate, "FATEs", null),
        (MapLayer.Party, MarkerKind.Gruppe, "Gruppenmitglieder", null),
        (MapLayer.Flag, MarkerKind.Flagge, "Flagge", null),
    };

    // Spalten der Ebenen-Liste ([Schalter][Größe] je Spalte), Abstand vom rechten Rand
    private static float LayerCol => MathF.Max(ImGui.GetFrameHeight() * 0.82f * 1.8f + 6f * S + Widgets.ScaleChipWidth,
                                               ImGui.CalcTextSize(Loc.T("Minimap")).X) + 10f * S;

    /// <summary>Kleines Symbol (oder Punkt) vor einer Marker-Art.</summary>
    private static void KindIcon(MarkerKinds.Info info, float size)
    {
        var pos = ImGui.GetCursorScreenPos();
        if (info.SampleIcon == MapRenderer.FlagIconId)
        {
            ImGui.Dummy(new Vector2(size));
            MapRenderer.DrawTargetMarker(ImGui.GetWindowDrawList(), pos + new Vector2(size / 2f), size);
            return;
        }

        if (info.SampleIcon != 0 && MapModule.TextureProvider.TryGetFromGameIcon(new GameIconLookup(info.SampleIcon), out var tex)
            && tex.GetWrapOrDefault() is { } wrap)
        {
            ImGui.Image(wrap.Handle, new Vector2(size));
            return;
        }

        ImGui.Dummy(new Vector2(size));
        var dl = ImGui.GetWindowDrawList();
        var c = pos + new Vector2(size / 2f);
        var col = info.Kind == MarkerKind.Gruppe ? new Vector4(0.35f, 0.75f, 1f, 1f) : Theme.P.TextDim;
        dl.AddCircleFilled(c, size * 0.24f, Theme.U32(new Vector4(0, 0, 0, 0.8f)), 16);
        dl.AddCircleFilled(c, size * 0.18f, Theme.U32(col), 16);
    }

    private static bool DrawLayers(Configuration cfg)
    {
        var changed = false;
        var col = LayerCol;
        float X(int c) => col * (3 - c); // 0 = Karte, 1 = Minimap, 2 = Kompass

        Widgets.Section("Ebenen",
                        "Ganze Gruppen getrennt für Karte, Minimap und Kompass ein- oder ausblenden und vergrößern. Je Spalte: Schalter = anzeigen, Knopf daneben = Größe. Hauptszenario, Neben- und Funktionsaufträge werden sicher erkannt, die übrigen Arten anhand ihres Symbols.");
        Widgets.BeginCard();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
        var y = ImGui.GetCursorPosY();
        ImGui.TextUnformatted(Loc.T("Name"));
        string[] heads = { "Karte", "Minimap", "Kompass" };
        for (var c = 0; c < 3; c++)
        {
            Widgets.SameLineAtRight(X(c));
            ImGui.SetCursorPosY(y);
            ImGui.TextUnformatted(Loc.T(heads[c]));
        }

        ImGui.PopStyleColor();

        var iconSz = ImGui.GetFrameHeight();
        var questOnMap = cfg.ShowLayer(MapLayer.QuestMarkers, false);
        var questOnMini = cfg.ShowLayer(MapLayer.QuestMarkers, true);
        foreach (var (layer, kind, label, tip) in LayerRows)
        {
            var info = kind is { } k0 ? MarkerKinds.Get(k0) : null;
            var sub = layer == null; // eingerückte Quest-Art
            if (sub) ImGui.Indent(22f * S);
            if (info != null)
            {
                KindIcon(info, iconSz);
                ImGui.SameLine(0, 6f * S);
            }

            ImGui.AlignTextToFramePadding();
            var text = Loc.T(label.Length > 0 ? label : info!.Name);
            var dim = sub && !questOnMap && !questOnMini;
            if (dim) ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
            var nameW = Widgets.RightEdge - X(0) - 10f * S - ImGui.GetCursorScreenPos().X;
            ImGui.TextUnformatted(Widgets.Ellipsize(text, nameW));
            if (dim) ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                var t = tip != null ? Loc.T(tip) : text;
                if (dim) t += "\n" + Loc.T("Der Hauptschalter „Quest- und Event-Marker“ ist für Karte und Minimap aus.");
                if (t != text || dim) Widgets.Tooltip(t);
                else if (Widgets.Ellipsize(text, nameW) != text) Widgets.Tooltip(text);
            }

            if (sub) ImGui.Unindent(22f * S);

            for (var c = 0; c < 3; c++)
            {
                var surface = (MarkerSurface)c;
                Widgets.SameLineAtRight(X(c));
                if (c == 2)
                {
                    // Kompass: nur Marker-Arten
                    if (kind is not { } kc)
                    {
                        ImGui.AlignTextToFramePadding();
                        ImGui.TextDisabled("–");
                        continue;
                    }

                    var vc = cfg.KindVisible(kc, surface);
                    if (Widgets.MiniToggle($"lk{kc}", ref vc))
                    {
                        cfg.SetKindVisible(kc, surface, vc);
                        changed = true;
                    }

                    ImGui.SameLine(0, 6f * S);
                    var sc = cfg.KindScale(kc, surface);
                    if (Widgets.ScaleChip($"lsk{kc}", ref sc, tooltip: "Größe im Kompass und am Außenrand"))
                    {
                        cfg.SetKindScale(kc, surface, sc);
                        changed = true;
                    }

                    continue;
                }

                var minimap = c == 1;
                bool v;
                if (layer is { } l)
                    v = cfg.ShowLayer(l, minimap) && (kind is not { } kk || cfg.KindVisible(kk, surface));
                else
                    v = cfg.KindVisible(kind!.Value, surface);
                if (Widgets.MiniToggle($"l{c}{layer}{kind}", ref v))
                {
                    if (layer is { } l2) cfg.SetLayer(l2, minimap, v);
                    if (kind is { } k2 && (layer == null || v)) cfg.SetKindVisible(k2, surface, v);
                    changed = true;
                }

                // Größe: Marker-Arten je Art, reine Ebenen (Kartensymbole, Ortsnamen, Quest-Hauptschalter) je Ebene
                ImGui.SameLine(0, 6f * S);
                var tipSize = minimap ? "Größe auf der Minimap" : "Größe auf der Karte";
                if (kind is { } k3)
                {
                    var f = cfg.KindScale(k3, surface);
                    if (Widgets.ScaleChip($"ls{c}{k3}", ref f, tooltip: tipSize))
                    {
                        cfg.SetKindScale(k3, surface, f);
                        changed = true;
                    }
                }
                else if (layer is { } l3)
                {
                    var f = cfg.LayerScale(l3, minimap);
                    if (Widgets.ScaleChip($"ls{c}{l3}", ref f, tooltip: tipSize))
                    {
                        cfg.SetLayerScale(l3, minimap, f);
                        changed = true;
                    }
                }
            }
        }

        Widgets.EndCard();
        return changed;
    }

    // Spalten der Symbol-Liste, Abstand vom rechten Rand: [Schalter][Größe]
    private static float ColWidth => ImGui.GetFrameHeight() * 0.82f * 1.8f + 6f * S + Widgets.ScaleChipWidth;
    private static float ColMini => ColWidth + 4f * S;
    private static float ColMap => ColMini * 2f + 8f * S;

    private bool DrawIcons(Configuration cfg)
    {
        var changed = false;
        var width = ImGui.GetContentRegionAvail().X;

        void HeaderRow()
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
            var y = ImGui.GetCursorPosY();
            ImGui.TextUnformatted(Loc.T("Name"));
            Widgets.SameLineAtRight(ColMap);
            ImGui.SetCursorPosY(y);
            ImGui.TextUnformatted(Loc.T("Karte"));
            Widgets.SameLineAtRight(ColMini);
            ImGui.SetCursorPosY(y);
            ImGui.TextUnformatted(Loc.T("Minimap"));
            ImGui.PopStyleColor();
        }

        changed |= DrawLayers(cfg);

        Widgets.Section("Einzelne Symbole",
                        "Alle Symbole der Kartenlegende sowie Quest- und FATE-Symbole, die dir unterwegs begegnet sind. Je Spalte: Schalter = anzeigen, Knopf daneben = Größe dieses Symbols.");
        var all = IconRegistry.All(cfg);
        var filtered = all.Where(i => iconSearch.Length == 0
                                      || i.Name.Contains(iconSearch, StringComparison.OrdinalIgnoreCase)
                                      || i.IconId.ToString() == iconSearch).ToList();
        ImGui.SetNextItemWidth(MathF.Max(120f * S, width - 250f * S));
        SharedUi.Widgets.InputHint("##iconsearch", Loc.T("Suchen …"), ref iconSearch, 64);
        ImGui.SameLine();
        if (SharedUi.Widgets.Button(Loc.T("Alle zeigen") + "##showall"))
        {
            foreach (var i in filtered)
            {
                cfg.HiddenIconsMap.Remove(i.IconId);
                cfg.HiddenIconsMinimap.Remove(i.IconId);
            }

            changed = true;
        }

        ImGui.SameLine();
        if (SharedUi.Widgets.Button(Loc.T("Alle ausblenden") + "##hideall"))
        {
            foreach (var i in filtered)
            {
                cfg.HiddenIconsMap.Add(i.IconId);
                cfg.HiddenIconsMinimap.Add(i.IconId);
            }

            changed = true;
        }

        ImGui.Dummy(new Vector2(0, 4f * S));
        Widgets.BeginCard();
        HeaderRow();
        IconCategory? lastCat = null;
        var iconSz = ImGui.GetFrameHeight();
        foreach (var info in filtered)
        {
            if (lastCat != info.Category)
            {
                lastCat = info.Category;
                ImGui.Dummy(new Vector2(0, 2f * S));
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
                ImGui.TextUnformatted(Loc.T(info.Category switch
                {
                    IconCategory.Quest => "Quests und Events",
                    IconCategory.Fate => "FATEs",
                    _ => "Kartensymbole",
                }));
                ImGui.PopStyleColor();
            }

            var wrap = info.IconId == MapRenderer.FlagIconId ? null
                       : MapModule.TextureProvider.TryGetFromGameIcon(new GameIconLookup(info.IconId), out var iconTex) ? iconTex.GetWrapOrDefault() : null;
            if (info.IconId == MapRenderer.FlagIconId)
            {
                var ip = ImGui.GetCursorScreenPos();
                ImGui.Dummy(new Vector2(iconSz));
                MapRenderer.DrawTargetMarker(ImGui.GetWindowDrawList(), ip + new Vector2(iconSz / 2f), iconSz);
            }
            else if (wrap != null) ImGui.Image(wrap.Handle, new Vector2(iconSz));
            else ImGui.Dummy(new Vector2(iconSz));
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            var nameW = Widgets.RightEdge - ColMap - 10f * S - ImGui.GetCursorScreenPos().X;
            var shownName = DisplayName(info.Name);
            ImGui.TextUnformatted(Widgets.Ellipsize(shownName, nameW));
            if (ImGui.IsItemHovered()) Widgets.Tooltip($"{shownName}\n{Loc.T("Symbol-ID")} {info.IconId}");

            Widgets.SameLineAtRight(ColMap);
            var vMap = cfg.IconVisible(info.IconId, false);
            if (Widgets.MiniToggle($"im{info.IconId}", ref vMap))
            {
                if (vMap) cfg.HiddenIconsMap.Remove(info.IconId);
                else cfg.HiddenIconsMap.Add(info.IconId);
                changed = true;
            }

            ImGui.SameLine(0, 6f * S);
            var fMap = cfg.IconSizeFactor(info.IconId, false);
            if (Widgets.ScaleChip($"m{info.IconId}", ref fMap, tooltip: "Größe auf der Karte"))
            {
                cfg.SetIconSizeFactor(info.IconId, false, fMap);
                changed = true;
            }

            Widgets.SameLineAtRight(ColMini);
            var vMini = cfg.IconVisible(info.IconId, true);
            if (Widgets.MiniToggle($"in{info.IconId}", ref vMini))
            {
                if (vMini) cfg.HiddenIconsMinimap.Remove(info.IconId);
                else cfg.HiddenIconsMinimap.Add(info.IconId);
                changed = true;
            }

            ImGui.SameLine(0, 6f * S);
            var fMini = cfg.IconSizeFactor(info.IconId, true);
            if (Widgets.ScaleChip($"n{info.IconId}", ref fMini, tooltip: "Größe auf der Minimap"))
            {
                cfg.SetIconSizeFactor(info.IconId, true, fMini);
                changed = true;
            }
        }

        if (filtered.Count == 0)
            Widgets.Hint("Keine Symbole gefunden.");
        Widgets.EndCard();
        return changed;
    }

    // ------------------------------------------------------------------ Helfer

    private static bool Near(Vector4 a, Vector4 b) => Widgets.Near(a, b);

    /// <summary>Allgemeine Symbolnamen aus <see cref="IconRegistry"/> übersetzen (Namen aus den Spieldaten bleiben).</summary>
    private static string DisplayName(string name)
    {
        if (!Loc.English) return name;
        const string quest = "Quest-/Event-Symbol";
        if (name == quest) return Loc.T(quest);
        if (name.StartsWith(quest + " (z. B. ", StringComparison.Ordinal))
            return "Quest/event icon (e.g. " + name[(quest.Length + 8)..];
        if (name.StartsWith("Symbol ", StringComparison.Ordinal) && uint.TryParse(name[7..], out _))
            return "Icon " + name[7..];
        return Loc.T(name);
    }

    private static readonly string[] HeightProps =
    {
        nameof(Configuration.HeightArrows), nameof(Configuration.HeightArrowThreshold), nameof(Configuration.HeightArrowsOnMap),
        nameof(Configuration.HeightArrowsOnMinimap), nameof(Configuration.HeightArrowsOnCompass), nameof(Configuration.HeightArrowScale),
        nameof(Configuration.HeightArrowColor), nameof(Configuration.HeightArrowColorSlot),
    };

    /// <summary>
    /// Gruppe „Höhe“ im Panel der Karte, der Minimap und des Kompasses: Pfeil an Symbolen, die deutlich höher oder tiefer
    /// liegen. Eine gemeinsame Einstellung.
    /// </summary>
    private static bool DrawHeightGroup(Configuration cfg, string id)
    {
        var changed = false;
        var summary = cfg.HeightArrows ? $"{SharedUi.Loc.T("ab")} {cfg.HeightArrowThreshold:0} Yalm" : SharedUi.Loc.T("Aus");
        if (Widgets.BeginCardGroup(id, FontAwesomeIcon.ArrowsAltV, "Höhe",
                                   "Kleiner Pfeil am Symbol, wenn ein Ziel deutlich höher oder tiefer liegt als du. Gilt für Karte, Minimap und Kompass gemeinsam.",
                                   false, () => MapReset(HeightProps), summary))
        {
            changed |= Toggle("Höhenpfeile an Symbolen", () => cfg.HeightArrows, v => cfg.HeightArrows = v,
                              "Gilt für Aufträge, FATEs, Gruppenmitglieder und markierte Symbole. Kartensymbole aus den Spieldaten und die Flagge haben keine Höhe.");
            if (cfg.HeightArrows)
            {
                var th = cfg.HeightArrowThreshold;
                if (Widgets.Slider("Ab Höhenunterschied", ref th, 3f, 40f, "%.0f Yalm",
                                   "Erst ab diesem Unterschied erscheint der Pfeil. Ein Stockwerk sind etwa 4 bis 6 Yalm."))
                {
                    cfg.HeightArrowThreshold = MathF.Round(th);
                    changed = true;
                }

                changed |= Toggle("Auf der großen Karte", () => cfg.HeightArrowsOnMap, v => cfg.HeightArrowsOnMap = v);
                changed |= Toggle("Auf der Minimap und dem Außenrand", () => cfg.HeightArrowsOnMinimap, v => cfg.HeightArrowsOnMinimap = v);
                changed |= Toggle("Auf dem Kompass", () => cfg.HeightArrowsOnCompass, v => cfg.HeightArrowsOnCompass = v);

                var scale = cfg.HeightArrowScale;
                if (Widgets.Slider("Pfeilgröße", ref scale, 0.5f, 2.5f, "%.1fx"))
                {
                    cfg.HeightArrowScale = scale;
                    changed = true;
                }

                var col = cfg.HeightArrowColor;
                var slot = cfg.HeightArrowColorSlot;
                if (Widgets.ColorSlotRow("Pfeilfarbe", ref slot, ref col, alpha: true))
                {
                    cfg.HeightArrowColor = col;
                    cfg.HeightArrowColorSlot = slot;
                    changed = true;
                }
            }
        }

        Widgets.EndCardGroup();
        return changed;
    }

    private static readonly string[] RouteProps =
    {
        nameof(Configuration.NavRouteEnabled), nameof(Configuration.NavRouteOnMap), nameof(Configuration.NavRouteOnMinimap),
        nameof(Configuration.NavRouteToolbar), nameof(Configuration.NavRouteAnimated), nameof(Configuration.NavRouteFly),
        nameof(Configuration.NavRouteInterval), nameof(Configuration.NavRouteWidth), nameof(Configuration.NavRouteColor),
        nameof(Configuration.NavRouteColorSlot),
    };

    /// <summary>
    /// Gruppe „Wegweisung“ (vnavmesh) im Panel der Karte und der Minimap: eine gemeinsame Einstellung.
    /// Fehlt vnavmesh, steht oben der ausführliche Hinweis mit Repo-Adresse; die Gruppe ist dann anfangs offen.
    /// </summary>
    private static bool DrawRouteGroup(Configuration cfg, string id, bool minimap)
    {
        var changed = false;
        var summary = !NavRoute.Installed ? SharedUi.Loc.T("vnavmesh fehlt") : cfg.NavRouteEnabled ? SharedUi.Loc.T("An") : SharedUi.Loc.T("Aus");
        if (Widgets.BeginCardGroup(id, FontAwesomeIcon.Route, "Wegweisung (vnavmesh)",
                                   "Zeigt den Laufweg zur Flagge bzw. zum per Mittelklick markierten Symbol als Linie auf Karte und Minimap. Simplify läuft nicht selbst.",
                                   !NavRoute.Installed, () => MapReset(RouteProps), summary))
        {
            changed |= NavRoute.DrawInfo(true);
            ImGui.Dummy(new Vector2(0, 6f * S));
            changed |= Toggle("Wegweisung", () => cfg.NavRouteEnabled, v => cfg.NavRouteEnabled = v,
                              "Hat das markierte Symbol Vorrang vor der Flagge. Der Weg wird nur in dem Gebiet gezeigt, in dem du gerade bist.");
            if (cfg.NavRouteEnabled)
            {
                changed |= Toggle("Auf der großen Karte", () => cfg.NavRouteOnMap, v => cfg.NavRouteOnMap = v);
                changed |= Toggle("Auf der Minimap", () => cfg.NavRouteOnMinimap, v => cfg.NavRouteOnMinimap = v);
                changed |= Toggle("Zustand in der Kartenleiste", () => cfg.NavRouteToolbar, v => cfg.NavRouteToolbar = v,
                                  "Plakette oben in der großen Karte: Restweg, Ladezustand des Navmesh oder der Hinweis, dass vnavmesh fehlt.");
                changed |= Toggle("Laufende Punkte", () => cfg.NavRouteAnimated, v => cfg.NavRouteAnimated = v,
                                  "Helle Punkte wandern in Laufrichtung über die Linie.");
                changed |= Toggle("Flugweg beim Fliegen", () => cfg.NavRouteFly, v => cfg.NavRouteFly = v,
                                  "Fliegst oder tauchst du, wird der Weg durch die Luft bzw. das Wasser berechnet.");
                var col = cfg.NavRouteColor;
                var slot = cfg.NavRouteColorSlot;
                if (Widgets.ColorSlotRow("Farbe der Linie", ref slot, ref col, alpha: true))
                {
                    cfg.NavRouteColor = col;
                    cfg.NavRouteColorSlot = slot;
                    changed = true;
                }

                var width = cfg.NavRouteWidth;
                if (Widgets.Slider("Linienstärke", ref width, 0.5f, 3f, "%.1fx"))
                {
                    cfg.NavRouteWidth = width;
                    changed = true;
                }

                var interval = cfg.NavRouteInterval;
                if (Widgets.Slider("Neu berechnen alle", ref interval, 0.5f, 5f, "%.1f s",
                                   "Frühestens so oft wird der Weg neu angefragt, und nur, wenn du dich bewegt hast oder vom Weg abweichst."))
                {
                    cfg.NavRouteInterval = interval;
                    changed = true;
                }
            }
        }

        Widgets.EndCardGroup();
        return changed;
    }

    private static bool Toggle(string label, Func<bool> get, Action<bool> set, string? tooltip = null)
    {
        var v = get();
        if (!Widgets.Toggle(label, ref v, tooltip)) return false;
        set(v);
        return true;
    }
}
