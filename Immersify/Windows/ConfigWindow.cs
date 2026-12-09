using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Immersify.Windows;

/// <summary>Einstellungen im gemeinsamen Design (wie Mapify).</summary>
public sealed class ConfigWindow : ModernWindow
{
    private readonly Plugin plugin;

    // Gängige Tasten zuerst, danach alle übrigen, die Dalamud abfragen kann.
    private static readonly VirtualKey[] Preferred =
    {
        VirtualKey.SHIFT, VirtualKey.LSHIFT, VirtualKey.RSHIFT,
        VirtualKey.CONTROL, VirtualKey.LCONTROL, VirtualKey.RCONTROL,
        VirtualKey.MENU, VirtualKey.CAPITAL, VirtualKey.MBUTTON, VirtualKey.XBUTTON1, VirtualKey.XBUTTON2,
    };

    private static readonly (FontAwesomeIcon Icon, string Label)[] PageList =
    {
        (FontAwesomeIcon.SlidersH, "Allgemein"),
        (FontAwesomeIcon.Walking, "Gehen & Sprint"),
        (FontAwesomeIcon.Video, "Action Cam"),
        (FontAwesomeIcon.Crosshairs, "Fadenkreuz"),
        (FontAwesomeIcon.CommentDots, "Interaktions-Symbole"),
        (FontAwesomeIcon.TachometerAlt, "Bildrate"),
    };

    private VirtualKey[]? keys;

    public ConfigWindow(Plugin plugin) : base("Immersify – Einstellungen###ImmerseifyConfig", "Immersify", FontAwesomeIcon.Walking)
    {
        this.plugin = plugin;
        Size = new Vector2(720, 560);
        Theme.Settings = () => (Plugin.Configuration.UiTheme, Plugin.Configuration.UiAccent);
        Loc.Setting = () => Plugin.Configuration.Language;
        Loc.AutoLanguage = () => Plugin.PluginInterface.UiLanguage;
        Loc.Add(ImmersifyText.English);

        ChangeHistory.Init(Plugin.PluginInterface, () => Plugin.Configuration, () => Plugin.Configuration.Save(), PageOfProperty);

        // Gemeinsamer Layout-Editor (steuert auch die Elemente der anderen Plugins)
        SharedUi.Layout.LayoutHub.Init(Plugin.PluginInterface, "Immersify", () => Plugin.Configuration.Layout, _ => Plugin.Configuration.Save());
        SharedUi.Layout.LayoutHub.Register(new SharedUi.Layout.LayoutElement
        {
            Id = "immersify.crosshair",
            DrawnOnTop = true,
            UsesCanvas = true,
            Label = "Fadenkreuz",
            GetRect = ActionCamController.CrosshairRect,
            Move = ActionCamController.CrosshairMove,
            IsLocked = () => Plugin.Configuration.CrosshairLocked,
            SetLocked = v => { Plugin.Configuration.CrosshairLocked = v; Plugin.Configuration.Save(); },
            IsVisible = () => Plugin.Configuration.CrosshairEnabled,
            SetVisible = v => { Plugin.Configuration.CrosshairEnabled = v; Plugin.Configuration.Save(); },
            GetScale = () => Plugin.Configuration.CrosshairScale,
            SetScale = (s, final) =>
            {
                Plugin.Configuration.CrosshairScale = s;
                if (final) Plugin.Configuration.Save();
            },
            MaxScale = 4f,
            DrawSettings = () => { if (DrawCrosshairSettings(Plugin.Configuration)) Plugin.Configuration.Save(); },
            ResetSettings = () => { ResetPage(3); Plugin.Configuration.Save(); },
        });

        // Interaktions-Symbol am Fadenkreuz (Position relativ zum Fadenkreuz)
        SharedUi.Layout.LayoutHub.Register(new SharedUi.Layout.LayoutElement
        {
            Id = "immersify.hovericon",
            DrawnOnTop = true,
            UsesCanvas = true,
            Label = "Symbol am Fadenkreuz",
            GetRect = InteractionIcons.HoverRect,
            Move = InteractionIcons.HoverMove,
            IsLocked = () => Plugin.Configuration.HoverIconLocked,
            SetLocked = v => { Plugin.Configuration.HoverIconLocked = v; Plugin.Configuration.Save(); },
            IsVisible = () => Plugin.Configuration.InteractionIconsEnabled && Plugin.Configuration.HoverIconEnabled,
            SetVisible = v =>
            {
                Plugin.Configuration.HoverIconEnabled = v;
                if (v) Plugin.Configuration.InteractionIconsEnabled = true;
                Plugin.Configuration.Save();
            },
            GetScale = () => Plugin.Configuration.HoverIconScale,
            SetScale = (s, final) =>
            {
                Plugin.Configuration.HoverIconScale = s;
                if (final) Plugin.Configuration.Save();
            },
            MinScale = 0.4f,
            MaxScale = 3f,
            DrawSettings = () => { if (DrawHoverIconSettings(Plugin.Configuration)) Plugin.Configuration.Save(); },
            ResetSettings = () => { ResetProps(HoverProps); Plugin.Configuration.Save(); },
        });

        // Symbole am Namensschild: kein frei verschiebbares Element, im Editor als Beispiel-Namensschild unten in der Mitte
        SharedUi.Layout.LayoutHub.Register(new SharedUi.Layout.LayoutElement
        {
            Id = "immersify.nameicons",
            DrawnOnTop = true,
            UsesCanvas = true,
            Label = "Symbole an Namen",
            GetRect = InteractionIcons.NamePreviewRect,
            Move = (_, _) => { },
            IsLocked = () => true,
            IsVisible = () => Plugin.Configuration.InteractionIconsEnabled && Plugin.Configuration.NameIconsEnabled,
            SetVisible = v =>
            {
                Plugin.Configuration.NameIconsEnabled = v;
                if (v) Plugin.Configuration.InteractionIconsEnabled = true;
                Plugin.Configuration.Save();
            },
            DrawSettings = () => { if (DrawNameIconSettings(Plugin.Configuration)) Plugin.Configuration.Save(); },
            ResetSettings = () => { ResetProps(NameProps); Plugin.Configuration.Save(); },
        });

    }

