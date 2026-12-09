using System;
using System.Collections.Generic;
using System.Linq;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Simplify.Hud.Game;

/// <summary>Einstellungsseite „Spiel-UI“ und die Panels der Spiel-UI-Elemente im Layout-Editor.</summary>
public static class GameUiPage
{
    private static Configuration Cfg => Plugin.Configuration;
    private static GameUiSettings Ui => Cfg.GameUi;

    private static readonly string[] SideNames = { "Oben", "Unten", "Links", "Rechts" };
    private static readonly string[] AlignNames = { "Anfang", "Mitte", "Ende" };
    private static readonly string[] ValueTextNames = { "Kein", "Wert", "Prozent", "Wert und Prozent" };

    private static string ModeInfo(ElementMode m) => Loc.T(m switch
    {
        ElementMode.Simplify => "ersetzt",
        ElementMode.Hidden => "ausgeblendet",
        _ => "Original",
    });

    /// <summary>Seite in den Einstellungen: nur Übersicht. Umschalten Original/Simplify/Aus geht nur im Layout-Editor.</summary>
    public static bool DrawPage()
    {
        ComponentList.Begin("Spiel-UI",
            "Weitere Elemente des Spiels. Ob das Original oder die Simplify-Variante angezeigt wird, wählst du im Layout-Editor (Bereich HUD, Auswahl „Anzeige“). Dort stellst du auch Aussehen, Größe und Anheften ein.");
        ComponentList.Items();
        foreach (var w in GameUi.Windows)
            ComponentList.Row(w.Id, w.DisplayName, w is ComboWindow
                ? Loc.T(w.Settings.Mode == ElementMode.Simplify ? "an" : "aus")
                : w.CombinedIn is { } c ? $"{Loc.T("in")} {Loc.T(c.DisplayName)}" : ModeInfo(w.Settings.Mode));
        ComponentList.End();
        if (!Cfg.NativeLayoutEnabled)
            Widgets.Hint("„Spiel-Elemente im Layout-Editor bearbeiten“ (Allgemein) ist aus: Im Layout-Editor fehlen dann die Originale, und Elemente ohne Simplify-Ersatz lassen sich nicht ausblenden.");
        return false;
    }

    /// <summary>
    /// Gruppen des Panels eines Spiel-UI-Elements im Layout-Editor (ohne „Hintergrund und Rahmen“, das ergänzt das Einstellungsfenster).
    /// Gibt null zurück, wenn <paramref name="id"/> keines ist. Jede Gruppe hat ihr eigenes Zurücksetzen; die Anzeige (Original/Simplify) bleibt dabei.
    /// </summary>
    public static List<PanelGroup>? Groups(string id)
    {
        var w = GameUi.Find(id);
        if (w == null) return null;
        var list = new List<PanelGroup>
        {
            new(id + ".dock", FontAwesomeIcon.Thumbtack, "Anheften", () => DrawDock(w), () => ResetDock(w),
                w.Settings.Dock.Active ? GameUi.DockHosts(id).Where(h => h.Id == w.Settings.Dock.Host).Select(h => Loc.T(h.Label)).FirstOrDefault() : Loc.T("Nicht angeheftet")),
        };

        Action Copy(params string[] names) => () => ConfigReset.Copy(w.Settings, DefaultsOf(id), names);
        if (w is ComboWindow combo)
        {
            list.AddRange(ComboGroups(combo));
            return list;
        }

        list.AddRange(PartGroups(id, w.Settings, null));
        switch (w.Settings)
        {
            case ChipSettings:
                list.Add(SharedChips.Group(id == "simplify.money" ? ChipKind.Money : ChipKind.Inventory));
                break;
            case Chat.ChatSettings cs:
                list.AddRange(Chat.ChatPanel.Groups(id, cs));
                break;
            case MainMenuSettings mm:
                list.Add(new(id + ".content", FontAwesomeIcon.SlidersH, "Inhalt", () => DrawMainMenu(mm, id),
                             Copy(nameof(mm.ShowGil), nameof(mm.ShowInventory), nameof(mm.InfoRowAbove), nameof(mm.ShowCategories), nameof(mm.CategoryWindows), nameof(mm.ShowKeys), nameof(mm.ShowSimplify), nameof(mm.ButtonSize), nameof(mm.Spacing),
                                  nameof(mm.Vertical), nameof(mm.TextMenu)), Open: true));
                list.Add(SharedChips.Group(ChipKind.Money, () => mm.ShowGil));
                list.Add(SharedChips.Group(ChipKind.Inventory, () => mm.ShowInventory));
                list.Add(new(id + ".pinned", FontAwesomeIcon.ListUl, "Einzelne Befehle", () => DrawMainMenuPinned(mm, id), Copy(nameof(mm.Pinned)),
                             mm.Pinned.Count > 0 ? mm.Pinned.Count.ToString() : null));
                break;
        }

        return list;
    }

