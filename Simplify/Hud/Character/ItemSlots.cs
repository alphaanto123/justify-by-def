using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace Simplify.Hud.Character;

/// <summary>Ein Platz in einem Spielbehälter.</summary>
public readonly record struct SlotRef(InventoryType Type, int Slot);

/// <summary>
/// Gegenstandsfelder für Inventar, Arsenal, Charakter und Schlüsselgegenstände: Symbol (HQ-Variante), Menge, Seltenheitsrahmen,
/// Tooltip (Gegenstandskarte des Journals), Doppelklick = benutzen/anlegen, Rechtsklick = Kontextmenü des Spiels,
/// Ziehen und Ablegen = verschieben (InventoryManager.MoveItemSlot, wie das Spiel).
/// </summary>
public static unsafe class ItemSlots
{
    private static SlotRef? drag;
    private static Vector2 dragFrom;
    private static bool dragActive;
    private static uint dragIcon;
    private static bool dragHq;
    private static SlotRef? dropTarget;
    /// <summary>Gegenstand, der im aktuellen Bild überfahren wird (Tooltip wird nach dem Raster gezeichnet).</summary>
    private static (uint ItemId, string? Hint, bool Hq)? hovered;

    private static CharacterSettings C => Plugin.Configuration.Character;

    public static InventoryContainer* Container(InventoryType t)
    {
        var im = InventoryManager.Instance();
        return im == null ? null : im->GetInventoryContainer(t);
    }

    public static InventoryItem* Get(InventoryType t, int slot)
    {
        var c = Container(t);
        if (c == null || !c->IsLoaded || slot < 0 || slot >= c->Size) return null;
        return c->GetInventorySlot(slot);
    }

    public static bool IsEmpty(InventoryItem* it) => it == null || it->IsEmpty() || it->GetBaseItemId() == 0;

    public static Item? Row(uint baseId) =>
        baseId == 0 ? null : Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(baseId);

    /// <summary>Belegte Plätze eines Behälters.</summary>
    public static (int Used, int Size) Count(InventoryType t)
    {
        var c = Container(t);
        if (c == null || !c->IsLoaded) return (0, 0);
        var used = 0;
        for (var i = 0; i < c->Size; i++)
            if (!IsEmpty(c->GetInventorySlot(i))) used++;
        return (used, c->Size);
    }

