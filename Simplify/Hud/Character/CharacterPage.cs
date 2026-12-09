using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Simplify.Hud.GameWindows;
using DalamudAgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Character;

/// <summary>Charakter: angelegte Ausrüstung links/rechts, Mitte Name, Klasse, durchschnittliche Gegenstandsstufe und Attribute.</summary>
public sealed unsafe class CharacterPage : CharPage
{
    // Plätze im Behälter EquippedItems
    private static readonly int[] LeftSlots = { 0, 2, 3, 4, 6, 7 };
    private static readonly int[] RightSlots = { 1, 8, 9, 10, 11, 12 };
    private static readonly string[] SlotNames =
        { "Waffe", "Schild/Zweitwaffe", "Kopf", "Rumpf", "Hände", "Gürtel", "Beine", "Füße", "Ohren", "Hals", "Handgelenke", "Ring", "Ring", "Seelenkristall" };

    // BaseParam-Ids
    private static readonly uint[] Primary = { 1, 2, 3, 4, 5 };                 // Stärke, Geschick, Konstitution, Intelligenz, Willenskraft
    private static readonly uint[] Offensive = { 27, 22, 44 };                 // Kritische Treffer, Direkter Treffer, Entschlossenheit
    private static readonly uint[] Defensive = { 21, 24 };                     // Verteidigung, Magieabwehr
    private static readonly uint[] Melee = { 45, 19 };                         // Schnelligkeit, Unbeugsamkeit
    private static readonly uint[] Caster = { 46, 6 };                         // Zaubertempo, Frömmigkeit
    private static readonly uint[] Crafter = { 70, 71, 11 };                   // Kunstfertigkeit, Kontrolle, HP
    private static readonly uint[] Gatherer = { 72, 73, 10 };                  // Sammelgeschick, Expertise, SP

    public override string Id => "character";
    public override string Label => "Charakter";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.User;
    public override Vector2 DefaultSize => new(780f, 720f);
    public override Vector2 MinSize => new(560f, 420f);
    public override string Info => "Angelegte Ausrüstung, Klasse, durchschnittliche Gegenstandsstufe und Attribute";
    public override string[] Commands => new[] { "Character" };
    public override DalamudAgentId[] Agents => new[] { DalamudAgentId.Status };
    public override string[] Addons => new[] { "Character", "CharacterStatus", "CharacterProfile", "CharacterClass", "CharacterRepute" };

    public override void Draw(float s, bool editor, float scale)
    {
        // Ganze Seite scrollt bei Bedarf: oben Ausrüstung + Mitte (Modell, Name, Klasse), darunter die Werte über die volle Breite
        using var page = Dalamud.Interface.Utility.Raii.ImRaii.Child("##charpage", ImGui.GetContentRegionAvail(), false);
        if (!page.Success) return;
        var avail = ImGui.GetContentRegionAvail();
        avail.X -= 8f * s;
        var slot = C.SlotSize * 1.1f;
        var slotPx = slot * s;
        var gap = 16f * s;
        var textW = MathF.Min(170f * s, MathF.Max(80f * s, (avail.X - 2f * slotPx - 300f * s) / 2f));
        var colW = slotPx + 8f * s + textW;
        var centerW = MathF.Max(200f * s, avail.X - 2f * colW - 2f * gap);
        // Platz für den Kartenrand der Ausrüstungsplätze (ragt 4 px seitlich und 3 px nach oben heraus)
        var top = ImGui.GetCursorScreenPos() + new Vector2(4f * s, 3f * s);

        // ---- Ausrüstung links ----
        ImGui.SetCursorScreenPos(top);
        ImGui.BeginGroup();
        foreach (var i in LeftSlots) DrawGearRow(i, slot, textW, s, editor, false);
        ImGui.EndGroup();
        var bottom = ImGui.GetItemRectMax().Y;

        // ---- Ausrüstung rechts ----
        ImGui.SetCursorScreenPos(new Vector2(top.X + avail.X - colW, top.Y));
        ImGui.BeginGroup();
        foreach (var i in RightSlots) DrawGearRow(i, slot, textW, s, editor, true);
        ImGui.EndGroup();
        bottom = MathF.Max(bottom, ImGui.GetItemRectMax().Y);

        // ---- Mitte ----
        ImGui.SetCursorScreenPos(new Vector2(top.X + colW + gap, top.Y));
        ImGui.BeginGroup();
        DrawCenter(s, editor, slot, centerW);
        ImGui.EndGroup();
        bottom = MathF.Max(bottom, ImGui.GetItemRectMax().Y);

        // ---- Werte darunter, über die ganze Breite ----
        ImGui.SetCursorScreenPos(new Vector2(top.X, bottom + 10f * s));
        DrawAttributes(s, avail.X);
    }

