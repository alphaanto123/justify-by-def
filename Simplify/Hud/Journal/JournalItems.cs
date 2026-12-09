using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Lumina.Excel.Sheets;

namespace Simplify.Hud.Journal;

/// <summary>
/// Gegenstandsinfos für Belohnungen im Journal: Tooltip beim Überfahren, per Klick als kleines Fenster angeheftet
/// (mehrere möglich, schließen per X).
/// </summary>
public static class JournalItems
{
    private static readonly List<uint> Pinned = new();
    private static readonly HashSet<uint> Placed = new();
    private static readonly HashSet<uint> Comparing = new();
    /// <summary>Fenster, die im nächsten Bild nach vorn sollen (erneuter Klick auf den Gegenstand).</summary>
    private static readonly HashSet<uint> FocusNext = new();

    /// <summary>Skalierung je angeheftetem Fenster (die des Fensters, aus dem angeheftet wurde).</summary>
    private static readonly Dictionary<uint, float> PinScale = new();
    private static float lastTooltipScale = 1f;

    public static void Pin(uint itemId)
    {
        if (itemId == 0) return;
        PinScale[itemId] = lastTooltipScale;
        Pinned.Remove(itemId);
        Pinned.Add(itemId);
        FocusNext.Add(itemId);
        if (Pinned.Count > 4)
        {
            Placed.Remove(Pinned[0]);
            Pinned.RemoveAt(0);
        }
    }

    /// <summary>Ist der Gegenstand schon als Fenster angeheftet?</summary>
    public static bool IsPinned(uint itemId) => Pinned.Contains(itemId);

    public static void Tooltip(uint itemId, float scale) => Tooltip(itemId, scale, null);

    /// <summary>Gegenstandskarte als Tooltip mit eigenem Hinweis (z. B. Inventar: Benutzen/Menü); null = kein Hinweis.</summary>
    public static void Tooltip(uint itemId, float scale, string? hint) => Tooltip(itemId, scale, hint, false);

    /// <summary>Wie oben; <paramref name="hq"/> = Karte als HQ-Variante (HQ-Symbol, HQ-Zeichen, Werte mit HQ-Bonus).</summary>
    public static void Tooltip(uint itemId, float scale, string? hint, bool hq, bool compare = false)
    {
        // Schon als Fenster offen: kein zusätzlicher Tooltip
        if (itemId == 0 || Pinned.Contains(itemId)) return;
        lastTooltipScale = scale;
        // Anheften gehört zur Karte (gilt überall, wo sie erscheint): Umschalt+Rechtsklick
        if (ImGui.GetIO().KeyShift && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            Pin(itemId);
            return;
        }

        // Eigener Stil, eigene Schrift (gemeinsamer Kartenrahmen aller Vorschaukarten, erbt nichts vom Aufrufer)
        // HQ-Variante ansehen (wie im Spiel-Tooltip): Alt gedrückt halten schaltet NQ ↔ HQ um
        var canHq = CanBeHq(itemId);
        var show = canHq && ImGui.GetIO().KeyAlt ? !hq : hq;
        using (Cards.Card.Tooltip(scale))
        {
            DrawCard(itemId, scale, show);
            // Vergleich mit dem angelegten Teil: in JEDER Gegenstandskarte, sobald der Gegenstand tragbar ist
            DrawCompare(itemId, scale, show);
            if (canHq)
            {
                var alt = Loc.T(show ? "Alt halten: NQ-Variante zeigen" : "Alt halten: HQ-Variante zeigen");
                if (show != hq) alt = Loc.T("Alt loslassen: zurück");
                hint = string.IsNullOrEmpty(hint) ? alt : hint + "\n" + alt;
            }

            var pin = Loc.T("Umschalt+Rechtsklick: als Fenster anheften");
            hint = string.IsNullOrEmpty(hint) ? pin : hint + "\n" + pin;

            Cards.Card.Hint(hint, Cards.Card.Px(scale));
        }
    }

    /// <summary>Gibt es den Gegenstand auch in HQ?</summary>
    public static bool CanBeHq(uint itemId) =>
        itemId != 0 && Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(itemId, out var it) && it.CanBeHq;

