using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace SharedUi;

/// <summary>Eigene, moderne Bedienelemente (Schalter, Karten, Navigation, flache Symbol-Buttons).</summary>
public static partial class Widgets
{
    private static readonly Dictionary<uint, float> Anim = new();

    private static float S => Theme.S;


    private static string Visible(string label)
    {
        var i = label.IndexOf("##", StringComparison.Ordinal);
        return Loc.T(i >= 0 ? label[..i] : label);
    }

    private static float Animate(uint id, bool target)
    {
        var goal = target ? 1f : 0f;
        if (!Anim.TryGetValue(id, out var t)) t = goal;
        var step = Motion.Step(0.1f);
        t = t < goal ? MathF.Min(goal, t + step) : MathF.Max(goal, t - step);
        Anim[id] = t;
        return t;
    }

    /// <summary>Kippschalter mit Beschriftung rechts daneben. Gibt true zurück, wenn umgeschaltet wurde.</summary>
    public static bool Toggle(string label, ref bool value, string? tooltip = null)
    {
        var p = Theme.P;
        var text = Visible(label);
        var h = ImGui.GetFrameHeight() * 0.82f;
        var w = h * 1.8f;
        var pos = ImGui.GetCursorScreenPos();
        var rowH = ImGui.GetFrameHeight();
        var lineH = ImGui.GetTextLineHeight();

        // Beschriftung bis zum rechten Rand (Karte bzw. Fensterinhalt) umbrechen
        var textX = pos.X + w + 10f * S;
        var lines = text.Length > 0 ? WrapLines(text, MathF.Max(60f * S, RightEdge - textX)) : new List<string>();
        var textW = 0f;
        foreach (var l in lines) textW = MathF.Max(textW, ImGui.CalcTextSize(l).X);
        var textH = lines.Count <= 1 ? rowH : lines.Count * lineH + (rowH - lineH);
        var total = new Vector2(w + (text.Length > 0 ? 10f * S + textW : 0f), MathF.Max(rowH, textH));

        var clicked = ImGui.InvisibleButton(label, total);
        if (clicked) value = !value;
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var gid = ImGui.GetID(label);
        // Knopf gleitet mit leichtem Überschwingen, Spur blendet in die Akzentfarbe, Hover hellt weich auf, Drücken staucht den Knopf
        var lin = Motion.To(gid, value ? 1f : 0f, 0.18f);
        var t = Math.Clamp(Motion.InOutCubic(lin), 0f, 1f);
        var knobT = value ? Motion.OutBack(lin) : 1f - Motion.OutBack(1f - lin);
        var ht = Motion.Toggle(gid + 1, hovered, 0.12f);

        var dl = ImGui.GetWindowDrawList();
        var top = pos + new Vector2(0, (rowH - h) / 2f);
        var track = Theme.Mix(Theme.Mix(p.SurfaceHover, p.SurfaceActive, ht), Theme.Accent, t);
        dl.AddRectFilled(top, top + new Vector2(w, h), Theme.U32(track), h / 2f);
        var r = (h / 2f - 3f * S) * Motion.Press(gid, held, 0.12f);
        var knob = new Vector2(top.X + h / 2f + knobT * (w - h), top.Y + h / 2f);
        Motion.RippleCircle(dl, gid, clicked, knob, r, Theme.Accent);
        dl.AddCircleFilled(knob + new Vector2(0, 1f * S), r, Theme.U32(new Vector4(0, 0, 0, 0.25f)), 24);
        dl.AddCircleFilled(knob, r, Theme.U32(Theme.Mix(new Vector4(0.85f, 0.86f, 0.9f, 1f), new Vector4(1f), t)), 24);
        var y = pos.Y + (rowH - lineH) / 2f;
        foreach (var l in lines)
        {
            dl.AddText(new Vector2(textX, y), Theme.U32(p.Text), l);
            y += lineH;
        }

        if (hovered && tooltip != null)
            Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Text an Wortgrenzen auf die Breite umbrechen (zu lange Wörter werden zeichenweise geteilt).</summary>
    public static List<string> WrapLines(string text, float width)
    {
        var result = new List<string>();
        foreach (var para in text.Split('\n'))
        {
            if (ImGui.CalcTextSize(para).X <= width)
            {
                result.Add(para);
                continue;
            }

            var line = "";
            foreach (var word in para.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (ImGui.CalcTextSize(candidate).X <= width)
                {
                    line = candidate;
                    continue;
                }

                if (line.Length > 0) result.Add(line);
                line = word;
                while (line.Length > 1 && ImGui.CalcTextSize(line).X > width)
                {
                    var n = line.Length - 1;
                    while (n > 1 && ImGui.CalcTextSize(line[..n]).X > width) n--;
                    result.Add(line[..n]);
                    line = line[n..];
                }
            }

            if (line.Length > 0) result.Add(line);
        }

        return result;
    }

    /// <summary>Kompakter Schalter ohne Text (z. B. in Tabellen).</summary>
    public static bool MiniToggle(string id, ref bool value, string? tooltip = null) => Toggle("##" + id, ref value, tooltip);

    public static void Tooltip(string text)
    {
        using (TooltipStyle(1f, true))
        using (ImRaii.Tooltip())
        {
            ImGui.PushTextWrapPos(320f * S);
            ImGui.TextUnformatted(Loc.T(text));
            ImGui.PopTextWrapPos();
        }
    }

    /// <summary>
    /// Einheitlicher Stil für ALLE Tooltips und Vorschaukarten (vor <c>BeginTooltip</c> pushen, nach <c>EndTooltip</c> freigeben).
    /// Tooltips erben sonst den Stil des aufrufenden Fensters (Innenabstand 0 in Rastern, durchscheinende Fläche, Alpha …).
    /// <paramref name="compact"/> = kleiner Innenabstand für reine Text-Hinweise.
    /// </summary>
    public static IDisposable TooltipStyle(float scale = 1f, bool compact = false)
    {
        var s = S * scale;
        var pad = compact ? new Vector2(Spacing.Md, Spacing.Sm) : new Vector2(Spacing.Lg, Spacing.Md + 2f);
        var p = Theme.P;
        var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, pad * s)
                          .Push(ImGuiStyleVar.WindowRounding, (compact ? 6f : 10f) * S)
                          .Push(ImGuiStyleVar.PopupRounding, (compact ? 6f : 10f) * S)
                          .Push(ImGuiStyleVar.WindowBorderSize, 1f)
                          .Push(ImGuiStyleVar.PopupBorderSize, 1f)
                          .Push(ImGuiStyleVar.ItemSpacing, new Vector2(Spacing.Sm, compact ? Spacing.Xs : Spacing.Sm) * s);
        var color = ImRaii.PushColor(ImGuiCol.PopupBg, p.WindowBg with { W = 0.98f })
                          .Push(ImGuiCol.Border, p.Border)
                          .Push(ImGuiCol.Text, p.Text);
        // Tooltips blenden kurz ein (unabhängig von der Deckkraft des aufrufenden Fensters)
        var fade = Motion.PushFade(Motion.Appear("##shared-tooltip", 0.12f), absolute: true);
        return new TooltipScope(style, color, fade);
    }

    private sealed class TooltipScope(IDisposable a, IDisposable b, IDisposable c) : IDisposable
    {
        public void Dispose()
        {
            c.Dispose();
            b.Dispose();
            a.Dispose();
        }
    }

