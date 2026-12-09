using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;
using AgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Menus;

/// <summary>Ein Eintrag einer Personenliste (Freunde, Mitglieder …).</summary>
public sealed class Person
{
    public ulong ContentId;
    public string Name = "";
    public ushort HomeWorld;
    public ushort CurrentWorld;
    public byte Job;
    public ushort Location;
    public string Tag = "";
    public bool Online;
    public string Extra = "";
}

/// <summary>
/// Personenliste (Soziales): Suche, „Nur online“, Zeilen mit Jobsymbol, Welt, Gebiet; Rechtsklick = eigenes Menü (Einladen,
/// Namen kopieren). Daten aus den InfoProxys des Spiels (beim Öffnen neu angefragt).
/// </summary>
public abstract unsafe class PeoplePage : MenuPage
{
    private string search = "";
    private Person? popup;
    private long nextRead;
    private List<Person> people = new();
    private bool onlineOnly;

    public override bool Collection => false;
    public override Vector2 DefaultSize => new(560, 520);
    public override string Query { get => search; set => search = value; }

    protected abstract IEnumerable<Person> Read();
    /// <summary>Daten beim Spiel anfragen (beim Öffnen).</summary>
    protected virtual void Request() { }
    protected virtual string EmptyText => "Niemand in der Liste.";
    protected virtual bool CanInvite => true;
    /// <summary>Online-Status zeigen (Punkt, Filter „Online“).</summary>
    protected virtual bool ShowStatus => true;
    /// <summary>Kopfbereich über der Liste (z. B. Infos zur Freien Gesellschaft); gibt true zurück, wenn etwas gezeichnet wurde.</summary>
    protected virtual void DrawHeader(float s) { }

