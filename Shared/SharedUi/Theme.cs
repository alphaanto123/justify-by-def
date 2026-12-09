using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SharedUi;

/// <summary>Farbschema der Plugin-Fenster (Mapify, Immerseify …), eigenes Design statt Dalamud-Stil.</summary>
public enum UiThemePreset
{
    Graphit,
    Mitternacht,
    Eorzea,
    Wald,
}

/// <summary>Farben eines Schemas. Die Akzentfarbe ist frei wählbar und steht nicht hier.</summary>
public readonly record struct Palette(
    Vector4 WindowBg,
    Vector4 Sidebar,
    Vector4 Surface,
    Vector4 SurfaceHover,
    Vector4 SurfaceActive,
    Vector4 Border,
    Vector4 Text,
    Vector4 TextDim,
    Vector4 DefaultAccent);

public static class Theme
{
    public static readonly string[] PresetNames = { "Graphit", "Mitternacht", "Eorzea", "Wald" };

    public static Palette PaletteFor(UiThemePreset preset) => preset switch
    {
        UiThemePreset.Mitternacht => new Palette(
            Rgb(0x0F, 0x14, 0x22), Rgb(0x0B, 0x0F, 0x1A), Rgb(0x18, 0x20, 0x33), Rgb(0x21, 0x2B, 0x44), Rgb(0x2A, 0x36, 0x55),
            Rgb(0x26, 0x30, 0x4A), Rgb(0xE6, 0xEA, 0xF4), Rgb(0x8A, 0x95, 0xB0), Rgb(0x5C, 0xC8, 0xFF)),
        UiThemePreset.Eorzea => new Palette(
            Rgb(0x1A, 0x16, 0x12), Rgb(0x14, 0x11, 0x0E), Rgb(0x26, 0x20, 0x1A), Rgb(0x31, 0x29, 0x21), Rgb(0x3C, 0x32, 0x28),
            Rgb(0x3A, 0x30, 0x24), Rgb(0xF2, 0xE8, 0xD6), Rgb(0xA8, 0x99, 0x80), Rgb(0xD9, 0xB0, 0x5B)),
        UiThemePreset.Wald => new Palette(
            Rgb(0x12, 0x18, 0x15), Rgb(0x0D, 0x12, 0x10), Rgb(0x1B, 0x24, 0x1F), Rgb(0x24, 0x30, 0x29), Rgb(0x2D, 0x3B, 0x33),
            Rgb(0x2A, 0x36, 0x2F), Rgb(0xE6, 0xEF, 0xE9), Rgb(0x8F, 0xA3, 0x97), Rgb(0x6F, 0xD6, 0x9C)),
        _ => new Palette(
            Rgb(0x16, 0x17, 0x1B), Rgb(0x11, 0x12, 0x15), Rgb(0x20, 0x22, 0x28), Rgb(0x2A, 0x2D, 0x35), Rgb(0x33, 0x37, 0x41),
            Rgb(0x2E, 0x31, 0x39), Rgb(0xEC, 0xED, 0xF0), Rgb(0x92, 0x96, 0xA0), Rgb(0x7C, 0x8C, 0xFF)),
    };

    /// <summary>
    /// Woher das Design seine Einstellungen nimmt: (Schema, Akzentfarbe; W = 0 = Farbe des Schemas).
    /// Jedes Plugin setzt das einmal beim Start, z. B. <c>Theme.Settings = () =&gt; (cfg.UiTheme, cfg.UiAccent);</c>
    /// </summary>
    public static Func<(UiThemePreset Preset, Vector4 Accent)>? Settings { get; set; }

    private static (UiThemePreset Preset, Vector4 Accent) Current => Settings?.Invoke() ?? (UiThemePreset.Graphit, Vector4.Zero);

    /// <summary>Fensterfarben: aus der gemeinsamen Palette (<see cref="ColorPalette"/>), sonst aus den Einstellungen des Plugins.</summary>
    public static Palette P => ColorPalette.Ready ? (ColorScopes.Active ? Compute() : FromShared()) : PaletteFor(Current.Preset);

    /// <summary>Aktuelle Akzentfarbe (gemeinsame Palette bzw. frei wählbar, sonst die des Schemas).</summary>
    public static Vector4 Accent => ColorPalette.Ready
        ? ColorPalette.Get(ColorPalette.Accent)
        : Current.Accent is { W: > 0 } a ? a : P.DefaultAccent;

