using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json;

namespace SharedUi;

/// <summary>Schriftart eines Textes.</summary>
public enum TextFont
{
    /// <summary>Schrift von Dalamud (wie die Einstellungsfenster).</summary>
    Standard,
    /// <summary>Spielschrift für Fließtext.</summary>
    Axis,
    /// <summary>Spielschrift für Überschriften und Namen.</summary>
    Jupiter,
    /// <summary>Zahlenschrift des Spiels (LP/MP-Werte, Abklingzeiten).</summary>
    Meidinger,
    /// <summary>Schmale Spielschrift (Titel).</summary>
    TrumpGothic,
    /// <summary>Breite Spielschrift mit Buchstaben (Leistennamen, Gil-Anzeige).</summary>
    MiedingerMid,
    /// <summary>Große Ziffern des Spiels (Flugtext, Schaden). Nur Ziffern.</summary>
    JupiterNumeric,
}

/// <summary>Umrandung eines Textes.</summary>
public enum TextEffect
{
    None,
    Shadow,
    Outline,
}

/// <summary>Zahlen voll („12.345“) oder abgekürzt („12,3k“).</summary>
public enum NumberFormat
{
    Full,
    Short,
}

/// <summary>
/// Aussehen eines Textes. Liegt in der Konfiguration eines Plugins. Mit <see cref="StyleSlot"/> verweist er auf einen Stil der
/// gemeinsamen Schriftpalette (<see cref="FontPalette"/>); dann gelten Schrift, Größe, Farben und Umrandung des Stils, nur
/// <see cref="Visible"/> bleibt eigen. Ohne Stil (null) gelten die eigenen Werte. Zum Zeichnen immer <see cref="Effective"/> lesen.
/// </summary>
[Serializable]
public class TextStyle
{
    public bool Visible { get; set; } = true;
    public TextFont Font { get; set; } = TextFont.Standard;
    /// <summary>Schriftgröße in Pixeln (bei 100 %); 0 = automatisch (passend zur Komponente).</summary>
    public float Size { get; set; }
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 0.95f);
    public TextEffect Effect { get; set; } = TextEffect.Shadow;
    public Vector4 EffectColor { get; set; } = new(0f, 0f, 0f, 0.8f);
    /// <summary>Plätze der gemeinsamen Farbpalette (null = eigene Farbe).</summary>
    public string? ColorSlot { get; set; }
    public string? EffectColorSlot { get; set; }
    /// <summary>Stil der gemeinsamen Schriftpalette (null = eigener Stil).</summary>
    public string? StyleSlot { get; set; }

    /// <summary>Wirksames Aussehen: der Palettenstil, falls gesetzt, sonst dieser Text selbst. Sichtbarkeit immer von hier.</summary>
    [JsonIgnore] public TextStyle Effective => FontPalette.Resolve(this);
    [JsonIgnore] public Vector4 TextColor { get { var e = Effective; return ColorPalette.Resolve(e.ColorSlot, e.Color); } }
    [JsonIgnore] public Vector4 FxColor { get { var e = Effective; return ColorPalette.Resolve(e.EffectColorSlot, e.EffectColor); } }

    public TextStyle() { }

    public TextStyle(TextFont font, Vector4? color = null, TextEffect effect = TextEffect.Shadow)
    {
        Font = font;
        if (color is { } c) Color = c;
        Effect = effect;
    }

    /// <summary>Neuer Text, der einen Palettenstil nutzt (eigene Werte bleiben als Rückfall).</summary>
    public static TextStyle FromPalette(string slot, TextFont fallbackFont = TextFont.Axis)
        => new(fallbackFont) { StyleSlot = slot };

    /// <summary>Schrift, Größe, Farben und Umrandung von <paramref name="o"/> übernehmen (nicht Sichtbarkeit und Stil).</summary>
    public void CopyLookFrom(TextStyle o)
    {
        Font = o.Font;
        Size = o.Size;
        Color = o.Color;
        Effect = o.Effect;
        EffectColor = o.EffectColor;
        ColorSlot = o.ColorSlot;
        EffectColorSlot = o.EffectColorSlot;
    }

    public TextStyle Clone()
    {
        var c = new TextStyle { Visible = Visible, StyleSlot = StyleSlot };
        c.CopyLookFrom(this);
        return c;
    }

    public bool SameLook(TextStyle o)
        => Font == o.Font && MathF.Abs(Size - o.Size) < 0.01f && Color == o.Color && Effect == o.Effect && EffectColor == o.EffectColor
           && ColorSlot == o.ColorSlot && EffectColorSlot == o.EffectColorSlot;
}

