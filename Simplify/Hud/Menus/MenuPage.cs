using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using AgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Menus;

/// <summary>
/// Inhalt eines Spielmenüs (ohne Fensterrahmen). Ein Fenster der gemeinsamen Fensterbasis zeigt genau eine Seite,
/// das Bündelfenster „Sammlung“ mehrere als Reiter.
/// </summary>
public abstract class MenuPage
{
    /// <summary>Element-Id im Layout-Editor (z. B. „simplify.mounts“).</summary>
    public abstract string Id { get; }

    /// <summary>Titel (deutsch, wird übersetzt).</summary>
    public abstract string Title { get; }

    public abstract FontAwesomeIcon Icon { get; }

    /// <summary>Kurzbeschreibung für die Seite „Fenster“.</summary>
    public virtual string Info => "";

    /// <summary>Agenten des Originalfensters, die abgefangen werden.</summary>
    public virtual AgentId[] Agents => Array.Empty<AgentId>();

    /// <summary>Addons des Originalfensters.</summary>
    public virtual string[] Addons => Array.Empty<string>();

    /// <summary>Gehört zur Sammlung (Bündelfenster).</summary>
    public virtual bool Collection => true;

    /// <summary>Standardgröße (px bei 100 %).</summary>
    public virtual Vector2 DefaultSize => new(720, 520);

    public MenuPageSettings Settings => Plugin.Configuration.Menus.Page(Id);

    public virtual void OnOpen() { }

    /// <summary>Inhalt zeichnen (Cursor steht oben links, <paramref name="size"/> = verfügbare Fläche).</summary>
    public abstract void Draw(Vector2 size, float s, bool editor);

    /// <summary>Optionale Zusatzknöpfe in der Kopfzeile (rechts vor den Fensterknöpfen); gibt die belegte Breite zurück.</summary>
    public virtual float DrawHeaderExtras(Vector2 rightEnd, float s) => 0f;

    /// <summary>Suchtext der Seite (Hauptmenü-Fenster setzen ihn für alle Seiten).</summary>
    public virtual string Query { get => ""; set { } }

    /// <summary>Treffer zum Suchtext, null = Seite kann nicht zählen.</summary>
    public virtual int? CountMatches() => null;

    /// <summary>Kennzahl für den Überblick der Hauptmenü-Fenster (null = keine).</summary>
    public virtual PageSummary? Summary() => null;

    /// <summary>Gruppen im Panel des Layout-Editors.</summary>
    public virtual IEnumerable<PanelGroup> PanelGroups(string? titlePrefix = null) => EntryPage.ViewGroups(this, titlePrefix);

    protected static Palette P => Theme.P;

    // ---------------------------------------------------------------- Helfer

