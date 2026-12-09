using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;

namespace Simplify.Hud;

/// <summary>Einstellungen der Auftragsliste (in <see cref="Configuration.Quests"/>).</summary>
[Serializable]
public class QuestListSettings
{
    public bool Enabled { get; set; } = true;
    public bool ShowMsq { get; set; } = true;
    public bool ShowTracked { get; set; } = true;
    public bool ShowDoneSteps { get; set; } = true;
    public bool ShowEmptyHint { get; set; }

    public bool HideNativeScenario { get; set; } = true;
    public bool HideNativeToDo { get; set; } = true;

    /// <summary>In Inhalten, FATEs und der Inhaltssuche die Original-Auftragsliste trotzdem zeigen (Ziele, Timer, Warteschlange).</summary>
    public bool NativeToDoInDuty { get; set; } = true;

    public float Width { get; set; } = 320f;
    public float FontScale { get; set; } = 1f;
    public bool Panel { get; set; } = true;
    public float PanelOpacity { get; set; } = 0.72f;

    // ---- Hervorhebung Hauptszenario ----
    public bool MsqHighlight { get; set; } = true;
    /// <summary>Alt (bis 0.1.17): Akzentfarbe statt eigener Farbe. Wird beim Lesen auf den Palettenplatz „Akzent“ übertragen.</summary>
    public bool MsqUseAccent { get; set; }
    /// <summary>Platz der gemeinsamen Farbpalette für die Hervorhebung (null = eigene Farbe <see cref="MsqColor"/>).</summary>
    public string? MsqColorSlot { get; set; } = ColorPalette.Msq;

    /// <summary>Palettenplatz unter Berücksichtigung der alten Einstellung „Akzentfarbe verwenden“.</summary>
    [Newtonsoft.Json.JsonIgnore]
    public string? EffectiveMsqSlot
    {
        get
        {
            if (MsqUseAccent)
            {
                MsqColorSlot = ColorPalette.Accent;
                MsqUseAccent = false;
            }

            return MsqColorSlot;
        }
    }
    /// <summary>Hervorhebungsfarbe (Standard: Gold wie die Hauptszenario-Symbole des Spiels).</summary>
    public Vector4 MsqColor { get; set; } = new(0.93f, 0.76f, 0.36f, 1f);
    /// <summary>Deckkraft der getönten Fläche hinter dem Hauptszenario-Auftrag.</summary>
    public float MsqTint { get; set; } = 0.14f;
    /// <summary>Größe des Hauptszenario-Namens relativ zu den anderen Auftragsnamen.</summary>
    public float MsqNameScale { get; set; } = 1.18f;

    // ---- Texte (TextRenderer) ----
    public TextStyle TextHeading { get; set; } = new() { Color = new Vector4(0.78f, 0.80f, 0.86f, 0.9f) };
    public TextStyle TextMsqName { get; set; } = new(TextFont.Jupiter, new Vector4(1f, 0.88f, 0.60f, 1f));
    public TextStyle TextQuestName { get; set; } = new() { Color = new Vector4(1f, 1f, 1f, 0.95f) };
    public TextStyle TextStep { get; set; } = new() { Color = new Vector4(0.86f, 0.87f, 0.90f, 0.95f) };
    public TextStyle TextProgress { get; set; } = new() { Color = new Vector4(1f, 1f, 1f, 0.95f) };

    /// <summary>Alle Textstile der Auftragsliste (für „Schriftart für alle“).</summary>
    public IEnumerable<TextStyle> Styles()
    {
        yield return TextHeading;
        yield return TextMsqName;
        yield return TextQuestName;
        yield return TextStep;
        yield return TextProgress;
    }

    /// <summary>Texteinstellungen der Auftragsliste (für die Seite „Text“ und die eigene Seite).</summary>
    public bool DrawTextSettings()
    {
        var changed = false;
        changed |= TextRenderer.DrawSettings("Überschriften", "tqh", TextHeading);
        changed |= TextRenderer.DrawSettings("Name Hauptszenario", "tqm", TextMsqName);
        changed |= TextRenderer.DrawSettings("Auftragsnamen", "tqn", TextQuestName);
        changed |= TextRenderer.DrawSettings("Schritte und Ort", "tqs", TextStep);
        changed |= TextRenderer.DrawSettings("Fortschritt (2/3)", "tqp", TextProgress);
        return changed;
    }

    private static QuestListSettings Q => Plugin.Configuration.Quests;

    /// <summary>Wird die eigene Auftragsliste gerade gezeigt?</summary>
    public static bool Active => Plugin.Configuration.Enabled && Q.Enabled;

    /// <summary>Original-Fenster „Aktueller Hauptszenario-Auftrag“ (Addon ScenarioTree) ausblenden?</summary>
    public static bool HideScenarioTree => Active && Q.ShowMsq && Q.HideNativeScenario;

    /// <summary>Original-Auftragsliste (Addon _ToDoList) ausblenden?</summary>
    public static bool HideToDoList => Active && Q.ShowTracked && Q.HideNativeToDo && !(Q.NativeToDoInDuty && QuestData.InDutyOrFate);

