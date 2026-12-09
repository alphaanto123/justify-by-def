using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace Simplify.Hud;

/// <summary>Gespeichertes eigenes Layout (Vorlagen anwenden oder eigene Layouts speichern).</summary>
[Serializable]
public class SavedLayout
{
    public string Name { get; set; } = "";
    public DateTime Saved { get; set; }

    /// <summary>Bildschirmgröße beim Speichern (für andere Auflösungen werden Positionen am nächsten Rand/der Mitte ausgerichtet).</summary>
    public float ViewW { get; set; }
    public float ViewH { get; set; }

    public List<SavedLayoutItem> Items { get; set; } = new();

    /// <summary>Form der Kommandoleisten (kombiniert/klassisch, Inhalt des kombinierten Elements, Ein/Aus der Leisten).</summary>
    public Dictionary<string, string> Settings { get; set; } = new();
    public List<BarConfig> Bars { get; set; } = new();

    /// <summary>Ausgeschaltete Original-Elemente des Spiels.</summary>
    public List<string>? NativeHidden { get; set; }
}

[Serializable]
public class SavedLayoutItem
{
    public string Id { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float W { get; set; }
    public float H { get; set; }
    public float? Scale { get; set; }
    public bool Locked { get; set; }
    public bool? Visible { get; set; }

    /// <summary>Spiel-UI-Elemente: Original / Simplify / Aus und Anheften.</summary>
    public int? Mode { get; set; }
    public Game.DockSettings? Dock { get; set; }
}

/// <summary>
/// Layout-Vorlagen und eigene Layouts (Seite „Allgemein“). Ein Layout umfasst Position, Skalierung, Sperre und Ein/Aus aller
/// Simplify-Elemente (inkl. Karte, Minimap, Kompass, Auftragsliste, Fenster und Original-Elemente des Spiels) sowie die Form der
/// Kommandoleisten. Aussehen (Farben, Texte …) gehört nicht dazu. Vor jedem Anwenden wird der bisherige Stand für „Rückgängig“ gemerkt.
/// </summary>
public static class LayoutPresets
{
    private const string PresetPrefix = "preset:";
    private const string OwnPrefix = "own:";

    private static Configuration Cfg => Plugin.Configuration;
    private static float S => ImGuiHelpers.GlobalScale;

    /// <summary>Einstellungen, die zur Form der Kommandoleisten gehören (in eigenen Layouts gespeichert).</summary>
    private static readonly string[] ShapeProps =
    {
        nameof(Configuration.HotbarsEnabled), nameof(Configuration.HotbarForm), nameof(Configuration.CombinedRows),
        nameof(Configuration.CombinedVitals), nameof(Configuration.CombinedExp), nameof(Configuration.CombinedLimitBreak),
        nameof(Configuration.CombinedGil), nameof(Configuration.CombinedExpTop), nameof(Configuration.CombinedPanel),
        nameof(Configuration.VitalsEnabled), nameof(Configuration.ExpEnabled),
    };

    /// <summary>Elemente, deren Ein/Aus schon über <see cref="ShapeProps"/> bzw. die Leisten gespeichert ist.</summary>
    private static bool ShapeElement(string id) =>
        id is "simplify.combined" or "simplify.vitals" or "simplify.exp" || id.StartsWith("simplify.bar", StringComparison.Ordinal);

    // ------------------------------------------------------------------ Vorlagen

    private enum Side { Top, Bottom, Left, Right }

    /// <summary>
    /// Platz eines Elements in einer Vorlage: am ersten sichtbaren Element aus <see cref="RelTo"/> (Seite, Ausrichtung 0 = Anfang, 1 = Ende),
    /// sonst am Bildschirm: Ankerpunkt (0–1) des Bildschirms, Bezugspunkt (0–1) des Elements, Versatz in px.
    /// </summary>
    private sealed record Place(string Id, Vector2 Anchor, Vector2 Pivot, Vector2 Offset)
    {
        public string[]? RelTo { get; init; }
        public Side Side { get; init; } = Side.Top;
        public float Align { get; init; } = 0.5f;
        public float Gap { get; init; } = 8f;
    }

