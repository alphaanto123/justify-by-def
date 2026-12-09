using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SharedUi.Layout;
using Simplify.Hud;

namespace Simplify.Windows;

/// <summary>Einstellungen im gemeinsamen Design (wie Mapify und Immerseify).</summary>
public sealed class ConfigWindow : ModernWindow
{
    private readonly Plugin plugin;

    private static readonly (FontAwesomeIcon Icon, string Label)[] PageList =
    {
        // Kommandoleisten, Vitalleisten, Erfahrung und Spiel-UI laufen nur noch über den Layout-Editor
        (FontAwesomeIcon.SlidersH, "Allgemein"),
        (FontAwesomeIcon.WindowRestore, "Fenster"),
        // Ebenen und Symbole von Karte, Minimap und Kompass (eigener Reiter)
        (FontAwesomeIcon.MapMarkerAlt, "Symbole"),
        // Eigene Tastenkürzel
        (FontAwesomeIcon.Keyboard, "Tastenkürzel"),
    };

    /// <summary>Eigenschaften der Konfiguration je Seite (für „Standard wiederherstellen“ und den Änderungsverlauf).</summary>
    private static readonly string[][] PagePropertyList =
    {
        new[]
        {
            nameof(Configuration.Enabled), nameof(Configuration.HideInCutscenes), nameof(Configuration.NativeLayoutEnabled), nameof(Configuration.HudLayoutUseEditor), nameof(Configuration.NativeHidden), nameof(Configuration.LayoutSettings),
            nameof(Configuration.Language), nameof(Configuration.UiTheme), nameof(Configuration.UiAccent),
            nameof(Configuration.HudLayoutHideInactive),
        },
        new[] {nameof(Configuration.Journal) },
        // Seite „Symbole“: Einstellungen liegen in Configuration.Map (eigenes Zurücksetzen, siehe ResetPage)
        new[] { nameof(Configuration.Map) },
        new[] { nameof(Configuration.Hotkeys) },
    };

    /// <summary>Eigenschaften der früheren Seiten (Kommandoleisten, Vitals, Erfahrung, Spiel-UI): nur noch für den Änderungsverlauf, eingestellt im Layout-Editor.</summary>
    private static readonly string[] EditorProperties =
    {
        nameof(Configuration.TextCooldown), nameof(Configuration.TextKeybind), nameof(Configuration.TextCharges), nameof(Configuration.TextStatusTimer),
            nameof(Configuration.HotbarsEnabled), nameof(Configuration.HotbarForm), nameof(Configuration.Bars), nameof(Configuration.CombinedRows),
            nameof(Configuration.CombinedVitals), nameof(Configuration.CombinedExp), nameof(Configuration.CombinedLimitBreak), nameof(Configuration.CombinedGil),
            nameof(Configuration.CombinedPanel), nameof(Configuration.CombinedStatus), nameof(Configuration.StatusBuffArea),
            nameof(Configuration.StatusDebuffArea), nameof(Configuration.StatusOtherArea), nameof(Configuration.StatusIconSize),
            nameof(Configuration.StatusSideColumns), nameof(Configuration.StatusTopRows), nameof(Configuration.StatusShowTimer),
            nameof(Configuration.StatusShowPlaceholder), nameof(Configuration.HideNativeStatus), nameof(Configuration.SlotSize), nameof(Configuration.SlotSpacing), nameof(Configuration.SlotRounding),
            nameof(Configuration.ShowEmptySlots), nameof(Configuration.ShowProcGlow), nameof(Configuration.DimUnusable), nameof(Configuration.HideNativeHotbars), nameof(Configuration.HudLayoutHideInactive),
            nameof(Configuration.FlashEnabled), nameof(Configuration.FlashStyle), nameof(Configuration.FlashDuration),
            nameof(Configuration.FlashStrength), nameof(Configuration.FlashColor), nameof(Configuration.FlashWhileHeld),
            nameof(Configuration.ShowImmersifySprintKey),nameof(Configuration.TextVitalsLabel), nameof(Configuration.TextVitalsValue), nameof(Configuration.VitalsText), nameof(Configuration.VitalsNumberFormat), nameof(Configuration.VitalsValueAlign),
            nameof(Configuration.VitalsEnabled), nameof(Configuration.HideNativeVitals), nameof(Configuration.HideNativeLimitBreak), nameof(Configuration.Ring),
            nameof(Configuration.VitalsLayout), nameof(Configuration.VitalsWidth), nameof(Configuration.VitalsBarHeight), nameof(Configuration.VitalsSpacing),
            nameof(Configuration.VitalsRounding), nameof(Configuration.VitalsBackgroundAlpha), nameof(Configuration.VitalsShowShield),
            nameof(Configuration.VitalsDamageTrail), nameof(Configuration.VitalsGloss), nameof(Configuration.VitalsShowLimitBreak),
            nameof(Configuration.VitalsLimitBreakAlways), nameof(Configuration.VitalsShowResource), nameof(Configuration.ColorHp), nameof(Configuration.ColorHpSlot),
            nameof(Configuration.ColorHpLow), nameof(Configuration.ColorHpLowSlot), nameof(Configuration.HpLowThreshold), nameof(Configuration.ColorShield), nameof(Configuration.ColorShieldSlot), nameof(Configuration.ColorMp), nameof(Configuration.ColorMpSlot),
            nameof(Configuration.ColorGp), nameof(Configuration.ColorGpSlot), nameof(Configuration.ColorCp), nameof(Configuration.ColorCpSlot), nameof(Configuration.ColorLimitBreak), nameof(Configuration.ColorLimitBreakSlot), nameof(Configuration.ColorTrail), nameof(Configuration.ColorTrailSlot),nameof(Configuration.TextExpLevel), nameof(Configuration.TextExpValue), nameof(Configuration.ExpNumberFormat),
            nameof(Configuration.ExpEnabled), nameof(Configuration.HideNativeExp), nameof(Configuration.ExpWidth), nameof(Configuration.ExpHeight),
            nameof(Configuration.ExpShowRested), nameof(Configuration.ColorExp), nameof(Configuration.ColorExpSlot), nameof(Configuration.ColorRested), nameof(Configuration.ColorRestedSlot),nameof(Configuration.GameUi), nameof(Configuration.Map)
    };

    /// <summary>Seite, auf der eine Eigenschaft eingestellt wird (für den Änderungsverlauf).</summary>
    private static string? PageOfProperty(string name)
    {
        for (var i = 0; i < PagePropertyList.Length; i++)
            if (Array.IndexOf(PagePropertyList[i], name) >= 0)
                return PageList[i].Label;
        return Array.IndexOf(EditorProperties, name) >= 0 ? "Layout-Editor" : null;
    }

    private static readonly int[] ColumnValues = { 12, 6, 4, 3, 2, 1 };
    private static readonly string[] ColumnNames = { "12 × 1", "6 × 2", "4 × 3", "3 × 4", "2 × 6", "1 × 12" };

