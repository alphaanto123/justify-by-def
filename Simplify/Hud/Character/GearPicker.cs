using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace Simplify.Hud.Character;

/// <summary>
/// Ausrüstungsauswahl wie im Original: Klick auf einen Ausrüstungsplatz zeigt die passenden Gegenstände aus dem Arsenal,
/// ein Klick legt an. Popup über dem Fenster, das den Klick hatte.
/// </summary>
public static unsafe class GearPicker
{
    private const string PopupId = "##simplifygearpick";

    /// <summary>Ausrüstungsplatz → Arsenal-Fach.</summary>
    public static InventoryType? ArmouryFor(int equipSlot) => equipSlot switch
    {
        0 => InventoryType.ArmoryMainHand,
        1 => InventoryType.ArmoryOffHand,
        2 => InventoryType.ArmoryHead,
        3 => InventoryType.ArmoryBody,
        4 => InventoryType.ArmoryHands,
        6 => InventoryType.ArmoryLegs,
        7 => InventoryType.ArmoryFeets,
        8 => InventoryType.ArmoryEar,
        9 => InventoryType.ArmoryNeck,
        10 => InventoryType.ArmoryWrist,
        11 or 12 => InventoryType.ArmoryRings,
        13 => InventoryType.ArmorySoulCrystal,
        _ => null,
    };

    private static int slot = -1;
    private static string title = "";
    private static bool openRequested;
    private static uint ownerId;
    private static Vector2 anchor;

    public static void Open(int equipSlot, string slotName, Vector2 at)
    {
        if (ArmouryFor(equipSlot) == null) return;
        slot = equipSlot;
        title = slotName;
        anchor = at;
        openRequested = true;
        ownerId = RootId();
    }

    /// <summary>Id des Hauptfensters (auch aus Unterfenstern/Childs gleich), damit nur das Fenster mit dem Klick das Popup zeigt.</summary>
    private static uint RootId()
    {
        var w = ImGuiP.GetCurrentWindow();
        return w.IsNull ? 0u : w.RootWindow.ID;
    }

    private readonly record struct Entry(int Index, uint ItemId, Item Row, bool Hq, bool Usable, string Why);

    private static List<Entry> Collect(InventoryType type)
    {
        var list = new List<Entry>();
        var c = ItemSlots.Container(type);
        if (c == null) return list;
        for (var i = 0; i < c->Size; i++)
        {
            var it = c->GetInventorySlot(i);
            if (ItemSlots.IsEmpty(it) || ItemSlots.Row(it->GetBaseItemId()) is not { } row) continue;
            var ok = CanWear(row, out var why);
            list.Add(new Entry(i, it->GetItemId(), row, it->IsHighQuality(), ok, why));
        }

        return list.OrderByDescending(e => e.Usable).ThenByDescending(e => e.Row.LevelItem.RowId).ThenBy(e => e.Row.Name.ExtractText()).ToList();
    }

    /// <summary>Kann die aktuelle Klasse den Gegenstand jetzt tragen? <paramref name="why"/> = Grund, falls nicht.</summary>
    internal static bool CanWear(Item row, out string why)
    {
        why = "";
        var (jobId, level) = Current();
        var catProp = JobProperty(jobId);
        if (catProp != null && row.ClassJobCategory.IsValid && catProp.GetValue(row.ClassJobCategory.Value) is not true)
            why = Loc.T("Nicht für deine Klasse");
        else if (level > 0 && row.LevelEquip > level)
            why = string.Format(Loc.T("Ab Stufe {0}"), row.LevelEquip);
        return why.Length == 0;
    }

    private static (uint Job, int Level) Current()
    {
        var ps = PlayerState.Instance();
        var lp = Plugin.ObjectTable.LocalPlayer;
        return (ps != null ? ps->CurrentClassJobId : 0u, lp?.Level ?? 0);
    }

    private static uint cachedJob = uint.MaxValue;
    private static System.Reflection.PropertyInfo? cachedProp;