    internal static bool Chip(string label, bool selected, float s)
    {
        var p = Theme.P;
        var h = ImGui.GetFrameHeight();
        var w = ImGui.CalcTextSize(label).X + 22f * s;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##chip" + label, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var bg = selected ? Theme.Accent : hovered ? p.SurfaceActive : p.SurfaceHover;
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(bg), h / 2f);
        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + (new Vector2(w, h) - ts) / 2f, Theme.U32(selected ? Theme.OnAccent : p.Text), label);
        return clicked;
    }

    internal static float ChipWidth(string label, float s) => ImGui.CalcTextSize(label).X + 22f * s;

    internal static void FaIcon(ImDrawListPtr dl, Vector2 center, FontAwesomeIcon icon, uint color, float scale)
    {
        // optisch nach Glyphengrenzen zentriert (gemeinsamer Helfer)
        Spacing.Icon(dl, center, icon, color, scale);
    }

    internal static void GameIcon(ImDrawListPtr dl, uint icon, Vector2 a, Vector2 b, bool dim, float rounding)
    {
        if (icon == 0)
        {
            dl.AddRectFilled(a, b, Theme.U32(Theme.P.SurfaceActive), rounding);
            return;
        }

        var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(icon));
        var tint = dim ? new Vector4(0.45f, 0.45f, 0.5f, 0.7f) : Vector4.One;
        dl.AddImageRounded(wrap.Handle, a, b, Vector2.Zero, Vector2.One, Theme.U32(tint), rounding);
    }

    internal static void Empty(string text, float s)
    {
        ImGui.Dummy(new Vector2(0, 16f * s));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(Loc.T(text));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>Abschnittskopf in Akzentfarbe mit Anzahl rechts.</summary>
    internal static void SectionHeader(string label, int count, float s)
    {
        var p = Theme.P;
        ImGui.Dummy(new Vector2(0, 4f * s));
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetTextLineHeight() + 6f * s;
        ImGui.Dummy(new Vector2(w, h));
        var dl = ImGui.GetWindowDrawList();
        dl.AddText(new Vector2(pos.X + 4f * s, pos.Y + 3f * s), Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)),
                   Widgets.Ellipsize(label.ToUpperInvariant(), w - 50f * s));
        if (count >= 0)
        {
            var c = count.ToString();
            var cs = ImGui.CalcTextSize(c);
            dl.AddText(new Vector2(pos.X + w - cs.X - 6f * s, pos.Y + 3f * s), Theme.U32(p.TextDim), c);
        }

        dl.AddLine(new Vector2(pos.X, pos.Y + h), new Vector2(pos.X + w, pos.Y + h), Theme.U32(Theme.Alpha(p.Border, 0.6f)));
        ImGui.Dummy(new Vector2(0, 4f * s));
    }
}

/// <summary>Kennzahl einer Seite im Überblick: großer Wert, Beschriftung, optional Fortschritt (0–1) und Hinweis.</summary>
public sealed record PageSummary(string Value, string Label, float? Progress, string? Hint);

/// <summary>
/// Seite aus gleichartigen Einträgen (Reittiere, Begleiter, Emotes, Aktionen …): Gruppen-Chips, Suche, Kacheln oder Liste,
/// Favoriten, Tooltip, Klick = benutzen, Rechtsklick = Menü, Ziehen auf eine Simplify-Kommandoleiste.
/// </summary>
public abstract class EntryPage : MenuPage
{
    private List<MenuEntry>? entries;
    private long nextUnlockCheck;
    private string search = "";
    private MenuEntry? popupEntry;
    private object? builtFor;

    /// <summary>Alle Einträge (Spieldaten, einmal gelesen).</summary>
    protected abstract List<MenuEntry> Build();

    /// <summary>Freigeschaltet? (wird alle 2 s für alle Einträge geprüft)</summary>
    protected abstract bool IsUnlocked(MenuEntry e);

    /// <summary>Schlüssel, bei dessen Änderung neu gebaut wird (z. B. Klasse + Stufe).</summary>
    protected virtual object? BuildKey => null;

    /// <summary>Reihenfolge der Gruppen (leer = wie in den Einträgen).</summary>
    protected virtual string[] GroupOrder => Array.Empty<string>();

    /// <summary>Gruppen-Chips zeigen.</summary>
    protected virtual bool ShowGroupChips => true;

    /// <summary>Nicht freigeschaltete Einträge immer zeigen (z. B. Aktionen, Eigenschaften).</summary>
    protected virtual bool AlwaysShowLocked => false;

    protected virtual string EmptyText => "Noch nichts erhalten.";

    /// <summary>Leere Gruppe „“ = „alle“.</summary>
    protected virtual string AllLabel => "Alle";