    protected override IReadOnlyList<(FontAwesomeIcon Icon, string Label)> Pages => PageList;

    protected override string Footer => $"Immersify {Plugin.VersionString}";

    protected override void Save() => Plugin.Configuration.Save();

    protected override object? Config => Plugin.Configuration;

    protected override object? NewDefaultConfig() => new Configuration();

    /// <summary>Einstellungen je Seite (für „Standardeinstellungen zurücksetzen“ und den Verlauf).</summary>
    protected override string[]? PageProperties(int index) => index switch
    {
        0 => new[] { nameof(Configuration.UiTheme), nameof(Configuration.UiAccent), nameof(Configuration.Layout) },
        1 => new[]
        {
            nameof(Configuration.Enabled), nameof(Configuration.HoldKey), nameof(Configuration.Mode), nameof(Configuration.DoubleTapSprint),
            nameof(Configuration.DoubleTapWindowMs), nameof(Configuration.IgnoreWhileTyping), nameof(Configuration.IgnoreWithOtherModifiers), nameof(Configuration.ShiftOnlyPhysical),
        },
        2 => new[]
        {
            nameof(Configuration.ActionCamFeature), nameof(Configuration.ActionCamToggleKey), nameof(Configuration.ActionCamFreeCursorKey),
            nameof(Configuration.ActionCamSensitivity), nameof(Configuration.ActionCamInvertX), nameof(Configuration.ActionCamInvertY),
            nameof(Configuration.ActionCamForceLegacy), nameof(Configuration.ActionCamHideCursor),
            nameof(Configuration.ActionCamPauseOnGameWindows), nameof(Configuration.ActionCamPauseOnPluginWindows),
            nameof(Configuration.ActionCamPad), nameof(Configuration.ActionCamPadSpeed), nameof(Configuration.ActionCamPadInvertX),
            nameof(Configuration.ActionCamPadInvertY), nameof(Configuration.ActionCamPadToggleMod), nameof(Configuration.ActionCamPadToggleBtn),
            nameof(Configuration.ActionCamPadTargetBtn), nameof(Configuration.ActionCamPadFocusBtn), nameof(Configuration.ActionCamFocusRate),
            nameof(Configuration.ActionCamFocusMarker),
        },
        4 => new[] { nameof(Configuration.InteractionIconsEnabled), nameof(Configuration.InteractionIconsOriginal) }.Concat(HoverProps).Concat(NameProps).ToArray(),
        3 => new[]
        {
            nameof(Configuration.CrosshairEnabled), nameof(Configuration.CrosshairSize), nameof(Configuration.CrosshairGap),
            nameof(Configuration.CrosshairThickness), nameof(Configuration.CrosshairDot), nameof(Configuration.CrosshairColor), nameof(Configuration.CrosshairColorSlot),
            nameof(Configuration.CrosshairOffsetX), nameof(Configuration.CrosshairOffsetY), nameof(Configuration.CrosshairScale),
            nameof(Configuration.CrosshairLocked),
        },
        5 => new[] { nameof(Configuration.FpsLimitEnabled), nameof(Configuration.FpsLimitReleaseMs), nameof(Configuration.FpsRules) },
        _ => null,
    };

    protected override bool DrawPage(int index)
    {
        var cfg = Plugin.Configuration;
        return index switch
        {
            0 => DrawGeneral(cfg),
            1 => DrawWalk(cfg),
            2 => DrawActionCam(cfg),
            3 => DrawCrosshair(cfg),
            4 => DrawInteraction(cfg),
            5 => DrawFps(cfg),
            _ => false,
        };
    }

    private static float S => ImGuiHelpers.GlobalScale;

    private VirtualKey[] Keys => keys ??= Preferred
        .Where(Plugin.KeyState.IsVirtualKeyValid)
        .Concat(Plugin.KeyState.GetValidVirtualKeys().Where(k => !Preferred.Contains(k) && k != VirtualKey.NO_KEY))
        .ToArray();

    private static bool PadButton(string label, ushort current, Action<ushort> set, string? tooltip = null)
    {
        var b = (FFXIVClientStructs.FFXIV.Client.System.Input.GamepadButtonsFlags)current;
        if (!Gamepad.ButtonCombo(label, ref b, tooltip)) return false;
        set((ushort)b);
        return true;
    }

    private bool KeyCombo(string label, VirtualKey current, Action<VirtualKey> set, bool allowNone = false, string? tooltip = null)
    {
        var width = Widgets.Row(label, tooltip, 140f * S);
        ImGui.SetNextItemWidth(Widgets.ComboWidth(width));
        var changed = false;
        using var combo = ImRaii.Combo("##" + label, Loc.T(Util.KeyName(current)));
        if (!combo.Success) return false;
        if (allowNone && ImGui.Selectable(Loc.T(Util.KeyName(VirtualKey.NO_KEY)), current == VirtualKey.NO_KEY))
        {
            set(VirtualKey.NO_KEY);
            changed = true;
        }

        foreach (var k in Keys)
        {
            if (ImGui.Selectable(Loc.T(Util.KeyName(k)) + "##k" + (int)k, k == current))
            {
                set(k);
                changed = true;
            }

            if (k == current) ImGui.SetItemDefaultFocus();
        }

        return changed;
    }

