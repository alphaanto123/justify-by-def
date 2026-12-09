using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using Simplify.Hud.GameWindows;
using DalamudAgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Character;

/// <summary>Arsenal: Fächer links (mit Belegung), rechts angelegter Gegenstand des Fachs und alle Gegenstände darin.</summary>
public sealed unsafe class ArmouryPage : CharPage
{
    private static readonly (InventoryType Type, string Name, int Equipped)[] Tabs =
    {
        (InventoryType.ArmoryMainHand, "Waffen", 0),
        (InventoryType.ArmoryOffHand, "Schilde/Zweitwaffen", 1),
        (InventoryType.ArmoryHead, "Kopf", 2),
        (InventoryType.ArmoryBody, "Rumpf", 3),
        (InventoryType.ArmoryHands, "Hände", 4),
        (InventoryType.ArmoryLegs, "Beine", 6),
        (InventoryType.ArmoryFeets, "Füße", 7),
        (InventoryType.ArmoryEar, "Ohren", 8),
        (InventoryType.ArmoryNeck, "Hals", 9),
        (InventoryType.ArmoryWrist, "Handgelenke", 10),
        (InventoryType.ArmoryRings, "Ringe", 11),
        (InventoryType.ArmorySoulCrystal, "Seelenkristalle", 13),
    };

    private readonly CharSearch search = new();
    public override string Query { get => search.Text; set => search.Text = value; }
    public override int? CountMatches() => System.Linq.Enumerable.Sum(Tabs, t => CountHits(t.Type));

    public override string Id => "armoury";
    public override string Label => "Arsenal";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Shield;
    public override Vector2 DefaultSize => new(720f, 560f);
    public override Vector2 MinSize => new(460f, 320f);
    public override string Info => "Arsenal nach Fächern mit Suche; Doppelklick legt an, Rechtsklick öffnet das Spielmenü";
    public override string[] Commands => new[] { "Armoury Chest", "Armory Chest" };
    public override DalamudAgentId[] Agents => new[] { DalamudAgentId.ArmouryBoard };
    public override string[] Addons => new[] { "ArmouryBoard" };

    public override float DrawHeaderCenter(float x, float right, float mid, float s) => search.Draw(Id, x, right, mid, s);

