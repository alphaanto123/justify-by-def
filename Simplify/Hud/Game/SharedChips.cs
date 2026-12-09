using SharedUi;
using Dalamud.Interface;

namespace Simplify.Hud.Game;

/// <summary>
/// Geteilte Komponenten Gil und Inventarbelegung (einheitlich an allen Orten). Sie erscheinen im eigenen
/// Element, in der Hauptmenüleiste, in der kombinierten Kommandoleiste und im Inventarfenster, werden überall von
/// <see cref="ChipDraw"/> gezeichnet und haben genau EINE Einstellung (cfg.GameUi.Money bzw. .Inventory: Symbol, Format, Größe,
/// Schrift). Jedes Panel, an dessen Ort die Komponente steckt, zeigt dieselbe Gruppe <see cref="Group"/> (gleiche Id, gleiche Werte).
/// Neue Orte: mit ChipDraw zeichnen (Höhe = <see cref="Height"/>) und <see cref="Group"/> ins Panel aufnehmen.
/// </summary>
public static class SharedChips
{
    private static GameUiSettings Ui => Plugin.Configuration.GameUi;

    public static ChipSettings Settings(ChipKind kind) => kind == ChipKind.Money ? Ui.Money : Ui.Inventory;

    /// <summary>Einheitliche Höhe der Komponente bei Skalierung <paramref name="scale"/> des Ortes.</summary>
    public static float Height(ChipKind kind, float scale) => Settings(kind).Size * scale;

    private static readonly string[] FormatNames = { "1234567", "1.234.567", "1,2 Mio." };

    /// <summary>Panel-Gruppe der Komponente; an jedem Ort dieselbe. <paramref name="visible"/>: nur zeigen, wenn sie dort steckt.</summary>
    public static PanelGroup Group(ChipKind kind, System.Func<bool>? visible = null)
    {
        var money = kind == ChipKind.Money;
        var c = Settings(kind);
        return new PanelGroup(money ? "shared.money" : "shared.inventory", money ? FontAwesomeIcon.Coins : FontAwesomeIcon.Briefcase,
                              money ? "Gil" : "Inventarbelegung", () => Draw(kind), () =>
                              {
                                  ConfigReset.Copy(c, new ChipSettings(), nameof(ChipSettings.ShowIcon), nameof(ChipSettings.Format),
                                                   nameof(ChipSettings.Size), nameof(ChipSettings.Text));
                                  Plugin.Configuration.Save();
                              }, $"{c.Size:0} px", false, Loc.T("Gilt überall, wo die Anzeige erscheint."), visible);
    }

    private static bool Draw(ChipKind kind)
    {
        var c = Settings(kind);
        var changed = false;
        Widgets.Hint(Loc.T(kind == ChipKind.Money
            ? "Gemeinsame Einstellung: gilt für das Element „Gil“, die Hauptmenüleiste, die kombinierte Kommandoleiste und das Inventar."
            : "Gemeinsame Einstellung: gilt für das Element „Inventarplätze“, die Hauptmenüleiste und das Inventar."));
        Widgets.BeginCard();
        var b = c.ShowIcon;
        if (Widgets.Toggle("Symbol", ref b)) { c.ShowIcon = b; changed = true; }
        if (kind == ChipKind.Money)
        {
            var f = (int)c.Format;
            if (Widgets.Choice("Zahlenformat", "shfmt", ref f, FormatNames)) { c.Format = (NumberFormat)f; changed = true; }
        }

        var v = c.Size;
        if (Widgets.Slider("Größe", ref v, 10f, 48f, "%.0f px")) { c.Size = v; changed = true; }
        changed |= TextRenderer.DrawSettings("Schrift", kind == ChipKind.Money ? "shmoney" : "shinv", c.Text);
        Widgets.EndCard();
        return changed;
    }
}
