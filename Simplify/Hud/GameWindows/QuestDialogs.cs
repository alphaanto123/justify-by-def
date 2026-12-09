using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Simplify.Hud.Journal;

namespace Simplify.Hud.GameWindows;

/// <summary>
/// Ersatz für die Auftragsfenster des Spiels: „JournalAccept“ (Auftrag annehmen) und „JournalResult“
/// (Auftrag abschließen, Belohnung wählen). Das Original bleibt geladen, wird nur unsichtbar gehalten; unsere Knöpfe lösen
/// dieselben Ereignisse aus wie ein Klick auf die Original-Knöpfe. Wahlbelohnung: Klick auf das Canvas-Element des Originals
/// (MouseClick, Param 7 + Index, wie TextAdvance). Daten: Titel aus dem Original, Belohnungen aus dem Quest-Sheet,
/// Wahlbelohnungen aus den AtkValues 82–86 des Abschlussfensters (Rückfall: Quest-Sheet).
/// </summary>
public sealed unsafe class QuestDialogs : Window
{
    private const string Accept = "JournalAccept";
    private const string Result = "JournalResult";
    private static QuestDialogs? instance;
    private static WindowSystem? windows;

    private sealed record Option(uint ItemId, uint Icon, int Count, string Name, bool Hq);

    private string addonName = "";
    private nint addonPtr;
    private nint closingPtr;
    private static long closingSince;
    private const string Owner = "questdialogs";
    private static readonly string[] Names = { Accept, Result };

    /// <summary>
    /// Original, das wir sichtbar lassen, weil unser Fenster nicht gezeichnet wird (Dalamud blendet Plugin-Fenster z. B. in
    /// Zwischensequenzen aus). Sonst wäre kein Fenster zu sehen und man steckt im Gespräch fest.
    /// </summary>
    private static nint fallbackPtr;
    private static long lastDrawTick, captureTick;
    private const long FallbackMs = 400;

    /// <summary>Wie CharaPreview (bestätigt 0.1.111): Flag, übernommener Sichtbarkeitszustand und Deckkraft der Wurzel.</summary>
    private static readonly AddonEvent[] ConcealEvents = { AddonEvent.PostSetup, AddonEvent.PostShow, AddonEvent.PostUpdate, AddonEvent.PostRequestedUpdate };
    private static readonly HashSet<nint> Concealed = new();

    private string title = "";
    private JournalQuest? quest;
    private JournalDetail? detail;
    private readonly List<Option> options = new();
    private int selected = -1;
    private bool logged;

    private QuestDialogs() : base("###SimplifyQuestDialog",
        ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings)
    {
        RespectCloseHotkey = false;
        IsOpen = false;
    }

    /// <summary>Ersetzen an? (Seite „Fenster“, Schalter „Auftragsfenster“)</summary>
    public static bool Active => Plugin.Configuration.Enabled && Plugin.Configuration.Journal.ReplaceQuestDialogs;

