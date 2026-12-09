using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SharedUi;

/// <summary>
/// Farben einer Ebene: überschriebene Palettenplätze und optional der Flächenverlauf. Alles, was hier fehlt, erbt die Ebene
/// von oben (Vererben mit Überschreiben).
/// </summary>
[Serializable]
public class ScopeColors
{
    /// <summary>Palettenplatz-Id → Farbe (RGBA).</summary>
    public Dictionary<string, float[]> Overrides { get; set; } = new();

    /// <summary>Verlauf der Hintergrundfläche; null = erbt, Enabled false = ausdrücklich ohne Verlauf.</summary>
    public GradientFill? Gradient { get; set; }

    /// <summary>Hintergrund von Leisten (LP, MP, Erfahrung, Limitrausch, Kreis); null = erbt.</summary>
    public GradientFill? TrackGradient { get; set; }

    /// <summary>Füllung von Leisten; Farben können die eigene Leistenfarbe sein (<see cref="Gradient.Self"/>); null = erbt.</summary>
    public GradientFill? FillGradient { get; set; }

    [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool IsEmpty => (Overrides == null || Overrides.Count == 0) && Gradient == null && TrackGradient == null && FillGradient == null;

    public bool Has(string slot) => Overrides != null && Overrides.TryGetValue(slot, out var a) && a is { Length: 4 };

    public bool TryGet(string slot, out Vector4 c)
    {
        if (Overrides != null && Overrides.TryGetValue(slot, out var a) && a is { Length: 4 })
        {
            c = new Vector4(a[0], a[1], a[2], a[3]);
            return true;
        }

        c = default;
        return false;
    }

    public void Set(string slot, Vector4 c) => (Overrides ??= new())[slot] = new[] { c.X, c.Y, c.Z, c.W };

    public void Clear(string slot) => Overrides?.Remove(slot);

    public void Reset()
    {
        Overrides = new Dictionary<string, float[]>();
        Gradient = null;
        TrackGradient = null;
        FillGradient = null;
    }
}

/// <summary>
/// Farbebenen über der gemeinsamen Palette: Palette → Bereich (Reiter HUD / Fenster) → Komponente → Teil-Element.
/// Beim Zeichnen legt eine Komponente ihre Ebenen auf einen Stapel (<see cref="Enter"/>); <see cref="ColorPalette.Get"/>,
/// <see cref="Theme.P"/> und <see cref="Theme.Accent"/> lesen dann die unterste gesetzte Ebene. Die Bereichs-Ebenen liegen
/// (wie die Palette) in pluginConfigs\SharedUi\colorscopes.json und gelten für Simplify und Immersify; Komponenten- und
/// Teil-Ebenen speichert das jeweilige Plugin.
/// </summary>
public static class ColorScopes
{
    public const string Hud = "hud";
    public const string Windows = "windows";

    /// <summary>Ebene „Alle Reiter“: nur die Fläche (Vollfarbe/Verlauf), die Farben stehen in der Palette.</summary>
    public const string All = "all";

    /// <summary>Plätze, die eine Ebene überschreiben kann (Palette ohne „Layout-Editor“).</summary>
    public static IEnumerable<ColorSlot> Slots => ColorPalette.Slots.Where(s => s.Id != ColorPalette.Editor);

    public static readonly string[] BaseSlots =
        { ColorPalette.Accent, ColorPalette.Window, ColorPalette.Surface, ColorPalette.Border, ColorPalette.Text, ColorPalette.TextDim };

    public static string AreaLabel(string area) => area == Windows ? "Fenster" : "HUD";

    // ------------------------------------------------------------------ Datei (Bereiche)

    private const string ChangedChannel = "SharedUi.ColorScopes.v1.Changed";
    private static IDalamudPluginInterface? pi;
    private static ICallGateProvider<string, object>? changedP;
    private static ICallGateSubscriber<string, object>? changedS;
    private static string plugin = "";
    private static Dictionary<string, ScopeColors> areas = new();
    private static bool dirty;
    private static DateTime dirtySince;
    private static int revision;

