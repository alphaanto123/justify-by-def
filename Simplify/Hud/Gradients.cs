using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Simplify.Hud;

/// <summary>
/// Farbebenen in Simplify (Vererben mit Überschreiben): Palette → Reiter (HUD / Fenster, gemeinsam in
/// <see cref="ColorScopes"/>) → Komponente (<see cref="LayoutEntry.Colors"/>) → Teil-Element (<see cref="LayoutEntry.PartColors"/>).
/// Jedes Panel hat ein Akkordeon „Farben“ (Gruppen-Id „&lt;Element-Id&gt;.colors“) mit Teil-Auswahl. Der Flächenverlauf ist Teil
/// der Farben. Komponenten legen beim Zeichnen ihre Ebenen auf (<see cref="Enter"/> / <see cref="Part"/>).
/// </summary>
public static class ColorLevels
{
    private static Configuration Cfg => Plugin.Configuration;

    /// <summary>Teile des kombinierten Elements (Ids abgestimmt mit der Größen-Ebene des Layout-Editors).</summary>
    public static readonly (string Id, string Label)[] CombinedParts =
        { ("bars", "Kommandoleisten"), ("vitals", "Vitalleiste"), ("exp", "Erfahrungsleiste"), ("status", "Statuseffekte") };

    /// <summary>Teile eines Fensters.</summary>
    public static readonly (string Id, string Label)[] WindowParts = { ("header", "Kopfzeile"), ("body", "Inhalt") };

    public static readonly (string Id, string Label)[] JournalParts = { ("header", "Kopfzeile"), ("list", "Liste"), ("body", "Inhalt") };

    public static string AreaOf(bool window) => window ? ColorScopes.Windows : ColorScopes.Hud;

    public static ScopeColors? Comp(string id) => Cfg.Layout.TryGetValue(id, out var e) ? e.Colors : null;

    public static ScopeColors? PartOf(string id, string part) =>
        Cfg.Layout.TryGetValue(id, out var e) && e.PartColors != null && e.PartColors.TryGetValue(part, out var s) ? s : null;

    /// <summary>Reiter + Komponente auflegen; Rückgabe für <see cref="ColorScopes.Exit"/>.</summary>
    public static int Enter(string id, bool window) => ColorScopes.Enter(AreaOf(window), Comp(id));

    /// <summary>Teil-Ebene auflegen (nur Farben, ohne Fläche); Rückgabe für <see cref="ColorScopes.Exit"/>.</summary>
    public static int EnterPart(string id, string part) => ColorScopes.Push(PartOf(id, part));

    /// <summary>
    /// Teil-Element eines Fensters: Ebene auflegen, ImGui-Farben neu setzen (falls das Teil eigene Farben hat) und – wenn das
    /// Teil eine eigene Fläche oder einen eigenen Verlauf hat – seine Fläche min–max zeichnen. Mit using beenden.
    /// </summary>
    public static PartScope Part(string id, string part, Vector2? min = null, Vector2? max = null, float opacity = 1f, float rounding = 0f,
                                 ImDrawFlags corners = ImDrawFlags.None, ImDrawListPtr? drawList = null)
    {
        var sc = PartOf(id, part);
        var depth = ColorScopes.Push(sc);
        var colors = sc?.Overrides is { Count: > 0 } ? Theme.PushColors() : 0;
        if (sc != null && min is { } a && max is { } b)
        {
            var dl = drawList ?? ImGui.GetWindowDrawList();
            if (sc.Gradient is { Enabled: true } g) Gradient.FillRect(dl, a, b, g, opacity, rounding, corners);
            else if (sc.Has(ColorPalette.Window)) dl.AddRectFilled(a, b, Theme.U32(Theme.P.WindowBg with { W = opacity }), rounding, corners);
        }

        return new PartScope(depth, colors);
    }

    public readonly struct PartScope : IDisposable
    {
        private readonly int depth;
        private readonly int colors;

        /// <summary>Kein Teil (nichts aufgelegt).</summary>
        public static PartScope None => new(-1, 0);

        public PartScope(int depth, int colors)
        {
            this.depth = depth;
            this.colors = colors;
        }

        public void Dispose()
        {
            if (colors > 0) ImGui.PopStyleColor(colors);
            ColorScopes.Exit(depth);
        }
    }

    // ------------------------------------------------------------------ Panel

