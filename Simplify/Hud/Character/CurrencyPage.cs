using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Simplify.Hud.GameWindows;
using DalamudAgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Character;

/// <summary>Vermögen: Gil und alle Währungen in Gruppen (Gefechtsmarken mit Wochenlimit, Staatliche Gesellschaft, PvP, Jagd, Handwerk/Sammeln, Weitere).</summary>
public sealed unsafe class CurrencyPage : CharPage
{
    private sealed record Entry(uint ItemId, long Count, long Cap, string? Note = null, long WeekCount = -1, long WeekCap = 0);

    private static readonly (string Title, uint[] Ids)[] Fixed =
    {
        ("Allgemein", new uint[] { 1, 29, 21072, 26807, 28063 }),
        ("PvP", new uint[] { 25, 36656 }),
        ("Jagd", new uint[] { 27, 10307, 26533 }),
        ("Handwerk und Sammeln", new uint[] { 25199, 33913, 41784, 25200, 33914, 41785 }),
    };

    private static readonly uint[] SealIds = { 20, 21, 22 };

    public override string Id => "currency";
    public override string Label => "Vermögen";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Coins;
    public override Vector2 DefaultSize => new(620f, 560f);
    public override Vector2 MinSize => new(340f, 300f);
    public override string Info => "Gil und alle Währungen, Gefechtsmarken mit Wochenlimit, Siegel der eigenen Gesellschaft";
    public override string[] Commands => new[] { "Currency" };
    public override DalamudAgentId[] Agents => new[] { DalamudAgentId.Currency };
    public override string[] Addons => new[] { "Currency" };

    private static long Count(uint itemId)
    {
        var im = InventoryManager.Instance();
        if (im == null) return 0;
        if (itemId == 1) return im->GetGil();
        var c = ItemSlots.Container(InventoryType.Currency);
        if (c != null && c->IsLoaded)
            for (var i = 0; i < c->Size; i++)
            {
                var it = c->GetInventorySlot(i);
                if (!ItemSlots.IsEmpty(it) && it->GetBaseItemId() == itemId) return it->GetQuantity();
            }

        return im->GetInventoryItemCount(itemId);
    }

    private static long Cap(uint itemId) => ItemSlots.Row(itemId) is { } r ? r.StackSize : 0;

    private List<(string Title, List<Entry> Items)> Collect()
    {
        var groups = new List<(string, List<Entry>)>();
        var listed = new HashSet<uint>();
        var im = InventoryManager.Instance();

        // Gefechtsmarken (aktuelle mit Wochenlimit zuerst)
        var tomes = new List<Entry>();
        foreach (var t in Plugin.DataManager.GetExcelSheet<TomestonesItem>())
        {
            var id = t.Item.RowId;
            if (id == 0 || listed.Contains(id)) continue;
            var n = Count(id);
            if (t.Tomestones.RowId == 0 && n == 0) continue;
            listed.Add(id);
            var weekly = t.Tomestones.IsValid ? t.Tomestones.Value.WeeklyLimit : (ushort)0;
            tomes.Add(weekly > 0 && im != null
                          ? new Entry(id, n, Cap(id), null, im->GetWeeklyAcquiredTomestoneCount(), weekly)
                          : new Entry(id, n, Cap(id)));
        }

        tomes = tomes.OrderByDescending(e => e.WeekCap).ThenByDescending(e => e.Count).ToList();

        groups.Add(("Allgemein", Fixed[0].Ids.Select(id => { listed.Add(id); return new Entry(id, Count(id), id == 1 ? 999_999_999 : Cap(id)); }).ToList()));
        groups.Add(("Allagische Steine", tomes));

        // Staatliche Gesellschaft: nur die eigene
        var ps = PlayerState.Instance();
        var gc = ps != null ? ps->GrandCompany : (byte)0;
        foreach (var id in SealIds) listed.Add(id);
        if (gc is >= 1 and <= 3 && im != null)
            groups.Add(("Staatliche Gesellschaft", new List<Entry> { new(SealIds[gc - 1], im->GetCompanySeals(gc), im->GetMaxCompanySeals(gc)) }));

        foreach (var (title, ids) in Fixed.Skip(1))
            groups.Add((title, ids.Select(id => { listed.Add(id); return new Entry(id, Count(id), Cap(id)); }).ToList()));

        // Alles Weitere aus dem Währungsbehälter
        var rest = new List<Entry>();
        var c = ItemSlots.Container(InventoryType.Currency);
        if (c != null && c->IsLoaded)
            for (var i = 0; i < c->Size; i++)
            {
                var it = c->GetInventorySlot(i);
                if (ItemSlots.IsEmpty(it)) continue;
                var id = it->GetBaseItemId();
                if (!listed.Add(id)) continue;
                rest.Add(new Entry(id, it->GetQuantity(), Cap(id)));
            }

        groups.Add(("Weitere", rest));

        if (C.CurrencyHideEmpty)
            for (var g = 0; g < groups.Count; g++)
                groups[g] = (groups[g].Item1, groups[g].Item2.Where(e => e.Count > 0 || e.WeekCap > 0 || e.ItemId == 1).ToList());
        return groups.Where(g => g.Item2.Count > 0).ToList();
    }