    /// <summary>
    /// Gruppen Inhalt/Farben/Texte von Zielinfo, Fokusziel, Gruppenliste und Feindliste. Dieselben Gruppen (gleiche Id, gleiche Werte)
    /// stehen im eigenen Panel und im Panel der Kombi-Komponente (geteilte Komponenten: eine Einstellung, überall gleich).
    /// <paramref name="part"/>: Name des Teils als Titel (im Kombi-Panel), dann ohne „Breite“ (die gibt die Kombi vor).
    /// </summary>
    private static IEnumerable<PanelGroup> PartGroups(string id, ElementSettings settings, string? part)
    {
        Action Copy(params string[] names) => () => ConfigReset.Copy(settings, DefaultsOf(id), names);
        var inCombo = part != null;
        string Title(string t) => part == null ? t : t == "Inhalt" ? part : $"{Loc.T(part)} · {Loc.T(t)}";
        var hint = inCombo ? Loc.T("Gemeinsame Einstellung: gilt auch für das eigene Element.") : null;
        switch (settings)
        {
            case TargetSettings t:
                yield return new(id + ".content", FontAwesomeIcon.SlidersH, Title("Inhalt"), () => DrawTarget(t, id, inCombo),
                                 Copy(nameof(t.Width), nameof(t.BarHeight), nameof(t.HpText), nameof(t.ShowLevel), nameof(t.ShowDistance), nameof(t.ShowCast),
                                      nameof(t.ShowTargetOfTarget), nameof(t.ShowStatus), nameof(t.OwnStatusOnly), nameof(t.StatusIconSize), nameof(t.MaxStatus)),
                                 Open: !inCombo, ResetHint: hint);
                yield return new(id + ".colors", FontAwesomeIcon.Palette, Title("Farben"), () => DrawTargetColors(t, id),
                                 Copy(nameof(t.ColorEnemy), nameof(t.ColorEnemySlot), nameof(t.ColorFriend), nameof(t.ColorFriendSlot), nameof(t.ColorNeutral),
                                      nameof(t.ColorNeutralSlot), nameof(t.ColorCast), nameof(t.ColorCastSlot)), ResetHint: hint);
                yield return new(id + ".text", FontAwesomeIcon.Font, Title("Texte"), () => DrawTargetText(t, id),
                                 Copy(nameof(t.TextName), nameof(t.TextValue), nameof(t.TextSmall)), ResetHint: hint);
                break;
            case PartySettings pa:
                yield return new(id + ".content", FontAwesomeIcon.SlidersH, Title("Inhalt"), () => DrawParty(pa, id, inCombo),
                                 Copy(nameof(pa.Width), nameof(pa.RowHeight), nameof(pa.Spacing), nameof(pa.ShowJobIcon), nameof(pa.ShowResource), nameof(pa.ShowCast),
                                      nameof(pa.ShowStatus), nameof(pa.MaxStatus), nameof(pa.ShowWhenSolo), nameof(pa.Clickable), nameof(pa.HighlightTarget)),
                                 Open: !inCombo, ResetHint: hint);
                yield return new(id + ".colors", FontAwesomeIcon.Palette, Title("Farben"), () => DrawPartyColors(pa, id),
                                 Copy(nameof(pa.ColorHp), nameof(pa.ColorHpSlot), nameof(pa.ColorMp), nameof(pa.ColorMpSlot)), ResetHint: hint);
                yield return new(id + ".text", FontAwesomeIcon.Font, Title("Texte"), () => DrawPartyText(pa, id),
                                 Copy(nameof(pa.TextName), nameof(pa.TextValue)), ResetHint: hint);
                break;
            case EnemySettings e:
                yield return new(id + ".content", FontAwesomeIcon.SlidersH, Title("Inhalt"), () => DrawEnemies(e, id, inCombo),
                                 Copy(nameof(e.Width), nameof(e.RowHeight), nameof(e.Spacing), nameof(e.MaxRows), nameof(e.ShowEnmity), nameof(e.ShowCast),
                                      nameof(e.Clickable)), Open: !inCombo, ResetHint: hint);
                yield return new(id + ".colors", FontAwesomeIcon.Palette, Title("Farben"), () => DrawEnemyColors(e, id),
                                 Copy(nameof(e.ColorHp), nameof(e.ColorHpSlot)), ResetHint: hint);
                yield return new(id + ".text", FontAwesomeIcon.Font, Title("Texte"), () => DrawEnemyText(e, id),
                                 Copy(nameof(e.TextName)), ResetHint: hint);
                break;
        }
    }

