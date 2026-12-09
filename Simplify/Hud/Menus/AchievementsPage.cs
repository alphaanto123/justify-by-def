using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using AgentId = Dalamud.Game.Agent.AgentId;
using GameAchievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace Simplify.Hud.Menus;

/// <summary>
/// Erfolge: links Arten/Kategorien mit Fortschritt, rechts die Erfolge der Kategorie (oder Suchtreffer) mit Punkten,
/// Belohnung und – auf Klick – Fortschritt vom Server. Abgeschlossene Erfolge lädt das Spiel erst auf Anfrage (wie das Original).
/// </summary>
public sealed unsafe class AchievementsPage : MenuPage
{
    public const string ElementId = "simplify.achievements";
    public override string Id => ElementId;
    public override string Title => "Erfolge";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Trophy;
    public override string Info => "Erfolge nach Kategorie mit Suche, Punkten, Belohnungen und Fortschritt";
    public override AgentId[] Agents => new[] { AgentId.Achievement };
    public override string[] Addons => new[] { "Achievement" };
    public override Vector2 DefaultSize => new(860, 580);

    private sealed class Entry
    {
        public uint Id;
        public string Name = "";
        public string NameLower = "";
        public string Description = "";
        public uint Icon;
        public int Points;
        public uint Category;
        public int Order;
        public string Reward = "";
        public bool HideName;
        public bool HideIfOpen;
    }

    private sealed class Cat
    {
        public uint Id;
        public string Name = "";
        public string Kind = "";
        public int KindOrder;
        public int Order;
        public List<Entry> Items = new();
        public int Done;
    }

    private List<Cat>? cats;
    private Dictionary<uint, Entry>? byId;
    private uint selectedCat;
    private uint? selected;
    private string search = "";
    public override string Query { get => search; set => search = value; }
    private bool requested;
    private long nextCount;
    private int donePoints;
    private int doneCount;
    private readonly HashSet<string> kindOpen = new();

    private void Load()
    {
        if (cats != null) return;
        cats = new List<Cat>();
        byId = new Dictionary<uint, Entry>();
        var catMap = new Dictionary<uint, Cat>();
        foreach (var c in Plugin.DataManager.GetExcelSheet<AchievementCategory>())
        {
            if (c.HideCategory || c.AchievementKind.RowId == 0) continue;
            var name = MenuExec.Text(c.Name);
            if (name.Length == 0) continue;
            var kind = c.AchievementKind.ValueNullable;
            var cat = new Cat
            {
                Id = c.RowId, Name = name, Kind = kind is { } k ? MenuExec.Text(k.Name) : "", KindOrder = kind?.Order ?? 99, Order = c.Order,
            };
            catMap[c.RowId] = cat;
        }

        foreach (var a in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Achievement>())
        {
            if (!catMap.TryGetValue(a.AchievementCategory.RowId, out var cat)) continue;
            var name = MenuExec.Text(a.Name);
            if (name.Length == 0) continue;
            var hide = a.AchievementHideCondition.ValueNullable;
            var reward = new List<string>();
            if (a.Title.ValueNullable is { } t)
            {
                var tn = MenuExec.Text(t.Masculine);
                if (tn.Length > 0) reward.Add($"{Loc.T("Titel")}: {tn}");
            }

            if (a.Item.RowId != 0 && a.Item.ValueNullable is { } it)
            {
                var iname = MenuExec.Text(it.Name);
                if (iname.Length > 0) reward.Add($"{Loc.T("Gegenstand")}: {iname}");
            }

            var e = new Entry
            {
                Id = a.RowId, Name = name, NameLower = name.ToLowerInvariant(), Description = MenuExec.Text(a.Description), Icon = a.Icon,
                Points = a.Points, Category = cat.Id, Order = a.Order, Reward = string.Join(" · ", reward),
                HideName = hide?.HideName ?? false, HideIfOpen = hide?.HideAchievement ?? false,
            };
            cat.Items.Add(e);
            byId[e.Id] = e;
        }

        foreach (var c in catMap.Values.Where(c => c.Items.Count > 0))
        {
            c.Items.Sort((x, y) => x.Order != y.Order ? x.Order.CompareTo(y.Order) : x.Id.CompareTo(y.Id));
            cats.Add(c);
        }

        cats.Sort((x, y) => x.KindOrder != y.KindOrder ? x.KindOrder.CompareTo(y.KindOrder) : x.Order.CompareTo(y.Order));
        if (selectedCat == 0 && cats.Count > 0) selectedCat = cats[0].Id;
    }