    private sealed record Preset(string Key, string Name, string Description, Action<Configuration> Setup, Dictionary<string, float> Scales,
                                 List<Place> Places);

    private static readonly string[] BarIds = Enumerable.Range(1, 10).Select(i => $"simplify.bar{i}").ToArray();

    /// <summary>Leisten von unten nach oben gestapelt, darüber Vitalleisten und Fortschrittsbalken.</summary>
    private static IEnumerable<Place> BottomStack(bool combined, float bottom)
    {
        var below = new List<string>();
        if (combined)
        {
            yield return new Place("simplify.combined", new(0.5f, 1f), new(0.5f, 1f), new(0, -bottom));
            below.Add("simplify.combined");
            yield return new Place("simplify.exp", new(0.5f, 1f), new(0.5f, 1f), new(0, -10)) { RelTo = new[] { "simplify.combined" }, Side = Side.Bottom, Gap = 6 };
        }
        else
        {
            yield return new Place("simplify.exp", new(0.5f, 1f), new(0.5f, 1f), new(0, -10));
            below.Add("simplify.exp");
        }

        foreach (var bar in BarIds)
        {
            var rel = Enumerable.Reverse(below).ToArray();
            yield return new Place(bar, new(0.5f, 1f), new(0.5f, 1f), new(0, -bottom)) { RelTo = rel, Gap = 6 };
            below.Add(bar);
        }

        var all = Enumerable.Reverse(below).ToArray();
        yield return new Place("simplify.vitals", new(0.5f, 1f), new(0.5f, 1f), new(0, -bottom)) { RelTo = all, Gap = 10 };
    }

    /// <summary>Gemeinsame Plätze rechts (Minimap, Auftragsliste, Hauptmenü, Gil, Inventar).</summary>
    private static IEnumerable<Place> RightSide()
    {
        yield return new Place("mapify.minimap", new(1, 0), new(1, 0), new(-16, 16));
        yield return new Place("simplify.quests", new(1, 0), new(1, 0), new(-16, 16)) { RelTo = new[] { "mapify.minimap" }, Side = Side.Bottom, Align = 1f, Gap = 12 };
        yield return new Place("simplify.mainmenu", new(1, 1), new(1, 1), new(-16, -12));
        yield return new Place("simplify.money", new(1, 1), new(1, 1), new(-16, -12)) { RelTo = new[] { "simplify.mainmenu" }, Align = 1f, Gap = 6 };
        yield return new Place("simplify.inventory", new(1, 1), new(1, 1), new(-16, -48)) { RelTo = new[] { "simplify.money" }, Side = Side.Left, Gap = 6 };
    }

    private static IEnumerable<Place> ClassicTop()
    {
        yield return new Place("mapify.compass", new(0.5f, 0), new(0.5f, 0), new(0, 8));
        yield return new Place("simplify.target", new(0.5f, 0), new(0.5f, 0), new(0, 16)) { RelTo = new[] { "mapify.compass" }, Side = Side.Bottom, Gap = 10 };
        yield return new Place("simplify.focus", new(0.5f, 0), new(1, 0), new(-220, 16)) { RelTo = new[] { "simplify.target" }, Side = Side.Left, Align = 0f, Gap = 16 };
        yield return new Place("simplify.party", new(0, 0.3f), new(0, 0), new(16, 0));
        yield return new Place("simplify.enemies", new(1, 0.6f), new(1, 0), new(-16, 0));
    }

    private static string[] CastAnchors(bool combined) =>
        new[] { "simplify.vitals" }.Concat(BarIds.Reverse()).Concat(combined ? new[] { "simplify.combined" } : Array.Empty<string>())
                                   .Append("simplify.exp").ToArray();

    private static void UseCombined(Configuration c)
    {
        c.Enabled = true;
        c.HotbarsEnabled = true;
        c.HotbarForm = HotbarForm.Combined;
        c.CombinedVitals = true;
        c.CombinedExp = true;
    }

