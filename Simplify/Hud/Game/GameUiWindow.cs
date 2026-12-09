using System;
using System.Numerics;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using SharedUi;
using Dalamud.Interface.Utility;

namespace Simplify.Hud.Game;

/// <summary>
/// Basis der zusätzlichen Spiel-UI-Elemente (Fortschrittsbalken, Zielinfo, Gruppenliste …).
/// Jedes Element ersetzt ein oder mehrere Original-Addons (<see cref="NativeAddons"/>), kann das Original auch nur ausblenden
/// (<see cref="ElementMode.Hidden"/>) und lässt sich an ein anderes Simplify-Element anheften (<see cref="DockSettings"/>).
/// </summary>
public abstract class GameUiWindow : HudWindow
{
    protected GameUiWindow(string id, string displayName) : base(id, displayName) { }

    protected static GameUiSettings Ui => Cfg.GameUi;

    /// <summary>Einstellungen dieses Elements.</summary>
    public abstract ElementSettings Settings { get; }

    /// <summary>Original-Addons, die dieses Element ersetzt.</summary>
    public abstract string[] NativeAddons { get; }

    /// <summary>Darf das Original nach dem Ausblenden wieder sichtbar gemacht werden (z. B. Zielinfo nur mit Ziel)?</summary>
    public virtual bool NativeRestorable => true;

    protected override string[] ReplacesAddons => NativeAddons;

    protected override void SetEnabled(bool on) => Settings.Mode = on ? ElementMode.Simplify : ElementMode.Original;

    // ---- Anheften ----

    /// <summary>Rechteck des Gastgebers, falls angeheftet und der Gastgeber gerade sichtbar ist.</summary>
    private (Vector2 Pos, Vector2 Size)? HostRect()
    {
        var d = Settings.Dock;
        if (!d.Active || d.Host == Id) return null;
        return GameUi.RectOf(d.Host!);
    }

    public bool Docked => HostRect() != null;

    /// <summary>Position des Inhalts (angeheftet: am Gastgeber, sonst gespeichert).</summary>
    public Vector2 EffectivePosition
    {
        get
        {
            var host = HostRect();
            if (host == null) return ContentPosition;
            var (hp, hs) = host.Value;
            var d = Settings.Dock;
            var size = LastSize == Vector2.Zero ? new Vector2(100, 20) * ImGuiHelpers.GlobalScale : LastSize;
            var gap = d.Gap * ImGuiHelpers.GlobalScale;
            float Along(float start, float hostLen, float len) => d.Align switch
            {
                DockAlign.Start => start,
                DockAlign.End => start + hostLen - len,
                _ => start + (hostLen - len) / 2f,
            };
            var pos = d.Side switch
            {
                DockSide.Top => new Vector2(Along(hp.X, hs.X, size.X), hp.Y - gap - size.Y),
                DockSide.Bottom => new Vector2(Along(hp.X, hs.X, size.X), hp.Y + hs.Y + gap),
                DockSide.Left => new Vector2(hp.X - gap - size.X, Along(hp.Y, hs.Y, size.Y)),
                _ => new Vector2(hp.X + hs.X + gap, Along(hp.Y, hs.Y, size.Y)),
            };
            return new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
        }
    }

    /// <summary>
    /// Breite in Pixeln: angeheftet oben/unten mit „Größe übernehmen“ die Breite des Gastgebers, sonst <paramref name="configured"/> × Skalierung.
    /// Nur während des Zeichnens verwenden.
    /// </summary>
    protected float WidthPx(float configured)
    {
        if (ForcedWidth is { } forced) return forced;
        var host = HostRect();
        var d = Settings.Dock;
        if (host != null && d.MatchSize && d.Side is DockSide.Top or DockSide.Bottom)
            return MathF.Max(40f * S, host.Value.Size.X - 2f * Entry.Look.PadPx);
        return configured * S;
    }

    /// <summary>Breite, die eine Kombi-Komponente beim Zeichnen als Teil vorgibt (nur währenddessen gesetzt), sonst null.</summary>
    protected float? ForcedWidth { get; private set; }

    /// <summary>Hat das Element gerade etwas zu zeigen (Gruppe, Feinde, Ziel …)? Die Kombi-Komponente verteilt danach den Platz.</summary>
    public virtual bool HasContent => true;

