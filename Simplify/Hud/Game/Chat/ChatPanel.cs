using System;
using System.Collections.Generic;
using System.Linq;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Simplify.Hud.Game.Chat;

/// <summary>Gruppen im Panel des Simplify-Chats (Layout-Editor), jede mit eigenem Zurücksetzen.</summary>
public static class ChatPanel
{
    private static Configuration Cfg => Plugin.Configuration;

    public static readonly (ChatGroup Group, string Label)[] GroupNames =
    {
        (ChatGroup.Say, "Sagen"), (ChatGroup.Shout, "Rufen"), (ChatGroup.Yell, "Schreien"), (ChatGroup.Tell, "Flüstern"),
        (ChatGroup.Party, "Gruppe"), (ChatGroup.Alliance, "Allianz"), (ChatGroup.FreeCompany, "Freie Gesellschaft"),
        (ChatGroup.Linkshell, "Linkshells"), (ChatGroup.CrossLinkshell, "Weltenübergreifende Linkshells"), (ChatGroup.Novice, "Neulingsnetzwerk"),
        (ChatGroup.PvpTeam, "PvP-Team"), (ChatGroup.Emote, "Emotes"), (ChatGroup.Echo, "Echo"), (ChatGroup.System, "Systemmeldungen"),
        (ChatGroup.Error, "Fehlermeldungen"), (ChatGroup.Progress, "Beute, Sammeln, Herstellen"), (ChatGroup.Npc, "NPC-Dialoge"),
        (ChatGroup.Battle, "Kampf"),
    };

    public static List<PanelGroup> Groups(string id, ChatSettings c)
    {
        var def = new ChatSettings();
        Action Copy(params string[] names) => () => ConfigReset.Copy(c, def, names);
        return new List<PanelGroup>
        {
            new(id + ".content", FontAwesomeIcon.SlidersH, "Inhalt", () => DrawContent(c, id),
                Copy(nameof(c.Width), nameof(c.Height), nameof(c.LineSpacing), nameof(c.ShowTabs), nameof(c.ShowInput), nameof(c.ShowTime),
                     nameof(c.ShowChannelTag), nameof(c.MaxMessages)), Open: true),
            new(id + ".fade", FontAwesomeIcon.EyeSlash, "Nach Zeit ausblenden", () => DrawFade(c, id),
                Copy(nameof(c.FadeWhenIdle), nameof(c.FadeDelay), nameof(c.FadeOpacity), nameof(c.FadeOutDuration), nameof(c.FadeInDuration),
                     nameof(c.FadeSlide), nameof(c.FadeKeepInput), nameof(c.WakeOnMessage), nameof(c.WakeOnHover)),
                c.FadeWhenIdle ? $"{c.FadeDelay:0} s" : Loc.T("aus")),
            new(id + ".input", FontAwesomeIcon.Keyboard, "Eingabe", () => DrawInput(c, id),
                Copy(nameof(c.StrictActivation), nameof(c.KeepInputAfterSend)),
                c.StrictActivation ? Loc.T("nur Enter, / oder Klick") : Loc.T("wie im Spiel")),
            new(id + ".tabs", FontAwesomeIcon.FolderOpen, "Reiter und Kanäle", () => DrawTabs(c, id),
                () =>
                {
                    c.Tabs = ChatSettings.DefaultTabs();
                    c.ActiveTab = 0;
                }, c.Tabs.Count.ToString()),
            new(id + ".chcolors", FontAwesomeIcon.Tint, "Kanalfarben", () => DrawColors(c, id), () => c.Colors.Clear(),
                c.Colors.Count > 0 ? c.Colors.Count.ToString() : null),
            new(id + ".text", FontAwesomeIcon.Font, "Texte", () => DrawText(c, id), Copy(nameof(c.TextMessage), nameof(c.TextTabs))),
        };
    }

    private static bool Toggle(string label, string id, bool value, Action<bool> set, string? tip = null)
    {
        var v = value;
        if (!Widgets.Toggle($"{Loc.T(label)}##{id}", ref v, tip)) return false;
        set(v);
        return true;
    }

    private static bool Slider(string label, string id, float value, float min, float max, string fmt, Action<float> set)
    {
        var v = value;
        if (!Widgets.Slider($"{Loc.T(label)}##{id}", ref v, min, max, fmt)) return false;
        set(v);
        return true;
    }

