using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace Simplify.Hud.Character;

/// <summary>
/// Bessere Ausrüstung erkennen: Teile im Arsenal oder in den Taschen, die die aktuelle Klasse tragen kann und deren
/// Gegenstandsstufe über der des angelegten Teils liegt (leerer Platz = jedes tragbare Teil). Markierung: grüner Pfeil
/// nach oben am Ausrüstungsplatz und am besseren Gegenstand. Abschaltbar über cfg.Character.ShowUpgrades.
/// </summary>
public static unsafe class GearUpgrade
{
    private static readonly HashSet<int> SlotsWithUpgrade = new();
    private static readonly HashSet<(InventoryType, int)> Better = new();
    private static long nextScan;

    private static readonly InventoryType[] Sources =
    {
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
    };

    private static bool On => Plugin.Configuration.Character.ShowUpgrades;

    /// <summary>Liegt für diesen Ausrüstungsplatz (0 Waffe … 12 Ring) etwas Besseres bereit?</summary>
    public static bool SlotHasUpgrade(int equipSlot)
    {
        if (!On) return false;
        Refresh();
        return SlotsWithUpgrade.Contains(equipSlot);
    }

    /// <summary>Ist dieser Gegenstand (Arsenal/Tasche) besser als das Angelegte?</summary>
    public static bool IsUpgrade(InventoryType type, int slot)
    {
        if (!On || type == InventoryType.EquippedItems) return false;
        Refresh();
        return Better.Contains((type, slot));
    }

    /// <summary>Plätze, in die der Gegenstand passt (erster Platz bei Mehrfachbelegung; Ringe: beide).</summary>
    private static List<int> Targets(Item it)
    {
        var list = new List<int>();
        if (!it.EquipSlotCategory.IsValid || it.EquipSlotCategory.RowId == 0) return list;
        var c = it.EquipSlotCategory.Value;
        void Add(sbyte v, int slot)
        {
            if (v == 1) list.Add(slot);
        }

        Add(c.MainHand, 0); Add(c.OffHand, 1); Add(c.Head, 2); Add(c.Body, 3); Add(c.Gloves, 4);
        Add(c.Legs, 6); Add(c.Feet, 7); Add(c.Ears, 8); Add(c.Neck, 9); Add(c.Wrists, 10); Add(c.FingerR, 11); Add(c.FingerL, 12);
        if (list.Count > 1 && !(list.Contains(11) && list.Contains(12))) list.RemoveRange(1, list.Count - 1);
        return list;
    }

    private static void Refresh()
    {
        var now = Environment.TickCount64;
        if (now < nextScan) return;
        nextScan = now + 500;
        SlotsWithUpgrade.Clear();
        Better.Clear();
        try
        {
            var eq = new uint[13];
            var twoHanded = false;
            for (var s = 0; s < 13; s++)
            {
                var e = ItemSlots.Get(InventoryType.EquippedItems, s);
                if (ItemSlots.IsEmpty(e) || ItemSlots.Row(e->GetBaseItemId()) is not { } r) continue;
                eq[s] = r.LevelItem.RowId;
                if (s == 0 && r.EquipSlotCategory.IsValid && r.EquipSlotCategory.Value.OffHand == -1) twoHanded = true;
            }

            foreach (var type in Sources)
            {
                var c = ItemSlots.Container(type);
                if (c == null) continue;
                for (var i = 0; i < c->Size; i++)
                {
                    var it = c->GetInventorySlot(i);
                    if (ItemSlots.IsEmpty(it) || ItemSlots.Row(it->GetBaseItemId()) is not { } row) continue;
                    var targets = Targets(row);
                    if (targets.Count == 0) continue;
                    if (targets[0] == 1 && twoHanded) continue;
                    if (!GearPicker.CanWear(row, out _)) continue;

                    // Ringe: gegen den schwächeren der beiden Ringplätze
                    var target = targets[0];
                    if (targets.Count == 2) target = eq[11] <= eq[12] ? 11 : 12;
                    if (row.LevelItem.RowId <= eq[target]) continue;
                    Better.Add((type, i));
                    SlotsWithUpgrade.Add(target);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Prüfung auf bessere Ausrüstung fehlgeschlagen");
        }
    }

    /// <summary>Grüner Pfeil nach oben unten links im Feld (pos/size = Feld in Bildschirmpunkten).</summary>
    public static void DrawArrow(ImDrawListPtr dl, Vector2 pos, float size, float s)
    {
        var r = MathF.Max(6f * s, size * 0.17f);
        var c = pos + new Vector2(r + 2f * s, size - r - 2f * s);
        dl.AddCircleFilled(c, r + 1f * s, 0xC0000000);
        dl.AddCircleFilled(c, r, Theme.U32(new Vector4(0.22f, 0.72f, 0.33f, 1f)));
        var w = r * 0.62f;
        var top = c + new Vector2(0, -r * 0.62f);
        dl.AddTriangleFilled(top, c + new Vector2(-w, 0), c + new Vector2(w, 0), 0xFFFFFFFF);
        dl.AddRectFilled(c + new Vector2(-w * 0.38f, -0.5f), c + new Vector2(w * 0.38f, r * 0.6f), 0xFFFFFFFF);
    }
}
