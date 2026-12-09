using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using AgentId = Dalamud.Game.Agent.AgentId;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace Simplify.Hud.Menus;

/// <summary>Reittiere (Original: Reittier-Sammlung).</summary>
public sealed unsafe class MountsPage : EntryPage
{
    public override string Id => "simplify.mounts";
    public override string Title => "Reittiere";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Horse;
    public override string Info => "Reittiere mit Suche und Favoriten; Klick ruft das Reittier";
    public override AgentId[] Agents => new[] { AgentId.MountNotebook };
    public override string[] Addons => new[] { "MountNoteBook" };
    protected override bool ShowGroupChips => true;
    protected override string EmptyText => "Noch keine Reittiere.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var m in Plugin.DataManager.GetExcelSheet<Mount>())
        {
            if (m.Icon == 0 || m.Order < 0) continue;
            var e = Cards.CommandCard.Mount(m);
            if (e.Name.Length > 0) list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => PlayerState.Instance()->IsMountUnlocked(e.Id);

    internal static string Cap(string s) => Cards.CommandCard.Cap(s);
}

/// <summary>Begleiter / Minions (Original: Begleiter-Sammlung).</summary>
public sealed unsafe class MinionsPage : EntryPage
{
    public override string Id => "simplify.minions";
    public override string Title => "Begleiter";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Paw;
    public override string Info => "Begleiter (Minions) mit Suche und Favoriten; Klick ruft den Begleiter";
    public override AgentId[] Agents => new[] { AgentId.MinionNotebook };
    public override string[] Addons => new[] { "MinionNoteBook" };
    protected override string EmptyText => "Noch keine Begleiter.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var c in Plugin.DataManager.GetExcelSheet<Companion>())
        {
            if (c.Icon == 0 || c.Order == 0) continue;
            var e = Cards.CommandCard.Minion(c);
            if (e.Name.Length > 0) list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => UIState.Instance()->IsCompanionUnlocked(e.Id);
}

/// <summary>Emotes (Original: Emote-Liste), gruppiert nach Kategorie.</summary>
public sealed unsafe class EmotesPage : EntryPage
{
    public override string Id => "simplify.emotes";
    public override string Title => "Emotes";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Smile;
    public override string Info => "Emotes nach Kategorie, mit Textbefehl; Klick führt das Emote aus";
    public override AgentId[] Agents => new[] { AgentId.Emote };
    public override string[] Addons => new[] { "Emote" };
    public override Vector2 DefaultSize => new(640, 500);

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<Emote>())
        {
            if (row.Icon == 0 || row.Order == 0 || row.TextCommand.RowId == 0) continue;
            var e = Cards.CommandCard.Emote(row);
            if (e.Name.Length > 0) list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => UIState.Instance()->IsEmoteUnlocked((ushort)e.Id);
}

/// <summary>Modeaccessoires (Original: Modeaccessoire-Sammlung).</summary>
public sealed unsafe class OrnamentsPage : EntryPage
{
    public override string Id => "simplify.ornaments";
    public override string Title => "Modeaccessoires";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Umbrella;
    public override string Info => "Schirme, Flügel und andere Modeaccessoires; Klick legt es an oder ab";
    public override AgentId[] Agents => new[] { AgentId.OrnamentNoteBook };
    public override string[] Addons => new[] { "OrnamentNoteBook" };
    protected override string EmptyText => "Noch keine Modeaccessoires.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var o in Plugin.DataManager.GetExcelSheet<Ornament>())
        {
            if (o.Icon == 0 || o.Order == 0) continue;
            var e = Cards.CommandCard.Ornament(o);
            if (e.Name.Length > 0) list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => PlayerState.Instance()->IsOrnamentUnlocked(e.Id);
}

/// <summary>Kuriositäten (Original: „McGuffin“-Sammlung).</summary>
public sealed unsafe class CuriositiesPage : EntryPage
{
    public override string Id => "simplify.curiosities";
    public override string Title => "Kuriositäten";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Gem;
    public override string Info => "Kuriositäten (Sammlerstücke); Klick zeigt sie an";
    public override AgentId[] Agents => new[] { AgentId.McGuffin };
    public override string[] Addons => new[] { "McGuffin" };
    public override Vector2 DefaultSize => new(560, 420);
    protected override string EmptyText => "Noch keine Kuriositäten.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var m in Plugin.DataManager.GetExcelSheet<McGuffin>())
        {
            if (m.UIData.ValueNullable is not { } ui || ui.Icon == 0) continue;
            if (Cards.CommandCard.Curiosity(m) is { Name.Length: > 0 } e) list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => PlayerState.Instance()->IsMcGuffinUnlocked(e.Id);
}
