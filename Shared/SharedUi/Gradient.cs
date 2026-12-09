using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace SharedUi;

/// <summary>Richtung eines Farbverlaufs.</summary>
public enum GradientDirection
{
    /// <summary>Von oben nach unten.</summary>
    Vertical,
    /// <summary>Von links nach rechts.</summary>
    Horizontal,
    /// <summary>Von oben links nach unten rechts.</summary>
    DiagonalDown,
    /// <summary>Von unten links nach oben rechts.</summary>
    DiagonalUp,
    /// <summary>Von der Mitte nach außen.</summary>
    Radial,
}

/// <summary>
/// Farbverlauf einer Fläche (Hintergrund von HUD- und Fensterkomponenten) statt einer Vollfarbe.
/// Beide Farben sind wie alle Farboptionen Palettenplatz oder eigene Farbe (<see cref="ColorPalette.Resolve"/>).
/// Die Deckkraft der Fläche bleibt bei der Komponente; <see cref="EndOpacity"/> blendet zum Ende hin zusätzlich aus.
/// </summary>
[Serializable]
public class GradientFill
{
    public bool Enabled { get; set; }
    public GradientDirection Direction { get; set; } = GradientDirection.Vertical;
    public string? FromSlot { get; set; } = ColorPalette.Surface;
    public Vector4 From { get; set; } = new(0.13f, 0.14f, 0.16f, 1f);
    public string? ToSlot { get; set; } = ColorPalette.Window;
    public Vector4 To { get; set; } = new(0.09f, 0.09f, 0.11f, 1f);
    /// <summary>Deckkraft am Ende (1 = wie am Anfang, 0 = läuft ins Durchsichtige aus).</summary>
    public float EndOpacity { get; set; } = 1f;
    /// <summary>Lage der Mitte des Übergangs (0,5 = gleichmäßig).</summary>
    public float Midpoint { get; set; } = 0.5f;
    /// <summary>Name der zuletzt gewählten Vorlage (nur zur Anzeige; jede Änderung löscht ihn).</summary>
    public string? Preset { get; set; }

    public Vector4 FromColor => Gradient.ColorOf(FromSlot, From, null);
    public Vector4 ToColor => Gradient.ColorOf(ToSlot, To, null);

    public GradientFill Clone() => (GradientFill)MemberwiseClone();

    public void CopyFrom(GradientFill o)
    {
        Direction = o.Direction;
        FromSlot = o.FromSlot;
        From = o.From;
        ToSlot = o.ToSlot;
        To = o.To;
        EndOpacity = o.EndOpacity;
        Midpoint = o.Midpoint;
        Preset = o.Preset;
    }

    /// <summary>Gleiche Werte (ohne Schalter und Vorlagenname)?</summary>
    public bool SameAs(GradientFill o) =>
        Direction == o.Direction && FromSlot == o.FromSlot && ToSlot == o.ToSlot && MathF.Abs(EndOpacity - o.EndOpacity) < 0.005f &&
        MathF.Abs(Midpoint - o.Midpoint) < 0.005f && (FromSlot != null || Widgets.Near(From, o.From)) && (ToSlot != null || Widgets.Near(To, o.To));
}

/// <summary>Gespeicherte eigene Verlaufsvorlage (gilt für Simplify und Immersify).</summary>
public sealed class GradientPreset
{
    public string Name { get; set; } = "";
    public GradientFill Fill { get; set; } = new();
}

/// <summary>
/// Zeichnen von Farbverläufen und Vorlagen. Flächen werden normal gezeichnet und danach umgefärbt
/// (<see cref="Recolor"/>): so funktioniert der Verlauf mit jeder Form (abgerundete Rechtecke, Kreise, zusammengesetzte Flächen),
/// und die Kantenglättung bleibt erhalten.
/// </summary>
public static class Gradient
{
    public static readonly string[] DirectionNames = { "Senkrecht", "Waagerecht", "Diagonal abwärts", "Diagonal aufwärts", "Von der Mitte" };

    private static float S => Theme.S;

    /// <summary>Pseudo-Plätze für Leisten: eigene Leistenfarbe, heller, dunkler.</summary>
    public const string Self = "self";
    public const string SelfLight = "self.light";
    public const string SelfDark = "self.dark";

