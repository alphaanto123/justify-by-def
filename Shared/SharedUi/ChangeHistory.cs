using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;

namespace SharedUi;

/// <summary>
/// Änderungsverlauf der Einstellungen eines Plugins (erweiterte Option). Vergleicht die Konfiguration
/// regelmäßig mit dem letzten Stand und merkt sich je Änderung alte und neue Werte. Einzelne Änderungen
/// lassen sich rückgängig machen, oder alles nach einem Eintrag („auf diesen Stand zurück“).
/// Gespeichert in &lt;Plugin-Konfigordner&gt;/history.json, die Schalter in historyprefs.json.
/// </summary>
public static class ChangeHistory
{
    public const int MaxEntries = 200;
    private const double MergeSeconds = 3.0;
    private const double ObserveInterval = 0.5;

    public sealed class Change
    {
        public string Property { get; set; } = "";
        public string Old { get; set; } = "";
        public string New { get; set; } = "";
    }

    public sealed class Entry
    {
        public DateTime Time { get; set; }
        public string Page { get; set; } = "";
        public List<Change> Changes { get; set; } = new();
    }

    private sealed class Prefs
    {
        public bool AdvancedOptions { get; set; }
        public bool HistoryEnabled { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private static readonly JsonSerializerOptions FileJson = new() { WriteIndented = false };

    private static IDalamudPluginInterface? pi;
    private static Func<object>? getConfig;
    private static Action? save;
    private static Func<string, string?>? pageOf;
    private static Dictionary<string, string>? snapshot;
    private static List<Entry> entries = new();
    private static Prefs prefs = new();
    private static double nextObserve;
    private static PropertyInfo[] props = Array.Empty<PropertyInfo>();

    /// <summary>Eigenschaften, die nicht verfolgt werden (z. B. Version).</summary>
    public static readonly HashSet<string> Ignore = new(StringComparer.Ordinal) { "Version" };

    /// <summary>Lesbare Namen für Eigenschaften (deutsch, über Loc übersetzt). Fehlt einer, wird der Code-Name zerlegt.</summary>
    public static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal);

    public static bool AdvancedOptions => prefs.AdvancedOptions;

    /// <summary>Verlauf aktiv (nur mit erweiterten Optionen).</summary>
    public static bool Enabled => prefs.AdvancedOptions && prefs.HistoryEnabled;

    public static IReadOnlyList<Entry> Entries => entries;

    /// <summary>
    /// Einmal beim Start aufrufen. <paramref name="config"/> liefert die Konfiguration, <paramref name="saveConfig"/>
    /// speichert sie, <paramref name="page"/> ordnet eine Eigenschaft einer Seite zu (für die Anzeige).
    /// </summary>
    public static void Init(IDalamudPluginInterface pluginInterface, Func<object> config, Action saveConfig, Func<string, string?>? page = null)
    {
        if (pi != null) return;
        pi = pluginInterface;
        getConfig = config;
        save = saveConfig;
        pageOf = page;
        props = config().GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && !Ignore.Contains(p.Name))
                        .ToArray();
        try { SharedConfig.Dir(pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName); }
        catch (Exception) { /* Ordner nicht ermittelbar */ }
        prefs = Load<Prefs>("historyprefs.json") ?? new Prefs();
        entries = Load<List<Entry>>("history.json") ?? new List<Entry>();
        snapshot = Snapshot();
        pi.UiBuilder.Draw += Observe;
    }

    public static void Dispose()
    {
        if (pi == null) return;
        Observe(force: true);
        pi.UiBuilder.Draw -= Observe;
        pi = null;
    }

    // ------------------------------------------------------------------ Beobachten

    private static void Observe() => Observe(false);

    private static void Observe(bool force)
    {
        if (getConfig == null) return;
        var now = ImGui.GetTime();
        if (!force && now < nextObserve) return;
        nextObserve = now + ObserveInterval;

        var current = Snapshot();
        if (snapshot == null || !Enabled)
        {
            snapshot = current;
            return;
        }

        var changes = new List<Change>();
        foreach (var (name, value) in current)
            if (snapshot.TryGetValue(name, out var old) && old != value)
                changes.Add(new Change { Property = name, Old = old, New = value });
        snapshot = current;
        if (changes.Count == 0) return;

        var last = entries.Count > 0 ? entries[^1] : null;
        var sameProps = last != null && last.Changes.Select(c => c.Property).OrderBy(x => x)
                                           .SequenceEqual(changes.Select(c => c.Property).OrderBy(x => x));
        if (sameProps && (DateTime.Now - last!.Time).TotalSeconds < MergeSeconds)
        {
            // z. B. Schieberegler: eine Änderung statt vieler
            foreach (var c in changes) last.Changes.First(x => x.Property == c.Property).New = c.New;
            last.Time = DateTime.Now;
            last.Changes.RemoveAll(c => c.Old == c.New);
            if (last.Changes.Count == 0) entries.RemoveAt(entries.Count - 1);
        }
        else
        {
            var pages = changes.Select(c => pageOf?.Invoke(c.Property) ?? "").Where(x => x.Length > 0).Distinct().ToList();
            entries.Add(new Entry { Time = DateTime.Now, Page = string.Join(", ", pages), Changes = changes });
            if (entries.Count > MaxEntries) entries.RemoveRange(0, entries.Count - MaxEntries);
        }

        Store("history.json", entries);
    }

