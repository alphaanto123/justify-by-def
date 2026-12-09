using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;

namespace Mapify.Quests;

/// <summary>
/// Zeichnet die Auftragsliste: oben der aktuelle Hauptszenario-Auftrag (wie „Aktueller Hauptszenario-Auftrag“),
/// darunter die im Journal verfolgten Aufträge mit ihren Schritten (wie die Auftragsliste des Spiels).
/// Linksklick auf einen Auftrag öffnet die Karte, Rechtsklick das Journal. Genutzt vom eigenständigen Element
/// (<see cref="QuestListWindow"/>) und von der Leiste an der großen Karte.
/// </summary>
public sealed class QuestListView
{
    private readonly string idPrefix;

    public QuestListView(string idPrefix)
    {
        this.idPrefix = idPrefix;
        Loc.Add(QuestListText.English);
    }

    private static QuestListSettings Q => MapModule.Configuration.Quests;

    private float elementScale = 1f;

    /// <summary>Pixel-Faktor inkl. Element-Skalierung.</summary>
    private float S => ImGuiHelpers.GlobalScale * elementScale;

    // Zeichenebenen: Fläche, MSQ-Karte, Hover, Inhalt
    private const int ChPanel = 0, ChCard = 1, ChHover = 2, ChContent = 3;

    /// <summary>Automatische Grundgröße der Texte in Pixeln (Dalamud-Schrift × Schriftgröße der Liste).</summary>
    private float baseSize = 16f;

    /// <summary>Hervorhebungsfarbe für das Hauptszenario (eigene Farbe oder Akzentfarbe).</summary>
    private static Vector4 MsqColor => ColorPalette.Resolve(Q.EffectiveMsqSlot, Q.MsqColor) with { W = 1f };

    /// <summary>
    /// Liste zeichnen. <paramref name="scale"/> = Element-Skalierung (1 = 100 %), <paramref name="panel"/> = eigene
    /// Hintergrundfläche, <paramref name="layout"/> = im Layout-Editor (keine Klickflächen). Gibt die Größe zurück.
    /// </summary>
    public Vector2 Draw(ImDrawListPtr dl, Vector2 origin, float width, float scale, bool panel, bool layout)
    {
        elementScale = scale;
        var oldProvider = TextRenderer.ScaleProvider;
        TextRenderer.ScaleProvider = () => S;
        try
        {
            var size = DrawContent(dl, origin, width, panel, layout);
            QuestMenu.Draw();
            return size;
        }
        finally
        {
            TextRenderer.ScaleProvider = oldProvider;
        }
    }

