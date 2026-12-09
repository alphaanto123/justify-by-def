using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SharedUi;

/// <summary>Benannter Platz der gemeinsamen Farbpalette.</summary>
public sealed record ColorSlot(string Id, string Label);

/// <summary>
/// Gemeinsame Farbpalette von Simplify und Immersify. Liegt in einer Datei neben den Plugin-Konfigurationen
/// (pluginConfigs\SharedUi\palette.json), damit jede Plugin-Kombination – auch ein einzelnes Plugin – dieselben Farben nutzt.
/// Ändert ein Plugin die Palette, schreibt es die Datei und meldet das per IPC („SharedUi.Palette.v1.Changed“); die anderen
/// lesen sie neu ein.
///
/// Grundlage ist ein Schema (Graphit, Mitternacht, Eorzea, Wald), das alle Plätze vorbelegt; einzelne Plätze lassen sich
/// überschreiben. Farboptionen der Plugins speichern einen Palettenplatz (Id) oder eine eigene Farbe, siehe
/// <see cref="Resolve"/> und <see cref="Widgets.ColorSlotRow"/>.
/// </summary>
public static class ColorPalette
{
    public const string Accent = "accent";
    public const string Window = "window";
    public const string Surface = "surface";
    public const string Border = "border";
    public const string Text = "text";
    public const string TextDim = "textdim";
    public const string Positive = "positive";
    public const string Negative = "negative";
    public const string Warning = "warning";
    public const string Info = "info";
    public const string Gold = "gold";
    public const string Msq = "msq";
    public const string Light = "light";
    public const string Editor = "editor";

    /// <summary>Alle Plätze in Anzeigereihenfolge (deutsche Namen, werden über Loc übersetzt).</summary>
    public static readonly ColorSlot[] Slots =
    {
        new(Accent, "Akzent"),
        new(Window, "Hintergrund"),
        new(Surface, "Fläche"),
        new(Border, "Rahmen"),
        new(Text, "Text"),
        new(TextDim, "Text gedimmt"),
        new(Positive, "Positiv"),
        new(Negative, "Negativ"),
        new(Warning, "Warnung"),
        new(Info, "Info"),
        new(Gold, "Gold"),
        new(Msq, "Hauptszenario"),
        new(Light, "Hell"),
        new(Editor, "Layout-Editor"),
    };

    private const string ChangedChannel = "SharedUi.Palette.v1.Changed";

    private static IDalamudPluginInterface? pi;
    private static ICallGateProvider<string, object>? changedP;
    private static ICallGateSubscriber<string, object>? changedS;
    private static string? file;
    private static string plugin = "";
    private static PaletteFile data = new();
    private static bool dirty;
    private static DateTime dirtySince;
    private static int revision;

    /// <summary>Palette geladen (sonst gelten die Schema-Einstellungen des Plugins).</summary>
    public static bool Ready => pi != null;

    /// <summary>Zählt jede Änderung hoch (z. B. um abgeleitete Farben neu zu berechnen).</summary>
    public static int Revision => revision;

    public static UiThemePreset Base => data.Base;

    /// <summary>Gemeinsamer Ordner (pluginConfigs\\SharedUi) für weitere geteilte Dateien, z. B. Verlaufsvorlagen.</summary>
    public static string? Folder => file != null ? Path.GetDirectoryName(file) : null;

    /// <summary>Gespeicherte eigene Themes (Name → Schema + überschriebene Plätze).</summary>
    public static IReadOnlyList<PaletteTheme> Themes => data.Themes;

