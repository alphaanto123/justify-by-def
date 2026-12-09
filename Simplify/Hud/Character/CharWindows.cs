using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Simplify.Hud.GameWindows;

namespace Simplify.Hud.Character;

/// <summary>Eine Seite als eigenes Fenster.</summary>
public sealed class PageWindow : GameWindow
{
    public CharPage Page { get; }
    private readonly Vector2 offset;

    public PageWindow(CharPage page, int index) : base(page.ElementId, page.Label, page.Icon, CharacterUi.Area)
    {
        Page = page;
        // Vorschauen im Layout-Editor gestaffelt
        offset = new Vector2(-240f + 120f * index, -120f + 60f * index);
    }

    protected override Vector2 DefaultSize => Page.DefaultSize;
    protected override Vector2 MinSize => Page.MinSize;
    protected override Vector2 DefaultOffset => offset;
    protected override bool CanReplaceNative => true;
    protected override void OpenOriginal() => CharacterUi.OpenOriginal(Page);

    public override string? BlockedReason() =>
        Categories.CategoryUi.HostLabel(Page.Id) is { } cat ? string.Format(Loc.T("Im Hauptmenü-Fenster „{0}“ enthalten"), cat)
        : CharacterUi.InBundle(Page) ? Loc.T("Im Sammelfenster „Charakter & Besitz“ enthalten") : null;

    protected override float DrawHeaderCenter(float x, float right, float mid, float s) => Page.DrawHeaderCenter(x, right, mid, s);

    protected override void DrawBody(float s, bool editor)
    {
        Page.Draw(s, editor, Scale);
        ItemSlots.EndFrame(Scale);
    }

    protected override IEnumerable<PanelGroup> SettingsGroups() => Page.Groups();
}

/// <summary>
/// Sammelfenster „Charakter &amp; Besitz“ (eigene abschaltbare Funktion): die gewählten Seiten als Reiter in einem
/// Fenster; Charakter und Inventar auf Wunsch nebeneinander. Enthaltene Seiten sind als Einzelfenster gesperrt.
/// </summary>
public sealed class BundleWindow : GameWindow
{
    public const string BundleId = "simplify.char.bundle";
    private readonly IReadOnlyList<CharPage> all;

    public BundleWindow(IReadOnlyList<CharPage> pages) : base(BundleId, "Charakter & Besitz", FontAwesomeIcon.IdCard, CharacterUi.Area) => all = pages;

    private static CharacterSettings C => Plugin.Configuration.Character;
    protected override Vector2 DefaultSize => new(1040f, 640f);
    protected override Vector2 MinSize => new(480f, 360f);
    protected override bool EnabledByDefault => false;
    protected override bool CanReplaceNative => true;

    public override string? BlockedReason() => Categories.CategoryUi.On ? Loc.T("Durch die Hauptmenü-Fenster ersetzt") : null;

    public IEnumerable<CharPage> Pages => all.Where(p => C.BundlePages.Contains(p.Id));

    protected override string ContentKey => Current?.Id ?? "";

    private CharPage? Current
    {
        get
        {
            var list = Pages.ToList();
            return list.FirstOrDefault(p => p.Id == C.BundleTab) ?? list.FirstOrDefault();
        }
    }

    private bool SideBySide(float width, float s)
    {
        if (!C.BundleSideBySide || Current?.Id != "character") return false;
        var inv = Pages.FirstOrDefault(p => p.Id == "inventory");
        var ch = Current;
        return inv != null && ch != null && width >= (ch.MinSize.X + inv.MinSize.X + 40f) * s;
    }

    /// <summary>Mit einer Seite öffnen; <paramref name="toggle"/>: ist genau diese Seite schon offen, schließen.</summary>
    public void OpenPage(string id, bool toggle)
    {
        var shownSide = IsOpen && C.BundleTab == "character" && id == "inventory" && C.BundleSideBySide;
        if (toggle && IsOpen && (C.BundleTab == id || shownSide))
        {
            IsOpen = false;
            return;
        }

        if (!shownSide) C.BundleTab = id;
        Show();
    }

    protected override void OpenOriginal()
    {
        if (Current is { } p) CharacterUi.OpenOriginal(p);
    }

    protected override float DrawHeaderCenter(float x, float right, float mid, float s)
    {
        var fh = ImGui.GetFrameHeight();
        ImGui.SetCursorScreenPos(new Vector2(x, mid - fh / 2f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f * s, 0));
        var first = true;
        var end = x;
        var cur = Current;
        // Reiter mit Symbol und Namen; bei wenig Platz nur das Symbol (Name als Tooltip)
        var pages = Pages.ToList();
        var full = pages.Sum(p => TabWidth(Loc.T(p.Label), false, s) + 6f * s);
        var compact = full > (right - x) * 0.7f;
        foreach (var p in pages)
        {
            // Reiter nie unter die Knöpfe rechts schieben (sonst fangen sie deren Klicks ab)
            var next = (first ? x : end + 6f * s) + TabWidth(Loc.T(p.Label), compact, s);
            if (next > right) break;
            if (!first) ImGui.SameLine();
            first = false;
            if (IconChip(p.Icon, Loc.T(p.Label), compact, p == cur, s, "##btab" + p.Id))
            {
                C.BundleTab = p.Id;
                Plugin.Configuration.Save();
            }

            if (compact && ImGui.IsItemHovered()) Widgets.Tooltip(Loc.T(p.Label));
            end = ImGui.GetItemRectMax().X;
        }

        ImGui.PopStyleVar();
        return cur != null ? cur.DrawHeaderCenter(end + 16f * s, right, mid, s) : end;
    }

