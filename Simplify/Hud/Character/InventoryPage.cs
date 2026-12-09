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

/// <summary>Inventar: vier Taschen (einzeln oder als eine Liste), Satteltasche, Kristalle und Gil.</summary>
public sealed unsafe class InventoryPage : CharPage
{
    public static readonly InventoryType[] Bags = { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 };
    private static readonly InventoryType[] Saddle = { InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2 };

    /// <summary>Fenster, die das Original-Inventar selbst mit öffnen (Händler, Übergabe, Gehilfen …): dann nicht umleiten.</summary>
    public static readonly string[] Companions =
    {
        "Shop", "ShopExchangeItem", "ShopExchangeCurrency", "ShopExchangeCoin", "InclusionShop", "GrandCompanySupplyList", "GrandCompanyExchange",
        "InventoryRetainer", "InventoryRetainerLarge", "RetainerGrid0", "RetainerSellList", "RetainerSell", "Trade", "Request", "ItemSearch",
        "SalvageItemSelector", "MateriaAttach", "Repair", "HWDSupply", "CollectablesShop", "FreeCompanyChest", "InventoryBuddy", "InventoryBuddy2",
        "MiragePrismPrismBox", "Cabinet", "CabinetWithdraw", "TripleTriadCoinExchange", "LetterEditor", "ReconstructionBox", "ItemFinder",
        "MiragePrismMiragePlate", "ShopCard", "SkyIslandExchange", "ContentsTradeIn",
    };

    private readonly CharSearch search = new();
    public override string Query { get => search.Text; set => search.Text = value; }

    public override int? CountMatches()
    {
        var n = 0;
        foreach (var bag in Bags)
        {
            var c = ItemSlots.Container(bag);
            if (c == null || !c->IsLoaded) continue;
            for (var i = 0; i < c->Size; i++)
            {
                var it = c->GetInventorySlot(i);
                if (!ItemSlots.IsEmpty(it) && ItemSlots.Row(it->GetBaseItemId()) is { } r && search.Match(r)) n++;
            }
        }

        return n;
    }
    private float measuredFooter;
    private (bool, float, float, float) measuredKey;
    private int tab; // 0 = Inventar, 1 = Kristalle, 2 = Satteltasche

    public override string Id => "inventory";
    public override string Label => "Inventar";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Briefcase;
    public override Vector2 DefaultSize => new(540f, 640f);
    public override Vector2 MinSize => new(300f, 260f);
    public override string Info => "Taschen mit Suche, Kristalle und Gil; Doppelklick benutzt, Rechtsklick öffnet das Spielmenü, Ziehen verschiebt";
    public override string[] Commands => new[] { "Inventory" };
    public override DalamudAgentId[] Agents => new[] { DalamudAgentId.Inventory };
    // Das Inventar besteht aus mehreren Addons: Rahmen (Inventory/Large/Expansion) plus eigene Raster-Addons für Taschen,
    // Kristalle und Ereignis-Gegenstände. Fehlen die Raster hier, spielen sie beim Öffnen kurz ihre Einblendanimation ab.
    public override string[] Addons => new[]
    {
        "Inventory", "InventoryLarge", "InventoryExpansion",
        "InventoryGrid", "InventoryGrid0", "InventoryGrid1", "InventoryGrid2", "InventoryGrid3",
        "InventoryGrid0E", "InventoryGrid1E", "InventoryGrid2E", "InventoryGrid3E",
        "InventoryCrystalGrid", "InventoryEventGrid0", "InventoryEventGrid1", "InventoryEventGrid2",
        "InventoryEventGrid0E", "InventoryEventGrid1E", "InventoryEventGrid2E",
    };

    public override float DrawHeaderCenter(float x, float right, float mid, float s) => search.Draw(Id, x, right, mid, s);

    private float Estimate(float s)
    {
        var h = 0f;
        if (C.ShowGil) h += MathF.Max(Game.SharedChips.Height(Game.ChipKind.Money, s), Game.SharedChips.Height(Game.ChipKind.Inventory, s)) + 16f * s;
        return h;
    }

    private static bool SaddleAvailable()
    {
        var c = ItemSlots.Container(InventoryType.SaddleBag1);
        return c != null && c->IsLoaded && c->Size > 0;
    }