    public static int Revision => revision;

    private static string? File => ColorPalette.Folder is { } f ? Path.Combine(f, "colorscopes.json") : null;

    /// <summary>Einmal beim Start (macht <see cref="ColorPalette.Init"/>).</summary>
    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName)
    {
        if (pi != null) return;
        pi = pluginInterface;
        plugin = pluginName;
        Load();
        try
        {
            changedP = pluginInterface.GetIpcProvider<string, object>(ChangedChannel);
            changedS = pluginInterface.GetIpcSubscriber<string, object>(ChangedChannel);
            changedS.Subscribe(OnChanged);
        }
        catch (Exception)
        {
            // ohne IPC: nur beim Start einlesen
        }

        pluginInterface.UiBuilder.Draw += Tick;
    }

    public static void Dispose()
    {
        if (pi == null) return;
        Flush();
        pi.UiBuilder.Draw -= Tick;
        try { changedS?.Unsubscribe(OnChanged); }
        catch (Exception) { /* ignorieren */ }
        pi = null;
    }

    private static void OnChanged(string from)
    {
        if (from == plugin) return;
        Load();
        revision++;
    }

    private static void Tick()
    {
        if (dirty && (DateTime.UtcNow - dirtySince).TotalMilliseconds > 250) Flush();
        // Sicherheitsnetz: ein nicht abgebauter Stapel darf nicht in andere Fenster durchsickern
        stack.Clear();
    }

    private static void Flush()
    {
        if (!dirty) return;
        dirty = false;
        Write();
        try { changedP?.SendMessage(plugin); }
        catch (Exception) { /* ignorieren */ }
    }

    /// <summary>Eine Bereichs-Ebene wurde geändert: speichern (verzögert) und anderen Plugins melden.</summary>
    public static void TouchArea()
    {
        revision++;
        dirty = true;
        dirtySince = DateTime.UtcNow;
    }

    /// <summary>Eine Komponenten-/Teil-Ebene wurde geändert (Speichern macht das Plugin).</summary>
    public static void Touch() => revision++;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static void Load()
    {
        try
        {
            var f = File;
            if (f == null || !System.IO.File.Exists(f)) return;
            areas = JsonSerializer.Deserialize<Dictionary<string, ScopeColors>>(System.IO.File.ReadAllText(f), Json) ?? new();
        }
        catch (Exception)
        {
            // unlesbar: bisherige Werte behalten
        }
    }

    private static void Write()
    {
        try
        {
            var f = File;
            if (f == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            var tmp = f + ".tmp";
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(areas, Json));
            System.IO.File.Move(tmp, f, true);
        }
        catch (Exception)
        {
            // nicht schreibbar: gilt nur in dieser Sitzung
        }
    }

    /// <summary>Ebene eines Bereichs („hud“ / „windows“), wird bei Bedarf angelegt.</summary>
    public static ScopeColors Area(string area)
    {
        if (!areas.TryGetValue(area, out var s)) areas[area] = s = new ScopeColors();
        return s;
    }

    // ------------------------------------------------------------------ Stapel beim Zeichnen

    private static readonly List<ScopeColors> stack = new();

    /// <summary>Stapel enthält überhaupt Überschreibungen (sonst gilt die zwischengespeicherte Palette).</summary>
    public static bool Active
    {
        get
        {
            foreach (var s in stack)
                if (s.Overrides is { Count: > 0 })
                    return true;
            return false;
        }
    }

    /// <summary>
    /// Ebenen für das Zeichnen einer Komponente auflegen: Bereich, dann die übergebenen Ebenen (Komponente, Teil; null = keine).
    /// Gibt die Stapeltiefe vorher zurück, für <see cref="Exit"/>.
    /// </summary>
    public static int Enter(string? area, params ScopeColors?[] levels)
    {
        var depth = stack.Count;
        // Unterste Ebene: Fläche für alle Reiter (Farben selbst stehen in der Palette)
        if (areas.TryGetValue(All, out var all) && !all.IsEmpty) stack.Add(all);
        if (area != null && areas.TryGetValue(area, out var a)) stack.Add(a);
        foreach (var l in levels)
            if (l != null)
                stack.Add(l);
        return depth;
    }