    public ConfigWindow(Plugin plugin) : base("Simplify – Einstellungen###SimplifyConfig", "Simplify", FontAwesomeIcon.ThLarge)
    {
        this.plugin = plugin;
        Size = new Vector2(760, 600);
        Theme.Settings = () => (Plugin.Configuration.UiTheme, Plugin.Configuration.UiAccent);
        Loc.Setting = () => Plugin.Configuration.Language;
        Loc.AutoLanguage = () => Plugin.PluginInterface.UiLanguage;
        Loc.Add(SimplifyText.English);
        Loc.Add(Hud.Cards.CardText.English);
        HudWindow.SettingsDrawer = DrawElementSettings;
        HudWindow.SettingsResetter = ResetElement;
        ChangeHistory.Init(Plugin.PluginInterface, () => Plugin.Configuration, () => Plugin.Configuration.Save(), PageOfProperty);

        // Die Schalter „Original ausblenden“ gibt es nicht mehr: entweder Original oder Simplify, nie beides
        var c = Plugin.Configuration;
        if (!c.HideNativeHotbars || !c.HideNativeVitals || !c.HideNativeLimitBreak || !c.HideNativeExp || !c.HideNativeStatus)
        {
            c.HideNativeHotbars = c.HideNativeVitals = c.HideNativeLimitBreak = c.HideNativeExp = c.HideNativeStatus = true;
            c.Save();
        }
    }

    protected override object? Config => Plugin.Configuration;

    protected override object? NewDefaultConfig()
    {
        var c = new Configuration();
        c.Normalize();
        return c;
    }

    protected override string[]? PageProperties(int index) => index >= 0 && index < PagePropertyList.Length ? PagePropertyList[index] : null;

    protected override IReadOnlyList<(FontAwesomeIcon Icon, string Label)> Pages => PageList;

    protected override string Footer => $"Simplify {Plugin.VersionString}";

    protected override void Save() => Plugin.Configuration.Save();

    protected override bool DrawPage(int index)
    {
        var cfg = Plugin.Configuration;
        return index switch
        {
            0 => DrawGeneral(cfg),
            1 => Hud.WindowsPage.DrawPage(cfg),
            2 => DrawSymbols(),
            3 => Hud.Hotkeys.Hotkeys.DrawPage(),
            _ => false,
        };
    }

    private bool DrawSymbols()
    {
        if (!Mapify.MapModule.Active)
        {
            Widgets.Hint("Das alte Plugin Mapify ist noch geladen. Karte, Minimap, Kompass und Auftragsliste sind jetzt Teil von Simplify: bitte Mapify deaktivieren bzw. entfernen.");
            return false;
        }

        return plugin.Map.Settings.DrawSymbolsPage();
    }

    /// <summary>„Symbole“ setzt nur die Symbol-Einstellungen der Karte zurück, nicht die ganze Karte.</summary>
    protected override void ResetPage(int index)
    {
        if (index == 2)
        {
            Mapify.Windows.MapSettings.ResetSymbols();
            return;
        }

        base.ResetPage(index);
    }

    private static bool Toggle(string label, bool value, Action<bool> set, string? tooltip = null)
    {
        var v = value;
        if (!Widgets.Toggle(label, ref v, tooltip)) return false;
        set(v);
        return true;
    }

    private static bool Slider(string label, float value, float min, float max, string format, Action<float> set, string? tooltip = null)
    {
        var v = value;
        if (!Widgets.Slider(label, ref v, min, max, format, tooltip)) return false;
        set(v);
        return true;
    }

    /// <summary>Farboption mit Palettenplatz (gemeinsame Farbpalette) oder eigener Farbe.</summary>
    private static bool Color(string label, string? slot, Vector4 value, Action<string?, Vector4> set, bool alpha = false)
    {
        var sl = slot;
        var v = value;
        if (!Widgets.ColorSlotRow(label, ref sl, ref v, alpha: alpha)) return false;
        set(sl, v);
        return true;
    }

    // Eigenschaften je Element (für „Standard wiederherstellen“ im Panel des Layout-Editors)
    private static readonly string[] SlotProps =
    {
        nameof(Configuration.SlotSize), nameof(Configuration.SlotSpacing), nameof(Configuration.SlotRounding),
        nameof(Configuration.ShowEmptySlots), nameof(Configuration.ShowProcGlow), nameof(Configuration.DimUnusable),
        nameof(Configuration.FlashEnabled), nameof(Configuration.FlashStyle), nameof(Configuration.FlashDuration),
        nameof(Configuration.FlashStrength), nameof(Configuration.FlashColor), nameof(Configuration.FlashWhileHeld),
        nameof(Configuration.ShowImmersifySprintKey),
    };

    private static readonly string[] CombinedBuildProps =
    {
        nameof(Configuration.CombinedRows), nameof(Configuration.CombinedVitals), nameof(Configuration.CombinedExp),
        nameof(Configuration.CombinedLimitBreak), nameof(Configuration.CombinedPanel), nameof(Configuration.CombinedGil),
        nameof(Configuration.CombinedExpTop),
    };

    private static readonly string[] StatusProps =
    {
        nameof(Configuration.CombinedStatus), nameof(Configuration.StatusBuffArea), nameof(Configuration.StatusDebuffArea),
        nameof(Configuration.StatusOtherArea), nameof(Configuration.StatusIconSize), nameof(Configuration.StatusSideColumns),
        nameof(Configuration.StatusTopRows), nameof(Configuration.StatusShowTimer), nameof(Configuration.StatusShowPlaceholder),
        nameof(Configuration.HideNativeStatus), nameof(Configuration.TextStatusTimer),
        nameof(Configuration.StatusLeftFlow), nameof(Configuration.StatusRightFlow), nameof(Configuration.StatusTopFlow),
        nameof(Configuration.StatusBottomFlow), nameof(Configuration.StatusBottomRows),
    };

    /// <summary>Texte in den Feldern (gelten für alle Kommandoleisten).</summary>
    private static readonly string[] SlotTextProps =
    {
        nameof(Configuration.TextCooldown), nameof(Configuration.TextKeybind), nameof(Configuration.TextCharges),
    };

    private static readonly string[] VitalsShapeProps =
    {
        nameof(Configuration.VitalsShowResource), nameof(Configuration.VitalsShowLimitBreak), nameof(Configuration.VitalsLimitBreakAlways),
        nameof(Configuration.Ring), nameof(Configuration.VitalsLayout), nameof(Configuration.VitalsWidth), nameof(Configuration.VitalsBarHeight), nameof(Configuration.VitalsSpacing),
        nameof(Configuration.VitalsRounding), nameof(Configuration.VitalsBackgroundAlpha), nameof(Configuration.VitalsShowShield),
        nameof(Configuration.VitalsDamageTrail), nameof(Configuration.VitalsGloss),
    };

    private static readonly string[] VitalsColorProps =
    {
        nameof(Configuration.ColorHp), nameof(Configuration.ColorHpSlot), nameof(Configuration.ColorHpLow), nameof(Configuration.ColorHpLowSlot), nameof(Configuration.HpLowThreshold),
        nameof(Configuration.ColorShield), nameof(Configuration.ColorShieldSlot), nameof(Configuration.ColorMp), nameof(Configuration.ColorMpSlot),
        nameof(Configuration.ColorGp), nameof(Configuration.ColorGpSlot), nameof(Configuration.ColorCp), nameof(Configuration.ColorCpSlot),
        nameof(Configuration.ColorLimitBreak), nameof(Configuration.ColorLimitBreakSlot), nameof(Configuration.ColorTrail), nameof(Configuration.ColorTrailSlot),
    };

    private static readonly string[] VitalsTextProps =
    {
        nameof(Configuration.TextVitalsLabel), nameof(Configuration.TextVitalsValue), nameof(Configuration.VitalsText),
        nameof(Configuration.VitalsNumberFormat), nameof(Configuration.VitalsValueAlign),
    };