    private static Dictionary<string, string> Snapshot()
    {
        var cfg = getConfig!();
        var d = new Dictionary<string, string>(props.Length, StringComparer.Ordinal);
        foreach (var p in props)
        {
            try { d[p.Name] = JsonSerializer.Serialize(p.GetValue(cfg), p.PropertyType, Json); }
            catch (Exception) { /* nicht serialisierbar: nicht verfolgen */ }
        }

        return d;
    }

    // ------------------------------------------------------------------ Rückgängig

    /// <summary>Macht die Änderungen eines Eintrags rückgängig (setzt die alten Werte).</summary>
    public static void Revert(Entry e) => Apply(new[] { e });

    /// <summary>Stellt den Stand direkt nach <paramref name="e"/> wieder her (macht alle späteren rückgängig).</summary>
    public static void RevertAfter(Entry e)
    {
        var i = entries.IndexOf(e);
        if (i < 0) return;
        Apply(entries.Skip(i + 1).Reverse());
    }

    private static void Apply(IEnumerable<Entry> list)
    {
        if (getConfig == null) return;
        var cfg = getConfig();
        foreach (var e in list)
        {
            foreach (var c in e.Changes)
            {
                var p = props.FirstOrDefault(x => x.Name == c.Property);
                if (p == null) continue;
                try { p.SetValue(cfg, JsonSerializer.Deserialize(c.Old, p.PropertyType, Json)); }
                catch (Exception) { /* Wert passt nicht mehr (z. B. nach Update) */ }
            }
        }

        save?.Invoke();
        Observe(force: true); // Rücknahme erscheint selbst als Eintrag und ist damit wieder umkehrbar
    }

    public static void Clear()
    {
        entries.Clear();
        Store("history.json", entries);
    }

    // ------------------------------------------------------------------ Anzeige

    /// <summary>Abschnitt „Erweitert“ für die Allgemein-Seite (Schalter für erweiterte Optionen und Verlauf).</summary>
    public static bool DrawAdvancedCard()
    {
        Widgets.Section("Erweitert");
        Widgets.BeginCard();
        var adv = prefs.AdvancedOptions;
        var changed = false;
        if (Widgets.Toggle("Erweiterte Optionen", ref adv, "Blendet zusätzliche Funktionen für Fortgeschrittene ein, z. B. den Änderungsverlauf."))
        {
            prefs.AdvancedOptions = adv;
            changed = true;
        }

        if (prefs.AdvancedOptions)
        {
            var h = prefs.HistoryEnabled;
            if (Widgets.Toggle("Änderungsverlauf", ref h,
                               "Merkt sich jede Änderung der Einstellungen (bis zu 200) mit altem und neuem Wert. Auf der Seite „Verlauf“ lassen sich einzelne Änderungen rückgängig machen oder ein früherer Stand wiederherstellen."))
            {
                prefs.HistoryEnabled = h;
                snapshot = Snapshot();
                changed = true;
            }
        }

        Widgets.EndCard();
        if (changed) Store("historyprefs.json", prefs);
        return false; // eigene Datei, nicht die Plugin-Konfiguration
    }