    public override void Draw(float s, bool editor, float scale)
    {
        var p = Theme.P;
        var avail = ImGui.GetContentRegionAvail();
        var listW = MathF.Min(210f * s, avail.X * 0.4f);
        var tab = Math.Clamp(C.ArmouryTab, 0, Tabs.Length - 1);
        // Gamecontroller: L2/R2 wechseln das Fach
        if (!editor && Gamepad.TakeTab(out var padSub, 2))
        {
            tab = Gamepad.Cycle(tab, Tabs.Length, padSub);
            C.ArmouryTab = tab;
            Plugin.Configuration.Save();
        }

        // ---- Fächer ----
        using (var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("##armlist", new Vector2(listW, avail.Y), false))
        {
            if (child.Success)
            {
                for (var i = 0; i < Tabs.Length; i++)
                {
                    var t = Tabs[i];
                    var (used, size) = ItemSlots.Count(t.Type);
                    var hits = search.Active ? CountHits(t.Type) : -1;
                    if (TabRow(i, Loc.T(t.Name), hits >= 0 ? $"{hits}" : $"{used}/{size}", i == tab, hits == 0, t.Equipped, s, editor))
                    {
                        C.ArmouryTab = i;
                        Plugin.Configuration.Save();
                    }
                }
            }
        }

        ImGui.SameLine(0, 8f * s);
        var lx = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(lx, lx + new Vector2(1f, avail.Y), Theme.U32(p.Border));
        ImGui.Dummy(new Vector2(1f, avail.Y));
        ImGui.SameLine(0, 16f * s);

        // ---- Inhalt ----
        using (var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("##armgrid", new Vector2(ImGui.GetContentRegionAvail().X, avail.Y), false))
        {
            if (!child.Success) return;
            var cur = Tabs[tab];
            GameWindow.SectionTitle(Loc.T("Angelegt"), s);
            var eq = ItemSlots.Get(InventoryType.EquippedItems, cur.Equipped);
            ItemSlots.Draw(new SlotRef(InventoryType.EquippedItems, cur.Equipped), s, editor, false);
            if (!ItemSlots.IsEmpty(eq) && ItemSlots.Row(eq->GetBaseItemId()) is { } row)
            {
                ImGui.SameLine(0, 10f * s);
                ImGui.BeginGroup();
                ImGui.TextColored(row.Rarity > 1 ? Journal.JournalItems.RarityColor(row.Rarity) : p.Text, row.Name.ExtractText());
                ImGui.TextColored(p.TextDim, $"{Loc.T("Gst.")} {row.LevelItem.RowId}");
                ImGui.EndGroup();
            }

            ImGui.Dummy(new Vector2(0, 4f * s));
            var (used, size) = ItemSlots.Count(cur.Type);
            GameWindow.SectionTitle(Loc.T(cur.Name), s, $"{used}/{size}");
            var c = ItemSlots.Container(cur.Type);
            if (c == null || !c->IsLoaded) return;
            var slot = C.SlotSize * s;
            var gap = C.SlotGap * s;
            var cols = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + gap) / (slot + gap)));
            var match = search.Active ? search.Match : (Func<Lumina.Excel.Sheets.Item, bool>?)null;
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap, gap));
            for (var i = 0; i < c->Size; i++)
            {
                if (i % cols != 0) ImGui.SameLine();
                ItemSlots.Draw(new SlotRef(cur.Type, i), s, editor, true, match);
            }

            ImGui.PopStyleVar();
        }
    }

    private int CountHits(InventoryType t)
    {
        var c = ItemSlots.Container(t);
        if (c == null || !c->IsLoaded) return 0;
        var n = 0;
        for (var i = 0; i < c->Size; i++)
        {
            var it = c->GetInventorySlot(i);
            if (ItemSlots.IsEmpty(it)) continue;
            if (ItemSlots.Row(it->GetBaseItemId()) is { } r && search.Match(r)) n++;
        }

        return n;
    }

    private static bool TabRow(int i, string label, string right, bool selected, bool dim, int equippedSlot, float s, bool editor)
    {
        var p = Theme.P;
        var w = ImGui.GetContentRegionAvail().X;
        var lh = ImGui.GetTextLineHeight();
        var icon = lh * 1.5f;
        var h = icon + 10f * s;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##armtab{i}", new Vector2(w, h)) && !editor;
        var hovered = ImGui.IsItemHovered() && !editor;
        var dl = ImGui.GetWindowDrawList();
        if (selected)
        {
            dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(Theme.Accent, 0.18f)), 8f * s);
            dl.AddRectFilled(pos + new Vector2(0, 7f * s), pos + new Vector2(3f * s, h - 7f * s), Theme.U32(Theme.Accent), 2f * s);
        }
        else if (hovered) dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(p.SurfaceHover), 8f * s);

        // Symbol: angelegter Gegenstand des Fachs
        var it = ItemSlots.Get(InventoryType.EquippedItems, equippedSlot);
        var ip = pos + new Vector2(8f * s, 5f * s);
        if (!ItemSlots.IsEmpty(it) && ItemSlots.Row(it->GetBaseItemId()) is { } row)
        {
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(row.Icon));
            dl.AddImageRounded(tex.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One, dim ? 0x50FFFFFFu : 0xFFFFFFFFu, 4f * s);
        }
        else dl.AddRectFilled(ip, ip + new Vector2(icon), Theme.U32(p.Surface), 4f * s);

        var rs = ImGui.CalcTextSize(right);
        var tx = ip.X + icon + 8f * s;
        var col = dim ? p.TextDim : p.Text;
        dl.AddText(new Vector2(tx, pos.Y + (h - lh) / 2f), Theme.U32(col), Widgets.Ellipsize(label, w - (tx - pos.X) - rs.X - 14f * s));
        dl.AddText(new Vector2(pos.X + w - rs.X - 8f * s, pos.Y + (h - lh) / 2f), Theme.U32(p.TextDim), right);
        return clicked;
    }

    public override IEnumerable<PanelGroup> Groups()
    {
        yield return CharacterUi.SlotGroup();
    }
}