    public static bool IsSelf(string? slot) => slot is Self or SelfLight or SelfDark;

    /// <summary>Farbe eines Verlaufsendes; <paramref name="self"/> = Farbe der Leiste (für die Pseudo-Plätze).</summary>
    public static Vector4 ColorOf(string? slot, Vector4 custom, Vector4? self)
    {
        if (IsSelf(slot))
        {
            var b = (self ?? Theme.Accent) with { W = 1f };
            return slot switch
            {
                SelfLight => Theme.Mix(b, Vector4.One, 0.35f) with { W = 1f },
                SelfDark => Theme.Mix(b, new Vector4(0, 0, 0, 1), 0.45f) with { W = 1f },
                _ => b,
            };
        }

        return ColorPalette.Resolve(slot, custom with { W = 1f }) with { W = 1f };
    }

    /// <summary>Standard-Verlauf einer Leiste: eigene Farbe hell → dunkel.</summary>
    public static GradientFill DefaultSelf() => new() { FromSlot = SelfLight, ToSlot = SelfDark, Direction = GradientDirection.Vertical };

    // ------------------------------------------------------------------ Zeichnen

    /// <summary>Merkt die Stelle im Eckpunktpuffer vor dem Zeichnen einer Fläche (für <see cref="Recolor"/>).</summary>
    public static int Mark(ImDrawListPtr dl) => dl.VtxBuffer.Size;

    /// <summary>
    /// Färbt alle seit <paramref name="start"/> gezeichneten Eckpunkte mit dem Verlauf über das Rechteck min–max.
    /// Die Deckkraft jedes Eckpunkts (Flächen-Deckkraft, Kantenglättung) bleibt erhalten und wird nur mit
    /// <see cref="GradientFill.EndOpacity"/> zum Ende hin abgeschwächt.
    /// </summary>
    public static unsafe void Recolor(ImDrawListPtr dl, int start, Vector2 min, Vector2 max, GradientFill g, Vector4? self = null)
    {
        var end = dl.VtxBuffer.Size;
        if (end <= start) return;
        var a = ColorOf(g.FromSlot, g.From, self);
        var b = ColorOf(g.ToSlot, g.To, self);
        var size = Vector2.Max(max - min, new Vector2(1f));
        var center = (min + max) / 2f;
        var radius = size.Length() / 2f;
        var mid = Math.Clamp(g.Midpoint, 0.05f, 0.95f);
        var vtx = (ImDrawVert*)dl.VtxBuffer.Data;
        for (var i = start; i < end; i++)
        {
            ref var v = ref vtx[i];
            var rel = (v.Pos - min) / size;
            var t = g.Direction switch
            {
                GradientDirection.Horizontal => rel.X,
                GradientDirection.DiagonalDown => (rel.X + rel.Y) / 2f,
                GradientDirection.DiagonalUp => (rel.X + 1f - rel.Y) / 2f,
                GradientDirection.Radial => Vector2.Distance(v.Pos, center) / radius,
                _ => rel.Y,
            };
            t = Math.Clamp(t, 0f, 1f);
            // Mitte verschieben: t' = 0,5 an der Stelle mid
            t = t < mid ? t / mid * 0.5f : 0.5f + (t - mid) / (1f - mid) * 0.5f;
            var c = Vector4.Lerp(a, b, t);
            var srcA = (v.Col >> 24) & 0xFF;
            var alpha = srcA / 255f * (1f + (g.EndOpacity - 1f) * t);
            v.Col = Theme.U32(c with { W = Math.Clamp(alpha, 0f, 1f) });
        }
    }