    private void DrawGearRow(int slot, float slotSize, float textW, float s, bool editor, bool right)
    {
        var p = Theme.P;
        var it = ItemSlots.Get(InventoryType.EquippedItems, slot);
        var row = ItemSlots.IsEmpty(it) ? null : ItemSlots.Row(it->GetBaseItemId());
        var lh = ImGui.GetTextLineHeight();
        var slotPx = slotSize * s;
        var start = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();

        // Karte je Platz: Slotart oben (Akzent, klein, Großbuchstaben), darunter Name, darunter Gegenstandsstufe
        var slotLabel = Loc.T(SlotNames[slot]).ToUpperInvariant();
        string name;
        string sub;
        Vector4 nameCol;
        if (row is { } item)
        {
            name = item.Name.ExtractText();
            sub = $"{Loc.T("Gst.")} {item.LevelItem.RowId}";
            nameCol = item.Rarity > 1 ? Journal.JournalItems.RarityColor(item.Rarity) : p.Text;
        }
        else
        {
            name = Loc.T("Nicht angelegt");
            sub = "";
            nameCol = p.TextDim;
        }

        var cardMin = start - new Vector2(4f * s, 3f * s);
        var cardMax = start + new Vector2(slotPx + 8f * s + textW + 4f * s, slotPx + 3f * s);
        dl.AddRectFilled(cardMin, cardMax, Theme.U32(Theme.Alpha(p.Surface, row != null ? 0.45f : 0.22f)), 8f * s);
        // feiner Akzentstrich an der Außenseite
        var barX = right ? cardMax.X - 2f * s : cardMin.X;
        dl.AddRectFilled(new Vector2(barX, cardMin.Y + 6f * s), new Vector2(barX + 2f * s, cardMax.Y - 6f * s),
                         Theme.U32(Theme.Alpha(Theme.Accent, row != null ? 0.8f : 0.3f)), 1f * s);

        var textX = right ? start.X : start.X + slotPx + 8f * s;
        var iconX = right ? start.X + textW + 8f * s : start.X;
        float lhSmall;
        using (TextRenderer.PushUi(0.78f)) lhSmall = ImGui.GetTextLineHeight();
        var total = lhSmall + lh + (sub.Length > 0 ? lhSmall : 0f);
        var ty = start.Y + (slotPx - total) / 2f;

        void Line(string text, float y, Vector4 col, float factor)
        {
            if (factor != 1f)
            {
                using (TextRenderer.PushUi(factor))
                {
                    var t = Widgets.Ellipsize(text, textW);
                    var x = right ? textX + textW - ImGui.CalcTextSize(t).X : textX;
                    dl.AddText(new Vector2(x, y), Theme.U32(col), t);
                }
            }
            else
            {
                var t = Widgets.Ellipsize(text, textW);
                var x = right ? textX + textW - ImGui.CalcTextSize(t).X : textX;
                dl.AddText(new Vector2(x, y), Theme.U32(col), t);
            }
        }

        Line(slotLabel, ty, Theme.Alpha(Theme.Accent, row != null ? 0.95f : 0.6f), 0.78f);
        Line(name, ty + lhSmall, nameCol, 1f);
        if (sub.Length > 0) Line(sub, ty + lhSmall + lh, p.TextDim, 0.78f);

        // Klick auf die Karte (Text) oder das Feld: passende Gegenstände aus dem Arsenal zur Auswahl
        var pick = false;
        if (!editor)
        {
            ImGui.SetCursorScreenPos(new Vector2(textX, start.Y));
            pick |= ImGui.InvisibleButton($"##gearcard{slot}", new Vector2(MathF.Max(1f, textW), slotPx));
            if (ImGui.IsItemHovered())
            {
                dl.AddRect(cardMin, cardMax, Theme.U32(Theme.Alpha(Theme.Accent, 0.55f)), 8f * s, ImDrawFlags.None, 1f * s);
                if (row == null) Widgets.Tooltip(Loc.T("Klick: Gegenstand aus dem Arsenal anlegen"));
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(iconX, start.Y));
        ItemSlots.Draw(new SlotRef(InventoryType.EquippedItems, slot), s, editor, false, null, slotSize);
        if (!editor && ImGui.IsItemClicked(ImGuiMouseButton.Left) && !ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) pick = true;
        if (pick) GearPicker.Open(slot, Loc.T(SlotNames[slot]), right ? new Vector2(cardMin.X - 320f * s, cardMin.Y) : new Vector2(cardMax.X + 6f * s, cardMin.Y));
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + slotPx + 10f * s));
        ImGui.Dummy(new Vector2(textW + slotPx + 8f * s, 0));
    }

    private void DrawCenter(float s, bool editor, float slot, float w)
    {
        var p = Theme.P;
        var ps = PlayerState.Instance();
        var lp = Plugin.ObjectTable.LocalPlayer;
        var dl = ImGui.GetWindowDrawList();

        // 3D-Ansicht (so hoch wie die Ausrüstungsspalten)
        if (C.ShowModel)
        {
            var h = 6f * (slot * s + 10f * s) - 10f * s;
            CharaPreview.Draw(new Vector2(w, h), s, editor);
            ImGui.Dummy(new Vector2(0, 6f * s));
        }

        // Name
        var name = ps != null && ps->IsLoaded ? ps->CharacterNameString : lp?.Name.TextValue ?? "";
        using (TextRenderer.PushUi(1.35f, GameWindow.TitleFont))
        {
            var ts = ImGui.CalcTextSize(name);
            var pos = ImGui.GetCursorScreenPos();
            dl.AddText(new Vector2(pos.X + (w - ts.X) / 2f, pos.Y), Theme.U32(GameWindow.TitleColor), name);
            ImGui.Dummy(new Vector2(w, ts.Y));
        }

        // Klasse + Stufe + Seelenkristall
        var jobId = ps != null ? ps->CurrentClassJobId : (byte)0;
        var job = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(jobId);
        var lvl = ps != null ? ps->CurrentLevel : (short)0;
        var jobText = job is { } j ? $"{Capitalize(j.Name.ExtractText())} · {Loc.T("St.")} {lvl}" : "";
        {
            var lh = ImGui.GetTextLineHeight();
            var ic = lh * 1.4f;
            var ts = ImGui.CalcTextSize(jobText);
            var pos = ImGui.GetCursorScreenPos();
            var x = pos.X + (w - ts.X - ic - 6f * s) / 2f;
            if (jobId != 0)
            {
                var tex = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(62100u + jobId));
                dl.AddImage(tex.Handle, new Vector2(x, pos.Y), new Vector2(x + ic, pos.Y + ic), Vector2.Zero, Vector2.One);
            }

            dl.AddText(new Vector2(x + ic + 6f * s, pos.Y + (ic - lh) / 2f), Theme.U32(p.Text), jobText);
            ImGui.Dummy(new Vector2(w, ic + 4f * s));
        }

        // Durchschnittliche Gegenstandsstufe
        if (C.ShowItemLevel)
        {
            var il = AverageItemLevel();
            var label = Loc.T("Durchschnittliche Gegenstandsstufe");
            var val = il.ToString();
            var pos = ImGui.GetCursorScreenPos();
            // Beschriftung lief über den Rand, Zahl saß an der Unterkante. Jetzt Innenabstand
            // nach Raster, Beschriftung passt in die Breite (sonst Kurzform, sonst gekürzt), senkrecht nach sichtbarer Schrift.
            var padX = Spacing.Md * s;
            var padY = Spacing.Md * s;
            var room = w - 2f * padX;
            if (ImGui.CalcTextSize(label).X > room) label = Loc.T("Ø Gegenstandsstufe");
            if (ImGui.CalcTextSize(label).X > room) label = Widgets.Ellipsize(label, room);
            var li = TextRenderer.InkOfCurrent(label);
            TextRenderer.Ink vi;
            using (TextRenderer.PushUi(1.35f, TextFont.Meidinger)) vi = TextRenderer.InkOfCurrent(val);
            var labelY = pos.Y + padY;
            var valY = labelY + (li.Bottom - li.CapTop) + Spacing.Sm * s;
            var boxH = valY + vi.CapHeight + padY - pos.Y;
            dl.AddRectFilled(pos, pos + new Vector2(w, boxH), Theme.U32(Theme.Alpha(Theme.Accent, 0.12f)), 10f * s);
            TextRenderer.AddTextAt(dl, new Vector2(pos.X + w / 2f, labelY + li.CapHeight / 2f), label, Theme.U32(p.TextDim));
            using (TextRenderer.PushUi(1.35f, TextFont.Meidinger))
                TextRenderer.AddTextAt(dl, new Vector2(pos.X + w / 2f, valY + vi.CapHeight / 2f), val, Theme.U32(Theme.Accent));

            ImGui.Dummy(new Vector2(w, boxH + Spacing.Sm * s));
        }

        // Seelenkristall
        {
            var it = ItemSlots.Get(InventoryType.EquippedItems, 13);
            if (!ItemSlots.IsEmpty(it))
            {
                var pos = ImGui.GetCursorScreenPos();
                var sz = slot * 0.8f;
                ImGui.SetCursorScreenPos(new Vector2(pos.X + (w - sz * s) / 2f, pos.Y));
                ItemSlots.Draw(new SlotRef(InventoryType.EquippedItems, 13), s, editor, false, null, sz);
                ImGui.Dummy(new Vector2(0, 2f * s));
            }
        }
    }

    /// <summary>Werte in Gruppen-Spalten nebeneinander (so viele wie in die Breite passen), jede Gruppe untereinander.</summary>
    private void DrawAttributes(float s, float w)
    {
        var ps = PlayerState.Instance();
        var lp = Plugin.ObjectTable.LocalPlayer;
        if (!C.ShowAttributes || ps == null || !ps->IsLoaded) return;
        var jobId = ps->CurrentClassJobId;
        var job = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(jobId);
        var cat = job?.ClassJobCategory.RowId ?? 0;
        var isCrafter = cat == 33;  // Handwerker
        var isGatherer = cat == 32; // Sammler
        var role = job?.Role ?? 0;  // 1 Tank, 2/3 Nahkampf/Fernkampf, 4 Heiler
        var caster = job is { } jj && (jj.PrimaryStat == 4 || jj.PrimaryStat == 5);
        var sheet = Plugin.DataManager.GetExcelSheet<BaseParam>();
        var attrs = ps->Attributes.ToArray();

        // Gruppen als (Titel, Zeilen)
        var groups = new List<(string Title, List<(string Label, string Value, bool Primary)> Rows)>();
        List<(string, string, bool)> Rows(uint[] ids)
        {
            var list = new List<(string, string, bool)>();
            foreach (var id in ids)
            {
                var label = sheet.GetRowOrDefault(id) is { } bp ? bp.Name.ExtractText() : $"#{id}";
                var value = id < attrs.Length ? attrs[(int)id] : 0;
                list.Add((label, value.ToString("N0", Loc.Culture), job is { } jx && jx.PrimaryStat == id));
            }

            return list;
        }

        if (lp != null && !isCrafter && !isGatherer)
            groups.Add((Loc.T("Lebenspunkte und Mana"), new List<(string, string, bool)>
            {
                (Loc.T("LP"), lp.MaxHp.ToString("N0", Loc.Culture), false),
                (Loc.T("MP"), lp.MaxMp.ToString("N0", Loc.Culture), false),
            }));
        if (isCrafter) groups.Add((Loc.T("Handwerk"), Rows(Crafter)));
        else if (isGatherer) groups.Add((Loc.T("Sammeln"), Rows(Gatherer)));
        else
        {
            groups.Add((Loc.T("Grundwerte"), Rows(Primary)));
            groups.Add((Loc.T("Angriff"), Rows(Offensive)));
            groups.Add((Loc.T("Verteidigung"), Rows(Defensive)));
            groups.Add((Loc.T("Tempo und Rolle"), Rows(caster ? Caster : role == 1 ? Melee : new uint[] { 45 })));
        }

        var colGap = 16f * s;
        var cols = Math.Clamp((int)((w + colGap) / (200f * s + colGap)), 1, groups.Count);
        var colW = (w - (cols - 1) * colGap) / cols;
        var x0 = ImGui.GetCursorScreenPos().X;
        for (var start = 0; start < groups.Count; start += cols)
        {
            var rowTop = ImGui.GetCursorScreenPos().Y;
            var rowBottom = rowTop;
            for (var c = 0; c < cols && start + c < groups.Count; c++)
            {
                var (title, rows) = groups[start + c];
                ImGui.SetCursorScreenPos(new Vector2(x0 + c * (colW + colGap), rowTop));
                ImGui.BeginGroup();
                // Überschrift auf die Spaltenbreite begrenzt
                var tp = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddText(tp, Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), Widgets.Ellipsize(title.ToUpperInvariant(), colW));
                ImGui.Dummy(new Vector2(colW, ImGui.GetTextLineHeight() + 4f * s));
                foreach (var (label, value, primary) in rows)
                {
                    StatLine(label, value, colW, s, primary);
                }

                ImGui.EndGroup();
                rowBottom = MathF.Max(rowBottom, ImGui.GetItemRectMax().Y);
            }

            ImGui.SetCursorScreenPos(new Vector2(x0, rowBottom + 8f * s));
        }

        ImGui.Dummy(new Vector2(w, 0));
    }

    private static void StatLine(string label, string value, float w, float s, bool highlight)
    {
        var p = Theme.P;
        var pos = ImGui.GetCursorScreenPos();
        var lh = ImGui.GetTextLineHeight();
        var h = lh + 8f * s;
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Alpha(highlight ? Theme.Accent : p.Surface, highlight ? 0.18f : 0.6f)), 6f * s);
        var vs = ImGui.CalcTextSize(value);
        dl.AddText(pos + new Vector2(8f * s, 4f * s), Theme.U32(p.TextDim), Widgets.Ellipsize(label, w - vs.X - 24f * s));
        dl.AddText(new Vector2(pos.X + w - vs.X - 8f * s, pos.Y + 4f * s), Theme.U32(highlight ? Theme.Accent : p.Text), value);
        ImGui.Dummy(new Vector2(w, h));
    }

    private static string Capitalize(string t) => t.Length == 0 ? t : char.ToUpper(t[0]) + t[1..];

    /// <summary>Wie das Spiel: 12 Plätze (Waffe zählt doppelt, wenn sie zweihändig ist und kein Schild angelegt ist), ohne Gürtel/Seelenkristall.</summary>
    public static int AverageItemLevel()
    {
        var sum = 0;
        uint main = 0;
        var hasOff = false;
        for (var i = 0; i < 13; i++)
        {
            if (i == 5) continue;
            var it = ItemSlots.Get(InventoryType.EquippedItems, i);
            if (ItemSlots.IsEmpty(it)) continue;
            var row = ItemSlots.Row(it->GetBaseItemId());
            if (row == null) continue;
            var lv = (int)row.Value.LevelItem.RowId;
            sum += lv;
            if (i == 0) main = (uint)lv;
            if (i == 1) hasOff = true;
        }

        var mainIt = ItemSlots.Get(InventoryType.EquippedItems, 0);
        if (!hasOff && !ItemSlots.IsEmpty(mainIt) && ItemSlots.Row(mainIt->GetBaseItemId()) is { } m &&
            m.EquipSlotCategory.IsValid && m.EquipSlotCategory.Value.OffHand == -1)
            sum += (int)main;
        return sum / 12;
    }

    public override IEnumerable<PanelGroup> Groups()
    {
        yield return new PanelGroup("char.char", FontAwesomeIcon.User, "Charakter", () =>
        {
            var changed = false;
            var v = C.ShowItemLevel;
            if (Widgets.Toggle("Durchschnittliche Gegenstandsstufe", ref v)) { C.ShowItemLevel = v; changed = true; }
            v = C.ShowModel;
            if (Widgets.Toggle("3D-Ansicht des Charakters", ref v, "Zeigt dein Modell wie im Original (drehen per Ziehen, zoomen per Mausrad). Dafür läuft das Original-Charakterfenster unsichtbar im Hintergrund.")) { C.ShowModel = v; changed = true; }
            if (C.ShowModel)
            {
                var f = C.ModelRotateSpeed;
                if (Widgets.Slider("Drehempfindlichkeit", ref f, 0.02f, 2f, "%.2f", "Wie stark die Kamera beim Ziehen der Maus folgt (links/rechts und hoch/runter um das Modell).")) { C.ModelRotateSpeed = f; changed = true; }
                var cut = C.ModelCutout;
                if (Widgets.Toggle("Hintergrund entfernen", ref cut, "Entfernt den grauen Hintergrund des Spielbilds, das Modell steht direkt auf dem Fenster.")) { C.ModelCutout = cut; CharaCutout.Reset(); changed = true; }
                if (C.ModelCutout)
                {
                    f = C.ModelCutoutTolerance;
                    if (Widgets.Slider("Toleranz", ref f, 2f, 40f, "%.0f", "Höher = mehr vom Hintergrund wird entfernt (bei Resten), niedriger = schonender für graue Kleidung an den Rändern.")) { C.ModelCutoutTolerance = f; changed = true; }
                }
            }

            v = C.ShowAttributes;
            if (Widgets.Toggle("Attribute zeigen", ref v, "Grundwerte, Angriff, Verteidigung und Tempo der aktuellen Klasse (Handwerker/Sammler: ihre Werte).")) { C.ShowAttributes = v; changed = true; }
            return changed;
        }, PanelGroups.Copy(() => C, () => new CharacterSettings(), nameof(CharacterSettings.ShowItemLevel), nameof(CharacterSettings.ShowAttributes), nameof(CharacterSettings.ShowModel), nameof(CharacterSettings.ModelRotateSpeed), nameof(CharacterSettings.ModelCutout), nameof(CharacterSettings.ModelCutoutTolerance)), null, true);
        yield return CharacterUi.SlotGroup();
    }
}