    protected override void OnGamepadTab(int dir)
    {
        var list = Pages.ToList();
        if (list.Count < 2)
        {
            base.OnGamepadTab(dir);
            return;
        }

        var idx = Math.Max(0, list.IndexOf(Current!));
        C.BundleTab = list[Gamepad.Cycle(idx, list.Count, dir)].Id;
        Plugin.Configuration.Save();
    }

    private float TabWidth(string label, bool iconOnly, float s)
    {
        var h = ImGui.GetFrameHeight();
        return iconOnly ? h * 1.5f : h + ImGui.CalcTextSize(label).X + 18f * s;
    }

    /// <summary>Reiter-Chip mit FontAwesome-Symbol (und Namen, außer <paramref name="iconOnly"/>).</summary>
    private bool IconChip(FontAwesomeIcon icon, string label, bool iconOnly, bool selected, float s, string id)
    {
        var p = Theme.P;
        var h = ImGui.GetFrameHeight();
        var w = TabWidth(label, iconOnly, s);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var gid = ImGui.GetID(id);
        var st = Motion.Toggle(gid, selected, 0.18f);
        var ht = Motion.Toggle(gid + 1, hovered, 0.12f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(Theme.Mix(Theme.Mix(p.SurfaceHover, p.SurfaceActive, ht), Theme.Accent, st)), h / 2f);
        Motion.Ripple(dl, gid, clicked, pos, pos + new Vector2(w, h), Theme.Accent, h / 2f);
        var fg = Theme.Mix(p.Text, Theme.OnAccent, st);
        var ic = iconOnly ? pos + new Vector2(w / 2f, h / 2f) : pos + new Vector2(h * 0.5f + 6f * s, h / 2f);
        DrawIcon(dl, ic, icon, fg, Scale * 0.85f);
        if (!iconOnly)
        {
            var ts = ImGui.CalcTextSize(label);
            dl.AddText(new Vector2(pos.X + h + 6f * s, pos.Y + (h - ts.Y) / 2f), Theme.U32(fg), label);
        }

        return clicked;
    }

    protected override void DrawBody(float s, bool editor)
    {
        var cur = Current;
        if (cur == null)
        {
            ImGui.TextColored(Theme.P.TextDim, Loc.T("Keine Seiten gewählt (Panel im Layout-Editor)."));
            return;
        }

        var avail = ImGui.GetContentRegionAvail();
        if (SideBySide(avail.X, s))
        {
            var inv = Pages.First(p => p.Id == "inventory");
            var charW = MathF.Max(cur.MinSize.X * s, avail.X * 0.55f);
            charW = MathF.Min(charW, avail.X - inv.MinSize.X * s - 30f * s);
            using (var c1 = ImRaii.Child("##bchar", new Vector2(charW, avail.Y), false))
                if (c1.Success) cur.Draw(s, editor, Scale);
            // Trenner mit Abstand (eigenes Element, sonst setzt SameLine wieder am Charakter an)
            ImGui.SameLine(0, 14f * s);
            var lx = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(lx, lx + new Vector2(1f, avail.Y), Theme.U32(Theme.P.Border));
            ImGui.Dummy(new Vector2(1f, avail.Y));
            ImGui.SameLine(0, 14f * s);
            using (var c2 = ImRaii.Child("##binv", new Vector2(ImGui.GetContentRegionAvail().X, avail.Y), false))
                if (c2.Success) inv.Draw(s, editor, Scale);
        }
        else cur.Draw(s, editor, Scale);

        ItemSlots.EndFrame(Scale);
    }

    protected override IEnumerable<PanelGroup> SettingsGroups()
    {
        yield return new PanelGroup("char.bundle", FontAwesomeIcon.IdCard, "Sammelfenster", () =>
        {
            var changed = false;
            Widgets.Hint(Loc.T("Diese Seiten erscheinen als Reiter. Nicht gewählte bleiben eigene Fenster."));
            foreach (var p in all)
            {
                var on = C.BundlePages.Contains(p.Id);
                if (!Widgets.Toggle(p.Label, ref on)) continue;
                if (on) C.BundlePages.Add(p.Id);
                else C.BundlePages.Remove(p.Id);
                // Reihenfolge wie im Spiel-Menü
                C.BundlePages = all.Select(x => x.Id).Where(C.BundlePages.Contains).ToList();
                changed = true;
            }

            var v = C.BundleSideBySide;
            if (Widgets.Toggle("Charakter und Inventar nebeneinander", ref v, "Wenn das Fenster breit genug ist, steht das Inventar rechts neben dem Charakter.")) { C.BundleSideBySide = v; changed = true; }
            return changed;
        }, PanelGroups.Copy(() => C, () => new CharacterSettings(), nameof(CharacterSettings.BundlePages), nameof(CharacterSettings.BundleSideBySide)), null, true);

        // Optionen der enthaltenen Seiten (gemeinsame Gruppen nur einmal)
        var seen = new HashSet<string>();
        foreach (var p in Pages)
        foreach (var g in p.Groups())
            if (seen.Add(g.Id)) yield return g;
    }

}