    private static readonly string[] ExpBarProps =
    {
        nameof(Configuration.ExpWidth), nameof(Configuration.ExpHeight), nameof(Configuration.ExpShowRested),
        nameof(Configuration.ColorExp), nameof(Configuration.ColorExpSlot), nameof(Configuration.ColorRested), nameof(Configuration.ColorRestedSlot),
    };

    private static readonly string[] ExpTextProps =
    {
        nameof(Configuration.TextExpLevel), nameof(Configuration.TextExpValue), nameof(Configuration.ExpNumberFormat),
    };

    private static bool IsBar(string id, out int index)
    {
        index = -1;
        return id.StartsWith("simplify.bar", StringComparison.Ordinal) && int.TryParse(id["simplify.bar".Length..], out index) && --index is >= 0 and < 10;
    }

    /// <summary>Einstellungspanel eines Elements im Layout-Editor: Skalierung plus alle Optionen genau dieses Elements, in Gruppen mit eigenem Zurücksetzen.</summary>
    private bool DrawElementSettings(string id)
    {
        var cfg = Plugin.Configuration;
        var changed = false;
        changed |= PanelGroups.Draw(ElementGroups(id));
        // Kombiniertes Element: nach Teilen gruppiert (klar, welcher Text zu welchem Teil gehört)
        if (id == "simplify.combined")
            Widgets.Hint("Fährst du mit der Maus über eine Gruppe, wird der Teil im Element markiert.");
        return changed;
    }

    /// <summary>„Standard wiederherstellen“ im Panel eines Elements: setzt jede Gruppe des Panels zurück.</summary>
    private static void ResetElement(string id) => PanelGroups.ResetAll(ElementGroups(id));

    private static Configuration Defaults()
    {
        var def = new Configuration();
        def.Normalize();
        return def;
    }

    private static Action CopyDefaults(params string[] names) => () => ConfigReset.Copy(Plugin.Configuration, Defaults(), names);

    /// <summary>Gruppe „Hintergrund und Rahmen“ (gemeinsame Darstellung jedes Elements).</summary>
    public static PanelGroup LookGroup(string id, string groupId)
    {
        var entry = Plugin.Configuration.Entry(id);
        return new PanelGroup(groupId, FontAwesomeIcon.PaintBrush, "Hintergrund und Rahmen", () => entry.Look.DrawSettings(id),
                              () => entry.Look = new PanelStyle { Enabled = id is "simplify.combined" or "simplify.chat", Gradient = entry.Look.Gradient },
                              entry.Look.Enabled ? Loc.T("an") : Loc.T("aus"));
    }

    /// <summary>Teile des kombinierten Elements für die Größe (Ids wie bei den Farben).</summary>
    private static readonly (string Id, string Label)[] CombinedParts =
        { ("bars", "Leisten"), ("vitals", "Vitalleisten"), ("exp", "Erfahrung"), ("status", "Statuseffekte") };

    /// <summary>Gruppe „Größe“ eines HUD-Elements: erbt von „HUD“, Skalierung der Komponente, Teile.</summary>
    public static PanelGroup SizeGroup(string id)
    {
        var entry = Plugin.Configuration.Entry(id);
        var parts = id == "simplify.combined" ? CombinedParts : id == Hud.Game.Chat.ChatWindow.ElementId ? Hud.Game.Chat.ChatWindow.Parts : Array.Empty<(string, string)>();
        return new PanelGroup(id + ".size", FontAwesomeIcon.Expand, "Größe",
                              () => SizeScopes.DrawParts(id + ".size", SizeScopes.Hud, () => Math.Clamp(entry.Scale, 0.5f, 2.5f), () =>
                              {
                                  var scale = entry.Scale;
                                  if (!LayoutHub.ScaleSlider("Skalierung", ref scale, basePixels: LayoutHub.BaseWidth(id))) return false;
                                  entry.Scale = scale;
                                  return true;
                              }, entry.PartScales, parts),
                              () =>
                              {
                                  entry.Scale = 1f;
                                  entry.PartScales.Clear();
                              }, SizeScopes.Summary(Math.Clamp(entry.Scale, 0.5f, 2.5f), entry.PartScales), true);
    }

    /// <summary>Gruppen des Panels eines Simplify-Elements (leer, wenn das Element keine eigenen Einstellungen hat).</summary>
    private static List<PanelGroup> ElementGroups(string id)
    {
        var cfg = Plugin.Configuration;
        var list = new List<PanelGroup> { SizeGroup(id) };

        // Weitere Spiel-UI (Hud/Game)
        if (Hud.Game.GameUiPage.Groups(id) is { } game)
        {
            list.AddRange(game);
            list.Add(LookGroup(id, id + ".look"));
            list.Add(Hud.ColorLevels.Group(id, false, id == Hud.Game.Chat.ChatWindow.ElementId ? Hud.Game.Chat.ChatWindow.Parts : null));
            return list;
        }

        if (id == "simplify.combined")
        {
            list.Add(new PanelGroup("cmb.build", FontAwesomeIcon.LayerGroup, "Aufbau", () => DrawCombinedSettings(cfg), CopyDefaults(CombinedBuildProps),
                                    CombinedInfo(cfg), true));
            list.Add(new PanelGroup("cmb.bars", FontAwesomeIcon.Th, "Kommandoleisten",
                                    () => DrawSlotSettings(cfg.SlotsFor(id), id) | DrawSlotText(cfg),
                                    () =>
                                    {
                                        cfg.Entry(id).Slots = new SlotLook();
                                        ConfigReset.Copy(cfg, Defaults(), SlotTextProps);
                                    }, "Felder, Aufleuchten, Texte",
                                    ResetHint: "Felder und Aufleuchten dieses Elements. Die Texte in den Feldern gelten für alle Kommandoleisten."));
            list.Add(new PanelGroup("cmb.vitals", FontAwesomeIcon.Heartbeat, "Vitalleiste (LP/MP)", () => DrawVitalsSettings(cfg, true),
                                    CopyDefaults(VitalsShapeProps.Concat(VitalsColorProps).Concat(VitalsTextProps).ToArray()),
                                    "Form, Farben, Texte", Visible: () => cfg.CombinedVitals));
            list.Add(new PanelGroup("cmb.exp", FontAwesomeIcon.Star, "Erfahrungsleiste", () => DrawExpSettings(cfg, true),
                                    CopyDefaults(ExpBarProps.Concat(ExpTextProps).ToArray()), "Größe, Farben, Texte", Visible: () => cfg.CombinedExp));
            list.Add(Hud.Game.SharedChips.Group(Hud.Game.ChipKind.Money, () => cfg.CombinedGil));
            list.Add(new PanelGroup("cmb.status", FontAwesomeIcon.Magic, "Statuseffekte", () => DrawStatusSettings(cfg), CopyDefaults(StatusProps),
                                    cfg.CombinedStatus ? Loc.T("an") : Loc.T("aus")));
            list.Add(LookGroup(id, "cmb.look"));
            list.Add(Hud.ColorLevels.Group(id, false, Hud.ColorLevels.CombinedParts));
        }
        else if (IsBar(id, out var bar))
        {
            list.Add(new PanelGroup("bar.form" + bar, FontAwesomeIcon.Th, $"{Loc.T("Leiste")} {bar + 1}", () => DrawBarSettings(cfg, bar),
                                    () => cfg.Bars[bar].Columns = Defaults().Bars[bar].Columns, ColumnLabel(cfg.Bars[bar].Columns), true));
            list.Add(new PanelGroup("bar.slots" + bar, FontAwesomeIcon.BorderAll, "Felder und Aufleuchten", () => DrawSlotSettings(cfg.SlotsFor(id), id),
                                    () => cfg.Entry(id).Slots = new SlotLook()));
            list.Add(new PanelGroup("bar.text" + bar, FontAwesomeIcon.Font, "Texte in den Feldern", () => DrawSlotText(cfg), CopyDefaults(SlotTextProps),
                                    "alle Leisten", ResetHint: "Gilt für alle Kommandoleisten."));
            list.Add(LookGroup(id, "bar.look" + bar));
            list.Add(Hud.ColorLevels.Group(id, false));
        }
        else if (id == "simplify.vitals")
        {
            list.Add(new PanelGroup("vit.form", FontAwesomeIcon.Heartbeat, "Inhalt und Form", () => DrawVitalsShape(cfg, false), CopyDefaults(VitalsShapeProps),
                                    cfg.VitalsLayout == VitalsLayout.Stacked ? Loc.T("Untereinander") : Loc.T("Nebeneinander"), true));
            list.Add(new PanelGroup("vit.colors", FontAwesomeIcon.Palette, "Farben", () => DrawVitalsColors(cfg, false), CopyDefaults(VitalsColorProps)));
            list.Add(new PanelGroup("vit.text", FontAwesomeIcon.Font, "Texte", () => DrawVitalsText(cfg, false), CopyDefaults(VitalsTextProps)));
            list.Add(LookGroup(id, "vit.look"));
            list.Add(Hud.ColorLevels.Group(id, false));
        }
        else if (id == "simplify.exp")
        {
            list.Add(new PanelGroup("exp.bar", FontAwesomeIcon.Star, "Erfahrungsleiste", () => DrawExpBar(cfg, false, false), CopyDefaults(ExpBarProps),
                                    $"{cfg.ExpWidth:0} × {cfg.ExpHeight:0} px", true));
            list.Add(new PanelGroup("exp.text", FontAwesomeIcon.Font, "Texte", () => DrawExpText(cfg, false), CopyDefaults(ExpTextProps)));
            list.Add(LookGroup(id, "exp.look"));
            list.Add(Hud.ColorLevels.Group(id, false));
        }
        else
        {
            list.Add(LookGroup(id, id + ".look"));
            list.Add(Hud.ColorLevels.Group(id, false));
        }

        return list;
    }