    private Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, float width, bool panel, bool layout)
    {
        QuestData.Refresh();
        var q = Q;
        // GetFontSize enthält schon die Dalamud-Skalierung, elementScale die Skalierung aus dem Layout-Editor
        baseSize = ImGui.GetFontSize() * elementScale * Math.Clamp(q.FontScale, 0.6f, 2f);

        var pad = panel ? 10f * S : 0f;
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

        // Laufender Freibrief: Titel, Ziel, Restzeit (statt der Original-Auftragsliste, die das Spiel dafür einblendet)
        if (q.ShowTracked && QuestData.ActiveLeve is { } leve && !layout)
        {
            if (any)
            {
                cur.Y += gap * 1.5f;
                dl.AddLine(cur, cur + new Vector2(inner, 0), Theme.U32(Theme.Alpha(Theme.P.Border, 0.9f)), 1f);
                cur.Y += gap * 2;
            }

            Label(dl, ref cur, "Freibrief", Theme.Accent);
            if (leve.Title.Length > 0) cur.Y += Text(dl, cur, leve.Title, q.TextQuestName, NameSize).Y + 2f * S;
            if (leve.Objective.Length > 0) cur.Y += Text(dl, cur, leve.Objective, q.TextStep, StepSize, 0.85f).Y;
            if (leve.EndTimestamp > 0)
            {
                var left = Math.Max(0, leve.EndTimestamp - DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                var t = $"{Loc.T("Verbleibend")} {left / 60}:{left % 60:00}";
                cur.Y += 2f * S;
                cur.Y += Text(dl, cur, t, q.TextStep, StepSize, 1f, left < 60 ? new Vector4(1f, 0.45f, 0.4f, 1f) : Theme.Accent).Y;
            }

            any = true;
        }

        // Laufendes FATE: Name, Stufe, Restzeit, Fortschritt, Beschreibung, „Stufe anpassen“ (statt der Original-Auftragsliste)
        if (q.ShowTracked && QuestData.ActiveFate is { } fate && !layout)
        {
            if (any)
            {
                cur.Y += gap * 1.5f;
                dl.AddLine(cur, cur + new Vector2(inner, 0), Theme.U32(Theme.Alpha(Theme.P.Border, 0.9f)), 1f);
                cur.Y += gap * 2;
            }

            Label(dl, ref cur, "FATE", Theme.Accent);
            foreach (var line in Wrap(fate.Name, inner, q.TextQuestName, NameSize))
                cur.Y += Text(dl, cur, line, q.TextQuestName, NameSize).Y;
            cur.Y += 2f * S;
            var info = fate.Level > 0 ? $"{Loc.T("St.")} {fate.Level}" : "";
            if (fate.EndTimestamp > 0)
            {
                var left = Math.Max(0, fate.EndTimestamp - DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                var t = $"{Loc.T("Verbleibend")} {left / 60}:{left % 60:00}";
                var sz = Text(dl, cur, info, q.TextStep, StepSize, 0.85f);
                var tx = cur.X + (info.Length > 0 ? sz.X + 10f * S : 0f);
                Text(dl, new Vector2(tx, cur.Y), t, q.TextStep, StepSize, 1f, left < 60 ? new Vector4(1f, 0.45f, 0.4f, 1f) : Theme.Accent);
                cur.Y += Math.Max(sz.Y, TextRenderer.Measure(q.TextStep, "Ag", StepSize).Y);
            }
            else if (info.Length > 0)
            {
                cur.Y += Text(dl, cur, info, q.TextStep, StepSize, 0.85f).Y;
            }

            // Fortschritt
            cur.Y += 4f * S;
            var barH = 5f * S;
            var pct = Math.Clamp(fate.Progress / 100f, 0f, 1f);
            dl.AddRectFilled(cur, cur + new Vector2(inner, barH), Theme.U32(Theme.Alpha(Theme.P.Border, 0.8f)), barH / 2f);
            if (pct > 0) dl.AddRectFilled(cur, cur + new Vector2(inner * pct, barH), Theme.U32(Theme.Accent), barH / 2f);
            cur.Y += barH + 2f * S;
            cur.Y += Text(dl, cur, $"{fate.Progress} %", q.TextProgress, StepSize, 0.85f).Y + 2f * S;

            foreach (var line in Wrap(fate.Description, inner, q.TextStep, StepSize))
                cur.Y += Text(dl, cur, line, q.TextStep, StepSize, 0.8f).Y;

            if (fate.CanSync)
            {
                cur.Y += 4f * S;
                ImGui.SetCursorScreenPos(cur);
                if (Widgets.AccentButton(Loc.T("Stufe anpassen") + "##qlfatesync", new Vector2(inner, 0))) QuestData.SyncFate();
                cur.Y = ImGui.GetItemRectMax().Y;
            }
            else if (fate.Synced)
            {
                cur.Y += 2f * S;
                cur.Y += Text(dl, cur, Loc.T("Stufe angepasst"), q.TextStep, StepSize, 0.6f).Y;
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

            if (shown == 0 && (layout || q.ShowEmptyHint || !q.ShowMsq))
            {
                if (any) cur.Y += gap * 2;
                cur.Y += Text(dl, cur, Loc.T("Keine verfolgten Aufträge"), q.TextStep, StepSize, 0.7f).Y;
            }
        }

        var height = cur.Y - origin.Y + pad;
        dl.ChannelsSetCurrent(ChPanel);
        if (panel)
        {
            var end = origin + new Vector2(width, height);
            Gradient.Rect(dl, origin, end, ColorScopes.Gradient, Theme.Alpha(Theme.P.WindowBg, Math.Clamp(q.PanelOpacity, 0f, 1f)), 10f * S);
            dl.AddRect(origin, end, Theme.U32(Theme.Alpha(Theme.P.Border, 0.9f * MathF.Max(q.PanelOpacity, 0.3f))), 10f * S);
        }

        dl.ChannelsMerge();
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
            // Raute auf die sichtbare Mitte der Großbuchstaben (nicht die Zeilenmitte)
            var c = new Vector2(cur.X + d, cur.Y + MidOf(q.TextHeading, LabelSize, h));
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

    /// <summary>Sichtbare Mitte (Großbuchstaben-Oberkante bis Grundlinie) einer Zeile ab Zeilenoberkante; Rückfall Zeilenmitte.</summary>
    private static float MidOf(TextStyle style, float size, float lineH)
    {
        var ink = TextRenderer.MeasureInk(style, "H", size);
        return ink.Empty ? lineH / 2f : (ink.CapTop + ink.Baseline) / 2f;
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
                var wrap = SharedUi.GameIcons.Wrap(MapModule.TextureProvider, new GameIconLookup(QuestIconDiag.ListIcon(quest.IconId)));
                var iy = cur.Y + MidOf(nameStyle, nameSize, nameH) - iconSize / 2f;
                dl.AddImage(wrap.Handle, new Vector2(cur.X, iy), new Vector2(cur.X + iconSize, iy + iconSize));
            }
            catch
            {
                // Symbol fehlt: ohne weiter
            }
        }
        else
        {
            dl.AddCircleFilled(new Vector2(cur.X + iconSize / 2f, cur.Y + MidOf(nameStyle, nameSize, nameH)), iconSize * 0.18f, Theme.U32(strong ? MsqColor : Theme.Accent));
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
            var bullet = new Vector2(textX + 3f * S, cur.Y + MidOf(stepStyle, StepSize, stepH));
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
            ImGui.InvisibleButton($"##{idPrefix}quest{(quest.IsLeve ? "L" : "Q")}{quest.QuestId}{(isMsq ? "m" : "")}", size);
            if (Map.MapPin.IsQuestPinned(quest.QuestId, quest.IsLeve))
            {
                dl.ChannelsSetCurrent(ChHover);
                Map.MapRenderer.DrawFocusRect(dl, start - new Vector2(4f * S, 2f * S), start + size + new Vector2(4f * S, 2f * S), 5f * S);
                dl.ChannelsSetCurrent(ChContent);
            }

            if (ImGui.IsItemHovered())
            {
                dl.ChannelsSetCurrent(ChHover);
                dl.AddRectFilled(start - new Vector2(4f * S, 2f * S), start + size + new Vector2(4f * S, 2f * S),
                                 Theme.U32(Theme.Alpha(Theme.P.SurfaceHover, 0.55f)), 5f * S);
                dl.ChannelsSetCurrent(ChContent);
                if (!ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId)) Widgets.Tooltip("Klick: Optionen (Karte, Journal) · Mittelklick: hervorheben");
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Left)) QuestMenu.Open(quest, true);
            if (ImGui.IsItemClicked(ImGuiMouseButton.Middle)) Map.MapPin.ToggleQuest(quest.QuestId, quest.IsLeve, quest.Name);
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
