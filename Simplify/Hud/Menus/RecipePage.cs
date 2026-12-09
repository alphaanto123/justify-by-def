using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using Simplify.Hud.Journal;
using AgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Menus;

/// <summary>
/// Rezeptliste (Handwerk): Reiter je Handwerk, Suche über alle Rezepte, Liste nach Stufen, Details mit Zutaten und Bestand,
/// Sprung zu Rezepten der Zutaten, „Rezepte mit diesem Material“. Herstellen selbst läuft im Original (das Spiel bietet dafür
/// keine Funktion): „Herstellen …“ öffnet das Original-Rezeptbuch beim gewählten Rezept. Während des Herstellens bleibt das
/// Original unangetastet. Abgefangen werden auch „Rezeptliste“/„Rezepte mit diesem Material“ aus dem Gegenstandsmenü.
/// </summary>
public sealed unsafe class RecipePage : MenuPage
{
    public const string ElementId = "simplify.recipes";
    public override string Id => ElementId;
    public override string Title => "Rezeptliste";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Hammer;
    public override string Info => "Rezepte aller Handwerke mit Suche, Zutaten und Bestand; Herstellen öffnet das Original beim Rezept";
    public override AgentId[] Agents => new[] { AgentId.RecipeNote, AgentId.RecipeProductList };
    public override string[] Addons => new[] { "RecipeNote", "RecipeProductList" };
    public override bool Collection => false;
    public override Vector2 DefaultSize => new(900, 600);

    private sealed class Rec
    {
        public uint Id;
        public int Craft;
        public uint Item;
        public string Name = "";
        public string NameLower = "";
        public uint Icon;
        public int Level;
        public int Stars;
        public int Amount;
        public byte Rarity;
        public uint Book;
        public bool Expert;
        public bool Hq;
        public bool Quick;
        public int Craftsmanship;
        public int Control;
        public int Durability;
        public int Difficulty;
        public (uint Item, int Amount)[] Ingredients = Array.Empty<(uint, int)>();
    }

    private List<Rec>? all;
    private Dictionary<uint, List<Rec>>? byResult;
    private Dictionary<uint, List<Rec>>? byIngredient;
    private string[] craftNames = Array.Empty<string>();
    private int craft = -1;
    private uint? selected;
    private uint? scrollTo;
    private string search = "";
    /// <summary>Liste „Rezepte mit diesem Material“ (0 = aus).</summary>
    private uint usingItem;
    private string usingName = "";
    private readonly HashSet<string> bandOpen = new();

    public static RecipePage? Instance { get; private set; }

    public RecipePage() => Instance = this;

    private static readonly int[] CraftJobs = { 8, 9, 10, 11, 12, 13, 14, 15 };