    private static bool Toggle(string label, bool value, Action<bool> set, string? tooltip = null)
    {
        var v = value;
        if (!Widgets.Toggle(label, ref v, tooltip)) return false;
        set(v);
        return true;
    }

    /// <summary>Kleine Statusplakette (farbiger Punkt + Text).</summary>
    private static void Status(string text, bool good)
    {
        text = Loc.T(text);
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        var ts = ImGui.CalcTextSize(text);
        var size = new Vector2(ts.X + 34f * S, h); // links Punkt (Mitte 13), rechts 12 px Rand
        var col = good ? Theme.Accent : Theme.P.TextDim;
        dl.AddRectFilled(pos, pos + size, Theme.U32(Theme.Alpha(col, 0.16f)), h / 2f);
        dl.AddCircleFilled(pos + new Vector2(13f * S, h / 2f), 4f * S, Theme.U32(col), 12);
        dl.AddText(pos + new Vector2(22f * S, (h - ts.Y) / 2f), Theme.U32(Theme.P.Text), text);
        ImGui.Dummy(size);
    }

    private bool DrawWalk(Configuration cfg)
    {
        var changed = false;
        Widgets.Section("Gehen per Taste");
        Widgets.BeginCard();
        changed |= Toggle("Gehen per Taste aktiv", cfg.Enabled, v => cfg.Enabled = v);
        changed |= KeyCombo("Taste", cfg.HoldKey, k => cfg.HoldKey = k);

        Widgets.Row("Beim Halten der Taste");
        var mode = (int)cfg.Mode;
        if (Widgets.Segmented("mode", ref mode, new[] { "Gehen", "Gehen/Rennen umkehren", "Rennen" }))
        {
            cfg.Mode = (HoldMode)mode;
            changed = true;
        }

        Widgets.Hint(cfg.Mode switch
        {
            HoldMode.Walk => "Gedrückt = gehen, losgelassen = wieder wie vorher.",
            HoldMode.Run => "Standardmäßig gehst du. Gedrückt = rennen.",
            _ => "Hast du im Spiel auf Gehen umgeschaltet, rennst du, solange die Taste gedrückt ist.",
        });
        if (cfg.Mode == HoldMode.Run)
            Status(plugin.Walk.IsActive ? "renne gerade (Taste gedrückt)" : "gehe (Taste losgelassen)", plugin.Walk.IsActive);
        else
            Status(plugin.Walk.IsActive ? "gehe gerade (Taste gedrückt)" : "inaktiv", plugin.Walk.IsActive);
        Widgets.EndCard();

        Widgets.Section("Sprint");
        Widgets.BeginCard();
        changed |= Toggle("Taste zweimal kurz drücken = Sprint", cfg.DoubleTapSprint, v => cfg.DoubleTapSprint = v,
                          "Hältst du nach dem zweiten Druck fest, rennst du, bis du loslässt.");
        if (cfg.DoubleTapSprint)
        {
            float win = cfg.DoubleTapWindowMs;
            if (Widgets.Slider("Zeitfenster", ref win, 150f, 600f, "%.0f ms"))
            {
                cfg.DoubleTapWindowMs = (int)MathF.Round(win);
                changed = true;
            }
        }

        Widgets.EndCard();

        Widgets.Section("Konflikte vermeiden");
        Widgets.BeginCard();
        changed |= Toggle("Nicht beim Tippen (Chat, Textfelder)", cfg.IgnoreWhileTyping, v => cfg.IgnoreWhileTyping = v);
        changed |= Toggle("Nicht, wenn zusätzlich Strg oder Alt gedrückt ist", cfg.IgnoreWithOtherModifiers, v => cfg.IgnoreWithOtherModifiers = v);
        changed |= Toggle("Nur echtes Shift der Tastatur", cfg.ShiftOnlyPhysical, v => cfg.ShiftOnlyPhysical = v,
                          "Shift, das eine Maus- oder Makrosoftware schickt, zählt nicht. Künstliches Shift von Windows bei Ziffernblock-Tasten (z. B. Num 8 auf einer Maustaste) wird immer ignoriert.");
        Widgets.EndCard();

        Widgets.Hint("Hinweis: Die Taste geht weiterhin auch ans Spiel. Liegt im Spiel etwas auf dieser Taste allein, passiert beides.");
        return changed;
    }

