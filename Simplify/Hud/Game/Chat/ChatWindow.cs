using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Simplify.Hud.Game.Chat;

/// <summary>
/// Simplify-Chat (Element simplify.chat, Bereich HUD): Verlauf mit Reitern und Kanalfiltern, Eingabe mit Kanalwahl.
/// Ersetzt ChatLog/ChatLogPanel_0–3. Die Tastatur bekommt die Eingabe nur, wenn man sie öffnet (Enter, „/“, Klick).
/// </summary>
public sealed class ChatWindow : GameUiWindow
{
    public const string ElementId = "simplify.chat";
    public static readonly (string Id, string Label)[] Parts = { ("tabs", "Reiter"), ("log", "Verlauf"), ("input", "Eingabe") };

    public ChatWindow() : base(ElementId, "Chat")
    {
        ChatInput.Replacing = () => Cfg.Enabled && Settings.Mode == ElementMode.Simplify && Plugin.ObjectTable.LocalPlayer != null;
    }

    private static ChatSettings C => Ui.Chat;
    public override ElementSettings Settings => C;
    public override string[] NativeAddons { get; } = { "ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3" };
    protected override bool HasSample => true;
    protected override bool Interactive => true;
    protected override bool OwnPanel => true;

    public override void PreDraw()
    {
        base.PreDraw();
        // Eingabefeld muss per SetKeyboardFocusHere aktivierbar sein (NoNavFocus bleibt: kein Fokus beim Erscheinen)
        Flags &= ~ImGuiWindowFlags.NoNavInputs;
        // Ganz ausgeblendet: Klicks gehen ans Spiel (Maus darüber blendet trotzdem ein, das prüft ein Rechtecktest)
        if (hiddenNow && !LayoutMode.Active && ChatInput.RequestedText == null) Flags |= ImGuiWindowFlags.NoInputs;
    }

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(24f * S), MathF.Round(screen.Y - size.Y - 70f * S));

    // ---- Zustand ----
    private string input = "";
    private bool focusInput;
    /// <summary>
    /// Bilder, in denen die Eingabe noch aktiviert werden soll. SetKeyboardFocusHere wirkt erst ein Bild später; bis das Feld
    /// wirklich aktiv ist, wird die Anforderung wiederholt und der Fenster-Fokus nicht freigegeben (Fehler 0.1.160: Fokus
    /// sofort wieder weggenommen, Tippen kam nicht an).
    /// </summary>
    private int activateFrames;
    private int lastInputFrame = -1000;
    private bool placeCursor;
    private int historyPos = -1;
    private bool stick = true;
    private long seenVersion;
    private readonly Dictionary<int, long> seenId = new();
    private ChatEntry? menuEntry;
    private int menuTab = -1;
    private float prevScroll;
    private DateTime lastActive = DateTime.Now;
    private bool hiddenNow;
    private int prevTab = -1;

    private static float Sx => HudScale.S;

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var c = C;
        if (c.Tabs.Count == 0) c.Tabs = ChatSettings.DefaultTabs();
        c.ActiveTab = Math.Clamp(c.ActiveTab, 0, c.Tabs.Count - 1);
        if (!layout) ChatLog.Backfill();

        var look = Entry.Look;
        var pad = look.PadPx;
        var w = WidthPx(c.Width);
        var gap = Spacing.Sm * Sx;
        var fTabs = HudScale.Part("tabs");
        var fLog = HudScale.Part("log");
        var fIn = HudScale.Part("input");
        var tabsH = c.ShowTabs ? MathF.Round(26f * Sx * fTabs) : 0f;
        var inputH = c.ShowInput ? MathF.Round(28f * Sx * fIn) : 0f;
        var logH = MatchedHeightPx() is { } mh ? MathF.Max(40f * Sx, mh - tabsH - inputH - (c.ShowTabs ? gap : 0f) - (c.ShowInput ? gap : 0f))
            : MathF.Round(c.Height * Sx);
        var size = new Vector2(w + pad * 2f, tabsH + logH + inputH + (c.ShowTabs ? gap : 0f) + (c.ShowInput ? gap : 0f) + pad * 2f);

        // Nach Zeit ausblenden: Maus darüber, offene Eingabe oder neue Nachricht holen den Chat weich zurück
        var now = DateTime.Now;
        var hovered = !layout && ImGui.IsMouseHoveringRect(origin, origin + size, false);
        if ((hovered && c.WakeOnHover) || ChatInput.InputActive || focusInput || activateFrames > 0 || ChatInput.RequestedText != null || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId))
            lastActive = now;
        if (c.WakeOnMessage && ChatLog.LastMessage > lastActive) lastActive = ChatLog.LastMessage;
        var idle = c.FadeWhenIdle && !layout && (now - lastActive).TotalSeconds > c.FadeDelay;
        var shown = Motion.InOutCubic(Motion.To(ImGui.GetID("##chatshow"), idle ? 0f : 1f,
                                                MathF.Max(0.05f, idle ? c.FadeOutDuration : c.FadeInDuration)));
        var minA = Math.Clamp(c.FadeOpacity, 0f, 1f);
        var alpha = c.FadeWhenIdle ? minA + (1f - minA) * shown : 1f;
        var slide = c.FadeWhenIdle && c.FadeSlide ? MathF.Round((1f - shown) * 12f * Sx) : 0f;
        // Nie unbedienbar, solange die Eingabe offen ist oder gerade geöffnet wird
        hiddenNow = c.FadeWhenIdle && alpha < 0.02f && !c.FadeKeepInput && !ChatInput.InputActive && activateFrames == 0 && !focusInput &&
                    ChatInput.RequestedText == null;
        var fade = Motion.PushFade(alpha);
        var shift = new Vector2(0f, slide);

        look.Draw(dl, origin + shift, origin + size + shift);
        var inner = origin + new Vector2(pad) + shift;
        var y = inner.Y;
        var sample = Sample || (layout && ChatLog.Entries.Count == 0);
        var entries = sample ? ChatLog.Sample : ChatLog.Entries;

        if (c.ShowTabs)
        {
            using (ColorLevels.Part(Id, "tabs", new Vector2(inner.X, y), new Vector2(inner.X + w, y + tabsH), look.Opacity, 6f * Sx, ImDrawFlags.None, dl))
                DrawTabs(dl, new Vector2(inner.X, y), w, tabsH, fTabs, entries, layout);
            y += tabsH + gap;
        }

        var logMin = new Vector2(inner.X, y);
        var logMax = new Vector2(inner.X + w, y + logH);
        using (ColorLevels.Part(Id, "log", logMin, logMax, look.Opacity, 6f * Sx, ImDrawFlags.None, dl))
            DrawLog(dl, logMin, logMax, fLog, entries, layout, sample);
        y += logH;

        if (c.ShowInput)
        {
            y += gap;
            if (c.FadeKeepInput)
            {
                // Eingabezeile bleibt stehen und sichtbar
                fade.Dispose();
                y -= slide;
            }

            using (ColorLevels.Part(Id, "input", new Vector2(inner.X, y), new Vector2(inner.X + w, y + inputH), look.Opacity, 6f * Sx, ImDrawFlags.None, dl))
                DrawInput(dl, new Vector2(inner.X, y), w, inputH, fIn, layout);
        }
        else if (!layout)
            ChatInput.InputActive = false;

        fade.Dispose();
        if (!layout)
        {
            ChatInput.PollKeys();
            // Nach einem Klick auf Reiter oder Verlauf behält ImGui sonst den Fenster-Fokus: freigeben, damit nie das
            // Chatfenster die Tasten hält, solange die Eingabe zu ist
            if (!ChatInput.InputActive && !focusInput && activateFrames == 0 && ChatInput.RequestedText == null && !ImGui.IsAnyMouseDown() &&
                ImGui.GetFrameCount() - lastInputFrame > 10 &&
                ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))
                ImGuiP.FocusWindow(ImGuiWindowPtr.Null);
        }

        return size;
    }

    // ------------------------------------------------------------------ Schrift

    private static IDisposable? PushFont(TextStyle style, float autoPx, float factor, out TextStyle e, out float px)
    {
        e = style.Effective;
        px = (e.Size > 0 ? e.Size * Sx : autoPx) * factor;
        var h = TextRenderer.SizedHandle(e.Font, px);
        return h is { Available: true } ? h.Push() : null;
    }

    private static void AddText(ImDrawListPtr dl, Vector2 pos, string text, Vector4 color, TextStyle e)
    {
        pos = Spacing.Snap(pos);
        var fx = ColorPalette.Resolve(e.EffectColorSlot, e.EffectColor);
        var o = MathF.Max(1f, MathF.Round(Sx));
        if (e.Effect == TextEffect.Shadow)
            dl.AddText(pos + new Vector2(o), Theme.U32(fx), text);
        else if (e.Effect == TextEffect.Outline)
            for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                if (dx != 0 || dy != 0)
                    dl.AddText(pos + new Vector2(dx * o, dy * o), Theme.U32(fx), text);
        dl.AddText(pos, Theme.U32(color), text);
    }

    // ------------------------------------------------------------------ Reiter

    private void DrawTabs(ImDrawListPtr dl, Vector2 pos, float w, float h, float factor, List<ChatEntry> entries, bool layout)
    {
        var c = C;
        using var font = PushFont(c.TextTabs, 13f * Sx, factor, out var e, out _);
        var x = pos.X;
        var padX = Spacing.Md * Sx * factor;
        var r = 6f * Sx;
        for (var i = 0; i < c.Tabs.Count; i++)
        {
            var tab = c.Tabs[i];
            var label = Loc.T(tab.Name);
            var ink = TextRenderer.InkOfCurrent(label);
            var tw = MathF.Round(ink.Advance.X + padX * 2f);
            if (x + tw > pos.X + w) break;
            var min = new Vector2(x, pos.Y);
            var max = new Vector2(x + tw, pos.Y + h);
            var active = i == c.ActiveTab;
            var hover = !layout && ImGui.IsMouseHoveringRect(min, max);
            var tHover = Motion.Toggle(ImGui.GetID("##chtabh" + i), hover);
            var tAct = Motion.Toggle(ImGui.GetID("##chtaba" + i), active, 0.2f);
            var bg = Theme.Mix(Theme.P.Surface with { W = 0.35f * tHover }, Theme.Accent with { W = 0.28f }, tAct);
            if (bg.W > 0.01f) dl.AddRectFilled(min, max, Theme.U32(bg), r);
            if (tAct > 0.01f)
                dl.AddRectFilled(new Vector2(min.X + padX * 0.6f, max.Y - 2f * Sx), new Vector2(max.X - padX * 0.6f, max.Y), Theme.U32(Theme.Accent with { W = tAct }), Sx);
            var col = Theme.Mix(Theme.P.TextDim, ColorPalette.Resolve(e.ColorSlot, e.Color), MathF.Max(tAct, tHover));
            TextRenderer.AddTextAt(dl, new Vector2(min.X + tw / 2f, (min.Y + max.Y) / 2f), label, Theme.U32(col));

            // Ungelesen: Punkt oben rechts
            if (!active && Unread(i, entries))
                dl.AddCircleFilled(new Vector2(max.X - 4f * Sx, min.Y + 4f * Sx), 2.5f * Sx, Theme.U32(Theme.Accent));

            if (!layout)
            {
                ImGui.SetCursorScreenPos(min);
                var clicked = ImGui.InvisibleButton("##chtab" + i, max - min, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                var right = clicked && ImGui.IsMouseReleased(ImGuiMouseButton.Right);
                Motion.Ripple(dl, ImGui.GetID("##chtabr" + i), clicked, min, max, Theme.Accent, r);
                if (right)
                {
                    menuTab = i;
                    ImGui.OpenPopup("##chtabmenu");
                }
                else if (clicked)
                {
                    c.ActiveTab = i;
                    stick = true;
                    Plugin.Configuration.Save();
                }
            }

            x += tw + Spacing.Xs * Sx;
        }

        if (!layout) DrawTabMenu();
    }

    private bool Unread(int tab, List<ChatEntry> entries)
    {
        if (entries.Count == 0) return false;
        var groups = C.Tabs[tab].Groups;
        var seen = seenId.TryGetValue(tab, out var s) ? s : 0;
        if (seen == 0)
        {
            seenId[tab] = entries[^1].Id; // beim ersten Mal alles Vorhandene als gelesen
            return false;
        }

        for (var i = entries.Count - 1; i >= 0 && entries[i].Id > seen; i--)
            if (groups.Contains(entries[i].Group))
                return true;
        return false;
    }

    private void DrawTabMenu()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Spacing.Md, Spacing.Sm) * Sx);
        if (ImGui.BeginPopup("##chtabmenu"))
        {
            using (TextRenderer.PushUi())
            {
                if (menuTab >= 0 && menuTab < C.Tabs.Count) ImGui.TextDisabled(Loc.T(C.Tabs[menuTab].Name));
                if (ImGui.Selectable(Loc.T("Reiter und Kanäle einstellen …"))) LayoutHub.Configure(Id);
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar();
    }

    // ------------------------------------------------------------------ Verlauf

    private void DrawLog(ImDrawListPtr dl, Vector2 min, Vector2 max, float factor, List<ChatEntry> all, bool layout, bool sample)
    {
        var c = C;
        var tab = c.Tabs[c.ActiveTab];
        var list = new List<ChatEntry>();
        foreach (var e in all)
            if (tab.Groups.Contains(e.Group))
                list.Add(e);
        if (list.Count > 0) seenId[c.ActiveTab] = Math.Max(seenId.TryGetValue(c.ActiveTab, out var s) ? s : 0, list[^1].Id);

        var padX = Spacing.Sm * Sx;
        var w = max.X - min.X - padX * 2f - (layout ? 0f : 8f * Sx); // Platz für die Bildlaufleiste
        using var font = PushFont(c.TextMessage, 15f * Sx, factor, out var style, out var px);
        var lineH = ImGui.GetTextLineHeight();
        var spacing = c.LineSpacing * Sx * factor;
        float total = 0;
        foreach (var e in list)
        {
            Measure(e, w, px, lineH, spacing);
            total += e.Height;
        }

        if (list.Count == 0)
        {
            var t = Loc.T(sample ? "Noch keine Nachrichten." : "Noch keine Nachrichten in diesem Reiter.");
            TextRenderer.AddTextAt(dl, (min + max) / 2f, t, Theme.U32(Theme.P.TextDim));
            return;
        }

        if (layout)
        {
            // Im Layout-Editor ohne Bedienelemente: die neuesten Zeilen unten bündig
            dl.PushClipRect(min, max, true);
            var top = MathF.Min(min.Y + Spacing.Xs * Sx, max.Y - Spacing.Xs * Sx - total);
            DrawEntries(dl, list, new Vector2(min.X + padX, top), min.Y, max.Y, lineH, style);
            dl.PopClipRect();
            return;
        }

        ImGui.SetCursorScreenPos(min);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 6f * Sx);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, Theme.P.Border with { W = 0.6f * Motion.Fade });
        if (ImGui.BeginChild("##chatlog", max - min, false, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoNav))
        {
            var cdl = ImGui.GetWindowDrawList();
            var viewH = max.Y - min.Y;
            var vpad = Spacing.Xs * Sx;
            var offset = MathF.Max(vpad, viewH - total - vpad); // wenige Zeilen: unten bündig wie im Spiel
            var start = ImGui.GetCursorScreenPos();
            // Selbst nach oben gescrollt (Rad oder Leiste) = nicht mehr mitlaufen; ganz unten = wieder mitlaufen
            var sy = ImGui.GetScrollY();
            if (sy < prevScroll - 0.5f && prevTab == c.ActiveTab) stick = false;
            if (sy >= ImGui.GetScrollMaxY() - 4f * Sx) stick = true;
            prevScroll = sy;
            prevTab = c.ActiveTab;
            var hit = DrawEntries(cdl, list, new Vector2(start.X + padX, start.Y + offset), min.Y, max.Y, lineH, style);
            ImGui.Dummy(new Vector2(w, offset + total + vpad));
            if (stick) ImGui.SetScrollHereY(1f);

            if (hit != null && ImGui.IsWindowHovered())
            {
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    menuEntry = hit;
                    ImGui.OpenPopup("##chmsgmenu");
                }
                else if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && hit.PlayerName != null)
                    Whisper(hit);
            }

            DrawMessageMenu();
            ImGui.EndChild();
        }

        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);

        // Nach oben gescrollt und neue Nachrichten: Knopf „Neue Nachrichten“
        if (!stick && seenVersion != ChatLog.Version)
        {
            using var ui = TextRenderer.PushUi(0.9f);
            var label = Loc.T("Neue Nachrichten");
            var ts = ImGui.CalcTextSize(label);
            var bs = new Vector2(ts.X + 30f * Sx, ts.Y + 8f * Sx);
            var bmin = new Vector2(max.X - bs.X - Spacing.Sm * Sx, max.Y - bs.Y - Spacing.Sm * Sx);
            dl.AddRectFilled(bmin, bmin + bs, Theme.U32(Theme.Accent with { W = 0.9f }), bs.Y / 2f);
            Spacing.Icon(dl, new Vector2(bmin.X + 12f * Sx, bmin.Y + bs.Y / 2f), FontAwesomeIcon.ArrowDown, Theme.U32(Theme.OnAccent), 1f, ts.Y * 0.8f);
            TextRenderer.AddTextAt(dl, new Vector2(bmin.X + 22f * Sx, bmin.Y + bs.Y / 2f), label, Theme.U32(Theme.OnAccent), 0f);
            ImGui.SetCursorScreenPos(bmin);
            if (ImGui.InvisibleButton("##chnew", bs)) stick = true;
        }
        else if (stick)
            seenVersion = ChatLog.Version;
    }

    /// <summary>Umbruch einer Zeile berechnen (zwischengespeichert, solange Breite/Schrift gleich bleiben).</summary>
    private static void Measure(ChatEntry e, float width, float px, float lineH, float spacing)
    {
        var c = C;
        if (e.Runs != null && MathF.Abs(e.LayoutWidth - width) < 0.5f && MathF.Abs(e.LayoutPx - px) < 0.1f && e.LayoutTag == c.ShowChannelTag && e.LayoutTime == c.ShowTime)
            return;
        var tokens = new List<(string Text, int Kind)>();
        if (c.ShowTime) tokens.Add((e.Time.ToString("HH:mm") + " ", 0));
        var tag = c.ShowChannelTag ? ChatLog.Tag(e.Type) : "";
        if (tag.Length > 0) tokens.Add(("[" + tag + "] ", 1));
        if (e.Sender.Length > 0)
        {
            var name = e.Type switch
            {
                Dalamud.Game.Text.XivChatType.TellIncoming => e.Sender + " >> ",
                Dalamud.Game.Text.XivChatType.TellOutgoing => ">> " + e.Sender + ": ",
                _ => e.Sender + ": ",
            };
            tokens.Add((name, 2));
        }

        tokens.Add((e.Text, 3));

        var runs = new List<(int Line, float X, string Text, int Kind)>();
        var line = 0;
        var x = 0f;
        foreach (var (text, kind) in tokens)
        {
            var i = 0;
            while (i < text.Length)
            {
                // Wort samt folgender Leerzeichen
                var j = i;
                while (j < text.Length && text[j] != ' ') j++;
                while (j < text.Length && text[j] == ' ') j++;
                var word = text[i..j];
                var ww = ImGui.CalcTextSize(word.TrimEnd()).X;
                if (x > 0 && x + ww > width)
                {
                    line++;
                    x = 0;
                }

                if (ww > width)
                {
                    // Überlanges Wort zeichenweise umbrechen
                    var k = 0;
                    while (k < word.Length)
                    {
                        var n = 1;
                        while (k + n < word.Length && x + ImGui.CalcTextSize(word.Substring(k, n + 1)).X <= width) n++;
                        var piece = word.Substring(k, n);
                        Append(runs, line, x, piece, kind);
                        x += ImGui.CalcTextSize(piece).X;
                        k += n;
                        if (k < word.Length)
                        {
                            line++;
                            x = 0;
                        }
                    }
                }
                else
                {
                    Append(runs, line, x, word, kind);
                    x += ImGui.CalcTextSize(word).X;
                }

                i = j;
            }
        }

        e.Runs = runs;
        e.Height = (line + 1) * lineH + spacing;
        e.LayoutWidth = width;
        e.LayoutPx = px;
        e.LayoutTag = c.ShowChannelTag;
        e.LayoutTime = c.ShowTime;
    }

    private static void Append(List<(int Line, float X, string Text, int Kind)> runs, int line, float x, string text, int kind)
    {
        if (runs.Count > 0 && runs[^1].Line == line && runs[^1].Kind == kind)
        {
            var last = runs[^1];
            runs[^1] = (line, last.X, last.Text + text, kind);
            return;
        }

        runs.Add((line, x, text, kind));
    }

    /// <summary>Zeichnet die sichtbaren Zeilen; gibt die Zeile unter der Maus zurück.</summary>
    private static ChatEntry? DrawEntries(ImDrawListPtr dl, List<ChatEntry> list, Vector2 top, float clipMin, float clipMax, float lineH, TextStyle style)
    {
        var c = C;
        ChatEntry? hit = null;
        var mouse = ImGui.GetMousePos();
        var y = top.Y;
        var dim = Theme.P.TextDim;
        foreach (var e in list)
        {
            var h = e.Height;
            if (y + h >= clipMin && y <= clipMax && e.Runs != null)
            {
                var col = c.ColorOf(e.Group);
                if (mouse.Y >= y && mouse.Y < y + h && mouse.X >= top.X && mouse.X <= top.X + e.LayoutWidth)
                {
                    hit = e;
                    dl.AddRectFilled(new Vector2(top.X - 4f * Sx, y), new Vector2(top.X + e.LayoutWidth + 4f * Sx, y + h), Theme.U32(Theme.P.Surface with { W = 0.25f }), 3f * Sx);
                }

                foreach (var (line, x, text, kind) in e.Runs)
                {
                    var color = kind switch
                    {
                        0 => dim,
                        1 => Theme.Mix(col, dim, 0.35f),
                        2 => Theme.Mix(col, Vector4.One, 0.25f),
                        _ => col,
                    };
                    AddText(dl, new Vector2(top.X + x, y + line * lineH), text, color, style);
                }
            }

            y += h;
        }

        return hit;
    }

    private void DrawMessageMenu()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Spacing.Md, Spacing.Sm) * Sx);
        if (ImGui.BeginPopup("##chmsgmenu"))
        {
            using (TextRenderer.PushUi())
            {
                var e = menuEntry;
                if (e != null)
                {
                    if (ImGui.Selectable(Loc.T("Text kopieren"))) ImGui.SetClipboardText(e.Text);
                    if (e.PlayerName != null && ImGui.Selectable($"{Loc.T("Flüstern an")} {e.PlayerName}")) Whisper(e);
                }
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar();
    }

    private static void Whisper(ChatEntry e)
    {
        var target = e.PlayerWorld is { Length: > 0 } wld ? $"{e.PlayerName}@{wld}" : e.PlayerName;
        ChatInput.Open($"/t {target} ");
    }

    // ------------------------------------------------------------------ Eingabe

    private void DrawInput(ImDrawListPtr dl, Vector2 pos, float w, float h, float factor, bool layout)
    {
        var c = C;
        var (chanLabel, chanGroup) = ChatInput.CurrentChannel();
        chanLabel = Loc.T(chanLabel);
        using var font = PushFont(c.TextMessage, 15f * Sx, factor, out var style, out _);
        var r = 6f * Sx;
        var chanCol = c.ColorOf(chanGroup);

        // Kanal-Chip links
        var ink = TextRenderer.InkOfCurrent(chanLabel);
        var chipW = MathF.Round(ink.Advance.X + Spacing.Md * Sx * 2f + 10f * Sx);
        var cmin = pos;
        var cmax = new Vector2(pos.X + chipW, pos.Y + h);
        var chover = !layout && ImGui.IsMouseHoveringRect(cmin, cmax);
        var th = Motion.Toggle(ImGui.GetID("##chchanh"), chover);
        dl.AddRectFilled(cmin, cmax, Theme.U32(Theme.Mix(Theme.P.Surface with { W = 0.55f }, Theme.P.SurfaceHover with { W = 0.8f }, th)), r);
        dl.AddCircleFilled(new Vector2(cmin.X + Spacing.Md * Sx, (cmin.Y + cmax.Y) / 2f), 3f * Sx, Theme.U32(chanCol));
        TextRenderer.AddTextAt(dl, new Vector2(cmin.X + Spacing.Md * Sx + 8f * Sx, (cmin.Y + cmax.Y) / 2f), chanLabel, Theme.U32(chanCol), 0f);

        var fmin = new Vector2(cmax.X + Spacing.Xs * Sx, pos.Y);
        var fmax = new Vector2(pos.X + w, pos.Y + h);
        var active = ChatInput.InputActive;
        var ta = Motion.Toggle(ImGui.GetID("##chinpa"), active, 0.18f);
        dl.AddRectFilled(fmin, fmax, Theme.U32(Theme.P.Surface with { W = 0.45f + 0.35f * ta }), r);
        if (ta > 0.01f) dl.AddRect(fmin, fmax, Theme.U32(Theme.Accent with { W = 0.8f * ta }), r, ImDrawFlags.None, 1.2f * Sx);

        var hint = Loc.T(c.StrictActivation ? "Enter oder / zum Schreiben" : "Nachricht …");
        if (layout)
        {
            TextRenderer.AddTextAt(dl, new Vector2(fmin.X + Spacing.Md * Sx, (fmin.Y + fmax.Y) / 2f), hint, Theme.U32(Theme.P.TextDim), 0f);
            return;
        }

        ImGui.SetCursorScreenPos(cmin);
        var chanClicked = ImGui.InvisibleButton("##chchan", cmax - cmin);
        Motion.Ripple(dl, ImGui.GetID("##chchanr"), chanClicked, cmin, cmax, Theme.Accent, r);
        if (chanClicked) ImGui.OpenPopup("##chchanmenu");
        DrawChannelMenu();

        var req = ChatInput.TakeRequest();
        if (req != null)
        {
            input = req;
            focusInput = true;
            placeCursor = true;
            ChatDiag.Start(req);
            historyPos = -1;
        }

        var textH = ImGui.GetTextLineHeight();
        var padY = MathF.Max(0f, (h - textH) / 2f);
        ImGui.SetCursorScreenPos(new Vector2(fmin.X + Spacing.Sm * Sx, fmin.Y));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Spacing.Xs * Sx, padY));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.Text, ColorPalette.Resolve(style.ColorSlot, style.Color) with { W = Motion.Fade });
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, Theme.P.TextDim with { W = Motion.Fade });
        ImGui.SetNextItemWidth(fmax.X - fmin.X - Spacing.Sm * Sx * 2f);
        if (focusInput)
        {
            activateFrames = 15;
            focusInput = false;
        }

        if (activateFrames > 0 && !ChatInput.InputActive)
        {
            ImGuiP.FocusWindow(ImGuiP.GetCurrentWindow());
            ImGui.SetKeyboardFocusHere();
        }

        var enter = ImGui.InputTextWithHint("##simplifychat", hint, ref input, 500,
                                            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CallbackAlways | ImGuiInputTextFlags.CallbackHistory,
                                            InputCallback);
        ChatInput.InputActive = ImGui.IsItemActive();
        if (ChatInput.InputActive)
        {
            activateFrames = 0;
            lastInputFrame = ImGui.GetFrameCount();
        }
        else if (activateFrames > 0)
            activateFrames--;
        ChatDiag.Frame(activateFrames, ChatInput.InputActive, input);
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(2);

        if (enter)
        {
            if (input.Trim().Length > 0) ChatInput.Send(input);
            input = "";
            historyPos = -1;
            stick = true;
            if (c.KeepInputAfterSend) focusInput = true;
        }
        else if (!ChatInput.InputActive && !focusInput && activateFrames == 0 && input.Length > 0 && ImGui.IsItemDeactivated())
            input = ""; // Esc oder Klick daneben: Eingabe verwerfen wie im Spiel
    }

    private int InputCallback(ref ImGuiInputTextCallbackData data)
    {
        if (data.EventFlag == ImGuiInputTextFlags.CallbackAlways && placeCursor)
        {
            // Vorbelegter Text („/“, „/t Name “): Cursor ans Ende statt alles markiert
            data.CursorPos = data.BufTextLen;
            data.SelectionStart = data.SelectionEnd = data.CursorPos;
            placeCursor = false;
            return 0;
        }

        if (data.EventFlag != ImGuiInputTextFlags.CallbackHistory || ChatInput.History.Count == 0) return 0;
        var hist = ChatInput.History;
        if (data.EventKey == ImGuiKey.UpArrow)
            historyPos = historyPos < 0 ? hist.Count - 1 : Math.Max(0, historyPos - 1);
        else if (data.EventKey == ImGuiKey.DownArrow)
            historyPos = historyPos < 0 ? -1 : historyPos + 1 >= hist.Count ? -1 : historyPos + 1;
        var text = historyPos >= 0 ? hist[historyPos] : "";
        data.DeleteChars(0, data.BufTextLen);
        data.InsertChars(0, text);
        return 0;
    }

    private static void DrawChannelMenu()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Spacing.Md, Spacing.Sm) * Sx);
        if (ImGui.BeginPopup("##chchanmenu"))
        {
            using (TextRenderer.PushUi())
            {
                ImGui.TextDisabled(Loc.T("Kanal wechseln"));
                foreach (var (label, cmd, group) in ChatInput.Channels)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, C.ColorOf(group));
                    if (ImGui.Selectable($"{Loc.T(label)}##{cmd}")) ChatInput.Send(cmd);
                    ImGui.PopStyleColor();
                }

                ImGui.Separator();
                if (ImGui.Selectable(Loc.T("Antworten (letzte Flüsternachricht)"))) ChatInput.Open("/r ");
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar();
    }
}
