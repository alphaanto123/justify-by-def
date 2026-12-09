using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using AgentId = Dalamud.Game.Agent.AgentId;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace Simplify.Hud.Menus;

/// <summary>Gemeinsame Helfer der Notizbuch-/Sammlungsseiten (Restfenster).</summary>
internal static class NoteData
{
    public static string T(Lumina.Text.ReadOnly.ReadOnlySeString s) => MenuExec.Text(s);

    /// <summary>Name der Erweiterung eines Gebiets (Gruppen-Chip), leer = unbekannt.</summary>
    public static string Expansion(uint territory)
    {
        if (territory == 0 || !Plugin.DataManager.GetExcelSheet<TerritoryType>().TryGetRow(territory, out var t)) return "";
        return t.ExVersion.ValueNullable is { } ex ? T(ex.Name) : "";
    }

    public static string[] ExpansionOrder()
    {
        try
        {
            return Plugin.DataManager.GetExcelSheet<ExVersion>().Select(e => T(e.Name)).Where(n => n.Length > 0).ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static string Zone(uint territory)
    {
        if (territory == 0 || !Plugin.DataManager.GetExcelSheet<TerritoryType>().TryGetRow(territory, out var t)) return "";
        return t.PlaceName.ValueNullable is { } p ? T(p.Name) : "";
    }

    public static (string Name, uint Icon) Item(uint id)
    {
        if (id == 0 || !Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(id, out var it)) return ("", 0);
        return (T(it.Name), it.Icon);
    }
}

/// <summary>Gesichtsaccessoires / Brillen (Original: Glasses). Einträge = Brillenstile wie im Spiel.</summary>
public sealed unsafe class FacewearPage : EntryPage
{
    public override string Id => "simplify.facewear";
    public override string Title => "Gesichtsaccessoires";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Glasses;
    public override string Info => "Brillen und andere Gesichtsaccessoires; Klick legt sie an oder ab";
    public override AgentId[] Agents => new[] { AgentId.Glasses };
    public override string[] Addons => new[] { "Glasses" };
    public override bool Collection => false;
    protected override string EmptyText => "Noch keine Gesichtsaccessoires.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var g in Plugin.DataManager.GetExcelSheet<GlassesStyle>())
        {
            if (g.RowId == 0 || g.Icon <= 0) continue;
            var name = MountsPage.Cap(NoteData.T(g.Name));
            if (name.Length == 0) continue;
            var first = g.Glasses.Count > 0 ? g.Glasses[0].RowId : 0u;
            list.Add(new MenuEntry
            {
                Id = g.RowId, Name = name, Icon = (uint)g.Icon, Order = g.Order, SlotType = SlotType.Glasses, SlotId = g.RowId,
                DescriptionLoader = () => first != 0 && Plugin.DataManager.GetExcelSheet<Glasses>().TryGetRow(first, out var gl) ? NoteData.T(gl.Description) : "",
            });
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => PlayerState.Instance()->IsGlassesStyleUnlocked((ushort)e.Id);
}

/// <summary>Orchestrion-Liste (nur Übersicht; Abspielen geht nur am Orchestrion im Original).</summary>
public sealed unsafe class OrchestrionPage : EntryPage
{
    protected override string SummaryLabel => "Notenrollen";
    public override string Id => "simplify.orchestrion";
    public override string Title => "Orchestrion-Liste";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Music;
    public override string Info => "Gesammelte Orchestrion-Notenrollen nach Kategorie";
    public override AgentId[] Agents => new[] { AgentId.Orchestrion };
    public override string[] Addons => new[] { "Orchestrion" };
    public override bool Collection => false;
    protected override string EmptyText => "Noch keine Notenrollen.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        var ui = Plugin.DataManager.GetExcelSheet<OrchestrionUiparam>();
        foreach (var o in Plugin.DataManager.GetExcelSheet<Orchestrion>())
        {
            var name = NoteData.T(o.Name);
            if (o.RowId == 0 || name.Length == 0 || !ui.TryGetRow(o.RowId, out var u) || u.OrchestrionCategory.RowId == 0) continue;
            var cat = u.OrchestrionCategory.ValueNullable;
            var desc = NoteData.T(o.Description);
            list.Add(new MenuEntry
            {
                Id = o.RowId, Name = name, Icon = cat?.Icon ?? 0, Order = u.Order == 0 ? 100000 + (int)o.RowId : u.Order,
                Group = cat is { } c ? NoteData.T(c.Name) : "", Sub = $"Nr. {u.Order}", DescriptionLoader = () => desc,
            });
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => PlayerState.Instance()->IsOrchestrionRollUnlocked(e.Id);
}

/// <summary>Windätherquellen je Gebiet (Fortschritt); Original: AetherCurrent.</summary>
public sealed unsafe class AetherCurrentsPage : EntryPage
{
    private readonly Dictionary<uint, uint[]> currents = new();

    protected override string SummaryLabel => "Gebiete vollständig";
    public override string Id => "simplify.aethercurrents";
    public override string Title => "Windätherquellen";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Wind;
    public override string Info => "Gefundene Windätherquellen je Gebiet; vollständige Gebiete erlauben das Fliegen";
    public override AgentId[] Agents => new[] { AgentId.AetherCurrent };
    public override string[] Addons => new[] { "AetherCurrent" };
    public override bool Collection => false;
    protected override bool AlwaysShowLocked => true;
    protected override string[] GroupOrder => NoteData.ExpansionOrder();

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        currents.Clear();
        var icon = MainMenuIcon(67);
        foreach (var set in Plugin.DataManager.GetExcelSheet<AetherCurrentCompFlgSet>())
        {
            var terr = set.Territory.RowId;
            var name = NoteData.Zone(terr);
            if (terr == 0 || name.Length == 0) continue;
            var ids = set.AetherCurrents.Where(a => a.RowId != 0).Select(a => a.RowId).ToArray();
            if (ids.Length == 0) continue;
            currents[set.RowId] = ids;
            list.Add(new MenuEntry
            {
                Id = set.RowId, Name = name, Icon = icon, Order = (int)set.RowId, Group = NoteData.Expansion(terr),
            });
        }

        return list;
    }

    internal static uint MainMenuIcon(uint command) => Game.MainMenuData.Find(command)?.Icon ?? 0;

    protected override bool IsUnlocked(MenuEntry e)
    {
        var ps = PlayerState.Instance();
        if (!currents.TryGetValue(e.Id, out var ids)) return false;
        var n = ids.Count(id => ps->IsAetherCurrentUnlocked(id));
        var done = ps->IsAetherCurrentZoneComplete(e.Id);
        e.Sub = done ? Loc.T("Fliegen freigeschaltet") : $"{n} / {ids.Length}";
        e.LockedHint = $"{n} / {ids.Length}";
        return done;
    }
}

/// <summary>Eorzea Incognita (Erkundungsnotizen); Original: AdventureNoteBook.</summary>
public sealed unsafe class SightseeingPage : EntryPage
{
    private uint firstRow;

    protected override string SummaryLabel => "entdeckt";
    public override string Id => "simplify.sightseeing";
    public override string Title => "Eorzea Incognita";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Binoculars;
    public override string Info => "Erkundungsnotizen: Aussichtspunkte mit Gebiet, Zeit und Emote";
    public override AgentId[] Agents => new[] { AgentId.AdventureNotebook };
    public override string[] Addons => new[] { "AdventureNoteBook" };
    public override bool Collection => false;
    protected override string EmptyText => "Noch keine Aussichtspunkte entdeckt.";
    protected override string[] GroupOrder => NoteData.ExpansionOrder();

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        var sheet = Plugin.DataManager.GetExcelSheet<Adventure>();
        firstRow = sheet.Select(a => a.RowId).DefaultIfEmpty(0u).Min();
        var i = 0;
        foreach (var a in sheet)
        {
            var name = NoteData.T(a.Name);
            if (name.Length == 0) continue;
            var terr = a.Level.ValueNullable?.Territory.RowId ?? 0;
            var place = a.PlaceName.ValueNullable is { } p ? NoteData.T(p.Name) : NoteData.Zone(terr);
            var emote = a.Emote.ValueNullable is { } em ? NoteData.T(em.Name) : "";
            var time = a.MinTime != a.MaxTime ? $"{a.MinTime / 100:00}:{a.MinTime % 100:00}–{a.MaxTime / 100:00}:{a.MaxTime % 100:00}" : "";
            var desc = NoteData.T(a.Description);
            var impression = NoteData.T(a.Impression);
            list.Add(new MenuEntry
            {
                Id = a.RowId, Name = $"{++i:000} {name}", Icon = (uint)Math.Max(0, a.IconList), Order = i, Group = NoteData.Expansion(terr),
                Sub = string.Join(" · ", new[] { place, time, emote }.Where(x => x.Length > 0)),
                DescriptionLoader = () => string.Join("\n\n", new[] { desc, impression }.Where(x => x.Length > 0)),
                LockedHint = place,
            });
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => PlayerState.Instance()->IsAdventureComplete(e.Id - firstRow);
}

/// <summary>Fischverzeichnis (Angeln + Speerfischen); Original: FishGuide.</summary>
public sealed unsafe class FishGuidePage : EntryPage
{
    private const uint Spear = 0x100000;

    protected override string SummaryLabel => "gefangen";
    public override string Id => "simplify.fishguide";
    public override string Title => "Fischverzeichnis";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Fish;
    public override string Info => "Gefangene Fische nach Erweiterung, mit Fanggebiet";
    public override AgentId[] Agents => new[] { AgentId.FishGuide };
    public override string[] Addons => new[] { "FishGuide2", "FishGuide" };
    public override bool Collection => false;
    protected override string EmptyText => "Noch keine Fische gefangen.";
    protected override string[] GroupOrder => NoteData.ExpansionOrder().Append(Loc.T("Speerfischen")).ToArray();

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        foreach (var f in Plugin.DataManager.GetExcelSheet<FishParameter>())
        {
            if (!f.IsInLog || f.Item.RowId == 0) continue;
            var (name, icon) = NoteData.Item(f.Item.RowId);
            if (name.Length == 0) continue;
            var spot = f.FishingSpot.ValueNullable;
            var terr = spot?.TerritoryType.RowId ?? 0;
            var place = spot is { } sp && sp.PlaceName.ValueNullable is { } pn ? NoteData.T(pn.Name) : NoteData.Zone(terr);
            var text = NoteData.T(f.Text);
            list.Add(new MenuEntry
            {
                Id = f.RowId, Name = name, Icon = icon, Order = (int)f.RowId, Group = NoteData.Expansion(terr), Sub = place, LockedHint = place,
                DescriptionLoader = () => text,
            });
        }

        foreach (var f in Plugin.DataManager.GetExcelSheet<SpearfishingItem>())
        {
            if (!f.IsVisible || f.Item.RowId == 0) continue;
            var (name, icon) = NoteData.Item(f.Item.RowId);
            if (name.Length == 0) continue;
            var place = NoteData.Zone(f.TerritoryType.RowId);
            var text = NoteData.T(f.Description);
            list.Add(new MenuEntry
            {
                Id = Spear | f.RowId, Name = name, Icon = icon, Order = 1000000 + (int)f.RowId, Group = Loc.T("Speerfischen"), Sub = place,
                LockedHint = place, DescriptionLoader = () => text,
            });
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e)
    {
        var ps = PlayerState.Instance();
        return (e.Id & Spear) != 0 ? ps->IsSpearfishCaught(e.Id & ~Spear) : ps->IsFishCaught(e.Id);
    }
}

/// <summary>Zauberbuch der Blaumagie; Original: AOZNotebook. Klick wirkt den Zauber (nur als Blaumagier).</summary>
public sealed unsafe class BlueMagicPage : EntryPage
{
    private readonly Dictionary<uint, uint> unlockLinks = new();

    protected override string SummaryLabel => "erlernt";
    public override string Id => "simplify.bluemagic";
    public override string Title => "Zauberbuch der Blaumagie";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.BookOpen;
    public override string Info => "Erlernte Blaumagie mit Nummer und Fundort; Klick wirkt den Zauber";
    public override AgentId[] Agents => new[] { AgentId.AozNotebook };
    public override string[] Addons => new[] { "AOZNotebook" };
    public override bool Collection => false;
    protected override bool ShowGroupChips => false;
    protected override string EmptyText => "Noch keine Blaumagie erlernt.";

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        unlockLinks.Clear();
        var tr = Plugin.DataManager.GetExcelSheet<AozActionTransient>();
        foreach (var a in Plugin.DataManager.GetExcelSheet<AozAction>())
        {
            if (a.RowId == 0 || a.Action.ValueNullable is not { } act || !tr.TryGetRow(a.RowId, out var t)) continue;
            var e = Cards.CommandCard.Action(act);
            if (e.Name.Length == 0) continue;
            e.Name = $"{t.Number:000} {e.Name}";
            e.Icon = t.Icon != 0 ? t.Icon : e.Icon;
            e.Order = t.Number;
            e.Level = 0;
            var desc = NoteData.T(t.Description);
            var stats = NoteData.T(t.Stats);
            e.DescriptionLoader = () => string.Join("\n\n", new[] { stats, desc }.Where(x => x.Length > 0));
            e.LockedHint = Loc.T("Noch nicht erlernt");
            unlockLinks[e.Id] = act.UnlockLink.RowId;
            list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) =>
        unlockLinks.TryGetValue(e.Id, out var link) && link != 0 && UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(link, 1, true);
}

/// <summary>Sammler-Notizbuch (Gesammeltes, nach Stufe); Original: GatheringNote.</summary>
public sealed class GatheringLogPage : EntryPage
{
    protected override string SummaryLabel => "gesammelt";
    public override string Id => "simplify.gatheringlog";
    public override string Title => "Sammler-Notizbuch";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Leaf;
    public override string Info => "Bereits gesammelte Gegenstände nach Stufe";
    public override AgentId[] Agents => new[] { AgentId.GatheringNote };
    public override string[] Addons => new[] { "GatheringNote" };
    public override bool Collection => false;
    public override Vector2 DefaultSize => new(720, 560);
    protected override string EmptyText => "Noch nichts gesammelt.";
    protected override bool ShowLevelBadge => true;

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        var seen = new HashSet<uint>();
        foreach (var g in Plugin.DataManager.GetExcelSheet<GatheringItem>())
        {
            if (g.RowId == 0 || g.IsHidden || g.Item.RowId == 0 || g.RowId > ushort.MaxValue) continue;
            if (!seen.Add(g.Item.RowId)) continue;
            var (name, icon) = NoteData.Item(g.Item.RowId);
            if (name.Length == 0) continue;
            var lv = g.GatheringItemLevel.ValueNullable?.GatheringItemLevel ?? 0;
            if (lv == 0) continue;
            var band = (lv - 1) / 10 * 10 + 1;
            list.Add(new MenuEntry
            {
                Id = g.RowId, Name = name, Icon = icon, Level = lv, Order = (int)g.RowId,
                Group = $"{Loc.T("St.")} {band}–{band + 9}",
            });
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e) => QuestManager.IsGatheringItemGathered((ushort)e.Id);
}