    private bool DrawActionCam(Configuration cfg)
    {
        var changed = false;
        var cam = plugin.ActionCam;

        Widgets.Section("Status");
        Widgets.BeginCard();
        changed |= Toggle("Action Cam verfügbar", cfg.ActionCamFeature, v => cfg.ActionCamFeature = v);
        if (Widgets.AccentButton(cam.Enabled ? "  Action Cam ausschalten  " : "  Action Cam einschalten  "))
            cam.Toggle();
        ImGui.SameLine();
        Status(!cam.Enabled ? "aus" : cam.Running ? "läuft" : $"{Loc.T("pausiert:")} {PauseText(cam.PauseReason)}", cam.Enabled && cam.Running);
        Widgets.Hint($"{Loc.T("Diagnose:")} {cam.HookStatus}");
        if (SharedUi.Widgets.Button(Loc.T(DiagLog.Recording ? "Diagnose-Aufnahme stoppen" : "Diagnose-Aufnahme starten (max. 60 s)") + "##diag"))
            DiagLog.Toggle();
        if (ImGui.IsItemHovered())
            Widgets.Tooltip(Loc.English ? $"Writes camera and input data per frame to {DiagLog.LogDir()}\nAlso via /immersify log." : $"Schreibt pro Frame Kamera- und Eingabedaten nach {DiagLog.LogDir()}\nAuch per /immersify log.");
        Widgets.EndCard();

        Widgets.Section("Tasten");
        Widgets.BeginCard();
        changed |= KeyCombo("Umschalttaste", cfg.ActionCamToggleKey, k => cfg.ActionCamToggleKey = k, allowNone: true, tooltip: "Alternativ: /immersify cam");
        changed |= KeyCombo("Maus freigeben (halten)", cfg.ActionCamFreeCursorKey, k => cfg.ActionCamFreeCursorKey = k, allowNone: true);
        Widgets.EndCard();

        Widgets.Section("Steuerung");
        Widgets.BeginCard();
        var sens = cfg.ActionCamSensitivity;
        if (Widgets.Slider("Empfindlichkeit", ref sens, 0.02f, 0.6f, "%.2f °/px"))
        {
            cfg.ActionCamSensitivity = sens;
            changed = true;
        }

        changed |= Toggle("Horizontal umkehren", cfg.ActionCamInvertX, v => cfg.ActionCamInvertX = v);
        changed |= Toggle("Vertikal umkehren", cfg.ActionCamInvertY, v => cfg.ActionCamInvertY = v);
        changed |= Toggle("Legacy-Steuerung erzwingen, solange die Action Cam an ist", cfg.ActionCamForceLegacy, v => cfg.ActionCamForceLegacy = v,
                          "Beim Ausschalten der Action Cam wird dein vorheriger Steuerungsmodus wiederhergestellt.");
        changed |= Toggle("Mauszeiger verstecken", cfg.ActionCamHideCursor, v => cfg.ActionCamHideCursor = v);
        changed |= Toggle("Pausieren, wenn ein Spielfenster offen ist", cfg.ActionCamPauseOnGameWindows, v => cfg.ActionCamPauseOnGameWindows = v,
                          "Inventar, Charakter, Händler usw. – dann ist die Maus frei.");
        changed |= Toggle("Pausieren, wenn ein Plugin-Fenster aktiv ist", cfg.ActionCamPauseOnPluginWindows, v => cfg.ActionCamPauseOnPluginWindows = v);
        Widgets.EndCard();

        Widgets.Section("Gamecontroller", "Rechter Stick dreht die Kamera, Tasten zum Umschalten und Zielen.");
        Widgets.BeginCard();
        changed |= Toggle("Action Cam mit dem Controller steuern", cfg.ActionCamPad, v => cfg.ActionCamPad = v);
        if (cfg.ActionCamPad)
        {
            changed |= PadButton("Umschalten: Zusatztaste halten", cfg.ActionCamPadToggleMod, v => cfg.ActionCamPadToggleMod = v,
                                 "„Keine“ = die Umschalttaste allein schaltet um.");
            changed |= PadButton("Umschalten: Taste", cfg.ActionCamPadToggleBtn, v => cfg.ActionCamPadToggleBtn = v);
            changed |= PadButton("Ziel unter dem Fadenkreuz wählen", cfg.ActionCamPadTargetBtn, v => cfg.ActionCamPadTargetBtn = v,
                                 "Nur bei laufender Action Cam; das Spiel bekommt die Taste dann nicht.");
            changed |= PadButton("Fokus-Modus (Kamera folgt dem Ziel)", cfg.ActionCamPadFocusBtn, v => cfg.ActionCamPadFocusBtn = v,
                                 "Wie die Zielfixierung des Spiels (L3): Die Kamera dreht sich waagerecht zum Ziel, auf und ab bleibt frei. Erneut drücken oder kein Ziel mehr = aus. Ohne Ziel bekommt das Spiel die Taste (Waffe ziehen).");
            var fr = cfg.ActionCamFocusRate;
            if (Widgets.Slider("Fokus: Nachführen", ref fr, 2f, 20f, "%.0f"))
            {
                cfg.ActionCamFocusRate = fr;
                changed = true;
            }

            changed |= Toggle("Fokusziel markieren", cfg.ActionCamFocusMarker, v => cfg.ActionCamFocusMarker = v);
            if (plugin.ActionCam.Focused) Widgets.Hint($"{Loc.T("Fokus auf:")} {plugin.ActionCam.FocusName}");
            var ps = cfg.ActionCamPadSpeed;
            if (Widgets.Slider("Drehgeschwindigkeit (rechter Stick)", ref ps, 40f, 400f, "%.0f °/s"))
            {
                cfg.ActionCamPadSpeed = ps;
                changed = true;
            }

            changed |= Toggle("Stick horizontal umkehren", cfg.ActionCamPadInvertX, v => cfg.ActionCamPadInvertX = v);
            changed |= Toggle("Stick vertikal umkehren", cfg.ActionCamPadInvertY, v => cfg.ActionCamPadInvertY = v);
        }

        Widgets.EndCard();

        Widgets.Hint("Bei aktiver Action Cam wirken Links-/Rechtsklick auf das, was unter dem Fadenkreuz liegt. Das Einstellungsfenster pausiert die Action Cam, solange es den Fokus hat.");
        return changed;
    }

