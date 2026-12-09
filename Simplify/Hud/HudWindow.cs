using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using SharedUi.Layout;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace Simplify.Hud;

/// <summary>
/// Skalierung des Elements, das gerade gezeichnet wird. Alle Zeichenhilfen (Leisten, Slots, Texte) rechnen mit
/// <see cref="S"/> = Dalamud-Skalierung × Element-Skalierung; außerhalb eines Elements ist die Element-Skalierung 1.
/// </summary>
public static class HudScale
{
    public static float Current { get; internal set; } = 1f;
    public static float S => ImGuiHelpers.GlobalScale * Current;

    /// <summary>Element, das gerade gezeichnet wird (für die Größe seiner Teile).</summary>
    public static string? Element { get; internal set; }

    /// <summary>Größe eines Teils des gerade gezeichneten Elements (1 = wie das Element).</summary>
    public static float Part(string part) =>
        Element != null && Plugin.Configuration.Layout.TryGetValue(Element, out var e) ? SizeScopes.Part(e.PartScales, part) : 1f;

    /// <summary>Für die Dauer des Blocks zusätzlich mit <paramref name="factor"/> skalieren (Teil eines Elements).</summary>
    public static Scope Push(float factor)
    {
        var old = Current;
        Current = old * factor;
        return new Scope(old);
    }

    public readonly struct Scope : IDisposable
    {
        private readonly float old;
        public Scope(float old) => this.old = old;
        public void Dispose() => Current = old;
    }
}

/// <summary>
/// Basis für alle verschiebbaren Simplify-Elemente. Position und Sperre liegen in der Konfiguration
/// (<see cref="Configuration.Layout"/>). Verschoben und skaliert wird im gemeinsamen Layout-Editor von Simplify und Immersify
/// (<see cref="LayoutHub"/>), der Raster, Einrasten und Sperren übernimmt.
/// </summary>
public abstract class HudWindow : Window
{
    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar |
        ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav |
        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove;

    /// <summary>Rand um den Inhalt, damit Leuchteffekte nicht abgeschnitten werden.</summary>
    public static float Pad => 8f * ImGuiHelpers.GlobalScale;

    protected HudWindow(string id, string displayName) : base($"{displayName}###Simplify_{id}", BaseFlags)
    {
        Id = id;
        DisplayName = displayName;
        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    /// <summary>Schlüssel in <see cref="Configuration.Layout"/>.</summary>
    public string Id { get; }

    /// <summary>Deutscher Name (wird über Loc übersetzt).</summary>
    public string DisplayName { get; }

    /// <summary>Größe des Inhalts im letzten Frame.</summary>
    public Vector2 LastSize { get; private set; }

    /// <summary>Wurde im letzten Frame gezeichnet (für Snapping an andere Elemente).</summary>
    public bool Shown { get; private set; }

    protected static Configuration Cfg => Plugin.Configuration;
    /// <summary>Pixel-Faktor inkl. Element-Skalierung (nur während des Zeichnens dieses Elements gültig).</summary>
    protected static float S => HudScale.S;

    /// <summary>Wird von den Einstellungen gesetzt: zeichnet das Einstellungspanel eines Elements im Layout-Editor.</summary>
    public static Func<string, bool>? SettingsDrawer { get; set; }

    /// <summary>Wird von den Einstellungen gesetzt: setzt die Einstellungen eines Elements auf Standard (Knopf im Panel).</summary>
    public static Action<string>? SettingsResetter { get; set; }

    private float drawnScale = 1f;

    public float Scale => Math.Clamp(Entry.Scale, 0.5f, 2.5f);

    /// <summary>Laut Einstellungen sichtbar?</summary>
    protected abstract bool Enabled { get; }

    /// <summary>Darf mit der Maus bedient werden (z. B. Kommandoleisten-Klicks)?</summary>
    protected virtual bool Interactive => false;

    /// <summary>Standardposition des Inhalts (links oben), wenn noch keine gespeichert ist.</summary>
    protected abstract Vector2 DefaultPosition(Vector2 screen, Vector2 size);

    /// <summary>Element ein-/ausschalten (Schalter im Layout-Editor und in der Elementliste der Einstellungen).</summary>
    protected abstract void SetEnabled(bool on);

    /// <summary>Zeichnet das Element seinen Hintergrund selbst (statt des allgemeinen <see cref="LayoutEntry.Look"/>)?</summary>
    protected virtual bool OwnPanel => false;

    /// <summary>Grund, warum das Element gerade nicht einschaltbar ist (Layout-Editor zeigt es gesperrt), sonst null.</summary>
    protected virtual string? Blocked => null;

    /// <summary>Original-Addons, die dieses Element ersetzt: im Layout-Editor ein gemeinsamer Eintrag mit Anzeige Original / Simplify / Aus.</summary>
    protected virtual string[]? ReplacesAddons => null;

    /// <summary>Kann im Layout-Editor Beispieldaten zeigen (Schalter „Beispieldaten anzeigen“ im Panel).</summary>
    protected virtual bool HasSample => false;

    /// <summary>Kombiniertes Element (eigener Abschnitt „Kombinierte Komponenten“ in der Liste des Layout-Editors).</summary>
    protected virtual bool Combined => false;

    /// <summary>Beispieldaten statt echter Daten zeichnen (nur im Layout-Editor, wenn im Panel eingeschaltet).</summary>
    protected bool Sample => SampleOverride ?? (HasSample && LayoutHub.ShowSample(Id));

    /// <summary>Von außen gesetzt (Kombi-Komponente zeichnet dieses Element als Teil): Beispieldaten ja/nein, sonst null.</summary>
    protected bool? SampleOverride { get; set; }

    public const string InCombinedText = "In der kombinierten Leiste enthalten";

    /// <summary>Inhalt zeichnen; gibt die Größe zurück. Im Layout-Editor keine Bedienelemente anlegen.</summary>
    protected abstract Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout);