    private static readonly string[] ArrangeNames = { "Nebeneinander", "Untereinander" };

    /// <summary>Panel der Kombi-Komponente: Anordnung + die geteilten Gruppen beider Teile.</summary>
    private static IEnumerable<PanelGroup> ComboGroups(ComboWindow combo)
    {
        var c = (ComboSettings)combo.Settings;
        var id = combo.Id;
        var summary = Loc.T(c.Arrange == ComboArrange.Columns ? "Nebeneinander" : "Untereinander");
        yield return new(id + ".arrange", FontAwesomeIcon.Columns, "Anordnung", () => DrawCombo(combo, c, id),
                         () => ConfigReset.Copy(c, DefaultsOf(id), nameof(c.Arrange), nameof(c.Width), nameof(c.Gap), nameof(c.Split), nameof(c.Swap), nameof(c.Dynamic)),
                         summary, true);
        foreach (var g in PartGroups(combo.First.Id, combo.First.Settings, combo.First.DisplayName)) yield return g;
        foreach (var g in PartGroups(combo.Second.Id, combo.Second.Settings, combo.Second.DisplayName)) yield return g;
    }

    private static bool DrawCombo(ComboWindow combo, ComboSettings c, string id)
    {
        var ch = false;
        Widgets.Hint(Loc.T("Ist nur ein Teil da, nimmt er den ganzen Platz ein. Inhalt, Farben und Texte der Teile sind gemeinsame Einstellungen: sie gelten auch für die eigenen Elemente."));
        Widgets.BeginCard();
        var arr = (int)c.Arrange;
        if (Widgets.Choice(Loc.T("Anordnung"), id + "arr", ref arr, ArrangeNames.Select(Loc.T).ToArray()))
        {
            c.Arrange = (ComboArrange)arr;
            ch = true;
        }

        ch |= Slider("Breite", id + "w", c.Width, 160f, 1000f, "%.0f px", v => c.Width = v);
        ch |= Slider("Abstand", id + "gap", c.Gap, 0f, 40f, "%.0f px", v => c.Gap = v);
        if (c.Arrange == ComboArrange.Columns)
        {
            var share = c.Split * 100f;
            if (Widgets.Slider($"{Loc.T("Anteil")} {Loc.T(combo.First.DisplayName)}##{id}split", ref share, 20f, 80f, "%.0f %%"))
            {
                c.Split = share / 100f;
                ch = true;
            }
        }

        ch |= Toggle($"{Loc.T(combo.Second.DisplayName)} {Loc.T("zuerst")}", id + "swap", c.Swap, v => c.Swap = v,
                     c.Arrange == ComboArrange.Columns ? "Links statt rechts." : "Oben statt unten.");
        ch |= Toggle("Freien Platz nutzen", id + "dyn", c.Dynamic, v => c.Dynamic = v,
                     "Ist nur ein Teil da (z. B. Gruppe ohne Feinde), nimmt er die ganze Breite ein. Aus: jeder Teil behält seine Spalte.");
        Widgets.EndCard();
        return ch;
    }