    /// <summary>Seite „Fadenkreuz“: nur Schalter und Element; Einstellungen im Layout-Editor (Panel).</summary>
    private bool DrawCrosshair(Configuration cfg)
    {
        var changed = false;
        ComponentList.Begin("Fadenkreuz", "Wird angezeigt, solange die Action Cam läuft. Form, Farbe, Größe und Position stellst du im Layout-Editor direkt am Fadenkreuz ein.");
        var on = cfg.CrosshairEnabled;
        if (ComponentList.Master("Fadenkreuz anzeigen", ref on))
        {
            cfg.CrosshairEnabled = on;
            changed = true;
        }

        if (cfg.CrosshairEnabled)
        {
            ComponentList.Items();
            ComponentList.Row("immersify.crosshair", "Fadenkreuz", $"{cfg.CrosshairScale * 100f:0} %");
        }

        ComponentList.End();
        if (cfg.CrosshairEnabled) DrawCrosshairPreview(cfg);
        return changed;
    }

    private static readonly string[] HoverProps =
    {
        nameof(Configuration.HoverIconEnabled), nameof(Configuration.HoverIconOffsetX), nameof(Configuration.HoverIconOffsetY),
        nameof(Configuration.HoverIconScale), nameof(Configuration.HoverIconOpacity), nameof(Configuration.HoverIconLocked),
    };

    private static readonly string[] NameProps =
    {
        nameof(Configuration.NameIconsEnabled), nameof(Configuration.NameIconsMode), nameof(Configuration.NameIconsOnlyActionCam),
        nameof(Configuration.NameIconsMaxDistance), nameof(Configuration.NameIconsTalk), nameof(Configuration.NameIconsInteract),
        nameof(Configuration.NameIconsAttack), nameof(Configuration.NameIconsHighlightHover), nameof(Configuration.NameIconScale),
        nameof(Configuration.NameIconOpacity), nameof(Configuration.NameIconGap), nameof(Configuration.NameIconOffsetX),
        nameof(Configuration.NameIconOffsetY), nameof(Configuration.NameIconsEmbed), nameof(Configuration.NameIconTalkId),
        nameof(Configuration.NameIconInteractId), nameof(Configuration.NameIconAttackId),
    };

    // Auswahl an Spiel-Icons für die Symbole im Namensschild
    private static readonly uint[] TalkIcons = { 61397, 63933, 66473, 66321, 61765, 60046 };
    private static readonly uint[] InteractIcons = { 61511, 61512, 66460, 61521 };
    private static readonly uint[] AttackIcons = { 66461, 61481, 62001 };