    /// <summary>
    /// Einmal beim Start (macht <see cref="Layout.LayoutHub.Init"/> automatisch). Gibt es noch keine Palette, wird sie aus dem
    /// bisherigen Schema und der Akzentfarbe dieses Plugins angelegt.
    /// </summary>
    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName, (UiThemePreset Preset, Vector4 Accent) legacy)
    {
        if (pi != null) return;
        pi = pluginInterface;
        plugin = pluginName;
        try
        {
            var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
            file = Path.Combine(SharedConfig.Dir(root), "palette.json");
        }
        catch (Exception)
        {
            file = null;
        }

        if (!Load())
        {
            data = new PaletteFile { Base = legacy.Preset };
            if (legacy.Accent.W > 0) data.Overrides[Accent] = ToArr(legacy.Accent);
            WriteFile();
        }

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
        revision++;
        ColorScopes.Init(pluginInterface, pluginName);
    }

    public static void Dispose()
    {
        if (pi == null) return;
        ColorScopes.Dispose();
        Flush();
        pi.UiBuilder.Draw -= Tick;
        try { changedS?.Unsubscribe(OnChanged); }
        catch (Exception) { /* ignorieren */ }
        pi = null;
    }

    private static void OnChanged(string from)
    {
        if (from == plugin) return;
        if (Load()) revision++;
    }

    /// <summary>Verzögertes Speichern, damit Farbwähler beim Ziehen nicht jede Bewegung schreiben.</summary>
    private static void Tick()
    {
        if (dirty && (DateTime.UtcNow - dirtySince).TotalMilliseconds > 250) Flush();
    }

    private static void Flush()
    {
        if (!dirty) return;
        dirty = false;
        WriteFile();
        try { changedP?.SendMessage(plugin); }
        catch (Exception) { /* ignorieren */ }
    }

    private static void Touch()
    {
        revision++;
        if (!dirty) dirtySince = DateTime.UtcNow;
        dirty = true;
        dirtySince = DateTime.UtcNow;
    }

    // ------------------------------------------------------------------ Farben lesen

    /// <summary>Standardfarbe eines Platzes im Schema (ohne Überschreibung).</summary>
    public static Vector4 Default(string slot, UiThemePreset? preset = null)
    {
        var p = Theme.PaletteFor(preset ?? data.Base);
        return slot switch
        {
            Accent => p.DefaultAccent,
            Window => p.WindowBg,
            Surface => p.Surface,
            Border => p.Border,
            Text => p.Text,
            TextDim => p.TextDim,
            Positive => Theme.Rgb(0x6F, 0xD6, 0x9C),
            Negative => Theme.Rgb(0xE8, 0x6A, 0x6A),
            Warning => Theme.Rgb(0xF0, 0xA8, 0x4E),
            Info => Theme.Rgb(0x5C, 0xC8, 0xFF),
            Gold => Theme.Rgb(0xCC, 0xB3, 0x73),
            Msq => Theme.Rgb(0xFF, 0xD6, 0x1A),
            Light => new Vector4(1f, 1f, 1f, 1f),
            Editor => Theme.Contrast(Get(Accent)),
            _ => new Vector4(1f, 0f, 1f, 1f),
        };
    }

    public static bool IsOverridden(string slot) => data.Overrides.ContainsKey(slot);

    /// <summary>Aktuelle Farbe eines Platzes; beim Zeichnen einer Komponente mit deren Farbebenen (<see cref="ColorScopes"/>).</summary>
    public static Vector4 Get(string slot)
        => ColorScopes.TryGet(slot, out var c) ? c : GetGlobal(slot);

    /// <summary>Farbe eines Platzes in der Palette selbst (ohne Farbebenen).</summary>
    public static Vector4 GetGlobal(string slot)
        => data.Overrides.TryGetValue(slot, out var a) && a is { Length: 4 } ? FromArr(a) : Default(slot);

    public static string LabelOf(string slot) => Slots.FirstOrDefault(s => s.Id == slot)?.Label ?? slot;

    /// <summary>
    /// Farbe einer Farboption: Palettenplatz (falls gesetzt und bekannt) mit der Deckkraft der eigenen Farbe, sonst die eigene Farbe.
    /// </summary>
    public static Vector4 Resolve(string? slot, Vector4 custom)
    {
        if (string.IsNullOrEmpty(slot) || Slots.All(s => s.Id != slot)) return custom;
        var c = Get(slot);
        return c with { W = c.W * (custom.W > 0 ? custom.W : 1f) };
    }

    // ------------------------------------------------------------------ Farben ändern

    public static void Set(string slot, Vector4 color)
    {
        data.Overrides[slot] = ToArr(color);
        Touch();
    }

    public static void ResetSlot(string slot)
    {
        if (data.Overrides.Remove(slot)) Touch();
    }

    public static void SetBase(UiThemePreset preset)
    {
        if (data.Base == preset) return;
        data.Base = preset;
        Touch();
    }

    /// <summary>Schema setzen und alle Überschreibungen entfernen.</summary>
    public static void ResetAll(UiThemePreset preset)
    {
        data.Base = preset;
        data.Overrides.Clear();
        Touch();
    }

    public static void SaveTheme(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        data.Themes.RemoveAll(t => string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase));
        data.Themes.Add(new PaletteTheme { Name = name, Base = data.Base, Overrides = new Dictionary<string, float[]>(data.Overrides) });
        Touch();
    }

    public static void ApplyTheme(PaletteTheme theme)
    {
        data.Base = theme.Base;
        data.Overrides = new Dictionary<string, float[]>(theme.Overrides);
        Touch();
    }

    public static void DeleteTheme(PaletteTheme theme)
    {
        if (data.Themes.Remove(theme)) Touch();
    }

    // ------------------------------------------------------------------ Datei

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static bool Load()
    {
        try
        {
            if (file == null || !File.Exists(file)) return false;
            var d = JsonSerializer.Deserialize<PaletteFile>(File.ReadAllText(file), Json);
            if (d == null) return false;
            d.Overrides ??= new Dictionary<string, float[]>();
            d.Themes ??= new List<PaletteTheme>();
            data = d;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void WriteFile()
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
            // nicht schreibbar: Palette gilt nur in dieser Sitzung
        }
    }

    private static float[] ToArr(Vector4 v) => new[] { v.X, v.Y, v.Z, v.W };
    private static Vector4 FromArr(float[] a) => new(a[0], a[1], a[2], a[3]);
}

/// <summary>Inhalt von palette.json.</summary>
public sealed class PaletteFile
{
    public int Version { get; set; } = 1;
    public UiThemePreset Base { get; set; } = UiThemePreset.Graphit;
    public Dictionary<string, float[]> Overrides { get; set; } = new();
    public List<PaletteTheme> Themes { get; set; } = new();
}

/// <summary>Gespeichertes eigenes Theme.</summary>
public sealed class PaletteTheme
{
    public string Name { get; set; } = "";
    public UiThemePreset Base { get; set; } = UiThemePreset.Graphit;
    public Dictionary<string, float[]> Overrides { get; set; } = new();
}
