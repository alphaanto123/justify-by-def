using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using Simplify.Hud.GameWindows;

namespace Simplify.Hud.Character;

/// <summary>Schlüsselgegenstände: Liste mit Beschreibung oder Raster, mit Suche. Original = Inventar-Reiter, daher nur über den Hauptmenü-Befehl.</summary>
public sealed unsafe class KeyItemsPage : CharPage
{
    private readonly CharSearch search = new();
    public override string Query { get => search.Text; set => search.Text = value; }

    public override int? CountMatches()
    {
        var c = ItemSlots.Container(InventoryType.KeyItems);
        if (c == null || !c->IsLoaded) return 0;
        var q = search.Text.Trim();
        var n = 0;
        for (var i = 0; i < c->Size; i++)
        {
            var it = c->GetInventorySlot(i);
            if (ItemSlots.IsEmpty(it) || ItemSlots.Row(it->GetBaseItemId()) is not { } row) continue;
            if (search.Match(row) || row.Description.ExtractText().Contains(q, StringComparison.OrdinalIgnoreCase)) n++;
        }

        return n;
    }

    public override string Id => "keyitems";
    public override string Label => "Schlüsselgegenstände";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Key;
    public override Vector2 DefaultSize => new(520f, 560f);
    public override Vector2 MinSize => new(300f, 260f);
    public override string Info => "Wichtige Gegenstände mit Beschreibung und Suche";
    public override string[] Commands => new[] { "Key Items" };

    public override float DrawHeaderCenter(float x, float right, float mid, float s) => search.Draw(Id, x, right, mid, s);

    public override void Draw(float s, bool editor, float scale)
    {
        var p = Theme.P;
        var c = ItemSlots.Container(InventoryType.KeyItems);
        if (c == null || !c->IsLoaded)
        {
            ImGui.TextColored(p.TextDim, Loc.T("Noch nicht geladen."));
            return;
        }

        var (used, size) = ItemSlots.Count(InventoryType.KeyItems);
        GameWindow.SectionTitle(Loc.T("Schlüsselgegenstände"), s, $"{used}/{size}");
        var match = search.Active ? search.Match : (Func<Lumina.Excel.Sheets.Item, bool>?)null;
        if (C.KeyItemsLayout == 1)
        {
            var slot = C.SlotSize * s;
            var gap = C.SlotGap * s;
            var cols = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (slot + gap)));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap, gap));
            var n = 0;
            for (var i = 0; i < c->Size; i++)
            {
                if (ItemSlots.IsEmpty(c->GetInventorySlot(i))) continue;
                if (n % cols != 0) ImGui.SameLine();
                ItemSlots.Draw(new SlotRef(InventoryType.KeyItems, i), s, editor, false, match);
                n++;
            }

            ImGui.PopStyleVar();
            return;
        }

        // Liste: Symbol, Name, Beschreibung (gekürzt), Suche filtert
        var w = ImGui.GetContentRegionAvail().X;
        var lh = ImGui.GetTextLineHeight();
        var any = false;
        for (var i = 0; i < c->Size; i++)
        {
            var it = c->GetInventorySlot(i);
            if (ItemSlots.IsEmpty(it) || ItemSlots.Row(it->GetBaseItemId()) is not { } row) continue;
            if (match != null && !match(row) && !row.Description.ExtractText().Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            any = true;
            var icon = lh * 2f;
            var h = icon + 12f * s;
            var pos = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton($"##key{i}", new Vector2(w, h));
            var hovered = ImGui.IsItemHovered() && !editor;
            var dl = ImGui.GetWindowDrawList();
            if (hovered) dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(p.SurfaceHover), 8f * s);
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(row.Icon));
            var ip = pos + new Vector2(6f * s, 6f * s);
            dl.AddImage(tex.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One);
            var tx = ip.X + icon + 10f * s;
            var qty = it->GetQuantity();
            var name = row.Name.ExtractText() + (qty > 1 ? $" × {qty}" : "");
            dl.AddText(new Vector2(tx, ip.Y), Theme.U32(p.Text), Widgets.Ellipsize(name, pos.X + w - tx - 6f * s));
            var desc = row.Description.ExtractText().Replace('\n', ' ');
            dl.AddText(new Vector2(tx, ip.Y + lh + 2f * s), Theme.U32(p.TextDim), Widgets.Ellipsize(desc, pos.X + w - tx - 6f * s));
            if (hovered)
            {
                if (C.DoubleClickUse && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) ItemSlots.Use(new SlotRef(InventoryType.KeyItems, i));
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) Journal.JournalItems.Pin(row.RowId);
                Journal.JournalItems.Tooltip(row.RowId, scale, null);
            }
        }

        if (!any) ImGui.TextColored(p.TextDim, Loc.T(search.Active ? "Keine Treffer." : "Keine Schlüsselgegenstände."));
    }

    public override IEnumerable<PanelGroup> Groups()
    {
        yield return new PanelGroup("char.key", FontAwesomeIcon.Key, "Schlüsselgegenstände", () =>
        {
            var l = C.KeyItemsLayout;
            if (!Widgets.Choice("Darstellung", "keylayout", ref l, Loc.T(new[] { "Liste mit Beschreibung", "Raster" }))) return false;
            C.KeyItemsLayout = l;
            return true;
        }, PanelGroups.Copy(() => C, () => new CharacterSettings(), nameof(CharacterSettings.KeyItemsLayout)), null, true);
        yield return CharacterUi.SlotGroup();
    }
}
