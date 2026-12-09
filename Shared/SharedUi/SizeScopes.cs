using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SharedUi;

/// <summary>
/// Größe auf drei Ebenen (gleicher Aufbau wie die Farben in <c>ColorScopes</c>):
/// Bereich („hud“ = alle HUD-Komponenten, „windows“ = alle Fenster) → Komponente (Skalierung im Layout-Editor) → Teil-Element
/// (z. B. „bars“, „vitals“, „exp“, „status“ im kombinierten Element, „header“/„body“ in Fenstern).
/// Die Ebenen werden multipliziert: 100 % heißt „wie die Ebene darüber“.
/// Die Bereichswerte gelten für Simplify und Immersify: pluginConfigs\SharedUi\sizescopes.json + IPC „SharedUi.SizeScopes.v1.Changed“.
/// Komponenten- und Teilwerte liegen in der Konfiguration des Plugins.
/// </summary>
public static class SizeScopes
{
    public const string Hud = "hud";
    public const string Windows = "windows";
    public const float Min = 0.5f;
    public const float Max = 2f;

    /// <summary>Teil „ganze Komponente“ in der Teil-Auswahl.</summary>
    public const string Whole = "";

    private const string ChangedChannel = "SharedUi.SizeScopes.v1.Changed";

    private sealed class FileData
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, float> Areas { get; set; } = new();
    }

    private static IDalamudPluginInterface? pi;
    private static ICallGateProvider<string, object>? changedP;
    private static ICallGateSubscriber<string, object>? changedS;
    private static string? file;
    private static string plugin = "";
    private static FileData data = new();
    private static bool dirty;
    private static DateTime dirtySince;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static float S => ImGuiHelpers.GlobalScale;

    /// <summary>Englische Texte (Schlüssel = deutscher Text).</summary>
    private static readonly Dictionary<string, string> English = new()
    {
        ["Größe"] = "Size",
        ["HUD"] = "HUD",
        ["Fenster"] = "Windows",
        ["Alle HUD-Komponenten"] = "All HUD components",
        ["Alle Fenster"] = "All windows",
        ["Grundgröße aller HUD-Komponenten von Simplify und Immersify. Die Skalierung jeder Komponente gilt zusätzlich (100 % = wie hier)."] = "Base size of all HUD components of Simplify and Immersify. Each component's scale applies on top (100 % = as set here).",
        ["Grundgröße aller Fenster (Inventar, Charakter, Journal, Sammlungen …) von Simplify und Immersify. Die Skalierung jedes Fensters gilt zusätzlich (100 % = wie hier)."] = "Base size of all windows (inventory, character, journal, collections …) of Simplify and Immersify. Each window's scale applies on top (100 % = as set here).",
        ["Setzt die Grundgröße auf 100 %."] = "Sets the base size to 100 %.",
        ["Gilt für Simplify und Immersify. Komponenten, Fenster und ihre Teile lassen sich im Layout-Editor im Akkordeon „Größe“ ihres Panels zusätzlich anpassen."] = "Applies to Simplify and Immersify. Components, windows and their parts can be adjusted further in the layout editor under “Size” in their panel.",
        ["Erbt von:"] = "Inherits from:",
        ["gilt:"] = "in effect:",
        ["Ganze Komponente"] = "Whole component",
        ["Größe des Teils"] = "Size of the part",
        ["Relativ zur Komponente: 100 % = so groß wie der Rest der Komponente."] = "Relative to the component: 100 % = as large as the rest of the component.",
        ["Angepasst:"] = "Adjusted:",
        ["{0} Teile angepasst"] = "{0} parts adjusted",
        ["Leisten"] = "Bars",
        ["Vitalleisten"] = "Vitals",
        ["Erfahrung"] = "Experience",
        ["Statuseffekte"] = "Status effects",
        ["Kopfzeile"] = "Header",
        ["Inhalt"] = "Content",
        ["Grundgröße aller Fenster. Jedes Fenster und seine Teile (Kopfzeile, Inhalt) passt du im Panel unter „Größe“ zusätzlich an."] = "Base size of all windows. Adjust each window and its parts (header, content) further in its panel under “Size”.",
        ["Grundgröße aller HUD-Komponenten. Jede Komponente und ihre Teile passt du im Panel unter „Größe“ zusätzlich an."] = "Base size of all HUD components. Adjust each component and its parts further in its panel under “Size”.",
    };

    /// <summary>Einmal beim Start (macht <see cref="Layout.LayoutHub.Init"/>).</summary>
    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName)
    {
        if (pi != null) return;
        pi = pluginInterface;
        plugin = pluginName;
        try
        {
            var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
            file = Path.Combine(SharedConfig.Dir(root), "sizescopes.json");
        }
        catch (Exception)
        {
            file = null;
        }

        Load();
        Loc.Add(English);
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

    // ------------------------------------------------------------------ Werte

    /// <summary>Faktor eines Bereichs (1 = 100 %).</summary>
    public static float Area(string key) => data.Areas.TryGetValue(key, out var v) ? Math.Clamp(v, Min, Max) : 1f;

    /// <summary>Bereich eines Layout-Elements: „hud“ für den HUD-Bereich des Layout-Editors, sonst „windows“.</summary>
    public static string KeyOf(string layoutArea) => layoutArea == Layout.LayoutHub.DefaultArea ? Hud : Windows;

    public static string AreaLabel(string key) => key == Hud ? "HUD" : "Fenster";

    public static void SetArea(string key, float value)
    {
        value = Math.Clamp(value, Min, Max);
        if (MathF.Abs(value - 1f) < 0.005f) data.Areas.Remove(key);
        else data.Areas[key] = value;
        dirty = true;
        dirtySince = DateTime.UtcNow;
    }

    /// <summary>Faktor eines Teil-Elements aus der Tabelle der Komponente (fehlt = 1).</summary>
    public static float Part(IReadOnlyDictionary<string, float>? parts, string part) =>
        parts != null && parts.TryGetValue(part, out var v) ? Math.Clamp(v, Min, Max) : 1f;

    public static void SetPart(Dictionary<string, float> parts, string part, float value)
    {
        value = Math.Clamp(value, Min, Max);
        if (MathF.Abs(value - 1f) < 0.005f) parts.Remove(part);
        else parts[part] = value;
    }

    public static string Percent(float f) => $"{MathF.Round(f * 100f):0} %";

    // ------------------------------------------------------------------ Bedienelemente

    /// <summary>Regler für einen Bereich („HUD“ / „Fenster“) in Prozent.</summary>
    public static bool DrawAreaSlider(string key, string? tooltip = null)
    {
        var v = Area(key);
        if (!Widgets.SliderPercent(key == Hud ? "Alle HUD-Komponenten" : "Alle Fenster", ref v, Min, Max,
                                   tooltip ?? (key == Hud
                                       ? "Grundgröße aller HUD-Komponenten von Simplify und Immersify. Die Skalierung jeder Komponente gilt zusätzlich (100 % = wie hier)."
                                       : "Grundgröße aller Fenster (Inventar, Charakter, Journal, Sammlungen …) von Simplify und Immersify. Die Skalierung jedes Fensters gilt zusätzlich (100 % = wie hier).")))
            return false;
        SetArea(key, v);
        return true;
    }

    /// <summary>
    /// Akkordeon „Größe“ einer ganzen Seite bzw. eines Bereichs (z. B. Seite „Allgemein“: HUD und Fenster).
    /// Eigenes Zurücksetzen setzt die gezeigten Bereiche auf 100 %.
    /// </summary>
    public static bool DrawAreaGroup(string id, params string[] keys)
    {
        var changed = false;
        var summary = string.Join(" · ", keys.Select(k => Loc.T(AreaLabel(k)) + " " + Percent(Area(k))));
        if (Widgets.BeginCardGroup(id + ".size", FontAwesomeIcon.Expand, "Größe", null, false, () =>
            {
                foreach (var k in keys) SetArea(k, 1f);
            }, summary, "Setzt die Grundgröße auf 100 %."))
        {
            foreach (var k in keys) changed |= DrawAreaSlider(k);
            Widgets.Hint("Gilt für Simplify und Immersify. Komponenten, Fenster und ihre Teile lassen sich im Layout-Editor im Akkordeon „Größe“ ihres Panels zusätzlich anpassen.");
        }

        Widgets.EndCardGroup();
        return changed;
    }

    /// <summary>Kopfzeile im Akkordeon einer Komponente: woher die Grundgröße kommt und was am Ende gilt.</summary>
    public static void InheritLine(string key, float component, float part = 1f, string? partLabel = null)
    {
        var area = Area(key);
        var text = Loc.T("Erbt von:") + " " + Loc.T(AreaLabel(key)) + " " + Percent(area);
        var total = area * component * part;
        text += "  ·  " + Loc.T("gilt:") + " " + Percent(total);
        if (partLabel != null) text += " (" + Loc.T(partLabel) + ")";
        Widgets.Hint(text);
    }

    private static readonly Dictionary<string, string> SelectedPart = new();

    /// <summary>
    /// Teil-Auswahl als Chips („Ganze Komponente | Leisten | …“) mit Regler für den gewählten Teil. Für „Ganze Komponente“ zeichnet
    /// <paramref name="drawWhole"/> die Skalierung der Komponente. Gibt true zurück, wenn sich etwas geändert hat.
    /// </summary>
    public static bool DrawParts(string id, string key, Func<float> component, Func<bool> drawWhole, Dictionary<string, float> parts,
                                 IReadOnlyList<(string Id, string Label)> partList)
    {
        var changed = false;
        if (!SelectedPart.TryGetValue(id, out var sel) || (sel != Whole && partList.All(p => p.Id != sel))) sel = Whole;
        if (partList.Count > 0)
        {
            var items = new[] { "Ganze Komponente" }.Concat(partList.Select(p => p.Label)).ToArray();
            var idx = sel == Whole ? 0 : 1 + partList.ToList().FindIndex(p => p.Id == sel);
            if (Widgets.Segmented(id + ".parts", ref idx, items))
            {
                sel = idx == 0 ? Whole : partList[idx - 1].Id;
                SelectedPart[id] = sel;
            }

            ImGui.Dummy(new Vector2(0, 2f * S));
        }

        if (sel == Whole)
        {
            InheritLine(key, component());
            changed |= drawWhole();
        }
        else
        {
            var label = partList.First(p => p.Id == sel).Label;
            var v = Part(parts, sel);
            InheritLine(key, component(), v, label);
            if (Widgets.SliderPercent("Größe des Teils", ref v, Min, Max,
                                      "Relativ zur Komponente: 100 % = so groß wie der Rest der Komponente."))
            {
                SetPart(parts, sel, v);
                changed = true;
            }
        }

        // Übersicht der geänderten Teile
        var set = partList.Where(p => MathF.Abs(Part(parts, p.Id) - 1f) > 0.005f).ToList();
        if (set.Count > 0)
            Widgets.Hint(Loc.T("Angepasst:") + " " + string.Join(", ", set.Select(p => Loc.T(p.Label) + " " + Percent(Part(parts, p.Id)))));
        return changed;
    }

    /// <summary>Kurzinfo für den Gruppenkopf: Komponente und angepasste Teile.</summary>
    public static string Summary(float component, IReadOnlyDictionary<string, float>? parts)
    {
        var s = Percent(component);
        var n = parts?.Count(kv => MathF.Abs(kv.Value - 1f) > 0.005f) ?? 0;
        return n > 0 ? s + " · " + string.Format(Loc.T("{0} Teile angepasst"), n) : s;
    }

    // ------------------------------------------------------------------ Datei

    private static void OnChanged(string from)
    {
        if (from == plugin) return;
        Load();
    }

    private static void Tick()
    {
        if (dirty && (DateTime.UtcNow - dirtySince).TotalMilliseconds > 250) Flush();
    }

    private static void Flush()
    {
        if (!dirty) return;
        dirty = false;
        Write();
        try { changedP?.SendMessage(plugin); }
        catch (Exception) { /* ignorieren */ }
    }

    private static void Load()
    {
        try
        {
            if (file == null || !File.Exists(file)) return;
            var d = JsonSerializer.Deserialize<FileData>(File.ReadAllText(file), Json);
            if (d == null) return;
            d.Areas ??= new Dictionary<string, float>();
            data = d;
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
            if (file == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Json));
            File.Move(tmp, file, true);
        }
        catch (Exception)
        {
            // nicht schreibbar: gilt nur in dieser Sitzung
        }
    }
}