/// <summary>Benannter Stil der gemeinsamen Schriftpalette.</summary>
public sealed record FontSlot(string Id, string Label, string Sample);

/// <summary>
/// Gemeinsame Schriftpalette von Simplify und Immersify, wie <see cref="ColorPalette"/>: Datei pluginConfigs\SharedUi\fonts.json,
/// Änderungen per IPC „SharedUi.Fonts.v1.Changed“. Textoptionen der Plugins verweisen per <see cref="TextStyle.StyleSlot"/>
/// auf einen Stil oder haben einen eigenen. Bearbeitet wird die Palette im Layout-Editor (Akkordeon „Schriften“).
/// </summary>
public static class FontPalette
{
    public const string Title = "title";
    public const string Text = "text";
    public const string Number = "number";
    public const string Small = "small";
    public const string Key = "key";
    public const string Label = "label";

    /// <summary>Alle Stile in Anzeigereihenfolge (deutsche Namen, werden über Loc übersetzt).</summary>
    public static readonly FontSlot[] Slots =
    {
        new(Title, "Titel", "Titel"),
        new(Text, "Text", "Text 123"),
        new(Number, "Zahlen", "12.345"),
        new(Small, "Klein", "Kleiner Text"),
        new(Key, "Tastenhinweis", "S-1"),
        new(Label, "Beschriftung", "Limsa Lominsa"),
    };

    private const string ChangedChannel = "SharedUi.Fonts.v1.Changed";

    private static IDalamudPluginInterface? pi;
    private static ICallGateProvider<string, object>? changedP;
    private static ICallGateSubscriber<string, object>? changedS;
    private static string? file;
    private static string plugin = "";
    private static Dictionary<string, TextStyle> overrides = new();
    private static readonly Dictionary<string, TextStyle> Defaults = new();
    private static bool dirty;
    private static DateTime dirtySince;
    private static int revision;

    public static bool Ready => pi != null;
    public static int Revision => revision;
    internal static IDalamudPluginInterface? Interface => pi;