    private static readonly Preset[] Presets =
    {
        new("classic", "Klassisch",
            "Drei einzelne Kommandoleisten unten in der Mitte, darüber Vitalleisten und Fortschrittsbalken. Ziel oben unter dem Kompass, Gruppe links, Minimap und Aufträge rechts oben.",
            c =>
            {
                c.Enabled = true;
                c.HotbarsEnabled = true;
                c.HotbarForm = HotbarForm.Classic;
                for (var i = 0; i < 3 && i < c.Bars.Count; i++) c.Bars[i].Enabled = true;
                c.VitalsEnabled = true;
                c.ExpEnabled = true;
            },
            new(),
            BottomStack(false, 10).Concat(ClassicTop()).Concat(RightSide())
                                  .Append(new Place("simplify.castbar", new(0.5f, 1), new(0.5f, 1), new(0, -260)) { RelTo = CastAnchors(false), Gap = 24 })
                                  .ToList()),
        new("combined", "Kombiniert (kompakt)",
            "Ein kombiniertes Element mit Leisten, Vitalleisten und Erfahrung unten in der Mitte, sonst wie „Klassisch“.",
            UseCombined,
            new() { ["simplify.combined"] = 1f },
            BottomStack(true, 24).Concat(ClassicTop()).Concat(RightSide())
                                 .Append(new Place("simplify.castbar", new(0.5f, 1), new(0.5f, 1), new(0, -220)) { RelTo = CastAnchors(true), Gap = 24 })
                                 .ToList()),
        new("action", "Zentriert (Action)",
            "Für die Action Cam: alles Wichtige nah an der Bildmitte. Ziel über dem Fadenkreuz, Fortschrittsbalken darunter, Gruppe und Feinde links und rechts der Mitte.",
            UseCombined,
            new() { ["simplify.combined"] = 0.9f },
            BottomStack(true, 48).Concat(RightSide()).Concat(new[]
            {
                new Place("mapify.compass", new(0.5f, 0), new(0.5f, 0), new(0, 8)),
                new Place("simplify.target", new(0.5f, 0.17f), new(0.5f, 0), Vector2.Zero),
                new Place("simplify.focus", new(0.5f, 0.17f), new(1, 0), new(-220, 0)) { RelTo = new[] { "simplify.target" }, Side = Side.Left, Align = 0f, Gap = 16 },
                new Place("simplify.castbar", new(0.5f, 0.62f), new(0.5f, 0), Vector2.Zero),
                new Place("simplify.party", new(0.3f, 0.5f), new(1, 0.5f), Vector2.Zero),
                new Place("simplify.enemies", new(0.7f, 0.5f), new(0, 0.5f), Vector2.Zero),
            }).ToList()),
    };

    // ------------------------------------------------------------------ Speichern

    public static SavedLayout Capture(string name)
    {
        var vp = ImGui.GetMainViewport();
        var cfg = Cfg;
        var l = new SavedLayout { Name = name, Saved = DateTime.Now, ViewW = vp.Size.X, ViewH = vp.Size.Y };
        foreach (var e in LayoutHub.LocalElements.ToList())
        {
            try
            {
                var (pos, size) = e.GetRect();
                if (float.IsNaN(pos.X) || float.IsNaN(pos.Y)) continue;
                if (e.NativeAddon != null && (size.X <= 0 || size.Y <= 0)) continue;
                var it = new SavedLayoutItem
                {
                    Id = e.Id, X = pos.X - vp.Pos.X, Y = pos.Y - vp.Pos.Y, W = size.X, H = size.Y, Locked = e.IsLocked(),
                    Scale = e.Scalable ? e.GetScale!() : null,
                };
                if (Game.GameUi.Find(e.Id) is { } g)
                {
                    it.Mode = (int)g.Settings.Mode;
                    it.Dock = CloneDock(g.Settings.Dock);
                }
                else if (e.NativeAddon == null && e.Area == LayoutHub.DefaultArea && !ShapeElement(e.Id) && e.SetVisible != null &&
                         e.BlockedBy?.Invoke() == null)
                    it.Visible = e.IsVisible();

                l.Items.Add(it);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning($"[Simplify] Layout: {e.Id} nicht gespeichert: {ex.Message}");
            }
        }

        var type = typeof(Configuration);
        foreach (var p in ShapeProps)
            if (type.GetProperty(p)?.GetValue(cfg) is { } v)
                l.Settings[p] = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        l.Bars = cfg.Bars.Select(b => new BarConfig { Enabled = b.Enabled, Columns = b.Columns }).ToList();
        l.NativeHidden = cfg.NativeHidden.ToList();
        return l;
    }

