using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Simplify.Hud.Game;

/// <summary>Einträge des Hauptmenüs aus den Spieldaten (MainCommand / MainCommandCategory).</summary>
public static class MainMenuData
{
    public sealed record Command(uint Id, string Name, uint Icon, int Sort);

    public sealed record Category(uint Id, string Name, uint Icon, List<Command> Commands);

    private static List<Category>? categories;
    private static Dictionary<uint, Command>? byId;

    public static IReadOnlyList<Category> Categories
    {
        get
        {
            Load();
            return categories!;
        }
    }

    public static Command? Find(uint id)
    {
        Load();
        return byId!.GetValueOrDefault(id);
    }

    private static void Load()
    {
        if (categories != null) return;
        categories = new List<Category>();
        byId = new Dictionary<uint, Command>();
        try
        {
            var catSheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.MainCommandCategory>();
            var groups = new Dictionary<uint, List<Command>>();
            foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.MainCommand>())
            {
                var cat = row.MainCommandCategory.RowId;
                var name = row.Name.ExtractText();
                if (cat == 0 || row.Category == 0 || row.Icon <= 0 || string.IsNullOrWhiteSpace(name)) continue;
                var cmd = new Command(row.RowId, name, (uint)row.Icon, row.SortID);
                byId[row.RowId] = cmd;
                if (!groups.TryGetValue(cat, out var list)) groups[cat] = list = new List<Command>();
                list.Add(cmd);
            }

            foreach (var (cat, list) in groups.OrderBy(g => g.Key))
            {
                list.Sort((a, b) => a.Sort.CompareTo(b.Sort));
                var name = catSheet.TryGetRow(cat, out var c) ? c.Name.ExtractText() : string.Empty;
                if (string.IsNullOrWhiteSpace(name)) name = list[0].Name;
                categories.Add(new Category(cat, name, list[0].Icon, list));
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "[Simplify] Hauptmenü-Daten konnten nicht gelesen werden");
        }
    }

    public static unsafe bool Unlocked(uint id)
    {
        var ui = UIModule.Instance();
        return ui != null && ui->IsMainCommandUnlocked(id);
    }

    public static unsafe void Execute(uint id)
    {
        var ui = UIModule.Instance();
        if (ui != null) ui->ExecuteMainCommand(id);
    }
}

/// <summary>
/// Hauptmenü als Simplify-Element: je Kategorie ein Knopf mit Untermenü (wie im Spiel), optional einzelne Befehle direkt,
/// und als Kombi-Variante mit Gil und Inventarbelegung davor.
/// </summary>
public sealed class MainMenuWindow : GameUiWindow
{
    public MainMenuWindow() : base("simplify.mainmenu", "Hauptmenü") { }

    private static MainMenuSettings M => Ui.MainMenu;
    public override ElementSettings Settings => M;
    public override string[] NativeAddons { get; } = { "_MainCommand" };
    protected override bool Interactive => true;
    protected override bool HasSample => M.ShowGil || M.ShowInventory;

    /// <summary>Blendet zusätzlich die Original-Gil-Anzeige bzw. das Inventarschema aus (Kombi-Variante)?</summary>
    public static bool CombinesGil => Plugin.Configuration.Enabled && M.Mode == ElementMode.Simplify && M.ShowGil;
    public const string InMainMenuText = "Im Hauptmenü enthalten";