    /// <summary>Weitere Ebene (z. B. ein Teil-Element) auflegen; Rückgabe für <see cref="Exit"/>.</summary>
    public static int Push(ScopeColors? level)
    {
        var depth = stack.Count;
        if (level != null) stack.Add(level);
        return depth;
    }

    public static void Exit(int depth)
    {
        if (depth < 0) return;
        if (stack.Count > depth) stack.RemoveRange(depth, stack.Count - depth);
    }

    public static bool TryGet(string slot, out Vector4 c)
    {
        for (var i = stack.Count - 1; i >= 0; i--)
            if (stack[i].TryGet(slot, out c))
                return true;
        c = default;
        return false;
    }

    public static bool Has(string slot) => TryGet(slot, out _);

    /// <summary>Wirksamer Flächenverlauf der aufgelegten Ebenen (null = keiner).</summary>
    public static GradientFill? TrackGradient => Find(s => s.TrackGradient);

    public static GradientFill? FillGradient => Find(s => s.FillGradient);

    private static GradientFill? Find(Func<ScopeColors, GradientFill?> sel)
    {
        for (var i = stack.Count - 1; i >= 0; i--)
            if (sel(stack[i]) is { } g)
                return g.Enabled ? g : null;
        return null;
    }

    public static GradientFill? Gradient
    {
        get
        {
            for (var i = stack.Count - 1; i >= 0; i--)
                if (stack[i].Gradient is { } g)
                    return g.Enabled ? g : null;
            return null;
        }
    }

    // ------------------------------------------------------------------ Auflösen für eine Ebenen-Kette (Einstellungen)

    /// <summary>Farbe eines Platzes für eine Kette (oberste zuerst), ohne den Zeichen-Stapel.</summary>
    public static Vector4 Resolve(string slot, IReadOnlyList<ScopeColors?> chain, int upTo)
    {
        for (var i = Math.Min(upTo, chain.Count - 1); i >= 0; i--)
            if (chain[i] is { } s && s.TryGet(slot, out var c))
                return c;
        return ColorPalette.GetGlobal(slot);
    }

    /// <summary>Von welcher Ebene der Kette ein Platz kommt (-1 = Palette).</summary>
    public static int SourceOf(string slot, IReadOnlyList<ScopeColors?> chain, int upTo)
    {
        for (var i = Math.Min(upTo, chain.Count - 1); i >= 0; i--)
            if (chain[i] is { } s && s.Has(slot))
                return i;
        return -1;
    }

    public static int GradientSourceOf(IReadOnlyList<ScopeColors?> chain, int upTo)
    {
        for (var i = Math.Min(upTo, chain.Count - 1); i >= 0; i--)
            if (chain[i]?.Gradient != null)
                return i;
        return -1;
    }

    // ------------------------------------------------------------------ Einstellungen

    private static readonly Dictionary<string, bool> moreOpen = new();