    /// <summary>Überschrift eines Abschnitts mit optionaler Unterzeile.</summary>
    public static void Section(string title, string? subtitle = null)
    {
        ImGui.Dummy(new Vector2(0, 4f * S));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
        ImGui.TextUnformatted(Loc.T(title).ToUpperInvariant());
        ImGui.PopStyleColor();
        if (subtitle != null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(Loc.T(subtitle));
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }

        ImGui.Dummy(new Vector2(0, 2f * S));
    }

    public static void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(Loc.T(text));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    // ------------------------------------------------------------------ Gruppen (Teile eines Elements, einklappbar)

    private static readonly Dictionary<string, bool> GroupOpen = new();
    private static readonly Stack<(string Id, Vector2 Start, float Width, bool Open, float Reveal, float ContentY, bool Clipped, bool Side)> Groups = new();
    private static readonly Dictionary<string, float> GroupHeight = new();
    private static string? hoveredGroup;
    private static int hoveredGroupFrame = -10;

    /// <summary>
    /// Einklappbare Gruppe für einen Teil eines Elements (z. B. „Vitalleiste“ im kombinierten Element): Kopfzeile mit Symbol,
    /// Titel und Kurzinfo, Inhalt eingerückt mit Akzentlinie. Immer mit <see cref="EndGroup"/> abschließen, auch wenn zu.
    /// Der Zustand (auf/zu) gilt für die Sitzung. Welche Gruppe die Maus berührt, steht in <see cref="GroupUnderMouse"/>
    /// (damit das Element den Teil hervorheben kann).
    /// <paramref name="reset"/>: Zurücksetzen nur dieses Teils (Symbol in der Kopfzeile, mit Rückfrage;
    /// jede Gruppe eines Panels hat ihr eigenes Zurücksetzen, das ganze Element setzt der Knopf oben im Panel zurück).
    /// Der Rückruf muss selbst speichern. <paramref name="resetHint"/> ersetzt den Hinweis in der Rückfrage
    /// (z. B. „Gilt für alle Kommandoleisten.“).
    /// </summary>
    public static bool BeginGroup(string id, FontAwesomeIcon icon, string title, string? summary = null, bool defaultOpen = false,
                                  Action? reset = null, string? resetHint = null)
    {
        var p = Theme.P;
        // In Panels mit Seitenleiste (Layout-Editor): oberste Gruppen werden Symbole links, gezeigt wird nur die gewählte
        if (sideItems != null && Groups.Count == 0)
        {
            sideItems.Add(new SideItem(id, icon, title, summary, reset, resetHint));
            if (!SideSelected.TryGetValue(sideKey, out var sel))
            {
                sel = id;
                SideSelected[sideKey] = id;
            }

            var on = sel == id;
            var spos = ImGui.GetCursorScreenPos();
            if (on) DrawSideHeader(id, icon, title, summary, reset, resetHint);
            Groups.Push((id, spos, ImGui.GetContentRegionAvail().X, on, 1f, ImGui.GetCursorScreenPos().Y, false, true));
            return on;
        }

        // Gruppen starten immer zugeklappt (defaultOpen wird nicht mehr beachtet)
        if (!GroupOpen.TryGetValue(id, out var open)) open = false;
        ImGui.Dummy(new Vector2(0, 3f * S));
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetFrameHeight() + 6f * S;
        var dl = ImGui.GetWindowDrawList();

        // Kopfzeile zuerst zeichnen (die Knöpfe darüber zeichnen nichts bzw. ihren eigenen Hover)
        var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(pos, pos + new Vector2(w, h));
        var t = Animate(ImGui.GetID("##grpanim" + id), hovered || open);
        // Auf-/Zuklappen gleitet: Inhalt wird während der Animation weiter gezeichnet und auf die wachsende Höhe beschnitten
        var reveal = Motion.Toggle(ImGui.GetID("##grpreveal" + id), open, 0.2f, Motion.InOutCubic);
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(p.SurfaceHover, 0.45f + 0.45f * t)), 7f * S);
        dl.AddRectFilled(pos, pos + new Vector2(3f * S, h), Theme.U32(open ? Theme.Accent : Theme.Alpha(Theme.Accent, 0.45f)), 2f * S);
        // Symbol in fester Spalte (18 px) optisch zentriert, damit alle Titel bündig stehen
        var x = pos.X + 12f * S;
        Spacing.Icon(dl, new Vector2(x + 9f * S, pos.Y + h / 2f), icon, Theme.U32(Theme.Accent));
        x += 18f * S + Spacing.Sm * S;

        var text = Loc.T(title);
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(Spacing.Snap(new Vector2(x, pos.Y + (h - ts.Y) / 2f)), Theme.U32(p.Text), text);
        var chevW = 14f * S;
        Spacing.Icon(dl, new Vector2(pos.X + w - Spacing.Md * S - chevW / 2f, pos.Y + h / 2f),
                     reveal > 0.5f ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, Theme.U32(p.TextDim), 0.85f * (0.75f + 0.25f * MathF.Abs(reveal * 2f - 1f)));

        // Rechts: [Kurzinfo] [Zurücksetzen] [Pfeil]
        var chevZone = chevW + 18f * S;
        var rb = reset != null ? ImGui.GetFrameHeight() : 0f;
        var rightEdge = pos.X + w - chevZone - (reset != null ? rb + 4f * S : 0f);
        if (!string.IsNullOrEmpty(summary))
        {
            var sx = x + ts.X + 10f * S;
            var room = rightEdge - 2f * S - sx;
            if (room > 30f * S)
            {
                var sum = Ellipsize(Loc.T(summary), room);
                var ss = ImGui.CalcTextSize(sum);
                dl.AddText(new Vector2(rightEdge - 2f * S - ss.X, pos.Y + (h - ss.Y) / 2f), Theme.U32(p.TextDim), sum);
            }
        }

        if (reset == null)
        {
            if (ImGui.InvisibleButton("##grp" + id, new Vector2(w, h)))
            {
                open = !open;
                GroupOpen[id] = open;
            }
        }
        else
        {
            // Kopf ohne den Zurücksetzen-Knopf anklickbar (links davon und der Pfeil rechts davon)
            var headW = MathF.Max(1f, rightEdge - pos.X);
            if (ImGui.InvisibleButton("##grp" + id, new Vector2(headW, h)))
            {
                open = !open;
                GroupOpen[id] = open;
            }

            ImGui.SetCursorScreenPos(new Vector2(rightEdge + 2f * S, pos.Y + (h - rb) / 2f));
            if (IconButton("##grpreset" + id, FontAwesomeIcon.Undo, Loc.T("Diesen Teil auf Standard zurücksetzen")))
                ImGui.OpenPopup("##grprc" + id);
            DrawGroupResetConfirm(id, title, reset, resetHint);
            ImGui.SetCursorScreenPos(new Vector2(rightEdge + rb + 4f * S, pos.Y));
            if (ImGui.InvisibleButton("##grpc" + id, new Vector2(MathF.Max(1f, pos.X + w - (rightEdge + rb + 4f * S)), h)))
            {
                open = !open;
                GroupOpen[id] = open;
            }

            ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + h + ImGui.GetStyle().ItemSpacing.Y));
        }

        var draw = open || reveal > 0.001f;
        var contentY = 0f;
        var clipped = false;
        if (draw)
        {
            ImGui.Dummy(new Vector2(0, 2f * S));
            ImGui.Indent(12f * S);
            contentY = ImGui.GetCursorScreenPos().Y;
            if (reveal < 0.999f)
            {
                var full = GroupHeight.TryGetValue(id, out var gh) ? gh : 0f;
                ImGui.PushClipRect(new Vector2(pos.X - 4000f, contentY), new Vector2(pos.X + w + 4000f, contentY + full * reveal), true);
                clipped = true;
            }
        }

        Groups.Push((id, pos, w, draw, reveal, contentY, clipped, false));
        return draw;
    }

    /// <summary>
    /// Wie <see cref="Section"/> + <see cref="BeginCard"/>, aber als einklappbare Gruppe mit eigenem Zurücksetzen (Panels im Layout-Editor).
    /// <paramref name="subtitle"/> steht als Hinweis über der Karte. Immer mit <see cref="EndCardGroup"/> abschließen, auch wenn zu.
    /// </summary>
    public static bool BeginCardGroup(string id, FontAwesomeIcon icon, string title, string? subtitle = null, bool defaultOpen = false,
                                      Action? reset = null, string? summary = null, string? resetHint = null)
    {
        var open = BeginGroup(id, icon, title, summary, defaultOpen, reset, resetHint);
        if (!open) return false;
        if (!string.IsNullOrEmpty(subtitle)) Hint(subtitle);
        BeginCard();
        return true;
    }

    /// <summary>Schließt <see cref="BeginCardGroup"/>.</summary>
    public static void EndCardGroup()
    {
        if (Groups.Count > 0 && Groups.Peek().Open) EndCard();
        EndGroup();
    }

    private static void DrawGroupResetConfirm(string id, string title, Action reset, string? hint)
    {
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(14f, 12f) * S))
        {
            using var popup = ImRaii.Popup("##grprc" + id);
            if (!popup.Success) return;
            using var fade = Motion.PushFade(Motion.Appear("grprc:" + id, 0.14f));
            ImGui.TextUnformatted(string.Format(Loc.T("„{0}“ zurücksetzen?"), Loc.T(title)));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 320f * S);
            ImGui.TextUnformatted(Loc.T(hint ?? "Nur die Einstellungen dieses Teils werden auf den Standard gesetzt."));
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            ImGui.Spacing();
            if (AccentButton(Loc.T("Zurücksetzen") + "##grprs" + id))
            {
                try { reset(); }
                catch (Exception) { /* Fehler im Plugin-Rückruf: Panel trotzdem weiterzeichnen */ }
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (SharedUi.Widgets.Button(Loc.T("Abbrechen") + "##grprc2" + id)) ImGui.CloseCurrentPopup();
        }
    }

    public static void EndGroup()
    {
        if (Groups.Count == 0) return;
        var (id, start, w, open, reveal, contentY, clipped, side) = Groups.Pop();
        var end = ImGui.GetCursorScreenPos();
        if (side)
        {
            // Gruppe als Seite der Seitenleiste: nur Hover merken (Teil im Element markieren)
            if (open && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) && ImGui.IsMouseHoveringRect(start, new Vector2(start.X + w, end.Y)))
            {
                hoveredGroup = id;
                hoveredGroupFrame = ImGui.GetFrameCount();
            }

            return;
        }

        if (open)
        {
            GroupHeight[id] = MathF.Max(0f, end.Y - contentY);
            if (clipped)
            {
                ImGui.PopClipRect();
                // Nur die sichtbare Höhe belegen, damit alles darunter mitgleitet
                end = new Vector2(end.X, contentY + (end.Y - contentY) * reveal);
                ImGui.SetCursorScreenPos(end);
            }

            ImGui.Unindent(12f * S);
            var h = ImGui.GetFrameHeight() + 6f * S;
            ImGui.GetWindowDrawList().AddRectFilled(new Vector2(start.X, start.Y + h + 2f * S), new Vector2(start.X + 3f * S, end.Y),
                                                    Theme.U32(Theme.Alpha(Theme.Accent, 0.35f)), 2f * S);
        }

        // Innerste Gruppe unter der Maus gewinnt (sie endet zuerst)
        var frame = ImGui.GetFrameCount();
        if (hoveredGroupFrame != frame && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) &&
            ImGui.IsMouseHoveringRect(start, new Vector2(start.X + w, MathF.Max(end.Y, start.Y + ImGui.GetFrameHeight()))))
        {
            hoveredGroup = id;
            hoveredGroupFrame = frame;
        }

        ImGui.Dummy(new Vector2(0, 2f * S));
    }

    // ------------------------------------------------------------------ Seitenleiste (Symbole links statt Akkordeons)

    /// <summary>Eine Gruppe als Eintrag der Seitenleiste.</summary>
    public sealed record SideItem(string Id, FontAwesomeIcon Icon, string Title, string? Summary, Action? Reset, string? ResetHint);

    private static List<SideItem>? sideItems;
    private static string sideKey = "";
    private static readonly Dictionary<string, string> SideSelected = new();

    /// <summary>Ab hier werden oberste Gruppen (<see cref="BeginGroup"/>, <see cref="BeginCardGroup"/>) zu Seiten einer Seitenleiste.</summary>
    public static void BeginSidebar(string key)
    {
        sideKey = key;
        sideItems = new List<SideItem>();
    }

    /// <summary>Beendet <see cref="BeginSidebar"/> und gibt die Einträge dieses Bilds zurück (für die Symbole im nächsten Bild).</summary>
    public static List<SideItem> EndSidebar()
    {
        var items = sideItems ?? new List<SideItem>();
        sideItems = null;
        if (items.Count > 0 && (!SideSelected.TryGetValue(sideKey, out var sel) || items.TrueForAll(i => i.Id != sel)))
            SideSelected[sideKey] = items[0].Id;
        return items;
    }

    /// <summary>Senkrechte Symbolleiste: ein Symbol je Seite, Klick wählt die Seite.</summary>
    public static void DrawSidebarIcons(string key, IReadOnlyList<SideItem> items, float size)
    {
        SideSelected.TryGetValue(key, out var sel);
        var dl = ImGui.GetWindowDrawList();
        foreach (var it in items)
        {
            var active = it.Id == sel;
            var pos = ImGui.GetCursorScreenPos();
            if (IconButton("##side" + it.Id, it.Icon, null, true, active, size)) SideSelected[key] = it.Id;
            if (ImGui.IsItemHovered())
            {
                Tooltip(Loc.T(it.Title) + (string.IsNullOrEmpty(it.Summary) ? "" : "\n" + Loc.T(it.Summary)));
                hoveredGroup = it.Id;
                hoveredGroupFrame = ImGui.GetFrameCount();
            }

            if (active)
                dl.AddRectFilled(new Vector2(pos.X, pos.Y + size * 0.22f), new Vector2(pos.X + 3f * S, pos.Y + size * 0.78f), Theme.U32(Theme.Accent), 2f * S);
            ImGui.Dummy(new Vector2(0, 2f * S));
        }
    }

    /// <summary>Kopf der gewählten Seite: Symbol, Titel, Kurzinfo und Zurücksetzen dieser Gruppe.</summary>
    private static void DrawSideHeader(string id, FontAwesomeIcon icon, string title, string? summary, Action? reset, string? resetHint)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetFrameHeight();
        Spacing.Icon(dl, new Vector2(pos.X + 9f * S, pos.Y + h / 2f), icon, Theme.U32(Theme.Accent));
        var x = pos.X + 18f * S + Spacing.Sm * S;
        var text = Loc.T(title);
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(Spacing.Snap(new Vector2(x, pos.Y + (h - ts.Y) / 2f)), Theme.U32(p.Text), text);
        var rb = reset != null ? h : 0f;
        var rightEdge = pos.X + w - (reset != null ? rb + 4f * S : 0f);
        if (!string.IsNullOrEmpty(summary))
        {
            var sx = x + ts.X + 10f * S;
            var room = rightEdge - 4f * S - sx;
            if (room > 30f * S)
            {
                var sum = Ellipsize(Loc.T(summary), room);
                var ss = ImGui.CalcTextSize(sum);
                dl.AddText(new Vector2(rightEdge - 4f * S - ss.X, pos.Y + (h - ss.Y) / 2f), Theme.U32(p.TextDim), sum);
            }
        }

        if (reset != null)
        {
            ImGui.SetCursorScreenPos(new Vector2(pos.X + w - rb, pos.Y));
            if (IconButton("##grpreset" + id, FontAwesomeIcon.Undo, Loc.T("Diesen Teil auf Standard zurücksetzen")))
                ImGui.OpenPopup("##grprc" + id);
            DrawGroupResetConfirm(id, title, reset, resetHint);
        }

        var lineY = pos.Y + h + 4f * S;
        dl.AddLine(new Vector2(pos.X, lineY), new Vector2(pos.X + w, lineY), Theme.U32(Theme.Alpha(p.Border, 0.8f)));
        ImGui.SetCursorScreenPos(new Vector2(pos.X, lineY + 6f * S));
    }

    /// <summary>Gruppe (<see cref="BeginGroup"/>-Id) unter der Maus im aktuellen oder letzten Bild, sonst null.</summary>
    public static string? GroupUnderMouse => ImGui.GetFrameCount() - hoveredGroupFrame <= 1 ? hoveredGroup : null;

    // ------------------------------------------------------------------ Karten und Zeilen (breitenabhängig)

    private static readonly Stack<(Vector2 Start, float Width)> Cards = new();
    private static float cardInnerWidth = -1f;
    private static float cardRight = -1f;
    private static float CardPad => 14f * S;

    /// <summary>Beginnt eine abgerundete Karte (Fläche) über die volle Breite. Nicht verschachteln.</summary>
    public static void BeginCard()
    {
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        Cards.Push((start, width));
        cardInnerWidth = width - CardPad * 2;
        cardRight = start.X + width - CardPad;
        ImGui.SetCursorScreenPos(start + new Vector2(CardPad, CardPad));
        ImGui.BeginGroup();
        ImGui.PushItemWidth(cardInnerWidth);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + cardInnerWidth);
    }

    public static void EndCard()
    {
        ImGui.PopTextWrapPos();
        ImGui.PopItemWidth();
        ImGui.EndGroup();
        var (start, width) = Cards.Pop();
        cardInnerWidth = -1f;
        cardRight = -1f;
        var bottom = ImGui.GetItemRectMax().Y + CardPad;
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSetCurrent(0);
        var p = Theme.P;
        dl.AddRectFilled(start, new Vector2(start.X + width, bottom), Theme.U32(p.Surface with { W = 0.75f }), 10f * S);
        dl.AddRect(start, new Vector2(start.X + width, bottom), Theme.U32(p.Border), 10f * S);
        dl.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(start.X, bottom));
        ImGui.Dummy(new Vector2(width, 10f * S));
    }

    /// <summary>Rechter Rand (Bildschirm-X) für Inhalte: Karteninnenrand oder Fensterinhalt.</summary>
    public static float RightEdge => cardRight > 0 ? cardRight : ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;

    /// <summary>Breite der Beschriftungsspalte, abhängig vom Platz (max. 190 px, höchstens 40 %).</summary>
    public static float LabelWidth
    {
        get
        {
            var inner = cardInnerWidth > 0 ? cardInnerWidth : ImGui.GetContentRegionAvail().X;
            return MathF.Min(190f * S, inner * 0.4f);
        }
    }

    /// <summary>
    /// Beschriftung links, danach steht der Cursor in der Wertespalte; Rückgabe = Breite für das Bedienelement.
    /// Braucht das Element mehr Platz (<paramref name="needed"/>), steht die Beschriftung allein in einer Zeile
    /// und das Element darunter über die volle Breite.
    /// </summary>
    public static float Row(string label, string? tooltip = null, float needed = 0f)
    {
        var leftScreen = ImGui.GetCursorScreenPos().X;
        var inner = RightEdge - leftScreen;
        var labelW = LabelWidth;
        var text = Visible(label);
        // Zu wenig Platz oder Beschriftung länger als ihre Spalte: Beschriftung allein in eine Zeile
        var narrow = inner < 300f * S || ImGui.CalcTextSize(text).X > labelW - 8f * S;

        if (narrow || needed > inner - labelW)
        {
            ImGui.TextUnformatted(text);
            if (tooltip != null && ImGui.IsItemHovered()) Tooltip(tooltip);
            return inner;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);
        if (tooltip != null && ImGui.IsItemHovered()) Tooltip(tooltip);
        // Bildschirmposition statt SameLine(x): SameLine(x) rechnet innerhalb von Gruppen (Karten) den Gruppenversatz
        // noch einmal dazu, dadurch rutschten Bedienelemente über den rechten Rand.
        SameLineAt(leftScreen + labelW);
        return inner - labelW;
    }

    /// <summary>In derselben Zeile an einer Bildschirm-X-Position weitermachen.</summary>
    public static void SameLineAt(float screenX)
    {
        ImGui.SameLine(0, 0);
        ImGui.SetCursorScreenPos(new Vector2(screenX, ImGui.GetCursorScreenPos().Y));
    }

    /// <summary>In derselben Zeile mit festem Abstand zum rechten Rand (Karte bzw. Fensterinhalt) weitermachen.</summary>
    public static void SameLineAtRight(float fromRight)
    {
        ImGui.SameLine(0, 0);
        ImGui.SetCursorScreenPos(new Vector2(RightEdge - fromRight, ImGui.GetCursorScreenPos().Y));
    }

    private static string FormatValue(string format, float v)
    {
        // ImGui-Format wie "%.1f px" oder "%.0f %%" in .NET umsetzen
        var i = format.IndexOf('%');
        while (i >= 0 && i + 1 < format.Length && format[i + 1] == '%') i = format.IndexOf('%', i + 2);
        if (i < 0) return format.Replace("%%", "%");
        var j = i + 1;
        var decimals = 0;
        if (j < format.Length && format[j] == '.')
        {
            j++;
            var start = j;
            while (j < format.Length && char.IsDigit(format[j])) j++;
            int.TryParse(format[start..j], out decimals);
        }

        if (j < format.Length && (format[j] == 'f' || format[j] == 'd')) j++;
        var num = v.ToString("F" + decimals, Loc.Culture);
        return (format[..i] + num + format[j..]).Replace("%%", "%");
    }

    /// <summary>Eigener Schieberegler: sichtbare Spur mit Füllung, runder Griff, Wert separat rechts daneben.</summary>
    public static bool SliderBare(string id, ref float value, float min, float max, string format, float width)
    {
        var p = Theme.P;
        var io = ImGui.GetIO();
        var h = ImGui.GetFrameHeight();
        var valueW = MathF.Min(78f * S, width * 0.35f);
        var gap = 10f * S;
        var trackW = MathF.Max(40f * S, width - valueW - gap);
        var knobR = 7.5f * S;
        var pos = ImGui.GetCursorScreenPos();
        var changed = false;

        ImGui.InvisibleButton("##sl" + id, new Vector2(trackW, h));
        // Gamecontroller: markierter Regler, Steuerkreuz links/rechts verstellt in 2,5-%-Schritten (ganze Zahlen bei %.0f)
        var padSteps = Gamepad.AdjustSteps();
        if (padSteps != 0 && max > min)
        {
            var step = (max - min) * 0.025f;
            if (format.Contains("%.0f") && step < 1f) step = 1f;
            var nv = Math.Clamp(value + padSteps * step, min, max);
            if (format.Contains("%.0f")) nv = Math.Clamp(MathF.Round(nv), min, max);
            if (MathF.Abs(nv - value) > 1e-6f)
            {
                value = nv;
                changed = true;
            }
        }

        var hovered = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        var x0 = pos.X + knobR;
        var x1 = pos.X + trackW - knobR;
        if (active && x1 > x0)
        {
            var t = Math.Clamp((io.MousePos.X - x0) / (x1 - x0), 0f, 1f);
            var nv = min + t * (max - min);
            if (MathF.Abs(nv - value) > 1e-6f)
            {
                value = nv;
                changed = true;
            }
        }
        else if (hovered && io.KeyCtrl)
        {
            // Mausrad verstellt den Wert nur mit gedrückter Strg-Taste; sonst scrollt es die Seite (kein versehentliches Verstellen).
            try { ImGuiP.SetItemUsingMouseWheel(); }
            catch (Exception) { /* ältere ImGui-Bindung */ }
            if (io.MouseWheel != 0)
            {
                value = Math.Clamp(value + (max - min) * 0.02f * io.MouseWheel, min, max);
                changed = true;
            }
        }

        var frac = max > min ? Math.Clamp((value - min) / (max - min), 0f, 1f) : 0f;
        var anim = Animate(ImGui.GetID("##sl" + id), hovered || active);
        var dl = ImGui.GetWindowDrawList();
        var cy = pos.Y + h / 2f;
        var th = 5f * S;
        var knobX = x0 + frac * (x1 - x0);
        dl.AddRectFilled(new Vector2(pos.X, cy - th / 2f), new Vector2(pos.X + trackW, cy + th / 2f), Theme.U32(p.SurfaceActive), th / 2f);
        dl.AddRectFilled(new Vector2(pos.X, cy - th / 2f), new Vector2(knobX, cy + th / 2f), Theme.U32(Theme.Accent), th / 2f);
        if (anim > 0f)
            dl.AddCircleFilled(new Vector2(knobX, cy), knobR + 4f * S * anim, Theme.U32(Theme.Alpha(Theme.Accent, 0.18f * anim)), 24);
        dl.AddCircleFilled(new Vector2(knobX, cy + 1f * S), knobR, Theme.U32(new Vector4(0, 0, 0, 0.3f)), 24);
        dl.AddCircleFilled(new Vector2(knobX, cy), knobR, Theme.U32(new Vector4(0.97f, 0.97f, 0.98f, 1f)), 24);
        dl.AddCircle(new Vector2(knobX, cy), knobR, Theme.U32(Theme.Accent), 24, 2f * S);

        // Wertanzeige; Klick = exakte Eingabe
        ImGui.SameLine(0, gap);
        var vpos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("##val" + id, new Vector2(valueW, h)))
            ImGui.OpenPopup("##edit" + id);
        var vHover = ImGui.IsItemHovered();
        if (vHover) Tooltip("Klicken für exakte Eingabe");
        dl.AddRectFilled(vpos, vpos + new Vector2(valueW, h), Theme.U32(vHover ? p.SurfaceActive : p.SurfaceHover), 6f * S);
        var text = FormatValue(format, value);
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(vpos + new Vector2((valueW - ts.X) / 2f, (h - ts.Y) / 2f), Theme.U32(p.Text), text);

        using (var popup = ImRaii.Popup("##edit" + id))
        {
            if (popup.Success)
            {
                ImGui.SetNextItemWidth(120f * S);
                if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
                var v = value;
                if (ImGui.InputFloat("##in" + id, ref v, 0f, 0f, format.Replace(" %%", "").Replace("%%", "")))
                {
                    value = Math.Clamp(v, min, max);
                    changed = true;
                }

                if (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter))
                    ImGui.CloseCurrentPopup();
            }
        }

        return changed;
    }

    public static bool Slider(string label, ref float value, float min, float max, string format, string? tooltip = null)
    {
        var w = Row(label, tooltip, 160f * S);
        return SliderBare(label, ref value, min, max, format, w);
    }

    public static bool SliderPercent(string label, ref float value, float min, float max, string? tooltip = null)
    {
        var v = value * 100f;
        if (!Slider(label, ref v, min * 100f, max * 100f, "%.0f %%", tooltip)) return false;
        value = v / 100f;
        return true;
    }

    public static bool Combo(string label, ref int index, string[] items, string? tooltip = null)
    {
        var w = Row(label, tooltip, 140f * S);
        items = Loc.T(items);
        ImGui.SetNextItemWidth(ComboWidth(w));
        var changed = false;
        using var combo = ImRaii.Combo("##" + label, index >= 0 && index < items.Length ? items[index] : "");
        if (!combo.Success) return false;
        using var fade = Motion.PushFade(Motion.Appear("combo:" + label, 0.14f));
        for (var i = 0; i < items.Length; i++)
        {
            if (ImGui.Selectable(items[i], i == index))
            {
                index = i;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Breite für Auswahllisten: so breit wie nötig, höchstens der verfügbare Platz (max. 260 px).</summary>
    public static float ComboWidth(float available) => MathF.Max(80f * S, MathF.Min(available, 260f * S));

    private static float ChipWidth(string text) => ImGui.CalcTextSize(text).X + 24f * S;

    /// <summary>
    /// Fließlayout: setzt den Cursor für das nächste Element der Breite <paramref name="w"/>;
    /// passt es nicht mehr in die Zeile, geht es am linken Rand <paramref name="x0"/> weiter.
    /// </summary>
    private static void Flow(ref bool first, float x0, float right, float w, float h, float spacing)
    {
        if (first)
        {
            first = false;
            return;
        }

        ImGui.SameLine(0, spacing);
        var cur = ImGui.GetCursorScreenPos();
        if (cur.X + w > right + 0.5f)
        {
            ImGui.NewLine();
            var y = ImGui.GetCursorScreenPos().Y;
            ImGui.SetCursorScreenPos(new Vector2(x0, y - ImGui.GetStyle().ItemSpacing.Y + 6f * S));
        }
    }

    /// <summary>Segment-Auswahl (Chips), bricht sauber am linken Rand des Elements um.</summary>
    public static bool Segmented(string id, ref int index, string[] items)
    {
        var changed = false;
        items = Loc.T(items);
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var h = ImGui.GetFrameHeight();
        var x0 = ImGui.GetCursorScreenPos().X;
        var right = RightEdge;
        var first = true;
        for (var i = 0; i < items.Length; i++)
        {
            var size = new Vector2(ChipWidth(items[i]), h);
            Flow(ref first, x0, right, size.X, h, 6f * S);
            var cur = ImGui.GetCursorScreenPos();
            ImGui.PushID(id + i);
            if (ImGui.InvisibleButton("##seg", size))
            {
                index = i;
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            var gid = ImGui.GetID("##seg");
            var segClicked = ImGui.IsItemClicked(ImGuiMouseButton.Left);
            ImGui.PopID();
            var selected = i == index;
            var st = Motion.Toggle(gid, selected, 0.18f);
            var ht = Motion.Toggle(gid + 1, hovered, 0.12f);
            var bg = Theme.Mix(Theme.Mix(p.SurfaceHover, p.SurfaceActive, ht), Theme.Accent, st);
            dl.AddRectFilled(cur, cur + size, Theme.U32(bg), h / 2f);
            Motion.Ripple(dl, gid, segClicked, cur, cur + size, Theme.Accent, h / 2f);
            var ts = ImGui.CalcTextSize(items[i]);
            dl.AddText(cur + (size - ts) / 2f, Theme.U32(Theme.Mix(p.Text, Theme.OnAccent, st)), items[i]);
        }

        return changed;
    }

    /// <summary>Beschriftung + Chips. Passen die Chips nicht neben die Beschriftung, kommen sie in eigene Zeilen.</summary>
    public static bool Choice(string label, string id, ref int index, string[] items, string? tooltip = null)
    {
        var needed = 0f;
        items = Loc.T(items);
        foreach (var it in items) needed += ChipWidth(it) + 6f * S;
        Row(label, tooltip, needed - 6f * S);
        return Segmented(id, ref index, items);
    }

    public static bool ColorRow(string label, ref Vector4 color, string? tooltip = null, bool alpha = false)
    {
        Row(label, tooltip);
        var flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaPreviewHalf;
        if (!alpha) flags |= ImGuiColorEditFlags.NoAlpha;
        return ImGui.ColorEdit4("##" + label, ref color, flags);
    }

    /// <summary>
    /// Farbfelder mit Vorgaben plus eigener Farbe; bricht bei wenig Platz um. Gibt die gewählte Farbe zurück
    /// (bzw. Vector4.Zero bei „Zurücksetzen“, falls <paramref name="resetTooltip"/> gesetzt ist).
    /// </summary>
    public static bool SwatchRow(string label, string id, Vector4[] swatches, ref Vector4 color, Vector4 shown, bool alpha = false,
                                 string? resetTooltip = null, FontAwesomeIcon resetIcon = FontAwesomeIcon.Undo)
    {
        var h = ImGui.GetFrameHeight();
        var count = swatches.Length + 1 + (resetTooltip != null ? 1 : 0);
        Row(label, null, count * (h + 4f * S));
        var x0 = ImGui.GetCursorScreenPos().X;
        var right = RightEdge;
        var first = true;
        var changed = false;
        for (var i = 0; i < swatches.Length; i++)
        {
            Flow(ref first, x0, right, h, h, 4f * S);
            if (Swatch($"##{id}{i}", swatches[i], Near(shown, swatches[i])))
            {
                color = swatches[i] with { W = alpha ? color.W : 1f };
                changed = true;
            }
        }

        Flow(ref first, x0, right, h, h, 4f * S);
        var custom = shown;
        var flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaPreviewHalf;
        if (!alpha) flags |= ImGuiColorEditFlags.NoAlpha;
        if (ImGui.ColorEdit4($"##{id}custom", ref custom, flags))
        {
            color = alpha ? custom : custom with { W = 1f };
            changed = true;
        }

        if (ImGui.IsItemHovered()) Tooltip("Eigene Farbe");

        if (resetTooltip != null)
        {
            Flow(ref first, x0, right, h, h, 4f * S);
            if (IconButton($"##{id}reset", resetIcon, resetTooltip))
            {
                color = Vector4.Zero;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Farbfeld zum schnellen Auswählen einer Vorgabe.</summary>
    public static bool Swatch(string id, Vector4 color, bool selected)
    {
        var size = new Vector2(ImGui.GetFrameHeight());
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var gid = ImGui.GetID(id);
        var dl = ImGui.GetWindowDrawList();
        var c = pos + size / 2f;
        var r = size.X / 2f - 2f * S;
        var st = Motion.Toggle(gid, selected, 0.18f, Motion.OutBack);
        var ht = Motion.Toggle(gid + 1, ImGui.IsItemHovered(), 0.12f);
        var ring = MathF.Max(st, ht * 0.5f);
        if (ring > 0.01f)
            dl.AddCircle(c, r + 1.5f * S - (1f - MathF.Min(1f, MathF.Max(st, ht))) * 3f * S, Theme.U32(Theme.P.Text with { W = Math.Clamp(ring, 0f, 1f) }), 24, 2f * S);
        dl.AddCircleFilled(c, (r - 2f * S) * Motion.Press(gid, ImGui.IsItemActive(), 0.12f), Theme.U32(color with { W = 1f }), 24);
        Motion.RippleCircle(dl, gid, clicked, c, r, color with { W = 1f });
        return clicked;
    }

    /// <summary>Eintrag in der Seitenleiste.</summary>
    public static bool NavItem(FontAwesomeIcon icon, string label, bool selected)
    {
        var p = Theme.P;
        var width = ImGui.GetContentRegionAvail().X;
        var h = 36f * S;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##nav" + label, new Vector2(width, h));
        var hovered = ImGui.IsItemHovered();
        var gid = ImGui.GetID("##nav" + label);
        var t = Motion.Toggle(gid, selected, 0.2f);
        var ht = Motion.Toggle(gid + 1, hovered, 0.12f);
        var dl = ImGui.GetWindowDrawList();

        if (t > 0f || ht > 0f)
        {
            var bg = Theme.Mix(p.SurfaceHover with { W = ht }, Theme.Alpha(Theme.Accent, 0.16f), t);
            dl.AddRectFilled(pos, pos + new Vector2(width, h), Theme.U32(bg), 8f * S);
        }

        // Markierung links wächst von der Mitte aus
        if (t > 0f)
            dl.AddRectFilled(pos + new Vector2(0, h * (0.5f - 0.25f * t)), pos + new Vector2(3f * S, h * (0.5f + 0.25f * t)), Theme.U32(Theme.Alpha(Theme.Accent, t)), 2f * S);
        Motion.Ripple(dl, gid, clicked, pos, pos + new Vector2(width, h), Theme.Accent, 8f * S);

        var fg = Theme.Mix(p.TextDim, p.Text, MathF.Max(t, ht * 0.7f));
        // Symbol und Text rücken bei Hover/Auswahl leicht nach rechts
        var nudge = MathF.Round(2f * S * MathF.Max(ht, t));
        Spacing.Icon(dl, pos + new Vector2(14f * S + 9f * S + nudge, h / 2f), icon, Theme.U32(Theme.Mix(fg, Theme.Accent, t)));

        label = Ellipsize(Loc.T(label), width - 42f * S - Spacing.Sm * S - nudge);
        var ts = ImGui.CalcTextSize(label);
        dl.AddText(Spacing.Snap(pos + new Vector2(42f * S + nudge, (h - ts.Y) / 2f)), Theme.U32(fg), label);
        return clicked;
    }

    /// <summary>Flacher Symbol-Button (z. B. in der Kartenleiste).</summary>
    public static bool IconButton(string id, FontAwesomeIcon icon, string? tooltip = null, bool enabled = true, bool active = false, float? size = null)
    {
        var p = Theme.P;
        var sz = size ?? ImGui.GetFrameHeight();
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(sz)) && enabled;
        var hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        var held = ImGui.IsItemActive();
        var gid = ImGui.GetID(id);
        var dl = ImGui.GetWindowDrawList();
        var ht = Motion.Toggle(gid, enabled && (hovered || active), 0.12f);
        var at = Motion.Toggle(gid + 1, active, 0.15f);
        if (ht > 0.01f)
        {
            var bg = Theme.Mix(held ? p.SurfaceActive : p.SurfaceHover, Theme.Alpha(Theme.Accent, 0.25f), at);
            dl.AddRectFilled(pos, pos + new Vector2(sz), Theme.U32(bg with { W = bg.W * ht }), 7f * S);
        }

        Motion.Ripple(dl, gid, clicked, pos, pos + new Vector2(sz), Theme.Accent, 7f * S);
        var col = !enabled ? Theme.Alpha(p.TextDim, 0.45f) : Theme.Mix(Theme.Mix(Theme.Mix(p.TextDim, p.Text, 0.4f), p.Text, ht), Theme.Accent, at);
        Spacing.IconIn(dl, pos, pos + new Vector2(sz), icon, Theme.U32(col), Motion.Press(gid, held && enabled, 0.12f));

        if (hovered && tooltip != null) Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Symbol des Layout-Editors (überall gleich).</summary>
    public const FontAwesomeIcon EditorIcon = FontAwesomeIcon.LayerGroup;

    /// <summary>Knopf „Layout-Editor öffnen“: Symbol in der Editor-Farbe auf getöntem Grund.</summary>
    public static bool EditorButton(string id, string? tooltip = null, float? size = null)
    {
        var sz = size ?? ImGui.GetFrameHeight();
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(sz));
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var gid = ImGui.GetID(id);
        var ht = Motion.Toggle(gid, hovered, 0.12f);
        var e = Theme.EditorColor;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(sz), Theme.U32(Theme.Alpha(e, held ? 0.40f : 0.18f + 0.12f * ht)), 7f * S);
        dl.AddRect(pos, pos + new Vector2(sz), Theme.U32(Theme.Alpha(e, 0.55f + 0.35f * ht)), 7f * S, ImDrawFlags.None, 1f * S);
        Motion.Ripple(dl, gid, clicked, pos, pos + new Vector2(sz), e, 7f * S);
        Spacing.IconIn(dl, pos, pos + new Vector2(sz), EditorIcon, Theme.U32(e), Motion.Press(gid, held, 0.12f));

        if (hovered && tooltip != null) Tooltip(tooltip);
        return clicked;
    }

    /// <summary>Gefüllter Akzent-Button.</summary>
    public static bool AccentButton(string label, Vector2? size = null)
    {
        var acc = Theme.Accent;
        var text = Loc.T(label);
        var gid = ImGui.GetID(text);
        // Aufhellen bei Hover gleitet (Wert aus dem letzten Bild, der Knopf kennt seinen Hover erst danach)
        var lit = Theme.Mix(acc, new Vector4(1), 0.15f * Motion.Peek(gid));
        ImGui.PushStyleColor(ImGuiCol.Button, lit);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, lit);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.Mix(acc, new Vector4(0, 0, 0, 1), 0.15f));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
        var r = Button(text, size);
        ImGui.PopStyleColor(4);
        Motion.To(gid, ImGui.IsItemHovered() ? 1f : 0f, 0.12f);
        Motion.Ripple(ImGui.GetWindowDrawList(), gid, r, ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), new Vector4(1f), ImGui.GetStyle().FrameRounding);
        return r;
    }
    /// <summary>Schema- und Akzentfarbwahl (gemeinsam für Simplify und Immersify). In einer Karte verwenden.</summary>
    public static bool ThemePicker(ref UiThemePreset preset, ref Vector4 accent)
    {
        var changed = false;
        // Mit gemeinsamer Palette gelten Schema und Akzent für Simplify und Immersify
        var cur = ColorPalette.Ready ? ColorPalette.Base : preset;
        var p = (int)cur;
        if (Choice("Schema", "uitheme", ref p, Theme.PresetNames))
        {
            preset = (UiThemePreset)p;
            if (ColorPalette.Ready) ColorPalette.SetBase(preset);
            changed = true;
        }

        var acc = ColorPalette.Ready ? (ColorPalette.IsOverridden(ColorPalette.Accent) ? ColorPalette.Get(ColorPalette.Accent) : Vector4.Zero) : accent;
        if (SwatchRow("Akzentfarbe", "acc", Theme.AccentSwatches, ref acc, Theme.Accent, resetTooltip: "Farbe des Schemas verwenden"))
        {
            accent = acc;
            if (ColorPalette.Ready)
            {
                if (acc.W > 0) ColorPalette.Set(ColorPalette.Accent, acc);
                else ColorPalette.ResetSlot(ColorPalette.Accent);
            }

            changed = true;
        }

        if (ColorPalette.Ready)
            Hint("Schema, Akzent und alle Palettenfarben gelten für Simplify und Immersify. Die ganze Palette bearbeitest du im Layout-Editor unter „Farben“.");
        return changed;
    }

    /// <summary>
    /// Farboption mit Palettenplatz oder eigener Farbe. <paramref name="slot"/> = Id des Platzes (null = eigene Farbe),
    /// <paramref name="custom"/> = eigene Farbe (bei Palettenplatz zählt davon nur die Deckkraft, wenn <paramref name="alpha"/>).
    /// Die anzuzeigende Farbe liefert <see cref="ColorPalette.Resolve"/>.
    /// </summary>
    public static bool ColorSlotRow(string label, ref string? slot, ref Vector4 custom, string? tooltip = null, bool alpha = false)
    {
        Row(label, tooltip);
        return ColorSlotButton(label, ref slot, ref custom, alpha);
    }

    /// <summary>Nur der Knopf von <see cref="ColorSlotRow"/> (Farbfeld + Name, öffnet die Auswahl).</summary>
    public static bool ColorSlotButton(string id, ref string? slot, ref Vector4 custom, bool alpha = false)
    {
        var p = Theme.P;
        var changed = false;
        var shown = ColorPalette.Resolve(slot, custom);
        var cur = slot;
        var name = !string.IsNullOrEmpty(cur) && ColorPalette.Slots.Any(x => x.Id == cur) ? Loc.T(ColorPalette.LabelOf(cur!)) : Loc.T("Eigene Farbe");
        var h = ImGui.GetFrameHeight();
        var pos = ImGui.GetCursorScreenPos();
        var w = MathF.Min(MathF.Max(120f * S, ImGui.CalcTextSize(name).X + h + 26f * S), MathF.Max(80f * S, RightEdge - pos.X));
        ImGui.PushID(id);
        if (ImGui.InvisibleButton("##cs", new Vector2(w, h))) ImGui.OpenPopup("##cspop");
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(w, h), U(hovered ? p.SurfaceHover : p.Surface), 7f * S);
        var c = pos + new Vector2(h / 2f + 2f * S, h / 2f);
        dl.AddCircleFilled(c, h / 2f - 5f * S, U(shown with { W = MathF.Max(shown.W, 0.35f) }), 24);
        dl.AddCircle(c, h / 2f - 5f * S, U(p.Border), 24, 1f * S);
        dl.AddText(pos + new Vector2(h + 6f * S, (h - ImGui.GetTextLineHeight()) / 2f), U(p.Text), Ellipsize(name, w - h - 14f * S));

        ImGui.SetNextWindowSizeConstraints(new Vector2(260f * S, 0), new Vector2(320f * S, 600f * S));
        if (ImGui.BeginPopup("##cspop"))
        {
            ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
            ImGui.TextUnformatted(Loc.T("Palette (gilt für Simplify und Immersify)"));
            ImGui.PopStyleColor();
            var first = true;
            var x0 = ImGui.GetCursorScreenPos().X;
            foreach (var sl in ColorPalette.Slots)
            {
                if (!first) ImGui.SameLine(0, 4f * S);
                if (!first && ImGui.GetCursorScreenPos().X + h > x0 + 260f * S) ImGui.NewLine();
                first = false;
                var col = ColorPalette.Get(sl.Id);
                if (Swatch("##sl" + sl.Id, col, slot == sl.Id))
                {
                    slot = sl.Id;
                    changed = true;
                }

                if (ImGui.IsItemHovered()) Tooltip(sl.Label);
            }

            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
            ImGui.TextUnformatted(Loc.T("Eigene Farbe"));
            ImGui.PopStyleColor();
            var flags = ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.PickerHueBar;
            if (!alpha) flags |= ImGuiColorEditFlags.NoAlpha;
            var edit = string.IsNullOrEmpty(slot) ? custom : shown;
            ImGui.SetNextItemWidth(240f * S);
            if (ImGui.ColorPicker4("##cspick", ref edit, flags))
            {
                // Eigene Farbe gewählt: vom Palettenplatz lösen
                custom = edit;
                slot = null;
                changed = true;
            }

            if (!string.IsNullOrEmpty(slot) && alpha)
            {
                var a = custom.W * 100f;
                ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                ImGui.TextUnformatted(Loc.T("Deckkraft"));
                ImGui.PopStyleColor();
                if (SliderBare("csalpha", ref a, 0f, 100f, "%.0f %%", 240f * S))
                {
                    custom = custom with { W = Math.Clamp(a / 100f, 0f, 1f) };
                    changed = true;
                }
            }

            ImGui.EndPopup();
        }

        ImGui.PopID();
        return changed;
    }

    private static uint U(Vector4 v) => Theme.U32(v);

    public static bool Near(Vector4 a, Vector4 b)
        => Vector3.DistanceSquared(new Vector3(a.X, a.Y, a.Z), new Vector3(b.X, b.Y, b.Z)) < 0.001f;

    /// <summary>Text auf <paramref name="maxWidth"/> kürzen (mit „…“).</summary>
    public static string Ellipsize(string text, float maxWidth)
    {
        if (maxWidth <= 0 || ImGui.CalcTextSize(text).X <= maxWidth) return text;
        for (var n = text.Length - 1; n > 0; n--)
        {
            var t = text[..n].TrimEnd() + "…";
            if (ImGui.CalcTextSize(t).X <= maxWidth) return t;
        }

        return "…";
    }

    /// <summary>
    /// Plakette für Beschriftungen über Karten (Koordinaten, Gebiets- und Ortsnamen): abgerundet,
    /// halbtransparenter Fenstergrund, dünner Akzentrand, leichter Schatten. Gibt die Größe zurück.
    /// </summary>
    public static Vector2 Plate(ImDrawListPtr dl, Vector2 center, string text, float alpha = 1f, bool highlight = false,
                                Vector4? textColor = null, float maxWidth = 0f, bool dim = false)
    {
        var pad = new Vector2(10f, 4f) * S;
        if (maxWidth > 0) text = Ellipsize(text, maxWidth - pad.X * 2);
        var ts = ImGui.CalcTextSize(text);
        var size = ts + pad * 2;
        var min = center - size / 2f;
        var max = min + size;
        var r = MathF.Min(size.Y / 2f, 7f * S);
        var p = Theme.P;
        dl.AddRectFilled(min + new Vector2(0, 2f * S), max + new Vector2(0, 2f * S), Theme.U32(new Vector4(0, 0, 0, 0.25f * alpha)), r);
        dl.AddRectFilled(min, max, Theme.U32(p.WindowBg with { W = (highlight ? 0.92f : 0.8f) * alpha }), r);
        dl.AddRect(min, max, Theme.U32(Theme.Accent with { W = (highlight ? 1f : dim ? 0.3f : 0.55f) * alpha }), r, ImDrawFlags.None,
                   (highlight ? 2f : 1.2f) * S);
        var col = textColor ?? (dim ? p.TextDim : p.Text);
        dl.AddText(min + pad, Theme.U32(col with { W = col.W * alpha }), text);
        return size;
    }

    /// <summary>Höhe einer Plakette.</summary>
    public static float PlateHeight => ImGui.GetTextLineHeight() + 8f * S;

    /// <summary>
    /// Kleiner Größen-Knopf („1,2×“); Klick öffnet einen Regler mit Zurücksetzen. Faktor 1 = Standard (gedämpft dargestellt).
    /// </summary>
    public static bool ScaleChip(string id, ref float factor, float min = 0.5f, float max = 2.5f, string? tooltip = null)
    {
        var p = Theme.P;
        var h = ImGui.GetFrameHeight();
        // Alte Werte mit zwei Nachkommastellen genauso runden wie das Wertfeld im Fenster
        var text = (MathF.Round(factor * 10f) / 10f).ToString("0.0", Loc.Culture) + "×";
        var w = MathF.Max(ImGui.CalcTextSize("0,0×").X, ImGui.CalcTextSize(text).X) + 14f * S;
        var pos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton("##sc" + id, new Vector2(w, h)))
            ImGui.OpenPopup("##scp" + id);
        var hovered = ImGui.IsItemHovered();
        if (hovered && tooltip != null) Tooltip(tooltip);
        var custom = MathF.Abs(factor - 1f) > 0.01f;
        var dl = ImGui.GetWindowDrawList();
        var bg = custom ? Theme.Alpha(Theme.Accent, hovered ? 0.35f : 0.22f) : hovered ? p.SurfaceActive : p.SurfaceHover;
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(bg), 6f * S);
        var ts = ImGui.CalcTextSize(text);
        dl.AddText(pos + (new Vector2(w, h) - ts) / 2f, Theme.U32(custom ? p.Text : p.TextDim), text);

        var changed = false;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12f, 10f) * S))
        using (var popup = ImRaii.Popup("##scp" + id))
        {
            if (popup.Success)
            {
                ImGui.TextUnformatted(Loc.T("Größe dieses Symbols"));
                var v = factor;
                if (SliderBare("scs" + id, ref v, min, max, "%.1f×", 240f * S))
                {
                    // Auf 0,1 runden: Knopf und Wertfeld zeigen eine Nachkommastelle, sonst wirkt z. B. 2,05 einmal wie 2,0 und einmal wie 2,1
                    factor = MathF.Round(v * 10f) / 10f;
                    changed = true;
                }

                if (SharedUi.Widgets.Button(Loc.T("Zurücksetzen (1,0×)") + "##screset"))
                {
                    factor = 1f;
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>Breite eines <see cref="ScaleChip"/>.</summary>
    public static float ScaleChipWidth => ImGui.CalcTextSize("0,0×").X + 14f * S;
}
