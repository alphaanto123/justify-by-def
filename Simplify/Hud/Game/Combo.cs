using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;

namespace Simplify.Hud.Game;

/// <summary>
/// Kombi-Komponente aus zwei Spiel-UI-Elementen: Gruppenliste + Feindliste, Zielinfo + Fokusziel.
/// Standard zwei Spalten nebeneinander, wahlweise untereinander. Spalten sind dynamisch: hat nur ein Teil gerade etwas zu zeigen
/// (z. B. Gruppe ohne Feinde), nimmt er den ganzen Platz ein; kommen Feinde dazu, teilen sie ihn (weich animiert über Motion).
/// Die Teile zeichnen sich mit ihren EIGENEN Einstellungen (geteilte Komponenten: eine Einstellung, überall gleich); ist die Kombi an,
/// sind die eigenständigen Elemente gesperrt und ihre Originale ausgeblendet (wie Gil in der kombinierten Leiste).
/// </summary>
public sealed class ComboWindow : GameUiWindow
{
    private readonly Func<ComboSettings> settings;

    public ComboWindow(string id, string displayName, GameUiWindow first, GameUiWindow second, Func<ComboSettings> settings)
        : base(id, displayName)
    {
        First = first;
        Second = second;
        this.settings = settings;
    }

    /// <summary>Erster Teil (Gruppenliste bzw. Zielinfo); <see cref="ComboSettings.Split"/> ist sein Anteil.</summary>
    public GameUiWindow First { get; }

    public GameUiWindow Second { get; }

    private ComboSettings C => settings();
    public override ElementSettings Settings => C;
    public override string[] NativeAddons { get; } = Array.Empty<string>();
    protected override string[]? ReplacesAddons => null;
    protected override bool HasSample => true;
    protected override bool Combined => true;
    protected override bool Interactive => First.InteractiveAsPart || Second.InteractiveAsPart;

    /// <summary>Kombi eingeschaltet (Teile gesperrt, Originale der Teile ausgeblendet)?</summary>
    public bool Active => Cfg.Enabled && C.Mode == ElementMode.Simplify;

    public bool Contains(GameUiWindow w) => ReferenceEquals(w, First) || ReferenceEquals(w, Second);

    public override bool HasContent => First.HasContent || Second.HasContent;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(24f * S), MathF.Round(screen.Y * 0.28f));

    public override bool DrawConditions()
    {
        if (!base.DrawConditions()) return false;
        return LayoutMode.Active || HasContent;
    }

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var c = C;
        var sample = Sample;
        var all = layout || sample;
        var (a, b) = c.Swap ? (Second, First) : (First, Second);
        var showA = all || a.HasContent;
        var showB = all || b.HasContent;
        var w = WidthPx(c.Width);
        var gap = c.Gap * S;

        if (c.Arrange == ComboArrange.Rows)
        {
            var y = 0f;
            var any = false;
            foreach (var (part, show) in new[] { (a, showA), (b, showB) })
            {
                if (!show) continue;
                if (any) y += gap;
                y += part.DrawAsPart(dl, origin + new Vector2(0f, y), w, layout, sample).Y;
                any = true;
            }

            return new Vector2(w, MathF.Max(y, 8f * S));
        }

        // Zwei Spalten: Anteil der linken Spalte; nur ein Teil da = ganzer Platz (dynamisch), Übergang weich
        var split = Math.Clamp(c.Split, 0.2f, 0.8f);
        var leftShare = c.Swap ? 1f - split : split;
        var both = (showA && showB) || !c.Dynamic;
        var goal = both ? leftShare : showA ? 1f : 0f;
        var f = Math.Clamp(Motion.To(ImGui.GetID("##comboSplit"), goal, 0.3f), 0f, 1f);
        var g = Motion.To(ImGui.GetID("##comboGap"), both ? 1f : 0f, 0.3f);
        var inner = w - gap * g;
        var wa = inner * f;
        var wb = inner - wa;
        var min = 24f * S;
        var h = 0f;
        if (showA && wa >= min) h = MathF.Max(h, a.DrawAsPart(dl, origin, wa, layout, sample).Y);
        if (showB && wb >= min) h = MathF.Max(h, b.DrawAsPart(dl, origin + new Vector2(wa + gap * g, 0f), wb, layout, sample).Y);
        return new Vector2(w, MathF.Max(h, 8f * S));
    }
}