    private static int cachedRevision = -1;
    private static Palette cached;

    /// <summary>Fensterfarben aus der gemeinsamen Palette; Hover-/Aktiv-Flächen und Seitenleiste werden abgeleitet.</summary>
    private static Palette FromShared()
    {
        if (cachedRevision == ColorPalette.Revision) return cached;
        cached = Compute();
        cachedRevision = ColorPalette.Revision;
        return cached;
    }

    private static bool Ov(string slot) => ColorPalette.IsOverridden(slot) || ColorScopes.Has(slot);

    /// <summary>Fensterfarben aus Palette und aufgelegten Farbebenen (ohne Zwischenspeicher).</summary>
    private static Palette Compute()
    {
        var b = PaletteFor(ColorPalette.Base);
        var win = ColorPalette.Get(ColorPalette.Window);
        var surf = ColorPalette.Get(ColorPalette.Surface);
        var text = ColorPalette.Get(ColorPalette.Text);
        var hover = Ov(ColorPalette.Surface) || Ov(ColorPalette.Text) ? Mix(surf, text, 0.07f) : b.SurfaceHover;
        var active = Ov(ColorPalette.Surface) || Ov(ColorPalette.Text) ? Mix(surf, text, 0.13f) : b.SurfaceActive;
        var side = Ov(ColorPalette.Window) ? Mix(win, new Vector4(0, 0, 0, 1), 0.22f) : b.Sidebar;
        return new Palette(win, side, surf, hover, active, ColorPalette.Get(ColorPalette.Border), text,
                           ColorPalette.Get(ColorPalette.TextDim), ColorPalette.Default(ColorPalette.Accent));
    }

    /// <summary>Vorgaben für die Akzentfarbe (Farbfelder in den Einstellungen).</summary>
    public static readonly Vector4[] AccentSwatches =
    {
        Rgb(0x7C, 0x8C, 0xFF), Rgb(0x5C, 0xC8, 0xFF), Rgb(0x6F, 0xD6, 0x9C), Rgb(0xD9, 0xB0, 0x5B),
        Rgb(0xFF, 0x8A, 0x5C), Rgb(0xF0, 0x6A, 0x9A), Rgb(0xB0, 0x86, 0xF5), Rgb(0xE8, 0xE8, 0xEC),
    };

    public static float S => ImGuiHelpers.GlobalScale;

    public static Vector4 Rgb(int r, int g, int b, float a = 1f) => new(r / 255f, g / 255f, b / 255f, a);
    /// <summary>Farbe als U32; rechnet die Einblend-Deckkraft von <see cref="Motion.PushFade"/> ein.</summary>
    public static uint U32(Vector4 v)
    {
        var f = Motion.Fade;
        return ImGui.ColorConvertFloat4ToU32(f < 1f ? v with { W = v.W * f } : v);
    }
    public static Vector4 Alpha(Vector4 c, float a) => c with { W = a };
    public static Vector4 Mix(Vector4 a, Vector4 b, float t) => Vector4.Lerp(a, b, Math.Clamp(t, 0f, 1f));

    /// <summary>
    /// Kontrastfarbe zu einer Farbe: Farbton um 180° gedreht, kräftig und hell genug, dass sie sich vom Akzent und von dunklen
    /// Fenstern abhebt (Standard für den Palettenplatz „Layout-Editor“).
    /// </summary>
    public static Vector4 Contrast(Vector4 c)
    {
        float h = 0, sat = 0, v = 0;
        ImGui.ColorConvertRGBtoHSV(c.X, c.Y, c.Z, ref h, ref sat, ref v);
        h = (h + 0.5f) % 1f;
        sat = Math.Clamp(MathF.Max(sat, 0.55f), 0f, 0.85f);
        v = Math.Clamp(MathF.Max(v, 0.85f), 0f, 1f);
        float r = 0, g = 0, b = 0;
        ImGui.ColorConvertHSVtoRGB(h, sat, v, ref r, ref g, ref b);
        return new Vector4(r, g, b, 1f);
    }

    /// <summary>Farbe des Layout-Editors (Menü, Kontextfenster): Palettenplatz „Layout-Editor“, sonst Kontrast zum Akzent.</summary>
    public static Vector4 EditorColor => ColorPalette.Ready ? ColorPalette.Get(ColorPalette.Editor) : Contrast(Accent);