    private bool DrawGeneral(Configuration cfg)
    {
        var changed = false;
        // Hauptschalter frei ganz oben, darunter bei aktivem Simplify der Layout-Editor: alle Elemente werden dort ein- und ausgeschaltet und eingestellt
        changed |= Toggle("Simplify aktiv", cfg.Enabled, v => cfg.Enabled = v, "Aus = alle Original-Anzeigen des Spiels sind wieder da.");
        if (cfg.Enabled) changed |= LayoutHub.DrawSettingsCard(LayoutPresets.DrawFields);

        changed |= SizeScopes.DrawAreaGroup("gen", SizeScopes.Hud, SizeScopes.Windows);

        Widgets.Section("Simplify");
        Widgets.BeginCard();
        changed |= Toggle("In Zwischensequenzen und Gruppenposen ausblenden", cfg.HideInCutscenes, v => cfg.HideInCutscenes = v);
        changed |= Toggle("Spiel-Elemente im Layout-Editor bearbeiten", cfg.NativeLayoutEnabled, v => cfg.NativeLayoutEnabled = v,
                          "Original-Elemente des Spiels, die Simplify nicht ersetzt, erscheinen im Layout-Editor im Bereich „HUD“ und lassen sich dort verschieben und skalieren.");
        if (cfg.NativeLayoutEnabled)
        {
            changed |= Toggle("HUD-Layout des Spiels durch den Layout-Editor ersetzen", cfg.HudLayoutUseEditor, v => cfg.HudLayoutUseEditor = v,
                              "Öffnest du im Spiel das HUD-Layout, kommt stattdessen der Layout-Editor („HUD“). Nur wenn alle Spiel-Elemente erkannt sind, sonst öffnet sich das Original. Das Original erreichst du jederzeit über den Knopf im Editor oder „/simplify hudlayout“.");
            if (SharedUi.Widgets.Button(Loc.T("Original-HUD-Layout des Spiels öffnen") + "##hudorig")) Hud.HudLayoutRedirect.OpenOriginal();
        }

        changed |= Toggle("Im HUD-Layout auch ausgeschaltete Leisten verbergen", cfg.HudLayoutHideInactive, v => cfg.HudLayoutHideInactive = v,
                          "Im HUD-Layout des Spiels verschwinden dann auch die Rahmen von Kommandoleisten, die im Spiel gerade nicht angezeigt werden (z. B. ausgeschaltete Leisten oder das Kreuz-Kommandomenü ohne Controller).");
        Widgets.EndCard();

        if (!cfg.Enabled) changed |= LayoutHub.DrawSettingsCard(LayoutPresets.DrawFields);

        Widgets.Section("Sprache");
        Widgets.BeginCard();
        var lang = (int)cfg.Language;
        if (Widgets.Choice("Sprache", "uilang", ref lang, Loc.LanguageNames,
                           "Automatisch folgt der Sprache von Dalamud (Deutsch, sonst Englisch). Namen aus den Spieldaten bleiben in der Sprache des Spiels."))
        {
            cfg.Language = (UiLanguage)lang;
            changed = true;
        }

        Widgets.EndCard();

        Widgets.Section("Fenster", "Farbschema, Akzentfarbe und Animationen, gleiches Design wie Immersify.");
        Widgets.BeginCard();
        var preset = cfg.UiTheme;
        var accent = cfg.UiAccent;
        if (Widgets.ThemePicker(ref preset, ref accent))
        {
            cfg.UiTheme = preset;
            cfg.UiAccent = accent;
            changed = true;
        }

        // Animationen (eigene Datei, gilt für Simplify und Immersify)
        Motion.DrawSettings();
        SharedUi.NativeHud.NativePunch.DrawSettings();
        Widgets.EndCard();

        // Gamecontroller (eigene Datei, gilt für Simplify und Immersify)
        Widgets.Section("Gamecontroller", "Simplify-Fenster und Menüs mit dem Controller bedienen, wie die Spielfenster.");
        Widgets.BeginCard();
        Gamepad.DrawSettings();
        Widgets.EndCard();
        changed |= ChangeHistory.DrawAdvancedCard();
        return changed;
    }