    private static GameAchievement* Game => GameAchievement.Instance();
    private static bool Loaded => Game != null && Game->IsLoaded();

    private static bool Done(Entry e) => Loaded && Game->IsComplete((int)e.Id);

    public override void OnOpen()
    {
        requested = false;
        nextCount = 0;
    }

    private void EnsureRequested()
    {
        if (requested || Loaded) return;
        requested = true;
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var a = GameAchievement.Instance();
            if (a != null && !a->IsLoaded()) a->RequestCompletedAchievements();
        });
    }

    private void Count()
    {
        if (Environment.TickCount64 < nextCount || cats == null) return;
        nextCount = Environment.TickCount64 + 3000;
        donePoints = 0;
        doneCount = 0;
        foreach (var c in cats)
        {
            c.Done = 0;
            foreach (var e in c.Items)
            {
                if (!Done(e)) continue;
                c.Done++;
                doneCount++;
                donePoints += e.Points;
            }
        }
    }

    private bool Visible(Entry e) => !e.HideIfOpen || Done(e);

    public override void Draw(Vector2 size, float s, bool editor)
    {
        Load();
        EnsureRequested();
        Count();
        var p = P;
        var start = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var pad = Spacing.Lg * s; // wie der Innenrand der übrigen Spielfenster (GameWindow.BodyPadding)
        var fh = ImGui.GetFrameHeight();

        // ---- Kopf: Suche + Punkte ----
        var barY = start.Y + Spacing.Md * s;
        var total = byId!.Values.Count(Visible);
        var summary = Loaded ? string.Format(Loc.T("{0} von {1} Erfolgen · {2} Punkte"), doneCount, total, donePoints) : Loc.T("Erfolge werden geladen …");
        dl.AddText(new Vector2(start.X + pad, barY + (fh - ImGui.GetTextLineHeight()) / 2f), Theme.U32(p.TextDim), summary);
        var searchW = MathF.Min(260f * s, size.X * 0.35f);
        ImGui.SetCursorScreenPos(new Vector2(start.X + size.X - pad - searchW, barY));
        ImGui.SetNextItemWidth(searchW);
        SharedUi.Widgets.InputHint("##achsearch", Loc.T("Erfolg suchen …"), ref search, 64);

        var top = barY + fh + 10f * s;
        var listW = Math.Clamp(size.X * 0.3f, 180f * s, 300f * s);
        var bodyH = start.Y + size.Y - top;

        // ---- links: Kategorien ----
        ImGui.SetCursorScreenPos(new Vector2(start.X, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8f, 6f) * s))
        using (var child = ImRaii.Child("##achcats", new Vector2(listW, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawCategories(s, editor);
        }

        dl.AddRectFilled(new Vector2(start.X + listW, top), new Vector2(start.X + listW + 1f, top + bodyH), Theme.U32(p.Border));

        // ---- rechts: Erfolge ----
        ImGui.SetCursorScreenPos(new Vector2(start.X + listW + 1f, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(pad, 6f * s)))
        using (var child = ImRaii.Child("##achlist", new Vector2(size.X - listW - 1f, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawAchievements(s, editor);
        }
    }

    private void DrawCategories(float s, bool editor)
    {
        var p = P;
        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        string? kind = null;
        var open = true;
        foreach (var c in cats!)
        {
            if (c.Kind != kind)
            {
                kind = c.Kind;
                if (kindOpen.Count == 0 && cats.Count > 0) kindOpen.Add(cats[0].Kind);
                open = kindOpen.Contains(kind);
                var hp = ImGui.GetCursorScreenPos();
                var w = ImGui.GetContentRegionAvail().X;
                var hh = lineH + 8f * s;
                if (ImGui.InvisibleButton("##kind" + kind, new Vector2(w, hh)) && !editor)
                {
                    if (!kindOpen.Remove(kind)) kindOpen.Add(kind);
                    open = !open;
                }

                if (ImGui.IsItemHovered()) dl.AddRectFilled(hp, hp + new Vector2(w, hh), Theme.U32(Theme.Alpha(p.SurfaceHover, 0.6f)), 6f * s);
                FaIcon(dl, hp + new Vector2(10f * s, hh / 2f), open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, Theme.U32(p.TextDim), 0.7f * s);
                dl.AddText(new Vector2(hp.X + 22f * s, hp.Y + 4f * s), Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)),
                           Widgets.Ellipsize(kind.ToUpperInvariant(), w - 30f * s));
            }

            if (!open) continue;
            var pos = ImGui.GetCursorScreenPos();
            var rw = ImGui.GetContentRegionAvail().X;
            var rh = lineH + 10f * s;
            var sel = search.Length == 0 && c.Id == selectedCat;
            if (ImGui.InvisibleButton("##cat" + c.Id, new Vector2(rw, rh)) && !editor)
            {
                selectedCat = c.Id;
                search = "";
                selected = null;
            }

            var hovered = ImGui.IsItemHovered();
            if (sel)
            {
                dl.AddRectFilled(pos, pos + new Vector2(rw, rh), Theme.U32(Theme.Alpha(Theme.Accent, 0.18f)), 6f * s);
                dl.AddRectFilled(pos + new Vector2(0, 5f * s), pos + new Vector2(3f * s, rh - 5f * s), Theme.U32(Theme.Accent), 2f * s);
            }
            else if (hovered)
                dl.AddRectFilled(pos, pos + new Vector2(rw, rh), Theme.U32(p.SurfaceHover), 6f * s);

            var vis = c.Items.Count(Visible);
            var cnt = Loaded ? $"{c.Done}/{vis}" : vis.ToString();
            var cs = ImGui.CalcTextSize(cnt);
            var full = Loaded && c.Done >= vis;
            dl.AddText(new Vector2(pos.X + 14f * s, pos.Y + 5f * s), Theme.U32(p.Text), Widgets.Ellipsize(c.Name, rw - cs.X - 30f * s));
            dl.AddText(new Vector2(pos.X + rw - cs.X - 6f * s, pos.Y + 5f * s), Theme.U32(full ? Theme.Accent : p.TextDim), cnt);
        }
    }

    private void DrawAchievements(float s, bool editor)
    {
        var q = search.Trim().ToLowerInvariant();
        List<Entry> list;
        if (q.Length > 0)
        {
            list = byId!.Values.Where(e => Visible(e) && !(e.HideName && !Done(e)) && (e.NameLower.Contains(q) || e.Description.ToLowerInvariant().Contains(q)))
                         .Take(300).ToList();
            SectionHeader(Loc.T("Suchergebnisse"), list.Count, s);
        }
        else
        {
            var cat = cats!.FirstOrDefault(c => c.Id == selectedCat);
            if (cat == null)
            {
                Empty("Kategorie wählen.", s);
                return;
            }

            list = cat.Items.Where(Visible).ToList();
            SectionHeader(cat.Name, list.Count, s);
        }

        if (list.Count == 0)
        {
            Empty("Keine Treffer.", s);
            return;
        }

        var p = P;
        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var w = ImGui.GetContentRegionAvail().X;
        var winTop = ImGui.GetWindowPos().Y;
        var winBottom = winTop + ImGui.GetWindowSize().Y;
        var ga = Game;
        foreach (var e in list)
        {
            var done = Done(e);
            var isSel = selected == e.Id;
            var masked = e.HideName && !done;
            var name = masked ? "???" : e.Name;
            var desc = masked ? "" : e.Description;
            var textW = w - 64f * s - 70f * s;
            var descLines = desc.Length > 0 ? Widgets.WrapLines(desc, textW) : new List<string>();
            var extra = isSel ? (e.Reward.Length > 0 ? lineH : 0) + lineH + 10f * s : 0;
            var h = MathF.Max(52f * s, 10f * s + lineH * (1 + Math.Min(descLines.Count, isSel ? 6 : 2)) + extra + 6f * s);
            var pos = ImGui.GetCursorScreenPos();
            if (pos.Y + h < winTop || pos.Y > winBottom)
            {
                ImGui.Dummy(new Vector2(w, h));
                ImGui.Dummy(new Vector2(0, 2f * s));
                continue;
            }

            if (ImGui.InvisibleButton("##ach" + e.Id, new Vector2(w, h)) && !editor)
            {
                selected = isSel ? null : e.Id;
                if (!isSel && !done) RequestProgress(e.Id);
            }

            var hovered = ImGui.IsItemHovered() && !editor;
            var bg = isSel ? Theme.Alpha(Theme.Accent, 0.14f) : hovered ? p.SurfaceHover : Theme.Alpha(p.SurfaceHover, 0.35f);
            dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(bg), 8f * s);
            if (done) dl.AddRectFilled(pos + new Vector2(0, 8f * s), pos + new Vector2(3f * s, h - 8f * s), Theme.U32(Theme.Accent), 2f * s);

            var iconS = 40f * s;
            var ia = pos + new Vector2(10f * s, 6f * s);
            GameIcon(dl, e.Icon, ia, ia + new Vector2(iconS), !done, 6f * s);
            if (done) FaIcon(dl, ia + new Vector2(iconS - 6f * s, iconS - 6f * s), FontAwesomeIcon.CheckCircle, Theme.U32(Theme.Accent), 0.75f * s);

            var tx = ia.X + iconS + 12f * s;
            var ty = pos.Y + 6f * s;
            dl.AddText(new Vector2(tx, ty), Theme.U32(done ? p.Text : Theme.Mix(p.TextDim, p.Text, 0.6f)), Widgets.Ellipsize(name, textW));
            ty += lineH;
            for (var i = 0; i < Math.Min(descLines.Count, isSel ? 6 : 2); i++)
            {
                dl.AddText(new Vector2(tx, ty), Theme.U32(p.TextDim), descLines[i]);
                ty += lineH;
            }

            // Punkte rechts
            if (e.Points > 0)
            {
                var pt = e.Points.ToString();
                var ps = ImGui.CalcTextSize(pt);
                var c = new Vector2(pos.X + w - 30f * s, pos.Y + 26f * s);
                dl.AddCircleFilled(c, 15f * s, Theme.U32(Theme.Alpha(done ? Theme.Accent : p.SurfaceActive, done ? 0.35f : 1f)), 24);
                dl.AddText(c - ps / 2f, Theme.U32(p.Text), pt);
            }

            if (isSel)
            {
                if (e.Reward.Length > 0)
                {
                    dl.AddText(new Vector2(tx, ty), Theme.U32(Theme.Mix(Theme.Accent, p.Text, 0.4f)), Widgets.Ellipsize(e.Reward, textW));
                    ty += lineH;
                }

                ty += 4f * s;
                string label;
                var frac = done ? 1f : 0f;
                if (done) label = Loc.T("Abgeschlossen");
                else if (ga != null && ga->ProgressAchievementId == e.Id && ga->ProgressRequestState == GameAchievement.AchievementState.Loaded && ga->ProgressMax > 0)
                {
                    frac = Math.Clamp(ga->ProgressCurrent / (float)ga->ProgressMax, 0f, 1f);
                    label = $"{ga->ProgressCurrent} / {ga->ProgressMax}";
                }
                else label = Loc.T("Fortschritt wird abgefragt …");

                var bw = MathF.Min(textW, 320f * s);
                var bh = 6f * s;
                var by = ty + lineH / 2f - bh / 2f;
                dl.AddRectFilled(new Vector2(tx, by), new Vector2(tx + bw, by + bh), Theme.U32(p.SurfaceActive), bh / 2f);
                if (frac > 0) dl.AddRectFilled(new Vector2(tx, by), new Vector2(tx + bw * frac, by + bh), Theme.U32(Theme.Accent), bh / 2f);
                dl.AddText(new Vector2(tx + bw + 10f * s, ty), Theme.U32(p.TextDim), label);
            }

            ImGui.Dummy(new Vector2(0, 2f * s));
        }
    }

    private static void RequestProgress(uint id)
    {
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var a = GameAchievement.Instance();
            if (a != null) a->RequestAchievementProgress(id);
        });
    }

    public override IEnumerable<PanelGroup> PanelGroups(string? titlePrefix = null) => Array.Empty<PanelGroup>();
}
