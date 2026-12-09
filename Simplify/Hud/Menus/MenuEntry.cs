using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace Simplify.Hud.Menus;

/// <summary>Ein Eintrag einer Menüseite (Aktion, Reittier, Emote …).</summary>
public sealed class MenuEntry
{
    public uint Id;
    public string Name = "";
    public string NameLower = "";
    public uint Icon;
    public bool Unlocked;
    /// <summary>Typ für Benutzen/Auf Leiste legen; Empty = nur Anzeige (z. B. Eigenschaften).</summary>
    public SlotType SlotType = SlotType.Empty;
    public uint SlotId;
    /// <summary>Gruppe (Reiterchip), z. B. „Rolle“ oder Emote-Kategorie.</summary>
    public string Group = "";
    public int Level;
    /// <summary>Zweite Zeile in der Liste (Kategorie, Abklingzeit …).</summary>
    public string Sub = "";
    /// <summary>Beschreibung (Tooltip, Liste) – erst bei Bedarf geladen.</summary>
    public Func<string>? DescriptionLoader;
    private string? description;
    public int Order;
    /// <summary>Hinweis für nicht erhaltene Einträge (z. B. „Ab Stufe 50“).</summary>
    public string LockedHint = "";

    public string Description => description ??= DescriptionLoader?.Invoke() ?? "";
    public bool Usable => SlotType != SlotType.Empty && Unlocked;
}

/// <summary>Benutzen, auf Kommandoleiste legen, Ziehen auf Simplify-Leisten.</summary>
public static unsafe class MenuExec
{
    /// <summary>Gerade gezogener Eintrag.</summary>
    public static (SlotType Type, uint Id, uint Icon)? Dragged { get; private set; }