    /// <summary>Ein Feld zeichnen. <paramref name="match"/> = Suchtreffer (sonst abgedunkelt). Gibt true zurück, wenn ein Gegenstand darin liegt.</summary>
    public static bool Draw(SlotRef r, float s, bool editor, bool allowMove, Func<Item, bool>? match = null, float? sizeOverride = null,
                            uint placeholderIcon = 0)
    {
        var p = Theme.P;
        var size = (sizeOverride ?? C.SlotSize) * s;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        ImGui.InvisibleButton($"##slot{(int)r.Type}_{r.Slot}", new Vector2(size));
        var isHovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && !editor;
        var rounding = 6f * s;
        dl.AddRectFilled(pos, pos + new Vector2(size), Theme.U32(Theme.Alpha(p.Surface, 0.85f)), rounding);

        var it = Get(r.Type, r.Slot);
        var empty = IsEmpty(it);
        Item? row = empty ? null : Row(it->GetBaseItemId());
        var dim = row != null && match != null && !match(row.Value);
        var beingDragged = drag == r && dragActive;

        if (row is { } item)
        {
            var hq = it->IsHighQuality() && C.ShowHq;
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(item.Icon, hq));
            var pad = 3f * s;
            var tint = dim || beingDragged ? Theme.U32(new Vector4(1, 1, 1, 0.25f)) : 0xFFFFFFFFu;
            dl.AddImageRounded(tex.Handle, pos + new Vector2(pad), pos + new Vector2(size - pad), Vector2.Zero, Vector2.One, tint, rounding * 0.7f);
            if (C.RarityBorder && item.Rarity > 1 && !dim)
                dl.AddRect(pos, pos + new Vector2(size), Theme.U32(Theme.Alpha(Journal.JournalItems.RarityColor(item.Rarity), 0.85f)), rounding, ImDrawFlags.None, 1.5f * s);
            var qty = it->GetQuantity();
            if (qty > 1 && !dim)
            {
                using (TextRenderer.PushUi(0.78f, TextFont.Meidinger))
                {
                    var t = qty.ToString("N0", Loc.Culture);
                    var ts = ImGui.CalcTextSize(t);
                    var tp = pos + new Vector2(size - ts.X - 3f * s, size - ts.Y - 1f * s);
                    dl.AddText(tp + new Vector2(1, 1), 0xC0000000, t);
                    dl.AddText(tp, 0xFFFFFFFF, t);
                }
            }

            // HQ-Zeichen oben links
            if (hq && !dim)
            {
                using (TextRenderer.PushUi(0.8f, TextFont.Axis))
                {
                    var hqText = "\uE03C";
                    var hp = pos + new Vector2(3f * s, 1f * s);
                    dl.AddText(hp + new Vector2(1, 1), 0xC0000000, hqText);
                    dl.AddText(hp, 0xFFFFFFFF, hqText);
                }
            }

            // Geistesbindung 100 %: kleiner Punkt oben rechts
            if (item.EquipSlotCategory.RowId != 0 && it->GetSpiritbondOrCollectability() >= 10000 && !it->IsCollectable())
                dl.AddCircleFilled(pos + new Vector2(size - 6f * s, 6f * s), 3.5f * s, Theme.U32(new Vector4(0.45f, 0.85f, 1f, 1f)));
        }
        else if (placeholderIcon != 0)
        {
            var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(placeholderIcon));
            var pad = size * 0.2f;
            dl.AddImage(tex.Handle, pos + new Vector2(pad), pos + new Vector2(size - pad), Vector2.Zero, Vector2.One, Theme.U32(new Vector4(1, 1, 1, 0.3f)));
        }

        // Bessere Ausrüstung verfügbar: grüner Pfeil am Platz bzw. am besseren Gegenstand
        if (!dim && !beingDragged && (r.Type == InventoryType.EquippedItems ? GearUpgrade.SlotHasUpgrade(r.Slot) : row != null && GearUpgrade.IsUpgrade(r.Type, r.Slot)))
            GearUpgrade.DrawArrow(dl, pos, size, s);

        if (isHovered)
            dl.AddRect(pos, pos + new Vector2(size), Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), rounding, ImDrawFlags.None, 1.5f * s);

        if (editor) return row != null;

        // ---- Ziehen und Ablegen ----
        if (allowMove && C.AllowMove)
        {
            if (row != null && ImGui.IsItemActivated())
            {
                drag = r;
                dragFrom = ImGui.GetMousePos();
                dragActive = false;
                dragIcon = row.Value.Icon;
                dragHq = it->IsHighQuality();
            }

            if (isHovered && drag != null && drag != r && dragActive)
            {
                dropTarget = r;
                dl.AddRect(pos, pos + new Vector2(size), Theme.U32(Theme.Accent), rounding, ImDrawFlags.None, 2.5f * s);
            }
        }

        if (row != null && isHovered && !dragActive)
        {
            // Doppelklick = benutzen bzw. anlegen
            if (C.DoubleClickUse && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) Use(r);
            else if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                if (ImGui.GetIO().KeyShift) Journal.JournalItems.Pin(row.Value.RowId);
                else OpenContextMenu(r);
            }

            hovered = (row.Value.RowId, Loc.T(C.DoubleClickUse ? "Doppelklick: benutzen · Rechtsklick: Menü" : "Rechtsklick: Menü"),
                       C.ShowHq && it->IsHighQuality());
        }

        return row != null;
    }

    /// <summary>Am Ende eines Fensters aufrufen: Tooltip zeichnen, Ziehen abschließen, Symbol am Mauszeiger.</summary>
    public static void EndFrame(float scale)
    {
        SlotMenu.Draw(scale);
        GearPicker.Draw(scale);
        if (drag is { } d)
        {
            if (!dragActive && ImGui.IsMouseDown(ImGuiMouseButton.Left) && Vector2.Distance(ImGui.GetMousePos(), dragFrom) > 6f) dragActive = true;
            if (dragActive)
            {
                var size = C.SlotSize * Theme.S * scale;
                var m = ImGui.GetMousePos();
                var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(dragIcon, dragHq));
                ImGui.GetForegroundDrawList().AddImage(tex.Handle, m - new Vector2(size / 2f), m + new Vector2(size / 2f), Vector2.Zero, Vector2.One,
                                                       Theme.U32(new Vector4(1, 1, 1, 0.85f)));
            }

            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (dragActive && dropTarget is { } t && t != d) Move(d, t);
                drag = null;
                dragActive = false;
            }
        }

        dropTarget = null;
        if (hovered is { } h && drag == null)
            Journal.JournalItems.Tooltip(h.ItemId, scale, h.Hint, h.Hq);
        hovered = null;
    }

    // ------------------------------------------------------------------ Aktionen (wie das Spiel)

    public static void Use(SlotRef r)
    {
        var it = Get(r.Type, r.Slot);
        if (IsEmpty(it)) return;
        try
        {
            var agent = AgentInventoryContext.Instance();
            if (agent != null) agent->UseItem(it->GetItemId(), r.Type, (uint)r.Slot, 0);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Gegenstand benutzen fehlgeschlagen");
        }
    }

    /// <summary>Spielmenü des Gegenstands, als eigenes Menü über dem Simplify-Fenster (siehe <see cref="SlotMenu"/>).</summary>
    public static void OpenContextMenu(SlotRef r) => SlotMenu.Open(r);

    public static void Move(SlotRef from, SlotRef to)
    {
        if (!CanMoveBetween(from.Type, to.Type)) return;
        try
        {
            var im = InventoryManager.Instance();
            if (im != null) im->MoveItemSlot(from.Type, (ushort)from.Slot, to.Type, (ushort)to.Slot, true);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Verschieben fehlgeschlagen");
        }
    }

    /// <summary>Nur innerhalb gleicher Behälterarten verschieben (Taschen untereinander, Arsenal-Fach in sich).</summary>
    public static bool CanMoveBetween(InventoryType a, InventoryType b)
    {
        static bool Bag(InventoryType t) => t is InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4;
        if (Bag(a) && Bag(b)) return true;
        return a == b && a != InventoryType.EquippedItems && a != InventoryType.Currency && a != InventoryType.Crystals;
    }
}
