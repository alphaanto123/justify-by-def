using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace Simplify.Hud;

/// <summary>
/// Auftragsliste: oben der aktuelle Hauptszenario-Auftrag (wie „Aktueller Hauptszenario-Auftrag“),
/// darunter die im Journal verfolgten Aufträge mit ihren Schritten (wie die Auftragsliste des Spiels).
/// Linksklick auf einen Auftrag öffnet die Karte, Rechtsklick das Journal.
/// Texte laufen über <see cref="TextRenderer"/> (Schrift, Größe, Farbe, Umrandung pro Textart einstellbar).
/// </summary>
public sealed class QuestListWindow : HudWindow
{
    public QuestListWindow() : base("simplify.quests", "Auftragsliste") => Loc.Add(QuestListText.English);

    private static QuestListSettings Q => Cfg.Quests;

    protected override bool Enabled => QuestListSettings.Active;
    protected override bool OwnPanel => true;
    protected override void SetEnabled(bool on) => Q.Enabled = on;
    protected override bool Interactive => true;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X - size.X - 24f * S), MathF.Round(screen.Y * 0.28f));

    // Zeichenebenen: Fläche, MSQ-Karte, Hover, Inhalt
    private const int ChPanel = 0, ChCard = 1, ChHover = 2, ChContent = 3;

    /// <summary>Automatische Grundgröße der Texte in Pixeln (Dalamud-Schrift × Schriftgröße der Liste).</summary>
    private float baseSize = 16f;

    /// <summary>Hervorhebungsfarbe für das Hauptszenario (eigene Farbe oder Akzentfarbe).</summary>
    private static Vector4 MsqColor => ColorPalette.Resolve(Q.EffectiveMsqSlot, Q.MsqColor) with { W = 1f };

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        QuestData.Refresh();
        var q = Q;
        ImGui.SetWindowFontScale(1f);
        // GetFontSize enthält schon die Dalamud-Skalierung, HudScale.Current die Skalierung aus dem Layout-Editor
        baseSize = ImGui.GetFontSize() * HudScale.Current * Math.Clamp(q.FontScale, 0.6f, 2f);

        var width = MathF.Max(160f, q.Width) * S;
        var pad = q.Panel ? 10f * S : 0f;
        var inner = width - pad * 2;
        var gap = 4f * S;

        // Inhalt zuerst zeichnen, Flächen danach in tiefere Ebenen (Höhe steht erst dann fest)
        dl.ChannelsSplit(4);
        dl.ChannelsSetCurrent(ChContent);
        var cur = origin + new Vector2(pad);
        var any = false;
        var msq = QuestData.Msq;
        var msqId = msq?.QuestId ?? 0;

        if (q.ShowMsq)
        {
            if (msq != null)
            {
                cur = DrawMsqBlock(dl, cur, inner, msq, layout);
            }
            else
            {
                Label(dl, ref cur, "Hauptszenario", q.MsqHighlight ? MsqColor : (Vector4?)null);
                var text = QuestData.MsqComplete ? "Hauptszenario abgeschlossen" : "Kein Hauptszenario-Auftrag";
                cur.Y += Text(dl, cur, Loc.T(text), q.TextStep, StepSize, 0.7f).Y;
            }

            any = true;
        }

        if (q.ShowTracked)
        {
            var shown = 0;
            foreach (var entry in QuestData.Tracked)
            {
                var isMsq = !entry.IsLeve && entry.QuestId == msqId;
                if (q.ShowMsq && isMsq) continue;
                if (shown == 0)
                {
                    if (any)
                    {
                        cur.Y += gap * 1.5f;
                        dl.AddLine(cur, cur + new Vector2(inner, 0), Theme.U32(Theme.Alpha(Theme.P.Border, 0.9f)), 1f);
                        cur.Y += gap * 2;
                    }

                    Label(dl, ref cur, "Aufträge", null);
                }
                else
                {
                    cur.Y += gap * 2f;
                }

                // Hauptszenario ohne eigenen Kopfbereich: in der Liste trotzdem hervorheben
                cur = isMsq ? DrawMsqBlock(dl, cur, inner, entry, layout, false) : DrawQuest(dl, cur, inner, entry, false, layout);
                shown++;
            }

            if (shown == 0 && (layout || q.ShowEmptyHint))
            {
                if (any) cur.Y += gap * 2;
                cur.Y += Text(dl, cur, Loc.T("Keine verfolgten Aufträge"), q.TextStep, StepSize, 0.7f).Y;
            }
        }

        var height = cur.Y - origin.Y + pad;
        dl.ChannelsSetCurrent(ChPanel);
        if (q.Panel)
        {
            var end = origin + new Vector2(width, height);
            dl.AddRectFilled(origin, end, Theme.U32(Theme.Alpha(Theme.P.WindowBg, Math.Clamp(q.PanelOpacity, 0f, 1f))), 10f * S);
            dl.AddRect(origin, end, Theme.U32(Theme.Alpha(Theme.P.Border, 0.9f * MathF.Max(q.PanelOpacity, 0.3f))), 10f * S);
        }

        dl.ChannelsMerge();
        ImGui.SetWindowFontScale(1f);
        return new Vector2(width, height);
    }

    private float LabelSize => baseSize * 0.78f;
    private float NameSize => baseSize;
    private float StepSize => baseSize * 0.92f;
    private float MsqNameSize => baseSize * Math.Clamp(Q.MsqNameScale, 1f, 1.6f);

    /// <summary>
    /// Hauptszenario-Auftrag als hervorgehobene Karte: getönte Fläche, farbiger Balken links, Rahmen,
    /// Kopfzeile mit Raute in der Hervorhebungsfarbe und größerer Name.
    /// </summary>
    private Vector2 DrawMsqBlock(ImDrawListPtr dl, Vector2 start, float width, QuestEntry quest, bool layout, bool withLabel = true)
    {
        var q = Q;
        if (!q.MsqHighlight)
        {
            var c = start;
            if (withLabel) Label(dl, ref c, "Hauptszenario", Theme.Accent);
            return DrawQuest(dl, c, width, quest, true, layout);
        }

        var col = MsqColor;
        var bar = 3f * S;
        var padX = 10f * S;
        var padY = 7f * S;
        var cur = start + new Vector2(bar + padX, padY);
        var innerW = width - bar - padX * 2;

        if (withLabel)
        {
            var h = TextRenderer.Measure(q.TextHeading, "H", LabelSize).Y;
            if (h <= 0) h = LabelSize;
            var d = h * 0.28f;
            var c = new Vector2(cur.X + d, cur.Y + h / 2f);
            dl.AddQuadFilled(c + new Vector2(0, -d), c + new Vector2(d, 0), c + new Vector2(0, d), c + new Vector2(-d, 0), Theme.U32(col));
            Text(dl, cur + new Vector2(d * 2 + 5f * S, 0), Loc.T("Hauptszenario").ToUpperInvariant(), q.TextHeading, LabelSize, 1f, col);
            cur.Y += h + 4f * S;
        }

        var end = DrawQuest(dl, cur, innerW, quest, true, layout);
        var rectMax = new Vector2(start.X + width, end.Y + padY);
        var r = 7f * S;

        dl.ChannelsSetCurrent(ChCard);
        dl.AddRectFilled(start, rectMax, Theme.U32(Theme.Alpha(col, Math.Clamp(q.MsqTint, 0f, 1f))), r);
        dl.AddRect(start, rectMax, Theme.U32(Theme.Alpha(col, 0.55f)), r, ImDrawFlags.None, 1.2f * S);
        dl.AddRectFilled(start, new Vector2(start.X + bar, rectMax.Y), Theme.U32(col), r, ImDrawFlags.RoundCornersLeft);
        dl.ChannelsSetCurrent(ChContent);
        return new Vector2(start.X, rectMax.Y);
    }

    /// <summary>Kleine Abschnittsüberschrift in Großbuchstaben.</summary>
    private void Label(ImDrawListPtr dl, ref Vector2 cur, string text, Vector4? color)
    {
        var size = Text(dl, cur, Loc.T(text).ToUpperInvariant(), Q.TextHeading, LabelSize, 1f, color);
        cur.Y += size.Y + 3f * S;
    }

    /// <summary>Ein Auftrag: Symbol, Name, ggf. Ort, Schritte. Gibt die nächste Zeichenposition zurück.</summary>
    private Vector2 DrawQuest(ImDrawListPtr dl, Vector2 start, float width, QuestEntry quest, bool isMsq, bool layout)
    {
        var q = Q;
        var strong = isMsq && q.MsqHighlight;
        var nameStyle = strong ? q.TextMsqName : q.TextQuestName;
        var nameSize = strong ? MsqNameSize : NameSize;
        var nameH = TextRenderer.Measure(nameStyle, "Ag", nameSize).Y;
        if (nameH <= 0) nameH = nameSize;
        var iconSize = strong ? nameH * 1.3f : nameH * 1.1f;
        var textX = start.X + iconSize + 6f * S;
        var textW = start.X + width - textX;
        var cur = start;

        if (quest.IconId != 0)
        {
            try
            {
                var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(quest.IconId));
                var iy = cur.Y + (nameH - iconSize) / 2f;
                dl.AddImage(wrap.Handle, new Vector2(cur.X, iy), new Vector2(cur.X + iconSize, iy + iconSize));
            }
            catch
            {
                // Symbol fehlt: ohne weiter
            }
        }
        else
        {
            dl.AddCircleFilled(new Vector2(cur.X + iconSize / 2f, cur.Y + nameH / 2f), iconSize * 0.18f, Theme.U32(strong ? MsqColor : Theme.Accent));
        }

        foreach (var line in Wrap(quest.Name, textW, nameStyle, nameSize))
        {
            Text(dl, new Vector2(textX, cur.Y), line, nameStyle, nameSize);
            cur.Y += nameH;
        }

        var stepStyle = q.TextStep;
        var stepH = TextRenderer.Measure(stepStyle, "Ag", StepSize).Y;
        if (stepH <= 0) stepH = StepSize;

        if (quest.Location.Length > 0)
        {
            foreach (var line in Wrap(quest.Location, textW, stepStyle, StepSize))
            {
                Text(dl, new Vector2(textX, cur.Y), line, stepStyle, StepSize, 0.7f);
                cur.Y += stepH;
            }
        }

        // Schritte
        foreach (var step in quest.Steps)
        {
            if (step.Done && !q.ShowDoneSteps) continue;
            cur.Y += 1f * S;
            var progressW = step.Progress.Length > 0 ? TextRenderer.Measure(q.TextProgress, step.Progress, StepSize).X + 6f * S : 0f;
            var lines = Wrap(step.Text, textW - 12f * S - progressW, stepStyle, StepSize);
            var alpha = step.Done ? 0.55f : 1f;
            var mark = strong ? MsqColor : Theme.Accent;
            var bullet = new Vector2(textX + 3f * S, cur.Y + stepH / 2f);
            if (step.Done)
            {
                dl.AddLine(bullet + new Vector2(-3f, 0) * S, bullet + new Vector2(-1f, 2.5f) * S, Theme.U32(mark), 1.6f * S);
                dl.AddLine(bullet + new Vector2(-1f, 2.5f) * S, bullet + new Vector2(4f, -3f) * S, Theme.U32(mark), 1.6f * S);
            }
            else
            {
                dl.AddCircleFilled(bullet, 2.2f * S, Theme.U32(Theme.Alpha(mark, 0.9f)));
            }

            var first = true;
            foreach (var line in lines)
            {
                Text(dl, new Vector2(textX + 12f * S, cur.Y), line, stepStyle, StepSize, alpha);
                if (first && progressW > 0)
                    Text(dl, new Vector2(start.X + width - progressW + 6f * S, cur.Y), step.Progress, q.TextProgress, StepSize, alpha);
                first = false;
                cur.Y += stepH;
            }
        }

        // Klickfläche über den ganzen Auftrag
        var size = new Vector2(width, cur.Y - start.Y);
        if (!layout && size.Y > 0)
        {
            ImGui.SetCursorScreenPos(start);
            ImGui.InvisibleButton($"##quest{(quest.IsLeve ? "L" : "Q")}{quest.QuestId}{(isMsq ? "m" : "")}", size,
                                  ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            if (ImGui.IsItemHovered())
            {
                dl.ChannelsSetCurrent(ChHover);
                dl.AddRectFilled(start - new Vector2(4f * S, 2f * S), start + size + new Vector2(4f * S, 2f * S),
                                 Theme.U32(Theme.Alpha(Theme.P.SurfaceHover, 0.55f)), 5f * S);
                dl.ChannelsSetCurrent(ChContent);
                Widgets.Tooltip(quest.MapId != 0
                                    ? "Linksklick: auf der Karte zeigen · Rechtsklick: im Journal öffnen"
                                    : "Klick: im Journal öffnen");
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Left)) QuestData.OpenOnMap(quest);
            else if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) QuestData.OpenJournal(quest);
        }

        return cur;
    }

    /// <summary>Text über den TextRenderer zeichnen; optional mit anderer Farbe (z. B. Hervorhebung).</summary>
    private static Vector2 Text(ImDrawListPtr dl, Vector2 pos, string text, TextStyle style, float autoSize, float alpha = 1f, Vector4? color = null)
    {
        if (color is { } c)
        {
            var e = style.Effective; // Palettenstil berücksichtigen
            style = new TextStyle
            {
                Visible = style.Visible, Font = e.Font, Size = e.Size, Effect = e.Effect, EffectColor = e.EffectColor,
                EffectColorSlot = e.EffectColorSlot, ColorSlot = null,
                Color = c with { W = style.TextColor.W },
            };
        }

        return TextRenderer.Draw(dl, pos, text, style, autoSize, alpha);
    }

    /// <summary>Zeilenumbruch an Leerzeichen, gemessen mit dem jeweiligen Textstil.</summary>
    private static List<string> Wrap(string text, float maxWidth, TextStyle style, float autoSize)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text) || !style.Visible) return lines;
        foreach (var para in text.Replace("\r", "").Split('\n'))
        {
            var words = para.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var line = "";
            foreach (var w in words)
            {
                var test = line.Length == 0 ? w : line + " " + w;
                if (line.Length > 0 && TextRenderer.Measure(style, test, autoSize).X > maxWidth)
                {
                    lines.Add(line);
                    line = w;
                }
                else
                {
                    line = test;
                }
            }

            if (line.Length > 0) lines.Add(line);
        }

        return lines;
    }
}
