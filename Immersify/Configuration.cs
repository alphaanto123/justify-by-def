using System;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;

namespace Immersify;

public enum HoldMode
{
    /// <summary>Solange die Taste gehalten wird, wird gegangen (egal, was vorher eingestellt war).</summary>
    Walk,
    /// <summary>Solange die Taste gehalten wird, wird der aktuelle Modus umgekehrt (Gehen ↔ Rennen).</summary>
    Invert,
    /// <summary>Standardmäßig gehen; solange die Taste gehalten wird, wird gerannt.</summary>
    Run,
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Enabled { get; set; } = true;
    public VirtualKey HoldKey { get; set; } = VirtualKey.SHIFT;
    public HoldMode Mode { get; set; } = HoldMode.Run;
    /// <summary>Einmalige Umstellung bestehender Einstellungen auf „Rennen“.</summary>
    public bool RunModeMigrated { get; set; } = true;

    /// <summary>Nichts tun, während in ein Textfeld (Chat, Suche, ImGui) getippt wird.</summary>
    public bool IgnoreWhileTyping { get; set; } = true;

    /// <summary>Kein Eingriff, wenn zusätzlich Strg oder Alt gedrückt ist (Tastenkürzel wie Shift+Strg+…).</summary>
    public bool IgnoreWithOtherModifiers { get; set; } = true;

    /// <summary>Taste zweimal kurz hintereinander drücken = Sprint.</summary>
    public bool DoubleTapSprint { get; set; } = true;
    public int DoubleTapWindowMs { get; set; } = 300;

    /// <summary>Shift nur von der echten Tastatur zählen (von Maus-/Makrosoftware eingespielte Shift-Ereignisse ignorieren).</summary>
    public bool ShiftOnlyPhysical { get; set; } = true;

    // ---- Action Cam ----
    public bool ActionCamFeature { get; set; } = true;
    public VirtualKey ActionCamToggleKey { get; set; } = VirtualKey.CAPITAL;
    /// <summary>Solange gehalten, ist die Maus frei (z. B. um etwas anzuklicken).</summary>
    public VirtualKey ActionCamFreeCursorKey { get; set; } = VirtualKey.MENU;
    /// <summary>Grad Kameradrehung pro Pixel Mausbewegung.</summary>
    public float ActionCamSensitivity { get; set; } = 0.15f;
    public bool ActionCamInvertX { get; set; }
    public bool ActionCamInvertY { get; set; }
    public bool ActionCamHideCursor { get; set; } = true;
    /// <summary>Solange die Action Cam an ist, Legacy-Steuerung verwenden (danach alten Modus wiederherstellen).</summary>
    public bool ActionCamForceLegacy { get; set; } = true;
    public bool ActionCamPauseOnGameWindows { get; set; } = true;
    public bool ActionCamPauseOnPluginWindows { get; set; } = true;

    // ---- Action Cam mit Gamecontroller (Tasten als GamepadButtonsFlags-Bits, 0 = keine) ----
    public bool ActionCamPad { get; set; } = true;
    /// <summary>Grad pro Sekunde bei vollem Ausschlag des rechten Sticks.</summary>
    public float ActionCamPadSpeed { get; set; } = 160f;
    public bool ActionCamPadInvertX { get; set; }
    public bool ActionCamPadInvertY { get; set; }
    /// <summary>Umschalten = Zusatztaste halten + Taste drücken (Standard L1 + R3).</summary>
    public ushort ActionCamPadToggleMod { get; set; } = 0x100;
    public ushort ActionCamPadToggleBtn { get; set; } = 0x2000;
    /// <summary>Ziel unter dem Fadenkreuz wählen (Standard R3, nur bei laufender Action Cam).</summary>
    public ushort ActionCamPadTargetBtn { get; set; } = 0x2000;
    /// <summary>Fokus-Modus (wie die Zielfixierung des Spiels auf L3): Kamera richtet sich auf das Ziel aus. Standard L3.</summary>
    public ushort ActionCamPadFocusBtn { get; set; } = 0x400;
    /// <summary>Wie schnell die Kamera dem Fokusziel folgt (1/s).</summary>
    public float ActionCamFocusRate { get; set; } = 8f;
    public bool ActionCamFocusMarker { get; set; } = true;

    public bool CrosshairEnabled { get; set; } = true;
    public float CrosshairSize { get; set; } = 7f;
    public float CrosshairGap { get; set; } = 4f;
    public float CrosshairThickness { get; set; } = 2f;
    public bool CrosshairDot { get; set; } = true;
    public Vector4 CrosshairColor { get; set; } = new(1f, 1f, 1f, 0.9f);
    /// <summary>Palettenplatz der Fadenkreuzfarbe (SharedUi.ColorPalette), null = eigene Farbe <see cref="CrosshairColor"/>.</summary>
    public string? CrosshairColorSlot { get; set; }