    /// <summary>Einmal beim Start (macht <see cref="Layout.LayoutHub.Init"/> automatisch).</summary>
    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName)
    {
        if (pi != null) return;
        pi = pluginInterface;
        plugin = pluginName;
        try
        {
            var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
            file = Path.Combine(SharedConfig.Dir(root), "fonts.json");
        }
        catch (Exception)
        {
            file = null;
        }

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
        revision++;
    }

    public static void Dispose()
    {
        if (pi == null) return;
        Flush();
        pi.UiBuilder.Draw -= Tick;
        try { changedS?.Unsubscribe(OnChanged); }
        catch (Exception) { /* ignorieren */ }
        TextRenderer.DisposeFonts();
        pi = null;
    }

    private static void OnChanged(string from)
    {
        if (from == plugin) return;
        if (Load()) revision++;
    }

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
        dirty = true;
        dirtySince = DateTime.UtcNow;
    }

    // ------------------------------------------------------------------ lesen

    public static bool IsKnown(string? slot) => slot != null && Slots.Any(s => s.Id == slot);

    /// <summary>Werksstil eines Platzes.</summary>
    public static TextStyle Default(string slot)
    {
        if (Defaults.TryGetValue(slot, out var d)) return d;
        d = slot switch
        {
            Title => new TextStyle(TextFont.Jupiter) { ColorSlot = ColorPalette.Text },
            Number => new TextStyle(TextFont.Meidinger, effect: TextEffect.Outline) { ColorSlot = ColorPalette.Light },
            Small => new TextStyle(TextFont.Axis) { Size = 12f, ColorSlot = ColorPalette.TextDim },
            Key => new TextStyle(TextFont.Axis, effect: TextEffect.Outline) { ColorSlot = ColorPalette.Light },
            Label => new TextStyle(TextFont.Axis, effect: TextEffect.Outline) { ColorSlot = ColorPalette.Light },
            _ => new TextStyle(TextFont.Axis) { ColorSlot = ColorPalette.Text },
        };
        Defaults[slot] = d;
        return d;
    }

    public static bool IsOverridden(string slot) => overrides.ContainsKey(slot);

    /// <summary>Aktueller Stil eines Platzes (nicht verändern, zum Ändern <see cref="Set"/>).</summary>
    public static TextStyle Get(string slot) => overrides.TryGetValue(slot, out var s) ? s : Default(slot);

    public static string LabelOf(string slot) => Slots.FirstOrDefault(s => s.Id == slot)?.Label ?? slot;

    /// <summary>Wirksames Aussehen eines Textes (siehe <see cref="TextStyle.Effective"/>).</summary>
    public static TextStyle Resolve(TextStyle style)
        => style.StyleSlot != null && IsKnown(style.StyleSlot) ? Get(style.StyleSlot) : style;

    // ------------------------------------------------------------------ ändern

    public static void Set(string slot, TextStyle style)
    {
        var c = style.Clone();
        c.Visible = true;
        c.StyleSlot = null;
        if (c.SameLook(Default(slot))) overrides.Remove(slot);
        else overrides[slot] = c;
        Touch();
    }

    public static void ResetSlot(string slot)
    {
        if (overrides.Remove(slot)) Touch();
    }

    public static void ResetAll()
    {
        if (overrides.Count == 0) return;
        overrides.Clear();
        Touch();
    }

    // ------------------------------------------------------------------ Datei

    private sealed class FontFile
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, TextStyle> Styles { get; set; } = new();
    }

    private static bool Load()
    {
        try
        {
            if (file == null || !File.Exists(file)) return false;
            var d = JsonConvert.DeserializeObject<FontFile>(File.ReadAllText(file));
            if (d == null) return false;
            overrides = (d.Styles ?? new Dictionary<string, TextStyle>()).Where(kv => kv.Value != null)
                                                                          .ToDictionary(kv => kv.Key, kv => kv.Value);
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
            File.WriteAllText(tmp, JsonConvert.SerializeObject(new FontFile { Styles = overrides }, Formatting.Indented));
            File.Move(tmp, file, true);
        }
        catch (Exception)
        {
            // nicht schreibbar: gilt nur in dieser Sitzung
        }
    }
}

/// <summary>
/// Zeichnet Texte nach einem <see cref="TextStyle"/>: Spielschriften werden einmal groß geladen und per Skalierung auf die
/// gewünschte Größe gebracht, damit jede Größe ohne Neuaufbau des Font-Atlas geht. Braucht <see cref="FontPalette.Init"/>.
/// </summary>
public static class TextRenderer
{
    private const float LoadSizePx = 36f;
    private static readonly Dictionary<TextFont, IFontHandle> Handles = new();

    /// <summary>Vom Plugin setzbar: Skalierung für feste Größen (Standard = Dalamud-Skalierung).</summary>
    public static Func<float>? ScaleProvider;

    private static float S => ScaleProvider?.Invoke() ?? ImGuiHelpers.GlobalScale;

    /// <summary>Wählbare Schriften (nur Spielschriften; „Standard“ gilt als Axis). Index = (int)TextFont - 1.</summary>
    public static readonly string[] FontNames = { "Spielschrift (Axis)", "Überschrift (Jupiter)", "Zahlen (Meidinger)", "Schmal (Trump Gothic)", "Breit (Miedinger Mid)", "Große Ziffern (Jupiter, nur Zahlen)" };

    /// <summary>Nur Spielschriften: die frühere „Standard“-Schrift (Dalamud) wird als Axis gezeichnet.</summary>
    public static TextFont Normalize(TextFont font) => font == TextFont.Standard ? TextFont.Axis : font;