    public LayoutEntry Entry => Cfg.Entry(Id);

    /// <summary>Gespeicherte oder Standardposition des Inhalts.</summary>
    public Vector2 ContentPosition
    {
        get
        {
            var e = Entry;
            if (float.IsNaN(e.Position.X) || float.IsNaN(e.Position.Y))
            {
                var screen = ImGui.GetMainViewport().Size;
                var size = LastSize == Vector2.Zero ? new Vector2(300, 40) * S : LastSize;
                return DefaultPosition(screen, size);
            }

            return e.Position;
        }
    }

    public override bool DrawConditions()
    {
        Shown = false;
        var cfg = Cfg;
        if (!cfg.Enabled || !Enabled) return false;
        if (LayoutHub.IsHiddenInEditor(Id)) return false; // Augensymbol im Layout-Editor
        if (Plugin.ObjectTable.LocalPlayer == null) return false;
        if (LayoutMode.Active) return true;
        if (cfg.HideInCutscenes && (Plugin.ClientState.IsGPosing ||
                                    Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
                                    Plugin.Condition[ConditionFlag.WatchingCutscene78] ||
                                    Plugin.Condition[ConditionFlag.BetweenAreas]))
            return false;
        return true;
    }

    public override void PreDraw()
    {
        // Im Layout-Editor fängt das gemeinsame Overlay die Maus ab, die Elemente selbst nehmen dann nichts an.
        var inputs = Interactive && !LayoutMode.Active;
        Flags = BaseFlags | (inputs ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs);
        Position = ContentPosition - new Vector2(Pad);
        PositionCondition = ImGuiCond.Always;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Pad));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
    }

    public override void PostDraw() => ImGui.PopStyleVar(3);

    public override void Draw()
    {
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        Vector2 size;
        // Grundgröße des Bereichs „HUD“ (alle Plugins) × Skalierung des Elements
        HudScale.Current = Scale * SizeScopes.Area(SizeScopes.Hud);
        HudScale.Element = Id;
        var colorDepth = ColorLevels.Enter(Id, false);
        try
        {
            var look = Entry.Look;
            if (!OwnPanel && look is { Enabled: true })
            {
                // Hintergrund unter den Inhalt legen: Inhalt in Kanal 1, Fläche danach in Kanal 0
                var pad = look.PadPx;
                dl.ChannelsSplit(2);
                dl.ChannelsSetCurrent(1);
                size = DrawContent(dl, origin + new Vector2(pad), LayoutMode.Active) + new Vector2(pad * 2f);
                dl.ChannelsSetCurrent(0);
                look.Draw(dl, origin, origin + size);
                dl.ChannelsMerge();
            }
            else
                size = DrawContent(dl, origin, LayoutMode.Active);
            size = Vector2.Max(size, new Vector2(8f * S));
        }
        finally
        {
            HudScale.Current = 1f;
            HudScale.Element = null;
            ColorScopes.Exit(colorDepth);
        }

        drawnScale = Scale;
        LastSize = size;
        Shown = true;
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(size);
    }

    /// <summary>Für den gemeinsamen Layout-Editor: Rechteck, Position, Sperre, Skalierung und Einstellungspanel.</summary>
    public LayoutElement ToLayoutElement() => new()
    {
        Id = Id,
        Label = DisplayName,
        // Größe aus dem letzten Frame, auf die aktuelle Skalierung umgerechnet (gilt sofort beim Skalieren)
        GetRect = () => (ContentPosition, LastSize == Vector2.Zero ? new Vector2(300, 40) * ImGuiHelpers.GlobalScale * Scale : LastSize / drawnScale * Scale),
        GetScale = () => Scale,
        SetScale = (scale, final) =>
        {
            Entry.Scale = Math.Clamp(scale, 0.5f, 2.5f);
            if (final) Cfg.Save();
        },
        WindowName = "###Simplify_" + Id,
        BlockedBy = () => Blocked,
        Replaces = ReplacesAddons,
        HasSample = HasSample,
        Combined = Combined,
        DrawSettings = () =>
        {
            if (SettingsDrawer?.Invoke(Id) == true) Cfg.Save();
        },
        ResetSettings = () =>
        {
            SettingsResetter?.Invoke(Id);
            Cfg.Save();
        },
        Move = (pos, final) =>
        {
            Entry.Position = pos;
            if (final) Cfg.Save();
        },
        IsLocked = () => Entry.Locked,
        SetLocked = locked =>
        {
            Entry.Locked = locked;
            Cfg.Save();
        },
        IsVisible = () => Cfg.Enabled && Enabled && Plugin.ObjectTable.LocalPlayer != null,
        SetVisible = on =>
        {
            if (on) Cfg.Enabled = true;
            SetEnabled(on);
            Cfg.Save();
        },
    };
}
