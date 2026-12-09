using System;
using System.Collections.Generic;
using SharedUi;
using Dalamud.Interface;

namespace Simplify.Hud;

/// <summary>
/// Eine einklappbare Gruppe im Panel eines Elements (Layout-Editor) mit eigenem Zurücksetzen.
/// Jede Gruppe lässt sich einzeln zurücksetzen, der Knopf oben im Panel setzt alle Gruppen zurück.
/// </summary>
/// <param name="Id">Gruppen-Id für <see cref="Widgets.BeginGroup"/> (auf/zu-Zustand, Hervorheben im Element).</param>
/// <param name="Draw">Inhalt; gibt true zurück, wenn sich etwas geändert hat.</param>
/// <param name="Reset">Setzt genau die Einstellungen dieser Gruppe auf Standard (ohne Speichern).</param>
/// <param name="Visible">Gruppe nur zeigen, wenn true. Zurücksetzen des ganzen Elements erfasst sie trotzdem.</param>
public sealed record PanelGroup(string Id, FontAwesomeIcon Icon, string Title, Func<bool> Draw, Action Reset,
                                string? Summary = null, bool Open = false, string? ResetHint = null, Func<bool>? Visible = null);

public static class PanelGroups
{
    /// <summary>Zeichnet die Gruppen; Zurücksetzen einer Gruppe speichert über <paramref name="save"/> (Standard: Simplify-Konfiguration).</summary>
    public static bool Draw(IEnumerable<PanelGroup> groups, Action? save = null)
    {
        var changed = false;
        save ??= () => Plugin.Configuration.Save();
        foreach (var g in groups)
        {
            if (g.Visible != null && !g.Visible()) continue;
            if (Widgets.BeginGroup(g.Id, g.Icon, g.Title, g.Summary, g.Open, () =>
                {
                    g.Reset();
                    save();
                }, g.ResetHint))
                changed |= g.Draw();
            Widgets.EndGroup();
        }

        return changed;
    }

    /// <summary>Ganzes Element zurücksetzen = jede Gruppe zurücksetzen (auch ausgeblendete).</summary>
    public static void ResetAll(IEnumerable<PanelGroup> groups)
    {
        foreach (var g in groups) g.Reset();
    }

    /// <summary>Kopiert benannte Eigenschaften aus frischen Standardwerten.</summary>
    public static Action Copy(Func<object> target, Func<object> defaults, params string[] names) =>
        () => ConfigReset.Copy(target(), defaults(), names);
}