    private static GameFontFamily Family(TextFont font) => Normalize(font) switch
    {
        TextFont.Jupiter => GameFontFamily.Jupiter,
        TextFont.Meidinger => GameFontFamily.Meidinger,
        TextFont.TrumpGothic => GameFontFamily.TrumpGothic,
        TextFont.MiedingerMid => GameFontFamily.MiedingerMid,
        TextFont.JupiterNumeric => GameFontFamily.JupiterNumeric,
        _ => GameFontFamily.Axis,
    };

    private static readonly Dictionary<(TextFont Font, int Px), (IFontHandle Handle, int Used)> Sized = new();

    /// <summary>
    /// Spielschrift in genau dieser Pixelgröße (auf ganze Pixel gerundet, zwischengespeichert). So wird nichts per
    /// FontScale hoch- oder runtergerechnet, der Text bleibt scharf. null, solange die Schriftpalette nicht bereit ist.
    /// </summary>
    public static IFontHandle? SizedHandle(TextFont font, float px)
    {
        var pi = FontPalette.Interface;
        if (pi == null || px <= 0) return null;
        font = Normalize(font);
        var atlas = pi.UiBuilder.FontAtlas;
        var unscaled = atlas.IsGlobalScaled ? px / MathF.Max(0.1f, ImGuiHelpers.GlobalScale) : px;
        var key = (font, (int)MathF.Round(Math.Clamp(unscaled, 6f, 128f)));
        var frame = ImGui.GetFrameCount();
        if (Sized.TryGetValue(key, out var e))
        {
            Sized[key] = (e.Handle, frame);
            return e.Handle;
        }

        // Alte, lange nicht benutzte Größen freigeben
        if (Sized.Count >= 48)
            foreach (var old in Sized.Where(kv => frame - kv.Value.Used > 600).OrderBy(kv => kv.Value.Used).Take(8).ToList())
            {
                old.Value.Handle.Dispose();
                Sized.Remove(old.Key);
            }

        var h = atlas.NewGameFontHandle(new GameFontStyle(Family(font), key.Item2));
        Sized[key] = (h, frame);
        return h;
    }

    /// <summary>
    /// Oberflächenschrift für Plugin-Fenster: Spielschrift (Standard Axis) in der aktuellen Schriftgröße × <paramref name="factor"/>,
    /// passend geladen. Mit using benutzen; null, solange sie noch nicht geladen ist (dann bleibt die bisherige Schrift).
    /// </summary>
    public static IDisposable? PushUi(float factor = 1f, TextFont font = TextFont.Axis)
    {
        try
        {
            var px = ImGui.GetFontSize() * factor;
            var h = SizedHandle(font, px);
            if (h is { Available: true }) return h.Push();
            if (MathF.Abs(factor - 1f) > 0.01f) return new ScaleOnly(factor);
        }
        catch (Exception)
        {
            // Schrift nicht verfügbar: bisherige behalten
        }

        return null;
    }

    /// <summary>Rückfall, solange die Schrift lädt: nur Fensterschrift skalieren.</summary>
    private sealed class ScaleOnly : IDisposable
    {
        public ScaleOnly(float f) => ImGui.SetWindowFontScale(f);
        public void Dispose() => ImGui.SetWindowFontScale(1f);
    }
    public static readonly string[] EffectNames = { "Keiner", "Schatten", "Kontur" };

    /// <summary>Zahl formatieren: voll mit Tausenderpunkt oder abgekürzt (12,3k / 1,2M).</summary>
    public static string Number(uint value, NumberFormat format)
    {
        if (format == NumberFormat.Short)
        {
            if (value >= 1_000_000) return (value / 1_000_000f).ToString(value >= 10_000_000 ? "0" : "0.#", Loc.Culture) + "M";
            if (value >= 10_000) return (value / 1000f).ToString(value >= 100_000 ? "0" : "0.#", Loc.Culture) + "k";
        }

        return value.ToString("N0", Loc.Culture);
    }