    private static bool DrawHotbars(Configuration cfg)
    {
        var changed = false;
        ComponentList.Begin("Kommandoleisten", "Eigene Kommandoleisten statt der Originalleisten. Form, Aussehen und Aufleuchten stellst du je Element im Layout-Editor ein.");
        changed |= Master("Eigene Kommandoleisten", cfg.HotbarsEnabled, v => cfg.HotbarsEnabled = v);
        if (cfg.HotbarsEnabled)
        {
            Widgets.Row("Form");
            var form = (int)cfg.HotbarForm;
            if (Widgets.Segmented("form", ref form, new[] { "Klassisch", "Kombiniert" }))
            {
                cfg.HotbarForm = (HotbarForm)form;
                changed = true;
            }

            Widgets.Hint(cfg.HotbarForm == HotbarForm.Combined
                ? "Ein Element aus Kommandoleiste(n) mit eingebauter Vitalleiste, Limitrausch und Erfahrungsleiste. Weitere Leisten wie klassisch."
                : "Jede Leiste ist ein eigenes Element mit frei wählbarer Spaltenzahl.");
            changed |= Toggle("Im HUD-Layout auch ausgeschaltete Leisten verbergen", cfg.HudLayoutHideInactive, v => cfg.HudLayoutHideInactive = v,
                              "Im HUD-Layout des Spiels verschwinden dann auch die Rahmen von Kommandoleisten, die im Spiel gerade nicht angezeigt werden (z. B. ausgeschaltete Leisten oder das Kreuz-Kommandomenü ohne Controller).");

            ComponentList.Items();
            if (cfg.HotbarForm == HotbarForm.Combined)
                ComponentList.Row("simplify.combined", "Kombiniertes Element", CombinedInfo(cfg));
            for (var i = 0; i < 10; i++)
            {
                if (cfg.HotbarForm == HotbarForm.Combined && i < cfg.CombinedRows) continue;
                var bar = cfg.Bars[i];
                var en = bar.Enabled;
                if (ComponentList.Row($"simplify.bar{i + 1}", $"{Loc.T("Leiste")} {i + 1}", ref en, ColumnLabel(bar.Columns)))
                {
                    bar.Enabled = en;
                    changed = true;
                }
            }
        }

        ComponentList.End();
        return changed;
    }

    /// <summary>Hauptschalter einer Seite für eine Konfigurations-Eigenschaft.</summary>
    private static bool Master(string label, bool value, Action<bool> set)
    {
        var v = value;
        if (!ComponentList.Master(label, ref v)) return false;
        set(v);
        return true;
    }

    private static string CombinedInfo(Configuration cfg)
    {
        var parts = new List<string> { cfg.CombinedRows == 1 ? Loc.T("Leiste 1") : $"{Loc.T("Leisten")} 1–{cfg.CombinedRows}" };
        if (cfg.CombinedVitals) parts.Add(Loc.T("Vitalleiste"));
        if (cfg.CombinedLimitBreak) parts.Add(Loc.T("Limitrausch"));
        if (cfg.CombinedExp) parts.Add(Loc.T("Erfahrung"));
        return string.Join(" · ", parts);
    }

    private static string ColumnLabel(int columns)
    {
        var ci = Math.Max(0, Array.IndexOf(ColumnValues, columns));
        return ColumnNames[ci];
    }

    /// <summary>Aufbau des kombinierten Elements (welche Teile enthalten sind).</summary>
    private static bool DrawCombinedSettings(Configuration cfg)
    {
        var changed = false;
        Widgets.BeginCard();
        var rows = cfg.CombinedRows - 1;
        if (Widgets.Choice("Enthaltene Leisten", "crows", ref rows, new[] { "Leiste 1", "Leisten 1–2", "Leisten 1–3" }))
        {
            cfg.CombinedRows = rows + 1;
            changed = true;
        }

        changed |= Toggle("Vitalleiste (LP/MP) einbauen", cfg.CombinedVitals, v => cfg.CombinedVitals = v);
        changed |= Toggle("Limitrausch einbauen", cfg.CombinedLimitBreak, v => cfg.CombinedLimitBreak = v);
        changed |= Toggle("Erfahrungsleiste einbauen", cfg.CombinedExp, v => cfg.CombinedExp = v);
        if (cfg.CombinedExp)
            changed |= Toggle("Erfahrungsleiste oben", cfg.CombinedExpTop, v => cfg.CombinedExpTop = v,
                              "Die Erfahrungsleiste steht über den Kommandoleisten statt darunter.");
        // Gil nur an einer Stelle: steckt es schon im Hauptmenü, ist der Schalter hier gesperrt
        var gilBlocked = Hud.Game.MainMenuWindow.CombinesGil && !cfg.CombinedGil;
        ImGui.BeginDisabled(gilBlocked);
        changed |= Toggle("Gil einbauen", cfg.CombinedGil, v => cfg.CombinedGil = v,
                          "Gil unten rechts im Element. Die Gil-Anzeige des Spiels wird dann ausgeblendet. Aussehen in der Gruppe „Gil“ (gilt überall).");
        ImGui.EndDisabled();
        if (gilBlocked) Widgets.Hint("Gesperrt: Gil ist schon im Hauptmenü enthalten.");
        Widgets.EndCard();
        return changed;
    }

    private static readonly string[] AreaNames = { "Aus", "Links", "Rechts", "Oben", "Unten" };

    private static bool AreaChoice(string label, string id, StatusArea value, Action<StatusArea> set)
    {
        var v = (int)value;
        if (!Widgets.Choice(label, id, ref v, AreaNames)) return false;
        set((StatusArea)v);
        return true;
    }

    private static readonly string[] FlowNames = { "Waagerecht", "Senkrecht" };
    // Reihenfolge = Bits (1 = waagerecht umgekehrt, 2 = senkrecht umgekehrt); „an der Leiste“ = Symbole kleben am Element
    private static readonly string[] SideStartNames = { "Oben, an der Leiste", "Oben, außen", "Unten, an der Leiste", "Unten, außen" };
    private static readonly string[] TopStartNames = { "Unten links, an der Leiste", "Unten rechts, an der Leiste", "Oben links, vom Element weg", "Oben rechts, vom Element weg" };
    private static readonly string[] BottomStartNames = { "Oben links, an der Leiste", "Oben rechts, an der Leiste", "Unten links, vom Element weg", "Unten rechts, vom Element weg" };

    /// <summary>Ausrichtung eines genutzten Statusbereichs: Anordnung und Ecke des ersten Symbols.</summary>
    private static bool DrawStatusFlow(Configuration cfg, StatusArea area, string where)
    {
        if (cfg.StatusBuffArea != area && cfg.StatusDebuffArea != area && cfg.StatusOtherArea != area) return false;
        var flow = StatusEffects.FlowOf(area);
        var changed = false;
        var dir = flow.Vertical ? 1 : 0;
        if (Widgets.Choice($"Anordnung {where}", "sflow" + area, ref dir, FlowNames,
                           "Waagerecht = Symbole füllen erst eine Zeile, Senkrecht = erst eine Spalte."))
        {
            flow.Vertical = dir == 1;
            changed = true;
        }

        var start = (flow.ReverseX ? 1 : 0) | (flow.ReverseY ? 2 : 0);
        if (Widgets.Choice($"Ausrichtung {where}", "sstart" + area, ref start, area == StatusArea.Top ? TopStartNames : area == StatusArea.Bottom ? BottomStartNames : SideStartNames,
                           "Ecke des Bereichs, an der die Symbole beginnen. „An der Leiste“ = direkt am Element, auch wenn der Bereich mehrere Zeilen oder Spalten hat."))
        {
            flow.ReverseX = (start & 1) != 0;
            flow.ReverseY = (start & 2) != 0;
            changed = true;
        }

        return changed;
    }

