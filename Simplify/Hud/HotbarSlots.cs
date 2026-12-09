using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace Simplify.Hud;

/// <summary>
/// Zeichnet und bedient einzelne Slots der Kommandoleisten. Die Daten kommen direkt aus dem
/// RaptureHotbarModule des Spiels; ausgelöst wird über dieselbe Funktion wie beim Klick auf die Originalleiste.
/// </summary>
public static unsafe class HotbarSlots
{
    private static readonly Vector4 ProcColor = new(1f, 0.82f, 0.35f, 1f);
    private static readonly Dictionary<(RaptureHotbarModule.HotbarSlotType, uint), int> IconCache = new();
    private static double iconCacheTime;

    private static Configuration Cfg => Plugin.Configuration;
    private static float S => HudScale.S;

    /// <summary>Eine Leiste als Raster zeichnen. Gibt die Größe zurück.</summary>
    public static Vector2 DrawBar(ImDrawListPtr dl, Vector2 origin, int bar, int columns, bool layout)
    {
        var look = Cfg.SlotsFor(bar);
        var size = look.SlotSize * S;
        var sp = look.SlotSpacing * S;
        columns = Math.Clamp(columns, 1, 12);
        var rows = (12 + columns - 1) / columns;
        for (var i = 0; i < 12; i++)
        {
            var c = i % columns;
            var r = i / columns;
            Draw(dl, origin + new Vector2(c * (size + sp), r * (size + sp)), size, (uint)bar, (uint)i, layout);
        }

        return new Vector2(columns * size + (columns - 1) * sp, rows * size + (rows - 1) * sp);
    }

    public static void Draw(ImDrawListPtr dl, Vector2 pos, float size, uint bar, uint index, bool layout)
    {
        var cfg = Cfg;
        var look = cfg.SlotsFor((int)bar);
        var rounding = size * Math.Clamp(look.SlotRounding, 0f, 0.5f);
        var end = pos + new Vector2(size);
        var mod = RaptureHotbarModule.Instance();
        var slot = mod != null ? mod->GetSlotById(bar, index) : null;

        if (slot == null || slot->IsEmpty)
        {
            if (look.ShowEmptySlots || layout || Menus.MenuExec.Dragging)
            {
                dl.AddRectFilled(pos, end, Theme.U32(new Vector4(0.05f, 0.06f, 0.08f, 0.35f)), rounding);
                dl.AddRect(pos, end, Theme.U32(new Vector4(1, 1, 1, 0.07f)), rounding);
            }

            // Leere Felder nehmen gezogene Kommandos ebenfalls an
            if (!layout) Menus.MenuExec.DropTarget(dl, pos, size, bar, index);
            return;
        }

        // Typ und ID bestimmen; Aktionen auf die aktuell gültige (Kombo, Upgrades) umrechnen
        var am = ActionManager.Instance();
        var type = slot->CommandType;
        var id = slot->CommandId;
        if (type == RaptureHotbarModule.HotbarSlotType.Action && am != null)
            id = am->GetAdjustedActionId(id);

        var icon = IconFor(slot, type, id);
        var actionType = slot->GetActionTypeForSlotType(type);

        // Abklingzeit und Ladungen
        float total = 0, elapsed = 0, remaining = 0, cdFrac = 0;
        int charges = 0, maxCharges = 0;
        if (am != null && actionType != ActionType.None)
        {
            total = am->GetRecastTime(actionType, id);
            elapsed = am->GetRecastTimeElapsed(actionType, id);
            if (actionType == ActionType.Action)
            {
                maxCharges = ActionManager.GetMaxCharges(id, 0);
                if (maxCharges > 1) charges = (int)am->GetCurrentCharges(id);
            }

            if (total > 0 && elapsed > 0)
            {
                if (maxCharges > 1)
                {
                    var per = total / maxCharges;
                    if (charges < maxCharges)
                    {
                        remaining = per - elapsed % per;
                        cdFrac = remaining / per;
                    }
                }
                else
                {
                    remaining = MathF.Max(0, total - elapsed);
                    cdFrac = remaining / total;
                }
            }
        }

        var usable = !look.DimUnusable || slot->IsSlotUsable(type, id);
        var blocked = maxCharges > 1 ? charges == 0 : cdFrac > 0;
        var proc = look.ShowProcGlow && slot->IsActionHighlighted(type, id);

        // Bedienung
        var hovered = false;
        var held = false;
        if (!layout)
        {
            ImGui.SetCursorScreenPos(pos);
            if (ImGui.InvisibleButton($"##slot{bar}_{index}", new Vector2(size)) && !Menus.MenuExec.SuppressClick)
            {
                var b = bar;
                var s = index;
                SlotFlash.Trigger(b, s);
                Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    var m = RaptureHotbarModule.Instance();
                    if (m != null) m->ExecuteSlotById(b, s);
                });
            }