    private static bool DrawContent(ChatSettings c, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= Slider("Breite", id + "w", c.Width, 240f, 1200f, "%.0f px", v => c.Width = v);
        ch |= Slider("Höhe des Verlaufs", id + "h", c.Height, 60f, 800f, "%.0f px", v => c.Height = v);
        ch |= Slider("Zeilenabstand", id + "ls", c.LineSpacing, 0f, 12f, "%.0f px", v => c.LineSpacing = v);
        ch |= Toggle("Reiter zeigen", id + "tb", c.ShowTabs, v => c.ShowTabs = v);
        ch |= Toggle("Eingabezeile zeigen", id + "in", c.ShowInput, v => c.ShowInput = v,
                     "Ohne Eingabezeile öffnen Enter und „/“ trotzdem die Eingabe, sie erscheint dann nicht. Besser anlassen.");
        ch |= Toggle("Uhrzeit", id + "tm", c.ShowTime, v => c.ShowTime = v);
        ch |= Toggle("Kanalkürzel", id + "tg", c.ShowChannelTag, v => c.ShowChannelTag = v, "Kurzes Kürzel vor dem Namen, z. B. [FG], [LS1], [Gr].");
        var max = (float)c.MaxMessages;
        if (Widgets.Slider($"{Loc.T("Gespeicherte Nachrichten")}##{id}mx", ref max, 100f, 5000f, "%.0f"))
        {
            c.MaxMessages = (int)MathF.Round(max / 100f) * 100;
            ch = true;
        }

        Widgets.EndCard();
        return ch;
    }

    private static bool DrawFade(ChatSettings c, string id)
    {
        var ch = false;
        Widgets.Hint("Ohne Aktivität blendet der Chat nach der eingestellten Zeit weich aus. Enter oder „/“ öffnen die Eingabe auch, wenn er unsichtbar ist.");
        Widgets.BeginCard();
        ch |= Toggle("Nach Zeit ausblenden", id + "fd", c.FadeWhenIdle, v => c.FadeWhenIdle = v);
        if (c.FadeWhenIdle)
        {
            ch |= Slider("Ausblenden nach", id + "fdd", c.FadeDelay, 2f, 300f, "%.0f s", v => c.FadeDelay = v);
            var op = c.FadeOpacity;
            if (Widgets.SliderPercent($"{Loc.T("Deckkraft ausgeblendet")}##{id}fdo", ref op, 0f, 0.9f,
                                      Loc.T("0 % = ganz unsichtbar, Klicks gehen dann ans Spiel.")))
            {
                c.FadeOpacity = op;
                ch = true;
            }

            ch |= Slider("Dauer Ausblenden", id + "fdo2", c.FadeOutDuration, 0.1f, 3f, "%.1f s", v => c.FadeOutDuration = v);
            ch |= Slider("Dauer Einblenden", id + "fdi", c.FadeInDuration, 0.05f, 1.5f, "%.2f s", v => c.FadeInDuration = v);
            ch |= Toggle("Beim Ausblenden nach unten gleiten", id + "fds", c.FadeSlide, v => c.FadeSlide = v);
            ch |= Toggle("Eingabezeile sichtbar lassen", id + "fdk", c.FadeKeepInput, v => c.FadeKeepInput = v,
                         "Nur Reiter und Verlauf blenden aus.");
            Widgets.Section("Wieder einblenden bei");
            ch |= Toggle("Neuer Nachricht", id + "wm", c.WakeOnMessage, v => c.WakeOnMessage = v,
                         "Nachrichten aus allen Kanälen holen den Chat zurück, auch aus Reitern, die gerade nicht offen sind.");
            ch |= Toggle("Maus über dem Chat", id + "wh", c.WakeOnHover, v => c.WakeOnHover = v);
            Widgets.Hint("Eine offene Eingabe (Enter, „/“) blendet ihn immer ein.");
        }

        Widgets.EndCard();
        return ch;
    }

    private static bool DrawInput(ChatSettings c, string id)
    {
        var ch = false;
        Widgets.Hint("Solange die Eingabe zu ist, gehen alle Tasten ans Spiel. Esc oder ein Klick daneben schließt sie wieder.");
        Widgets.BeginCard();
        ch |= Toggle("Eingabe nur mit Enter, / oder Klick", id + "strict", c.StrictActivation, v => c.StrictActivation = v,
                     "Die Eingabe öffnet sich nur mit Enter, „/“ oder einem Klick ins Feld. Drückt man eine andere Taste (auch eine nicht belegte), landet sie nie im Chat, selbst wenn das Spiel dafür sein Eingabefeld öffnen würde.");
        ch |= Toggle("Nach dem Senden weiterschreiben", id + "keep", c.KeepInputAfterSend, v => c.KeepInputAfterSend = v,
                     "Aus: Nach Enter ist die Eingabe zu und die Tasten steuern wieder das Spiel. An: Die Eingabe bleibt offen, bis du Esc drückst.");
        Widgets.EndCard();
        Widgets.Hint("Pfeil hoch/runter in der Eingabe holt frühere Nachrichten zurück. Rechtsklick auf eine Zeile: kopieren oder flüstern, Doppelklick: flüstern.");
        return ch;
    }

    private static int selectedTab;
    private static string newTabName = "";