    public override void Draw(float s, bool editor, float scale)
    {
        var p = Theme.P;
        // Unterreiter: Inventar, Kristalle, Satteltasche (je nach Einstellung)
        if (tab == 1 && !C.ShowCrystals || tab == 2 && !C.ShowSaddlebag) tab = 0;
        // Gamecontroller: L2/R2 wechseln die Unterreiter
        if (!editor && Gamepad.TakeTab(out var padSub, 2))
        {
            var padTabs = new List<int> { 0 };
            if (C.ShowCrystals) padTabs.Add(1);
            if (C.ShowSaddlebag) padTabs.Add(2);
            tab = padTabs[Gamepad.Cycle(Math.Max(0, padTabs.IndexOf(tab)), padTabs.Count, padSub)];
        }

        if (C.ShowCrystals || C.ShowSaddlebag)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f * s, 6f * s));
            if (GameWindow.Chip(Loc.T("Inventar"), tab == 0, s, "##invtab0")) tab = 0;
            if (C.ShowCrystals)
            {
                ImGui.SameLine();
                if (GameWindow.Chip(Loc.T("Kristalle"), tab == 1, s, "##invtab1")) tab = 1;
            }

            if (C.ShowSaddlebag)
            {
                ImGui.SameLine();
                if (GameWindow.Chip(Loc.T("Satteltasche"), tab == 2, s, "##invtab2")) tab = 2;
            }

            ImGui.PopStyleVar();
            ImGui.Dummy(new Vector2(0, 2f * s));
        }

        // Fußzeile (Kristalle, Gil) unten festhalten: Höhe aus dem letzten Bild gemessen, nur die Feldliste scrollt
        var key = (C.ShowGil, C.SlotSize, C.SlotGap, s);
        var footerH = measuredKey.Equals(key) ? measuredFooter : Estimate(s);
        var avail = ImGui.GetContentRegionAvail();
        using (var child = Dalamud.Interface.Utility.Raii.ImRaii.Child("##invgrid", new Vector2(avail.X, MathF.Max(60f * s, avail.Y - footerH)), false))
        {
            if (child.Success)
            {
                if (tab == 0) DrawBags(Bags, s, editor, true, "Tasche");
                else if (tab == 1) DrawCrystals(s, editor);
                else if (!SaddleAvailable())
                {
                    ImGui.Dummy(new Vector2(0, 8f * s));
                    ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                    ImGui.PushTextWrapPos(0f);
                    ImGui.TextUnformatted(Loc.T("Die Satteltasche ist erst sichtbar, nachdem sie in dieser Sitzung einmal im Spiel geöffnet wurde (Chocobo-Satteltasche)."));
                    ImGui.PopTextWrapPos();
                    ImGui.PopStyleColor();
                }
                else
                {
                    var list = new List<InventoryType> { InventoryType.SaddleBag1, InventoryType.SaddleBag2 };
                    var prem = ItemSlots.Container(InventoryType.PremiumSaddleBag1);
                    if (prem != null && prem->IsLoaded && prem->Size > 0) list.AddRange(new[] { InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2 });
                    DrawBags(list.ToArray(), s, editor, false, "Satteltasche");
                }

            }
        }

        var y0 = ImGui.GetCursorPosY();
        if (C.ShowGil) DrawGilLine(s, tab == 2 ? Saddle : Bags);
        // gemessene Höhe inkl. Zeilenabstand vor der Fußzeile
        measuredFooter = ImGui.GetCursorPosY() - y0 + ImGui.GetStyle().ItemSpacing.Y;
        measuredKey = key;
    }

    private void DrawBags(InventoryType[] bags, float s, bool editor, bool allowMove, string name)
    {
        var slot = C.SlotSize * s;
        var gap = C.SlotGap * s;
        var avail = ImGui.GetContentRegionAvail().X;
        var match = search.Active ? search.Match : (Func<Lumina.Excel.Sheets.Item, bool>?)null;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap, gap));
        if (C.InventoryLayout == 1)
        {
            // Eine durchgehende Liste
            var cols = Math.Max(1, (int)((avail + gap) / (slot + gap)));
            var n = 0;
            foreach (var bag in bags)
            {
                var c = ItemSlots.Container(bag);
                if (c == null || !c->IsLoaded) continue;
                for (var i = 0; i < c->Size; i++)
                {
                    if (n % cols != 0) ImGui.SameLine();
                    ItemSlots.Draw(new SlotRef(bag, i), s, editor, allowMove, match);
                    n++;
                }
            }
        }
        else
        {
            // Taschen einzeln (5 Spalten), so viele nebeneinander wie Platz ist
            const int cols = 5;
            var bagW = cols * slot + (cols - 1) * gap;
            var bagGap = 14f * s;
            var perRow = Math.Max(1, (int)((avail + bagGap) / (bagW + bagGap)));
            for (var b = 0; b < bags.Length; b++)
            {
                var c = ItemSlots.Container(bags[b]);
                if (c == null || !c->IsLoaded) continue;
                if (b % perRow != 0) ImGui.SameLine(0, bagGap);
                ImGui.BeginGroup();
                var (used, size) = ItemSlots.Count(bags[b]);
                var title = $"{Loc.T(name)} {b + 1}";
                var cnt = $"{used}/{size}";
                var pos = ImGui.GetCursorScreenPos();
                var dl = ImGui.GetWindowDrawList();
                dl.AddText(pos, Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), title.ToUpperInvariant());
                var cs = ImGui.CalcTextSize(cnt);
                dl.AddText(new Vector2(pos.X + bagW - cs.X, pos.Y), Theme.U32(Theme.P.TextDim), cnt);
                ImGui.Dummy(new Vector2(bagW, ImGui.GetTextLineHeight()));
                for (var i = 0; i < c->Size; i++)
                {
                    if (i % cols != 0) ImGui.SameLine();
                    ItemSlots.Draw(new SlotRef(bags[b], i), s, editor, allowMove, match);
                }

                ImGui.EndGroup();
                if (b % perRow == perRow - 1) ImGui.Dummy(new Vector2(0, 4f * s));
            }
        }

        ImGui.PopStyleVar();
    }

    private static readonly string[] Elements = { "Feuer", "Eis", "Wind", "Erde", "Blitz", "Wasser" };

    private void DrawCrystals(float s, bool editor)
    {
        var size = C.SlotSize;
        var gap = C.SlotGap * s;
        ImGui.Dummy(new Vector2(0, 4f * s));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap, gap));
        // Behälter „Crystals“: 0–5 Scherben, 6–11 Kristalle, 12–17 Ballungen (Feuer, Eis, Wind, Erde, Blitz, Wasser)
        var titles = new[] { "Scherben", "Kristalle", "Ballungen" };
        for (var row = 0; row < 3; row++)
        {
            ImGui.PopStyleVar();
            GameWindow.SectionTitle(Loc.T(titles[row]), s);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap, gap));
            for (var e = 0; e < 6; e++)
            {
                if (e > 0) ImGui.SameLine();
                ItemSlots.Draw(new SlotRef(InventoryType.Crystals, row * 6 + e), s, editor, false, null, size);
            }
        }

        ImGui.PopStyleVar();
    }

    /// <summary>Fußzeile: Gil links, Belegung rechts, beide als geteilte Komponente (Game.SharedChips/ChipDraw, überall gleich).</summary>
    private static void DrawGilLine(float s, InventoryType[] bags)
    {
        ImGui.Dummy(new Vector2(0, 4f * s));
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var dl = ImGui.GetWindowDrawList();
        var ui = Plugin.Configuration.GameUi;
        var gil = Game.ChipDraw.Draw(dl, pos, Game.ChipKind.Money, ui.Money, Game.SharedChips.Height(Game.ChipKind.Money, s));
        var used = 0;
        var size = 0;
        foreach (var b in bags)
        {
            var (u, n) = ItemSlots.Count(b);
            used += u;
            size += n;
        }

        var h = gil.Y;
        if (size > 0)
        {
            var text = $"{used}/{size}";
            var ih = Game.SharedChips.Height(Game.ChipKind.Inventory, s);
            var m = Game.ChipDraw.Measure(Game.ChipKind.Inventory, ui.Inventory, ih, text);
            var at = new Vector2(pos.X + w - m.X, pos.Y + MathF.Max(0f, (gil.Y - m.Y) / 2f));
            Game.ChipDraw.Draw(dl, at, Game.ChipKind.Inventory, ui.Inventory, ih, text);
            if (ImGui.IsMouseHoveringRect(at, at + m)) SharedUi.Widgets.Tooltip(string.Format(Loc.T("{0} von {1} Plätzen belegt"), used, size));
            h = MathF.Max(h, m.Y);
        }

        ImGui.Dummy(new Vector2(w, h));
    }

    public override IEnumerable<PanelGroup> Groups()
    {
        yield return new PanelGroup("char.inv", FontAwesomeIcon.Briefcase, "Inventar", () =>
        {
            var changed = false;
            var l = C.InventoryLayout;
            if (Widgets.Choice("Anordnung", "invlayout", ref l, Loc.T(new[] { "Taschen einzeln", "Eine Liste" })))
            {
                C.InventoryLayout = l;
                changed = true;
            }

            var v = C.ShowCrystals;
            if (Widgets.Toggle("Reiter Kristalle", ref v, "Scherben, Kristalle und Ballungen als eigener Reiter neben dem Inventar.")) { C.ShowCrystals = v; changed = true; }
            v = C.ShowGil;
            if (Widgets.Toggle("Gil und belegte Plätze zeigen", ref v)) { C.ShowGil = v; changed = true; }
            v = C.ShowSaddlebag;
            if (Widgets.Toggle("Reiter Satteltasche", ref v, "Zeigt die Chocobo-Satteltasche (nur lesen), sobald sie in dieser Sitzung einmal geöffnet war.")) { C.ShowSaddlebag = v; changed = true; }
            return changed;
        }, PanelGroups.Copy(() => C, () => new CharacterSettings(), nameof(CharacterSettings.InventoryLayout), nameof(CharacterSettings.ShowCrystals),
                            nameof(CharacterSettings.ShowGil), nameof(CharacterSettings.ShowSaddlebag)), null, true);
        // Geteilte Komponenten (gleiche Gruppe wie im Element „Gil“, in der Hauptmenüleiste und in der kombinierten Leiste)
        yield return Game.SharedChips.Group(Game.ChipKind.Money, () => C.ShowGil);
        yield return Game.SharedChips.Group(Game.ChipKind.Inventory, () => C.ShowGil);
        yield return CharacterUi.SlotGroup();
    }
}