    /// <summary>Tatsächliche Fadenkreuzfarbe (Palette oder eigene Farbe).</summary>
    public Vector4 CrosshairColorResolved() => SharedUi.ColorPalette.Resolve(CrosshairColorSlot, CrosshairColor);
    /// <summary>Versatz des Fadenkreuzes von der Bildschirmmitte (px), z. B. per Layout-Editor.</summary>
    public float CrosshairOffsetX { get; set; } = 0f;
    public float CrosshairOffsetY { get; set; } = 0f;
    /// <summary>Skalierung des Fadenkreuzes (Länge, Abstand, Stärke).</summary>
    public float CrosshairScale { get; set; } = 1f;
    public bool CrosshairLocked { get; set; } = false;

    // ---- Interaktions-Symbole (Action Cam) ----
    public bool InteractionIconsEnabled { get; set; } = true;
    /// <summary>Original-Mauszeiger des Spiels als Symbol verwenden (sonst Ersatzsymbole).</summary>
    public bool InteractionIconsOriginal { get; set; } = true;

    /// <summary>Symbol neben dem Fadenkreuz für das, was gerade darunter liegt.</summary>
    public bool HoverIconEnabled { get; set; } = true;
    public float HoverIconOffsetX { get; set; } = 26f;
    public float HoverIconOffsetY { get; set; } = 0f;
    public float HoverIconScale { get; set; } = 1f;
    public float HoverIconOpacity { get; set; } = 1f;
    public bool HoverIconLocked { get; set; } = false;

    /// <summary>Symbole vorn am Namensschild ansprechbarer NPCs und Objekte.</summary>
    public bool NameIconsEnabled { get; set; } = true;
    /// <summary>0 = alle in Reichweite, 1 = nur das Objekt unter dem Fadenkreuz.</summary>
    public int NameIconsMode { get; set; } = 0;
    public bool NameIconsOnlyActionCam { get; set; } = true;
    public float NameIconsMaxDistance { get; set; } = 15f;
    public bool NameIconsTalk { get; set; } = true;
    public bool NameIconsInteract { get; set; } = true;
    public bool NameIconsAttack { get; set; } = false;
    public bool NameIconsHighlightHover { get; set; } = true;
    public float NameIconScale { get; set; } = 1f;
    public float NameIconOpacity { get; set; } = 1f;
    public float NameIconGap { get; set; } = 4f;
    public float NameIconOffsetX { get; set; } = 0f;
    public float NameIconOffsetY { get; set; } = 0f;
    /// <summary>An: Spiel-Symbol im Namensschild (Symbolplatz vor dem Namen). Aus: Mauszeiger-Bild darübergelegt.</summary>
    public bool NameIconsEmbed { get; set; } = true;
    public uint NameIconTalkId { get; set; } = 61397;
    public uint NameIconInteractId { get; set; } = 61511;
    public uint NameIconAttackId { get; set; } = 66461;
    // Version für eigenes LoadIconTexture (nur Rückfall, falls das Spiel die Textur nicht selbst lädt)
    public int NameIconLoadVersion { get; set; } = 1;

    // ---- Bildrate begrenzen (eigener Begrenzer, ändert keine Spieleinstellung) ----
    public bool FpsLimitEnabled { get; set; } = true;
    /// <summary>So lange bleibt die Begrenzung nach dem Ende der Situation bestehen (ms), damit sie zwischen Textzeilen nicht springt.</summary>
    public int FpsLimitReleaseMs { get; set; } = 750;
    /// <summary>Je Situation an/aus und Ziel-Bildrate. Gilt mehr als eine, zählt die niedrigste.</summary>
    public System.Collections.Generic.Dictionary<FpsSituation, FpsRule> FpsRules { get; set; } = FpsLimiter.DefaultRules();

    // ---- Design (gemeinsam mit Mapify, siehe SharedUi) ----
    public SharedUi.UiThemePreset UiTheme { get; set; } = SharedUi.UiThemePreset.Graphit;
    /// <summary>Akzentfarbe der Fenster; W = 0 bedeutet „Farbe des Schemas“.</summary>
    public Vector4 UiAccent { get; set; } = Vector4.Zero;

    // ---- Sprache der Oberfläche (SharedUi.Loc) ----
    public SharedUi.UiLanguage Language { get; set; } = SharedUi.UiLanguage.Auto;

    // ---- Gemeinsamer Layout-Modus (SharedUi.Layout) ----
    public SharedUi.Layout.LayoutSettings Layout { get; set; } = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