            // Feld anfassen und auf ein anderes ziehen = tauschen; Eintrag aus Kommandoliste/Sammlung hierher ziehen = ablegen
            Menus.MenuExec.SlotSource(bar, index, slot->CommandType, slot->CommandId, (uint)icon);
            Menus.MenuExec.DropTarget(dl, pos, size, bar, index);
            hovered = ImGui.IsItemHovered();
            held = ImGui.IsItemActive();
        }

        var isSprint = IsSprint(type, id);
        var flash = layout ? 0f : SlotFlash.Amount(bar, index);
        if (isSprint && !layout) flash = MathF.Max(flash, SlotFlash.SprintAmount(bar));

        // Hintergrund und Symbol
        dl.AddRectFilled(pos, end, Theme.U32(new Vector4(0.04f, 0.05f, 0.07f, 0.85f)), rounding);
        if (icon > 0)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup((uint)icon));
            var tint = !usable || blocked ? new Vector4(0.55f, 0.55f, 0.6f, 1f) : hovered ? new Vector4(1.12f, 1.12f, 1.12f, 1f) : Vector4.One;
            var inset = (held ? 2f * S : 1f * S) + SlotFlash.Inset(look, flash, size);
            dl.AddImageRounded(wrap.Handle, pos + new Vector2(inset), end - new Vector2(inset), new Vector2(0.04f), new Vector2(0.96f),
                               Theme.U32(Vector4.Clamp(tint, Vector4.Zero, Vector4.One)), MathF.Max(0, rounding - inset));
        }

        // Abklingzeit als Kreissektor
        if (cdFrac > 0.001f)
        {
            dl.PushClipRect(pos, end, true);
            Sweep(dl, pos + new Vector2(size / 2f), size * 0.75f, cdFrac, Theme.U32(new Vector4(0, 0, 0, 0.6f)));
            dl.PopClipRect();
        }

        // Rand: Proc-Leuchten, sonst dezent
        if (proc)
        {
            var pulse = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 7f);
            dl.AddRect(pos - new Vector2(2f * S), end + new Vector2(2f * S), Theme.U32(Theme.Alpha(ProcColor, 0.35f + 0.4f * pulse)), rounding + 2f * S, ImDrawFlags.None, 3f * S);
            dl.AddRect(pos, end, Theme.U32(ProcColor), rounding, ImDrawFlags.None, 2f * S);
        }
        else
        {
            dl.AddRect(pos, end, Theme.U32(hovered ? Theme.Alpha(Theme.Accent, 0.9f) : new Vector4(1, 1, 1, 0.12f)), rounding, ImDrawFlags.None, hovered ? 2f : 1f);
        }

        // Aufleuchten beim Drücken (auch wenn die Aktion gerade nicht geht)
        SlotFlash.Draw(dl, pos, size, rounding, flash, look);

        // Zahl der Abklingzeit (nicht für den globalen Takt)
        if (cfg.TextCooldown.Visible && remaining > 0.05f && (total > 3f || maxCharges > 1))
        {
            var t = remaining >= 60f ? $"{MathF.Ceiling(remaining / 60f)}m" : remaining >= 10f || maxCharges > 1 ? $"{MathF.Ceiling(remaining)}" : remaining.ToString("0.0", Loc.Culture);
            var auto = size * 0.42f;
            var f = TextRenderer.FitFactor(cfg.TextCooldown, t, auto, size - 6f * S);
            TextRenderer.DrawAligned(dl, pos, end, t, cfg.TextCooldown, auto, 0.5f, 0.5f, 0f, f);
        }

        // Ladungen rechts unten
        if (maxCharges > 1 && cfg.TextCharges.Visible)
        {
            var t = charges.ToString();
            var auto = size * 0.32f;
            var style = cfg.TextCharges;
            if (charges == 0)
                {
                var e = style.Effective;
                style = new TextStyle { Font = e.Font, Size = e.Size, Effect = e.Effect, EffectColor = e.EffectColor, EffectColorSlot = e.EffectColorSlot, Color = new Vector4(1f, 0.6f, 0.6f, style.TextColor.W) };
            }
            // Rechts unten mit gleichem Abstand zum Feldrand wie der Tastenhinweis oben links
            TextRenderer.DrawAligned(dl, pos, end, t, style, auto, 1f, 1f, 3f * S);
        }

        // Tastenhinweis links oben
        if (cfg.TextKeybind.Visible)
        {
            // Oben links, 3 px Abstand zum Feldrand nach sichtbarer Schrift (vorher ragten Ziffern über die Feldkante)
            var keyPad = 3f * S;
            var keyMax = size - 2f * keyPad;
            if (isSprint && look.ShowImmersifySprintKey && ImmersifyBridge.SprintKey.Length > 0)
            {
                // Doppeltipp aus Immersify statt der normalen Belegung: „Shift²“, passend ins Feld.
                var dbl = ImmersifyBridge.SprintKey;
                var auto = size * 0.28f;
                var supW = TextRenderer.Measure(cfg.TextKeybind, "2", auto).X * 0.65f;
                var f = TextRenderer.FitFactor(cfg.TextKeybind, dbl, auto, keyMax - supW);
                var ki = TextRenderer.DrawAligned(dl, pos, end, dbl, cfg.TextKeybind, auto, 0f, 0f, keyPad, f);
                TextRenderer.DrawAligned(dl, new Vector2(pos.X + keyPad + ki.Width + 1f * S, pos.Y + keyPad - 1f * S), end, "2",
                                         cfg.TextKeybind, auto, 0f, 0f, 0f, f * 0.65f);
            }
            else
            {
                var key = slot->KeybindHintString ?? string.Empty;
                if (!string.IsNullOrEmpty(key))
                {
                    var f = TextRenderer.FitFactor(cfg.TextKeybind, key, size * 0.28f, keyMax);
                    TextRenderer.DrawAligned(dl, pos, end, key, cfg.TextKeybind, size * 0.28f, 0f, 0f, keyPad, f);
                }
            }
        }

        if (hovered && !ImGui.IsMouseDragging(ImGuiMouseButton.Left)) Tooltip(slot, type, id, icon);
    }

    /// <summary>
    /// Vorschau eines Felds: dieselben Karten wie überall (Kommandos = Kommandoliste, Gegenstände = Gegenstandskarte),
    /// nur Typen ohne eigene Daten (Makro, Ausrüstungsset …) bekommen die einfache Karte mit Symbol und Namen.
    /// </summary>
    private static void Tooltip(RaptureHotbarModule.HotbarSlot* slot, RaptureHotbarModule.HotbarSlotType type, uint id, int icon)
    {
        if (type == RaptureHotbarModule.HotbarSlotType.Item)
        {
            var hq = id >= 1_000_000 && id < 2_000_000;
            Journal.JournalItems.Tooltip(id % 1_000_000, 1f, null, hq);
            return;
        }

        if (Cards.CommandCard.ForSlot(type, id) is { } e)
        {
            Cards.CommandCard.Tooltip(e, null);
            return;
        }

        var name = NameFor(slot, type, id);
        if (name.Length > 0) Cards.CommandCard.Simple((uint)Math.Max(0, icon), name, SlotKind(type), null);
    }

    private static string SlotKind(RaptureHotbarModule.HotbarSlotType type) => type switch
    {
        RaptureHotbarModule.HotbarSlotType.Macro => Loc.T("Makro"),
        RaptureHotbarModule.HotbarSlotType.EventItem => Loc.T("Schlüsselgegenstand"),
        RaptureHotbarModule.HotbarSlotType.GearSet => Loc.T("Ausrüstungsset"),
        _ => "",
    };

    /// <summary>Sprint (Allgemeine Aktion 4 bzw. Aktion 3)?</summary>
    private static bool IsSprint(RaptureHotbarModule.HotbarSlotType type, uint id) =>
        (type == RaptureHotbarModule.HotbarSlotType.GeneralAction && id == 4) ||
        (type == RaptureHotbarModule.HotbarSlotType.Action && id == 3);

    private static int IconFor(RaptureHotbarModule.HotbarSlot* slot, RaptureHotbarModule.HotbarSlotType type, uint id)
    {
        if (type == RaptureHotbarModule.HotbarSlotType.Action)
        {
            var row = Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id);
            if (row != null) return row.Value.Icon;
        }

        var now = ImGui.GetTime();
        if (now - iconCacheTime > 2.0)
        {
            IconCache.Clear();
            iconCacheTime = now;
        }

        if (!IconCache.TryGetValue((type, id), out var icon))
        {
            icon = slot->GetIconIdForSlot(type, id);
            if (icon <= 0) icon = (int)slot->IconId;
            IconCache[(type, id)] = icon;
        }

        return icon;
    }

    private static string NameFor(RaptureHotbarModule.HotbarSlot* slot, RaptureHotbarModule.HotbarSlotType type, uint id)
    {
        if (type == RaptureHotbarModule.HotbarSlotType.Action)
        {
            var row = Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id);
            if (row != null) return row.Value.Name.ExtractText();
        }

        try
        {
            return slot->GetDisplayNameForSlot(type, id).ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Kreissektor im Uhrzeigersinn ab 12 Uhr, in konvexen Stücken (≤ 90°).</summary>
    private static void Sweep(ImDrawListPtr dl, Vector2 c, float radius, float frac, uint col)
    {
        // Der verbleibende Teil ist dunkel: von (1 - frac) bis 1 einer vollen Umdrehung
        var start = -MathF.PI / 2f + (1f - frac) * MathF.Tau;
        var endA = -MathF.PI / 2f + MathF.Tau;
        var step = MathF.PI / 2f;
        for (var a = start; a < endA - 0.0001f; a += step)
        {
            var b = MathF.Min(a + step, endA);
            dl.PathLineTo(c);
            dl.PathArcTo(c, radius, a, b, 12);
            dl.PathFillConvex(col);
        }
    }
}