    public override void OnOpen()
    {
        nextRead = 0;
        try
        {
            Plugin.Framework.RunOnTick(Request);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"[Simplify] {Id}: Anfrage fehlgeschlagen");
        }
    }

    private List<Person> People
    {
        get
        {
            if (Environment.TickCount64 < nextRead) return people;
            nextRead = Environment.TickCount64 + 1000;
            try
            {
                people = Read().Where(p => p.Name.Length > 0).OrderByDescending(p => p.Online)
                               .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, $"[Simplify] {Id}: Liste nicht lesbar");
                people = new List<Person>();
            }

            return people;
        }
    }

    private bool Match(Person p, string q) =>
        q.Length == 0 || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || World(p.HomeWorld).Contains(q, StringComparison.OrdinalIgnoreCase)
        || p.Tag.Contains(q, StringComparison.OrdinalIgnoreCase);

    public override PageSummary? Summary()
    {
        var list = People;
        if (!ShowStatus) return list.Count == 0 ? null : new PageSummary(list.Count.ToString(), Loc.T(Title), null, null);
        var on = list.Count(p => p.Online);
        return new PageSummary($"{on}", Loc.T("online"), list.Count == 0 ? null : (float)on / list.Count, $"{on} / {list.Count}");
    }

    public override int? CountMatches()
    {
        var q = search.Trim();
        return People.Count(p => Match(p, q));
    }

    public override void Draw(Vector2 size, float s, bool editor)
    {
        var start = ImGui.GetCursorScreenPos();
        var pad = Spacing.Lg * s;
        var fh = ImGui.GetFrameHeight();
        var barY = start.Y + Spacing.Md * s;
        var right = start.X + size.X - pad;
        var list = People;
        var online = list.Count(p => p.Online);

        // Werkzeugzeile: links Anzahl + Chips, rechts Suche
        var searchW = MathF.Min(220f * s, MathF.Max(120f * s, size.X * 0.32f));
        ImGui.SetCursorScreenPos(new Vector2(right - searchW, barY));
        ImGui.SetNextItemWidth(searchW);
        SharedUi.Widgets.InputHint("##search" + Id, Loc.T("Suchen …"), ref search, 64);
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, barY));
        if (ShowStatus)
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(Spacing.Sm * s, 0)))
        {
            if (Chip(string.Format(Loc.T("Alle ({0})"), list.Count), !onlineOnly, s) && !editor) onlineOnly = false;
            ImGui.SameLine();
            if (Chip(string.Format(Loc.T("Online ({0})"), online), onlineOnly, s) && !editor) onlineOnly = true;
        }

        var top = barY + fh + Spacing.Sm * s;
        ImGui.SetCursorScreenPos(new Vector2(start.X, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(pad, Spacing.Sm * s)))
        using (var child = ImRaii.Child("##body" + Id, new Vector2(size.X, start.Y + size.Y - top), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (!child.Success) return;
            DrawHeader(s);
            var q = search.Trim();
            var shown = list.Where(p => (!onlineOnly || !ShowStatus || p.Online) && Match(p, q)).ToList();
            if (shown.Count == 0)
            {
                Empty(q.Length > 0 ? "Keine Treffer." : EmptyText, s);
                return;
            }

            DrawRows(shown, s, editor);
            DrawPopup();
        }
    }

    private void DrawRows(List<Person> list, float s, bool editor)
    {
        var lineH = ImGui.GetTextLineHeight();
        var rowH = MathF.Max(40f * s, lineH * 2f + 12f * s);
        var w = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos();
        var winTop = ImGui.GetWindowPos().Y;
        var winBottom = winTop + ImGui.GetWindowSize().Y;
        var dl = ImGui.GetWindowDrawList();
        for (var i = 0; i < list.Count; i++)
        {
            var p = list[i];
            var pos = new Vector2(origin.X, origin.Y + i * (rowH + 2f * s));
            if (pos.Y + rowH < winTop || pos.Y > winBottom) continue;
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton($"##p{Id}{i}", new Vector2(w, rowH));
            var hovered = ImGui.IsItemHovered() && !editor;
            if (hovered)
            {
                dl.AddRectFilled(pos, pos + new Vector2(w, rowH), Theme.U32(P.SurfaceHover), 8f * s);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    popup = p;
                    ImGui.OpenPopup("##pctx" + Id);
                }
            }

            var iconS = rowH - 12f * s;
            var ia = Spacing.Snap(pos + new Vector2(Spacing.Sm * s, 6f * s));
            if (p.Job != 0)
            {
                var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(62100u + p.Job));
                dl.AddImage(wrap.Handle, ia, ia + new Vector2(iconS), Vector2.Zero, Vector2.One, p.Online ? 0xFFFFFFFFu : 0x70FFFFFFu);
            }
            else Spacing.Icon(dl, ia + new Vector2(iconS / 2f), FontAwesomeIcon.User, Theme.U32(P.TextDim), s * 0.9f);

            // Online-Punkt
            var dot = ia + new Vector2(iconS - 3f * s, iconS - 3f * s);
            if (ShowStatus) dl.AddCircleFilled(dot, 4.5f * s, Theme.U32(p.Online ? new Vector4(0.35f, 0.85f, 0.45f, 1f) : P.TextDim));

            var tx = ia.X + iconS + Spacing.Md * s;
            var rx = pos.X + w - Spacing.Sm * s;
            var name = p.Name + (p.Tag.Length > 0 ? $" «{p.Tag}»" : "");
            dl.AddText(new Vector2(tx, pos.Y + 5f * s), Theme.U32(p.Online ? P.Text : P.TextDim), Widgets.Ellipsize(name, rx - tx));
            var sub = new List<string>();
            var home = World(p.HomeWorld);
            if (home.Length > 0) sub.Add(home);
            if (p.Online && p.CurrentWorld != 0 && p.CurrentWorld != p.HomeWorld && World(p.CurrentWorld) is { Length: > 0 } cw) sub.Add("→ " + cw);
            if (p.Online && Zone(p.Location) is { Length: > 0 } z) sub.Add(z);
            if (p.Extra.Length > 0) sub.Add(p.Extra);
            if (!p.Online && ShowStatus) sub.Add(Loc.T("offline"));
            dl.AddText(new Vector2(tx, pos.Y + 5f * s + lineH), Theme.U32(P.TextDim), Widgets.Ellipsize(string.Join(" · ", sub), rx - tx));
            if (hovered) Widgets.Tooltip(Loc.T("Rechtsklick: mehr"));
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(w, list.Count * (rowH + 2f * s)));
    }

    private void DrawPopup()
    {
        using var pop = ImRaii.Popup("##pctx" + Id);
        if (!pop.Success || popup is not { } p) return;
        ImGui.TextDisabled(p.Name);
        ImGui.Separator();
        if (CanInvite && p.Online && p.ContentId != 0 && ImGui.Selectable(Loc.T("In die Gruppe einladen")))
        {
            var cid = p.ContentId;
            var name = p.Name;
            var world = p.HomeWorld;
            Plugin.Framework.RunOnTick(() =>
            {
                var inv = InfoProxyPartyInvite.Instance();
                if (inv != null) inv->InviteToParty(cid, name, world);
            });
        }

        if (ImGui.Selectable(Loc.T("Namen kopieren")))
            ImGui.SetClipboardText(p.HomeWorld != 0 ? $"{p.Name}@{World(p.HomeWorld)}" : p.Name);
        if (ImGui.Selectable(Loc.T("Original-Fenster öffnen"))) MenusUi.OpenOriginal(this);
    }

    // ---------------------------------------------------------------- Daten

    private static readonly Dictionary<ushort, string> Worlds = new();
    private static readonly Dictionary<ushort, string> Zones = new();

    internal static string World(ushort id)
    {
        if (id == 0) return "";
        if (Worlds.TryGetValue(id, out var n)) return n;
        n = Plugin.DataManager.GetExcelSheet<World>().TryGetRow(id, out var w) ? NoteData.T(w.Name) : "";
        Worlds[id] = n;
        return n;
    }

    internal static string Zone(ushort id)
    {
        if (id == 0) return "";
        if (Zones.TryGetValue(id, out var n)) return n;
        n = NoteData.Zone(id);
        Zones[id] = n;
        return n;
    }

    /// <summary>Einträge einer Spiel-Personenliste (InfoProxyCommonList).</summary>
    internal static IEnumerable<Person> FromCommon(InfoProxyCommonList* list)
    {
        var result = new List<Person>();
        if (list == null) return result;
        foreach (ref readonly var c in list->CharDataSpan)
        {
            result.Add(new Person
            {
                ContentId = c.ContentId, Name = c.NameString, HomeWorld = c.HomeWorld, CurrentWorld = c.CurrentWorld, Job = c.Job,
                Location = c.Location, Tag = c.FCTagString, Online = c.State != 0 && (c.Location != 0 || c.CurrentWorld != 0),
            });
        }

        return result;
    }

    internal static InfoProxyCommonList* Common(InfoProxyId id)
    {
        var m = InfoModule.Instance();
        return m == null ? null : (InfoProxyCommonList*)m->GetInfoProxyById(id);
    }
}

