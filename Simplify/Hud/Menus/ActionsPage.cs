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

/// <summary>
/// Kommandoliste (Aktionen &amp; Eigenschaften): Aktionen der aktuellen Klasse/des Jobs, Rollenaktionen, allgemeine Aktionen und
/// Eigenschaften. Nicht erlernte sind abgedunkelt mit „Ab Stufe …“. Klick benutzt, Ziehen legt auf eine Simplify-Kommandoleiste.
/// </summary>
public sealed unsafe class ActionsPage : EntryPage
{
    public const string ElementId = "simplify.actions";
    public override PageSummary? Summary() => null;
    public override string Id => ElementId;
    public override string Title => "Kommandoliste";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Fire;
    public override string Info => "Aktionen, Rollen- und allgemeine Aktionen, Eigenschaften; Ziehen auf eine Kommandoleiste";
    public override AgentId[] Agents => new[] { AgentId.ActionMenu };
    public override string[] Addons => new[] { "ActionMenu" };
    public override bool Collection => false;
    public override Vector2 DefaultSize => new(760, 560);
    protected override bool AlwaysShowLocked => true;
    protected override bool ShowLevelBadge => true;
    protected override string AllLabel => "Alle";

    private static string GJob => Loc.T("Klasse/Job");
    private static string GRole => Loc.T("Rolle");
    private static string GGeneral => Loc.T("Allgemein");
    private static string GTraits => Loc.T("Eigenschaften");
    protected override string[] GroupOrder => new[] { GJob, GRole, GGeneral, GTraits };

    private static (uint Job, int Level) Current()
    {
        var ps = PlayerState.Instance();
        var lp = Plugin.ObjectTable.LocalPlayer;
        return (ps != null ? ps->CurrentClassJobId : 0u, lp?.Level ?? 0);
    }

    protected override object? BuildKey => Current().Job;

    protected override List<MenuEntry> Build()
    {
        var list = new List<MenuEntry>();
        var (jobId, _) = Current();
        var jobs = Plugin.DataManager.GetExcelSheet<ClassJob>();
        if (!jobs.TryGetRow(jobId, out var job)) return list;
        var parent = job.ClassJobParent.RowId;
        bool Mine(uint cj) => cj == jobId || (parent != 0 && cj == parent);
        var abbr = job.Abbreviation.ExtractText();
        var catProp = typeof(ClassJobCategory).GetProperty(abbr);
        bool InCategory(ClassJobCategory c) => catProp?.GetValue(c) is true;

        // Handwerker: eigene Aktionen im Blatt CraftAction
        var crafter = job.ClassJobCategory.RowId == 33;
        if (crafter)
        {
            foreach (var a in Plugin.DataManager.GetExcelSheet<CraftAction>())
            {
                if (a.ClassJob.RowId != jobId || a.ClassJobLevel == 0 || a.Icon == 0) continue;
                var e = Cards.CommandCard.Craft(a);
                if (e.Name.Length == 0) continue;
                e.Group = GJob;
                list.Add(e);
            }
        }

        foreach (var a in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>())
        {
            if (!a.IsPlayerAction || a.IsPvP || a.Icon == 0 || a.ClassJobLevel == 0) continue;
            string group;
            if (a.IsRoleAction)
            {
                if (!InCategory(a.ClassJobCategory.Value)) continue;
                group = GRole;
            }
            else if (Mine(a.ClassJob.RowId))
                group = GJob;
            else
                continue;

            var e = Cards.CommandCard.Action(a);
            if (e.Name.Length == 0) continue;
            e.Group = group;
            list.Add(e);
        }

        // Allgemeine Aktionen (Sprint, Rückkehr, Absitzen …)
        foreach (var g in Plugin.DataManager.GetExcelSheet<GeneralAction>())
        {
            if (g.Icon <= 0 || g.UIPriority == 0) continue;
            var e = Cards.CommandCard.General(g);
            if (e.Name.Length == 0) continue;
            e.Group = GGeneral;
            list.Add(e);
        }

        // Eigenschaften (nur Anzeige)
        foreach (var t in Plugin.DataManager.GetExcelSheet<Trait>())
        {
            if (t.Icon == 0 || t.Level == 0 || !Mine(t.ClassJob.RowId)) continue;
            var e = Cards.CommandCard.Trait(t);
            if (e.Name.Length == 0) continue;
            e.Group = GTraits;
            list.Add(e);
        }

        return list;
    }

    protected override bool IsUnlocked(MenuEntry e)
    {
        var (_, level) = Current();
        var ui = UIState.Instance();
        switch (e.SlotType)
        {
            case SlotType.Action:
            {
                if (e.Level > level) return false;
                var row = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRow(e.SlotId);
                var link = row.UnlockLink.RowId;
                return link == 0 || (ui != null && ui->IsUnlockLinkUnlockedOrQuestCompleted(link));
            }
            case SlotType.CraftAction:
            {
                if (e.Level > level) return false;
                var row = Plugin.DataManager.GetExcelSheet<CraftAction>().GetRow(e.SlotId);
                var q = row.QuestRequirement.RowId;
                return q == 0 || QuestManager.IsQuestComplete(q);
            }
            case SlotType.GeneralAction:
            {
                var row = Plugin.DataManager.GetExcelSheet<GeneralAction>().GetRow(e.SlotId);
                var link = row.UnlockLink;
                return link == 0 || (ui != null && ui->IsUnlockLinkUnlockedOrQuestCompleted(link));
            }
            default:
            {
                // Eigenschaft
                if (e.Level > level) return false;
                var row = Plugin.DataManager.GetExcelSheet<Trait>().GetRow(e.Id & 0xFFFFF);
                var q = row.Quest.RowId;
                return q == 0 || QuestManager.IsQuestComplete(q);
            }
        }
    }
}
