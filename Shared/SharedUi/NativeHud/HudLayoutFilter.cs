using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SharedUi.NativeHud;

/// <summary>
/// Blendet im spieleigenen HUD-Layout (_HudLayoutScreen) die Rahmen von Original-Elementen aus, die ein Plugin ersetzt,
/// damit man sie dort nicht mehr verschieben kann. Jedes Plugin meldet seine ersetzten Addons per <see cref="Hide"/> an; kein IPC nötig,
/// weil jedes Plugin nur seine eigenen Rahmen ausblendet.
///
/// Zuordnung: zuerst über die feste Knoten-ID des Rahmens (<see cref="FrameIds"/>, sprachunabhängig, gemessen),
/// sonst über Position + Größe (linke obere Ecke auf der Addon-Position). Optional schreibt der Baustein beim Öffnen eine
/// Diagnose-Datei mit allen Rahmen und passenden Addons.
/// </summary>
public static unsafe class HudLayoutFilter
{
    private const string Screen = "_HudLayoutScreen";
    private const float Tolerance = 10f;
    private const int MaxDumps = 3;

    private static IAddonLifecycle? lifecycle;
    private static IGameGui? gui;
    private static IPluginLog? log;
    private static string? diagDir;
    private static string pluginName = "";
    private static int frames;
    private static int dumps;
    private static bool dumpedThisOpen;

    /// <summary>Knoten-IDs der Rahmen in _HudLayoutScreen je Addon (aus der Diagnose, Patch 7.x).</summary>
    public static readonly IReadOnlyDictionary<string, uint> FrameIds = new Dictionary<string, uint>
    {
        ["_ActionBar"] = 2, ["_ActionBar01"] = 20021, ["_ActionBar02"] = 20022, ["_ActionBar03"] = 20023, ["_ActionBar04"] = 20024,
        ["_ActionBar05"] = 20025, ["_ActionBar06"] = 20026, ["_ActionBar07"] = 20027, ["_ActionBar08"] = 20028, ["_ActionBar09"] = 20029,
        ["_ActionBarEx"] = 20030, ["_ActionCross"] = 20031, ["_ActionDoubleCrossL"] = 20033, ["_ActionDoubleCrossR"] = 20034,
        ["_NaviMap"] = 20020, ["_DTR"] = 20018, ["_Exp"] = 20011, ["_ParameterWidget"] = 20005,
        ["_Status"] = 20006, ["_StatusCustom0"] = 20007, ["_StatusCustom1"] = 20008, ["_StatusCustom2"] = 20009, ["_StatusCustom3"] = 20010,
        ["_LimitBreak"] = 20042, ["ScenarioTree"] = 20043, ["QuestRedoHud"] = 20044, ["_ToDoList"] = 20039,
        ["_CastBar"] = 20019, ["_TargetInfo"] = 20013, ["_TargetInfoMainTarget"] = 20016, ["_TargetInfoCastBar"] = 20015,
        ["_TargetInfoBuffDebuff"] = 20014, ["_FocusTargetInfo"] = 20041, ["_EnemyList"] = 20038, ["_PartyList"] = 20035,
        ["_AllianceList1"] = 20036, ["_AllianceList2"] = 20037, ["_MainCommand"] = 20004, ["_Money"] = 20003,
        ["_BagWidget"] = 20012, ["_Notification"] = 20017,
    };

    private const string Window = "_HudLayoutWindow";

    /// <summary>Von uns gesperrte Einträge der Auswahlliste „Aktives Element“ (Liste → Indizes).</summary>
    private static readonly Dictionary<nint, HashSet<int>> Disabled = new();
    private static int lastDropIndex = -1;

    private static readonly List<(string Addon, Func<bool> Active)> Entries = new();
    /// <summary>Von uns ausgeblendete Rahmen (Knotenadresse → Addon-Name, ob wir ihn beim Freigeben wieder einblenden).</summary>
    private static readonly Dictionary<nint, (string Addon, bool Restore)> Hidden = new();

