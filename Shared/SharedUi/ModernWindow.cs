using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace SharedUi;

/// <summary>
/// Einstellungsfenster im gemeinsamen Design: rahmenlos, Seitenleiste mit Logo und Seiten links,
/// Titel und Schließen-Knopf oben, scrollbarer Inhalt rechts. Unterklassen liefern nur die Seiten.
/// </summary>
public abstract class ModernWindow : Window
{
    private readonly string brand;
    private readonly FontAwesomeIcon brandIcon;
    private (int Colors, int Vars) pushed;
    private (Vector2 Pos, Vector2 Size)? openAt;
    private bool clearPlacement;
    private Vector2 lastWindowPos, lastWindowSize;

    /// <summary>Name oben links (Plugin-Name).</summary>
    public string Brand => brand;

    /// <summary>Symbol oben links.</summary>
    public FontAwesomeIcon BrandIcon => brandIcon;

    /// <summary>Index der aktuell gezeigten Seite.</summary>
    protected int CurrentPage { get; set; }

    protected ModernWindow(string name, string brand, FontAwesomeIcon brandIcon)
        : base(name, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.brand = brand;
        this.brandIcon = brandIcon;
        Size = new Vector2(780, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 420), MaximumSize = new Vector2(float.MaxValue) };
        EscClose.Register(this);
        PluginSwitch.Register(this);
    }

    /// <summary>Öffnet das Fenster an Stelle und Größe eines anderen Plugin-Fensters (Wechsel über die Auswahl oben links).</summary>
    public void OpenAt(Vector2 pos, Vector2 size)
    {
        openAt = (pos, size);
        IsOpen = true;
        BringToFront();
    }

    /// <summary>Seiten der Seitenleiste (Symbol, Titel).</summary>
    protected abstract IReadOnlyList<(FontAwesomeIcon Icon, string Label)> Pages { get; }

    /// <summary>Text unten in der Seitenleiste, z. B. „Mapify 0.1.30 (06.12. 21:00)“.</summary>
    protected abstract string Footer { get; }

    /// <summary>Inhalt einer Seite zeichnen. Gibt true zurück, wenn sich eine Einstellung geändert hat.</summary>
    protected abstract bool DrawPage(int index);

    /// <summary>Wird aufgerufen, wenn sich in diesem Frame etwas geändert hat.</summary>
    protected abstract void Save();

    /// <summary>Die Konfiguration des Plugins (für „Zurücksetzen“ und den Änderungsverlauf).</summary>
    protected virtual object? Config => null;

    /// <summary>Eine frische Konfiguration mit Standardwerten, z. B. <c>new Configuration()</c>.</summary>
    protected virtual object? NewDefaultConfig() => null;

    /// <summary>
    /// Eigenschaften der Konfiguration, die zu einer Seite gehören. Seiten mit einer Liste bekommen oben den Button
    /// „Standardeinstellungen zurücksetzen“, und der Änderungsverlauf ordnet Änderungen damit Seiten zu.
    /// </summary>
    protected virtual string[]? PageProperties(int index) => null;

    protected virtual bool CanResetPage(int index) => index < Pages.Count && Config != null && PageProperties(index) is { Length: > 0 };

    /// <summary>Setzt die Einstellungen dieser Seite auf Standard (danach wird <see cref="Save"/> aufgerufen).</summary>
    protected virtual void ResetPage(int index)
    {
        if (Config is { } cfg && NewDefaultConfig() is { } def && PageProperties(index) is { } names)
            ConfigReset.Copy(cfg, def, names);
    }

    /// <summary>Seite (Titel), zu der eine Eigenschaft gehört, sonst null.</summary>
    public string? PageOfProperty(string property)
    {
        var pages = Pages;
        for (var i = 0; i < pages.Count; i++)
            if (PageProperties(i) is { } names && Array.IndexOf(names, property) >= 0)
                return pages[i].Label;
        return null;
    }

    /// <summary>Im Layout-Modus (irgendeines Plugins) sind die Einstellungsfenster ausgeblendet und kommen danach wieder.</summary>
    public override bool DrawConditions() => !Layout.LayoutHub.Active;

    public override void PreDraw()
    {
        if (clearPlacement)
        {
            // Nur ein Bild lang erzwingen, danach wieder frei verschieb- und skalierbar
            Position = null;
            PositionCondition = ImGuiCond.None;
            SizeCondition = ImGuiCond.FirstUseEver;
            clearPlacement = false;
        }

        if (openAt is { } at)
        {
            Position = at.Pos;
            PositionCondition = ImGuiCond.Always;
            Size = at.Size / ImGuiHelpers.GlobalScale;
            SizeCondition = ImGuiCond.Always;
            openAt = null;
            clearPlacement = true;
        }

        pushed = Theme.Push(Vector2.Zero);
        // Beim Öffnen (auch nach dem Layout-Editor) blendet das Fenster ein
        Motion.BeginWindowFade("modern:" + WindowName, 0.2f);
    }

    public override void PostDraw()
    {
        Motion.EndWindowFade();
        Theme.Pop(pushed);
    }

    private static float S => ImGuiHelpers.GlobalScale;

    public override void Draw()
    {
        // Nur Spiel-/Palettenschriften, in passender Größe geladen (kein hochskaliertes Dalamud-Standard, das wird unscharf)
        using var uiFont = TextRenderer.PushUi();
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var winSize = ImGui.GetWindowSize();
        lastWindowPos = origin;
        lastWindowSize = winSize;
        var sidebarW = 196f * S;
        var rounding = ImGui.GetStyle().WindowRounding;
        var pages = Pages;
        var history = ChangeHistory.Enabled;
        if (history)
        {
            var list = new List<(FontAwesomeIcon Icon, string Label)>(pages) { (FontAwesomeIcon.History, "Verlauf") };
            pages = list;
        }

        if (CurrentPage < 0 || CurrentPage >= pages.Count) CurrentPage = 0;
        // Gamecontroller: L1/R1 (bzw. L2/R2) blättern durch die Seiten
        if (Gamepad.TakeTab(out var padTab)) CurrentPage = Gamepad.Cycle(CurrentPage, pages.Count, padTab);

        // Seitenleiste
        dl.AddRectFilled(origin, origin + new Vector2(sidebarW, winSize.Y), Theme.U32(p.Sidebar), rounding, ImDrawFlags.RoundCornersLeft);
        dl.AddLine(origin + new Vector2(sidebarW, 0), origin + new Vector2(sidebarW, winSize.Y), Theme.U32(p.Border));
        DrawBrand(origin, sidebarW);

        ImGui.SetCursorPos(new Vector2(12f * S, 76f * S));
        for (var i = 0; i < pages.Count; i++)
        {
            var (icon, label) = pages[i];
            ImGui.SetCursorPosX(12f * S);
            using (ImRaii.Group())
            {
                using var child = ImRaii.Child("##nav" + label, new Vector2(sidebarW - 24f * S, 36f * S), false,
                                               ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoBackground);
                if (Widgets.NavItem(icon, label, CurrentPage == i))
                    CurrentPage = i;
            }

            ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 4f * S);
        }

        // Fußzeile (Version) in der Seitenleiste: Innenabstand Lg; zu breit → „(Datum)“ in eine zweite Zeile, sonst kürzen
        // (lief über die Seitenleiste hinaus und saß an der Unterkante)
        {
            var footer = Footer;
            var fx = origin.X + Spacing.Lg * S;
            var room = sidebarW - 2f * Spacing.Lg * S;
            var lines = new List<string>();
            if (ImGui.CalcTextSize(footer).X <= room) lines.Add(footer);
            else
            {
                var cut = footer.IndexOf(" (", StringComparison.Ordinal);
                if (cut > 0)
                {
                    lines.Add(Widgets.Ellipsize(footer[..cut], room));
                    lines.Add(Widgets.Ellipsize(footer[(cut + 1)..], room));
                }
                else lines.Add(Widgets.Ellipsize(footer, room));
            }

            var lh = ImGui.GetTextLineHeight();
            var fy = origin.Y + winSize.Y - Spacing.Lg * S - lh * lines.Count;
            foreach (var line in lines)
            {
                dl.AddText(Spacing.Snap(new Vector2(fx, fy)), Theme.U32(Theme.Alpha(p.TextDim, 0.8f)), line);
                fy += lh;
            }
        }

        // Kopfzeile
        var contentX = sidebarW + 24f * S;
        var headerH = 64f * S;
        // Titel senkrecht mittig zu den Knöpfen rechts (Oberkante 16, Höhe 30) und vor ihnen gekürzt
        using (TextRenderer.PushUi(1.4f, FontPalette.Ready ? FontPalette.Get(FontPalette.Title).Font : TextFont.Jupiter))
        {
            var title = Widgets.Ellipsize(Loc.T(pages[CurrentPage].Label), winSize.X - contentX - 130f * S);
            var th = ImGui.GetTextLineHeight();
            ImGui.SetCursorPos(new Vector2(contentX, MathF.Round(31f * S - th / 2f)));
            ImGui.TextUnformatted(title);
        }

        ImGui.SetCursorPos(new Vector2(winSize.X - 46f * S, 16f * S));
        if (Widgets.IconButton("##close", FontAwesomeIcon.Times, "Schließen (Esc)", size: 30f * S))
            IsOpen = false;

        // Seite zurücksetzen (mit Bestätigung), direkt neben Schließen
        var headerX = winSize.X - 82f * S;
        var changed = false;
        if (CanResetPage(CurrentPage))
        {
            ImGui.SetCursorPos(new Vector2(headerX, 16f * S));
            if (Widgets.IconButton("##resetpage", FontAwesomeIcon.Undo, "Standardeinstellungen dieser Seite wiederherstellen", size: 30f * S))
                ImGui.OpenPopup("##resetconfirm");
            changed |= DrawResetConfirm(pages[CurrentPage].Label);
            headerX -= 36f * S;
        }

        // Layout-Editor (immer erreichbar, auch wenn das Plugin allein läuft), in der Farbe des Editors hervorgehoben
        if (Layout.LayoutHub.Initialized)
        {
            ImGui.SetCursorPos(new Vector2(headerX, 16f * S));
            if (Widgets.EditorButton("##layouteditor", "Layout-Editor öffnen: Elemente von Simplify und Immersify verschieben, skalieren und einstellen", 30f * S))
                Layout.LayoutHub.SetActive(true);
        }

        // Inhalt
        ImGui.SetCursorPos(new Vector2(contentX - 8f * S, headerH));
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8f, 4f) * S))
        using (var child = ImRaii.Child("##content", new Vector2(winSize.X - contentX - 8f * S, winSize.Y - headerH - 12f * S), false,
                                         ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success)
            {
                // Seitenwechsel: Inhalt blendet ein und gleitet leicht nach oben
                using var reveal = Motion.PageReveal("modern:" + WindowName, CurrentPage.ToString());
                if (history && CurrentPage == pages.Count - 1) ChangeHistory.DrawPage();
                else changed = DrawPage(CurrentPage);
                ImGui.Dummy(new Vector2(0, 8f * S));
            }
        }

        if (changed)
            Save();
    }

    private bool DrawResetConfirm(string pageLabel)
    {
        var reset = false;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f) * S))
        using (var popup = ImRaii.Popup("##resetconfirm"))
        {
            if (!popup.Success) return false;
            using var fade = Motion.PushFade(Motion.Appear("modern:resetconfirm", 0.14f));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
            ImGui.TextUnformatted(Loc.T("Standardeinstellungen zurücksetzen?"));
            ImGui.PopStyleColor();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 300f * S);
            ImGui.TextUnformatted(string.Format(Loc.T("Alle Einstellungen der Seite „{0}“ werden auf den Standard zurückgesetzt. Andere Seiten bleiben unverändert."), Loc.T(pageLabel)));
            ImGui.PopTextWrapPos();
            ImGui.Dummy(new Vector2(0, 6f * S));
            if (Widgets.AccentButton(Loc.T("Zurücksetzen") + "##doreset"))
            {
                ResetPage(CurrentPage);
                reset = true;
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine(0, 8f * S);
            if (SharedUi.Widgets.Button(Loc.T("Abbrechen") + "##noreset"))
                ImGui.CloseCurrentPopup();
        }

        return reset;
    }

    /// <summary>
    /// Feste Plugin-Farben (Verlauf hell → kräftig) für das Symbol oben links, passend zu den Plugin-Icons
    /// (/mnt/project-files/icons/window). Unbekannte Plugins nutzen die Akzentfarbe.
    /// </summary>
    public static readonly Dictionary<string, (Vector4 Light, Vector4 Deep)> BrandColors = new()
    {
        ["Mapify"] = (Theme.Rgb(0x3D, 0xDB, 0xB5), Theme.Rgb(0x16, 0x8C, 0x8F)),
        ["Immersify"] = (Theme.Rgb(0xB0, 0x8C, 0xFF), Theme.Rgb(0x55, 0x66, 0xFF)),
        ["Simplify"] = (Theme.Rgb(0xFF, 0xB5, 0x47), Theme.Rgb(0xEE, 0x4F, 0x5A)),
    };

    /// <summary>Plugin-Kreis (Verlauf + Symbol) mit Radius r um c, wie oben links und im Plugin-Icon.</summary>
    public static void DrawBrandCircle(ImDrawListPtr dl, Vector2 c, float r, string plugin, FontAwesomeIcon icon, bool glow = true)
    {
        if (BrandColors.TryGetValue(plugin, out var bc))
        {
            // Plugin-Farbe als Verlauf (oben links hell → unten rechts kräftig) mit weichem Schein, wie das Plugin-Icon
            if (glow)
                for (var g = 3; g >= 1; g--)
                    dl.AddCircleFilled(c, r + g * 2f * S, Theme.U32(bc.Deep with { W = 0.07f }), 40);
            var v0 = dl.VtxBuffer.Size;
            dl.AddCircleFilled(c, r, 0xFFFFFFFF, 40);
            var v1 = dl.VtxBuffer.Size;
            ImGuiP.ShadeVertsLinearColorGradientKeepAlpha(dl, v0, v1, c - new Vector2(r), c + new Vector2(r), Theme.U32(bc.Light), Theme.U32(bc.Deep));
            dl.AddCircle(c, r - 0.5f * S, Theme.U32(new Vector4(1f, 1f, 1f, 0.18f)), 40, 1f * S);
        }
        else
        {
            dl.AddCircleFilled(c, r, Theme.U32(Theme.Accent), 32);
        }

        // Symbol nach Glyphengrenzen zentriert (Spacing.Icon), sonst sitzt es je nach Form schief im Kreis
        if (bc.Light.W > 0) Spacing.Icon(dl, c + new Vector2(0, 1f * S), icon, Theme.U32(new Vector4(0f, 0f, 0f, 0.25f)));
        Spacing.Icon(dl, c, icon, Theme.U32(bc.Light.W > 0 ? new Vector4(1f, 1f, 1f, 1f) : Theme.OnAccent));
    }

    private void DrawBrand(Vector2 origin, float sidebarW)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = origin + new Vector2(20f * S, 22f * S);
        var r = 14f * S;
        var c = pos + new Vector2(r);
        var others = PluginSwitch.Others();

        // Weitere Plugins aktiv: Name + Symbol werden zur Auswahl, um direkt in deren Einstellungen zu wechseln
        if (others.Count > 0)
        {
            var boxMin = origin + new Vector2(12f * S, 16f * S);
            var boxMax = origin + new Vector2(sidebarW - 12f * S, 16f * S + 2 * r + 12f * S);
            ImGui.SetCursorScreenPos(boxMin);
            ImGui.InvisibleButton("##pluginswitch", boxMax - boxMin);
            var hovered = ImGui.IsItemHovered();
            var open = ImGui.IsPopupOpen("##pluginswitchpopup");
            if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                ImGui.OpenPopup("##pluginswitchpopup");
            var ht = Motion.Toggle(ImGui.GetID("##pluginswitch"), hovered || open, 0.12f);
            if (ht > 0.01f)
                dl.AddRectFilled(boxMin, boxMax, Theme.U32(Theme.Alpha(Theme.P.Text, (open ? 0.08f : 0.05f) * ht)), 8f * S);
            if (hovered && !open)
                Widgets.Tooltip(Loc.T("Zu den Einstellungen eines anderen Plugins wechseln"));
            var chevron = new Vector2(boxMax.X - 14f * S, c.Y);
            Spacing.Icon(dl, chevron, open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown,
                         Theme.U32(Theme.Alpha(Theme.P.TextDim, hovered || open ? 1f : 0.7f)), 0.7f);
            DrawSwitchPopup(others, boxMin, boxMax.X - boxMin.X);
        }

        DrawBrandCircle(dl, c, r, brand, brandIcon);
        var tp = pos + new Vector2(r * 2 + 10f * S, r - ImGui.GetTextLineHeight() / 2f);
        dl.AddText(tp, Theme.U32(Theme.P.Text), brand);
    }

    private void DrawSwitchPopup(IReadOnlyList<PluginSwitch.Entry> others, Vector2 boxMin, float width)
    {
        ImGui.SetNextWindowPos(boxMin + new Vector2(0, 2f * 14f * S + 16f * S));
        ImGui.SetNextWindowSize(new Vector2(width, 0));
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(6f, 6f) * S);
        using var popup = ImRaii.Popup("##pluginswitchpopup");
        if (!popup.Success) return;
        using var fade = Motion.PushFade(Motion.Appear("modern:pluginswitch", 0.14f));

        SwitchRow(brand, brandIcon, true);
        foreach (var e in others)
        {
            if (!SwitchRow(e.Name, e.Icon, false)) continue;
            ImGui.CloseCurrentPopup();
            // Neues Fenster an derselben Stelle und in derselben Größe öffnen, dieses schließen
            if (PluginSwitch.Open(e, lastWindowPos, lastWindowSize))
                IsOpen = false;
        }
    }

    private static bool SwitchRow(string name, FontAwesomeIcon icon, bool current)
    {
        var dl = ImGui.GetWindowDrawList();
        var h = 34f * S;
        var w = ImGui.GetContentRegionAvail().X;
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##sw" + name, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var ht = current ? 1f : Motion.Toggle(ImGui.GetID("##sw" + name), hovered, 0.12f);
        if (ht > 0.01f)
            dl.AddRectFilled(min, min + new Vector2(w, h), Theme.U32(Theme.Alpha(current ? Theme.Accent : Theme.P.Text, (current ? 0.14f : 0.07f) * ht)), 6f * S);
        var r = 11f * S;
        var c = min + new Vector2(8f * S + r, h / 2f);
        DrawBrandCircle(dl, c, r, name, icon, glow: false);
        var tp = new Vector2(c.X + r + 10f * S, min.Y + (h - ImGui.GetTextLineHeight()) / 2f);
        dl.AddText(tp, Theme.U32(current ? Theme.P.Text : Theme.Alpha(Theme.P.Text, 0.9f)), name);
        if (current)
            Spacing.Icon(dl, new Vector2(min.X + w - 14f * S, c.Y), FontAwesomeIcon.Check, Theme.U32(Theme.Accent), 0.75f);
        return clicked && !current;
    }
}