    /// <summary>
    /// Inhalt eines Akkordeons „Farben“ für die Ebene <paramref name="level"/> der Kette <paramref name="chain"/>
    /// (oberste zuerst, z. B. Bereich, Komponente, Teil; <paramref name="names"/> = Anzeigenamen der Ebenen).
    /// <paramref name="get"/> liefert die Ebene zum Ändern (legt sie bei Bedarf an), <paramref name="changed"/> speichert.
    /// Jede Farbe zeigt, von wo sie erbt; das Undo-Symbol nimmt die Überschreibung zurück. Darunter der Flächenverlauf.
    /// </summary>
    public static bool DrawEditor(string id, IReadOnlyList<ScopeColors?> chain, IReadOnlyList<string> names, int level,
                                  Func<ScopeColors> get, Action changed, bool bars = false)
    {
        var any = false;
        var p = Theme.P;
        var s = Theme.S;
        var h = ImGui.GetFrameHeight();
        ImGui.PushID("cs" + id);

        string From(int src) => src < 0 ? Loc.T("Palette") : Loc.T(names[src]);

        // Kopfzeile: woher erbt diese Ebene
        var parent = level > 0 ? Loc.T(names[level - 1]) : Loc.T("Palette");
        ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(string.Format(Loc.T("Erbt von: {0}. Geänderte Farben gelten hier und für alles darunter, bis eine tiefere Ebene sie wieder ändert."), parent));
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();

        void Row(ColorSlot slot)
        {
            ImGui.PushID(slot.Id);
            var own = chain[level]?.Has(slot.Id) == true;
            var c = Resolve(slot.Id, chain, level);
            if (ImGui.ColorEdit4("##c", ref c, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiColorEditFlags.PickerHueBar))
            {
                get().Set(slot.Id, c);
                changed();
                any = true;
            }

            ImGui.SameLine(0, 8f * s);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.T(slot.Label));
            var right = Widgets.RightEdge;
            if (own)
            {
                ImGui.SameLine(0, 0);
                ImGui.SetCursorScreenPos(new Vector2(right - h, ImGui.GetCursorScreenPos().Y));
                if (Widgets.IconButton("rs", FontAwesomeIcon.Undo, string.Format(Loc.T("Wieder erben von: {0}"), parent)))
                {
                    get().Clear(slot.Id);
                    changed();
                    any = true;
                }
            }
            else
            {
                var txt = Loc.T("erbt") + " · " + From(SourceOf(slot.Id, chain, level));
                var tw = ImGui.CalcTextSize(txt).X;
                ImGui.SameLine(0, 0);
                ImGui.SetCursorScreenPos(new Vector2(MathF.Max(ImGui.GetCursorScreenPos().X + 8f * s, right - tw), ImGui.GetCursorScreenPos().Y));
                ImGui.PushStyleColor(ImGuiCol.Text, p.TextDim);
                ImGui.TextUnformatted(txt);
                ImGui.PopStyleColor();
            }

            ImGui.PopID();
        }

        foreach (var slot in Slots.Where(x => BaseSlots.Contains(x.Id))) Row(slot);

        moreOpen.TryGetValue(id, out var more);
        var ownMore = Slots.Count(x => !BaseSlots.Contains(x.Id) && chain[level]?.Has(x.Id) == true);
        if (ImGui.Selectable((more ? "- " : "+ ") + Loc.T("Signalfarben") + (ownMore > 0 ? $" ({ownMore})" : "") + "##more", false))
            moreOpen[id] = more = !more;
        if (more)
            foreach (var slot in Slots.Where(x => !BaseSlots.Contains(x.Id)))
                Row(slot);

        // ---- Flächen ----
        ImGui.Dummy(new Vector2(0, 2f * s));
        if (Surface(id + ".s", "Fläche", chain, level, x => x.Gradient, (x, v) => x.Gradient = v, get, changed, false)) any = true;
        if (bars)
        {
            if (Surface(id + ".t", "Leistenhintergrund", chain, level, x => x.TrackGradient, (x, v) => x.TrackGradient = v, get, changed, true)) any = true;
            if (Surface(id + ".f", "Leistenfüllung", chain, level, x => x.FillGradient, (x, v) => x.FillGradient = v, get, changed, true)) any = true;
        }