    private void Load()
    {
        if (all != null) return;
        all = new List<Rec>();
        byResult = new Dictionary<uint, List<Rec>>();
        byIngredient = new Dictionary<uint, List<Rec>>();
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        craftNames = Enumerable.Range(0, 8).Select(i => Plugin.DataManager.GetExcelSheet<CraftType>().TryGetRow((uint)i, out var c) ? MenuExec.Text(c.Name) : "").ToArray();
        foreach (var r in Plugin.DataManager.GetExcelSheet<Recipe>())
        {
            var res = r.ItemResult.RowId;
            if (res == 0 || r.CraftType.RowId > 7 || !items.TryGetRow(res, out var item)) continue;
            var name = MenuExec.Text(item.Name);
            if (name.Length == 0) continue;
            var lt = r.RecipeLevelTable.ValueNullable;
            var ing = new List<(uint, int)>();
            for (var i = 0; i < r.Ingredient.Count; i++)
            {
                var id = r.Ingredient[i].RowId;
                var amt = i < r.AmountIngredient.Count ? r.AmountIngredient[i] : 0;
                if (id != 0 && amt > 0) ing.Add((id, amt));
            }

            var e = new Rec
            {
                Id = r.RowId, Craft = (int)r.CraftType.RowId, Item = res, Name = name, NameLower = name.ToLowerInvariant(), Icon = item.Icon,
                Level = lt?.ClassJobLevel ?? 0, Stars = lt?.Stars ?? 0, Amount = r.AmountResult, Rarity = item.Rarity, Book = r.SecretRecipeBook.RowId,
                Expert = r.IsExpert, Hq = r.CanHq, Quick = r.CanQuickSynth, Craftsmanship = r.RequiredCraftsmanship, Control = r.RequiredControl,
                Durability = lt is { } l1 ? l1.Durability * r.DurabilityFactor / 100 : 0,
                Difficulty = lt is { } l2 ? l2.Difficulty * r.DifficultyFactor / 100 : 0,
                Ingredients = ing.ToArray(),
            };
            all.Add(e);
            if (!byResult.TryGetValue(res, out var lr)) byResult[res] = lr = new List<Rec>();
            lr.Add(e);
            foreach (var (iid, _) in e.Ingredients)
            {
                if (!byIngredient.TryGetValue(iid, out var li)) byIngredient[iid] = li = new List<Rec>();
                li.Add(e);
            }
        }

        all.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : a.Stars != b.Stars ? a.Stars.CompareTo(b.Stars) : a.Id.CompareTo(b.Id));
    }

    private static int CraftLevel(int craftType)
    {
        var rn = RecipeNote.Instance();
        return rn == null ? 0 : rn->GetCraftTypeLevel((byte)craftType);
    }

    private static int CurrentCraft()
    {
        var ps = PlayerState.Instance();
        var job = ps != null ? (int)ps->CurrentClassJobId : 0;
        return job is >= 8 and <= 15 ? job - 8 : -1;
    }

    private static bool BookOk(Rec r) => r.Book == 0 || PlayerState.Instance()->IsSecretRecipeBookUnlocked(r.Book);

    private static int Held(uint item)
    {
        var im = InventoryManager.Instance();
        if (im == null) return 0;
        return im->GetInventoryItemCount(item) + im->GetInventoryItemCount(item, true);
    }

    // ---------------------------------------------------------------- Öffnen von außen

    /// <summary>Rezept auswählen (Original „Rezept öffnen“).</summary>
    public void SelectRecipe(uint recipeId)
    {
        Load();
        var r = all!.FirstOrDefault(x => x.Id == recipeId);
        if (r == null) return;
        usingItem = 0;
        search = "";
        craft = r.Craft;
        selected = r.Id;
        scrollTo = r.Id;
    }

    /// <summary>Rezepte für einen Gegenstand (Gegenstandsmenü „Rezeptliste“).</summary>
    public void SelectResult(uint itemId)
    {
        Load();
        if (!byResult!.TryGetValue(itemId, out var list) || list.Count == 0) return;
        var cur = CurrentCraft();
        SelectRecipe((list.FirstOrDefault(r => r.Craft == cur) ?? list[0]).Id);
    }

    /// <summary>Liste „Rezepte mit diesem Material“.</summary>
    public void ShowUsing(uint itemId)
    {
        Load();
        usingItem = itemId;
        usingName = Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(itemId, out var it) ? MenuExec.Text(it.Name) : "";
        search = "";
        selected = byIngredient!.TryGetValue(itemId, out var l) && l.Count > 0 ? l[0].Id : selected;
    }

    public override void OnOpen()
    {
        Load();
        if (craft < 0) craft = Math.Max(0, CurrentCraft());
    }

    // ---------------------------------------------------------------- Zeichnen

    public override void Draw(Vector2 size, float s, bool editor)
    {
        Load();
        if (craft < 0) craft = Math.Max(0, CurrentCraft());
        var p = P;
        var start = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var pad = 14f * s;
        var fh = ImGui.GetFrameHeight();
        var barY = start.Y + 10f * s;

        // Suche rechts
        var searchW = MathF.Min(240f * s, size.X * 0.3f);
        ImGui.SetCursorScreenPos(new Vector2(start.X + size.X - pad - searchW, barY));
        ImGui.SetNextItemWidth(searchW);
        if (SharedUi.Widgets.InputHint("##recsearch", Loc.T("Rezept suchen …"), ref search, 64) && search.Length > 0) usingItem = 0;

        // Handwerke als Chips
        var x0 = start.X + pad;
        var cx = x0;
        var cy = barY;
        var rows = 1;
        var right = start.X + size.X - pad - searchW - 12f * s;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        for (var i = 0; i < 8; i++)
        {
            var lv = CraftLevel(i);
            var label = lv > 0 ? $"{craftNames[i]} {lv}" : craftNames[i];
            var w = ChipWidth(label, s);
            if (cx + w > right && cx > x0)
            {
                cx = x0;
                cy += fh + 6f * s;
                rows++;
            }

            ImGui.SetCursorScreenPos(new Vector2(cx, cy));
            if (Chip(label, craft == i && search.Length == 0 && usingItem == 0, s) && !editor)
            {
                craft = i;
                search = "";
                usingItem = 0;
            }

            cx += w + 6f * s;
        }

        ImGui.PopStyleVar();

        var top = barY + rows * (fh + 6f * s) + 4f * s;
        var listW = Math.Clamp(size.X * 0.36f, 220f * s, 360f * s);
        var bodyH = start.Y + size.Y - top;
        ImGui.SetCursorScreenPos(new Vector2(start.X, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8f, 6f) * s))
        using (var child = ImRaii.Child("##reclist", new Vector2(listW, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawList(s, editor);
        }

        dl.AddRectFilled(new Vector2(start.X + listW, top), new Vector2(start.X + listW + 1f, top + bodyH), Theme.U32(p.Border));
        ImGui.SetCursorScreenPos(new Vector2(start.X + listW + 1f, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(18f, 12f) * s))
        using (var child = ImRaii.Child("##recdetail", new Vector2(size.X - listW - 1f, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawDetail(s, editor);
        }
    }

    private List<Rec> Filtered()
    {
        var q = search.Trim().ToLowerInvariant();
        if (q.Length > 0) return all!.Where(r => r.NameLower.Contains(q)).Take(400).ToList();
        if (usingItem != 0) return byIngredient!.TryGetValue(usingItem, out var l) ? l : new List<Rec>();
        return all!.Where(r => r.Craft == craft).ToList();
    }

    private void DrawList(float s, bool editor)
    {
        var p = P;
        var items = Filtered();
        var flat = search.Trim().Length > 0 || usingItem != 0;
        if (usingItem != 0)
        {
            SectionHeader(string.Format(Loc.T("Mit Material: {0}"), usingName), items.Count, s);
            if (SharedUi.Widgets.Button(Loc.T("Zurück zur Liste") + "##recback")) usingItem = 0;
        }
        else if (flat)
            SectionHeader(Loc.T("Suchergebnisse"), items.Count, s);

        if (items.Count == 0)
        {
            Empty("Keine Treffer.", s);
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var rowH = lineH * 2f + 10f * s;
        var winTop = ImGui.GetWindowPos().Y;
        var winBottom = winTop + ImGui.GetWindowSize().Y;
        var lvCraft = CraftLevel(craft);
        string? band = null;
        var open = true;
        foreach (var r in items)
        {
            if (!flat)
            {
                var b = r.Level <= 0 ? "?" : $"{Loc.T("St.")} {(r.Level - 1) / 5 * 5 + 1}–{(r.Level - 1) / 5 * 5 + 5}";
                if (r.Level > 100 || r.Stars > 0 && r.Level >= 50 && r.Level % 10 == 0) b = $"{Loc.T("St.")} {r.Level}";
                if (b != band)
                {
                    band = b;
                    var key = craft + b;
                    open = bandOpen.Contains(key) || (selected is { } sid && items.Any(x => x.Id == sid && BandOf(x) == b && bandOpen.Add(key)));
                    var hp = ImGui.GetCursorScreenPos();
                    var w = ImGui.GetContentRegionAvail().X;
                    var hh = lineH + 8f * s;
                    var vis = hp.Y + hh >= winTop && hp.Y <= winBottom;
                    if (ImGui.InvisibleButton("##band" + key, new Vector2(w, hh)) && !editor)
                    {
                        if (!bandOpen.Remove(key)) bandOpen.Add(key);
                        open = !open;
                    }

                    if (vis)
                    {
                        if (ImGui.IsItemHovered()) dl.AddRectFilled(hp, hp + new Vector2(w, hh), Theme.U32(Theme.Alpha(p.SurfaceHover, 0.6f)), 6f * s);
                        FaIcon(dl, hp + new Vector2(10f * s, hh / 2f), open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, Theme.U32(p.TextDim), 0.7f * s);
                        var reach = r.Level <= lvCraft;
                        dl.AddText(new Vector2(hp.X + 22f * s, hp.Y + 4f * s), Theme.U32(Theme.Alpha(reach ? Theme.Accent : p.TextDim, 0.9f)), b.ToUpperInvariant());
                    }
                }

                if (!open) continue;
            }

            var pos = ImGui.GetCursorScreenPos();
            var rw = ImGui.GetContentRegionAvail().X;
            if (scrollTo == r.Id)
            {
                ImGui.SetScrollHereY(0.3f);
                scrollTo = null;
            }

            if (pos.Y + rowH < winTop || pos.Y > winBottom)
            {
                ImGui.Dummy(new Vector2(rw, rowH));
                continue;
            }

            if (ImGui.InvisibleButton("##rec" + r.Id, new Vector2(rw, rowH)) && !editor) selected = r.Id;
            var hovered = ImGui.IsItemHovered();
            var sel = selected == r.Id;
            if (sel)
            {
                dl.AddRectFilled(pos, pos + new Vector2(rw, rowH), Theme.U32(Theme.Alpha(Theme.Accent, 0.18f)), 8f * s);
                dl.AddRectFilled(pos + new Vector2(0, 6f * s), pos + new Vector2(3f * s, rowH - 6f * s), Theme.U32(Theme.Accent), 2f * s);
            }
            else if (hovered)
                dl.AddRectFilled(pos, pos + new Vector2(rw, rowH), Theme.U32(p.SurfaceHover), 8f * s);

            var iconS = rowH - 10f * s;
            var ia = pos + new Vector2(8f * s, 5f * s);
            var reachable = r.Level <= CraftLevel(r.Craft) && BookOk(r);
            GameIcon(dl, r.Icon, ia, ia + new Vector2(iconS), !reachable, 5f * s);
            var tx = ia.X + iconS + 8f * s;
            var nameCol = reachable ? JournalItems.RarityColor(r.Rarity) : p.TextDim;
            dl.AddText(new Vector2(tx, pos.Y + 5f * s), Theme.U32(nameCol), Widgets.Ellipsize(r.Name, pos.X + rw - tx - 6f * s));
            var sub = $"{Loc.T("St.")} {r.Level}{new string('★', r.Stars)}";
            if (flat) sub = craftNames[r.Craft] + " · " + sub;
            if (r.Book != 0) sub += " · " + Loc.T("Meisterbuch");
            dl.AddText(new Vector2(tx, pos.Y + 5f * s + lineH), Theme.U32(p.TextDim), Widgets.Ellipsize(sub, pos.X + rw - tx - 6f * s));
        }
    }

    private static string BandOf(Rec r)
    {
        var b = r.Level <= 0 ? "?" : $"{Loc.T("St.")} {(r.Level - 1) / 5 * 5 + 1}–{(r.Level - 1) / 5 * 5 + 5}";
        if (r.Level > 100 || r.Stars > 0 && r.Level >= 50 && r.Level % 10 == 0) b = $"{Loc.T("St.")} {r.Level}";
        return b;
    }

    private void DrawDetail(float s, bool editor)
    {
        var p = P;
        var r = selected is { } id ? all!.FirstOrDefault(x => x.Id == id) : null;
        if (r == null)
        {
            Empty("Rezept wählen.", s);
            return;
        }

        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var w = ImGui.GetContentRegionAvail().X;

        // Kopf: Symbol, Name, Stufe
        var pos = ImGui.GetCursorScreenPos();
        var big = 52f * s;
        GameIcon(dl, r.Icon, pos, pos + new Vector2(big), false, 8f * s);
        ImGui.SetCursorScreenPos(pos);
        ImGui.InvisibleButton("##recres", new Vector2(big));
        if (ImGui.IsItemHovered()) JournalItems.Tooltip(r.Item, 1f, null);
        var tx = pos.X + big + 14f * s;
        using (TextRenderer.PushUi(1.25f, FontPalette.Get(FontPalette.Title).Font))
            dl.AddText(new Vector2(tx, pos.Y + 2f * s), Theme.U32(JournalItems.RarityColor(r.Rarity)), Widgets.Ellipsize(r.Name + (r.Amount > 1 ? $" ×{r.Amount}" : ""), w - big - 20f * s));
        var info = $"{craftNames[r.Craft]} · {Loc.T("St.")} {r.Level}{new string('★', r.Stars)}";
        var lv = CraftLevel(r.Craft);
        if (r.Level > lv) info += " · " + string.Format(Loc.T("deine Stufe: {0}"), lv);
        dl.AddText(new Vector2(tx, pos.Y + big - lineH - 2f * s), Theme.U32(r.Level > lv ? new Vector4(1f, 0.6f, 0.45f, 1f) : p.TextDim), info);
        ImGui.SetCursorScreenPos(pos + new Vector2(0, big + 12f * s));

        // Merkmale
        var tags = new List<string>();
        if (r.Hq) tags.Add(Loc.T("HQ möglich"));
        if (r.Quick) tags.Add(Loc.T("Schnellsynthese"));
        if (r.Expert) tags.Add(Loc.T("Expertenrezept"));
        if (r.Book != 0) tags.Add(BookOk(r) ? Loc.T("Meisterbuch") : Loc.T("Meisterbuch fehlt"));
        if (r.Craftsmanship > 0) tags.Add($"{Loc.T("Kunstfertigkeit")} {r.Craftsmanship}");
        if (r.Control > 0) tags.Add($"{Loc.T("Kontrolle")} {r.Control}");
        if (r.Durability > 0) tags.Add($"{Loc.T("Haltbarkeit")} {r.Durability}");
        if (r.Difficulty > 0) tags.Add($"{Loc.T("Schwierigkeit")} {r.Difficulty}");
        var tp = ImGui.GetCursorScreenPos();
        var tcx = tp.X;
        var tcy = tp.Y;
        foreach (var t in tags)
        {
            var ts = ImGui.CalcTextSize(t);
            var tw = ts.X + 14f * s;
            if (tcx + tw > tp.X + w && tcx > tp.X)
            {
                tcx = tp.X;
                tcy += lineH + 10f * s;
            }

            dl.AddRectFilled(new Vector2(tcx, tcy), new Vector2(tcx + tw, tcy + lineH + 6f * s), Theme.U32(p.SurfaceHover), (lineH + 6f * s) / 2f);
            dl.AddText(new Vector2(tcx + 7f * s, tcy + 3f * s), Theme.U32(p.Text), t);
            tcx += tw + 6f * s;
        }

        ImGui.SetCursorScreenPos(new Vector2(tp.X, tcy + lineH + 16f * s));

        // Knöpfe
        if (!editor && Widgets.AccentButton(Loc.T("Herstellen …")))
            OpenOriginalAt(r.Id);
        if (ImGui.IsItemHovered()) Widgets.Tooltip(Loc.T("Öffnet das Rezeptbuch des Spiels bei diesem Rezept (dort wird hergestellt)."));
        ImGui.SameLine();
        if (!editor && SharedUi.Widgets.Button(Loc.T("Rezepte mit diesem Gegenstand als Material"))) ShowUsing(r.Item);
        ImGui.Dummy(new Vector2(0, 8f * s));

        // Zutaten
        GameWindows.GameWindow.SectionTitle(Loc.T("Zutaten"), s);
        var rowH = 38f * s;
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        foreach (var (iid, amt) in r.Ingredients)
        {
            if (!items.TryGetRow(iid, out var it)) continue;
            var rp = ImGui.GetCursorScreenPos();
            var rw = ImGui.GetContentRegionAvail().X;
            var clicked = ImGui.InvisibleButton("##ing" + iid, new Vector2(rw, rowH));
            var hovered = ImGui.IsItemHovered() && !editor;
            var craftable = byResult!.ContainsKey(iid);
            if (hovered)
            {
                dl.AddRectFilled(rp, rp + new Vector2(rw, rowH), Theme.U32(p.SurfaceHover), 6f * s);
                JournalItems.Tooltip(iid, 1f, craftable ? Loc.T("Klick: Rezept dieser Zutat · Rechtsklick: Rezepte mit diesem Material") : Loc.T("Rechtsklick: Rezepte mit diesem Material"));
            }

            if (clicked && craftable && !editor) SelectResult(iid);
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) ShowUsing(iid);
            var isz = rowH - 6f * s;
            GameIcon(dl, it.Icon, rp + new Vector2(4f * s, 3f * s), rp + new Vector2(4f * s + isz, 3f * s + isz), false, 5f * s);
            var nx = rp.X + isz + 14f * s;
            var held = Held(iid);
            var have = $"{held} / {amt}";
            var hs = ImGui.CalcTextSize(have);
            dl.AddText(new Vector2(nx, rp.Y + (rowH - lineH) / 2f), Theme.U32(JournalItems.RarityColor(it.Rarity)),
                       Widgets.Ellipsize(MenuExec.Text(it.Name), rw - (nx - rp.X) - hs.X - 40f * s));
            if (craftable)
                FaIcon(dl, new Vector2(rp.X + rw - hs.X - 24f * s, rp.Y + rowH / 2f), FontAwesomeIcon.Hammer, Theme.U32(p.TextDim), 0.6f * s);
            dl.AddText(new Vector2(rp.X + rw - hs.X - 6f * s, rp.Y + (rowH - lineH) / 2f),
                       Theme.U32(held >= amt ? Theme.Accent : new Vector4(1f, 0.55f, 0.45f, 1f)), have);
        }
    }

    // ---------------------------------------------------------------- Original

    private static bool passThrough;

    /// <summary>Original-Rezeptbuch beim Rezept öffnen (zum Herstellen).</summary>
    public static void OpenOriginalAt(uint recipeId)
    {
        MenusUi.AllowOriginal(ElementId);
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var agent = AgentRecipeNote.Instance();
            if (agent == null) return;
            passThrough = true;
            try { agent->OpenRecipeByRecipeId(recipeId); }
            finally { passThrough = false; }
        });
    }

    /// <summary>Während des Herstellens zeigt das Spiel das Rezeptbuch selbst: nicht eingreifen.</summary>
    public static bool Crafting =>
        Plugin.Condition[ConditionFlag.Crafting] || Plugin.Condition[ConditionFlag.PreparingToCraft] || Plugin.Condition[ConditionFlag.ExecutingCraftingAction];

    // Hooks: Rezept öffnen / Rezeptliste eines Gegenstands / Rezepte mit diesem Material
    private delegate void OpenDelegate(AgentRecipeNote* agent, uint recipeId);
    private delegate void SearchItemDelegate(AgentRecipeNote* agent, uint itemId, uint a3);
    private delegate void UsingDelegate(AgentRecipeProductList* agent, uint itemId);
    private static Hook<OpenDelegate>? openHook;
    private static Hook<SearchItemDelegate>? searchHook;
    private static Hook<UsingDelegate>? usingHook;

    public static void InitHooks()
    {
        try
        {
            openHook = Plugin.Interop.HookFromAddress<OpenDelegate>((nint)AgentRecipeNote.MemberFunctionPointers.OpenRecipeByRecipeIdInternal, OpenDetour);
            openHook.Enable();
            searchHook = Plugin.Interop.HookFromAddress<SearchItemDelegate>((nint)AgentRecipeNote.MemberFunctionPointers.SearchRecipeByItemId, SearchDetour);
            searchHook.Enable();
            usingHook = Plugin.Interop.HookFromAddress<UsingDelegate>((nint)AgentRecipeProductList.MemberFunctionPointers.SearchForRecipesUsingItem, UsingDetour);
            usingHook.Enable();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Rezept-Hooks fehlgeschlagen, Links aus dem Gegenstandsmenü öffnen das Original");
        }
    }

    public static void DisposeHooks()
    {
        openHook?.Dispose();
        searchHook?.Dispose();
        usingHook?.Dispose();
        openHook = null;
        searchHook = null;
        usingHook = null;
    }

    private static bool Take => !passThrough && Instance != null && MenusUi.Replacing(ElementId);

    private static void OpenDetour(AgentRecipeNote* agent, uint recipeId)
    {
        if (Take)
        {
            try
            {
                Instance!.SelectRecipe(recipeId);
                MenusUi.ShowPage(Instance);
                return;
            }
            catch (Exception ex) { Plugin.Log.Debug(ex, "[Simplify] Rezept öffnen"); }
        }

        openHook!.Original(agent, recipeId);
    }

    private static void SearchDetour(AgentRecipeNote* agent, uint itemId, uint a3)
    {
        if (Take)
        {
            try
            {
                Instance!.SelectResult(itemId);
                MenusUi.ShowPage(Instance);
                return;
            }
            catch (Exception ex) { Plugin.Log.Debug(ex, "[Simplify] Rezeptliste"); }
        }

        searchHook!.Original(agent, itemId, a3);
    }

    private static void UsingDetour(AgentRecipeProductList* agent, uint itemId)
    {
        if (Take)
        {
            try
            {
                Instance!.ShowUsing(itemId);
                MenusUi.ShowPage(Instance);
                return;
            }
            catch (Exception ex) { Plugin.Log.Debug(ex, "[Simplify] Rezepte mit Material"); }
        }

        usingHook!.Original(agent, itemId);
    }

    public override IEnumerable<PanelGroup> PanelGroups(string? titlePrefix = null) => Array.Empty<PanelGroup>();
}