    /// <summary>Inhalt der Seite „Verlauf“.</summary>
    public static void DrawPage()
    {
        var S = ImGuiHelpers.GlobalScale;
        Widgets.Section("Änderungsverlauf",
                        "Neueste Änderung oben. „Rückgängig“ setzt nur diese Änderung zurück, „Stand wiederherstellen“ macht alles danach rückgängig. Jede Rücknahme erscheint selbst wieder im Verlauf.");
        if (entries.Count == 0)
        {
            Widgets.Hint("Noch keine Änderungen aufgezeichnet.");
            return;
        }

        if (SharedUi.Widgets.Button(Loc.T("Verlauf leeren") + "##histclear"))
            ImGui.OpenPopup("##histclearconfirm");
        using (var popup = Dalamud.Interface.Utility.Raii.ImRaii.Popup("##histclearconfirm"))
        {
            if (popup.Success)
            {
                ImGui.TextUnformatted(Loc.T("Gesamten Verlauf löschen?"));
                if (Widgets.AccentButton(Loc.T("Löschen") + "##histclearyes")) { Clear(); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (SharedUi.Widgets.Button(Loc.T("Abbrechen") + "##histclearno")) ImGui.CloseCurrentPopup();
            }
        }

        ImGui.Dummy(new Vector2(0, 4f * S));
        Entry? revert = null, revertAfter = null;
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            Widgets.BeginCard();
            ImGui.PushID(i);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
            var when = e.Time.Date == DateTime.Today ? e.Time.ToString("HH:mm:ss", Loc.Culture) : e.Time.ToString("dd.MM. HH:mm", Loc.Culture);
            ImGui.TextUnformatted(when + (e.Page.Length > 0 ? "  ·  " + string.Join(", ", e.Page.Split(", ").Select(Loc.T)) : ""));
            ImGui.PopStyleColor();

            var bw = 30f * S;
            Widgets.SameLineAtRight(bw * 2f + 6f * S);
            if (Widgets.IconButton("##rev", FontAwesomeIcon.Undo, Loc.T("Rückgängig (nur diese Änderung)"), size: bw)) revert = e;
            ImGui.SameLine(0, 6f * S);
            if (Widgets.IconButton("##revafter", FontAwesomeIcon.History, Loc.T("Stand wiederherstellen (alles danach rückgängig)"), i < entries.Count - 1, size: bw))
                revertAfter = e;

            foreach (var c in e.Changes.Take(8))
            {
                ImGui.TextUnformatted(Label(c.Property));
                ImGui.SameLine(0, 8f * S);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
                ImGui.TextUnformatted(Value(c.Old));
                ImGui.PopStyleColor();
                ImGui.SameLine(0, 6f * S);
                ImGui.TextUnformatted("→");
                ImGui.SameLine(0, 6f * S);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
                ImGui.TextUnformatted(Value(c.New));
                ImGui.PopStyleColor();
            }

            if (e.Changes.Count > 8)
                Widgets.Hint(string.Format(Loc.T("… und {0} weitere"), e.Changes.Count - 8));
            ImGui.PopID();
            Widgets.EndCard();
        }

        if (revert != null) Revert(revert);
        if (revertAfter != null) RevertAfter(revertAfter);
    }

    private static string Label(string prop)
    {
        if (Labels.TryGetValue(prop, out var l)) return Loc.T(l);
        var sb = new StringBuilder();
        for (var i = 0; i < prop.Length; i++)
        {
            if (i > 0 && char.IsUpper(prop[i]) && !char.IsUpper(prop[i - 1])) sb.Append(' ');
            sb.Append(prop[i]);
        }

        return sb.ToString();
    }

    private static string Value(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string s = r.ValueKind switch
            {
                JsonValueKind.True => Loc.T("an"),
                JsonValueKind.False => Loc.T("aus"),
                JsonValueKind.Number => r.GetDouble().ToString("0.##", Loc.Culture),
                JsonValueKind.String => r.GetString() ?? "",
                JsonValueKind.Array => string.Format(Loc.T("{0} Einträge"), r.GetArrayLength()),
                JsonValueKind.Object when r.TryGetProperty("X", out var x) =>
                    "(" + string.Join("; ", r.EnumerateObject().Select(p => p.Value.ValueKind == JsonValueKind.Number
                                                                          ? p.Value.GetDouble().ToString("0.##", Loc.Culture) : p.Value.ToString())) + ")",
                JsonValueKind.Object => string.Format(Loc.T("{0} Einträge"), r.EnumerateObject().Count()),
                _ => json,
            };
            return s.Length > 40 ? s[..39] + "…" : s;
        }
        catch (Exception)
        {
            return json.Length > 40 ? json[..39] + "…" : json;
        }
    }

    // ------------------------------------------------------------------ Dateien

    private static string? PathOf(string file)
    {
        if (pi == null) return null;
        var dir = pi.GetPluginConfigDirectory();
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, file);
    }

    private static T? Load<T>(string file) where T : class
    {
        try
        {
            var path = PathOf(file);
            return path != null && File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), FileJson) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void Store<T>(string file, T value)
    {
        try
        {
            var path = PathOf(file);
            if (path != null) File.WriteAllText(path, JsonSerializer.Serialize(value, FileJson));
        }
        catch (Exception)
        {
            // Verlauf ist optional
        }
    }
}