    public static bool CombinesInventory => Plugin.Configuration.Enabled && M.Mode == ElementMode.Simplify && M.ShowInventory;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X - size.X - 20f * S), MathF.Round(screen.Y - size.Y - 14f * S));

    private uint openCat;
    private Vector2 openAnchor;
    private bool openBelow;

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var m = M;
        var bs = m.ButtonSize * S;
        var sp = m.Spacing * S;
        var vertical = m.Vertical;
        var cur = origin;
        var extent = 0f; // Breite (senkrecht) bzw. Höhe (waagrecht)

        // Kombi-Variante mit eigener Zeile: Gil und Inventarbelegung nebeneinander über den Knöpfen
        var rowAbove = m.InfoRowAbove && (m.ShowGil || m.ShowInventory);
        var rowSize = Vector2.Zero;
        if (rowAbove)
        {
            var x = origin.X;
            foreach (var (show, kind, settings) in new[] { (m.ShowGil, ChipKind.Money, Ui.Money), (m.ShowInventory, ChipKind.Inventory, Ui.Inventory) })
            {
                if (!show) continue;
                ChipDraw.UseSample = Sample;
                var size = ChipDraw.Draw(dl, new Vector2(x, origin.Y), kind, settings, SharedChips.Height(kind, S));
                ChipDraw.UseSample = false;
                x += size.X + sp * 3f;
                rowSize = new Vector2(x - sp * 3f - origin.X, MathF.Max(rowSize.Y, size.Y));
            }

            cur.Y += rowSize.Y + sp * 1.5f;
        }

        var buttonsOrigin = cur;

        void Advance(Vector2 size, float gap)
        {
            if (vertical)
            {
                cur.Y += size.Y + gap;
                extent = MathF.Max(extent, size.X);
            }
            else
            {
                cur.X += size.X + gap;
                extent = MathF.Max(extent, size.Y);
            }
        }

        // Kombi-Variante: Gil und Inventarbelegung vor den Knöpfen
        foreach (var (show, kind, settings) in new[] { (m.ShowGil, ChipKind.Money, Ui.Money), (m.ShowInventory, ChipKind.Inventory, Ui.Inventory) })
        {
            if (!show || rowAbove) continue;
            var chipH = SharedChips.Height(kind, S);
            ChipDraw.UseSample = Sample;
            var size = ChipDraw.Measure(kind, settings, chipH);
            var at = vertical ? cur : new Vector2(cur.X, cur.Y + (bs - size.Y) / 2f);
            ChipDraw.Draw(dl, at, kind, settings, chipH);
            ChipDraw.UseSample = false;
            Advance(new Vector2(size.X, vertical ? size.Y : bs), sp * 2.5f);
        }

        var screenH = ImGui.GetMainViewport().Size.Y;
        if (m.ShowCategories)
        {
            foreach (var cat in MainMenuData.Categories)
            {
                if (Button(dl, cur, bs, cat.Icon, cat.Name, "mmc" + cat.Id, layout, openCat == cat.Id || Categories.CategoryUi.IsOpen(cat.Id), false,
                           m.ShowKeys ? CategoryKey(cat.Id) : null))
                {
                    if (Categories.CategoryUi.On && Categories.CategoryUi.HasWindow(cat.Id))
                    {
                        Categories.CategoryUi.Toggle(cat.Id);
                        Advance(new Vector2(bs), sp);
                        continue;
                    }

                    openCat = cat.Id;
                    openBelow = cur.Y < screenH / 2f;
                    openAnchor = openBelow ? cur + new Vector2(0, bs + 4f * S) : cur - new Vector2(0, 4f * S);
                    popupSize = Vector2.Zero;
                    ImGui.OpenPopup("##mmpopup");
                }

                Advance(new Vector2(bs), sp);
            }
        }

        foreach (var id in m.Pinned)
        {
            var cmd = MainMenuData.Find(id);
            if (cmd == null) continue;
            if (Button(dl, cur, bs, cmd.Icon, cmd.Name, "mmp" + id, layout, false, !MainMenuData.Unlocked(id),
                       m.ShowKeys ? Hotkeys.Hotkeys.GameKeyForMainCommand(id) : null))
                MainMenuData.Execute(id);
            Advance(new Vector2(bs), sp);
        }

        // Simplify-Knopf: öffnet die Simplify-Einstellungen
        if (m.ShowSimplify)
        {
            if (Button(dl, cur, bs, 0, Loc.T("Simplify-Einstellungen"), "mmsimplify", layout, false))
                Plugin.Instance?.ToggleConfigUi();
            Advance(new Vector2(bs), sp);
        }

        if (!layout) DrawPopup();

        var total = vertical ? new Vector2(extent, cur.Y - buttonsOrigin.Y - sp) : new Vector2(cur.X - buttonsOrigin.X - sp, extent);
        if (total.X <= 0 || total.Y <= 0)
        {
            total = new Vector2(bs * 4, bs);
            Placeholder(dl, buttonsOrigin, buttonsOrigin + total, "Hauptmenü");
        }

        if (rowAbove) total = new Vector2(MathF.Max(total.X, rowSize.X), buttonsOrigin.Y - origin.Y + total.Y);
        return total;
    }

    /// <summary>Knopf mit Spielsymbol; im Layout-Editor nur gezeichnet.</summary>
    /// <summary>Kürzel eines Kategorie-Knopfs: eigenes Simplify-Kürzel des Hauptmenü-Fensters (nur wenn die Fenster an sind).</summary>
    private static string? CategoryKey(uint cat) =>
        Categories.CategoryUi.On && Hotkeys.Hotkeys.Get("cat." + cat) is { } b ? Hotkeys.Hotkeys.Format(b, true) : null;

    private static bool Button(ImDrawListPtr dl, Vector2 pos, float size, uint icon, string tooltip, string id, bool layout, bool active, bool disabled = false,
                               string? key = null)
    {
        var clicked = false;
        var hovered = false;
        if (!layout)
        {
            ImGui.SetCursorScreenPos(pos);
            clicked = ImGui.InvisibleButton("##" + id, new Vector2(size)) && !disabled;
            hovered = ImGui.IsItemHovered();
            if (hovered) Widgets.Tooltip(tooltip);
        }

        var r = 6f * S;
        var bg = active ? Theme.Alpha(Theme.Accent, 0.45f) : hovered ? Theme.Alpha(Theme.Accent, 0.25f) : new Vector4(0.05f, 0.06f, 0.08f, 0.55f);
        dl.AddRectFilled(pos, pos + new Vector2(size), Theme.U32(bg), r);
        dl.AddRect(pos, pos + new Vector2(size), Theme.U32(new Vector4(1, 1, 1, hovered ? 0.25f : 0.10f)), r);
        if (icon == 0)
        {
            // Simplify-Symbol (Fenstersymbol wie das Plugin-Icon) in Akzentfarbe
            Spacing.Icon(dl, pos + new Vector2(size / 2f), Dalamud.Interface.FontAwesomeIcon.ThLarge, Theme.U32(Theme.Accent), 1f, size * 0.5f);
        }
        else
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(icon));
            var pad = size * 0.12f;
            dl.AddImage(wrap.Handle, pos + new Vector2(pad), pos + new Vector2(size - pad), Vector2.Zero, Vector2.One,
                        disabled ? 0x80FFFFFFu : 0xFFFFFFFFu);
        }
        if (!string.IsNullOrEmpty(key))
        {
            // Tastenhinweis oben links wie bei den Kommandoleisten (gleicher Textstil)
            var style = Plugin.Configuration.TextKeybind;
            var keyPad = 3f * S;
            var f = TextRenderer.FitFactor(style, key, size * 0.28f, size - 2f * keyPad);
            TextRenderer.DrawAligned(dl, pos, pos + new Vector2(size), key, style, size * 0.28f, 0f, 0f, keyPad, f);
        }
        return clicked;
    }

    private Vector2 popupSize;

    private void DrawPopup()
    {
        var cat = MainMenuData.Categories.FirstOrDefault(c => c.Id == openCat);
        if (cat == null) return;
        // Auf dem Bildschirm halten: Größe aus dem letzten Bild, Position an den Rand klemmen (ImGui klemmt bei fester Position nicht selbst)
        var vp = ImGui.GetMainViewport();
        var pos = openBelow ? openAnchor : openAnchor - new Vector2(0, popupSize.Y);
        pos.X = MathF.Max(vp.Pos.X, MathF.Min(pos.X, vp.Pos.X + vp.Size.X - popupSize.X));
        pos.Y = MathF.Max(vp.Pos.Y, MathF.Min(pos.Y, vp.Pos.Y + vp.Size.Y - popupSize.Y));
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        var pushed = Theme.Push(new Vector2(6f, 6f) * S);
        try
        {
            if (!ImGui.BeginPopup("##mmpopup"))
            {
                openCat = 0;
                return;
            }

            try
            {
                popupSize = ImGui.GetWindowSize();
                using var font = TextRenderer.PushUi(S);
                var rowH = 26f * S;
                var icon = 20f * S;
                var keys = M.ShowKeys ? cat.Commands.ToDictionary(c => c.Id, c => Hotkeys.Hotkeys.GameKeyForMainCommand(c.Id, false)) : null;
                var keyW = keys == null ? 0f : keys.Values.Where(k => k != null).Select(k => ImGui.CalcTextSize(k!).X + 16f * S).DefaultIfEmpty(0f).Max();
                var w = cat.Commands.Max(c => ImGui.CalcTextSize(c.Name).X) + icon + 24f * S + keyW;
                ImGui.TextDisabled(cat.Name);
                foreach (var c in cat.Commands)
                {
                    var unlocked = MainMenuData.Unlocked(c.Id);
                    var p = ImGui.GetCursorScreenPos();
                    if (ImGui.Selectable($"##mmcmd{c.Id}", false, unlocked ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled, new Vector2(w, rowH)))
                    {
                        MainMenuData.Execute(c.Id);
                        ImGui.CloseCurrentPopup();
                        openCat = 0;
                    }

                    var dl = ImGui.GetWindowDrawList();
                    var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(c.Icon));
                    var ip = p + new Vector2(2f * S, (rowH - icon) / 2f);
                    dl.AddImage(wrap.Handle, ip, ip + new Vector2(icon), Vector2.Zero, Vector2.One, unlocked ? 0xFFFFFFFFu : 0x80FFFFFFu);
                    var ts = ImGui.CalcTextSize(c.Name);
                    dl.AddText(p + new Vector2(icon + 10f * S, (rowH - ts.Y) / 2f), Theme.U32(unlocked ? Theme.P.Text : Theme.P.TextDim), c.Name);
                    if (keys?.GetValueOrDefault(c.Id) is { } k)
                        Spacing.TextRight(dl, p.X + w - 4f * S, p.Y, rowH, k, Theme.U32(Theme.P.TextDim));
                }
            }
            finally
            {
                ImGui.EndPopup();
            }
        }
        finally
        {
            Theme.Pop(pushed);
        }
    }
}