    /// <summary>Akkordeon „Farben“ eines Simplify-Elements (Panel-Gruppe mit eigenem Zurücksetzen = alles wieder erben).</summary>
    public static PanelGroup Group(string id, bool window, (string Id, string Label)[]? parts = null) =>
        new(id + ".colors", FontAwesomeIcon.Palette, "Farben", () => Draw(id, window, parts),
            () => ResetAll(id), Summary(id),
            ResetHint: "Alle Farben dieser Komponente und ihrer Teile erben wieder vom Reiter.");

    public static void ResetAll(string id)
    {
        var e = Cfg.Entry(id);
        e.Colors = null;
        e.PartColors = null;
        ColorScopes.Touch();
    }

    public static string Summary(string id)
    {
        var own = Comp(id);
        var parts = Cfg.Layout.TryGetValue(id, out var e) && e.PartColors != null ? e.PartColors.Count(kv => !kv.Value.IsEmpty) : 0;
        var s = ColorScopes.Summary(own);
        return parts > 0 ? $"{s}, {parts} {Loc.T("Teile")}" : s;
    }

    /// <summary>Inhalt des Akkordeons: Teil-Auswahl (falls vorhanden) und Farben der gewählten Ebene.</summary>
    public static bool Draw(string id, bool window, (string Id, string Label)[]? parts = null)
    {
        var e = Cfg.Entry(id);
        var sel = parts is { Length: > 0 } ? ColorScopes.PartPicker(id, parts.Select(p => p.Label).ToList()) : 0;
        var areaKey = AreaOf(window);
        var area = ColorScopes.Area(areaKey);
        var areaName = "Reiter " + ColorScopes.AreaLabel(areaKey);
        void Changed()
        {
            ColorScopes.Touch();
            Cfg.Save();
        }

        // Leisten-Flächen (Hintergrund/Füllung) bei Simplify-HUD-Komponenten und ihren Leisten-Teilen
        var bars = !window && id.StartsWith("simplify.", StringComparison.Ordinal);
        if (sel == 0 || parts == null)
            return ColorScopes.DrawEditor(id + ".c", new[] { area, e.Colors }, new[] { areaName, "Komponente" }, 1,
                                          () => e.Colors ??= new ScopeColors(), Changed, bars);

        var part = parts[sel - 1];
        ScopeColors? own = e.PartColors != null && e.PartColors.TryGetValue(part.Id, out var ps) ? ps : null;
        return ColorScopes.DrawEditor(id + ".p." + part.Id, new[] { area, e.Colors, own }, new[] { areaName, "Komponente", part.Label }, 2,
                                      () =>
                                      {
                                          e.PartColors ??= new Dictionary<string, ScopeColors>();
                                          if (!e.PartColors.TryGetValue(part.Id, out var p)) e.PartColors[part.Id] = p = new ScopeColors();
                                          return p;
                                      }, Changed, bars && part.Id is "vitals" or "exp");
    }

    // ------------------------------------------------------------------ Übernahme aus 0.1.117 (Verlauf je Komponente)

    /// <summary>Verläufe aus Simplify 0.1.117 (eigene Felder je Komponente) in die Komponenten-Ebene übernehmen.</summary>
    public static void MigrateOld()
    {
        var cfg = Cfg;
        var any = false;
        void Take(string id, GradientFill? g)
        {
            if (g is not { Enabled: true }) return;
            var e = cfg.Entry(id);
            e.Colors ??= new ScopeColors();
            e.Colors.Gradient ??= g;
        }

        foreach (var (id, e) in cfg.Layout.ToList())
        {
            if (e.Look?.Gradient is not { } g) continue;
            Take(id, g);
            e.Look.Gradient = null;
            any = true;
        }

        foreach (var (id, w) in cfg.GameWindows.ToList())
        {
            if (w.Gradient == null) continue;
            Take(id, w.Gradient);
            w.Gradient = null;
            any = true;
        }

        if (cfg.Journal.Gradient != null)
        {
            Take(Journal.JournalWindow.ElementId, cfg.Journal.Gradient);
            cfg.Journal.Gradient = null;
            any = true;
        }

        var m = cfg.Map;
        if (m.MapGradient != null) { Take("mapify.map", m.MapGradient); m.MapGradient = null; any = true; }
        if (m.MinimapGradient != null) { Take("mapify.minimap", m.MinimapGradient); m.MinimapGradient = null; any = true; }
        if (m.CompassGradient != null) { Take("mapify.compass", m.CompassGradient); m.CompassGradient = null; any = true; }
        if (m.Quests?.PanelGradient != null)
        {
            Take(global::Mapify.Quests.QuestListWindow.LayoutId, m.Quests.PanelGradient);
            m.Quests.PanelGradient = null;
            any = true;
        }

        if (any) cfg.Save();
    }
}