    private static Game.DockSettings CloneDock(Game.DockSettings d) =>
        new() { Host = d.Host, Side = d.Side, Align = d.Align, Gap = d.Gap, MatchSize = d.MatchSize };

    // ------------------------------------------------------------------ Anwenden (über mehrere Bilder, damit neu eingeschaltete Elemente ihre Größe kennen)

    private static SavedLayout? pendingSaved;
    private static Preset? pendingPreset;
    private static int frame = -1;
    private static readonly int[] PlaceFrames = { 3, 8, 20 };

    public static bool Busy => frame >= 0;

    public static bool CanApply => Plugin.ObjectTable.LocalPlayer != null && !Busy;

    private static void Begin(string activeKey)
    {
        // Bisherigen Stand für „Rückgängig“ merken
        Cfg.LayoutUndo = Capture("");
        Cfg.ActiveLayout = activeKey;
        frame = 0;
    }

    public static void ApplyPreset(string key)
    {
        var p = Presets.FirstOrDefault(x => x.Key == key);
        if (p == null || !CanApply) return;
        Begin(PresetPrefix + key);
        pendingPreset = p;
        pendingSaved = null;
    }

    public static void ApplySaved(SavedLayout l, string? activeKey)
    {
        if (!CanApply) return;
        var copy = l; // Rückgängig überschreibt Cfg.LayoutUndo, die Kopie bleibt gültig
        Begin(activeKey ?? "");
        pendingSaved = copy;
        pendingPreset = null;
    }

