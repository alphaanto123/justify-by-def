using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;

namespace Mapify.Quests;

/// <summary>Wo die Auftragsliste an der großen Karte steht.</summary>
public enum QuestMapMode
{
    Aus,
    Links,
    Rechts,
}

/// <summary>Einstellungen der Auftragsliste (in <see cref="Configuration.Quests"/>, bis Simplify 0.1.40 in Simplify).</summary>
[Serializable]
public class QuestListSettings
{
    /// <summary>Hauptschalter (Seite „Auftragsliste“). Neu installiert aus; aus Simplify übernommen wie dort eingestellt.</summary>
    public bool Enabled { get; set; }

    /// <summary>Eigenständiges Element am Bildschirm (Layout-Editor, Bereich Komponenten).</summary>
    public bool Floating { get; set; } = true;
    /// <summary>Linke obere Ecke des Inhalts in Bildschirmpixeln; NaN = Standardposition.</summary>
    public Vector2 Position { get; set; } = new(float.NaN, float.NaN);
    public float Scale { get; set; } = 1f;
    public bool Locked { get; set; }

    // ---- An der großen Karte ----
    public QuestMapMode MapMode { get; set; } = QuestMapMode.Rechts;
    public float SidebarWidth { get; set; } = 300f;
    /// <summary>Leiste an der Karte aufgeklappt (Knopf in der Kartenleiste).</summary>
    public bool SidebarOpen { get; set; } = true;
    /// <summary>Eigenständige Liste ausblenden, solange sie an der offenen Karte steht.</summary>
    public bool HideFloatingWithMap { get; set; } = true;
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
    /// <summary>Hintergrundfläche als Farbverlauf.</summary>
    public GradientFill? PanelGradient { get; set; }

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

    private static QuestListSettings Q => MapModule.Configuration.Quests;

    /// <summary>Wird die eigene Auftragsliste gerade gezeigt (eigenständig oder an der Karte)?</summary>
    public static bool Active => Q.Enabled && (Q.Floating || (Q.MapMode != QuestMapMode.Aus && MapModule.Configuration.MapEnabled));

    /// <summary>
    /// Steht die Auftragsliste im HUD (eigenständig)? Nur dann ersetzt sie die Original-Anzeigen. Layout-Editor „Original“ (Liste nur
    /// noch an der Karte) zeigt die Spiel-Originale wieder.
    /// </summary>
    public static bool HudShown => Q.Enabled && Q.Floating;

    /// <summary>Leiste an der großen Karte zeigen?</summary>
    public static bool SidebarShown => Q.Enabled && Q.MapMode != QuestMapMode.Aus && Q.SidebarOpen;

    /// <summary>Original-Fenster „Aktueller Hauptszenario-Auftrag“ (Addon ScenarioTree) ausblenden?</summary>
    public static bool HideScenarioTree => HudShown && Q.ShowMsq; // Schalter „ausblenden“ entfallen

    /// <summary>Original-Auftragsliste (Addon _ToDoList) ausblenden?</summary>
    public static bool HideToDoList => HudShown && Q.ShowTracked && !(Q.NativeToDoInDuty && QuestData.InDutyOrFate);

    /// <summary>Zurücksetzen einer Panel-Gruppe (jede Gruppe einzeln).</summary>
    private void ResetGroup(params string[] names)
    {
        ConfigReset.Copy(this, new QuestListSettings(), names);
        MapModule.Configuration.Save();
    }