    /// <summary>Angeheftete Fenster, die gerade die HQ-Variante zeigen.</summary>
    private static readonly HashSet<uint> PinnedHq = new();

    /// <summary>Angeheftete Gegenstandsfenster zeichnen (außerhalb des Journal-Fensters aufrufen).</summary>
    private static int lastPinnedFrame = -1;

    /// <summary>Einmal pro Bild aus Plugin.DrawUi: angeheftete Fenster gehören zu keinem Fenster (bleiben offen, egal woher).</summary>
    public static void DrawPinned()
    {
        if (Pinned.Count == 0) return;
        // Mehrere Fenster (Journal, Inventar …) rufen das auf: nur einmal pro Bild zeichnen
        if (ImGui.GetFrameCount() == lastPinnedFrame) return;
        lastPinnedFrame = ImGui.GetFrameCount();
        var pushed = Theme.Push(new Vector2(14f, 12f) * ImGuiHelpers.GlobalScale);
        foreach (var id in Pinned.ToArray())
        {
            if (!Placed.Contains(id))
            {
                ImGui.SetNextWindowPos(ImGui.GetMousePos() + new Vector2(16f, 8f) * ImGuiHelpers.GlobalScale);
                Placed.Add(id);
            }

            var scale = PinScale.GetValueOrDefault(id, 1f);
            if (FocusNext.Remove(id)) ImGui.SetNextWindowFocus();
            var open = true;
            if (ImGui.Begin($"{Name(id)}###SimplifyJournalItem{id}", ref open,
                            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking))
            {
                ImGui.SetWindowFontScale(1f);
                using var font = TextRenderer.PushUi(scale, JournalWindow.BodyFont);
                // Gegenstand links, Vergleich rechts daneben (zur Seite aufklappen)
                ImGui.BeginGroup();
                var hqOn = PinnedHq.Contains(id) || (CanBeHq(id) && ImGui.GetIO().KeyAlt && ImGui.IsWindowHovered());
                DrawCard(id, scale, hqOn);
                DrawHqToggle(id, scale);
                var comparing = DrawCompareButton(id, scale);
                ImGui.EndGroup();
                if (comparing)
                {
                    var s2 = ImGuiHelpers.GlobalScale * scale;
                    var top = ImGui.GetItemRectMin();
                    var bottom = ImGui.GetItemRectMax();
                    ImGui.SameLine(0, 14f * s2);
                    var x = ImGui.GetCursorScreenPos().X - 7f * s2;
                    ImGui.GetWindowDrawList().AddLine(new Vector2(x, top.Y), new Vector2(x, bottom.Y), Theme.U32(Theme.P.Border), 1f);
                    ImGui.BeginGroup();
                    DrawCompare(id, scale, hqOn);
                    ImGui.EndGroup();
                }
            }

            ImGui.End();
            if (!open)
            {
                Pinned.Remove(id);
                Placed.Remove(id);
                Comparing.Remove(id);
                PinnedHq.Remove(id);
                PinScale.Remove(id);
            }
        }

        Theme.Pop(pushed);
    }

    public static void CloseAll()
    {
        Pinned.Clear();
        Placed.Clear();
        Comparing.Clear();
        PinnedHq.Clear();
        PinScale.Clear();
        FocusNext.Clear();
    }

    // ------------------------------------------------------------------ Vergleich mit angelegter Ausrüstung

    /// <summary>Plätze im Inventar „EquippedItems“, in die der Gegenstand passt (0 Waffe … 12 Ring links).</summary>
    private static List<int> Slots(Item it)
    {
        var list = new List<int>();
        if (!it.EquipSlotCategory.IsValid || it.EquipSlotCategory.RowId == 0) return list;
        var c = it.EquipSlotCategory.Value;
        void Add(sbyte v, int slot)
        {
            if (v == 1) list.Add(slot);
        }

        Add(c.MainHand, 0); Add(c.OffHand, 1); Add(c.Head, 2); Add(c.Body, 3); Add(c.Gloves, 4); Add(c.Waist, 5);
        Add(c.Legs, 6); Add(c.Feet, 7); Add(c.Ears, 8); Add(c.Neck, 9); Add(c.Wrists, 10); Add(c.FingerR, 11); Add(c.FingerL, 12);
        // Zweihandwaffe / Kleidung über mehrere Plätze: nur der erste Platz zählt
        if (list.Count > 1 && !(list.Contains(11) && list.Contains(12))) list.RemoveRange(1, list.Count - 1);
        return list;
    }