    /// <summary>Darf in der Kombi-Komponente mit der Maus bedient werden?</summary>
    public bool InteractiveAsPart => Interactive;

    /// <summary>Kombi-Komponente steckt dieses Element gerade (dann ist das eigene Element gesperrt und das Original ausgeblendet)?</summary>
    public ComboWindow? CombinedIn => GameUi.ComboOf(this);

    protected override string? Blocked => CombinedIn is { } c ? Loc.T("Enthalten in") + " „" + Loc.T(c.DisplayName) + "“" : null;

    protected override bool Enabled => Settings.Mode == ElementMode.Simplify && CombinedIn == null;

    /// <summary>Als Teil einer Kombi-Komponente zeichnen: feste Breite <paramref name="width"/>, Beispieldaten nach der Kombi.</summary>
    public Vector2 DrawAsPart(ImDrawListPtr dl, Vector2 origin, float width, bool layout, bool sample)
    {
        ForcedWidth = width;
        SampleOverride = sample;
        try
        {
            return DrawContent(dl, origin, layout);
        }
        finally
        {
            ForcedWidth = null;
            SampleOverride = null;
        }
    }

    /// <summary>Höhe für links/rechts angeheftete Elemente mit „Größe übernehmen“, sonst null.</summary>
    protected float? MatchedHeightPx()
    {
        var host = HostRect();
        var d = Settings.Dock;
        if (host != null && d.MatchSize && d.Side is DockSide.Left or DockSide.Right)
            return MathF.Max(20f * S, host.Value.Size.Y - 2f * Entry.Look.PadPx);
        return null;
    }

    public override void PreDraw()
    {
        base.PreDraw();
        if (Docked) Position = EffectivePosition - new Vector2(Pad);
    }

    /// <summary>Wie <see cref="HudWindow.ToLayoutElement"/>, aber mit angehefteter Position (angeheftet = gesperrt).</summary>
    public LayoutElement ToGameLayoutElement()
    {
        var b = ToLayoutElement();
        return new LayoutElement
        {
            Id = b.Id,
            Label = b.Label,
            GetRect = () =>
            {
                var r = b.GetRect();
                return (EffectivePosition, r.Size);
            },
            GetScale = b.GetScale,
            SetScale = b.SetScale,
            WindowName = b.WindowName,
            DrawSettings = b.DrawSettings,
            ResetSettings = b.ResetSettings,
            Move = (pos, final) =>
            {
                if (Docked) return;
                b.Move(pos, final);
            },
            IsLocked = () => Docked || b.IsLocked(),
            SetLocked = locked =>
            {
                // Entsperren eines angehefteten Elements löst es vom Gastgeber (an der aktuellen Stelle)
                if (!locked && Docked)
                {
                    Entry.Position = EffectivePosition;
                    Settings.Dock.Host = null;
                    Cfg.Save();
                    return;
                }

                b.SetLocked(locked);
            },
            IsVisible = b.IsVisible,
            SetVisible = b.SetVisible,
            // Ohne diese Felder führt der Layout-Editor Original und Simplify-Variante nicht zusammen (kein „Anzeige“-Auswahlfeld)
            Replaces = b.Replaces,
            HasSample = b.HasSample,
            Combined = b.Combined,
            BlockedBy = b.BlockedBy,
            Area = b.Area,
            MinScale = b.MinScale,
            MaxScale = b.MaxScale,
            DrawnOnTop = b.DrawnOnTop,
            UsesCanvas = b.UsesCanvas,
        };
    }

    /// <summary>Platzhalter-Text im Layout-Editor, wenn gerade keine Daten da sind.</summary>
    protected static void Placeholder(ImDrawListPtr dl, Vector2 min, Vector2 max, string text)
    {
        dl.AddRectFilled(min, max, SharedUi.Theme.U32(new Vector4(0.05f, 0.06f, 0.08f, 0.45f)), 6f * S);
        var t = SharedUi.Loc.T(text);
        using var font = SharedUi.TextRenderer.PushUi(S);
        var ts = ImGui.CalcTextSize(t);
        dl.AddText((min + max - ts) / 2f, SharedUi.Theme.U32(new Vector4(1, 1, 1, 0.6f)), t);
    }
}