    /// <summary>Einstellungsseite „Auftragsliste“.</summary>
    public bool DrawSettings()
    {
        Loc.Add(QuestListText.English);
        var changed = false;

        // Größe (erbt von „HUD“), wie in allen Panels
        {
            var entry = Plugin.Configuration.Entry("simplify.quests");
            if (Widgets.BeginCardGroup("simplify.quests.size", Dalamud.Interface.FontAwesomeIcon.Expand, "Größe", null, true, () =>
                {
                    entry.Scale = 1f;
                    Plugin.Configuration.Save();
                }, SizeScopes.Percent(entry.Scale)))
            {
                SizeScopes.InheritLine(SizeScopes.Hud, entry.Scale);
                var sc = entry.Scale;
                if (SharedUi.Layout.LayoutHub.ScaleSlider("Skalierung", ref sc, basePixels: SharedUi.Layout.LayoutHub.BaseWidth("simplify.quests")))
                {
                    entry.Scale = sc;
                    Plugin.Configuration.Save();
                }
            }

            Widgets.EndCardGroup();
        }

        Widgets.Section("Auftragsliste", "Oben der aktuelle Hauptszenario-Auftrag, darunter die im Journal verfolgten Aufträge mit ihren Schritten.");
        Widgets.BeginCard();
        changed |= Toggle("Hauptszenario-Auftrag oben anzeigen", ShowMsq, v => ShowMsq = v);
        changed |= Toggle("Verfolgte Aufträge anzeigen", ShowTracked, v => ShowTracked = v);
        changed |= Toggle("Erledigte Schritte anzeigen", ShowDoneSteps, v => ShowDoneSteps = v);
        changed |= Toggle("Hinweis, wenn nichts verfolgt wird", ShowEmptyHint, v => ShowEmptyHint = v);
        Widgets.Hint("Linksklick auf einen Auftrag zeigt ihn auf der Karte, Rechtsklick öffnet ihn im Journal. Verschieben, Skalieren und Sperren im Layout-Editor.");
        Widgets.EndCard();

        Widgets.Section("Hauptszenario hervorheben", "Eigene Karte mit getönter Fläche, farbigem Rand und größerem Namen.");
        Widgets.BeginCard();
        changed |= Toggle("Hauptszenario hervorheben", MsqHighlight, v => MsqHighlight = v);
        if (MsqHighlight)
        {
            var slot = EffectiveMsqSlot;
            var c = MsqColor;
            if (Widgets.ColorSlotRow("Hervorhebungsfarbe", ref slot, ref c, "Standard: Platz „Hauptszenario“ der gemeinsamen Farbpalette."))
            {
                MsqColorSlot = slot;
                MsqColor = c;
                changed = true;
            }

            changed |= Slider("Tönung", MsqTint * 100f, 0f, 50f, "%.0f %%", v => MsqTint = v / 100f);
            changed |= Slider("Namensgröße", MsqNameScale * 100f, 100f, 160f, "%.0f %%", v => MsqNameScale = v / 100f);
        }

        Widgets.EndCard();

        Widgets.Section("Original-Fenster");
        Widgets.BeginCard();
        changed |= Toggle("Hauptszenario-Fenster ausblenden", HideNativeScenario, v => HideNativeScenario = v, "Das Original-Fenster „Aktueller Hauptszenario-Auftrag“.");
        changed |= Toggle("Original-Auftragsliste ausblenden", HideNativeToDo, v => HideNativeToDo = v);
        changed |= Toggle("In Inhalten und FATEs Original zeigen", NativeToDoInDuty, v => NativeToDoInDuty = v,
                          "Die Original-Auftragsliste zeigt dort Ziele, Zeiten und die Inhaltssuche. Die eigene Liste kann das noch nicht.");
        Widgets.EndCard();

        Widgets.Section("Darstellung");
        Widgets.BeginCard();
        changed |= Slider("Breite", Width, 180f, 600f, "%.0f px", v => Width = v);
        changed |= Slider("Schriftgröße", FontScale * 100f, 60f, 160f, "%.0f %%", v => FontScale = v / 100f);
        changed |= Toggle("Hintergrundfläche", Panel, v => Panel = v);
        if (Panel)
            changed |= Slider("Deckkraft", PanelOpacity * 100f, 0f, 100f, "%.0f %%", v => PanelOpacity = v / 100f);
        Widgets.EndCard();

        Widgets.Section("Texte", "Auch auf der Seite „Text“. Größe 0 = automatisch nach der Schriftgröße oben.");
        Widgets.BeginCard();
        changed |= DrawTextSettings();
        Widgets.EndCard();

        Widgets.Section("Diagnose");
        Widgets.BeginCard();
        QuestData.Refresh();
        var msq = QuestData.Msq;
        ImGui.TextColored(Theme.P.TextDim, QuestData.Diagnostics);
        ImGui.TextColored(Theme.P.TextDim,
                          msq != null
                              ? $"MSQ: {msq.QuestId} {msq.Name} ({(msq.Accepted ? "angenommen" : "offen")}, {msq.Steps.Count} Schritt(e), Karte {msq.MapId})"
                              : QuestData.MsqComplete ? "MSQ: abgeschlossen" : "MSQ: keiner");
        Widgets.EndCard();
        return changed;
    }

    private static bool Toggle(string label, bool value, Action<bool> set, string? tooltip = null)
    {
        var v = value;
        if (!Widgets.Toggle(label, ref v, tooltip)) return false;
        set(v);
        return true;
    }

    private static bool Slider(string label, float value, float min, float max, string format, Action<float> set)
    {
        var v = value;
        if (!Widgets.Slider(label, ref v, min, max, format)) return false;
        set(v);
        return true;
    }
}