    /// <param name="diagnosticsDir">Ordner für Diagnose-Dateien beim Öffnen des HUD-Layouts, null = keine.</param>
    public static void Init(IAddonLifecycle addonLifecycle, IGameGui gameGui, IPluginLog pluginLog, string plugin, string? diagnosticsDir = null)
    {
        if (lifecycle != null) return;
        lifecycle = addonLifecycle;
        gui = gameGui;
        log = pluginLog;
        pluginName = plugin;
        diagDir = diagnosticsDir;
        lifecycle.RegisterListener(AddonEvent.PostSetup, Screen, OnSetup);
        lifecycle.RegisterListener(AddonEvent.PostUpdate, Screen, OnFrame);
        lifecycle.RegisterListener(AddonEvent.PreDraw, Screen, OnFrame);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, Screen, OnFinalize);
    }

    /// <summary>Rahmen des Addons <paramref name="addon"/> (z. B. „_NaviMap“) ausblenden, solange <paramref name="active"/> wahr ist.</summary>
    public static void Hide(string addon, Func<bool> active) => Entries.Add((addon, active));

    public static void Dispose()
    {
        if (lifecycle == null) return;
        lifecycle.UnregisterListener(AddonEvent.PostSetup, Screen, OnSetup);
        lifecycle.UnregisterListener(AddonEvent.PostUpdate, Screen, OnFrame);
        lifecycle.UnregisterListener(AddonEvent.PreDraw, Screen, OnFrame);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, Screen, OnFinalize);
        try
        {
            var screen = gui != null ? (AtkUnitBase*)gui.GetAddonByName(Screen).Address : null;
            if (screen != null) RestoreAll(screen);
        }
        catch { }

        Entries.Clear();
        Hidden.Clear();
        lifecycle = null;
    }

    private static void OnSetup(AddonEvent type, AddonArgs args)
    {
        frames = 0;
        dumpedThisOpen = false;
        Hidden.Clear();
    }

    private static void OnFinalize(AddonEvent type, AddonArgs args)
    {
        try
        {
            var screen = (AtkUnitBase*)args.Addon.Address;
            if (screen != null) RestoreDropDown();
        }
        catch (Exception) { /* ignorieren */ }

        WriteEvents();
        Disabled.Clear();
        Hidden.Clear();
        lastDropIndex = -1;
    }

    private static void OnFrame(AddonEvent type, AddonArgs args)
    {
        var screen = (AtkUnitBase*)args.Addon.Address;
        if (screen == null || gui == null) return;
        try
        {
            if (type == AddonEvent.PostUpdate) frames++;
            Apply(screen);
            if (type == AddonEvent.PostUpdate) TrackEvents(screen);
            if (type == AddonEvent.PostUpdate && frames == 30 && !dumpedThisOpen && diagDir != null && dumps < MaxDumps)
            {
                dumpedThisOpen = true;
                dumps++;
                Dump(screen);
            }
        }
        catch (Exception ex)
        {
            log?.Warning(ex, $"[{pluginName}] HUD-Layout-Filter");
        }
    }

    private static void Apply(AtkUnitBase* screen)
    {
        // Zuordnung über die Beschriftung des Rahmens: Das Spiel tauscht die Rahmen-Knoten, sobald man ein Element anklickt
        // (Knoten 2 ist immer der Rahmen des gewählten Elements, beim Öffnen „Kommandomenü 1“). Feste Knoten-IDs wandern deshalb
        // mit der Auswahl auf ein anderes Element; der Text bleibt beim Element.
        var want = new Dictionary<nint, string>();
        var wantLabels = new Dictionary<string, string>();
        if (frames <= 1)
            foreach (var (addonName, _) in Entries) LabelFor(screen, addonName);
        foreach (var (addonName, active) in Entries)
        {
            bool on;
            try { on = active(); } catch { on = false; }
            if (!on) continue;
            var label = LabelFor(screen, addonName);
            if (label.Length > 0)
            {
                wantLabels[label] = addonName;
                continue;
            }

            var node = FrameFor(screen, addonName);
            if (node != null) want[(nint)node] = addonName;
        }

        if (wantLabels.Count > 0)
        {
            var list = screen->UldManager.NodeList;
            for (var i = 0; i < screen->UldManager.NodeListCount; i++)
            {
                var n = list[i];
                if (n == null || (int)n->Type < 1000) continue;
                var t = FrameLabel(n);
                if (t.Length > 0 && wantLabels.TryGetValue(t, out var a)) want[(nint)n] = a;
            }
        }

        // Nicht mehr gewünschte wieder einblenden (nur die, die wir selbst sichtbar vorgefunden haben)
        var keep = new Dictionary<nint, (string, bool)>();
        foreach (var (addr, h) in Hidden)
        {
            if (want.ContainsKey(addr)) keep[addr] = h;
            else if (h.Restore) ((AtkResNode*)addr)->ToggleVisibility(true);
        }

        Hidden.Clear();
        foreach (var (addr, name) in want)
        {
            var node = (AtkResNode*)addr;
            var restore = keep.TryGetValue(addr, out var old) ? old.Item2 : node->IsVisible();
            if (node->IsVisible()) node->ToggleVisibility(false);
            Hidden[addr] = (name, restore);
        }

        ApplyDropDown();
    }

    /// <summary>
    /// Auswahlliste „Aktives Element“ im HUD-Layout-Fenster: Einträge der ausgeblendeten Rahmen sperren (gleicher Text wie der
    /// Rahmen). Landet die Auswahl (z. B. per Tab) auf einem gesperrten Eintrag, springt sie zum nächsten freien weiter.
    /// </summary>
    private static void ApplyDropDown()
    {
        var labels = new HashSet<string>();
        foreach (var (addr, _) in Hidden)
        {
            var l = FrameLabel((AtkResNode*)addr);
            if (l.Length > 0) labels.Add(l);
        }

        var win = (AtkUnitBase*)gui!.GetAddonByName(Window).Address;
        if (win == null) return;
        for (var i = 0; i < win->UldManager.NodeListCount; i++)
        {
            var n = win->UldManager.NodeList[i];
            if (n == null || (int)n->Type < 1000) continue;
            var comp = ((AtkComponentNode*)n)->Component;
            if (comp == null || comp->GetComponentType() != ComponentType.DropDownList) continue;
            var list = ((AtkComponentDropDownList*)comp)->List;
            if (list == null) continue;
            var count = list->GetItemCount();
            if (count <= 0 || count > 200) continue;

            Disabled.TryGetValue((nint)list, out var mine);
            mine ??= new HashSet<int>();
            var any = false;
            for (var k = 0; k < count; k++)
            {
                var label = ItemLabel(list, k);
                var hide = label.Length > 0 && labels.Contains(label);
                if (hide)
                {
                    any = true;
                    if (!list->GetItemDisabledState(k)) { list->SetItemDisabledState(k, true); mine.Add(k); }
                }
                else if (mine.Remove(k))
                {
                    list->SetItemDisabledState(k, false);
                }
            }

            if (mine.Count > 0) Disabled[(nint)list] = mine;
            else Disabled.Remove((nint)list);
            if (!any || mine.Count == 0) continue;

            // Auswahl auf gesperrtem Eintrag: in Laufrichtung zum nächsten freien springen
            var dd = (AtkComponentDropDownList*)comp;
            var sel = dd->GetSelectedItemIndex();
            if (sel >= 0 && sel < count && mine.Contains(sel))
            {
                var dir = lastDropIndex >= 0 && (sel == lastDropIndex - 1 || (lastDropIndex == 0 && sel == count - 1)) ? -1 : 1;
                for (var step = 1; step < count; step++)
                {
                    var k = ((sel + dir * step) % count + count) % count;
                    if (list->GetItemDisabledState(k)) continue;
                    list->SelectItem(k, true);
                    sel = k;
                    break;
                }
            }

            lastDropIndex = sel;
        }
    }

    private static void RestoreDropDown()
    {
        foreach (var (addr, set) in Disabled)
        {
            var list = (AtkComponentList*)addr;
            try
            {
                foreach (var k in set) list->SetItemDisabledState(k, false);
            }
            catch (Exception)
            {
                // Liste schon weg
            }
        }

        Disabled.Clear();
    }

    private static string ItemLabel(AtkComponentList* list, int index)
    {
        try { return Clean(list->GetItemLabel(index).ToString()); }
        catch (Exception) { return ""; }
    }

    /// <summary>Erster Text eines Rahmens (z. B. „Kommandomenü 1“).</summary>
    private static string FrameLabel(AtkResNode* node)
    {
        var comp = ((AtkComponentNode*)node)->Component;
        if (comp == null) return "";
        for (var i = 0; i < comp->UldManager.NodeListCount; i++)
        {
            var c = comp->UldManager.NodeList[i];
            if (c == null || c->Type != NodeType.Text) continue;
            var t = Clean(((AtkTextNode*)c)->NodeText.ToString());
            if (t.Length > 0) return t;
        }

        return "";
    }

    private static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (!char.IsControl(ch) && (ch < '\uE000' || ch > '\uF8FF')) sb.Append(ch);
        return sb.ToString().Replace('\u00A0', ' ').Trim();
    }

    private static void RestoreAll(AtkUnitBase* screen)
    {
        RestoreDropDown();
        foreach (var (addr, h) in Hidden)
            if (h.Restore) ((AtkResNode*)addr)->ToggleVisibility(true);
        Hidden.Clear();
    }

    /// <summary>Knoten-ID des Rahmens für das gerade gewählte Element (beim Öffnen steht er auf „Kommandomenü 1“).</summary>
    private const uint SelectedId = 2;

    /// <summary>Beschriftung des Rahmens je Addon (z. B. „_ActionBar01“ → „Kommandomenü 2“), einmal gelernt (Spielsprache).</summary>
    private static readonly Dictionary<string, string> Labels = new();

    /// <summary>
    /// Beschriftung des Rahmens eines Addons. Gelernt wird nur im ersten Bild nach dem Öffnen, bevor jemand ein Element anklickt
    /// und das Spiel die Knoten tauscht. „Kommandomenü 1“ hat keinen eigenen Knoten (es steht anfangs im Auswahl-Knoten 2) und wird
    /// aus „Kommandomenü 2“ abgeleitet.
    /// </summary>
    private static string LabelFor(AtkUnitBase* screen, string addonName)
    {
        if (Labels.TryGetValue(addonName, out var known)) return known;
        if (frames > 1) return "";

        var label = "";
        if (addonName == "_ActionBar")
        {
            var two = LabelFor(screen, "_ActionBar01");
            if (two.Length > 0 && two[^1] == '2' && (two.Length == 1 || !char.IsDigit(two[^2]))) label = two[..^1] + "1";
        }
        else
        {
            AtkResNode* node = null;
            if (FrameIds.TryGetValue(addonName, out var id)) node = NodeById(screen, id);
            if (node == null) node = FrameFor(screen, addonName);
            if (node != null && node->NodeId != SelectedId) label = FrameLabel(node);
        }

        // Doppelte Beschriftung = Knoten schon getauscht: lieber nichts lernen
        if (label.Length > 0 && Labels.Any(kv => kv.Value == label && kv.Key != addonName)) label = "";
        if (label.Length > 0) Labels[addonName] = label;
        return label;
    }

    private static AtkResNode* NodeById(AtkUnitBase* screen, uint id)
    {
        var list = screen->UldManager.NodeList;
        for (var i = 0; i < screen->UldManager.NodeListCount; i++)
        {
            var n = list[i];
            if (n != null && n->NodeId == id && (int)n->Type >= 1000) return n;
        }

        return null;
    }

    // ---- Diagnose: Ablauf im HUD-Layout (Auswahl, sichtbare Rahmen), wird beim Schließen geschrieben ----
    private static readonly StringBuilder Events = new();
    private static int eventLines;
    private static int eventFiles;
    private static string lastSelected = "";
    private static HashSet<string> lastVisibleFrames = new();

    private static void TrackEvents(AtkUnitBase* screen)
    {
        if (diagDir == null || eventFiles >= MaxDumps || eventLines > 400) return;
        var sel = NodeById(screen, SelectedId);
        var selText = sel == null ? "-" : $"{FrameLabel(sel)} {(sel->IsVisible() ? "sichtbar" : "versteckt")} @{sel->ScreenX:0},{sel->ScreenY:0}";
        var vis = new HashSet<string>();
        var list = screen->UldManager.NodeList;
        for (var i = 0; i < screen->UldManager.NodeListCount; i++)
        {
            var n = list[i];
            if (n == null || (int)n->Type < 1000 || !n->IsVisible()) continue;
            var t = FrameLabel(n);
            if (t.Length > 0) vis.Add($"{t}#{n->NodeId}");
        }

        var added = vis.Except(lastVisibleFrames).ToList();
        var removed = lastVisibleFrames.Except(vis).ToList();
        if (selText == lastSelected && added.Count == 0 && removed.Count == 0) return;
        Events.Append($"{DateTime.Now:HH:mm:ss.fff} Bild {frames} | Auswahl-Knoten: {selText}");
        if (added.Count > 0) Events.Append(" | +").Append(string.Join(", +", added));
        if (removed.Count > 0) Events.Append(" | -").Append(string.Join(", -", removed));
        Events.Append(" | von uns versteckt: ").AppendLine(string.Join(", ", Hidden.Select(h => $"{FrameLabel((AtkResNode*)h.Key)}#{((AtkResNode*)h.Key)->NodeId}")));
        eventLines++;
        lastSelected = selText;
        lastVisibleFrames = vis;
    }

    private static void WriteEvents()
    {
        if (diagDir == null || Events.Length == 0) return;
        try
        {
            eventFiles++;
            var sb = new StringBuilder();
            sb.AppendLine($"# {pluginName} HUD-Layout-Ablauf (Auswahl-Knoten = Knoten {SelectedId}; + sichtbar geworden, - unsichtbar geworden)");
            sb.AppendLine("# Gelernte Beschriftungen: " + string.Join(", ", Labels.Select(kv => $"{kv.Key}={kv.Value}")));
            sb.Append(Events);
            Directory.CreateDirectory(diagDir);
            File.WriteAllText(Path.Combine(diagDir, $"hudlayout_ablauf_{DateTime.Now:yyyyMMdd_HHmmss}.txt"), sb.ToString());
        }
        catch (Exception ex)
        {
            log?.Warning(ex, $"[{pluginName}] HUD-Layout-Ablauf schreiben");
        }

        Events.Clear();
        eventLines = 0;
        lastSelected = "";
        lastVisibleFrames = new HashSet<string>();
    }

    /// <summary>Rahmen eines Addons: per fester Knoten-ID, sonst per Position und Größe.</summary>
    private static AtkResNode* FrameFor(AtkUnitBase* screen, string addonName)
    {
        if (FrameIds.TryGetValue(addonName, out var id) && id != SelectedId)
        {
            var byId = NodeById(screen, id);
            if (byId != null) return byId;
        }

        var unit = (AtkUnitBase*)gui!.GetAddonByName(addonName).Address;
        if (unit == null) return null;
        var w = unit->RootNode != null ? unit->RootNode->Width * unit->Scale : 0;
        var h = unit->RootNode != null ? unit->RootNode->Height * unit->Scale : 0;
        return FindFrame(screen, unit->X, unit->Y, w, h);
    }

    /// <summary>Komponenten-Knoten des HUD-Layouts, dessen linke obere Ecke auf (x, y) liegt (nächster innerhalb der Toleranz).</summary>
    private static AtkResNode* FindFrame(AtkUnitBase* screen, float x, float y, float w, float h)
    {
        AtkResNode* best = null;
        var bestD = Tolerance;
        var list = screen->UldManager.NodeList;
        for (var i = 0; i < screen->UldManager.NodeListCount; i++)
        {
            var n = list[i];
            if (n == null || (int)n->Type < 1000) continue;
            if (n->Width < 8 || n->Height < 8) continue;
            if (w > 0 && h > 0 && (MathF.Abs(n->Width - w) > MathF.Max(12f, w * 0.15f) || MathF.Abs(n->Height - h) > MathF.Max(12f, h * 0.15f))) continue;
            var d = MathF.Abs(n->ScreenX - x) + MathF.Abs(n->ScreenY - y);
            if (d < bestD)
            {
                bestD = d;
                best = n;
            }
        }

        return best;
    }

    private static string NodeTexts(AtkResNode* node)
    {
        if ((int)node->Type < 1000) return "";
        var comp = ((AtkComponentNode*)node)->Component;
        if (comp == null) return "";
        var sb = new StringBuilder();
        for (var i = 0; i < comp->UldManager.NodeListCount; i++)
        {
            var c = comp->UldManager.NodeList[i];
            if (c == null || c->Type != NodeType.Text) continue;
            var t = ((AtkTextNode*)c)->NodeText.ToString();
            if (!string.IsNullOrWhiteSpace(t)) sb.Append('"').Append(t.Replace("\n", " ")).Append("\" ");
        }

        return sb.ToString();
    }

    /// <summary>Diagnose: alle Rahmen des HUD-Layouts und Addons, deren Position passt.</summary>
    private static void Dump(AtkUnitBase* screen)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {pluginName} HUD-Layout-Diagnose {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine("# Rahmen: idx id type visible screenX screenY w h scaleX | texte | passende Addons (Name x y sichtbar)");

        var units = new List<(string Name, short X, short Y, bool Vis, float W, float H)>();
        var mgr = AtkStage.Instance()->RaptureAtkUnitManager;
        var all = mgr->AllLoadedUnitsList;
        for (var i = 0; i < all.Count; i++)
        {
            var u = all.Entries[i].Value;
            if (u == null) continue;
            var w = u->RootNode != null ? u->RootNode->Width * u->Scale : 0;
            var h = u->RootNode != null ? u->RootNode->Height * u->Scale : 0;
            units.Add((u->NameString, u->X, u->Y, u->IsVisible, w, h));
        }

        var list = screen->UldManager.NodeList;
        for (var i = 0; i < screen->UldManager.NodeListCount; i++)
        {
            var n = list[i];
            if (n == null || (int)n->Type < 1000) continue;
            var matches = new StringBuilder();
            foreach (var u in units)
                if (MathF.Abs(n->ScreenX - u.X) + MathF.Abs(n->ScreenY - u.Y) < Tolerance)
                    matches.Append($"{u.Name}({u.X},{u.Y},{(u.Vis ? "v" : "-")},{u.W:0}x{u.H:0}) ");
            sb.AppendLine($"{i} {n->NodeId} {(int)n->Type} {(n->IsVisible() ? 1 : 0)} {n->ScreenX:0} {n->ScreenY:0} {n->Width} {n->Height} {n->ScaleX:0.00} | {NodeTexts(n)}| {matches}");
        }

        sb.AppendLine("# Angemeldet:");
        foreach (var (addon, active) in Entries)
        {
            var u = (AtkUnitBase*)gui!.GetAddonByName(addon).Address;
            bool on;
            try { on = active(); } catch { on = false; }
            sb.AppendLine($"{addon} aktiv={on} {(u == null ? "nicht geladen" : $"pos {u->X},{u->Y}")} ausgeblendet={Hidden.Values.Any(v => v.Addon == addon)}");
        }

        sb.AppendLine("# Auswahlliste Aktives Element (Index Text gesperrt):");
        var win = (AtkUnitBase*)gui!.GetAddonByName(Window).Address;
        if (win != null)
            for (var i = 0; i < win->UldManager.NodeListCount; i++)
            {
                var n = win->UldManager.NodeList[i];
                if (n == null || (int)n->Type < 1000) continue;
                var comp = ((AtkComponentNode*)n)->Component;
                if (comp == null || comp->GetComponentType() != ComponentType.DropDownList) continue;
                var dlist = ((AtkComponentDropDownList*)comp)->List;
                if (dlist == null) continue;
                sb.AppendLine($"Liste {n->NodeId} Auswahl {((AtkComponentDropDownList*)comp)->GetSelectedItemIndex()}");
                for (var k = 0; k < dlist->GetItemCount() && k < 200; k++)
                    sb.AppendLine($"  {k} {ItemLabel(dlist, k)} {(dlist->GetItemDisabledState(k) ? "gesperrt" : "")}");
            }

        sb.AppendLine("# Alle Addons:");
        foreach (var u in units) sb.AppendLine($"{u.Name} {u.X} {u.Y} {(u.Vis ? "v" : "-")} {u.W:0}x{u.H:0}");

        Directory.CreateDirectory(diagDir!);
        var file = Path.Combine(diagDir!, $"hudlayout_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(file, sb.ToString());
        log?.Information($"[{pluginName}] HUD-Layout-Diagnose: {file}");
    }
}