    /// <summary>Jedes Bild vor dem Zeichnen (Plugin.DrawUi).</summary>
    public static void Tick()
    {
        if (frame < 0) return;
        try
        {
            if (frame == 0)
            {
                if (pendingSaved != null) ApplyShape(pendingSaved);
                else if (pendingPreset != null) ApplyShape(pendingPreset);
                Cfg.Save();
            }
            else if (Array.IndexOf(PlaceFrames, frame) is var i and >= 0)
            {
                var final = i == PlaceFrames.Length - 1;
                if (pendingSaved != null) PlaceSaved(pendingSaved, final);
                else if (pendingPreset != null) PlacePreset(pendingPreset, final);
                if (final)
                {
                    Cfg.Save();
                    frame = -1;
                    pendingSaved = null;
                    pendingPreset = null;
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[Simplify] Layout anwenden fehlgeschlagen");
            frame = -1;
            pendingSaved = null;
            pendingPreset = null;
            return;
        }

        frame++;
    }

    private static void ApplyShape(SavedLayout l)
    {
        var cfg = Cfg;
        var type = typeof(Configuration);
        foreach (var (name, text) in l.Settings)
        {
            var p = type.GetProperty(name);
            if (p == null || !p.CanWrite || Array.IndexOf(ShapeProps, name) < 0) continue;
            try
            {
                var t = p.PropertyType;
                object v = t.IsEnum ? Enum.Parse(t, text) : Convert.ChangeType(text, t, CultureInfo.InvariantCulture);
                p.SetValue(cfg, v);
            }
            catch (Exception)
            {
                // unbekannter Wert: auslassen
            }
        }

        for (var i = 0; i < l.Bars.Count && i < cfg.Bars.Count; i++)
        {
            cfg.Bars[i].Enabled = l.Bars[i].Enabled;
            cfg.Bars[i].Columns = l.Bars[i].Columns;
        }

        if (l.NativeHidden != null) cfg.NativeHidden = l.NativeHidden.ToList();
        if (l.Items.Count > 0) cfg.Enabled = true;

        foreach (var it in l.Items)
        {
            var e = LayoutHub.LocalElement(it.Id);
            if (e == null) continue;
            if (Game.GameUi.Find(it.Id) is { } g)
            {
                if (it.Mode is { } m && Enum.IsDefined(typeof(Game.ElementMode), m)) g.Settings.Mode = (Game.ElementMode)m;
                if (it.Dock != null) g.Settings.Dock = CloneDock(it.Dock);
            }
            else if (it.Visible is { } v && e.SetVisible != null && e.BlockedBy?.Invoke() == null && e.IsVisible() != v)
                e.SetVisible(v);

            if (it.Scale is { } s && e.Scalable) e.SetScale!(Math.Clamp(s, e.MinScale, e.MaxScale), true);
        }
    }

    private static void ApplyShape(Preset p)
    {
        p.Setup(Cfg);
        foreach (var (id, s) in p.Scales)
            if (LayoutHub.LocalElement(id) is { Scalable: true } e)
                e.SetScale!(Math.Clamp(s, e.MinScale, e.MaxScale), true);
    }

    /// <summary>Position aus einer anderen Bildschirmgröße übertragen: Abstand zum nächsten Rand bzw. zur Mitte bleibt gleich.</summary>
    private static float MapAxis(float p, float size, float oldView, float newView)
    {
        if (oldView <= 0 || MathF.Abs(oldView - newView) < 1f) return p;
        var c = p + size / 2f;
        if (c < oldView / 3f) return p;
        if (c > oldView * 2f / 3f) return newView - (oldView - p);
        return p + (newView - oldView) / 2f;
    }

    private static Vector2 ClampToView(Vector2 pos, Vector2 size, Vector2 vpPos, Vector2 vpSize) =>
        new(Math.Clamp(pos.X, vpPos.X, MathF.Max(vpPos.X, vpPos.X + vpSize.X - size.X)),
            Math.Clamp(pos.Y, vpPos.Y, MathF.Max(vpPos.Y, vpPos.Y + vpSize.Y - size.Y)));

    private static void PlaceSaved(SavedLayout l, bool final)
    {
        var vp = ImGui.GetMainViewport();
        foreach (var it in l.Items)
        {
            var e = LayoutHub.LocalElement(it.Id);
            if (e == null) continue;
            var size = new Vector2(it.W, it.H);
            var pos = vp.Pos + new Vector2(MapAxis(it.X, it.W, l.ViewW, vp.Size.X), MapAxis(it.Y, it.H, l.ViewH, vp.Size.Y));
            pos = ClampToView(pos, size, vp.Pos, vp.Size);
            pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
            // Original-Elemente nur einmal setzen (jede Änderung schreibt ins HUD-Layout des Spiels)
            if (e.NativeAddon == null || final) e.Move(pos, final);
            if (final && e.IsLocked() != it.Locked) e.SetLocked(it.Locked);
        }
    }

    private static bool Shown(LayoutElement e)
    {
        try
        {
            return e.IsVisible() && e.BlockedBy?.Invoke() == null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void PlacePreset(Preset p, bool final)
    {
        var vp = ImGui.GetMainViewport();
        var placed = new Dictionary<string, (Vector2 Pos, Vector2 Size)>();
        foreach (var pl in p.Places)
        {
            var e = LayoutHub.LocalElement(pl.Id);
            if (e == null || !Shown(e)) continue;
            var size = e.GetRect().Size;
            Vector2? pos = null;
            if (pl.RelTo != null)
            {
                foreach (var rid in pl.RelTo)
                {
                    (Vector2 Pos, Vector2 Size) host;
                    if (placed.TryGetValue(rid, out var h)) host = h;
                    else if (LayoutHub.LocalElement(rid) is { } re && Shown(re)) host = re.GetRect();
                    else continue;
                    var gap = pl.Gap * S;
                    pos = pl.Side switch
                    {
                        Side.Top => new Vector2(host.Pos.X + (host.Size.X - size.X) * pl.Align, host.Pos.Y - gap - size.Y),
                        Side.Bottom => new Vector2(host.Pos.X + (host.Size.X - size.X) * pl.Align, host.Pos.Y + host.Size.Y + gap),
                        Side.Left => new Vector2(host.Pos.X - gap - size.X, host.Pos.Y + (host.Size.Y - size.Y) * pl.Align),
                        _ => new Vector2(host.Pos.X + host.Size.X + gap, host.Pos.Y + (host.Size.Y - size.Y) * pl.Align),
                    };
                    break;
                }
            }

            var at = pos ?? vp.Pos + pl.Anchor * vp.Size - pl.Pivot * size + pl.Offset * S;
            at = ClampToView(at, size, vp.Pos, vp.Size);
            at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
            e.Move(at, final);
            // tatsächliche Lage (angeheftete Elemente bleiben an ihrem Gastgeber)
            placed[pl.Id] = e.GetRect();
        }
    }

    // ------------------------------------------------------------------ Einstellungen (Seite „Allgemein“)

    private static string selected = "";
    private static string newName = "";
    private static double deleteArmed = -1;

    private static string NameOf(string key)
    {
        if (key.StartsWith(PresetPrefix, StringComparison.Ordinal))
        {
            var p = Presets.FirstOrDefault(x => PresetPrefix + x.Key == key);
            return p != null ? Loc.T("Vorlage") + ": " + Loc.T(p.Name) : "";
        }

        return key.StartsWith(OwnPrefix, StringComparison.Ordinal) ? key[OwnPrefix.Length..] : "";
    }

    private static SavedLayout? Own(string key) =>
        key.StartsWith(OwnPrefix, StringComparison.Ordinal) ? Cfg.SavedLayouts.FirstOrDefault(l => l.Name == key[OwnPrefix.Length..]) : null;

    /// <summary>Felder in der Karte „Layout“ (LayoutHub.DrawSettingsCard), keine eigene Karte.</summary>
    public static bool DrawFields()
    {
        var cfg = Cfg;
        var changed = false;
        ImGui.Dummy(new Vector2(0, 2f * S));

        var keys = Presets.Select(p => PresetPrefix + p.Key).Concat(cfg.SavedLayouts.Select(l => OwnPrefix + l.Name)).ToList();
        if (!keys.Contains(selected)) selected = cfg.ActiveLayout is { } a && keys.Contains(a) ? a : keys[0];
        var labels = keys.Select(NameOf).ToArray();
        var idx = keys.IndexOf(selected);
        if (Widgets.Combo("Layout", ref idx, labels,
                          "Fertige Vorlage oder eigenes Layout. Ein Layout umfasst Position, Größe, Sperre und Ein/Aus der Elemente sowie die Form der Kommandoleisten, nicht ihr Aussehen."))
        {
            selected = keys[idx];
            deleteArmed = -1;
        }

        var own = Own(selected);
        var preset = own == null ? Presets.FirstOrDefault(p => PresetPrefix + p.Key == selected) : null;
        if (preset != null) Widgets.Hint(preset.Description);
        else if (own != null)
            Widgets.Hint(string.Format(Loc.T("Gespeichert am {0}, {1} Elemente."), own.Saved.ToString("g", CultureInfo.CurrentCulture), own.Items.Count));

        var canApply = CanApply;
        ImGui.BeginDisabled(!canApply);
        if (Widgets.AccentButton("  Anwenden  "))
        {
            if (preset != null) ApplyPreset(preset.Key);
            else if (own != null) ApplySaved(own, selected);
            changed = true;
        }

        if (own != null)
        {
            ImGui.SameLine();
            if (SharedUi.Widgets.Button(Loc.T("Mit aktueller Anordnung überschreiben") + "##lpover"))
            {
                var fresh = Capture(own.Name);
                cfg.SavedLayouts[cfg.SavedLayouts.IndexOf(own)] = fresh;
                cfg.ActiveLayout = selected;
                changed = true;
            }
        }

        ImGui.EndDisabled();

        if (own != null)
        {
            ImGui.SameLine();
            var armed = deleteArmed > 0 && ImGui.GetTime() - deleteArmed < 4;
            ImGui.PushStyleColor(ImGuiCol.Text, armed ? new Vector4(1f, 0.45f, 0.45f, 1f) : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
            if (SharedUi.Widgets.Button((armed ? Loc.T("Wirklich löschen?") : Loc.T("Löschen")) + "##lpdel"))
            {
                if (armed)
                {
                    cfg.SavedLayouts.Remove(own);
                    if (cfg.ActiveLayout == selected) cfg.ActiveLayout = null;
                    selected = "";
                    deleteArmed = -1;
                    changed = true;
                }
                else
                    deleteArmed = ImGui.GetTime();
            }

            ImGui.PopStyleColor();
        }

        if (cfg.LayoutUndo != null)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!canApply);
            if (SharedUi.Widgets.Button(Loc.T("Rückgängig") + "##lpundo"))
            {
                ApplySaved(cfg.LayoutUndo, null);
                changed = true;
            }

            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                Widgets.Tooltip("Stellt die Anordnung von vor dem letzten Anwenden wieder her.");
        }

        if (!canApply && !Busy) Widgets.Hint("Anwenden und Speichern geht nur, wenn du mit einem Charakter eingeloggt bist.");
        if (cfg.ActiveLayout is { } act && NameOf(act) is { Length: > 0 } actName)
            Widgets.Hint(Loc.T("Zuletzt angewendet:") + " " + actName);

        ImGui.Dummy(new Vector2(0, 4f * S));
        Widgets.Row("Neues Layout", "Speichert die aktuelle Anordnung unter diesem Namen. Gibt es den Namen schon, wird das Layout überschrieben.");
        ImGui.SetNextItemWidth(MathF.Min(ImGui.GetContentRegionAvail().X - 130f * S, 220f * S));
        SharedUi.Widgets.InputHint("##lpname", Loc.T("Name"), ref newName, 48);
        ImGui.SameLine();
        var name = newName.Trim();
        ImGui.BeginDisabled(name.Length == 0 || !canApply);
        var exists = cfg.SavedLayouts.FindIndex(l => l.Name == name);
        if (SharedUi.Widgets.Button((exists >= 0 ? Loc.T("Überschreiben") : Loc.T("Speichern")) + "##lpsave"))
        {
            var l = Capture(name);
            if (exists >= 0) cfg.SavedLayouts[exists] = l;
            else cfg.SavedLayouts.Add(l);
            selected = OwnPrefix + name;
            cfg.ActiveLayout = selected;
            newName = "";
            changed = true;
        }

        ImGui.EndDisabled();

        if (own != null && name.Length > 0 && exists < 0)
        {
            ImGui.SameLine();
            if (SharedUi.Widgets.Button(Loc.T("Umbenennen") + "##lpren"))
            {
                var wasActive = cfg.ActiveLayout == selected;
                own.Name = name;
                selected = OwnPrefix + name;
                if (wasActive) cfg.ActiveLayout = selected;
                newName = "";
                changed = true;
            }

            if (ImGui.IsItemHovered()) Widgets.Tooltip("Gibt dem gewählten Layout den eingegebenen Namen.");
        }

        return changed;
    }

    /// <summary>„/simplify layout &lt;Name&gt;“: Vorlage oder eigenes Layout anwenden. Gibt false zurück, wenn es den Namen nicht gibt.</summary>
    public static bool ApplyByName(string name)
    {
        name = name.Trim();
        var own = Cfg.SavedLayouts.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (own != null)
        {
            ApplySaved(own, OwnPrefix + own.Name);
            return true;
        }

        var p = Presets.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(Loc.T(x.Name), name, StringComparison.OrdinalIgnoreCase));
        if (p == null) return false;
        ApplyPreset(p.Key);
        return true;
    }
}