    /// <summary>Eigenschaft der ClassJobCategory für die aktuelle Klasse (englische Kurzform, z. B. „PLD“).</summary>
    private static System.Reflection.PropertyInfo? JobProperty(uint jobId)
    {
        if (jobId == cachedJob) return cachedProp;
        cachedJob = jobId;
        cachedProp = null;
        try
        {
            if (Plugin.DataManager.GetExcelSheet<ClassJob>(ClientLanguage.English).TryGetRow(jobId, out var job))
                cachedProp = typeof(ClassJobCategory).GetProperty(job.Abbreviation.ExtractText());
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Klassenkategorie nicht lesbar");
        }

        return cachedProp;
    }

    private static void Equip(InventoryType type, Entry e, int target)
    {
        // Wie Ziehen aus dem Arsenal auf den Ausrüstungsplatz im Original: Gegenstand auf den Platz verschieben (tauscht)
        Plugin.Framework.RunOnTick(() =>
        {
            try
            {
                var im = InventoryManager.Instance();
                if (im == null) return;
                var res = im->MoveItemSlot(type, (ushort)e.Index, InventoryType.EquippedItems, (ushort)target, true);
                Plugin.Log.Information($"[Simplify] Anlegen aus dem Arsenal: {e.Row.Name.ExtractText()} ({type} {e.Index} → Platz {target}) = {res}");
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "[Simplify] Anlegen aus dem Arsenal fehlgeschlagen");
            }
        });
    }

    /// <summary>Im Fenster nach dem Inhalt aufrufen (über <see cref="ItemSlots.EndFrame"/>).</summary>
    public static void Draw(float scale)
    {
        if (slot < 0) return;
        if (RootId() != ownerId) return;
        var type = ArmouryFor(slot);
        if (type == null) return;
        var s = Theme.S * scale;
        (uint Id, string Hint, bool Hq)? tip = null;
        if (openRequested)
        {
            openRequested = false;
            ImGui.OpenPopup(PopupId);
        }

        using (TextRenderer.PushUi(scale))
        {
            var entries = Collect(type.Value);
            var icon = 34f * s;
            var rowH = icon + 6f * s;
            var w = 300f * s;
            var maxH = MathF.Min(ImGui.GetMainViewport().Size.Y * 0.6f, 12 * rowH + 60f * s);
            var wantH = 40f * s + MathF.Max(1, entries.Count) * (rowH + 2f * s) + 16f * s;
            var h = MathF.Min(maxH, wantH);

            // Am Bildschirm halten (feste Position klemmt ImGui nicht selbst)
            var vp = ImGui.GetMainViewport();
            var pos = anchor;
            pos.X = MathF.Max(vp.Pos.X, MathF.Min(pos.X, vp.Pos.X + vp.Size.X - w - 16f * s));
            pos.Y = MathF.Max(vp.Pos.Y, MathF.Min(pos.Y, vp.Pos.Y + vp.Size.Y - h - 16f * s));
            ImGui.SetNextWindowPos(pos, ImGuiCond.Appearing);
            ImGui.SetNextWindowSize(new Vector2(w + 12f * s, h), ImGuiCond.Always);

            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6f, 6f) * s);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4f, 2f) * s);
            ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8f * s);
            ImGui.PushStyleColor(ImGuiCol.PopupBg, Theme.Alpha(Theme.P.Surface, 0.98f));
            if (ImGui.BeginPopup(PopupId))
            {
                var p = Theme.P;
                using (TextRenderer.PushUi(0.78f))
                    ImGui.TextColored(Theme.Alpha(Theme.Accent, 0.95f), (title + " · " + Loc.T("Arsenal")).ToUpperInvariant());
                ImGui.Separator();
                if (entries.Count == 0)
                {
                    ImGui.TextColored(p.TextDim, Loc.T("Keine passenden Gegenstände im Arsenal."));
                }
                else
                {
                    ImGui.BeginChild("##gearlist", new Vector2(w, 0), false);
                    var dl = ImGui.GetWindowDrawList();
                    foreach (var e in entries)
                    {
                        var start = ImGui.GetCursorScreenPos();
                        if (!e.Usable) ImGui.BeginDisabled();
                        var clicked = ImGui.Selectable($"##gp{e.Index}", false, ImGuiSelectableFlags.None, new Vector2(w - 8f * s, rowH));
                        if (!e.Usable) ImGui.EndDisabled();
                        var hov = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
                        if (clicked && e.Usable)
                        {
                            Equip(type.Value, e, slot);
                            ImGui.CloseCurrentPopup();
                        }

                        // Rechtsklick: dasselbe Menü wie auf der Arsenal-Seite (Umschalt = anheften)
                        if (hov && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                        {
                            if (ImGui.GetIO().KeyShift) Journal.JournalItems.Pin(e.Row.RowId);
                            else
                            {
                                ImGui.CloseCurrentPopup();
                                ItemSlots.OpenContextMenu(new SlotRef(type.Value, e.Index));
                            }
                        }

                        var alpha = e.Usable ? 1f : 0.45f;
                        var ip = start + new Vector2(2f * s, 3f * s);
                        var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(e.Row.Icon, e.Hq && Plugin.Configuration.Character.ShowHq));
                        dl.AddImageRounded(tex.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One, Theme.U32(new Vector4(1, 1, 1, alpha)), 5f * s);
                        if (e.Row.Rarity > 1)
                            dl.AddRect(ip, ip + new Vector2(icon), Theme.U32(Theme.Alpha(Journal.JournalItems.RarityColor(e.Row.Rarity), 0.85f * alpha)), 5f * s, ImDrawFlags.None, 1.5f * s);

                        if (GearUpgrade.IsUpgrade(type.Value, e.Index)) GearUpgrade.DrawArrow(dl, ip, icon, s);
                        var tx = ip.X + icon + 8f * s;
                        var textW = w - (tx - start.X) - 12f * s;
                        var lh = ImGui.GetTextLineHeight();
                        var name = e.Row.Name.ExtractText() + (e.Hq && Plugin.Configuration.Character.ShowHq ? " " : "");
                        var nameCol = e.Row.Rarity > 1 ? Journal.JournalItems.RarityColor(e.Row.Rarity) : p.Text;
                        float lhSmall;
                        using (TextRenderer.PushUi(0.78f)) lhSmall = ImGui.GetTextLineHeight();
                        var ty = start.Y + (rowH - lh - lhSmall) / 2f;
                        dl.AddText(new Vector2(tx, ty), Theme.U32(Theme.Alpha(nameCol, alpha)), Widgets.Ellipsize(name, textW));
                        using (TextRenderer.PushUi(0.78f))
                        {
                            var sub = $"{Loc.T("Gst.")} {e.Row.LevelItem.RowId}" + (e.Usable ? "" : " · " + e.Why);
                            dl.AddText(new Vector2(tx, ty + lh), Theme.U32(e.Usable ? p.TextDim : Theme.Alpha(new Vector4(1f, 0.55f, 0.45f, 1f), 0.9f)),
                                       Widgets.Ellipsize(sub, textW));
                        }

                        if (hov) tip = (e.Row.RowId, (e.Usable ? Loc.T("Klick: anlegen") : e.Why) + " · " + Loc.T("Rechtsklick: Menü"), e.Hq && Plugin.Configuration.Character.ShowHq);
                    }

                    ImGui.EndChild();
                }

                ImGui.EndPopup();
            }
            else if (!openRequested)
            {
                slot = -1;
            }

            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }

        // Gleiche Gegenstandskarte wie überall (außerhalb der Popup-Stile), mit Vergleich zum angelegten Teil
        if (tip is { } t) Journal.JournalItems.Tooltip(t.Id, scale, t.Hint, t.Hq, true);
    }
}