    /// <summary>
    /// Fensterdesign des Layout-Editors: wie <see cref="Push"/>, aber mit Hintergrund leicht in der Editor-Farbe getönt und Rahmen
    /// in der Editor-Farbe, damit Menü und Kontextfenster sich deutlich von den Komponenten abheben.
    /// </summary>
    public static (int Colors, int Vars) PushEditor(Vector2? windowPadding = null)
    {
        var pushed = Push(windowPadding);
        var e = EditorColor;
        var p = P;
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Mix(p.WindowBg, e, 0.10f) with { W = 0.98f });
        ImGui.PushStyleColor(ImGuiCol.Border, Alpha(e, 0.9f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 2f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12f * S);
        return (pushed.Colors + 2, pushed.Vars + 2);
    }

    /// <summary>Lesbare Textfarbe auf der Akzentfarbe.</summary>
    public static Vector4 OnAccent
    {
        get
        {
            var a = Accent;
            var lum = 0.299f * a.X + 0.587f * a.Y + 0.114f * a.Z;
            return lum > 0.6f ? new Vector4(0.06f, 0.06f, 0.08f, 1f) : new Vector4(1f, 1f, 1f, 1f);
        }
    }

    /// <summary>
    /// Setzt das Mapify-Design für das folgende Fenster. Das Ergebnis muss nach dem Fenster (PostDraw) mit
    /// <see cref="Pop"/> wieder entfernt werden.
    /// </summary>
    public static (int Colors, int Vars) Push(Vector2? windowPadding = null, float windowBgAlpha = 1f)
    {
        var p = P;
        var acc = Accent;
        var s = S;
        var colors = 0;
        var vars = 0;

        void C(ImGuiCol col, Vector4 v)
        {
            ImGui.PushStyleColor(col, v);
            colors++;
        }

        void V(ImGuiStyleVar v, float f)
        {
            ImGui.PushStyleVar(v, f);
            vars++;
        }

        void V2(ImGuiStyleVar v, Vector2 f)
        {
            ImGui.PushStyleVar(v, f);
            vars++;
        }

        C(ImGuiCol.Text, p.Text);
        C(ImGuiCol.TextDisabled, p.TextDim);
        C(ImGuiCol.WindowBg, Alpha(p.WindowBg, windowBgAlpha));
        C(ImGuiCol.ChildBg, Vector4.Zero);
        C(ImGuiCol.PopupBg, Alpha(p.Surface, 0.98f));
        C(ImGuiCol.Border, p.Border);
        C(ImGuiCol.BorderShadow, Vector4.Zero);
        C(ImGuiCol.FrameBg, p.Surface);
        C(ImGuiCol.FrameBgHovered, p.SurfaceHover);
        C(ImGuiCol.FrameBgActive, p.SurfaceActive);
        C(ImGuiCol.TitleBg, p.WindowBg);
        C(ImGuiCol.TitleBgActive, p.WindowBg);
        C(ImGuiCol.TitleBgCollapsed, p.WindowBg);
        C(ImGuiCol.MenuBarBg, p.Sidebar);
        C(ImGuiCol.ScrollbarBg, Vector4.Zero);
        C(ImGuiCol.ScrollbarGrab, p.SurfaceActive);
        C(ImGuiCol.ScrollbarGrabHovered, Mix(p.SurfaceActive, acc, 0.35f));
        C(ImGuiCol.ScrollbarGrabActive, acc);
        C(ImGuiCol.CheckMark, acc);
        C(ImGuiCol.SliderGrab, acc);
        C(ImGuiCol.SliderGrabActive, Mix(acc, new Vector4(1), 0.25f));
        C(ImGuiCol.Button, p.Surface);
        C(ImGuiCol.ButtonHovered, p.SurfaceHover);
        C(ImGuiCol.ButtonActive, Mix(p.SurfaceActive, acc, 0.3f));
        C(ImGuiCol.Header, Alpha(acc, 0.22f));
        C(ImGuiCol.HeaderHovered, Alpha(acc, 0.30f));
        C(ImGuiCol.HeaderActive, Alpha(acc, 0.40f));
        C(ImGuiCol.Separator, p.Border);
        C(ImGuiCol.SeparatorHovered, Alpha(acc, 0.6f));
        C(ImGuiCol.SeparatorActive, acc);
        C(ImGuiCol.ResizeGrip, Alpha(acc, 0.15f));
        C(ImGuiCol.ResizeGripHovered, Alpha(acc, 0.5f));
        C(ImGuiCol.ResizeGripActive, acc);
        C(ImGuiCol.Tab, p.Surface);
        C(ImGuiCol.TabHovered, p.SurfaceHover);
        C(ImGuiCol.TextSelectedBg, Alpha(acc, 0.35f));

        V(ImGuiStyleVar.WindowRounding, 12f * s);
        V(ImGuiStyleVar.ChildRounding, 10f * s);
        V(ImGuiStyleVar.FrameRounding, 7f * s);
        V(ImGuiStyleVar.PopupRounding, 9f * s);
        V(ImGuiStyleVar.ScrollbarRounding, 8f * s);
        V(ImGuiStyleVar.GrabRounding, 7f * s);
        V(ImGuiStyleVar.WindowBorderSize, 1f);
        V(ImGuiStyleVar.FrameBorderSize, 0f);
        V(ImGuiStyleVar.PopupBorderSize, 1f);
        V(ImGuiStyleVar.ScrollbarSize, 10f * s);
        V(ImGuiStyleVar.GrabMinSize, 12f * s);
        V2(ImGuiStyleVar.FramePadding, new Vector2(10f, 6f) * s);
        V2(ImGuiStyleVar.ItemSpacing, new Vector2(10f, 8f) * s);
        V2(ImGuiStyleVar.ItemInnerSpacing, new Vector2(8f, 6f) * s);
        V2(ImGuiStyleVar.WindowPadding, windowPadding ?? new Vector2(16f, 14f) * s);

        return (colors, vars);
    }