    private static unsafe uint Equipped(int slot)
    {
        var im = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
        if (im == null) return 0;
        var c = im->GetInventoryContainer(FFXIVClientStructs.FFXIV.Client.Game.InventoryType.EquippedItems);
        if (c == null || slot >= c->Size) return 0;
        var item = c->GetInventorySlot(slot);
        return item == null ? 0 : item->GetBaseItemId();
    }

    private static unsafe bool EquippedHq(int slot)
    {
        var im = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
        if (im == null) return false;
        var c = im->GetInventoryContainer(FFXIVClientStructs.FFXIV.Client.Game.InventoryType.EquippedItems);
        if (c == null || slot >= c->Size) return false;
        var item = c->GetInventorySlot(slot);
        return item != null && item->IsHighQuality();
    }

    /// <summary>Werte eines Gegenstands: Name → Wert (Gegenstandsstufe, Schaden, Verteidigung, Attribute; ohne HQ-Bonus).</summary>
    private static List<(string Name, int Value)> Stats(Item it)
    {
        var dmgP = (int)it.DamagePhys;
        var dmgM = (int)it.DamageMag;
        var defP = (int)it.DefensePhys;
        var defM = (int)it.DefenseMag;
        var attrs = new List<(uint Id, string Name, int Value)>();
        for (var i = 0; i < it.BaseParam.Count && i < it.BaseParamValue.Count; i++)
        {
            var bp = it.BaseParam[i];
            if (bp.RowId == 0 || !bp.IsValid || it.BaseParamValue[i] == 0) continue;
            attrs.Add((bp.RowId, bp.Value.Name.ExtractText(), it.BaseParamValue[i]));
        }

        // HQ-Bonus (BaseParamSpecial): 12/13 = Schaden, 21/24 = Verteidigung, sonst Zuschlag auf das Attribut
        if (cardHq && it.CanBeHq)
        {
            for (var i = 0; i < it.BaseParamSpecial.Count && i < it.BaseParamValueSpecial.Count; i++)
            {
                var bp = it.BaseParamSpecial[i];
                var v = (int)it.BaseParamValueSpecial[i];
                if (bp.RowId == 0 || v == 0) continue;
                switch (bp.RowId)
                {
                    case 12: if (dmgP > 0) dmgP += v; continue;
                    case 13: if (dmgM > 0) dmgM += v; continue;
                    case 21: if (defP > 0) defP += v; continue;
                    case 24: if (defM > 0) defM += v; continue;
                }

                var k = attrs.FindIndex(a => a.Id == bp.RowId);
                if (k >= 0) attrs[k] = (attrs[k].Id, attrs[k].Name, attrs[k].Value + v);
                else if (bp.IsValid) attrs.Add((bp.RowId, bp.Value.Name.ExtractText(), v));
            }
        }

        var list = new List<(string, int)> { (Loc.T("Gegenstandsstufe"), (int)it.LevelItem.RowId) };
        if (dmgP > 0) list.Add((Loc.T("Physischer Schaden"), dmgP));
        if (dmgM > 0) list.Add((Loc.T("Magischer Schaden"), dmgM));
        if (defP > 0) list.Add((Loc.T("Verteidigung"), defP));
        if (defM > 0) list.Add((Loc.T("Magieabwehr"), defM));
        foreach (var a in attrs) list.Add((a.Name, a.Value));
        return list;
    }

    /// <summary>Während DrawCard: Karte zeigt die HQ-Variante.</summary>
    private static bool cardHq;

    /// <summary>Knopf „Mit angelegtem vergleichen“ unter der Karte; gibt zurück, ob der Vergleich offen ist.</summary>
    private static bool DrawCompareButton(uint id, float scale)
    {
        if (!Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(id, out var it) || Slots(it).Count == 0) return false;
        var s = ImGuiHelpers.GlobalScale * scale;
        ImGui.Dummy(new Vector2(0, 6f * s));
        var on = Comparing.Contains(id);
        if (SharedUi.Widgets.Button(Loc.T(on ? "Vergleich ausblenden" : "Mit angelegtem vergleichen") + $"##cmp{id}"))
        {
            if (on) Comparing.Remove(id);
            else Comparing.Add(id);
            on = !on;
        }

        return on;
    }