    public List<MenuEntry> Entries
    {
        get
        {
            var key = BuildKey;
            if (entries == null || !Equals(key, builtFor))
            {
                try
                {
                    entries = Build();
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, $"[Simplify] Menüseite {Id} konnte nicht gelesen werden");
                    entries = new List<MenuEntry>();
                }

                foreach (var e in entries) e.NameLower = e.Name.ToLowerInvariant();
                builtFor = key;
                nextUnlockCheck = 0;
            }

            if (Environment.TickCount64 >= nextUnlockCheck)
            {
                nextUnlockCheck = Environment.TickCount64 + 2000;
                foreach (var e in entries)
                {
                    try { e.Unlocked = IsUnlocked(e); }
                    catch { e.Unlocked = false; }
                }
            }

            return entries;
        }
    }

    public int UnlockedCount => Entries.Count(e => e.Unlocked);

    /// <summary>Überblick: erhalten / gesamt.</summary>
    public override PageSummary? Summary()
    {
        var all = Entries.Count;
        if (all == 0) return null;
        var n = UnlockedCount;
        return new PageSummary($"{n} / {all}", Loc.T(SummaryLabel), (float)n / all, null);
    }

    protected virtual string SummaryLabel => "erhalten";

    public override string Query { get => search; set => search = value; }

    public override int? CountMatches()
    {
        var q = search.Trim().ToLowerInvariant();
        var all = Settings.ShowLocked || AlwaysShowLocked;
        return Entries.Count(e => (all || e.Unlocked) && (e.NameLower.Contains(q) || e.Group.ToLowerInvariant().Contains(q)));
    }

    public override void OnOpen() => nextUnlockCheck = 0;

    private IEnumerable<MenuEntry> Visible()
    {
        var st = Settings;
        IEnumerable<MenuEntry> src = Entries;
        if (!st.ShowLocked && !AlwaysShowLocked) src = src.Where(e => e.Unlocked);
        var q = search.Trim().ToLowerInvariant();
        if (q.Length > 0) src = src.Where(e => e.NameLower.Contains(q) || e.Group.ToLowerInvariant().Contains(q));
        else if (st.Group.Length > 0) src = st.Group == "★" ? src.Where(e => st.Favorites.Contains(e.Id)) : src.Where(e => e.Group == st.Group);
        return st.Sort switch
        {
            1 => src.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => src.OrderByDescending(e => e.Level).ThenByDescending(e => e.Order),
            _ => src.OrderBy(e => e.Level).ThenBy(e => e.Order).ThenBy(e => e.Id),
        };
    }

    private List<string> Groups()
    {
        var list = Entries.Where(e => e.Group.Length > 0 && (e.Unlocked || Settings.ShowLocked || AlwaysShowLocked)).Select(e => e.Group).Distinct().ToList();
        var order = GroupOrder;
        if (order.Length > 0) list = list.OrderBy(g => Array.IndexOf(order, g) is var i && i < 0 ? 999 : i).ToList();
        return list;
    }

    public override void Draw(Vector2 size, float s, bool editor)
    {
        MenuExec.UpdateDrag();
        var st = Settings;
        var start = ImGui.GetCursorScreenPos();
        var pad = Spacing.Lg * s; // wie der Innenrand der übrigen Spielfenster (GameWindow.BodyPadding)

        // ---- Werkzeugzeile: Gruppen-Chips, rechts Suche + Ansicht ----
        var fh = ImGui.GetFrameHeight();
        var barY = start.Y + Spacing.Md * s;
        var right = start.X + size.X - pad;

        // rechts: Ansicht, Gesperrte zeigen, Suche
        var bs = fh;
        var bx = right - bs;
        ImGui.SetCursorScreenPos(new Vector2(bx, barY));
        if (Widgets.IconButton("##view" + Id, st.View == 0 ? FontAwesomeIcon.List : FontAwesomeIcon.ThLarge,
                               Loc.T(st.View == 0 ? "Als Liste zeigen" : "Als Kacheln zeigen"), size: bs))
        {
            st.View = st.View == 0 ? 1 : 0;
            Plugin.Configuration.Save();
        }

        if (!AlwaysShowLocked)
        {
            bx -= bs + 6f * s;
            ImGui.SetCursorScreenPos(new Vector2(bx, barY));
            var total = Entries.Count;
            if (Widgets.IconButton("##locked" + Id, st.ShowLocked ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                                   string.Format(Loc.T(st.ShowLocked ? "Nur Erhaltenes zeigen ({0} von {1})" : "Auch Fehlendes zeigen ({0} von {1})"),
                                                 UnlockedCount, total), active: st.ShowLocked, size: bs))
            {
                st.ShowLocked = !st.ShowLocked;
                Plugin.Configuration.Save();
            }
        }

        var searchW = MathF.Min(220f * s, MathF.Max(120f * s, size.X * 0.28f));
        bx -= 8f * s + searchW;
        ImGui.SetCursorScreenPos(new Vector2(bx, barY));
        ImGui.SetNextItemWidth(searchW);
        SharedUi.Widgets.InputHint("##search" + Id, Loc.T("Suchen …"), ref search, 64);

        // links: Chips (umbrechen, wenn zu viele)
        var x0 = start.X + pad;
        var chipsRight = bx - 12f * s;
        var cx = x0;
        var cy = barY;
        var rows = 1;
        if (ShowGroupChips)
        {
            var groups = Groups();
            var labels = new List<(string Key, string Label)> { ("", Loc.T(AllLabel)) };
            if (st.Favorites.Count > 0) labels.Add(("★", Loc.T("Favoriten")));
            labels.AddRange(groups.Select(g => (g, g)));
            if (labels.Count > 2 || st.Favorites.Count > 0)
            {
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                foreach (var (key, label) in labels)
                {
                    var w = ChipWidth(label, s);
                    if (cx + w > chipsRight && cx > x0)
                    {
                        cx = x0;
                        cy += fh + 6f * s;
                        rows++;
                    }

                    ImGui.SetCursorScreenPos(new Vector2(cx, cy));
                    if (Chip(label, st.Group == key && search.Length == 0, s) && !editor)
                    {
                        st.Group = key;
                        search = "";
                        Plugin.Configuration.Save();
                    }

                    cx += w + 6f * s;
                }

                ImGui.PopStyleVar();
            }
        }

        // ---- Inhalt ----
        var top = barY + rows * (fh + 6f * s) + 4f * s;
        ImGui.SetCursorScreenPos(new Vector2(start.X, top));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(pad, 6f * s)))
        using (var child = ImRaii.Child("##body" + Id, new Vector2(size.X, start.Y + size.Y - top), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success) DrawBody(s, editor);
        }
    }

    private void DrawBody(float s, bool editor)
    {
        var st = Settings;
        var items = Visible().ToList();
        if (items.Count == 0)
        {
            Empty(search.Length > 0 ? "Keine Treffer." : Entries.Count == 0 ? "Keine Daten." : EmptyText, s);
            return;
        }

        // Bei „Alle“ ohne Suche: Favoriten oben, dann nach Gruppen; sonst flach
        var sections = new List<(string Title, List<MenuEntry> Items)>();
        if (st.Group.Length == 0 && search.Trim().Length == 0)
        {
            var favs = items.Where(e => st.Favorites.Contains(e.Id)).ToList();
            if (favs.Count > 0) sections.Add((Loc.T("Favoriten"), favs));
            var groups = Groups();
            if (groups.Count > 1)
            {
                foreach (var g in groups)
                {
                    var list = items.Where(e => e.Group == g).ToList();
                    if (list.Count > 0) sections.Add((g, list));
                }

                var rest = items.Where(e => e.Group.Length == 0).ToList();
                if (rest.Count > 0) sections.Add((Loc.T("Weitere"), rest));
            }
            else
            {
                sections.Add(("", items));
            }
        }
        else
        {
            sections.Add(("", items));
        }

        foreach (var (title, list) in sections)
        {
            if (sections.Count > 1 || title.Length > 0) SectionHeader(title, list.Count, s);
            if (st.View == 0) DrawGrid(list, s, editor, title);
            else DrawList(list, s, editor, title);
        }

        DrawPopup(s);
    }

    // ---------------------------------------------------------------- Kacheln

    private void DrawGrid(List<MenuEntry> list, float s, bool editor, string section)
    {
        var st = Settings;
        var tile = Math.Clamp(st.TileSize, 36f, 96f) * s;
        var lineH = ImGui.GetTextLineHeight();
        var cellW = st.ShowNames ? MathF.Max(tile + 16f * s, tile * 1.55f) : tile + 8f * s;
        var cellH = tile + (st.ShowNames ? lineH * 2f + 8f * s : 8f * s);
        var avail = ImGui.GetContentRegionAvail().X;
        var cols = Math.Max(1, (int)((avail + 6f * s) / (cellW + 6f * s)));
        var rows = (list.Count + cols - 1) / cols;
        var origin = ImGui.GetCursorScreenPos();
        var winTop = ImGui.GetWindowPos().Y;
        var winBottom = winTop + ImGui.GetWindowSize().Y;
        var dl = ImGui.GetWindowDrawList();

        for (var r = 0; r < rows; r++)
        {
            var y = origin.Y + r * (cellH + 6f * s);
            if (y + cellH < winTop || y > winBottom) continue; // unsichtbare Zeilen nicht zeichnen
            for (var c = 0; c < cols; c++)
            {
                var i = r * cols + c;
                if (i >= list.Count) break;
                var e = list[i];
                var pos = new Vector2(origin.X + c * (cellW + 6f * s), y);
                ImGui.SetCursorScreenPos(pos);
                var clicked = ImGui.InvisibleButton($"##t{section}{e.Id}_{e.SlotType}", new Vector2(cellW, cellH));
                var hovered = ImGui.IsItemHovered() && !editor;
                if (!editor) Interact(e, clicked, hovered);

                if (hovered) dl.AddRectFilled(pos, pos + new Vector2(cellW, cellH), Theme.U32(P.SurfaceHover), 10f * s);
                var ia = pos + new Vector2((cellW - tile) / 2f, 4f * s);
                GameIcon(dl, e.Icon, ia, ia + new Vector2(tile), !e.Unlocked, 8f * s);
                if (!e.Unlocked)
                    FaIcon(dl, ia + new Vector2(tile - 9f * s, tile - 9f * s), FontAwesomeIcon.Lock, Theme.U32(P.Text), 0.7f * s);
                if (st.Favorites.Contains(e.Id))
                    FaIcon(dl, ia + new Vector2(tile - 8f * s, 9f * s), FontAwesomeIcon.Star, Theme.U32(new Vector4(1f, 0.82f, 0.35f, 1f)), 0.7f * s);
                if (e.Level > 0 && ShowLevelBadge)
                {
                    var lv = e.Level.ToString();
                    var ls = ImGui.CalcTextSize(lv);
                    var bp = ia + new Vector2(2f * s, tile - ls.Y - 2f * s);
                    dl.AddRectFilled(bp - new Vector2(2f * s, 0), bp + ls + new Vector2(3f * s, 0), Theme.U32(new Vector4(0, 0, 0, 0.65f)), 4f * s);
                    dl.AddText(bp, Theme.U32(e.Unlocked ? P.Text : P.TextDim), lv);
                }

                if (st.ShowNames)
                {
                    var lines = Widgets.WrapLines(e.Name, cellW - 6f * s);
                    var ty = ia.Y + tile + 4f * s;
                    for (var l = 0; l < Math.Min(2, lines.Count); l++)
                    {
                        var t = l == 1 && lines.Count > 2 ? Widgets.Ellipsize(lines[1] + " " + lines[2], cellW - 6f * s) : lines[l];
                        var ts = ImGui.CalcTextSize(t);
                        dl.AddText(new Vector2(pos.X + (cellW - ts.X) / 2f, ty), Theme.U32(e.Unlocked ? P.Text : P.TextDim), t);
                        ty += lineH;
                    }
                }
            }
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(avail, rows * (cellH + 6f * s)));
    }

    /// <summary>Stufe unten links auf der Kachel zeigen (Aktionen).</summary>
    protected virtual bool ShowLevelBadge => false;

    // ---------------------------------------------------------------- Liste

    private void DrawList(List<MenuEntry> list, float s, bool editor, string section)
    {
        var lineH = ImGui.GetTextLineHeight();
        var rowH = MathF.Max(40f * s, lineH * 2f + 12f * s);
        var w = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos();
        var winTop = ImGui.GetWindowPos().Y;
        var winBottom = winTop + ImGui.GetWindowSize().Y;
        var dl = ImGui.GetWindowDrawList();
        for (var i = 0; i < list.Count; i++)
        {
            var e = list[i];
            var pos = new Vector2(origin.X, origin.Y + i * (rowH + 2f * s));
            if (pos.Y + rowH < winTop || pos.Y > winBottom) continue;
            ImGui.SetCursorScreenPos(pos);
            var clicked = ImGui.InvisibleButton($"##r{section}{e.Id}_{e.SlotType}", new Vector2(w, rowH));
            var hovered = ImGui.IsItemHovered() && !editor;
            if (!editor) Interact(e, clicked, hovered);
            if (hovered) dl.AddRectFilled(pos, pos + new Vector2(w, rowH), Theme.U32(P.SurfaceHover), 8f * s);

            var iconS = rowH - 8f * s;
            var ia = pos + new Vector2(6f * s, 4f * s);
            GameIcon(dl, e.Icon, ia, ia + new Vector2(iconS), !e.Unlocked, 6f * s);
            var tx = ia.X + iconS + 10f * s;
            var right = pos.X + w - 10f * s;
            var star = Settings.Favorites.Contains(e.Id);
            var nameCol = e.Unlocked ? P.Text : P.TextDim;
            dl.AddText(new Vector2(tx, pos.Y + 5f * s), Theme.U32(nameCol), Widgets.Ellipsize(e.Name, right - tx - (star ? 20f * s : 0)));
            if (star) FaIcon(dl, new Vector2(right - 8f * s, pos.Y + 5f * s + lineH / 2f), FontAwesomeIcon.Star, Theme.U32(new Vector4(1f, 0.82f, 0.35f, 1f)), 0.7f * s);
            var sub = e.Unlocked || e.LockedHint.Length == 0 ? e.Sub : e.LockedHint;
            if (e.Level > 0 && ShowLevelBadge) sub = $"{Loc.T("St.")} {e.Level}" + (sub.Length > 0 ? " · " + sub : "");
            if (sub.Length == 0 && e.DescriptionLoader != null) sub = FirstLine(e.Description);
            dl.AddText(new Vector2(tx, pos.Y + 5f * s + lineH), Theme.U32(P.TextDim), Widgets.Ellipsize(sub, right - tx));
            if (!e.Unlocked) FaIcon(dl, ia + new Vector2(iconS - 7f * s, iconS - 7f * s), FontAwesomeIcon.Lock, Theme.U32(P.Text), 0.6f * s);
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(w, list.Count * (rowH + 2f * s)));
    }

    private static string FirstLine(string t)
    {
        var i = t.IndexOf('\n');
        return i < 0 ? t : t[..i];
    }

    // ---------------------------------------------------------------- Bedienung

    private void Interact(MenuEntry e, bool clicked, bool hovered)
    {
        var st = Settings;
        MenuExec.DragSource(e);
        if (hovered && !MenuExec.Dragging && !ImGui.IsMouseDragging(ImGuiMouseButton.Left)) Tooltip(e);
        if (clicked && st.SingleClickUse && e.Usable) MenuExec.Use(e.SlotType, e.SlotId);
        if (hovered && !st.SingleClickUse && e.Usable && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) MenuExec.Use(e.SlotType, e.SlotId);
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            popupEntry = e;
            ImGui.OpenPopup("##menuctx" + Id);
        }
    }

    private void DrawPopup(float s)
    {
        using var popup = ImRaii.Popup("##menuctx" + Id);
        if (!popup.Success || popupEntry is not { } e) return;
        var st = Settings;
        ImGui.TextDisabled(e.Name);
        ImGui.Separator();
        if (e.Usable && ImGui.Selectable(Loc.T("Benutzen"))) MenuExec.Use(e.SlotType, e.SlotId);
        if (e.Usable && ImGui.Selectable(Loc.T("Auf erstes freies Feld der Kommandoleisten legen"))) MenuExec.AssignFirstFree(e.SlotType, e.SlotId);
        var fav = st.Favorites.Contains(e.Id);
        if (ImGui.Selectable(Loc.T(fav ? "Aus Favoriten entfernen" : "Zu Favoriten"))) 
        {
            if (fav) st.Favorites.Remove(e.Id);
            else st.Favorites.Add(e.Id);
            Plugin.Configuration.Save();
        }

        if (ImGui.Selectable(Loc.T("Namen kopieren"))) ImGui.SetClipboardText(e.Name);
    }

    private static void Tooltip(MenuEntry e) =>
        Cards.CommandCard.Tooltip(e, e.Usable ? Loc.T("Klick: benutzen · Ziehen: auf Kommandoleiste · Rechtsklick: mehr") : null);

    // ---------------------------------------------------------------- Panel

    /// <summary>Gruppe „Ansicht“ für das Panel im Layout-Editor.</summary>
    public static IEnumerable<PanelGroup> ViewGroups(MenuPage page, string? titlePrefix = null)
    {
        var st = page.Settings;
        yield return new PanelGroup(page.Id + ".view", page.Icon, titlePrefix == null ? "Ansicht" : $"{Loc.T(titlePrefix)}: {Loc.T(page.Title)}",
                                    () => DrawViewSettings(page),
                                    () =>
                                    {
                                        var d = new MenuPageSettings();
                                        st.View = d.View;
                                        st.TileSize = d.TileSize;
                                        st.ShowNames = d.ShowNames;
                                        st.ShowLocked = d.ShowLocked;
                                        st.Sort = d.Sort;
                                        st.SingleClickUse = d.SingleClickUse;
                                        Plugin.Configuration.Save();
                                    },
                                    Summary: st.View == 0 ? Loc.T("Kacheln") : Loc.T("Liste"), Open: titlePrefix == null);
    }

    private static bool DrawViewSettings(MenuPage page)
    {
        var st = page.Settings;
        var changed = false;
        var view = st.View;
        if (Widgets.Choice("Darstellung", "mv.view" + page.Id, ref view, Loc.T(new[] { "Kacheln", "Liste" })))
        {
            st.View = view;
            changed = true;
        }

        var tile = st.TileSize;
        if (Widgets.Slider("Kachelgröße", ref tile, 36f, 96f, "%.0f px"))
        {
            st.TileSize = tile;
            changed = true;
        }

        var names = st.ShowNames;
        if (Widgets.Toggle("Namen unter den Kacheln", ref names))
        {
            st.ShowNames = names;
            changed = true;
        }

        if (page is EntryPage { AlwaysShowLocked: false })
        {
            var locked = st.ShowLocked;
            if (Widgets.Toggle("Auch Fehlendes zeigen", ref locked, Loc.T("Noch nicht erhaltene Einträge abgedunkelt mit Schloss zeigen")))
            {
                st.ShowLocked = locked;
                changed = true;
            }
        }

        var sort = st.Sort;
        if (Widgets.Combo("Sortierung", ref sort, Loc.T(new[] { "Wie im Spiel", "Name", "Neueste/höchste zuerst" })))
        {
            st.Sort = sort;
            changed = true;
        }

        var single = st.SingleClickUse;
        if (Widgets.Toggle("Einfacher Klick benutzt", ref single, Loc.T("Aus: erst Doppelklick benutzt den Eintrag")))
        {
            st.SingleClickUse = single;
            changed = true;
        }

        if (changed) Plugin.Configuration.Save();
        return changed;
    }
}