    private static bool DrawTabs(ChatSettings c, string id)
    {
        var ch = false;
        if (c.Tabs.Count == 0) c.Tabs = ChatSettings.DefaultTabs();
        selectedTab = Math.Clamp(selectedTab, 0, c.Tabs.Count - 1);
        Widgets.Hint("Jeder Reiter zeigt die Kanäle, die hier an sind. Ein Kanal darf in mehreren Reitern stehen.");
        Widgets.BeginCard();
        var names = c.Tabs.Select(t => Loc.T(t.Name)).ToArray();
        var sel = selectedTab;
        if (Widgets.Combo($"{Loc.T("Reiter")}##{id}tsel", ref sel, names)) selectedTab = sel;
        var tab = c.Tabs[selectedTab];

        var name = tab.Name;
        var rw = Widgets.Row(Loc.T("Name"));
        ImGui.SetNextItemWidth(rw);
        if (ImGui.InputText($"##{id}tname", ref name, 32) && name.Trim().Length > 0)
        {
            tab.Name = name;
            ch = true;
        }

        ImGui.BeginDisabled(selectedTab == 0);
        if (Widgets.IconButton($"##{id}tleft", FontAwesomeIcon.ArrowLeft, Loc.T("Nach links")))
        {
            (c.Tabs[selectedTab - 1], c.Tabs[selectedTab]) = (c.Tabs[selectedTab], c.Tabs[selectedTab - 1]);
            selectedTab--;
            ch = true;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(selectedTab >= c.Tabs.Count - 1);
        if (Widgets.IconButton($"##{id}tright", FontAwesomeIcon.ArrowRight, Loc.T("Nach rechts")))
        {
            (c.Tabs[selectedTab + 1], c.Tabs[selectedTab]) = (c.Tabs[selectedTab], c.Tabs[selectedTab + 1]);
            selectedTab++;
            ch = true;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(c.Tabs.Count <= 1);
        if (Widgets.IconButton($"##{id}tdel", FontAwesomeIcon.TrashAlt, Loc.T("Reiter löschen")))
        {
            c.Tabs.RemoveAt(selectedTab);
            selectedTab = Math.Clamp(selectedTab, 0, c.Tabs.Count - 1);
            c.ActiveTab = Math.Clamp(c.ActiveTab, 0, c.Tabs.Count - 1);
            ch = true;
        }

        ImGui.EndDisabled();
        Widgets.EndCard();

        if (ch) return true;

        Widgets.Section("Kanäle im Reiter", Loc.T(tab.Name));
        Widgets.BeginCard();
        foreach (var (g, label) in GroupNames)
        {
            var on = tab.Groups.Contains(g);
            if (Widgets.Toggle($"{Loc.T(label)}##{id}g{(int)g}", ref on))
            {
                if (on) tab.Groups.Add(g);
                else tab.Groups.Remove(g);
                ch = true;
            }
        }

        Widgets.EndCard();

        Widgets.Section("Neuer Reiter");
        Widgets.BeginCard();
        var nw = Widgets.Row(Loc.T("Name"));
        ImGui.SetNextItemWidth(MathF.Max(60f * ImGuiHelpersScale, nw - 40f * ImGuiHelpersScale));
        SharedUi.Widgets.InputHint($"##{id}tnew", Loc.T("z. B. Handel"), ref newTabName, 32);
        ImGui.SameLine();
        ImGui.BeginDisabled(newTabName.Trim().Length == 0 || c.Tabs.Count >= 12);
        if (Widgets.IconButton($"##{id}tadd", FontAwesomeIcon.Plus, Loc.T("Reiter anlegen")))
        {
            c.Tabs.Add(new ChatTab { Name = newTabName.Trim(), Groups = new() { ChatGroup.Say, ChatGroup.Tell } });
            selectedTab = c.Tabs.Count - 1;
            newTabName = "";
            ch = true;
        }

        ImGui.EndDisabled();
        Widgets.EndCard();
        return ch;
    }

    private static float ImGuiHelpersScale => Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;

    private static bool DrawColors(ChatSettings c, string id)
    {
        var ch = false;
        Widgets.Hint("Farbe der Zeilen je Kanal. Ohne eigene Wahl gelten Farben ähnlich dem Spiel.");
        Widgets.BeginCard();
        foreach (var (g, label) in GroupNames)
        {
            c.Colors.TryGetValue(g, out var cc);
            string? slot = cc?.Slot;
            var col = c.ColorOf(g);
            if (Widgets.ColorSlotRow($"{Loc.T(label)}##{id}c{(int)g}", ref slot, ref col))
            {
                c.Colors[g] = new ChatColor { Slot = slot, Color = col };
                ch = true;
            }
        }

        Widgets.EndCard();
        return ch;
    }

    private static bool DrawText(ChatSettings c, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= TextRenderer.DrawSettings("Nachrichten", id + "tm", c.TextMessage, false);
        ch |= TextRenderer.DrawSettings("Reiter", id + "tt", c.TextTabs, false);
        Widgets.EndCard();
        return ch;
    }
}
