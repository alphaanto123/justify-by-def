using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace Simplify.Hud.Game.Chat;

/// <summary>Eine Chatzeile im Simplify-Chat.</summary>
public sealed class ChatEntry
{
    public long Id;
    public DateTime Time;
    public XivChatType Type;
    public ChatGroup Group;
    public string Sender = "";
    public string Text = "";
    /// <summary>Spieler hinter dem Absender (für „Flüstern“), sonst null.</summary>
    public string? PlayerName;
    public string? PlayerWorld;

    // Zwischenspeicher fürs Umbrechen (ChatWindow)
    internal float LayoutWidth = -1f;
    internal float LayoutPx = -1f;
    internal bool LayoutTag;
    internal bool LayoutTime;
    internal float Height;
    internal List<(int Line, float X, string Text, int Kind)>? Runs;
}

/// <summary>
/// Sammelt alle Chatnachrichten (IChatGui) für den Simplify-Chat. Beim ersten Öffnen werden die zuletzt im Spiel
/// gespeicherten Zeilen aus dem Log übernommen, damit der Verlauf nach dem Laden des Plugins nicht leer ist.
/// </summary>
public static unsafe class ChatLog
{
    public static readonly List<ChatEntry> Entries = new();
    private static long nextId;
    private static bool subscribed;
    private static bool backfilled;

    /// <summary>Wird bei jeder neuen Zeile erhöht (für „ungelesen“ und Ausblenden bei Untätigkeit).</summary>
    public static long Version { get; private set; }
    public static DateTime LastMessage { get; private set; } = DateTime.Now;

    private static ChatSettings C => Plugin.Configuration.GameUi.Chat;

    public static void Init()
    {
        if (subscribed) return;
        Plugin.Chat.ChatMessageUnhandled += OnMessage;
        subscribed = true;
    }

    public static void Dispose()
    {
        if (subscribed) Plugin.Chat.ChatMessageUnhandled -= OnMessage;
        subscribed = false;
        Entries.Clear();
        backfilled = false;
    }

    private static void OnMessage(IChatMessage m)
    {
        try
        {
            Add(m.LogKind, m.Sender, m.Message, DateTime.Now);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Chatnachricht nicht übernommen");
        }
    }

    /// <summary>Einmal die gespeicherten Zeilen des Spiels übernehmen (nur eingeloggt, im Framework-Thread).</summary>
    public static void Backfill()
    {
        if (backfilled || Plugin.ObjectTable.LocalPlayer == null) return;
        backfilled = true;
        try
        {
            var log = RaptureLogModule.Instance();
            if (log == null) return;
            var count = (int)log->GetLogMessageCount();
            var from = Math.Max(0, count - 300);
            var old = new List<ChatEntry>();
            for (var i = from; i < count; i++)
            {
                byte[] sender = Array.Empty<byte>(), message = Array.Empty<byte>();
                ushort kind = 0;
                EntityRelationKind src = default, dst = default;
                var ts = 0;
                if (!log->GetLogMessageDetail(i, out sender, out message, out kind, out src, out dst, out ts)) continue;
                var e = Make((XivChatType)(kind & 0x7F), SeString.Parse(sender), SeString.Parse(message),
                             ts > 0 ? DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime : DateTime.Now);
                if (e != null) old.Add(e);
            }

            // Ältere Zeilen vor die schon gesammelten
            Entries.InsertRange(0, old);
            Version++;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Chatverlauf des Spiels nicht lesbar");
        }
    }

    public static void Add(XivChatType type, SeString sender, SeString message, DateTime time)
    {
        var e = Make(type, sender, message, time);
        if (e == null) return;
        Entries.Add(e);
        var max = Math.Clamp(C.MaxMessages, 100, 5000);
        if (Entries.Count > max) Entries.RemoveRange(0, Entries.Count - max);
        Version++;
        LastMessage = DateTime.Now;
    }

    private static ChatEntry? Make(XivChatType type, SeString sender, SeString message, DateTime time)
    {
        var text = Clean(message.TextValue);
        if (text.Length == 0) return null;
        var e = new ChatEntry
        {
            Id = ++nextId,
            Time = time,
            Type = type,
            Group = GroupOf(type),
            Sender = Clean(sender.TextValue),
            Text = text,
        };
        if (sender.Payloads.OfType<PlayerPayload>().FirstOrDefault() is { } p)
        {
            e.PlayerName = p.PlayerName;
            try { e.PlayerWorld = p.World.ValueNullable?.Name.ExtractText(); }
            catch (Exception) { e.PlayerWorld = null; }
        }
        else if (e.Sender.Length > 0 && e.Group is not (ChatGroup.System or ChatGroup.Error or ChatGroup.Npc or ChatGroup.Battle or ChatGroup.Progress or ChatGroup.Echo))
            e.PlayerName = e.Sender;

        return e;
    }