    /// <summary>Umschalter NQ/HQ unter der Karte eines angehefteten Fensters (nur wenn es eine HQ-Variante gibt).</summary>
    private static void DrawHqToggle(uint id, float scale)
    {
        if (!CanBeHq(id)) return;
        var s = ImGuiHelpers.GlobalScale * scale;
        ImGui.Dummy(new Vector2(0, 6f * s));
        var on = PinnedHq.Contains(id);
        if (Widgets.Toggle(Loc.T("HQ-Variante zeigen") + $"##hq{id}", ref on))
        {
            if (on) PinnedHq.Add(id);
            else PinnedHq.Remove(id);
        }
    }

    private static void DrawCompare(uint id, float scale, bool hq)
    {
        var prev = cardHq;
        cardHq = hq;
        try { DrawCompareInner(id, scale); }
        finally { cardHq = prev; }
    }

    private static void DrawCompareInner(uint id, float scale)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Item>();
        if (!sheet.TryGetRow(id, out var it)) return;
        var slots = Slots(it);
        if (slots.Count == 0) return;
        var p = Theme.P;
        var s = ImGuiHelpers.GlobalScale * scale;
        var mine = Stats(it);
        // Plätze, auf denen genau dieser Gegenstand (gleiche Qualität) liegt, nicht mit sich selbst vergleichen
        slots = slots.FindAll(sl => !(Equipped(sl) == id && EquippedHq(sl) == cardHq));
        if (slots.Count == 0) return;
        ImGui.Dummy(new Vector2(0, 2f * s));
        var top = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(top, top + new Vector2(CardWidth(s), 0), Theme.U32(p.Border));
        foreach (var slot in slots)
        {
            var eqId = Equipped(slot);
            ImGui.Dummy(new Vector2(0, 4f * s));
            if (eqId == 0 || !sheet.TryGetRow(eqId, out var eq))
            {
                ImGui.TextColored(p.TextDim, Loc.T("Auf diesem Platz ist nichts angelegt."));
                continue;
            }

            // Angelegter Gegenstand mit Symbol und Name
            var lp = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(lp, lp + new Vector2(CardWidth(s), 0), Theme.U32(p.Border));
            ImGui.Dummy(new Vector2(0, 6f * s));
            ImGui.TextColored(Theme.Accent, Loc.T("Angelegt").ToUpperInvariant());
            // Angelegtes Teil mit seiner echten Qualität
            var mineHq = cardHq;
            cardHq = EquippedHq(slot);
            DrawItemHeader(eq, s, 36f * s);
            var theirs = Stats(eq);
            cardHq = mineHq;
            var names = new List<string>();
            foreach (var (n, _) in mine) if (!names.Contains(n)) names.Add(n);
            foreach (var (n, _) in theirs) if (!names.Contains(n)) names.Add(n);

            if (ImGui.BeginTable($"##cmpt{id}_{slot}", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg, new Vector2(CardWidth(s), 0)))
            {
                ImGui.TableSetupColumn("##n", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("##a", ImGuiTableColumnFlags.WidthFixed, 50f * s);
                ImGui.TableSetupColumn("##b", ImGuiTableColumnFlags.WidthFixed, 60f * s);
                ImGui.TableSetupColumn("##d", ImGuiTableColumnFlags.WidthFixed, 50f * s);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TextColored(p.TextDim, Loc.T("Neu"));
                ImGui.TableNextColumn();
                ImGui.TextColored(p.TextDim, Loc.T("Angelegt"));
                ImGui.TableNextColumn();
                foreach (var n in names)
                {
                    var a = mine.Find(x => x.Name == n).Value;
                    var b = theirs.Find(x => x.Name == n).Value;
                    var d = a - b;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(n);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(a.ToString());
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Mix(p.TextDim, p.Text, 0.5f), b.ToString());
                    ImGui.TableNextColumn();
                    if (d != 0)
                        ImGui.TextColored(d > 0 ? new Vector4(0.45f, 0.85f, 0.5f, 1f) : new Vector4(0.95f, 0.45f, 0.45f, 1f), d > 0 ? $"+{d}" : d.ToString());
                }

                ImGui.EndTable();
            }
        }