    /// <summary>Panel: Statuseffekt-Bereiche am kombinierten Element.</summary>
    private static bool DrawStatusSettings(Configuration cfg)
    {
        var changed = false;
        Widgets.Section("Statuseffekte", "Bereiche für positive, negative und andere Effekte (z. B. Nahrung, FC-Effekte) links, rechts oder über der Leiste.");
        Widgets.BeginCard();
        changed |= Toggle("Statuseffekte anzeigen", cfg.CombinedStatus, v => cfg.CombinedStatus = v);
        if (cfg.CombinedStatus)
        {
            changed |= AreaChoice("Positive Effekte", "sbuff", cfg.StatusBuffArea, v => cfg.StatusBuffArea = v);
            changed |= AreaChoice("Negative Effekte", "sdebuff", cfg.StatusDebuffArea, v => cfg.StatusDebuffArea = v);
            changed |= AreaChoice("Andere Effekte", "sother", cfg.StatusOtherArea, v => cfg.StatusOtherArea = v);
            changed |= Slider("Symbolgröße", cfg.StatusIconSize, 16f, 56f, "%.0f px", v => cfg.StatusIconSize = v);
            var cols = (float)cfg.StatusSideColumns;
            if (Widgets.Slider("Spalten links/rechts", ref cols, 1f, 12f, "%.0f"))
            {
                cfg.StatusSideColumns = (int)MathF.Round(cols);
                changed = true;
            }

            var rows = (float)cfg.StatusTopRows;
            if (Widgets.Slider("Zeilen oben", ref rows, 1f, 6f, "%.0f"))
            {
                cfg.StatusTopRows = (int)MathF.Round(rows);
                changed = true;
            }

            var rowsB = (float)cfg.StatusBottomRows;
            if (Widgets.Slider("Zeilen unten", ref rowsB, 1f, 6f, "%.0f"))
            {
                cfg.StatusBottomRows = (int)MathF.Round(rowsB);
                changed = true;
            }

            changed |= DrawStatusFlow(cfg, StatusArea.Left, "links");
            changed |= DrawStatusFlow(cfg, StatusArea.Right, "rechts");
            changed |= DrawStatusFlow(cfg, StatusArea.Top, "oben");
            changed |= DrawStatusFlow(cfg, StatusArea.Bottom, "unten");

            changed |= Toggle("Restdauer anzeigen", cfg.StatusShowTimer, v => cfg.StatusShowTimer = v);
            changed |= Toggle("Bereiche immer umranden", cfg.StatusShowPlaceholder, v => cfg.StatusShowPlaceholder = v,
                              "Zeigt die reservierten Flächen auch außerhalb des Layout-Editors.");
            if (cfg.StatusShowTimer)
                changed |= TextRenderer.DrawSettings("Restdauer", "tst", cfg.TextStatusTimer);
            Widgets.Hint("Mehrere Gruppen können sich einen Bereich teilen. Gestapelte Effekte zeigen ihr Stapel-Symbol wie im Spiel.");
        }

        Widgets.EndCard();
        return changed;
    }

    /// <summary>Panel: einzelne klassische Leiste.</summary>
    private static bool DrawBarSettings(Configuration cfg, int index)
    {
        var changed = false;
        var bar = cfg.Bars[index];
        Widgets.Section($"{Loc.T("Leiste")} {index + 1}");
        Widgets.BeginCard();
        var en = bar.Enabled;
        if (Widgets.Toggle("Anzeigen", ref en))
        {
            bar.Enabled = en;
            changed = true;
        }

        var ci = Math.Max(0, Array.IndexOf(ColumnValues, bar.Columns));
        if (Widgets.Choice("Form", $"cols{index}", ref ci, ColumnNames, "Spalten × Zeilen"))
        {
            bar.Columns = ColumnValues[ci];
            changed = true;
        }

        Widgets.EndCard();
        return changed;
    }

    /// <summary>Panel: Felder und Aufleuchten dieses Elements.</summary>
    private static bool DrawSlotSettings(SlotLook cfg, string id)
    {
        var changed = false;
        Widgets.Section("Felder");
        Widgets.BeginCard();
        changed |= Slider(Loc.T("Slotgröße") + "##" + id, cfg.SlotSize, 24f, 72f, "%.0f px", v => cfg.SlotSize = v);
        changed |= Slider(Loc.T("Abstand") + "##" + id, cfg.SlotSpacing, 0f, 16f, "%.0f px", v => cfg.SlotSpacing = v);
        var round = cfg.SlotRounding;
        if (Widgets.SliderPercent(Loc.T("Rundung") + "##" + id, ref round, 0f, 0.5f))
        {
            cfg.SlotRounding = round;
            changed = true;
        }

        changed |= Toggle(Loc.T("Leuchten bei Procs") + "##" + id, cfg.ShowProcGlow, v => cfg.ShowProcGlow = v, "Wie das Leuchten der Originalleisten, z. B. bei Kombos und ausgelösten Effekten.");
        changed |= Toggle(Loc.T("Nicht nutzbare Aktionen abdunkeln") + "##" + id, cfg.DimUnusable, v => cfg.DimUnusable = v);
        changed |= Toggle(Loc.T("Leere Slots anzeigen") + "##" + id, cfg.ShowEmptySlots, v => cfg.ShowEmptySlots = v);
        changed |= Toggle(Loc.T("Immersify: Sprint-Doppeltipp am Sprint-Feld zeigen") + "##" + id, cfg.ShowImmersifySprintKey, v => cfg.ShowImmersifySprintKey = v,
                          "Ist in Immersify „Doppeltipp = Sprint“ an, steht am Sprint-Feld z. B. „Shift²“ statt der normalen Taste, und es leuchtet beim Doppeltipp auf.");
        Widgets.EndCard();

        Widgets.Section("Aufleuchten beim Drücken", "Das Feld leuchtet kurz auf, wenn du seine Taste drückst oder es anklickst, auch wenn die Aktion gerade nicht geht (z. B. ohne Ziel).");
        Widgets.BeginCard();
        changed |= Toggle(Loc.T("Aufleuchten") + "##" + id, cfg.FlashEnabled, v => cfg.FlashEnabled = v);
        if (cfg.FlashEnabled)
        {
            Widgets.Row("Stil");
            var fs = (int)cfg.FlashStyle;
            if (Widgets.Segmented("flashstyle" + id, ref fs, new[] { "Aufblitzen", "Rahmen", "Pulsieren" }))
            {
                cfg.FlashStyle = (FlashStyle)fs;
                changed = true;
            }

            var ms = cfg.FlashDuration * 1000f;
            if (Widgets.Slider(Loc.T("Dauer") + "##" + id, ref ms, 80f, 800f, "%.0f ms"))
            {
                cfg.FlashDuration = ms / 1000f;
                changed = true;
            }

            var st = cfg.FlashStrength;
            if (Widgets.SliderPercent(Loc.T("Stärke") + "##" + id, ref st, 0.1f, 1f))
            {
                cfg.FlashStrength = st;
                changed = true;
            }

            var slot = cfg.FlashColorSlot;
            var col = cfg.FlashColor.W > 0 ? cfg.FlashColor : SlotFlash.ColorOf(cfg);
            if (Widgets.ColorSlotRow(Loc.T("Farbe") + "##flashcol" + id, ref slot, ref col))
            {
                cfg.FlashColorSlot = slot;
                cfg.FlashColor = col with { W = 1f };
                changed = true;
            }

            changed |= Toggle(Loc.T("Leuchten, solange die Taste gehalten wird") + "##" + id, cfg.FlashWhileHeld, v => cfg.FlashWhileHeld = v);
            Widgets.Hint("Erkannt wird die Tastenbelegung aus den Spieleinstellungen (Kommandoleiste 1–10). Die Kreuz-Kommandoleiste für Controller ist noch nicht dabei.");
        }

        Widgets.EndCard();
        return changed;
    }