    /// <summary>Standardwerte des Elements <paramref name="id"/> (Fokusziel hat eigene).</summary>
    private static ElementSettings DefaultsOf(string id)
    {
        var def = new GameUiSettings();
        return id switch
        {
            "simplify.castbar" => def.CastBar,
            "simplify.focus" => def.Focus,
            "simplify.party" => def.Party,
            "simplify.enemies" => def.Enemies,
            GameUi.PartyEnemiesId => def.PartyEnemies,
            GameUi.TargetFocusId => def.TargetFocus,
            "simplify.money" => def.Money,
            "simplify.inventory" => def.Inventory,
            "simplify.mainmenu" => def.MainMenu,
            "simplify.chat" => def.Chat,
            _ => def.Target,
        };
    }

    private static void ResetDock(GameUiWindow w)
    {
        // Gelöst bleibt das Element dort stehen, wo es gerade angeheftet war
        if (w.Settings.Dock.Active) Cfg.Entry(w.Id).Position = w.EffectivePosition;
        w.Settings.Dock = new DockSettings();
    }

    // ---- Anheften ----

    private static bool DrawDock(GameUiWindow w)
    {
        var d = w.Settings.Dock;
        var id = w.Id;
        var changed = false;
        Widgets.Hint("Element an ein anderes Simplify-Element hängen: es bewegt sich mit und kann dessen Breite übernehmen.");
        Widgets.BeginCard();
        var hosts = GameUi.DockHosts(id).ToList();
        var names = new[] { Loc.T("Nicht angeheftet") }.Concat(hosts.Select(h => Loc.T(h.Label))).ToArray();
        var idx = d.Active ? hosts.FindIndex(h => h.Id == d.Host) + 1 : 0;
        if (Widgets.Combo("Anheften an", ref idx, names))
        {
            if (idx <= 0)
            {
                // Lösen: an der aktuellen Stelle stehen lassen
                Cfg.Entry(id).Position = w.EffectivePosition;
                d.Host = null;
            }
            else
                d.Host = hosts[idx - 1].Id;
            changed = true;
        }

        if (d.Active)
        {
            var side = (int)d.Side;
            if (Widgets.Choice("Seite", "dside" + id, ref side, SideNames))
            {
                d.Side = (DockSide)side;
                changed = true;
            }

            var align = (int)d.Align;
            if (Widgets.Choice("Ausrichtung", "dalign" + id, ref align, AlignNames))
            {
                d.Align = (DockAlign)align;
                changed = true;
            }

            var gap = d.Gap;
            if (Widgets.Slider("Abstand##dgap" + id, ref gap, -20f, 40f, "%.0f px"))
            {
                d.Gap = gap;
                changed = true;
            }

            var match = d.MatchSize;
            if (Widgets.Toggle("Größe übernehmen##dmatch" + id, ref match, "Oben/unten: gleiche Breite wie das Element, an dem es hängt."))
            {
                d.MatchSize = match;
                changed = true;
            }
        }

        Widgets.EndCard();
        return changed;
    }

    // ---- Elemente ----

    private static bool Toggle(string label, string id, bool value, Action<bool> set, string? tip = null)
    {
        var v = value;
        if (!Widgets.Toggle($"{Loc.T(label)}##{id}", ref v, tip)) return false;
        set(v);
        return true;
    }

    private static bool Slider(string label, string id, float value, float min, float max, string fmt, Action<float> set)
    {
        var v = value;
        if (!Widgets.Slider($"{Loc.T(label)}##{id}", ref v, min, max, fmt)) return false;
        set(v);
        return true;
    }

    private static bool IntSlider(string label, string id, int value, int min, int max, Action<int> set)
    {
        var v = (float)value;
        if (!Widgets.Slider($"{Loc.T(label)}##{id}", ref v, min, max, "%.0f")) return false;
        set((int)MathF.Round(v));
        return true;
    }

    private static bool Color(string label, string id, string? slot, System.Numerics.Vector4 value, Action<string?, System.Numerics.Vector4> set)
    {
        var sl = slot;
        var v = value;
        if (!Widgets.ColorSlotRow($"{Loc.T(label)}##{id}", ref sl, ref v)) return false;
        set(sl, v);
        return true;
    }