    /// <summary>Abgerundetes Rechteck mit Verlauf; <paramref name="opacity"/> = Deckkraft der Fläche.</summary>
    public static void FillRect(ImDrawListPtr dl, Vector2 min, Vector2 max, GradientFill g, float opacity, float rounding = 0f,
                                ImDrawFlags flags = ImDrawFlags.None, Vector4? self = null)
    {
        var m = Mark(dl);
        dl.AddRectFilled(min, max, Theme.U32(new Vector4(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f))), rounding, flags);
        Recolor(dl, m, min, max, g, self);
    }

    /// <summary>Kreis mit Verlauf.</summary>
    public static void FillCircle(ImDrawListPtr dl, Vector2 center, float radius, GradientFill g, float opacity, int segments = 96)
    {
        var m = Mark(dl);
        dl.AddCircleFilled(center, radius, Theme.U32(new Vector4(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f))), segments);
        Recolor(dl, m, center - new Vector2(radius), center + new Vector2(radius), g);
    }

    /// <summary>
    /// Fläche als Verlauf (falls an) oder Vollfarbe. Für Komponenten, die bisher <c>AddRectFilled</c> mit einer Farbe zeichnen.
    /// </summary>
    public static void Rect(ImDrawListPtr dl, Vector2 min, Vector2 max, GradientFill? g, Vector4 solid, float rounding = 0f,
                            ImDrawFlags flags = ImDrawFlags.None, Vector4? self = null)
    {
        if (g is { Enabled: true }) FillRect(dl, min, max, g, solid.W, rounding, flags, self);
        else dl.AddRectFilled(min, max, Theme.U32(solid), rounding, flags);
    }

    /// <summary>
    /// Hintergrund des aktuellen Fensters als Verlauf (am Anfang von Draw aufrufen; die Fensterfläche selbst vorher
    /// durchsichtig setzen, z. B. <c>Theme.Push(…, 0f)</c> bzw. BgAlpha 0). Zeichnet auch den Fensterrand neu.
    /// </summary>
    public static void WindowBackground(GradientFill g, float opacity, float? rounding = null)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var st = ImGui.GetStyle();
        var r = rounding ?? st.WindowRounding;
        dl.PushClipRect(pos, pos + size, false);
        FillRect(dl, pos, pos + size, g, opacity, r);
        if (st.WindowBorderSize > 0f)
            dl.AddRect(pos, pos + size, ImGui.GetColorU32(ImGuiCol.Border), r, ImDrawFlags.None, st.WindowBorderSize);
        dl.PopClipRect();
    }

    // ------------------------------------------------------------------ Vorlagen

    /// <summary>Eingebaute Vorlage: Name, Erzeuger.</summary>
    public sealed record BuiltIn(string Name, Func<GradientFill> Make);

    private static GradientFill Slots(string from, string to, GradientDirection dir, float end = 1f, float mid = 0.5f) =>
        new() { FromSlot = from, ToSlot = to, Direction = dir, EndOpacity = end, Midpoint = mid };

    private static GradientFill Custom(Vector4 from, Vector4 to, GradientDirection dir, float end = 1f, float mid = 0.5f) =>
        new() { FromSlot = null, From = from, ToSlot = null, To = to, Direction = dir, EndOpacity = end, Midpoint = mid };

    /// <summary>
    /// Eingebaute Vorlagen. Die ersten nutzen Palettenplätze (ändern sich mit dem Farbschema),
    /// die übrigen sind feste Stimmungen passend zu den Schemas.
    /// </summary>
    public static readonly BuiltIn[] BuiltIns =
    {
        new("Schema", () => Slots(ColorPalette.Surface, ColorPalette.Window, GradientDirection.Vertical)),
        new("Akzent", () => Slots(ColorPalette.Accent, ColorPalette.Window, GradientDirection.DiagonalDown, 1f, 0.22f)),
        new("Ausblenden", () => Slots(ColorPalette.Window, ColorPalette.Window, GradientDirection.Vertical, 0f, 0.6f)),
        new("Vignette", () => Slots(ColorPalette.Surface, ColorPalette.Window, GradientDirection.Radial, 1f, 0.6f)),
        new("Mitternacht", () => Custom(Theme.Rgb(0x1E, 0x2A, 0x4A), Theme.Rgb(0x0B, 0x0F, 0x1A), GradientDirection.Vertical)),
        new("Dämmerung", () => Custom(Theme.Rgb(0x3A, 0x24, 0x52), Theme.Rgb(0x10, 0x14, 0x24), GradientDirection.DiagonalDown)),
        new("Glut", () => Custom(Theme.Rgb(0x5A, 0x24, 0x16), Theme.Rgb(0x16, 0x12, 0x12), GradientDirection.DiagonalUp)),
        new("Eorzea", () => Custom(Theme.Rgb(0x4A, 0x3A, 0x22), Theme.Rgb(0x14, 0x11, 0x0E), GradientDirection.Vertical)),
        new("Wald", () => Custom(Theme.Rgb(0x1E, 0x40, 0x2E), Theme.Rgb(0x0D, 0x12, 0x10), GradientDirection.Vertical)),
        new("Ozean", () => Custom(Theme.Rgb(0x0E, 0x40, 0x52), Theme.Rgb(0x0A, 0x16, 0x20), GradientDirection.Horizontal)),
    };

    /// <summary>Vorlagen für Leisten (nutzen die eigene Leistenfarbe, damit LP grün und MP blau bleiben).</summary>
    public static readonly BuiltIn[] SelfBuiltIns =
    {
        new("Leuchtend", () => new GradientFill { FromSlot = SelfLight, ToSlot = Self, Direction = GradientDirection.Vertical }),
        new("Tiefe", () => new GradientFill { FromSlot = Self, ToSlot = SelfDark, Direction = GradientDirection.Vertical }),
        new("Glanz", () => new GradientFill { FromSlot = SelfLight, ToSlot = SelfDark, Direction = GradientDirection.Vertical, Midpoint = 0.35f }),
        new("Lauf", () => new GradientFill { FromSlot = SelfDark, ToSlot = SelfLight, Direction = GradientDirection.Horizontal }),
        new("Ausblenden", () => new GradientFill { FromSlot = Self, ToSlot = Self, Direction = GradientDirection.Horizontal, EndOpacity = 0.25f }),
        new("Akzent", () => new GradientFill { FromSlot = Self, ToSlot = ColorPalette.Accent, Direction = GradientDirection.Horizontal }),
    };

    private static List<GradientPreset> own = new();
    private static DateTime ownStamp = DateTime.MinValue;
    private static DateTime lastCheck = DateTime.MinValue;

    private static string? File => ColorPalette.Folder is { } f ? Path.Combine(f, "gradients.json") : null;

    /// <summary>Eigene Vorlagen (Datei gradients.json neben palette.json, von allen Plugins gelesen).</summary>
    public static IReadOnlyList<GradientPreset> Own
    {
        get
        {
            Refresh();
            return own;
        }
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static void Refresh()
    {
        if ((DateTime.UtcNow - lastCheck).TotalSeconds < 1.5) return;
        lastCheck = DateTime.UtcNow;
        try
        {
            var f = File;
            if (f == null || !System.IO.File.Exists(f)) return;
            var stamp = System.IO.File.GetLastWriteTimeUtc(f);
            if (stamp == ownStamp) return;
            ownStamp = stamp;
            own = JsonSerializer.Deserialize<List<GradientPreset>>(System.IO.File.ReadAllText(f), Json) ?? new List<GradientPreset>();
        }
        catch (Exception)
        {
            // unlesbar: Liste bleibt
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
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(own, Json));
            System.IO.File.Move(tmp, f, true);
            ownStamp = System.IO.File.GetLastWriteTimeUtc(f);
        }
        catch (Exception)
        {
            // nicht schreibbar: gilt nur in dieser Sitzung
        }
    }

    public static void SavePreset(string name, GradientFill fill)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        Refresh();
        own.RemoveAll(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        var copy = fill.Clone();
        copy.Enabled = true;
        copy.Preset = name;
        own.Add(new GradientPreset { Name = name, Fill = copy });
        Write();
    }

    public static void DeletePreset(GradientPreset p)
    {
        if (own.Remove(p)) Write();
    }

    // ------------------------------------------------------------------ Einstellungen

    private static readonly Dictionary<string, string> names = new();

    /// <summary>
    /// Einstellungen eines Verlaufs (für eine Panel-Gruppe „Farbverlauf“): Schalter, Vorlagen (eingebaut + eigene),
    /// Richtung, Farben, Mitte, Ausblenden, eigene Vorlage speichern. <paramref name="applyAll"/> = optionaler Knopf
    /// „Auf alle … übertragen“ (Beschriftung <paramref name="applyAllLabel"/>). Gibt true zurück, wenn sich etwas geändert hat.
    /// </summary>
    public static bool DrawSettings(string id, GradientFill g, string? hint = null, Action<GradientFill>? applyAll = null,
                                    string? applyAllLabel = null, bool showToggle = true, bool allowSelf = false)
    {
        var changed = false;
        var p = Theme.P;
        ImGui.PushID("grad" + id);

        var en = g.Enabled;
        if (showToggle && Widgets.Toggle(Loc.T("Farbverlauf statt Vollfarbe"), ref en, hint ?? "Die Fläche bekommt einen Verlauf zwischen zwei Farben. Die Deckkraft bleibt wie eingestellt."))
        {
            g.Enabled = en;
            changed = true;
        }

        if (!g.Enabled)
        {
            ImGui.PopID();
            return changed;
        }

        // ---- Vorlagen ----
        Widgets.Row(Loc.T("Vorlagen"));
        ImGui.NewLine();
        var h = ImGui.GetFrameHeight();
        var tile = new Vector2(MathF.Round(h * 1.9f), h);
        var x0 = ImGui.GetCursorScreenPos().X;
        var right = Widgets.RightEdge;
        var first = true;

        bool Tile(string key, string label, GradientFill fill, bool removable, out bool remove)
        {
            remove = false;
            if (!first)
            {
                ImGui.SameLine(0, 6f * S);
                if (ImGui.GetCursorScreenPos().X + tile.X > right + 0.5f)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorScreenPos(new Vector2(x0, ImGui.GetCursorScreenPos().Y));
                }
            }

            first = false;
            var pos = ImGui.GetCursorScreenPos();
            ImGui.PushID(key);
            var clicked = ImGui.InvisibleButton("##t", tile);
            var hovered = ImGui.IsItemHovered();
            if (removable && ImGui.IsItemClicked(ImGuiMouseButton.Right)) remove = true;
            ImGui.PopID();
            var dl = ImGui.GetWindowDrawList();
            var r = 6f * S;
            // Schachbrett andeuten, damit Ausblenden sichtbar ist
            dl.AddRectFilled(pos, pos + tile, Theme.U32(p.Surface), r);
            FillRect(dl, pos, pos + tile, fill, 1f, r, ImDrawFlags.None, allowSelf ? ColorPalette.Get(ColorPalette.Positive) : null);
            var selected = g.Preset == label && g.SameAs(fill);
            if (selected || hovered)
                dl.AddRect(pos - new Vector2(1.5f * S), pos + tile + new Vector2(1.5f * S),
                           Theme.U32(selected ? Theme.Accent : p.Text with { W = 0.5f }), r + 1.5f * S, ImDrawFlags.None, 2f * S);
            else
                dl.AddRect(pos, pos + tile, Theme.U32(p.Border), r, ImDrawFlags.None, 1f * S);
            if (hovered) Widgets.Tooltip(removable ? Loc.T(label) + "\n" + Loc.T("Rechtsklick: Vorlage löschen") : Loc.T(label));
            return clicked;
        }

        foreach (var b in allowSelf ? SelfBuiltIns.Concat(BuiltIns) : BuiltIns)
        {
            var fill = b.Make();
            if (Tile("b" + b.Name, b.Name, fill, false, out _))
            {
                g.CopyFrom(fill);
                g.Preset = b.Name;
                changed = true;
            }
        }

        GradientPreset? del = null;
        foreach (var o in Own)
        {
            if (Tile("o" + o.Name, o.Name, o.Fill, true, out var remove))
            {
                g.CopyFrom(o.Fill);
                g.Preset = o.Name;
                changed = true;
            }

            if (remove) del = o;
        }

        if (del != null) DeletePreset(del);
        ImGui.Dummy(new Vector2(0, 2f * S));

        // ---- Richtung, Farben ----
        var before = g.Clone();
        var dir = (int)g.Direction;
        if (Widgets.Choice(Loc.T("Richtung"), "gdir", ref dir, DirectionNames))
        {
            g.Direction = (GradientDirection)dir;
            changed = true;
        }

        bool End(string key, string label, ref string? slot, ref Vector4 custom)
        {
            var ch = false;
            if (allowSelf)
            {
                var src = slot switch { SelfLight => 0, Self => 1, SelfDark => 2, _ => 3 };
                if (Widgets.Choice(label, key + "src", ref src, new[] { "Leistenfarbe heller", "Leistenfarbe", "Leistenfarbe dunkler", "Andere Farbe" }))
                {
                    slot = src switch { 0 => SelfLight, 1 => Self, 2 => SelfDark, _ => ColorPalette.Accent };
                    ch = true;
                }

                if (IsSelf(slot)) return ch;
            }

            var sl = slot;
            var cc = custom;
            if (Widgets.ColorSlotRow((allowSelf ? "" : label) + "##" + key, ref sl, ref cc))
            {
                slot = sl;
                custom = cc with { W = 1f };
                ch = true;
            }

            return ch;
        }

        var fs = g.FromSlot;
        var fc = g.From;
        if (End("gf", Loc.T(g.Direction == GradientDirection.Radial ? "Farbe innen" : "Farbe Anfang"), ref fs, ref fc))
        {
            g.FromSlot = fs;
            g.From = fc;
            changed = true;
        }

        var ts = g.ToSlot;
        var tc = g.To;
        if (End("gt", Loc.T(g.Direction == GradientDirection.Radial ? "Farbe außen" : "Farbe Ende"), ref ts, ref tc))
        {
            g.ToSlot = ts;
            g.To = tc;
            changed = true;
        }

        Widgets.Row(Loc.T("Farben tauschen"));
        if (Widgets.IconButton("swap", FontAwesomeIcon.ExchangeAlt, "Farben tauschen"))
        {
            (g.FromSlot, g.ToSlot) = (g.ToSlot, g.FromSlot);
            (g.From, g.To) = (g.To, g.From);
            changed = true;
        }

        var mid = g.Midpoint;
        if (Widgets.SliderPercent(Loc.T("Übergang") + "##gm", ref mid, 0.05f, 0.95f, "Wo die Mitte des Übergangs liegt."))
        {
            g.Midpoint = mid;
            changed = true;
        }

        var eo = g.EndOpacity;
        if (Widgets.SliderPercent(Loc.T("Deckkraft am Ende") + "##ge", ref eo, 0f, 1f, "Unter 100 % läuft die Fläche zum Ende hin ins Durchsichtige aus."))
        {
            g.EndOpacity = eo;
            changed = true;
        }

        // Eigene Änderung: Vorlagenname gilt nicht mehr
        if (changed && g.Preset != null && !g.SameAs(before)) g.Preset = null;

        // ---- Eigene Vorlage speichern ----
        names.TryGetValue(id, out var name);
        name ??= "";
        var btn = Loc.T("Als Vorlage speichern");
        var bw = ImGui.CalcTextSize(btn).X + ImGui.GetStyle().FramePadding.X * 2f;
        ImGui.SetNextItemWidth(MathF.Max(80f * S, Widgets.RightEdge - ImGui.GetCursorScreenPos().X - bw - 6f * S));
        SharedUi.Widgets.InputHint("##gname", Loc.T("Name der Vorlage"), ref name, 40);
        names[id] = name;
        ImGui.SameLine(0, 6f * S);
        ImGui.BeginDisabled(name.Trim().Length == 0);
        if (SharedUi.Widgets.Button(btn + "##gsave"))
        {
            SavePreset(name, g);
            g.Preset = name.Trim();
            names[id] = "";
            changed = true;
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Widgets.Tooltip("Eigene Vorlagen gelten für Simplify und Immersify. Löschen mit Rechtsklick auf die Vorlage.");

        if (applyAll != null && applyAllLabel != null)
        {
            if (SharedUi.Widgets.Button(Loc.T(applyAllLabel) + "##gall", new Vector2(MathF.Max(80f * S, Widgets.RightEdge - ImGui.GetCursorScreenPos().X), 0)))
            {
                applyAll(g);
                changed = true;
            }

            if (ImGui.IsItemHovered()) Widgets.Tooltip("Übernimmt diesen Verlauf (an/aus, Vorlage, Farben) für alle Komponenten dieser Art.");
        }

        ImGui.PopID();
        return changed;
    }

    /// <summary>Kurztext für den Gruppenkopf.</summary>
    public static string Summary(GradientFill g) => !g.Enabled ? Loc.T("aus") : g.Preset is { Length: > 0 } n ? Loc.T(n) : Loc.T("eigener");
}