    private static bool DrawVitals(Configuration cfg)
    {
        var changed = false;
        var inCombined = Visibility.CombinedActive && cfg.CombinedVitals;
        ComponentList.Begin("Vitalleisten", "LP, MP (SP bei Sammlern, HP bei Handwerkern) und Limitrausch. Form und Farben stellst du im Layout-Editor ein.");
        changed |= Master("Eigene Vitalleisten", cfg.VitalsEnabled, v => cfg.VitalsEnabled = v);
        if (cfg.VitalsEnabled || inCombined)
        {
            ComponentList.Items();
            if (inCombined)
                ComponentList.Row("simplify.combined", "Vitalleiste", "im kombinierten Element");
            else
                ComponentList.Row("simplify.vitals", "Vitalleiste", cfg.VitalsLayout == VitalsLayout.Stacked ? "Untereinander" : "Nebeneinander");
        }

        ComponentList.End();
        return changed;
    }

    /// <summary>Panel: Vitalleiste im kombinierten Element (alle Teile in einer Gruppe).</summary>
    private static bool DrawVitalsSettings(Configuration cfg, bool inCombined) =>
        DrawVitalsShape(cfg, inCombined) | DrawVitalsColors(cfg, true) | DrawVitalsText(cfg, true);

    /// <summary>Panel: Inhalt und Form der Vitalleiste.</summary>
    private static bool DrawVitalsShape(Configuration cfg, bool inCombined)
    {
        var changed = false;
        Widgets.Section(inCombined ? "Vitalleiste" : "Inhalt", inCombined ? "Breite und Anordnung richten sich nach der Kommandoleiste." : null);
        Widgets.BeginCard();
        changed |= Toggle("MP/SP/HP-Leiste anzeigen", cfg.VitalsShowResource, v => cfg.VitalsShowResource = v);
        if (!inCombined)
            changed |= Toggle("Limitrausch anzeigen", cfg.VitalsShowLimitBreak, v => cfg.VitalsShowLimitBreak = v);
        changed |= Toggle("Limitrausch auch ohne Gruppe", cfg.VitalsLimitBreakAlways, v => cfg.VitalsLimitBreakAlways = v);
        Widgets.EndCard();

        Widgets.Section("Form");
        Widgets.BeginCard();
        var rs = cfg.Ring;
        var shape = (int)(inCombined ? rs.CombinedShape : rs.StandaloneShape);
        if (Widgets.Choice("Form", inCombined ? "vshapec" : "vshape", ref shape, new[] { "Leisten", "Kreis" },
                           "Kreis: LP und MP je als Halbkreis oder als zwei Ringe, Werte in der Mitte."))
        {
            if (inCombined) rs.CombinedShape = (VitalShape)shape;
            else rs.StandaloneShape = (VitalShape)shape;
            changed = true;
        }

        var ring = (VitalShape)shape == VitalShape.Ring;
        if (ring)
        {
            var st = (int)rs.Style;
            if (Widgets.Choice("Kreis", "vrstyle", ref st, new[] { "Halbkreise", "Zwei Ringe" }, "Halbkreise: LP links, MP rechts. Zwei Ringe: LP außen, MP innen."))
            {
                rs.Style = (RingStyle)st;
                changed = true;
            }

            if (rs.Style == RingStyle.Halves)
                changed |= Toggle("Halbkreise ausfüllen", rs.Filled, v => rs.Filled = v,
                                  "LP und MP als ausgefüllte Halbkreise statt als Bogen. Der Füllstand steigt von unten nach oben.");

            if (inCombined)
            {
                var pl = (int)rs.CombinedPlace;
                if (Widgets.Choice("Platz", "vrplace", ref pl, new[] { "Oben mittig", "Links", "Rechts" },
                                   "Oben mittig: über den Leisten, obere Statuseffekte stehen links und rechts daneben."))
                {
                    rs.CombinedPlace = (RingPlace)pl;
                    changed = true;
                }

                changed |= Slider("Abstand zu den Leisten", rs.Spacing, 0f, 30f, "%.0f px", v => rs.Spacing = v);
                changed |= Toggle("Hintergrund einbinden", rs.Background, v => rs.Background = v,
                                  "Der Hintergrund des Elements umschließt auch den Kreis, wie eine Fläche mit den Kommandos und der Erfahrungsleiste. Farbe, Deckkraft und Rand stellst du unter „Hintergrund“ ein.");
            }

            changed |= Slider("Durchmesser", rs.Size, 50f, 300f, "%.0f px", v => rs.Size = v);
            changed |= Slider("Stärke", rs.Thickness, 2f, 40f, "%.0f px", v => rs.Thickness = v);
            changed |= Slider("Lücke", rs.Gap, 0f, 20f, "%.0f px", v => rs.Gap = v);
            changed |= Toggle("Werte anzeigen", rs.ShowValues, v => rs.ShowValues = v);
            if (rs.Style == RingStyle.Halves && rs.ShowValues)
            {
                var vp = (int)rs.ValuePos;
                if (Widgets.Choice("Werte", "vrvalpos", ref vp, new[] { "Automatisch", "In der Mitte", "In den Halbkreisen" },
                                   "Automatisch: bei ausgefüllten Halbkreisen jeder Wert in seinem Halbkreis, sonst beide in der Mitte."))
                {
                    rs.ValuePos = (RingValuePos)vp;
                    changed = true;
                }
            }
            if (rs.ShowValues) changed |= Toggle("Beschriftung (LP/MP)", rs.ShowLabels, v => rs.ShowLabels = v);
        }

        if (!inCombined && !ring)
        {
            Widgets.Row("Anordnung");
            var lay = (int)cfg.VitalsLayout;
            if (Widgets.Segmented("vlay", ref lay, new[] { "Untereinander", "Nebeneinander" }))
            {
                cfg.VitalsLayout = (VitalsLayout)lay;
                changed = true;
            }

            changed |= Slider("Breite", cfg.VitalsWidth, 120f, 900f, "%.0f px", v => cfg.VitalsWidth = v);
        }

        changed |= Slider("Höhe", cfg.VitalsBarHeight, 6f, 48f, "%.0f px", v => cfg.VitalsBarHeight = v);
        if (!inCombined)
            changed |= Slider("Abstand", cfg.VitalsSpacing, 0f, 20f, "%.0f px", v => cfg.VitalsSpacing = v);
        var r = cfg.VitalsRounding;
        if (Widgets.SliderPercent("Rundung", ref r, 0f, 0.5f))
        {
            cfg.VitalsRounding = r;
            changed = true;
        }

        var bg = cfg.VitalsBackgroundAlpha;
        if (Widgets.SliderPercent("Hintergrund", ref bg, 0f, 1f))
        {
            cfg.VitalsBackgroundAlpha = bg;
            changed = true;
        }

        changed |= Toggle("Schild anzeigen", cfg.VitalsShowShield, v => cfg.VitalsShowShield = v);
        changed |= Toggle("Schadensspur", cfg.VitalsDamageTrail, v => cfg.VitalsDamageTrail = v, "Verlorene LP bleiben kurz hell stehen und laufen dann nach.");
        changed |= Toggle("Glanz", cfg.VitalsGloss, v => cfg.VitalsGloss = v);
        Widgets.EndCard();
        return changed;
    }