    /// <summary>
    /// Nur die Farben von <see cref="Push"/> neu setzen (ohne Fensterfläche und Abstände), z. B. für ein Teil-Element mit eigener
    /// Farbebene innerhalb eines Fensters. Rückgabe = Anzahl für <c>ImGui.PopStyleColor</c>.
    /// </summary>
    public static int PushColors()
    {
        var p = P;
        var acc = Accent;
        var n = 0;
        void C(ImGuiCol col, Vector4 v)
        {
            ImGui.PushStyleColor(col, v);
            n++;
        }

        C(ImGuiCol.Text, p.Text);
        C(ImGuiCol.TextDisabled, p.TextDim);
        C(ImGuiCol.PopupBg, Alpha(p.Surface, 0.98f));
        C(ImGuiCol.Border, p.Border);
        C(ImGuiCol.FrameBg, p.Surface);
        C(ImGuiCol.FrameBgHovered, p.SurfaceHover);
        C(ImGuiCol.FrameBgActive, p.SurfaceActive);
        C(ImGuiCol.ScrollbarGrab, p.SurfaceActive);
        C(ImGuiCol.ScrollbarGrabHovered, Mix(p.SurfaceActive, acc, 0.35f));
        C(ImGuiCol.ScrollbarGrabActive, acc);
        C(ImGuiCol.CheckMark, acc);
        C(ImGuiCol.SliderGrab, acc);
        C(ImGuiCol.SliderGrabActive, Mix(acc, new Vector4(1), 0.25f));
        C(ImGuiCol.Button, p.Surface);
        C(ImGuiCol.ButtonHovered, p.SurfaceHover);
        C(ImGuiCol.ButtonActive, Mix(p.SurfaceActive, acc, 0.3f));
        C(ImGuiCol.Header, Alpha(acc, 0.22f));
        C(ImGuiCol.HeaderHovered, Alpha(acc, 0.30f));
        C(ImGuiCol.HeaderActive, Alpha(acc, 0.40f));
        C(ImGuiCol.Separator, p.Border);
        C(ImGuiCol.Tab, p.Surface);
        C(ImGuiCol.TabHovered, p.SurfaceHover);
        C(ImGuiCol.TextSelectedBg, Alpha(acc, 0.35f));
        return n;
    }

    public static void Pop((int Colors, int Vars) pushed)
    {
        if (pushed.Colors > 0) ImGui.PopStyleColor(pushed.Colors);
        if (pushed.Vars > 0) ImGui.PopStyleVar(pushed.Vars);
    }
}