        ImGui.Dummy(new Vector2(0, 2f * s));
        ImGui.TextColored(Theme.Alpha(p.TextDim, 0.8f), Loc.T("Grundwerte ohne HQ-Bonus und Materia."));
    }

    private static string Name(uint id) =>
        Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(id, out var it) ? it.Name.ExtractText() : id.ToString();

    internal static Vector4 RarityColor(byte rarity) => rarity switch
    {
        2 => new Vector4(0.55f, 0.9f, 0.55f, 1f),
        3 => new Vector4(0.45f, 0.65f, 1f, 1f),
        4 => new Vector4(0.75f, 0.55f, 1f, 1f),
        7 => new Vector4(1f, 0.6f, 0.8f, 1f),
        _ => Theme.P.Text,
    };

    private static float CardWidth(float s) => Cards.Card.Width(s);

    /// <summary>Kopf: Symbol mit Seltenheitsrahmen, Name, Kategorie, Gegenstandsstufe rechts.</summary>
    private static void DrawItemHeader(Item it, float s, float iconSize)
    {
        var lvl = it.LevelItem.RowId > 1 ? $"{Loc.T("Gst.")} {it.LevelItem.RowId}" : null;
        var cat = it.ItemUICategory.IsValid ? it.ItemUICategory.Value.Name.ExtractText() : "";
        var rc = RarityColor(it.Rarity);
        Cards.Card.Header(it.Icon, it.Name.ExtractText() + (cardHq && it.CanBeHq ? " \uE03C" : ""), rc, cat, lvl, s, iconSize, rc,
                          cardHq && it.CanBeHq);
    }

    internal static void DrawCard(uint id, float scale, bool hq = false)
    {
        cardHq = hq;
        try { DrawCardInner(id, scale); }
        finally { cardHq = false; }
    }

    private static void DrawCardInner(uint id, float scale)
    {
        if (!Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(id, out var it)) return;
        var s = ImGuiHelpers.GlobalScale * scale;
        DrawItemHeader(it, s, 48f * s);

        // Merkmale als Plaketten
        var tags = new List<string>();
        if (it.LevelEquip > 1) tags.Add($"{Loc.T("Ab St.")} {it.LevelEquip}");
        if (it.ClassJobCategory.RowId > 1 && it.ClassJobCategory.IsValid)
        {
            var cj = it.ClassJobCategory.Value.Name.ExtractText();
            if (cj.Length > 0) tags.Add(cj);
        }

        if (it.IsUnique) tags.Add(Loc.T("Einzigartig"));
        if (it.IsUntradable) tags.Add(Loc.T("Nicht handelbar"));
        Cards.Card.Tags(tags, s);

        // Werte: Hauptwerte als Kacheln, Attribute als Zeilen
        var (main, attrs) = SplitStats(it);
        Cards.Card.Tiles(main.ConvertAll(m => (m.Name, m.Value.ToString())), s, Math.Max(1, main.Count));
        Cards.Card.Rows(attrs.ConvertAll(m => (m.Name, $"+{m.Value}")), s);

        Cards.Card.Description(it.Description.ExtractText().Trim(), s);
    }

    /// <summary>Hauptwerte (Schaden, Verteidigung) und Attribute getrennt; Gegenstandsstufe steht im Kopf.</summary>
    private static (List<(string Name, int Value)> Main, List<(string Name, int Value)> Attrs) SplitStats(Item it)
    {
        var all = Stats(it);
        var main = new List<(string, int)>();
        var attrs = new List<(string, int)>();
        var mainNames = new[] { Loc.T("Physischer Schaden"), Loc.T("Magischer Schaden"), Loc.T("Verteidigung"), Loc.T("Magieabwehr") };
        foreach (var st in all)
        {
            if (st.Name == Loc.T("Gegenstandsstufe")) continue;
            if (System.Array.IndexOf(mainNames, st.Name) >= 0) main.Add(st);
            else attrs.Add(st);
        }

        return (main, attrs);
    }
}