    private static bool GameIconPicker(string label, string id, uint[] options, uint current, Action<uint> set)
    {
        var changed = false;
        ImGui.TextUnformatted(Loc.T(label));
        var size = new Vector2(28f, 28f) * ImGuiHelpers.GlobalScale;
        for (var i = 0; i < options.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new Dalamud.Interface.Textures.GameIconLookup(options[i]));
            var sel = options[i] == current;
            var pos = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##{id}{i}", size + new Vector2(6f)))
            {
                set(options[i]);
                changed = true;
            }
            var dl = ImGui.GetWindowDrawList();
            if (sel || ImGui.IsItemHovered())
                dl.AddRectFilled(pos, pos + size + new Vector2(6f), Theme.U32(Theme.Alpha(Theme.Accent, sel ? 0.35f : 0.15f)), 4f);
            if (sel) dl.AddRect(pos, pos + size + new Vector2(6f), Theme.U32(Theme.Accent), 4f, ImDrawFlags.None, 1.5f);
            dl.AddImage(tex.Handle, pos + new Vector2(3f), pos + new Vector2(3f) + size);
        }
        return changed;
    }

    /// <summary>Setzt die genannten Einstellungen auf die Standardwerte.</summary>
    /// <summary>Zurücksetzen einer Panel-Gruppe (jede Gruppe einzeln, Knopf oben = ganzes Element).</summary>
    private static void GroupReset(params string[] props)
    {
        ResetProps(props);
        Plugin.Configuration.Save();
    }

    private static void ResetProps(string[] props)
    {
        var def = new Configuration();
        foreach (var name in props)
        {
            var p = typeof(Configuration).GetProperty(name);
            if (p != null && p.CanWrite) p.SetValue(Plugin.Configuration, p.GetValue(def));
        }
    }

    private bool DrawInteraction(Configuration cfg)
    {
        var changed = false;
        ComponentList.Begin("Interaktions-Symbole",
            "Zeigt bei aktiver Action Cam, womit du interagieren kannst, z. B. die Sprechblase bei NPCs. Verwendet werden die Original-Mauszeiger des Spiels, sobald das Spiel sie einmal angezeigt hat.");
        var on = cfg.InteractionIconsEnabled;
        if (ComponentList.Master("Interaktions-Symbole anzeigen", ref on))
        {
            cfg.InteractionIconsEnabled = on;
            changed = true;
        }

        if (cfg.InteractionIconsEnabled)
        {
            ComponentList.Items();
            var hover = cfg.HoverIconEnabled;
            if (ComponentList.Row("immersify.hovericon", "Symbol am Fadenkreuz", ref hover, $"{cfg.HoverIconScale * 100f:0} %"))
            {
                cfg.HoverIconEnabled = hover;
                changed = true;
            }

            var names = cfg.NameIconsEnabled;
            if (ComponentList.Row("immersify.nameicons", "Symbole an Namen", ref names,
                    cfg.NameIconsMode == 0 ? Loc.T("alle in Reichweite") : Loc.T("nur unter dem Fadenkreuz")))
            {
                cfg.NameIconsEnabled = names;
                changed = true;
            }
        }

        ComponentList.End();

        if (cfg.InteractionIconsEnabled)
        {
            Widgets.Section("Symbole");
            Widgets.BeginCard();
            changed |= Toggle("Original-Mauszeiger des Spiels verwenden", cfg.InteractionIconsOriginal, v => cfg.InteractionIconsOriginal = v,
                "Aus: einfache Ersatzsymbole. An: die echten Mauszeiger des Spiels. Sie werden eingelesen, sobald das Spiel sie einmal zeigt (einmal ohne Action Cam mit der Maus über einen NPC fahren genügt).");
            Widgets.Hint(Loc.T("Eingelesene Original-Symbole") + $": {plugin.Icons.CachedCount}");
            if (plugin.Icons.CachedCount > 0 && SharedUi.Widgets.Button(Loc.T("Eingelesene Symbole verwerfen") + "##iconcache"))
                plugin.Icons.ClearCache();
            Widgets.Hint(Loc.T("Diagnose Mauszeiger") + $": {plugin.Icons.HoverDiag}");
            Widgets.Hint(Loc.T("Diagnose Namensschilder") + $": {plugin.Icons.NameDiag}");
            if (SharedUi.Widgets.Button(Loc.T("Namensschild-Diagnose speichern") + "##namesnap"))
                plugin.Icons.RequestNameSnapshot();
            if (plugin.Icons.LastSnapshotFile != null)
                Widgets.Hint(Loc.T("Gespeichert") + ": " + plugin.Icons.LastSnapshotFile);
            Widgets.EndCard();
        }

        return changed;
    }

    /// <summary>Panel im Layout-Editor: Symbol am Fadenkreuz.</summary>
    private bool DrawHoverIconSettings(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("hv.look", FontAwesomeIcon.MousePointer, "Symbol am Fadenkreuz", "Zeigt das Symbol, das der Mauszeiger gerade hätte, neben dem Fadenkreuz.", true, () => GroupReset(nameof(Configuration.HoverIconScale), nameof(Configuration.HoverIconOpacity), nameof(Configuration.HoverIconOffsetX), nameof(Configuration.HoverIconOffsetY))))
        {
            {
                var k = cfg.HoverIconScale;
                if (SharedUi.Layout.LayoutHub.ScaleSlider("Skalierung", ref k, 0.4f, 3f, basePixels: SharedUi.Layout.LayoutHub.BaseWidth("immersify.hovericon")))
                {
                    cfg.HoverIconScale = k;
                    changed = true;
                }

                var a = cfg.HoverIconOpacity;
                if (Widgets.SliderPercent("Deckkraft", ref a, 0.2f, 1f))
                {
                    cfg.HoverIconOpacity = a;
                    changed = true;
                }

                var x = cfg.HoverIconOffsetX;
                if (Widgets.Slider("Abstand waagerecht", ref x, -150f, 150f, "%.0f px"))
                {
                    cfg.HoverIconOffsetX = x;
                    changed = true;
                }

                var y = cfg.HoverIconOffsetY;
                if (Widgets.Slider("Abstand senkrecht", ref y, -150f, 150f, "%.0f px"))
                {
                    cfg.HoverIconOffsetY = y;
                    changed = true;
                }
            }

        }

        Widgets.EndCardGroup();
        return changed;
    }

    /// <summary>Panel im Layout-Editor: Symbole an Namensschildern.</summary>
    private bool DrawNameIconSettings(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("ni.show", FontAwesomeIcon.Eye, "Symbole an Namen", "Setzt das Interaktions-Symbol vorn an das Namensschild von NPCs und Objekten.", true, () => GroupReset(nameof(Configuration.NameIconsMode), nameof(Configuration.NameIconsMaxDistance), nameof(Configuration.NameIconsHighlightHover), nameof(Configuration.NameIconsOnlyActionCam))))
        {
            {
                var mode = cfg.NameIconsMode;
                if (Widgets.Choice("Anzeigen für", "nimode", ref mode, new[] { Loc.T("alle in Reichweite"), Loc.T("nur unter dem Fadenkreuz") }))
                {
                    cfg.NameIconsMode = mode;
                    changed = true;
                }

                if (cfg.NameIconsMode == 0)
                {
                    var d = cfg.NameIconsMaxDistance;
                    if (Widgets.Slider("Reichweite", ref d, 3f, 50f, "%.0f m"))
                    {
                        cfg.NameIconsMaxDistance = d;
                        changed = true;
                    }

                    changed |= Toggle("Objekt unter dem Fadenkreuz hervorheben", cfg.NameIconsHighlightHover, v => cfg.NameIconsHighlightHover = v,
                        "Die übrigen Symbole werden etwas blasser gezeigt.");
                }

                changed |= Toggle("Nur bei aktiver Action Cam", cfg.NameIconsOnlyActionCam, v => cfg.NameIconsOnlyActionCam = v);
            }

        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ni.kinds", FontAwesomeIcon.ListUl, "Welche Objekte", null, false, () => GroupReset(nameof(Configuration.NameIconsTalk), nameof(Configuration.NameIconsInteract), nameof(Configuration.NameIconsAttack))))
        {
            {
                changed |= Toggle("Ansprechbare NPCs (Sprechblase)", cfg.NameIconsTalk, v => cfg.NameIconsTalk = v);
                changed |= Toggle("Objekte, Ätheryten, Schatztruhen, Sammelstellen", cfg.NameIconsInteract, v => cfg.NameIconsInteract = v);
                changed |= Toggle("Feinde (Angriff)", cfg.NameIconsAttack, v => cfg.NameIconsAttack = v);
            }

        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ni.look", FontAwesomeIcon.PaintBrush, "Aussehen", null, false, () => GroupReset(nameof(Configuration.NameIconScale), nameof(Configuration.NameIconOpacity), nameof(Configuration.NameIconGap), nameof(Configuration.NameIconOffsetX), nameof(Configuration.NameIconOffsetY), nameof(Configuration.NameIconsEmbed), nameof(Configuration.NameIconTalkId), nameof(Configuration.NameIconInteractId), nameof(Configuration.NameIconAttackId))))
        {
            var embed = cfg.NameIconsEmbed ? 0 : 1;
            if (Widgets.Choice("Darstellung", "niembed", ref embed, new[] { Loc.T("im Namensschild (Spiel-Symbol)"), Loc.T("darübergelegt (Mauszeiger-Bild)") }))
            {
                cfg.NameIconsEmbed = embed == 0;
                changed = true;
            }

            if (cfg.NameIconsEmbed)
            {
                Widgets.Hint(Loc.T("Das Spiel zeichnet das Symbol selbst vor dem Namen. Es wird mit dem Namen verdeckt und ausgeblendet; Größe und Lage bestimmt das Spiel."));
                changed |= GameIconPicker("Sprechen", "nit", TalkIcons, cfg.NameIconTalkId, v => cfg.NameIconTalkId = v);
                changed |= GameIconPicker("Benutzen", "nii", InteractIcons, cfg.NameIconInteractId, v => cfg.NameIconInteractId = v);
                changed |= GameIconPicker("Angreifen", "nia", AttackIcons, cfg.NameIconAttackId, v => cfg.NameIconAttackId = v);
            }
            else
            {
                var k = cfg.NameIconScale;
                if (SharedUi.Layout.LayoutHub.ScaleSlider("Skalierung", ref k, 0.4f, 3f, basePixels: SharedUi.Layout.LayoutHub.BaseWidth("immersify.nameicons")))
                {
                    cfg.NameIconScale = k;
                    changed = true;
                }

                var a = cfg.NameIconOpacity;
                if (Widgets.SliderPercent("Deckkraft", ref a, 0.2f, 1f))
                {
                    cfg.NameIconOpacity = a;
                    changed = true;
                }

                var g = cfg.NameIconGap;
                if (Widgets.Slider("Abstand zum Namen", ref g, -10f, 30f, "%.0f px"))
                {
                    cfg.NameIconGap = g;
                    changed = true;
                }

                var x = cfg.NameIconOffsetX;
                if (Widgets.Slider("Feinkorrektur waagerecht", ref x, -60f, 60f, "%.0f px"))
                {
                    cfg.NameIconOffsetX = x;
                    changed = true;
                }

                var y = cfg.NameIconOffsetY;
                if (Widgets.Slider("Feinkorrektur senkrecht", ref y, -40f, 40f, "%.0f px"))
                {
                    cfg.NameIconOffsetY = y;
                    changed = true;
                }
            }

        }

        Widgets.EndCardGroup();
        return changed;
    }

    /// <summary>Einstellungen des Fadenkreuzes (Panel im Layout-Editor).</summary>
    private bool DrawCrosshairSettings(Configuration cfg)
    {
        var changed = false;
        if (Widgets.BeginCardGroup("ch.look", FontAwesomeIcon.Crosshairs, "Fadenkreuz", null, true, () => GroupReset(nameof(Configuration.CrosshairScale), nameof(Configuration.CrosshairSize), nameof(Configuration.CrosshairGap), nameof(Configuration.CrosshairThickness), nameof(Configuration.CrosshairDot), nameof(Configuration.CrosshairColor), nameof(Configuration.CrosshairColorSlot))))
        {
            {
                var k = cfg.CrosshairScale;
                if (SharedUi.Layout.LayoutHub.ScaleSlider("Skalierung", ref k, 0.5f, 4f, basePixels: SharedUi.Layout.LayoutHub.BaseWidth("immersify.crosshair")))
                {
                    cfg.CrosshairScale = k;
                    changed = true;
                }


                var s = cfg.CrosshairSize;
                if (Widgets.Slider("Länge", ref s, 0f, 30f, "%.0f px"))
                {
                    cfg.CrosshairSize = s;
                    changed = true;
                }

                var g = cfg.CrosshairGap;
                if (Widgets.Slider("Abstand", ref g, 0f, 20f, "%.0f px"))
                {
                    cfg.CrosshairGap = g;
                    changed = true;
                }

                var t = cfg.CrosshairThickness;
                if (Widgets.Slider("Dicke", ref t, 1f, 6f, "%.1f px"))
                {
                    cfg.CrosshairThickness = t;
                    changed = true;
                }

                changed |= Toggle("Punkt in der Mitte", cfg.CrosshairDot, v => cfg.CrosshairDot = v);
                var col = cfg.CrosshairColor;
                var slot = cfg.CrosshairColorSlot;
                if (Widgets.ColorSlotRow("Farbe", ref slot, ref col, alpha: true))
                {
                    cfg.CrosshairColor = col;
                    cfg.CrosshairColorSlot = slot;
                    changed = true;
                }
            }

        }

        Widgets.EndCardGroup();
        return changed;
    }

    /// <summary>Vorschau des Fadenkreuzes in einer kleinen Fläche.</summary>
    private static void DrawCrosshairPreview(Configuration cfg)
    {
        Widgets.Section("Vorschau");
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 110f * S);
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilledMultiColor(pos, pos + size, Theme.U32(Theme.Rgb(0x3A, 0x4A, 0x5A)), Theme.U32(Theme.Rgb(0x2A, 0x3A, 0x30)),
                                   Theme.U32(Theme.Rgb(0x1E, 0x24, 0x1C)), Theme.U32(Theme.Rgb(0x26, 0x2A, 0x34)));
        dl.AddRect(pos, pos + size, Theme.U32(Theme.P.Border), 10f * S);
        var c = pos + size / 2f;
        var col = Theme.U32(cfg.CrosshairColorResolved());
        var shadow = Theme.U32(new Vector4(0, 0, 0, 0.5f * cfg.CrosshairColorResolved().W));
        var gap = cfg.CrosshairGap * S;
        var len = cfg.CrosshairSize * S;
        var th = cfg.CrosshairThickness * S;
        foreach (var d in new[] { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1) })
        {
            if (len <= 0) break;
            dl.AddLine(c + d * gap, c + d * (gap + len), shadow, th + 2f);
            dl.AddLine(c + d * gap, c + d * (gap + len), col, th);
        }

        if (cfg.CrosshairDot)
        {
            dl.AddCircleFilled(c, th * 0.9f + 1f, shadow, 12);
            dl.AddCircleFilled(c, th * 0.9f, col, 12);
        }
    }

    /// <summary>Pausegrund aus dem ActionCamController übersetzen („Spielfenster offen (Name)“ mit Namen).</summary>
    private bool DrawFps(Configuration cfg)
    {
        var changed = false;
        var fps = plugin.Fps;

        Widgets.Section("Bildrate begrenzen");
        Widgets.BeginCard();
        changed |= Toggle("Bildrate in bestimmten Situationen begrenzen", cfg.FpsLimitEnabled, v => cfg.FpsLimitEnabled = v,
                          "Auch per /immersify fps on|off.");
        var label = FpsLimiter.Situations.FirstOrDefault(s => s.Id == fps.CurrentSituation).Label;
        if (fps.CurrentLimit > 0)
            Status($"{Loc.T("begrenzt auf")} {fps.CurrentLimit} FPS{(label != null ? " – " + Loc.T(label) : "")}", true);
        else
            Status(cfg.FpsLimitEnabled ? "keine Begrenzung gerade" : "aus", false);
        ImGui.SameLine();
        ImGui.TextDisabled($"{fps.MeasuredFps:0} FPS");
        float release = cfg.FpsLimitReleaseMs;
        if (Widgets.Slider("Nachlaufzeit", ref release, 0f, 3000f, "%.0f ms",
                           "So lange bleibt die Begrenzung nach dem Ende bestehen, damit sie zwischen zwei Textzeilen nicht kurz aufhebt."))
        {
            cfg.FpsLimitReleaseMs = (int)MathF.Round(release / 50f) * 50;
            changed = true;
        }
        Widgets.EndCard();

        Widgets.Section("Situationen");
        Widgets.BeginCard();
        foreach (var (id, text, hint) in FpsLimiter.Situations)
        {
            if (!cfg.FpsRules.TryGetValue(id, out var rule)) cfg.FpsRules[id] = rule = new FpsRule();
            using var pid = ImRaii.PushId((int)id);
            changed |= Toggle(text, rule.Enabled, v => rule.Enabled = v, hint);
            if (!rule.Enabled) continue;
            using (ImRaii.PushIndent(16f * S))
            {
                float target = rule.Fps;
                if (Widgets.Slider("Ziel-Bildrate", ref target, FpsLimiter.MinFps, 120f, "%.0f FPS"))
                {
                    rule.Fps = (int)MathF.Round(target);
                    changed = true;
                }
            }
        }
        Widgets.EndCard();

        Widgets.Hint("Gelten mehrere Situationen gleichzeitig, zählt die niedrigste Bildrate. Immersify ändert dafür keine Spieleinstellung: Es bremst nur, solange es geladen ist. Wird es entladen, läuft das Spiel sofort wieder mit deiner normalen Bildrate.");
        return changed;
    }

    private static string PauseText(string reason)
    {
        if (!Loc.English) return reason;
        const string game = "Spielfenster offen";
        if (reason.StartsWith(game + " (", StringComparison.Ordinal)) return "Game window open" + reason[game.Length..];
        return Loc.T(reason);
    }

    private static bool DrawGeneral(Configuration cfg)
    {
        var changed = false;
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
        changed |= SharedUi.Layout.LayoutHub.DrawSettingsCard();
        changed |= DrawDesign(cfg);
        // Gamecontroller in Plugin-Fenstern (eigene Datei, gilt für Simplify und Immersify)
        Widgets.Section("Gamecontroller", "Fenster und Menüs mit dem Controller bedienen. Die Action-Cam-Belegung steht auf der Seite Action Cam.");
        Widgets.BeginCard();
        Gamepad.DrawSettings();
        Widgets.EndCard();
        ChangeHistory.DrawAdvancedCard();
        return changed;
    }

    private static bool DrawDesign(Configuration cfg)
    {
        Widgets.Section("Fenster", "Farbschema, Akzentfarbe und Animationen, gleiches Design wie Simplify.");
        Widgets.BeginCard();
        var preset = cfg.UiTheme;
        var accent = cfg.UiAccent;
        var changed = Widgets.ThemePicker(ref preset, ref accent);
        if (changed)
        {
            cfg.UiTheme = preset;
            cfg.UiAccent = accent;
        }

        // Animationen (eigene Datei, gilt für Simplify und Immersify)
        Motion.DrawSettings();
        SharedUi.NativeHud.NativePunch.DrawSettings();
        Widgets.EndCard();
        return changed;
    }
}