    /// <summary>Panel: Farben der Vitalleiste.</summary>
    private static bool DrawVitalsColors(Configuration cfg, bool header)
    {
        var changed = false;
        if (header) Widgets.Section("Farben");
        Widgets.BeginCard();
        changed |= Color("LP", cfg.ColorHpSlot, cfg.ColorHp, (sl, v) => { cfg.ColorHpSlot = sl; cfg.ColorHp = v; });
        changed |= Color("LP niedrig", cfg.ColorHpLowSlot, cfg.ColorHpLow, (sl, v) => { cfg.ColorHpLowSlot = sl; cfg.ColorHpLow = v; });
        var low = cfg.HpLowThreshold;
        if (Widgets.SliderPercent("Warnung unter", ref low, 0f, 0.6f))
        {
            cfg.HpLowThreshold = low;
            changed = true;
        }

        changed |= Color("Schild", cfg.ColorShieldSlot, cfg.ColorShield, (sl, v) => { cfg.ColorShieldSlot = sl; cfg.ColorShield = v; }, true);
        changed |= Color("Schadensspur", cfg.ColorTrailSlot, cfg.ColorTrail, (sl, v) => { cfg.ColorTrailSlot = sl; cfg.ColorTrail = v; }, true);
        changed |= Color("MP", cfg.ColorMpSlot, cfg.ColorMp, (sl, v) => { cfg.ColorMpSlot = sl; cfg.ColorMp = v; });
        changed |= Color("SP (Sammler)", cfg.ColorGpSlot, cfg.ColorGp, (sl, v) => { cfg.ColorGpSlot = sl; cfg.ColorGp = v; });
        changed |= Color("HP (Handwerker)", cfg.ColorCpSlot, cfg.ColorCp, (sl, v) => { cfg.ColorCpSlot = sl; cfg.ColorCp = v; });
        changed |= Color("Limitrausch", cfg.ColorLimitBreakSlot, cfg.ColorLimitBreak, (sl, v) => { cfg.ColorLimitBreakSlot = sl; cfg.ColorLimitBreak = v; });
        Widgets.EndCard();
        return changed;
    }

    private static readonly string[] NumberFormatNames = { "Voll (12.345)", "Kurz (12,3k)" };
    private static readonly string[] AlignNames = { "Links", "Mitte", "Rechts" };

    /// <summary>Panel: Texte der Vitalleiste.</summary>
    private static bool DrawVitalsText(Configuration cfg, bool header)
    {
        var changed = false;
        if (header) Widgets.Section("Texte");
        Widgets.BeginCard();
        var text = (int)cfg.VitalsText;
        if (Widgets.Choice("Inhalt", "vtext", ref text, new[] { "Kein Text", "Wert", "Prozent", "Wert und Prozent" }))
        {
            cfg.VitalsText = (ValueText)text;
            changed = true;
        }

        var nf = (int)cfg.VitalsNumberFormat;
        if (Widgets.Choice("Zahlen", "vnum", ref nf, NumberFormatNames))
        {
            cfg.VitalsNumberFormat = (NumberFormat)nf;
            changed = true;
        }

        var al = (int)cfg.VitalsValueAlign;
        if (Widgets.Choice("Wert ausrichten", "valign", ref al, AlignNames))
        {
            cfg.VitalsValueAlign = (TextAlign)al;
            changed = true;
        }

        changed |= TextRenderer.DrawSettings("Kürzel (LP/MP)", "tvl", cfg.TextVitalsLabel);
        changed |= TextRenderer.DrawSettings("Werte", "tvv", cfg.TextVitalsValue);
        Widgets.EndCard();
        return changed;
    }

    /// <summary>Panel: Texte der Erfahrungsleiste.</summary>
    private static bool DrawExpText(Configuration cfg, bool header)
    {
        var changed = false;
        if (header) Widgets.Section("Texte");
        Widgets.BeginCard();
        var enf = (int)cfg.ExpNumberFormat;
        if (Widgets.Choice("Zahlen", "enum", ref enf, NumberFormatNames))
        {
            cfg.ExpNumberFormat = (NumberFormat)enf;
            changed = true;
        }

        changed |= TextRenderer.DrawSettings("Stufe", "tel", cfg.TextExpLevel);
        changed |= TextRenderer.DrawSettings("Erfahrungswerte", "tev", cfg.TextExpValue);
        Widgets.EndCard();
        return changed;
    }

    /// <summary>Panel: Texte in den Feldern der Kommandoleisten (gelten für alle Leisten).</summary>
    private static bool DrawSlotText(Configuration cfg)
    {
        var changed = false;
        Widgets.Section("Texte", "Gilt für alle Kommandoleisten. Schriftstile für alle Plugins: Layout-Editor, „Schriften“.");
        Widgets.BeginCard();
        changed |= TextRenderer.DrawSettings("Abklingzeit als Zahl", "tcd", cfg.TextCooldown);
        changed |= TextRenderer.DrawSettings("Tastenbelegung", "tkb", cfg.TextKeybind);
        changed |= TextRenderer.DrawSettings("Ladungen", "tch", cfg.TextCharges);
        Widgets.EndCard();
        return changed;
    }


    private static bool DrawExp(Configuration cfg)
    {
        var changed = false;
        var inCombined = Visibility.CombinedActive && cfg.CombinedExp;
        ComponentList.Begin("Erfahrungsleiste", "Stufe, Erfahrung bis zur nächsten Stufe und Ruhebonus. Größe und Farben stellst du im Layout-Editor ein.");
        changed |= Master("Eigene Erfahrungsleiste", cfg.ExpEnabled, v => cfg.ExpEnabled = v);
        if (cfg.ExpEnabled || inCombined)
        {
            ComponentList.Items();
            if (inCombined)
                ComponentList.Row("simplify.combined", "Erfahrungsleiste", "im kombinierten Element");
            else
                ComponentList.Row("simplify.exp", "Erfahrungsleiste");
        }

        ComponentList.End();
        return changed;
    }

    /// <summary>Panel: Erfahrungsleiste im kombinierten Element (alle Teile in einer Gruppe).</summary>
    private static bool DrawExpSettings(Configuration cfg, bool inCombined) => DrawExpBar(cfg, inCombined, true) | DrawExpText(cfg, true);

    /// <summary>Panel: Größe und Farben der Erfahrungsleiste.</summary>
    private static bool DrawExpBar(Configuration cfg, bool inCombined, bool header)
    {
        var changed = false;
        if (header) Widgets.Section("Erfahrungsleiste", inCombined ? "Die Breite richtet sich nach der Kommandoleiste." : null);
        Widgets.BeginCard();
        if (!inCombined)
            changed |= Slider("Breite", cfg.ExpWidth, 120f, 1400f, "%.0f px", v => cfg.ExpWidth = v);
        changed |= Slider("Höhe", cfg.ExpHeight, 3f, 32f, "%.0f px", v => cfg.ExpHeight = v, "Unter 9 px steht der Text über der Leiste.");
        changed |= Toggle("Ruhebonus anzeigen", cfg.ExpShowRested, v => cfg.ExpShowRested = v);
        changed |= Color("Erfahrung", cfg.ColorExpSlot, cfg.ColorExp, (sl, v) => { cfg.ColorExpSlot = sl; cfg.ColorExp = v; });
        changed |= Color("Ruhebonus", cfg.ColorRestedSlot, cfg.ColorRested, (sl, v) => { cfg.ColorRestedSlot = sl; cfg.ColorRested = v; }, true);
        Widgets.EndCard();
        return changed;
    }
}