    public override void Draw(float s, bool editor, float scale)
    {
        var groups = Collect();
        var w = ImGui.GetContentRegionAvail().X;
        var gap = 10f * s;
        var cols = w > 520f * s ? 2 : 1;
        var cardW = (w - gap * (cols - 1)) / cols;
        foreach (var (title, items) in groups)
        {
            GameWindow.SectionTitle(Loc.T(title), s);
            for (var i = 0; i < items.Count; i++)
            {
                if (i % cols != 0) ImGui.SameLine(0, gap);
                Card(items[i], cardW, s, scale, editor);
            }

            ImGui.Dummy(new Vector2(0, 4f * s));
        }
    }

    private void Card(Entry e, float w, float s, float scale, bool editor)
    {
        var p = Theme.P;
        var row = ItemSlots.Row(e.ItemId);
        var lh = ImGui.GetTextLineHeight();
        var icon = lh * 2f;
        var showBar = C.CurrencyShowCaps && (e.WeekCap > 0 || (e.Cap > 1 && e.ItemId != 1));
        var h = icon + 14f * s + (showBar ? 8f * s : 0f);
        var pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton($"##cur{e.ItemId}", new Vector2(w, h));
        var hovered = ImGui.IsItemHovered() && !editor;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(hovered ? p.SurfaceHover : Theme.Alpha(p.Surface, 0.7f)), 8f * s);
        if (row is { } r)
        {
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(r.Icon));
            var ip = pos + new Vector2(8f * s, 7f * s);
            dl.AddImage(tex.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One);
            var tx = ip.X + icon + 10f * s;
            var value = e.Count.ToString("N0", Loc.Culture);
            Vector2 vs;
            if (e.ItemId == 1)
            {
                // Gil: geteilte Gil-Komponente (Schrift, Zahlenformat, Größe aus „Gil“), Symbol hat die Karte schon
                var m = Plugin.Configuration.GameUi.Money;
                var chip = new Game.ChipSettings { ShowIcon = false, Format = m.Format, Text = m.Text, Size = m.Size };
                var ch = Game.SharedChips.Height(Game.ChipKind.Money, s);
                vs = Game.ChipDraw.Measure(Game.ChipKind.Money, chip, ch);
                Game.ChipDraw.Draw(dl, new Vector2(pos.X + w - vs.X - 10f * s, ip.Y + (icon - vs.Y) / 2f), Game.ChipKind.Money, chip, ch);
            }
            else
            {
                using (TextRenderer.PushUi(1.1f, TextFont.Meidinger))
                {
                    vs = ImGui.CalcTextSize(value);
                    dl.AddText(new Vector2(pos.X + w - vs.X - 10f * s, ip.Y + (icon - vs.Y) / 2f - (showBar ? 2f * s : 0)), Theme.U32(p.Text), value);
                }
            }

            var name = Widgets.Ellipsize(r.Name.ExtractText(), pos.X + w - vs.X - 20f * s - tx);
            dl.AddText(new Vector2(tx, ip.Y + 1f * s), Theme.U32(p.Text), name);
            string sub;
            if (e.WeekCap > 0) sub = string.Format(Loc.T("Diese Woche {0}/{1}"), e.WeekCount.ToString("N0", Loc.Culture), e.WeekCap.ToString("N0", Loc.Culture));
            else if (e.Cap > 1 && e.ItemId != 1) sub = string.Format(Loc.T("Höchstens {0}"), e.Cap.ToString("N0", Loc.Culture));
            else sub = "";
            if (sub.Length > 0) dl.AddText(new Vector2(tx, ip.Y + lh + 2f * s), Theme.U32(p.TextDim), Widgets.Ellipsize(sub, pos.X + w - tx - 10f * s));

            if (showBar)
            {
                var frac = e.WeekCap > 0 ? (float)e.WeekCount / e.WeekCap : (float)e.Count / Math.Max(1, e.Cap);
                frac = Math.Clamp(frac, 0f, 1f);
                var by = pos.Y + h - 9f * s;
                var bx0 = tx;
                var bx1 = pos.X + w - 10f * s;
                dl.AddRectFilled(new Vector2(bx0, by), new Vector2(bx1, by + 4f * s), Theme.U32(p.SurfaceActive), 2f * s);
                var full = frac >= 0.999f;
                dl.AddRectFilled(new Vector2(bx0, by), new Vector2(bx0 + (bx1 - bx0) * frac, by + 4f * s),
                                 Theme.U32(full ? new Vector4(1f, 0.55f, 0.35f, 1f) : Theme.Accent), 2f * s);
            }

            if (hovered) Journal.JournalItems.Tooltip(r.RowId, scale, null);
        }
    }

    public override IEnumerable<PanelGroup> Groups()
    {
        yield return new PanelGroup("char.cur", FontAwesomeIcon.Coins, "Vermögen", () =>
        {
            var changed = false;
            var v = C.CurrencyShowCaps;
            if (Widgets.Toggle("Füllstand und Höchstwerte zeigen", ref v, "Balken bis zum Höchstwert bzw. Wochenlimit (rot = voll).")) { C.CurrencyShowCaps = v; changed = true; }
            v = C.CurrencyHideEmpty;
            if (Widgets.Toggle("Leere Währungen ausblenden", ref v)) { C.CurrencyHideEmpty = v; changed = true; }
            return changed;
        }, PanelGroups.Copy(() => C, () => new CharacterSettings(), nameof(CharacterSettings.CurrencyShowCaps), nameof(CharacterSettings.CurrencyHideEmpty)), null, true);
        // Gil wird mit der geteilten Gil-Komponente gezeichnet: deren Einstellungen auch hier
        yield return Game.SharedChips.Group(Game.ChipKind.Money);
    }
}
