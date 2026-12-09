namespace Simplify.Hud;

/// <summary>Welche Teile Simplify gerade selbst anzeigt (danach richtet sich auch das Ausblenden der Originale).</summary>
public static class Visibility
{
    private static Configuration Cfg => Plugin.Configuration;

    public static bool CombinedActive => Cfg is { Enabled: true, HotbarsEnabled: true, HotbarForm: HotbarForm.Combined };

    public static bool StandaloneVitals => Cfg is { Enabled: true, VitalsEnabled: true } && !(CombinedActive && Cfg.CombinedVitals);

    public static bool StandaloneExp => Cfg is { Enabled: true, ExpEnabled: true } && !(CombinedActive && Cfg.CombinedExp);

    public static bool AnyVitals => StandaloneVitals || (CombinedActive && Cfg.CombinedVitals);

    public static bool AnyLimitBreak => (StandaloneVitals && Cfg.VitalsShowLimitBreak) || (CombinedActive && Cfg.CombinedLimitBreak);

    public static bool AnyExp => StandaloneExp || (CombinedActive && Cfg.CombinedExp);

    /// <summary>Leiste (0–9) steckt im kombinierten Element.</summary>
    public static bool InCombined(int bar) => CombinedActive && bar < Cfg.CombinedRows;

    /// <summary>Leiste (0–9) wird als eigenes Element gezeigt.</summary>
    public static bool StandaloneBar(int bar) =>
        Cfg is { Enabled: true, HotbarsEnabled: true } && bar < Cfg.Bars.Count && Cfg.Bars[bar].Enabled && !InCombined(bar);

    /// <summary>Leiste (0–9) wird von Simplify ersetzt, egal in welcher Form.</summary>
    public static bool ReplacesBar(int bar) => InCombined(bar) || StandaloneBar(bar);
}