    /// <summary>Wie ein Feld der Kommandoleiste ausführen (Aktion, Reittier, Emote, Kuriosität …).</summary>
    public static void Use(SlotType type, uint id)
    {
        if (type == SlotType.Empty) return;
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            try
            {
                var module = RaptureHotbarModule.Instance();
                var ui = UIModule.Instance();
                if (module == null || ui == null) return;
                var slot = new RaptureHotbarModule.HotbarSlot();
                slot.Set(ui, type, id);
                module->ExecuteSlot(&slot);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, $"[Simplify] Menüeintrag {type} {id} nicht ausführbar");
            }
        });
    }

    /// <summary>Auf ein bestimmtes Feld legen (Ziehen auf eine Simplify-Leiste).</summary>
    public static void Assign(uint bar, uint index, SlotType type, uint id)
    {
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var module = RaptureHotbarModule.Instance();
            if (module == null) return;
            module->SetAndSaveSlot(bar, index, type, id, false, false);
        });
    }

    /// <summary>Auf das erste freie Feld der Kommandoleisten legen.</summary>
    public static void AssignFirstFree(SlotType type, uint id)
    {
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var module = RaptureHotbarModule.Instance();
            if (module == null) return;
            if (!module->SetAndSaveFirstGloballyAvailableNormalSlot(type, id))
                Plugin.Chat.Print(SharedUi.Loc.T("Kein freies Feld auf den Kommandoleisten."), "Simplify");
        });
    }

    // ---------------------------------------------------------------- Ziehen auf Kommandoleisten
    // Eigenes Ziehen statt ImGui-DragDrop (Ziehen aus der Kommandoleiste ging nicht): Start nach 6 px bei
    // gedrücktem Eintrag, Symbol folgt der Maus, beim Loslassen prüft jedes gezeichnete Leistenfeld per Rechteck, ob es getroffen ist.

    private static (SlotType Type, uint Id, uint Icon, string Name, (uint Bar, uint Index)? From)? pressed;
    private static Vector2 pressPos;
    private static bool dragActive;
    private static Vector2? dropAt;
    private static int dropFrame;
    private static int updatedFrame = -1;
    private static int releaseFrame = -100;
    private static (uint Bar, uint Index)? dragFrom;
    private static int slotsChecked;

    /// <summary>Läuft gerade ein Ziehen?</summary>
    public static bool Dragging => dragActive && Dragged != null;

    /// <summary>Ein Ziehen endete gerade: Klick auf ein Leistenfeld nicht als Benutzen werten.</summary>
    public static bool SuppressClick => ImGui.GetFrameCount() - releaseFrame <= 2;

    /// <summary>Nach dem Menüeintrag, der gerade gezeichnet wurde, aufrufen: macht ihn zur Ziehquelle.</summary>
    public static void DragSource(MenuEntry e)
    {
        if (!e.Usable || pressed != null || !ImGui.IsItemActive() || !ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        Press((e.SlotType, e.SlotId, e.Icon, e.Name, null));
    }

    /// <summary>Nach dem Feld-Knopf einer Simplify-Kommandoleiste: Feld zum Verschieben anfassen.</summary>
    public static void SlotSource(uint bar, uint index, SlotType type, uint id, uint icon)
    {
        if (type == SlotType.Empty || pressed != null || !ImGui.IsItemActive() || !ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        Press((type, id, icon, "", (bar, index)));
    }

    private static void Press((SlotType Type, uint Id, uint Icon, string Name, (uint Bar, uint Index)? From) p)
    {
        pressed = p;
        pressPos = ImGui.GetIO().MouseClickedPos[0];
        dragActive = false;
    }

    /// <summary>Einmal pro Bild (Menüseiten und Leisten rufen es auf): Ziehen starten, Symbol an der Maus zeichnen, Loslassen merken.</summary>
    public static void UpdateDrag()
    {
        var frame = ImGui.GetFrameCount();
        if (updatedFrame == frame) return;
        updatedFrame = frame;
        if (dropAt != null && frame - dropFrame > 2)
        {
            Plugin.Log.Information($"[Simplify] Ziehen: losgelassen bei {dropAt.Value.X:0},{dropAt.Value.Y:0}, kein Kommandoleistenfeld getroffen ({slotsChecked} Felder geprüft)");
            dropAt = null;
            Dragged = null;
            dragFrom = null;
        }

        if (dropAt == null) slotsChecked = 0;
        if (pressed is not { } p) return;
        var mouse = ImGui.GetMousePos();
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            if (dragActive)
            {
                dropAt = mouse;
                dropFrame = frame;
                releaseFrame = frame;
                slotsChecked = 0;
            }
            else
                Dragged = null;

            pressed = null;
            dragActive = false;
            return;
        }

        if (!dragActive && Vector2.Distance(mouse, pressPos) > 6f)
        {
            dragActive = true;
            Dragged = (p.Type, p.Id, p.Icon);
            dragFrom = p.From;
            Plugin.Log.Information($"[Simplify] Ziehen: Start {p.Type} {p.Id}" + (p.From is { } f ? $" von Leiste {f.Bar + 1} Feld {f.Index + 1}" : $" „{p.Name}“ aus Menü"));
        }

        if (!dragActive) return;
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var s = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var dl = ImGui.GetForegroundDrawList();
        var sz = 40f * s;
        var a = mouse + new Vector2(10f, 10f) * s;
        if (p.Icon != 0)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new Dalamud.Interface.Textures.GameIconLookup(p.Icon));
            dl.AddImageRounded(wrap.Handle, a, a + new Vector2(sz), Vector2.Zero, Vector2.One, 0xD0FFFFFF, 6f * s);
        }

        var hint = (p.Name.Length > 0 ? p.Name + " · " : "") + SharedUi.Loc.T("Auf ein Feld einer Kommandoleiste ziehen");
        var ts = ImGui.CalcTextSize(hint);
        var tp = a + new Vector2(sz + 8f * s, (sz - ts.Y) / 2f);
        dl.AddRectFilled(tp - new Vector2(6f, 3f) * s, tp + ts + new Vector2(6f, 3f) * s, SharedUi.Theme.U32(new Vector4(0f, 0f, 0f, 0.75f)), 6f * s);
        dl.AddText(tp, 0xFFFFFFFF, hint);
    }

    /// <summary>
    /// Von HotbarSlots für jedes Feld (auch leere) aufgerufen: hebt das Feld unter der Maus beim Ziehen hervor und legt den Eintrag
    /// beim Loslassen darauf. Kommt der Eintrag von einem anderen Feld, werden die beiden Felder getauscht.
    /// </summary>
    public static void DropTarget(ImDrawListPtr dl, Vector2 pos, float size, uint bar, uint index)
    {
        UpdateDrag();
        if (Dragged is not { } d) return;
        var end = pos + new Vector2(size);
        bool Inside(Vector2 m) => m.X >= pos.X && m.Y >= pos.Y && m.X < end.X && m.Y < end.Y;
        if (dropAt is { } at)
        {
            slotsChecked++;
            if (!Inside(at)) return;
            var from = dragFrom;
            dropAt = null;
            Dragged = null;
            dragFrom = null;
            if (from is { } f && f.Bar == bar && f.Index == index) return;
            Plugin.Log.Information($"[Simplify] Ziehen: abgelegt auf Leiste {bar + 1} Feld {index + 1}" + (from is { } g ? $" (getauscht mit Leiste {g.Bar + 1} Feld {g.Index + 1})" : ""));
            Plugin.Framework.RunOnFrameworkThread(() =>
            {
                var module = RaptureHotbarModule.Instance();
                if (module == null) return;
                if (from is { } src)
                {
                    var target = module->GetSlotById(bar, index);
                    var oldType = target != null ? target->CommandType : SlotType.Empty;
                    var oldId = target != null ? target->CommandId : 0u;
                    module->SetAndSaveSlot(bar, index, d.Type, d.Id, false, false);
                    module->SetAndSaveSlot(src.Bar, src.Index, oldType, oldType == SlotType.Empty ? 0u : oldId, false, false);
                }
                else
                    module->SetAndSaveSlot(bar, index, d.Type, d.Id, false, false);
            });
            return;
        }

        if (dragActive && Inside(ImGui.GetMousePos()))
            dl.AddRect(pos - new Vector2(2f), end + new Vector2(2f), SharedUi.Theme.U32(SharedUi.Theme.Accent), 6f, ImDrawFlags.None, 2.5f);
    }

    public static string Text(Lumina.Text.ReadOnly.ReadOnlySeString s) => s.ExtractText().Replace("\r", "").Trim();
}