    /// <summary>Spielinterne Sonderzeichen (Privatbereich, z. B. Gruppennummern, Welt-Symbol) entfernen, Zeilenumbrüche glätten.</summary>
    private static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch == '') { sb.Append('»'); continue; } // Auto-Übersetzung Anfang
            if (ch == '') { sb.Append('«'); continue; } // Auto-Übersetzung Ende
            if (ch is >= '' and <= '') continue;
            if (ch is '\r' or '\n' or '\t') { sb.Append(' '); continue; }
            if (char.IsControl(ch)) continue;
            sb.Append(ch);
        }

        return sb.ToString().Trim();
    }

    public static ChatGroup GroupOf(XivChatType t) => t switch
    {
        XivChatType.Say or XivChatType.GmSay => ChatGroup.Say,
        XivChatType.Shout or XivChatType.GmShout => ChatGroup.Shout,
        XivChatType.Yell or XivChatType.GmYell => ChatGroup.Yell,
        XivChatType.TellIncoming or XivChatType.TellOutgoing or XivChatType.GmTell => ChatGroup.Tell,
        XivChatType.Party or XivChatType.CrossParty or XivChatType.GmParty => ChatGroup.Party,
        XivChatType.Alliance => ChatGroup.Alliance,
        XivChatType.FreeCompany or XivChatType.GmFreeCompany or XivChatType.FreeCompanyAnnouncement or XivChatType.FreeCompanyLoginLogout => ChatGroup.FreeCompany,
        >= XivChatType.Ls1 and <= XivChatType.Ls8 => ChatGroup.Linkshell,
        >= XivChatType.GmLinkshell1 and <= XivChatType.GmLinkshell8 => ChatGroup.Linkshell,
        XivChatType.CrossLinkShell1 or (>= XivChatType.CrossLinkShell2 and <= XivChatType.CrossLinkShell8) => ChatGroup.CrossLinkshell,
        XivChatType.NoviceNetwork or XivChatType.GmNoviceNetwork or XivChatType.NoviceNetworkSystem => ChatGroup.Novice,
        XivChatType.PvPTeam or XivChatType.PvpTeamAnnouncement or XivChatType.PvpTeamLoginLogout => ChatGroup.PvpTeam,
        XivChatType.CustomEmote or XivChatType.StandardEmote => ChatGroup.Emote,
        XivChatType.Echo => ChatGroup.Echo,
        XivChatType.SystemError or XivChatType.ErrorMessage => ChatGroup.Error,
        XivChatType.GatheringSystemMessage or XivChatType.Gathering or XivChatType.Crafting or XivChatType.Progress
            or XivChatType.LootNotice or XivChatType.LootRoll => ChatGroup.Progress,
        XivChatType.NPCDialogue or XivChatType.NPCDialogueAnnouncements => ChatGroup.Npc,
        >= XivChatType.Damage and <= XivChatType.LoseDebuff => ChatGroup.Battle,
        _ => ChatGroup.System,
    };

    /// <summary>Kurzes Kanalkürzel für die Zeile.</summary>
    public static string Tag(XivChatType t) => t switch
    {
        XivChatType.Party or XivChatType.CrossParty => Loc("Gr"),
        XivChatType.Alliance => Loc("A"),
        XivChatType.FreeCompany => Loc("FG"),
        >= XivChatType.Ls1 and <= XivChatType.Ls8 => "LS" + ((int)t - (int)XivChatType.Ls1 + 1),
        XivChatType.CrossLinkShell1 => "CWLS1",
        >= XivChatType.CrossLinkShell2 and <= XivChatType.CrossLinkShell8 => "CWLS" + ((int)t - (int)XivChatType.CrossLinkShell2 + 2),
        XivChatType.NoviceNetwork => "N",
        XivChatType.PvPTeam => "PvP",
        XivChatType.Shout => Loc("R"),
        XivChatType.Yell => Loc("Y"),
        _ => "",
    };

    private static string Loc(string s) => SharedUi.Loc.T(s);

    /// <summary>Beispielzeilen für den Layout-Editor („Beispieldaten anzeigen“).</summary>
    public static readonly List<ChatEntry> Sample = new()
    {
        new() { Id = -1, Time = DateTime.Today.AddHours(20).AddMinutes(14), Type = XivChatType.SystemMessage, Group = ChatGroup.System, Text = "Willkommen in Eorzea!" },
        new() { Id = -2, Time = DateTime.Today.AddHours(20).AddMinutes(15), Type = XivChatType.Say, Group = ChatGroup.Say, Sender = "Mira Sonnfels", Text = "Hat jemand Lust auf eine Runde Prüfungen?" },
        new() { Id = -3, Time = DateTime.Today.AddHours(20).AddMinutes(15), Type = XivChatType.Party, Group = ChatGroup.Party, Sender = "Taro Kaze", Text = "Bin dabei, ich tanke." },
        new() { Id = -4, Time = DateTime.Today.AddHours(20).AddMinutes(16), Type = XivChatType.FreeCompany, Group = ChatGroup.FreeCompany, Sender = "Ysolde Faerin", Text = "Heute Abend Gesellschaftstreffen im Haus, 21 Uhr :)" },
        new() { Id = -5, Time = DateTime.Today.AddHours(20).AddMinutes(16), Type = XivChatType.TellIncoming, Group = ChatGroup.Tell, Sender = "Rhalgr Stein", Text = "Danke für die Hilfe vorhin!" },
        new() { Id = -6, Time = DateTime.Today.AddHours(20).AddMinutes(17), Type = XivChatType.Ls1, Group = ChatGroup.Linkshell, Sender = "Nanamo", Text = "Jagdmarke A gesichtet in Thanalan (x21 y17)." },
        new() { Id = -7, Time = DateTime.Today.AddHours(20).AddMinutes(17), Type = XivChatType.LootNotice, Group = ChatGroup.Progress, Text = "Du hast 3 Ätherische Splitter erhalten." },
        new() { Id = -8, Time = DateTime.Today.AddHours(20).AddMinutes(18), Type = XivChatType.ErrorMessage, Group = ChatGroup.Error, Text = "Ziel ist außer Reichweite." },
    };
}