    public static void Init(WindowSystem ws)
    {
        if (instance != null) return;
        windows = ws;
        instance = new QuestDialogs();
        ws.AddWindow(instance);
        // PreDraw global: Listener per Addon-Name sehen das erste PreDraw neu erzeugter Addons nicht (Befund 0.1.104)
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, OnPreDraw);
        foreach (var ev in ConcealEvents) Plugin.AddonLifecycle.RegisterListener(ev, OnConcealEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Names, OnGone);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreHide, Names, OnGone);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreShow, Names, OnShow);
    }

    public static void Dispose()
    {
        if (instance == null) return;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, OnPreDraw);
        foreach (var ev in ConcealEvents) Plugin.AddonLifecycle.UnregisterListener(ev, OnConcealEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, Names, OnGone);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreHide, Names, OnGone);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreShow, Names, OnShow);
        // Originale wieder zeigen, falls gerade versteckt
        foreach (var n in Names)
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(n).Address;
            if (a != null && a->IsReady) instance.ShowOriginal(a, n);
        }

        windows?.RemoveWindow(instance);
        instance = null;
    }

    private static bool IsOurs(string name) => name == Accept || name == Result;

    /// <summary>
    /// Auch hier übernehmen, nicht nur in PreDraw: ein verborgenes Addon (IsVisible=false) zeichnet das Spiel nicht,
    /// dann kam nie ein PreDraw und unser Fenster ging nie auf („Neuer Auftrag“ unsichtbar).
    /// </summary>
    private static void OnConcealEvent(AddonEvent type, AddonArgs args) => OnPreDraw(type, args);

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        if (!IsOurs(args.AddonName)) return;
        var self = instance;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (self == null || addon == null) return;
        if (!Active)
        {
            // Ersetzen aus: ein noch von uns verborgenes Original sofort wieder zeigen
            // (auch Reste früherer Plugin-Sitzungen: Wurzel steht noch auf Deckkraft 0)
            if (Concealed.Contains((nint)addon) || NativeHide.OwnersOf(args.AddonName).Contains(Owner)
                || (addon->RootNode != null && addon->RootNode->Alpha_2 == 0)) self.ShowOriginal(addon, args.AddonName);
            return;
        }

        if ((nint)addon == fallbackPtr) return;
        Conceal(addon, args.AddonName);
        // Schließt gerade: nicht erneut übernehmen. Höchstens 1 s – das Spiel verwendet das Addon wieder, ohne dass
        // immer ein PreShow ankommt; ein hängender Merker ließ das Fenster unsichtbar
        if (self.closingPtr == (nint)addon && Environment.TickCount64 - closingSince < 1000) return;
        if (self.closingPtr == (nint)addon) self.closingPtr = 0;
        if (self.addonPtr == (nint)addon && self.IsOpen)
        {
            // Inhalt kommt erst nach dem Aufbau: solange der Auftrag fehlt, Titel erneut lesen
            self.Reload(args.AddonName, addon);
            // Rückfall: Zeichnet unser Fenster nicht (Zwischensequenz, ausgeblendete UI …), sofort das Original zeigen
            var now = Environment.TickCount64;
            if (now - captureTick > FallbackMs && now - lastDrawTick > FallbackMs)
            {
                fallbackPtr = (nint)addon;
                Plugin.Log.Warning($"[Simplify] Auftragsfenster {args.AddonName}: eigenes Fenster wird nicht gezeichnet – Original wird gezeigt");
                self.ShowOriginal(addon, args.AddonName);
                self.Release();
            }

            return;
        }

        captureTick = Environment.TickCount64;
        try
        {
            self.Capture(args.AddonName, addon);
        }
        catch (Exception ex)
        {
            self.Fail(addon, args.AddonName, "Einlesen", ex);
        }
    }

    private static void OnGone(AddonEvent type, AddonArgs args)
    {
        var self = instance;
        if (self == null) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (type == AddonEvent.PreFinalize)
        {
            NativeHide.Forget(args.AddonName, Owner);
            Concealed.Remove((nint)addon);
            if (self.closingPtr == (nint)addon) self.closingPtr = 0;
            if (fallbackPtr == (nint)addon) fallbackPtr = 0;
        }
        else if (Active && addon != null && (nint)addon != fallbackPtr)
        {
            // Beim Schließen unsichtbar bleiben, bis das Spiel fertig ist
            Conceal(addon, args.AddonName);
            self.closingPtr = (nint)addon;
            closingSince = Environment.TickCount64;
        }

        if (self.addonPtr == (nint)addon) self.Release();
    }

    private static void OnShow(AddonEvent type, AddonArgs args)
    {
        var self = instance;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (self == null || addon == null) return;
        if (self.closingPtr == (nint)addon) self.closingPtr = 0;
        if (fallbackPtr == (nint)addon) fallbackPtr = 0; // neu gezeigt: wieder versuchen
        if (Active) Conceal(addon, args.AddonName);
    }

    /// <summary>Original unsichtbar machen: ohne Ausblend-Übergang, Flag + übernommener Zustand + Deckkraft der Wurzel.</summary>
    private static void Conceal(AtkUnitBase* addon, string name)
    {
        if (addon == null) return;
        NativeHide.Hide(addon, name, Owner);
        try
        {
            addon->UpdateAppliedVisibilityState();
        }
        catch
        {
            // Flag allein muss reichen
        }

        var root = addon->RootNode;
        if (root != null && root->Alpha_2 != 0)
        {
            root->SetAlpha(0);
            Concealed.Add((nint)addon);
        }
    }

    private void ShowOriginal(AtkUnitBase* addon, string? name = null)
    {
        if (addon == null) return;
        Concealed.Remove((nint)addon);
        if (addon->RootNode != null && addon->RootNode->Alpha_2 == 0) addon->RootNode->SetAlpha(255);
        NativeHide.Release(addon, name ?? addonName, Owner);
        addon->IsVisible = true;
    }

    private static string NodeText(AtkTextNode* n)
    {
        if (n == null) return "";
        try
        {
            return new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(n->NodeText.AsSpan()).ExtractText().Trim();
        }
        catch
        {
            return n->NodeText.ToString().Trim();
        }
    }

    private void Capture(string name, AtkUnitBase* addon)
    {
        addonName = name;
        addonPtr = (nint)addon;
        selected = -1;
        options.Clear();
        quest = null;
        detail = null;
        title = "";
        nextReload = 0;
        Load(name, addon);
        IsOpen = true;
    }

    private long nextReload;

    /// <summary>Bei Übernahme im Aufbau sind die Texte noch leer: bis der Auftrag erkannt ist, alle 150 ms neu lesen.</summary>
    private void Reload(string name, AtkUnitBase* addon)
    {
        var now = Environment.TickCount64;
        if (quest != null && (name != Result || options.Count > 0 || now - captureTick > 2000)) return;
        if (now < nextReload) return;
        nextReload = now + 150;
        Load(name, addon);
    }

    private void Load(string name, AtkUnitBase* addon)
    {
        var t = name == Accept ? NodeText(((AddonJournalAccept*)addon)->QuestTitleText) : NodeText(((AddonJournalResult*)addon)->AtkTextNode250);
        var found = t.Length > 0 ? JournalData.FindForDialog(t) : null;
        if (found == null)
        {
            // Rückfall: alle Textknoten durchprobieren (Knoten-Zeiger der ClientStructs passen nicht immer)
            for (var i = 0; i < addon->UldManager.NodeListCount && found == null; i++)
            {
                var nd = addon->UldManager.NodeList[i];
                if (nd == null || nd->Type != NodeType.Text) continue;
                var s = NodeText((AtkTextNode*)nd);
                if (s.Length < 2 || s.Length > 80) continue;
                var f = JournalData.FindForDialog(s);
                if (f != null)
                {
                    found = f;
                    t = s;
                }
            }
        }

        if (t.Length > 0) title = t;
        if (found != null)
        {
            quest = found.Value.Quest;
            detail = found.Value.Detail;
            title = quest.Name;
        }

        options.Clear();
        if (name == Result) ReadOptions(addon);
        if (options.Count == 0 && detail != null && name == Result)
            foreach (var r in detail.Rewards.Where(r => r.Optional))
                options.Add(new Option(r.ItemId, r.Icon, r.Count, r.Name, false));
        if (found != null)
        {
            logged = false;
            LogValues(addon);
        }
    }

    /// <summary>Wahlbelohnungen aus den AtkValues (Werte 82–86 Gegenstand, 88–92 Symbol, 93–97 Menge, 98–102 Name).</summary>
    private void ReadOptions(AtkUnitBase* addon)
    {
        try
        {
            if (addon->AtkValues == null || addon->AtkValuesCount < 103) return;
            for (var i = 0; i < 5; i++)
            {
                var raw = UInt(addon->AtkValues[82 + i]);
                var id = raw % 1000000;
                if (id == 0) break;
                var icon = UInt(addon->AtkValues[88 + i]);
                var count = (int)UInt(addon->AtkValues[93 + i]);
                var n = addon->AtkValues[98 + i];
                var label = "";
                if (n.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && n.String.HasValue)
                    label = new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(n.String.AsSpan()).ExtractText().Trim();
                if (label.Length == 0)
                    label = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow(id, out var it) ? it.Name.ExtractText() : $"#{id}";
                options.Add(new Option(id, icon, Math.Max(1, count), label, raw > 1000000));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Wahlbelohnungen nicht lesbar");
            options.Clear();
        }
    }

    private static uint UInt(AtkValue v) => v.Type switch
    {
        AtkValueType.Int => (uint)Math.Max(0, v.Int),
        AtkValueType.UInt => v.UInt,
        _ => 0,
    };

    /// <summary>Zur Fehlersuche einmal je Fenster: Titel, gefundener Auftrag, Wahlbelohnungen.</summary>
    private void LogValues(AtkUnitBase* addon)
    {
        if (logged) return;
        logged = true;
        Plugin.Log.Information($"[Simplify] Auftragsfenster {addonName}: „{title}“ → {(quest != null ? $"{(quest.IsLeve ? "Freibrief" : "Auftrag")} {quest.Id}" : "nicht gefunden")}, " +
                               $"{addon->AtkValuesCount} Werte, Wahl: {string.Join(", ", options.Select(o => $"{o.ItemId}×{o.Count} {o.Name}"))}");
    }

    private void Release()
    {
        addonPtr = 0;
        addonName = "";
        IsOpen = false;
    }

    private AtkUnitBase* Addon()
    {
        if (addonPtr == 0 || addonName.Length == 0) return null;
        var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(addonName).Address;
        return (nint)a == addonPtr ? a : null;
    }

    public override void PreDraw()
    {
        var io = ImGui.GetIO();
        ImGui.SetNextWindowPos(io.DisplaySize / 2f, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
    }

    public override void Draw()
    {
        try
        {
            DrawBody();
            lastDrawTick = Environment.TickCount64; // erst nach vollständigem Zeichnen zählt es als „gezeichnet“
        }
        catch (Exception ex)
        {
            var a = Addon();
            Fail(a, addonName, "Zeichnen", ex);
        }
    }

    /// <summary>Fehler im Ersatz: Original zeigen (bis es geschlossen wird), damit man nie ohne Fenster dasteht.</summary>
    private void Fail(AtkUnitBase* addon, string name, string where, Exception ex)
    {
        Plugin.Log.Error(ex, $"[Simplify] Auftragsfenster {name}: Fehler beim {where} – Original wird gezeigt");
        if (addon != null)
        {
            fallbackPtr = (nint)addon;
            ShowOriginal(addon, name);
        }

        Release();
    }

    private void DrawBody()
    {
        var addon = Addon();
        if (addon == null || !Active)
        {
            ShowOriginal(addon);
            Release();
            return;
        }

        var s = ImGuiHelpers.GlobalScale;
        var p = Theme.P;
        using var font = TextRenderer.PushUi(1f, FontPalette.Get(FontPalette.Text).Font);
        var w = 440f * s;
        var dl = ImGui.GetWindowDrawList();
        var isResult = addonName == Result;

        // Kopf: Symbol, Art, Titel, Stufe
        var kind = isResult ? Loc.T("Auftrag abschließen") : Loc.T("Neuer Auftrag");
        // Rückweg zum Original wie in allen Simplify-Fenstern: Pfeil-Knopf oben rechts (nur für dieses Fenster)
        var head = ImGui.GetCursorScreenPos();
        var bs = 26f * s;
        ImGui.SetCursorScreenPos(new Vector2(head.X + w - bs, head.Y));
        if (Widgets.IconButton("##qdorig", FontAwesomeIcon.ExternalLinkAlt, Loc.T("Original-Fenster des Spiels öffnen"), size: bs))
        {
            fallbackPtr = (nint)addon;
            ShowOriginal(addon);
            Release();
            return;
        }

        ImGui.SetCursorScreenPos(head);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
        ImGui.TextUnformatted(kind.ToUpperInvariant());
        ImGui.PopStyleColor();
        using (TextRenderer.PushUi(1.35f, FontPalette.Get(FontPalette.Title).Font))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w);
            ImGui.TextUnformatted(title.Length > 0 ? title : Loc.T("Auftrag"));
            ImGui.PopTextWrapPos();
        }

        if (quest != null)
        {
            var tags = new List<string>();
            if (quest.Level > 0) tags.Add($"{Loc.T("St.")} {quest.Level}");
            if (quest.Genre.Length > 0) tags.Add(quest.Genre);
            if (detail?.Location.Length > 0) tags.Add(detail.Location);
            if (tags.Count > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                ImGui.TextUnformatted(string.Join("  ·  ", tags));
                ImGui.PopStyleColor();
            }
        }

        ImGui.Dummy(new Vector2(w, 6f * s));

        // Annahme: kurze Beschreibung
        if (!isResult && detail?.Description.Length > 0)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Mix(p.TextDim, p.Text, 0.6f));
            ImGui.TextUnformatted(detail.Description);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
            ImGui.Dummy(new Vector2(w, 6f * s));
        }

        // Belohnungen
        if (detail != null && (detail.Gil > 0 || detail.Rewards.Any(r => !r.Optional)))
        {
            Heading(isResult ? "Vergütung" : "Belohnungen", s);
            if (detail.Gil > 0) Reward(0, 65002, $"{detail.Gil:N0} {Loc.T("Gil")}", 0, false, false, w, s);
            foreach (var r in detail.Rewards.Where(r => !r.Optional)) Reward(r.ItemId, r.Icon, r.Name, r.Count, false, false, w, s);
        }

        var opts = isResult ? options : (detail?.Rewards.Where(r => r.Optional).Select(r => new Option(r.ItemId, r.Icon, r.Count, r.Name, false)).ToList() ?? new());
        if (opts.Count > 0)
        {
            Heading(isResult ? "Wähle eine Belohnung" : "Zur Auswahl (eine davon)", s);
            for (var i = 0; i < opts.Count; i++)
            {
                var o = opts[i];
                if (Reward(o.ItemId, o.Icon, o.Name + (o.Hq ? " (HQ)" : ""), o.Count, isResult, isResult && selected == i, w, s) && isResult)
                    SelectOption(i);
            }
        }

        ImGui.Dummy(new Vector2(w, 8f * s));
        var bw = (w - 8f * s) / 2f;
        if (isResult)
        {
            var res = (AddonJournalResult*)addon;
            var canComplete = (opts.Count == 0 || selected >= 0) && Enabled(res->CompleteButton);
            ImGui.BeginDisabled(!canComplete);
            if (Widgets.AccentButton(Loc.T("Abschließen") + "##qdok", new Vector2(bw, 0))) Click(res->CompleteButton);
            ImGui.EndDisabled();
            if (opts.Count > 0 && selected < 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) Widgets.Tooltip(Loc.T("Wähle zuerst eine Belohnung."));
            ImGui.SameLine(0, 8f * s);
            if (SharedUi.Widgets.Button(Loc.T("Ablehnen") + "##qdno", new Vector2(bw, 0))) Click(res->DeclineButton);
        }
        else
        {
            var acc = (AddonJournalAccept*)addon;
            var canAccept = Enabled(acc->AcceptButton);
            ImGui.BeginDisabled(!canAccept);
            if (Widgets.AccentButton(Loc.T("Annehmen") + "##qdacc", new Vector2(bw, 0))) Click(acc->AcceptButton);
            ImGui.EndDisabled();
            if (!canAccept && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                Widgets.Tooltip(Loc.T("Dieser Auftrag kann gerade nicht angenommen werden. Details im Original-Fenster."));
            ImGui.SameLine(0, 8f * s);
            if (SharedUi.Widgets.Button(Loc.T("Ablehnen") + "##qddecl", new Vector2(bw, 0))) Click(acc->DeclineButton);
        }

    }

    private static void Heading(string text, float s)
    {
        ImGui.Dummy(new Vector2(0, 4f * s));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
        ImGui.TextUnformatted(Loc.T(text).ToUpperInvariant());
        ImGui.PopStyleColor();
    }

    /// <summary>Belohnungszeile; gibt bei wählbaren Zeilen true zurück, wenn angeklickt.</summary>
    private static bool Reward(uint itemId, uint icon, string name, int count, bool selectable, bool isSelected, float w, float s)
    {
        var p = Theme.P;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var iconS = 32f * s;
        var h = iconS + 8f * s;
        var clicked = ImGui.InvisibleButton($"##qdr{itemId}_{name}", new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var bg = isSelected ? Theme.Alpha(Theme.Accent, 0.28f) : hovered && (selectable || itemId != 0) ? p.SurfaceHover : Theme.Alpha(p.Surface, 0.7f);
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(bg), 8f * s);
        if (isSelected) dl.AddRect(pos, pos + new Vector2(w, h), Theme.U32(Theme.Accent), 8f * s, ImDrawFlags.None, 1.5f * s);
        if (hovered && itemId != 0) JournalItems.Tooltip(itemId, 1f);
        if (hovered && selectable) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (icon != 0)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(icon));
            dl.AddImageRounded(wrap.Handle, pos + new Vector2(4f * s), pos + new Vector2(4f * s + iconS), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 5f * s);
        }

        var lineH = ImGui.GetTextLineHeight();
        var tx = pos.X + iconS + 16f * s;
        var cnt = count > 1 ? $"× {count}" : "";
        var cw = cnt.Length > 0 ? ImGui.CalcTextSize(cnt).X + 12f * s : 0f;
        dl.AddText(new Vector2(tx, pos.Y + (h - lineH) / 2f), Theme.U32(p.Text), Widgets.Ellipsize(name, pos.X + w - tx - cw - 8f * s));
        if (cw > 0) dl.AddText(new Vector2(pos.X + w - cw, pos.Y + (h - lineH) / 2f), Theme.U32(p.TextDim), cnt);
        ImGui.Dummy(new Vector2(0, 2f * s));
        return clicked;
    }

    private static bool Enabled(AtkComponentButton* b) => b != null && b->IsEnabled;

    /// <summary>Wahlbelohnung im Original anklicken (Canvas des Abschlussfensters).</summary>
    private void SelectOption(int index)
    {
        var ptr = addonPtr;
        selected = index;
        Plugin.Framework.RunOnTick(() =>
        {
            var a = (AddonJournalResult*)Plugin.GameGui.GetAddonByName(Result).Address;
            if ((nint)a != ptr || a == null) return;
            var canvas = a->AtkComponentJournalCanvas268;
            if (canvas == null) return;
            var evt = stackalloc byte[64];
            var data = stackalloc byte[64];
            new Span<byte>(evt, 64).Clear();
            new Span<byte>(data, 64).Clear();
            canvas->AtkComponentBase.ReceiveEvent(AtkEventType.MouseClick, 7 + index, (AtkEvent*)evt, (AtkEventData*)data);
            Plugin.Log.Information($"[Simplify] Wahlbelohnung {index} gewählt");
        });
    }

    /// <summary>Knopf des Originals auslösen wie ein Mausklick (Ereignis des Knopfes an das Fenster).</summary>
    private void Click(AtkComponentButton* button)
    {
        var ptr = addonPtr;
        var name = addonName;
        var btn = (nint)button;
        Plugin.Framework.RunOnTick(() =>
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            var b = (AtkComponentButton*)btn;
            if ((nint)a != ptr || a == null || b == null || !b->IsEnabled) return;
            var node = b->AtkComponentBase.OwnerNode;
            if (node == null) return;
            var evt = node->AtkResNode.AtkEventManager.Event;
            while (evt != null && evt->State.EventType != AtkEventType.ButtonClick) evt = evt->NextEvent;
            if (evt == null)
            {
                Plugin.Log.Warning($"[Simplify] {name}: Knopf ohne Klick-Ereignis");
                return;
            }

            var data = stackalloc byte[64];
            new Span<byte>(data, 64).Clear();
            a->ReceiveEvent(AtkEventType.ButtonClick, (int)evt->Param, evt, (AtkEventData*)data);
        });
    }
}