    /// <summary>Einstellungen der Auftragsliste (Panel im Layout-Editor).</summary>
    public bool DrawSettings()
    {
        Loc.Add(QuestListText.English);
        var changed = false;

        if (Widgets.BeginCardGroup("ql.content", FontAwesomeIcon.ListUl, "Auftragsliste", "Oben der aktuelle Hauptszenario-Auftrag, darunter die im Journal verfolgten Aufträge mit ihren Schritten.", true, () => ResetGroup(nameof(ShowMsq), nameof(ShowTracked), nameof(ShowDoneSteps), nameof(ShowEmptyHint))))
        {
            changed |= Toggle("Hauptszenario-Auftrag oben anzeigen", ShowMsq, v => ShowMsq = v);
            changed |= Toggle("Verfolgte Aufträge anzeigen", ShowTracked, v => ShowTracked = v);
            changed |= Toggle("Erledigte Schritte anzeigen", ShowDoneSteps, v => ShowDoneSteps = v);
            changed |= Toggle("Hinweis, wenn nichts verfolgt wird", ShowEmptyHint, v => ShowEmptyHint = v);
            Widgets.Hint("Ein Klick auf einen Auftrag öffnet ein kleines Fenster: auf der Karte zeigen oder im Journal öffnen. Verschieben, Skalieren und Sperren im Layout-Editor.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ql.map", FontAwesomeIcon.Map, "An der großen Karte", "Die Auftragsliste als Leiste neben der Mapify-Karte.", false, () => ResetGroup(nameof(MapMode), nameof(SidebarWidth), nameof(HideFloatingWithMap))))
        {
            var mode = (int)MapMode;
            if (Widgets.Choice("Leiste an der Karte", "qmapmode", ref mode, new[] { "Aus", "Links", "Rechts" }))
            {
                MapMode = (QuestMapMode)mode;
                changed = true;
            }

            if (MapMode != QuestMapMode.Aus)
            {
                changed |= Slider("Breite der Leiste", SidebarWidth, 180f, 600f, "%.0f px", v => SidebarWidth = v);
                changed |= Toggle("Eigenständige Liste bei offener Karte ausblenden", HideFloatingWithMap, v => HideFloatingWithMap = v);
                if (!MapModule.Configuration.MapEnabled)
                    Widgets.Hint("Die Mapify-Karte ist ausgeschaltet (Seite „Karte“). Die Leiste erscheint nur an der Mapify-Karte.");
                else
                    Widgets.Hint("Mit dem Listen-Knopf oben in der Kartenleiste klappst du die Leiste ein und aus.");
            }

        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ql.msq", FontAwesomeIcon.Star, "Hauptszenario hervorheben", "Eigene Karte mit getönter Fläche, farbigem Rand und größerem Namen.", false, () => ResetGroup(nameof(MsqHighlight), nameof(MsqColorSlot), nameof(MsqColor), nameof(MsqTint), nameof(MsqNameScale))))
        {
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

        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ql.native", FontAwesomeIcon.WindowRestore, "Original-Fenster", null, false, () => ResetGroup(nameof(NativeToDoInDuty))))
        {
            changed |= Toggle("In Inhalten Original zeigen", NativeToDoInDuty, v => NativeToDoInDuty = v,
                              "Die Original-Auftragsliste zeigt dort Ziele, Zeiten und die Inhaltssuche. Die eigene Liste kann das noch nicht.");
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ql.look", FontAwesomeIcon.PaintBrush, "Darstellung", null, false, () => ResetGroup(nameof(Width), nameof(FontScale), nameof(Panel), nameof(PanelOpacity))))
        {
            changed |= Slider("Breite (eigenständig)", Width, 180f, 600f, "%.0f px", v => Width = v);
            changed |= Slider("Schriftgröße", FontScale * 100f, 60f, 160f, "%.0f %%", v => FontScale = v / 100f);
            changed |= Toggle("Hintergrundfläche (eigenständig)", Panel, v => Panel = v);
            if (Panel)
                changed |= Slider("Deckkraft", PanelOpacity * 100f, 0f, 100f, "%.0f %%", v => PanelOpacity = v / 100f);
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup(QuestListWindow.LayoutId + ".colors", FontAwesomeIcon.Palette, "Farben", Simplify.Hud.ColorLevels.Summary(QuestListWindow.LayoutId), false,
                                   () => { Simplify.Hud.ColorLevels.ResetAll(QuestListWindow.LayoutId); Simplify.Plugin.Configuration.Save(); }))
            changed |= Simplify.Hud.ColorLevels.Draw(QuestListWindow.LayoutId, false);

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ql.text", FontAwesomeIcon.Font, "Texte", "Größe 0 = automatisch nach der Schriftgröße oben.", false, () => ResetGroup(nameof(TextHeading), nameof(TextMsqName), nameof(TextQuestName), nameof(TextStep), nameof(TextProgress))))
        {
            changed |= DrawTextSettings();
        }

        Widgets.EndCardGroup();

        if (Widgets.BeginCardGroup("ql.diag", FontAwesomeIcon.Stethoscope, "Diagnose", null, false, null))
        {
            QuestData.Refresh();
            var msq = QuestData.Msq;
            ImGui.TextColored(Theme.P.TextDim, QuestData.Diagnostics);
            ImGui.TextColored(Theme.P.TextDim,
                              msq != null
                                  ? $"MSQ: {msq.QuestId} {msq.Name} ({(msq.Accepted ? "angenommen" : "offen")}, {msq.Steps.Count} Schritt(e), Karte {msq.MapId})"
                                  : QuestData.MsqComplete ? "MSQ: abgeschlossen" : "MSQ: keiner");
        }

        Widgets.EndCardGroup();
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