/// <summary>Freunde (Original: FriendList).</summary>
public sealed unsafe class FriendsPage : PeoplePage
{
    public override string Id => "simplify.friends";
    public override string Title => "Freunde";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.UserFriends;
    public override string Info => "Freundesliste mit Online-Status, Welt und Gebiet; Rechtsklick lädt ein";
    public override AgentId[] Agents => new[] { AgentId.Friendlist };
    public override string[] Addons => new[] { "FriendList" };
    protected override string EmptyText => "Keine Freunde in der Liste (oder die Liste wird noch geladen).";
    protected override IEnumerable<Person> Read() => FromCommon(Common(InfoProxyId.FriendList));
    protected override void Request()
    {
        var p = Common(InfoProxyId.FriendList);
        if (p != null) p->RequestData();
    }
}

/// <summary>Freie Gesellschaft: Kopf mit Name, Leitung, Mitgliederzahl; darunter die Mitglieder (Original: FreeCompany).</summary>
public sealed unsafe class FreeCompanyPage : PeoplePage
{
    public override string Id => "simplify.freecompany";
    public override string Title => "Freie Gesellschaft";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Shield;
    public override string Info => "Freie Gesellschaft mit Mitgliederliste; weitere Funktionen (Truhe, Aktionen) im Original";
    public override AgentId[] Agents => new[] { AgentId.FreeCompany };
    public override string[] Addons => new[] { "FreeCompany", "FreeCompanyMember", "FreeCompanyStatus", "FreeCompanyProfile" };
    protected override string EmptyText => "Keine Mitglieder geladen. Die Liste füllt sich, sobald das Spiel sie liefert.";

    private static InfoProxyFreeCompany* Fc => (InfoProxyFreeCompany*)(InfoModule.Instance() is var m && m != null ? m->GetInfoProxyById(InfoProxyId.FreeCompany) : null);

    protected override IEnumerable<Person> Read() => FromCommon(Common(InfoProxyId.FreeCompanyMember));

    protected override void Request()
    {
        var fc = Fc;
        if (fc != null) fc->InfoProxyInterface.RequestData();
        var m = Common(InfoProxyId.FreeCompanyMember);
        if (m != null) m->RequestData();
    }