    private static bool DrawCastBar(CastBarSettings c, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= Slider("Breite", id + "w", c.Width, 80f, 800f, "%.0f px", v => c.Width = v);
        ch |= Slider("Höhe", id + "h", c.Height, 4f, 40f, "%.0f px", v => c.Height = v);
        ch |= Toggle("Symbol", id + "i", c.ShowIcon, v => c.ShowIcon = v);
        ch |= Toggle("Name", id + "n", c.ShowName, v => c.ShowName = v);
        ch |= Toggle("Restzeit", id + "t", c.ShowTime, v => c.ShowTime = v);
        ch |= Toggle("Immer zeigen", id + "a", c.AlwaysShow, v => c.AlwaysShow = v, "Leere Leiste auch ohne Wirken anzeigen.");
        ch |= Color("Farbe", id + "c", c.ColorSlot, c.Color, (s, v) => { c.ColorSlot = s; c.Color = v; });
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawCastBarText(CastBarSettings c, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= TextRenderer.DrawSettings("Name", id + "tn", c.TextName);
        ch |= TextRenderer.DrawSettings("Restzeit", id + "tt", c.TextTime);
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawTarget(TargetSettings t, string id, bool part = false)
    {
        var ch = false;
        Widgets.BeginCard();
        if (!part) ch |= Slider("Breite", id + "w", t.Width, 120f, 700f, "%.0f px", v => t.Width = v);
        ch |= Slider("Höhe der LP-Leiste", id + "h", t.BarHeight, 6f, 40f, "%.0f px", v => t.BarHeight = v);
        var vt = (int)t.HpText;
        if (Widgets.Combo($"{Loc.T("LP-Text")}##{id}vt", ref vt, ValueTextNames.Select(Loc.T).ToArray()))
        {
            t.HpText = (ValueText)vt;
            ch = true;
        }

        ch |= Toggle("Stufe", id + "lv", t.ShowLevel, v => t.ShowLevel = v);
        ch |= Toggle("Entfernung", id + "d", t.ShowDistance, v => t.ShowDistance = v);
        ch |= Toggle("Wirken", id + "c", t.ShowCast, v => t.ShowCast = v);
        ch |= Toggle("Ziel des Ziels", id + "tt", t.ShowTargetOfTarget, v => t.ShowTargetOfTarget = v);
        ch |= Toggle("Statuseffekte", id + "s", t.ShowStatus, v => t.ShowStatus = v);
        if (t.ShowStatus)
        {
            ch |= Toggle("Nur eigene Statuseffekte", id + "so", t.OwnStatusOnly, v => t.OwnStatusOnly = v);
            ch |= Slider("Symbolgröße", id + "si", t.StatusIconSize, 14f, 48f, "%.0f px", v => t.StatusIconSize = v);
            ch |= IntSlider("Höchstens", id + "sm", t.MaxStatus, 1, 30, v => t.MaxStatus = v);
        }

        Widgets.EndCard();
        return ch;
    }

    private static bool DrawTargetColors(TargetSettings t, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= Color("Gegner", id + "ce", t.ColorEnemySlot, t.ColorEnemy, (s, v) => { t.ColorEnemySlot = s; t.ColorEnemy = v; });
        ch |= Color("Freundlich", id + "cf", t.ColorFriendSlot, t.ColorFriend, (s, v) => { t.ColorFriendSlot = s; t.ColorFriend = v; });
        ch |= Color("Neutral", id + "cn", t.ColorNeutralSlot, t.ColorNeutral, (s, v) => { t.ColorNeutralSlot = s; t.ColorNeutral = v; });
        ch |= Color("Wirken", id + "cc", t.ColorCastSlot, t.ColorCast, (s, v) => { t.ColorCastSlot = s; t.ColorCast = v; });
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawTargetText(TargetSettings t, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= TextRenderer.DrawSettings("Name", id + "tn", t.TextName);
        ch |= TextRenderer.DrawSettings("Werte", id + "tv", t.TextValue);
        ch |= TextRenderer.DrawSettings("Klein", id + "ts", t.TextSmall);
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawParty(PartySettings p, string id, bool part = false)
    {
        var ch = false;
        Widgets.BeginCard();
        if (!part) ch |= Slider("Breite", id + "w", p.Width, 120f, 500f, "%.0f px", v => p.Width = v);
        ch |= Slider("Zeilenhöhe", id + "h", p.RowHeight, 20f, 70f, "%.0f px", v => p.RowHeight = v);
        ch |= Slider("Abstand", id + "sp", p.Spacing, 0f, 20f, "%.0f px", v => p.Spacing = v);
        ch |= Toggle("Jobsymbol", id + "j", p.ShowJobIcon, v => p.ShowJobIcon = v);
        ch |= Toggle("MP-Leiste", id + "r", p.ShowResource, v => p.ShowResource = v, "MP, bei Sammlern SP, bei Handwerkern HP.");
        ch |= Toggle("Wirken", id + "c", p.ShowCast, v => p.ShowCast = v);
        ch |= Toggle("Statuseffekte", id + "s", p.ShowStatus, v => p.ShowStatus = v);
        if (p.ShowStatus) ch |= IntSlider("Höchstens", id + "sm", p.MaxStatus, 1, 15, v => p.MaxStatus = v);
        ch |= Toggle("Auch alleine zeigen", id + "solo", p.ShowWhenSolo, v => p.ShowWhenSolo = v);
        ch |= Toggle("Anklickbar", id + "cl", p.Clickable, v => p.Clickable = v, "Linksklick wählt das Mitglied als Ziel, Rechtsklick öffnet das Menü des Spiels.");
        ch |= Toggle("Ziel hervorheben", id + "hl", p.HighlightTarget, v => p.HighlightTarget = v);
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawPartyColors(PartySettings p, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= Color("LP", id + "chp", p.ColorHpSlot, p.ColorHp, (s, v) => { p.ColorHpSlot = s; p.ColorHp = v; });
        ch |= Color("MP", id + "cmp", p.ColorMpSlot, p.ColorMp, (s, v) => { p.ColorMpSlot = s; p.ColorMp = v; });
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawPartyText(PartySettings p, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= TextRenderer.DrawSettings("Name", id + "tn", p.TextName);
        ch |= TextRenderer.DrawSettings("Werte", id + "tv", p.TextValue);
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawEnemies(EnemySettings e, string id, bool part = false)
    {
        var ch = false;
        Widgets.BeginCard();
        if (!part) ch |= Slider("Breite", id + "w", e.Width, 100f, 500f, "%.0f px", v => e.Width = v);
        ch |= Slider("Zeilenhöhe", id + "h", e.RowHeight, 12f, 50f, "%.0f px", v => e.RowHeight = v);
        ch |= Slider("Abstand", id + "sp", e.Spacing, 0f, 20f, "%.0f px", v => e.Spacing = v);
        ch |= IntSlider("Höchstens", id + "m", e.MaxRows, 1, 8, v => e.MaxRows = v);
        ch |= Toggle("Feindseligkeit statt LP-Prozent", id + "en", e.ShowEnmity, v => e.ShowEnmity = v);
        ch |= Toggle("Wirken", id + "c", e.ShowCast, v => e.ShowCast = v);
        ch |= Toggle("Anklickbar", id + "cl", e.Clickable, v => e.Clickable = v, "Linksklick wählt den Gegner als Ziel.");
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawEnemyColors(EnemySettings e, string id)
    {
        Widgets.BeginCard();
        var ch = Color("LP", id + "chp", e.ColorHpSlot, e.ColorHp, (s, v) => { e.ColorHpSlot = s; e.ColorHp = v; });
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawEnemyText(EnemySettings e, string id)
    {
        Widgets.BeginCard();
        var ch = TextRenderer.DrawSettings("Text", id + "tn", e.TextName);
        Widgets.EndCard();
        return ch;
    }

    private static bool showCommandList;

    private static bool DrawMainMenu(MainMenuSettings m, string id)
    {
        var ch = false;
        Widgets.Hint("Kombi-Variante: Gil und Inventarbelegung stehen vor den Knöpfen, die Originalanzeigen des Spiels werden dann ausgeblendet.");
        Widgets.BeginCard();
        // Gil nur an einer Stelle: steckt es schon in der kombinierten Kommandoleiste, ist der Schalter gesperrt
        var gilBlocked = GameUi.CombinedGilActive && !m.ShowGil;
        ImGui.BeginDisabled(gilBlocked);
        ch |= Toggle("Gil anzeigen", id + "g", m.ShowGil, v => m.ShowGil = v);
        ImGui.EndDisabled();
        if (gilBlocked) Widgets.Hint("Gesperrt: Gil ist schon in der kombinierten Kommandoleiste enthalten.");
        ch |= Toggle("Inventarbelegung anzeigen", id + "i", m.ShowInventory, v => m.ShowInventory = v);
        if (m.ShowGil || m.ShowInventory)
            ch |= Toggle("In eigener Zeile darüber", id + "row", m.InfoRowAbove, v => m.InfoRowAbove = v,
                         "Gil und Inventarbelegung stehen nebeneinander über den Knöpfen statt davor.");
        ch |= Toggle("Kategorien (wie im Spiel)", id + "c", m.ShowCategories, v => m.ShowCategories = v,
                     "Je Kategorie ein Knopf, ein Klick öffnet die Befehle der Kategorie.");
        ch |= Toggle("Kategorien öffnen Fenster", id + "cw", m.CategoryWindows, v => m.CategoryWindows = v,
                     "Jede Kategorie öffnet ein Fenster mit allen Befehlen links und dem Inhalt rechts. Spieltasten (z. B. Inventar) öffnen das passende Fenster. " +
                     "Ersetzt die Sammelfenster „Charakter & Besitz“ und „Sammlung“. Befehle ohne Simplify-Fenster öffnen das Original.");
        ch |= Toggle("Simplify-Knopf", id + "simp", m.ShowSimplify, v => m.ShowSimplify = v, "Knopf mit dem Simplify-Symbol am Ende der Leiste, öffnet die Simplify-Einstellungen.");
        ch |= Toggle("Tastenkürzel anzeigen", id + "keys", m.ShowKeys, v => m.ShowKeys = v,
                     "Zeigt an jedem Knopf die Taste: bei Befehlen die Belegung aus der Tastaturbelegung des Spiels, bei Kategorien das eigene Simplify-Kürzel (Einstellungen → Tastenkürzel). Schrift wie die Tastenhinweise der Kommandoleisten.");
        ch |= Slider("Knopfgröße", id + "bs", m.ButtonSize, 20f, 64f, "%.0f px", v => m.ButtonSize = v);
        ch |= Slider("Abstand", id + "sp", m.Spacing, 0f, 16f, "%.0f px", v => m.Spacing = v);
        ch |= Toggle("Senkrecht", id + "v", m.Vertical, v => m.Vertical = v);
        Widgets.Hint(Loc.T("Aussehen von Gil und Inventarbelegung stellst du in den Gruppen „Gil“ und „Inventarbelegung“ ein (gilt überall)."));
        Widgets.EndCard();
        return ch;
    }

    private static bool DrawMainMenuPinned(MainMenuSettings m, string id)
    {
        var ch = false;
        Widgets.Hint("Diese Befehle stehen zusätzlich direkt als Knopf in der Leiste.");
        Widgets.BeginCard();
        ch |= Toggle("Liste zeigen", id + "list", showCommandList, v => showCommandList = v);
        if (showCommandList)
        {
            foreach (var cat in MainMenuData.Categories)
            {
                ImGui.TextDisabled(cat.Name);
                foreach (var c in cat.Commands)
                {
                    var on = m.Pinned.Contains(c.Id);
                    if (Widgets.Toggle($"{c.Name}##{id}pin{c.Id}", ref on))
                    {
                        if (on) m.Pinned.Add(c.Id);
                        else m.Pinned.Remove(c.Id);
                        ch = true;
                    }
                }
            }
        }

        Widgets.EndCard();
        return ch;
    }

    private static readonly string[] FormatNames = { "1234567", "1.234.567", "1,2 Mio." };

    private static bool DrawChip(ChipSettings c, string id)
    {
        var ch = false;
        Widgets.BeginCard();
        ch |= Toggle("Symbol", id + "i", c.ShowIcon, v => c.ShowIcon = v);
        ch |= TextRenderer.DrawSettings("Text", id + "t", c.Text);
        Widgets.EndCard();
        return ch;
    }
}