    private static IFontHandle? Handle(TextFont font)
    {
        font = Normalize(font);
        if (Handles.TryGetValue(font, out var h)) return h;
        var pi = FontPalette.Interface;
        if (pi == null) return null;
        var family = font switch
        {
            TextFont.Axis => GameFontFamily.Axis,
            TextFont.Jupiter => GameFontFamily.Jupiter,
            TextFont.Meidinger => GameFontFamily.Meidinger,
            TextFont.MiedingerMid => GameFontFamily.MiedingerMid,
            TextFont.JupiterNumeric => GameFontFamily.JupiterNumeric,
            _ => GameFontFamily.TrumpGothic,
        };
        h = pi.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(family, LoadSizePx));
        Handles[font] = h;
        return h;
    }

    /// <summary>Schrift-Handles freigeben (macht <see cref="FontPalette.Dispose"/>).</summary>
    public static void DisposeFonts()
    {
        foreach (var h in Handles.Values) h.Dispose();
        Handles.Clear();
        foreach (var e in Sized.Values) e.Handle.Dispose();
        Sized.Clear();
    }

    /// <summary>Für Abwärtskompatibilität (Simplify rief TextRenderer.Dispose).</summary>
    public static void Dispose() => DisposeFonts();

    /// <summary>Schrift eines Stils auf den ImGui-Stapel legen, ohne Größe zu ändern (null bei Standard/nicht geladen).</summary>
    public static IDisposable? PushFont(TextFont font)
    {
        var h = Handle(font);
        return h is { Available: true } ? h.Push() : null;
    }

    /// <summary>Schrift und Größe für den folgenden Text setzen (mit using benutzen).</summary>
    private readonly struct Scope : IDisposable
    {
        private readonly IDisposable? font;

        public Scope(TextStyle e, float autoSize, float factor = 1f)
        {
            ImGui.SetWindowFontScale(1f);
            var target = (e.Size > 0 ? e.Size * S : autoSize) * factor;
            if (target <= 0) target = ImGui.GetFontSize();
            // Bevorzugt exakt passende Größe (scharf); solange die lädt, die große Spielschrift skaliert
            var sized = SizedHandle(e.Font, target);
            font = sized is { Available: true } ? sized.Push() : PushFont(e.Font);
            var baseSize = ImGui.GetFontSize();
            if (baseSize > 0 && MathF.Abs(baseSize - target) > 0.6f) ImGui.SetWindowFontScale(target / baseSize);
        }

        public void Dispose()
        {
            ImGui.SetWindowFontScale(1f);
            font?.Dispose();
        }
    }

    /// <summary>Größe des Textes in Pixeln.</summary>
    public static Vector2 Measure(TextStyle style, string text, float autoSize)
    {
        if (!style.Visible || string.IsNullOrEmpty(text)) return Vector2.Zero;
        using var _ = new Scope(style.Effective, autoSize);
        return ImGui.CalcTextSize(Safe(text));
    }

    /// <summary>
    /// Zeichen, die die aktuelle Schrift nicht hat, durch vorhandene ersetzen (Zahlenschriften wie
    /// Meidinger/JupiterNumeric haben kein „·“, ImGui zeichnete dann „?“). Je Zeichen die erste vorhandene Alternative, sonst Leerzeichen.
    /// Alle TextRenderer-Funktionen rufen das selbst auf; wer mit dl.AddText direkt zeichnet, sollte es auch tun.
    /// </summary>
    public static unsafe string Safe(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var font = ImGui.GetFont();
        char[]? buf = null;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch < 0x20 || char.IsSurrogate(ch) || font.FindGlyphNoFallback(ch) != null) continue;
            var r = ' ';
            foreach (var alt in Alternatives(ch))
                if (font.FindGlyphNoFallback(alt) != null)
                {
                    r = alt;
                    break;
                }

            buf ??= text.ToCharArray();
            buf[i] = r;
        }

        return buf == null ? text : new string(buf);
    }

    private static string Alternatives(char ch) => ch switch
    {
        '·' or '•' or '∙' => "·•∙|/-",
        '–' or '—' => "–—-",
        '…' => ".",
        '›' => ">",
        '‹' => "<",
        '„' or '“' or '”' => "\"",
        '‚' or '‘' or '’' => "'",
        '×' => "x",
        '\u00A0' or '\u202F' => " ",
        _ => string.Empty,
    };

    /// <summary>
    /// Sichtbare Maße eines Textes (optisch richtig zentrieren). Alle Werte relativ zur Zeichenposition:
    /// <c>Left</c>/<c>Right</c> = Tintengrenzen, <c>CapTop</c> = Oberkante der Großbuchstaben/Ziffern, <c>Baseline</c> = Grundlinie,
    /// <c>Bottom</c> = Unterkante inkl. Unterlängen. Senkrecht zentriert wird zwischen CapTop und Baseline (wie bei Schildern),
    /// damit Beschriftungen nebeneinander auf einer Linie stehen, egal ob „g“ oder „1“ darin vorkommt.
    /// </summary>
    public readonly record struct Ink(Vector2 Advance, float Left, float Right, float CapTop, float Baseline, float Top, float Bottom)
    {
        public float Width => Right - Left;
        public float CapHeight => Baseline - CapTop;
        public bool Empty => Advance == Vector2.Zero;
    }

    /// <summary>Sichtbare Maße (<see cref="Ink"/>) des Textes in diesem Stil.</summary>
    public static Ink MeasureInk(TextStyle style, string text, float autoSize, float factor = 1f)
    {
        if (!style.Visible || string.IsNullOrEmpty(text)) return default;
        using var _ = new Scope(style.Effective, autoSize, factor);
        return InkOfCurrent(text);
    }

    /// <summary>Ink des Textes mit der aktuell gesetzten ImGui-Schrift.</summary>
    public static unsafe Ink InkOfCurrent(string text)
    {
        text = Safe(text);
        var adv = ImGui.CalcTextSize(text);
        var font = ImGui.GetFont();
        var k = ImGui.GetFontSize() / MathF.Max(1f, font.FontSize);
        float l = float.MaxValue, r = float.MinValue, t = float.MaxValue, b = float.MinValue, x = 0f;
        foreach (var ch in text)
        {
            var g = font.FindGlyph(ch);
            if (g == null) continue;
            if (g->X1 > g->X0 && g->Y1 > g->Y0)
            {
                l = MathF.Min(l, x + g->X0 * k);
                r = MathF.Max(r, x + g->X1 * k);
                t = MathF.Min(t, g->Y0 * k);
                b = MathF.Max(b, g->Y1 * k);
            }

            x += g->AdvanceX * k;
        }

        if (l > r)
        {
            l = 0f;
            r = adv.X;
            t = 0f;
            b = adv.Y;
        }

        // Großbuchstaben-/Ziffernhöhe und Grundlinie aus „H“ (bei Spielschriften zuverlässig vorhanden)
        var capTop = t;
        var baseline = b;
        var h = font.FindGlyph('H');
        if (h != null && h->Y1 > h->Y0)
        {
            capTop = h->Y0 * k;
            baseline = h->Y1 * k;
        }

        return new Ink(adv, l, r, capTop, baseline, t, b);
    }

    /// <summary>
    /// Text mit der aktuellen ImGui-Schrift so zeichnen, dass seine sichtbare Mitte (Großbuchstaben-Oberkante bis Grundlinie)
    /// auf <paramref name="anchor"/>.Y liegt; waagerecht nach Tinte: <paramref name="hAlign"/> 0 = links bei anchor.X, 0,5 = mittig,
    /// 1 = rechts. <paramref name="fontSize"/> &gt; 0 = andere Größe der aktuellen Schrift. Gibt die Ink (in Zeichengröße) zurück.
    /// </summary>
    public static Ink AddTextAt(ImDrawListPtr dl, Vector2 anchor, string text, uint color, float hAlign = 0.5f, float fontSize = 0f)
    {
        if (string.IsNullOrEmpty(text)) return default;
        text = Safe(text);
        var font = ImGui.GetFont();
        var cur = ImGui.GetFontSize();
        var fs = fontSize > 0 ? fontSize : cur;
        var k = fs / MathF.Max(1f, cur);
        var i = InkOfCurrent(text);
        var ink = new Ink(i.Advance * k, i.Left * k, i.Right * k, i.CapTop * k, i.Baseline * k, i.Top * k, i.Bottom * k);
        var pos = new Vector2(anchor.X - ink.Left - ink.Width * hAlign, anchor.Y - (ink.CapTop + ink.Baseline) / 2f);
        dl.AddText(font, fs, new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y)), color, text);
        return ink;
    }

    /// <summary>
    /// Text in einem Kasten ausrichten und zeichnen, nach sichtbaren Grenzen statt nach Zeilenhöhe/Vorschub.
    /// <paramref name="hAlign"/>/<paramref name="vAlign"/>: 0 = links/oben, 0,5 = Mitte, 1 = rechts/unten (jeweils mit
    /// <paramref name="pad"/> Abstand zum Kastenrand). Senkrecht zählt die Spanne Großbuchstaben-Oberkante bis Grundlinie.
    /// Gibt die gezeichnete Ink zurück (Advance leer, wenn nichts gezeichnet wurde).
    /// </summary>
    public static Ink DrawAligned(ImDrawListPtr dl, Vector2 min, Vector2 max, string text, TextStyle style, float autoSize,
                                  float hAlign = 0.5f, float vAlign = 0.5f, float pad = 0f, float factor = 1f, float alpha = 1f)
    {
        if (!style.Visible || string.IsNullOrEmpty(text)) return default;
        var ink = MeasureInk(style, text, autoSize, factor);
        var x = min.X + pad + (max.X - min.X - 2f * pad - ink.Width) * hAlign - ink.Left;
        var y = min.Y + pad + (max.Y - min.Y - 2f * pad - ink.CapHeight) * vAlign - ink.CapTop;
        DrawScaled(dl, new Vector2(x, y), text, style, autoSize, factor, alpha);
        return ink;
    }

    /// <summary>Text zeichnen. <paramref name="autoSize"/> ist die Größe bei „automatisch“ (Pixel).</summary>
    public static Vector2 Draw(ImDrawListPtr dl, Vector2 pos, string text, TextStyle style, float autoSize, float alpha = 1f)
        => DrawScaled(dl, pos, text, style, autoSize, 1f, alpha);

    /// <summary>Faktor, mit dem der Text höchstens <paramref name="maxWidth"/> Pixel breit wird (1 = passt).</summary>
    public static float FitFactor(TextStyle style, string text, float autoSize, float maxWidth)
    {
        var w = Measure(style, text, autoSize).X;
        return w > maxWidth && w > 0 ? MathF.Max(0.3f, maxWidth / w) : 1f;
    }

    /// <summary>Wie Draw, aber mit zusätzlichem Größenfaktor.</summary>
    public static Vector2 DrawScaled(ImDrawListPtr dl, Vector2 pos, string text, TextStyle style, float autoSize, float factor, float alpha = 1f)
    {
        if (!style.Visible || string.IsNullOrEmpty(text)) return Vector2.Zero;
        var e = style.Effective;
        using var _ = new Scope(e, autoSize, factor);
        text = Safe(text);
        pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
        var fxBase = ColorPalette.Resolve(e.EffectColorSlot, e.EffectColor);
        var fx = fxBase with { W = fxBase.W * alpha };
        var o = MathF.Max(1f, MathF.Round(S));
        switch (e.Effect)
        {
            case TextEffect.Shadow:
                dl.AddText(pos + new Vector2(o, o), Theme.U32(fx), text);
                break;
            case TextEffect.Outline:
                var fxc = Theme.U32(fx);
                for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    if (dx != 0 || dy != 0)
                        dl.AddText(pos + new Vector2(dx * o, dy * o), fxc, text);
                break;
        }

        var tc = ColorPalette.Resolve(e.ColorSlot, e.Color);
        dl.AddText(pos, Theme.U32(tc with { W = tc.W * alpha }), text);
        return ImGui.CalcTextSize(text);
    }

    private static string[]? styleNames;

    /// <summary>Auswahlpunkte „Eigener Stil“ + Palettenstile (Combo übersetzt selbst).</summary>
    private static string[] StyleNames()
        => styleNames ??= new[] { "Eigener Stil" }.Concat(FontPalette.Slots.Select(s => s.Label)).ToArray();

    /// <summary>
    /// Einstellungen für einen Text: Sichtbar, Stil aus der Schriftpalette oder eigener Stil (Schrift, Größe, Farbe, Umrandung).
    /// <paramref name="id"/> muss pro Text eindeutig sein. Gibt true zurück, wenn sich etwas geändert hat.
    /// </summary>
    public static bool DrawSettings(string label, string id, TextStyle style, bool canHide = true)
    {
        var changed = false;
        if (canHide)
        {
            var vis = style.Visible;
            if (Widgets.Toggle($"{Loc.T(label)}##{id}vis", ref vis))
            {
                style.Visible = vis;
                changed = true;
            }

            if (!style.Visible) return changed;
        }
        else
        {
            Widgets.Row(label);
            ImGui.NewLine();
        }

        var ind = 14f * ImGuiHelpers.GlobalScale;
        ImGui.Indent(ind);
        try
        {
            var names = StyleNames();
            var idx = style.StyleSlot != null ? Array.FindIndex(FontPalette.Slots, s => s.Id == style.StyleSlot) + 1 : 0;
            if (Widgets.Combo($"Stil##{id}slot", ref idx, names,
                              "Stil aus der gemeinsamen Schriftpalette (im Layout-Editor unter „Schriften“ für alle Plugins einstellbar) oder ein eigener Stil nur für diesen Text."))
            {
                if (idx <= 0)
                {
                    // Eigener Stil startet mit dem Aussehen des bisherigen Palettenstils
                    if (style.StyleSlot != null && FontPalette.IsKnown(style.StyleSlot)) style.CopyLookFrom(FontPalette.Get(style.StyleSlot));
                    style.StyleSlot = null;
                }
                else
                {
                    style.StyleSlot = FontPalette.Slots[idx - 1].Id;
                }

                changed = true;
            }

            if (style.StyleSlot == null) changed |= DrawLook(id, style);
        }
        finally
        {
            ImGui.Unindent(ind);
        }

        return changed;
    }

    /// <summary>Schrift, Größe, Farbe und Umrandung eines Stils (ohne Sichtbarkeit und Stilwahl).</summary>
    public static bool DrawLook(string id, TextStyle style)
    {
        var changed = false;
        var font = (int)Normalize(style.Font) - 1;
        if (Widgets.Combo($"Schriftart##{id}font", ref font, FontNames))
        {
            style.Font = (TextFont)(font + 1);
            changed = true;
        }

        var size = style.Size;
        if (Widgets.Slider($"Größe##{id}size", ref size, 0f, 48f, size <= 0 ? Loc.T("automatisch") : "%.0f px", "0 = automatisch, passend zur Komponente"))
        {
            style.Size = MathF.Round(size);
            changed = true;
        }

        var cslot = style.ColorSlot;
        var col = style.Color;
        if (Widgets.ColorSlotRow($"{Loc.T("Farbe")}##{id}col", ref cslot, ref col, alpha: true))
        {
            style.ColorSlot = cslot;
            style.Color = col;
            changed = true;
        }

        var fx = (int)style.Effect;
        if (Widgets.Choice($"Umrandung##{id}fxl", id + "fx", ref fx, EffectNames))
        {
            style.Effect = (TextEffect)fx;
            changed = true;
        }

        if (style.Effect != TextEffect.None)
        {
            var eslot = style.EffectColorSlot;
            var ec = style.EffectColor;
            if (Widgets.ColorSlotRow($"{Loc.T("Farbe der Umrandung")}##{id}fxc", ref eslot, ref ec, alpha: true))
            {
                style.EffectColorSlot = eslot;
                style.EffectColor = ec;
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Vorschau eines Stils als Zeile (für Listen); höchstens <paramref name="maxSize"/> Pixel hoch.</summary>
    public static void Preview(TextStyle style, string text, float autoSize, float maxSize)
    {
        var e = style.Effective;
        var size = e.Size > 0 ? MathF.Min(e.Size * S, maxSize) : autoSize;
        var probe = new TextStyle { Visible = true, Size = 0 };
        probe.CopyLookFrom(e);
        probe.Size = 0;
        var pos = ImGui.GetCursorScreenPos();
        var ts = Measure(probe, text, size);
        DrawScaled(ImGui.GetWindowDrawList(), pos, text, probe, size, 1f);
        ImGui.Dummy(new Vector2(ts.X, ts.Y));
    }
}
