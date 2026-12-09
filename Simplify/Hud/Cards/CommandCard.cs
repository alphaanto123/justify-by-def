using System;
using System.Collections.Generic;
using System.Linq;
using SharedUi;
using Lumina.Excel.Sheets;
using Simplify.Hud.Menus;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace Simplify.Hud.Cards;

/// <summary>
/// DIE Vorschaukarte für Kommandos (Aktionen, Handwerksaktionen, allgemeine Aktionen, Eigenschaften, Reittiere, Begleiter, Emotes,
/// Modeaccessoires, Kuriositäten). Kommandoliste/Sammlungen und Kommandoleisten zeigen dieselbe Karte; die Einträge entstehen
/// ebenfalls nur hier (<see cref="Action"/>, <see cref="Mount"/> …), damit es keine zweite Fassung derselben Daten gibt.
/// </summary>
public static class CommandCard
{
    private static string T(Lumina.Text.ReadOnly.ReadOnlySeString s) => MenuExec.Text(s);

    internal static string Cap(string s) => s.Length > 0 && char.IsLower(s[0]) ? char.ToUpper(s[0]) + s[1..] : s;

    // ---------------------------------------------------------------- Einträge (eine Quelle für Listen und Karten)

    public static MenuEntry Action(Lumina.Excel.Sheets.Action a)
    {
        var id = a.RowId;
        var cat = a.ActionCategory.ValueNullable is { } c ? T(c.Name) : "";
        var recast = a.Recast100ms > 25 ? $"{a.Recast100ms / 10f:0.#} s" : "";
        return new MenuEntry
        {
            Id = id, Name = T(a.Name), Icon = a.Icon, Level = a.ClassJobLevel, SlotType = SlotType.Action, SlotId = id, Order = (int)id,
            Sub = string.Join(" · ", new[] { cat, recast }.Where(x => x.Length > 0)),
            DescriptionLoader = () => Plugin.DataManager.GetExcelSheet<ActionTransient>().TryGetRow(id, out var t) ? T(t.Description) : "",
            LockedHint = string.Format(Loc.T("Ab Stufe {0}"), a.ClassJobLevel) + (a.UnlockLink.RowId != 0 ? " · " + Loc.T("Auftrag nötig") : ""),
        };
    }

    public static MenuEntry Craft(CraftAction a)
    {
        var desc = T(a.Description);
        return new MenuEntry
        {
            Id = a.RowId, Name = T(a.Name), Icon = a.Icon, Level = a.ClassJobLevel, SlotType = SlotType.CraftAction, SlotId = a.RowId,
            Sub = a.Cost > 0 ? $"{a.Cost} {Loc.T("HP")}" : "", DescriptionLoader = () => desc, Order = (int)a.RowId,
            LockedHint = string.Format(Loc.T("Ab Stufe {0}"), a.ClassJobLevel),
        };
    }

    public static MenuEntry General(GeneralAction g)
    {
        var desc = T(g.Description);
        return new MenuEntry
        {
            Id = 0x100000 | g.RowId, Name = T(g.Name), Icon = (uint)Math.Max(0, g.Icon), SlotType = SlotType.GeneralAction, SlotId = g.RowId,
            DescriptionLoader = () => desc, Order = g.UIPriority, LockedHint = Loc.T("Noch nicht freigeschaltet"),
        };
    }

    public static MenuEntry Trait(Trait t)
    {
        var id = t.RowId;
        return new MenuEntry
        {
            Id = 0x200000 | id, Name = T(t.Name), Icon = (uint)Math.Max(0, t.Icon), Level = t.Level, Order = (int)id,
            DescriptionLoader = () => Plugin.DataManager.GetExcelSheet<TraitTransient>().TryGetRow(id, out var tt) ? T(tt.Description) : "",
            LockedHint = string.Format(Loc.T("Ab Stufe {0}"), t.Level),
        };
    }

    public static MenuEntry Mount(Mount m)
    {
        var id = m.RowId;
        return new MenuEntry
        {
            Id = id, Name = Cap(T(m.Singular)), Icon = m.Icon, SlotType = SlotType.Mount, SlotId = id, Order = m.Order,
            Sub = m.ExtraSeats > 0 ? string.Format(Loc.T("{0} Sitze"), m.ExtraSeats + 1) : "",
            DescriptionLoader = () => Plugin.DataManager.GetExcelSheet<MountTransient>().TryGetRow(id, out var t) ? T(t.Description) : "",
        };
    }

    public static MenuEntry Minion(Companion c)
    {
        var id = c.RowId;
        return new MenuEntry
        {
            Id = id, Name = Cap(T(c.Singular)), Icon = c.Icon, SlotType = SlotType.Companion, SlotId = id, Order = c.Order,
            Group = c.MinionRace.ValueNullable is { } r ? T(r.Name) : "",
            DescriptionLoader = () => Plugin.DataManager.GetExcelSheet<CompanionTransient>().TryGetRow(id, out var t) ? T(t.Description) : "",
        };
    }

    public static MenuEntry Emote(Emote e) => new()
    {
        Id = e.RowId, Name = T(e.Name), Icon = e.Icon, SlotType = SlotType.Emote, SlotId = e.RowId, Order = e.Order,
        Group = e.EmoteCategory.ValueNullable is { } c ? T(c.Name) : "",
        Sub = e.TextCommand.ValueNullable is { } tc ? T(tc.Command) : "",
    };