        ImGui.PopID();
        return any;
    }

    /// <summary>
    /// Eine Fläche einer Ebene: „Wie oben“ (erbt), Vollfarbe oder Verlauf. <paramref name="self"/> = Leiste (Füllung/Hintergrund),
    /// dort können Verlaufsfarben die eigene Leistenfarbe sein.
    /// </summary>
    private static bool Surface(string id, string label, IReadOnlyList<ScopeColors?> chain, int level, Func<ScopeColors, GradientFill?> sel,
                                Action<ScopeColors, GradientFill?> set, Func<ScopeColors> get, Action changed, bool self)
    {
        var any = false;
        ImGui.PushID(id);
        var own = chain[level] is { } cur ? sel(cur) : null;
        GradientFill? aboveG = null;
        for (var i = level - 1; i >= 0 && aboveG == null; i--)
            if (chain[i] is { } c)
                aboveG = sel(c);
        if (aboveG == null && level >= 0 && areas.TryGetValue(All, out var allS) && !ReferenceEquals(chain[0], allS)) aboveG = sel(allS);
        var top = level == 0 && ReferenceEquals(chain[0], areas.GetValueOrDefault(All));
        var mode = own == null ? 0 : own.Enabled ? 2 : 1;
        string[] items;
        if (top)
        {
            items = new[] { Loc.T("Vollfarbe"), Loc.T("Verlauf") };
            mode = Math.Max(0, mode - 1);
        }
        else
            items = new[] { Loc.T("Wie oben") + " (" + (aboveG is { Enabled: true } ? Loc.T("Verlauf") : Loc.T("Vollfarbe")) + ")", Loc.T("Vollfarbe"), Loc.T("Verlauf") };

        if (Widgets.Choice(Loc.T(label), "mode", ref mode, items))
        {
            if (top) mode++;
            var sc = get();
            if (mode == 0 || (top && mode == 1)) set(sc, null);
            else
            {
                var start = sel(sc) ?? aboveG?.Clone() ?? (self ? SharedUi.Gradient.DefaultSelf() : new GradientFill());
                start.Enabled = mode == 2;
                set(sc, start);
            }

            changed();
            any = true;
        }

        if (chain[level] is { } now && sel(now) is { Enabled: true } g && SharedUi.Gradient.DrawSettings(id, g, null, null, null, false, self))
        {
            changed();
            any = true;
        }

        ImGui.PopID();
        return any;
    }

    /// <summary>
    /// Flächen für alle Reiter (Editor-Menü „Farben“ → „Alle Reiter“): Fläche, Leistenhintergrund, Leistenfüllung – Vollfarbe oder Verlauf.
    /// Reiter, Komponenten und Teile erben sie.
    /// </summary>
    public static bool DrawGlobalSurface()
    {
        var sc = Area(All);
        var chain = new ScopeColors?[] { sc };
        var any = false;
        ImGui.PushID("csall");
        if (Surface("s", "Fläche", chain, 0, x => x.Gradient, (x, v) => x.Gradient = v, () => sc, TouchArea, false)) any = true;
        if (Surface("t", "Leistenhintergrund", chain, 0, x => x.TrackGradient, (x, v) => x.TrackGradient = v, () => sc, TouchArea, true)) any = true;
        if (Surface("f", "Leistenfüllung", chain, 0, x => x.FillGradient, (x, v) => x.FillGradient = v, () => sc, TouchArea, true)) any = true;
        ImGui.PopID();
        return any;
    }

    /// <summary>Kurztext für den Gruppenkopf („eigene: 3“, „erbt“).</summary>
    public static string Summary(ScopeColors? s)
    {
        if (s == null || s.IsEmpty) return Loc.T("erbt");
        var n = s.Overrides?.Count ?? 0;
        var parts = new List<string>();
        if (n > 0) parts.Add($"{n} {Loc.T("eigene")}");
        if (s.Gradient != null) parts.Add(s.Gradient.Enabled ? Loc.T("Verlauf") : Loc.T("Vollfarbe"));
        if (s.TrackGradient != null || s.FillGradient != null) parts.Add(Loc.T("Leisten"));
        return string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ Teil-Auswahl

    private static readonly Dictionary<string, int> partSel = new();

    /// <summary>
    /// Chips „Ganze Komponente | Teil 1 | …“ über dem Editor; gibt den gewählten Index zurück (0 = ganze Komponente).
    /// </summary>
    public static int PartPicker(string id, IReadOnlyList<string> partLabels)
    {
        if (partLabels.Count == 0) return 0;
        partSel.TryGetValue(id, out var i);
        var items = new[] { "Ganze Komponente" }.Concat(partLabels).ToArray();
        i = Math.Clamp(i, 0, items.Length - 1);
        if (Widgets.Choice(Loc.T("Gilt für"), "part" + id, ref i, items)) partSel[id] = i;
        return i;
    }
}