    protected override void DrawHeader(float s)
    {
        var fc = Fc;
        if (fc == null || fc->Id == 0)
        {
            Empty("Du bist in keiner Freien Gesellschaft.", s);
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var lineH = ImGui.GetTextLineHeight();
        var h = lineH * 2f + Spacing.Md * 2f * s;
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(P.Surface, 0.7f)), 10f * s);
        dl.AddRect(pos, pos + new Vector2(w, h), Theme.U32(P.Border), 10f * s);
        var x = pos.X + Spacing.Md * s;
        dl.AddText(new Vector2(x, pos.Y + Spacing.Md * s), Theme.U32(P.Text), Widgets.Ellipsize(fc->NameString, w - 2f * Spacing.Md * s));
        var sub = string.Join(" · ", new[]
        {
            World(fc->HomeWorldId),
            string.Format(Loc.T("Leitung: {0}"), fc->MasterString),
            string.Format(Loc.T("{0} von {1} online"), fc->OnlineMembers, fc->TotalMembers),
            string.Format(Loc.T("Rang {0}"), fc->Rank),
        }.Where(t => t.Length > 0));
        dl.AddText(new Vector2(x, pos.Y + Spacing.Md * s + lineH), Theme.U32(P.TextDim), Widgets.Ellipsize(sub, w - 2f * Spacing.Md * s));
        ImGui.Dummy(new Vector2(w, h));
        Spacing.Gap(Spacing.Md);
    }
}

/// <summary>Schwarze Liste (nur Namen; Original: BlackList).</summary>
public sealed unsafe class BlacklistPage : PeoplePage
{
    public override string Id => "simplify.blacklist";
    public override string Title => "Schwarze Liste";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.UserSlash;
    public override string Info => "Blockierte Spieler; Hinzufügen und Entfernen im Original";
    public override AgentId[] Agents => new[] { AgentId.Blacklist };
    public override string[] Addons => new[] { "BlackList" };
    protected override string EmptyText => "Niemand blockiert.";
    protected override bool CanInvite => false;
    protected override bool ShowStatus => false;

    protected override IEnumerable<Person> Read()
    {
        var list = new List<Person>();
        var b = InfoProxyBlacklist.Instance();
        if (b == null) return list;
        var n = Math.Min(b->BlockedCharactersCount, b->BlockedCharacters.Length);
        for (var i = 0; i < n; i++)
        {
            var c = b->BlockedCharacters[i];
            var name = c.Name.ToString() ?? "";
            if (name.Length > 0) list.Add(new Person { Name = name, ContentId = c.Id, Online = true });
        }

        return list;
    }

    protected override void Request()
    {
        var b = InfoProxyBlacklist.Instance();
        if (b != null) b->RequestData();
    }
}

/// <summary>Kontaktkreise und Welten-Kontaktkreise (Namen; Mitglieder im Original). Original: LinkShell, CrossWorldLinkshell.</summary>
public sealed unsafe class LinkshellsPage : PeoplePage
{
    public override string Id => "simplify.linkshells";
    public override string Title => "Kontaktkreise";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Link;
    public override string Info => "Kontaktkreise und Welten-Kontaktkreise; Mitglieder und Verwaltung im Original";
    public override AgentId[] Agents => new[] { AgentId.Linkshell };
    public override string[] Addons => new[] { "LinkShell" };
    protected override string EmptyText => "Kein Kontaktkreis.";
    protected override bool CanInvite => false;
    protected override bool ShowStatus => false;

    protected override IEnumerable<Person> Read()
    {
        var list = new List<Person>();
        var ls = InfoProxyLinkshell.Instance();
        if (ls != null)
        {
            for (var i = 0u; i < 8; i++)
            {
                var e = ls->GetLinkshellInfo(i);
                if (e == null || e->Id == 0) continue;
                var name = ls->GetLinkshellName(e->Id).ToString() ?? "";
                if (name.Length > 0) list.Add(new Person { Name = name, Extra = $"{Loc.T("Kontaktkreis")} {i + 1}", Online = true });
            }
        }

        var cw = InfoProxyCrossWorldLinkshell.Instance();
        if (cw != null)
        {
            for (var i = 0u; i < 8; i++)
            {
                var n = cw->GetCrossworldLinkshellName(i);
                var name = n == null ? "" : n->ToString();
                if (name.Length > 0) list.Add(new Person { Name = name, Extra = $"{Loc.T("Welten-Kontaktkreis")} {i + 1}", Online = true });
            }
        }

        return list;
    }

    protected override void Request()
    {
        var ls = InfoProxyLinkshell.Instance();
        if (ls != null) ls->RequestData();
    }
}