    public static MenuEntry Ornament(Ornament o)
    {
        var tid = (uint)o.Transient;
        return new MenuEntry
        {
            Id = o.RowId, Name = Cap(T(o.Singular)), Icon = o.Icon, SlotType = SlotType.Ornament, SlotId = o.RowId, Order = o.Order,
            DescriptionLoader = () => tid != 0 && Plugin.DataManager.GetExcelSheet<OrnamentTransient>().TryGetRow(tid, out var t) ? T(t.Text) : "",
        };
    }

    public static MenuEntry? Curiosity(McGuffin m)
    {
        if (m.UIData.ValueNullable is not { } ui) return null;
        return new MenuEntry { Id = m.RowId, Name = T(ui.Name), Icon = ui.Icon, SlotType = SlotType.McGuffin, SlotId = m.RowId, Order = ui.Order };
    }

    // ---------------------------------------------------------------- Feld einer Kommandoleiste

    private static readonly Dictionary<(SlotType, uint), MenuEntry?> SlotCache = new();

    /// <summary>Eintrag für ein Feld der Kommandoleiste (gleiche Daten wie in der Kommandoliste); null = Typ ohne eigene Karte.</summary>
    public static MenuEntry? ForSlot(SlotType type, uint id)
    {
        if (SlotCache.TryGetValue((type, id), out var hit)) return hit;
        var dm = Plugin.DataManager;
        MenuEntry? e = type switch
        {
            SlotType.Action => dm.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var a) ? Action(a) : null,
            SlotType.CraftAction => dm.GetExcelSheet<CraftAction>().TryGetRow(id, out var c) ? Craft(c) : null,
            SlotType.GeneralAction => dm.GetExcelSheet<GeneralAction>().TryGetRow(id, out var g) ? General(g) : null,
            SlotType.Mount => dm.GetExcelSheet<Mount>().TryGetRow(id, out var m) ? Mount(m) : null,
            SlotType.Companion => dm.GetExcelSheet<Companion>().TryGetRow(id, out var mi) ? Minion(mi) : null,
            SlotType.Emote => dm.GetExcelSheet<Emote>().TryGetRow(id, out var em) ? Emote(em) : null,
            SlotType.Ornament => dm.GetExcelSheet<Ornament>().TryGetRow(id, out var o) ? Ornament(o) : null,
            SlotType.McGuffin => dm.GetExcelSheet<McGuffin>().TryGetRow(id, out var mg) ? Curiosity(mg) : null,
            _ => null,
        };
        if (e != null)
        {
            if (e.Name.Length == 0) e = null;
            else e.Unlocked = true; // liegt auf der Leiste
        }

        if (SlotCache.Count > 512) SlotCache.Clear();
        SlotCache[(type, id)] = e;
        return e;
    }

    // ---------------------------------------------------------------- Karte

    /// <summary>Kommando-Karte als Tooltip (eigener Stil, eigene Schrift).</summary>
    public static void Tooltip(MenuEntry e, string? hint, float scale = 1f)
    {
        using (Card.Tooltip(scale)) Draw(e, hint, Card.Px(scale));
    }

    /// <summary>Einfache Karte für Felder ohne eigene Daten (Makro, Ausrüstungsset …): Symbol, Name, Art.</summary>
    public static void Simple(uint icon, string name, string sub, string? hint, float scale = 1f)
    {
        using (Card.Tooltip(scale))
        {
            var s = Card.Px(scale);
            Card.Header(icon, name, Theme.P.Text, sub, null, s, 44f * s);
            Card.Hint(hint, s);
        }
    }

    private static void Draw(MenuEntry e, string? hint, float s)
    {
        var p = Theme.P;
        var badge = e.Level > 0 ? $"{Loc.T("St.")} {e.Level}" : null;
        var sub = e.Sub;
        List<(string, string)> facts = new();
        if (e.SlotType == SlotType.Action && Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(e.SlotId, out var a))
        {
            // Kopf: nur die Kategorie, Zeiten stehen in den Kacheln
            sub = a.ActionCategory.ValueNullable is { } c ? T(c.Name) : "";
            facts.Add((Loc.T("Wirkzeit"), a.Cast100ms == 0 ? Loc.T("Sofort") : $"{a.Cast100ms / 10f:0.##} s"));
            if (a.Recast100ms > 0) facts.Add((Loc.T("Abklingzeit"), $"{a.Recast100ms / 10f:0.##} s"));
            if (a.Range > 0) facts.Add((Loc.T("Reichweite"), $"{a.Range} m"));
            if (a.EffectRange > 0 && a.CastType > 1) facts.Add((Loc.T("Radius"), $"{a.EffectRange} m"));
            if (a.PrimaryCostType == 3 && a.PrimaryCostValue > 0) facts.Add((Loc.T("MP"), $"{a.PrimaryCostValue * 100}"));
            if (a.MaxCharges > 1) facts.Add((Loc.T("Ladungen"), a.MaxCharges.ToString()));
        }
        else if (e.SlotType == SlotType.CraftAction && Plugin.DataManager.GetExcelSheet<CraftAction>().TryGetRow(e.SlotId, out var ca) && ca.Cost > 0)
        {
            sub = "";
            facts.Add((Loc.T("Kosten"), $"{ca.Cost} {Loc.T("HP")}"));
        }

        Card.Header(e.Icon, e.Name, e.Unlocked ? p.Text : p.TextDim, sub, badge, s, 44f * s, dimIcon: !e.Unlocked);
        Card.Tiles(facts, s);
        if (!e.Unlocked)
            Card.Text(e.LockedHint.Length > 0 ? e.LockedHint : Loc.T("Noch nicht erhalten"), new System.Numerics.Vector4(1f, 0.6f, 0.45f, 1f), s);
        Card.Description(e.Description, s);
        Card.Hint(hint, s);
    }
}
