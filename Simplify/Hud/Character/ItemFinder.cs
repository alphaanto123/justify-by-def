using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Simplify.Hud.GameWindows;

namespace Simplify.Hud.Character;

/// <summary>
/// Ersatz für die Gegenstandssuche des Spiels („ItemFinder“, aus dem Rechtsklick-Menü; was hinter Simplify-
/// Fenstern landen könnte, wird ersetzt). Solange ein Simplify-Fenster offen ist, wird das Spielfenster versteckt und
/// geschlossen; stattdessen listet dieses Fenster, wo der Gegenstand liegt – in allem, was das Spiel gerade geladen hat
/// (Inventar, Arsenal, Ausrüstung, Kristalle, Satteltasche, geöffneter Gehilfe).
/// </summary>
public sealed unsafe class ItemFinder : Window
{
    private const string Addon = "ItemFinder";
    private static ItemFinder? instance;
    /// <summary>Zuletzt per Rechtsklick-Menü gewählter Gegenstand (Basis-Id).</summary>
    public static uint LastItem;

    private uint itemId;
    private readonly List<(string Place, uint Count, bool Hq)> results = new();

    private static readonly (InventoryType[] Types, string Name)[] Places =
    {
        (new[] { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 }, "Inventar"),
        (new[] { InventoryType.EquippedItems }, "Angelegt"),
        (new[]
        {
            InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody, InventoryType.ArmoryHands,
            InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar, InventoryType.ArmoryNeck, InventoryType.ArmoryWrist,
            InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal,
        }, "Arsenal"),
        (new[] { InventoryType.Crystals }, "Kristalle"),
        (new[] { InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2 }, "Satteltasche"),
        (new[]
        {
            InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
            InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7, InventoryType.RetainerEquippedItems,
            InventoryType.RetainerCrystals, InventoryType.RetainerMarket,
        }, "Gehilfe (geöffnet)"),
    };

    private ItemFinder() : base("###SimplifyItemFinder", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings)
    {
        RespectCloseHotkey = true;
    }

    public static void Init(WindowSystem ws)
    {
        if (instance != null) return;
        instance = new ItemFinder();
        ws.AddWindow(instance);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Addon, OnPreDraw);
    }

    public static void Dispose(WindowSystem ws)
    {
        if (instance == null) return;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Addon, OnPreDraw);
        ws.RemoveWindow(instance);
        instance = null;
    }

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        if (instance == null || !GameWindow.AnyOpen || LastItem == 0) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null) return;
        addon->IsVisible = false;
        var id = LastItem;
        LastItem = 0;
        Plugin.Framework.RunOnTick(() =>
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Addon).Address;
            if (a != null) a->Close(true);
        });
        instance.Show(id);
    }

    /// <summary>Suche für einen Gegenstand öffnen.</summary>
    public void Show(uint id)
    {
        itemId = id;
        Refresh();
        IsOpen = true;
        WindowName = $"{Loc.T("Gegenstandssuche")}###SimplifyItemFinder";
    }

    private void Refresh()
    {
        results.Clear();
        var im = InventoryManager.Instance();
        if (im == null) return;
        foreach (var (types, name) in Places)
        {
            uint nq = 0, hq = 0;
            foreach (var t in types)
            {
                var c = im->GetInventoryContainer(t);
                if (c == null || !c->IsLoaded) continue;
                for (var i = 0; i < c->Size; i++)
                {
                    var it = c->GetInventorySlot(i);
                    if (it == null || it->GetBaseItemId() != itemId) continue;
                    if (it->IsHighQuality()) hq += (uint)it->GetQuantity();
                    else nq += (uint)it->GetQuantity();
                }
            }

            if (nq > 0) results.Add((name, nq, false));
            if (hq > 0) results.Add((name, hq, true));
        }
    }

    public override void PreDraw()
    {
        ImGui.SetNextWindowPos(ImGui.GetIO().DisplaySize / 2f, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
    }

    public override void Draw()
    {
        var s = ImGuiHelpers.GlobalScale;
        using var font = TextRenderer.PushUi(1f);
        var p = Theme.P;
        var row = ItemSlots.Row(itemId);
        if (row is { } item)
        {
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(item.Icon));
            ImGui.Image(tex.Handle, new Vector2(36f * s));
            ImGui.SameLine(0, 10f * s);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Journal.JournalItems.RarityColor(item.Rarity), item.Name.ExtractText());
        }

        ImGui.Dummy(new Vector2(320f * s, 4f * s));
        if (results.Count == 0)
        {
            ImGui.TextColored(p.TextDim, Loc.T("Nirgends gefunden (in dem, was das Spiel gerade geladen hat)."));
        }
        else
        {
            foreach (var (place, count, hq) in results)
            {
                ImGui.TextUnformatted(Loc.T(place) + (hq ? " " : ""));
                var t = count.ToString("N0", Loc.Culture);
                ImGui.SameLine(320f * s - ImGui.CalcTextSize(t).X);
                ImGui.TextColored(Theme.Accent, t);
            }
        }

        ImGui.Dummy(new Vector2(0, 4f * s));
        ImGui.PushTextWrapPos(320f * s);
        ImGui.TextColored(p.TextDim, Loc.T("Gehilfen, Kommode und Glamourtruhe nur, solange sie im Spiel geöffnet sind."));
        ImGui.PopTextWrapPos();
        if (SharedUi.Widgets.Button(Loc.T("Aktualisieren") + "##ifr")) Refresh();
        ImGui.SameLine();
        if (SharedUi.Widgets.Button(Loc.T("Schließen") + "##ifc")) IsOpen = false;
    }
}
