using System;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Simplify.Hud.Journal;

/// <summary>Einstellungen des Simplify-Journals (in <see cref="Configuration.Journal"/>).</summary>
[Serializable]
public class JournalSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Journal-Taste und Links aus der Auftragsliste öffnen das Simplify-Journal statt des Originals.</summary>
    public bool ReplaceNative { get; set; } = true;

    /// <summary>Auftragsfenster des Spiels (Annahme „JournalAccept“, Abschluss „JournalResult“) durch Simplify-Fenster ersetzen.</summary>
    public bool ReplaceQuestDialogs { get; set; } = true;

    /// <summary>Fenstergröße bei 100 % (px vor Dalamud-Skalierung).</summary>
    public float Width { get; set; } = 860f;
    public float Height { get; set; } = 560f;

    /// <summary>Breite der Liste links (px bei 100 %).</summary>
    public float ListWidth { get; set; } = 300f;

    /// <summary>Deckkraft des Fensterhintergrunds.</summary>
    public float Opacity { get; set; } = 0.96f;

    /// <summary>Fensterhintergrund als Farbverlauf.</summary>
    /// <summary>Nur noch zum Übernehmen aus 0.1.117 (Verlauf liegt jetzt in den Farbebenen).</summary>
    public GradientFill? Gradient { get; set; }

    /// <summary>Hauptszenario-Aufträge in der Liste in Gold hervorheben.</summary>
    public bool HighlightMsq { get; set; } = true;

    /// <summary>Verlauf (Journaltexte früherer Schritte) zeigen.</summary>
    public bool ShowLog { get; set; } = true;

    /// <summary>Beim Öffnen den Auftrag auswählen, der zuletzt gewählt war, sonst den Hauptszenario-Auftrag.</summary>
    public bool RememberSelection { get; set; } = true;

    /// <summary>Im Simplify-Journal ausgeblendete Aufträge („q123“ / „l45“).</summary>
    public System.Collections.Generic.HashSet<string> HiddenQuests { get; set; } = new();

    /// <summary>Ausgeblendete Aufträge in der Liste trotzdem zeigen (abgedunkelt).</summary>
    public bool ShowHidden { get; set; }

    public static bool Active => Plugin.Configuration.Journal.Enabled;

    /// <summary>Panel im Layout-Editor.</summary>
    public static bool DrawSettings()
    {
        var cfg = Plugin.Configuration;
        var j = cfg.Journal;
        var changed = false;
        var entry = cfg.Entry(JournalWindow.ElementId);
        if (Widgets.BeginGroup("jr.size", FontAwesomeIcon.Expand, "Größe",
                               $"{SizeScopes.Summary(Math.Clamp(entry.Scale, 0.6f, 1.8f), entry.PartScales)} · {j.Width:0} × {j.Height:0}", true,
                               () =>
                               {
                                   entry.Scale = 1f;
                                   entry.PartScales.Clear();
                                   ResetGroup(nameof(Width), nameof(Height), nameof(ListWidth), nameof(Opacity));
                               }))
        changed |= SizeScopes.DrawParts("jr.size", SizeScopes.Windows, () => Math.Clamp(entry.Scale, 0.6f, 1.8f), () =>
        {
            var changed = false;
            var scale = entry.Scale;
            if (LayoutHub.ScaleSlider("Skalierung", ref scale, 0.6f, 1.8f, basePixels: LayoutHub.BaseWidth(JournalWindow.ElementId)))
            {
                entry.Scale = scale;
                changed = true;
            }

            var w = j.Width;
            if (Widgets.Slider("Breite", ref w, 620f, 1600f, "%.0f px"))
            {
                j.Width = w;
                changed = true;
            }

            var h = j.Height;
            if (Widgets.Slider("Höhe", ref h, 380f, 1200f, "%.0f px"))
            {
                j.Height = h;
                changed = true;
            }

            var l = j.ListWidth;
            if (Widgets.Slider("Breite der Liste", ref l, 200f, 520f, "%.0f px", "Platz für die Auftragsliste links. Größe auch mit dem Griff unten rechts im Journal."))
            {
                j.ListWidth = l;
                changed = true;
            }

            var o = j.Opacity;
            if (Widgets.SliderPercent("Deckkraft", ref o, 0.4f, 1f))
            {
                j.Opacity = o;
                changed = true;
            }

            return changed;
        }, entry.PartScales, ColorLevels.WindowParts);

        Widgets.EndGroup();

        if (Widgets.BeginGroup(JournalWindow.ElementId + ".colors", FontAwesomeIcon.Palette, "Farben", ColorLevels.Summary(JournalWindow.ElementId), false,
                               () => { ColorLevels.ResetAll(JournalWindow.ElementId); Plugin.Configuration.Save(); }))
            changed |= ColorLevels.Draw(JournalWindow.ElementId, true, ColorLevels.JournalParts);

        Widgets.EndGroup();

        if (Widgets.BeginGroup("jr.behave", FontAwesomeIcon.SlidersH, "Verhalten", null, true,
                               () => ResetGroup(nameof(ReplaceNative), nameof(HighlightMsq), nameof(ShowLog), nameof(RememberSelection), nameof(ShowHidden))))
        {
            var v = j.ReplaceNative;
            if (Widgets.Toggle("Original-Journal ersetzen", ref v, "Die Journal-Taste und „Journal“ in der Auftragsliste öffnen dieses Fenster. Das Original bleibt über den Knopf im Journal erreichbar."))
            {
                j.ReplaceNative = v;
                changed = true;
            }

            v = j.HighlightMsq;
            if (Widgets.Toggle("Hauptszenario hervorheben", ref v))
            {
                j.HighlightMsq = v;
                changed = true;
            }

            v = j.ShowLog;
            if (Widgets.Toggle("Verlauf früherer Schritte zeigen", ref v))
            {
                j.ShowLog = v;
                changed = true;
            }

            v = j.RememberSelection;
            if (Widgets.Toggle("Zuletzt gewählten Auftrag merken", ref v))
            {
                j.RememberSelection = v;
                changed = true;
            }
        }

        Widgets.EndGroup();
        return changed;
    }

    /// <summary>Zurücksetzen einer Panel-Gruppe (jede Gruppe einzeln).</summary>
    private static void ResetGroup(params string[] names)
    {
        ConfigReset.Copy(Plugin.Configuration.Journal, new JournalSettings(), names);
        Plugin.Configuration.Save();
    }

    public static void Reset()
    {
        var cfg = Plugin.Configuration;
        cfg.Journal = new JournalSettings { Enabled = cfg.Journal.Enabled, HiddenQuests = cfg.Journal.HiddenQuests };
        cfg.Entry(JournalWindow.ElementId).Scale = 1f;
        ColorLevels.ResetAll(JournalWindow.ElementId);
    }
}
