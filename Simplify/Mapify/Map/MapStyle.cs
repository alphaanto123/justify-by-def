using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace Mapify.Map;

/// <summary>Farbthema der Kartentextur.</summary>
public enum MapColorTheme
{
    Standard,
    Nacht,
    Papier,
    Sepia,
    Blaupause,
    Smaragd,
}

/// <summary>
/// Färbt Kartentexturen nach einem Farbthema um. Jede Textur wird einmal im Hintergrund umgerechnet
/// (Helligkeit → Verlauf von „Papier“ zu „Tinte“, Wasserflächen in der Akzentfarbe) und zwischengespeichert.
/// Bis die Umrechnung fertig ist, wird die Originaltextur gezeigt.
/// </summary>
public static class MapStyle
{
    public static readonly string[] ThemeNames = { "Standard", "Nacht (Schwarz/Weiß)", "Papier (Weiß/Schwarz)", "Sepia", "Blaupause", "Smaragd" };

    /// <summary>Vorgabe-Akzentfarbe (Wasser, Hervorhebungen) je Thema.</summary>
    public static Vector4 DefaultAccent(MapColorTheme theme) => theme switch
    {
        MapColorTheme.Nacht => new Vector4(0.20f, 0.65f, 1.00f, 1f),
        MapColorTheme.Papier => new Vector4(0.15f, 0.45f, 0.95f, 1f),
        MapColorTheme.Sepia => new Vector4(0.30f, 0.50f, 0.55f, 1f),
        MapColorTheme.Blaupause => new Vector4(1.00f, 0.80f, 0.30f, 1f),
        MapColorTheme.Smaragd => new Vector4(0.30f, 0.95f, 0.65f, 1f),
        _ => new Vector4(1f),
    };

    /// <summary>(Papier = helle Kartenfläche, Tinte = Linien/Beschriftung) je Thema.</summary>
    private static (Vector3 Paper, Vector3 Ink) Colors(MapColorTheme theme) => theme switch
    {
        MapColorTheme.Nacht => (new Vector3(0.055f, 0.06f, 0.07f), new Vector3(0.93f, 0.94f, 0.96f)),
        MapColorTheme.Papier => (new Vector3(0.97f, 0.97f, 0.96f), new Vector3(0.08f, 0.08f, 0.09f)),
        MapColorTheme.Sepia => (new Vector3(0.93f, 0.85f, 0.69f), new Vector3(0.27f, 0.17f, 0.08f)),
        MapColorTheme.Blaupause => (new Vector3(0.07f, 0.20f, 0.42f), new Vector3(0.86f, 0.93f, 1.00f)),
        MapColorTheme.Smaragd => (new Vector3(0.04f, 0.09f, 0.075f), new Vector3(0.70f, 1.00f, 0.86f)),
        _ => (Vector3.One, Vector3.Zero),
    };

    /// <summary>Hintergrundfarbe außerhalb der Kartentextur.</summary>
    public static Vector4 OutsideColor(MapColorTheme theme)
    {
        if (theme == MapColorTheme.Standard) return new Vector4(0.05f, 0.05f, 0.06f, 1f);
        var (paper, ink) = Colors(theme);
        var lum = paper.X * 0.3f + paper.Y * 0.59f + paper.Z * 0.11f;
        var c = lum > 0.5f ? paper * 0.82f : paper * 0.7f;
        return new Vector4(c, 1f);
    }

    /// <summary>
    /// Farben für die Gebietsflächen der Regionskarten (hellgraue Icons, per Tint eingefärbt) im Thema.
    /// null = Standard (Pergament-Tint des Renderers).
    /// </summary>
    public static (Vector4 Fill, Vector4 Hover, Vector4 Outline)? AreaColors(Configuration cfg)
    {
        var theme = cfg.MapColorTheme;
        if (theme == MapColorTheme.Standard) return null;
        var (paper, ink) = Colors(theme);
        var accent = cfg.MapThemeAccent is { W: > 0 } a ? a : DefaultAccent(theme);
        var lum = paper.X * 0.3f + paper.Y * 0.59f + paper.Z * 0.11f;
        // Fläche leicht vom Hintergrund abgesetzt: auf dunklem Papier etwas heller, auf hellem etwas dunkler
        var fill = lum < 0.5f ? Vector3.Lerp(paper, ink, 0.12f) : Vector3.Lerp(paper, ink, 0.06f);
        var hover = Vector3.Lerp(fill, new Vector3(accent.X, accent.Y, accent.Z), 0.45f);
        return (new Vector4(fill, 1f), new Vector4(hover, 1f), new Vector4(ink, 0.45f));
    }

    /// <summary>Aktives Thema für Karte bzw. Minimap.</summary>
    public static MapColorTheme ActiveTheme(Configuration cfg, bool minimap)
        => minimap && !cfg.MinimapUseMapTheme ? cfg.MinimapColorTheme : cfg.MapColorTheme;

    private sealed class Entry
    {
        public IDalamudTextureWrap? Wrap;
        public bool Failed;
        public long LastUsed;
    }

    private static readonly Dictionary<string, Entry> Cache = new();
    private static long frame;
    private const int MaxEntries = 8;

    /// <summary>Umgefärbte Textur für den Pfad, oder null (Standard-Thema, noch in Arbeit oder fehlgeschlagen).</summary>
    public static IDalamudTextureWrap? Get(string path, MapColorTheme theme, Vector4 accent, float strength)
    {
        if (theme == MapColorTheme.Standard) return null;
        frame++;
        var key = $"{path}|{(int)theme}|{accent.X:0.00},{accent.Y:0.00},{accent.Z:0.00}|{strength:0.00}";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var e))
            {
                e.LastUsed = frame;
                return e.Wrap;
            }

            Evict();
            var entry = new Entry { LastUsed = frame };
            Cache[key] = entry;
            Task.Run(() => Build(path, theme, accent, strength, entry));
            return null;
        }
    }

    private static void Evict()
    {
        while (Cache.Count >= MaxEntries)
        {
            string? oldest = null;
            long best = long.MaxValue;
            foreach (var (k, v) in Cache)
                if (v.LastUsed < best && (v.Wrap != null || v.Failed))
                {
                    best = v.LastUsed;
                    oldest = k;
                }

            if (oldest == null) return;
            Cache[oldest].Wrap?.Dispose();
            Cache.Remove(oldest);
        }
    }

    public static void Dispose()
    {
        lock (Cache)
        {
            foreach (var e in Cache.Values) e.Wrap?.Dispose();
            Cache.Clear();
        }
    }

    private static async Task Build(string path, MapColorTheme theme, Vector4 accent, float strength, Entry entry)
    {
        try
        {
            var tex = MapModule.DataManager.GetFile<Lumina.Data.Files.TexFile>(path);
            if (tex == null)
            {
                entry.Failed = true;
                return;
            }

            int w = tex.Header.Width, h = tex.Header.Height;
            var src = tex.ImageData; // B8G8R8A8
            if (src.Length < w * h * 4)
            {
                entry.Failed = true;
                return;
            }

            var dst = Recolor(src, w * h, theme, accent, strength);
            var wrap = await MapModule.TextureProvider.CreateFromRawAsync(RawImageSpecification.Bgra32(w, h), dst, $"Mapify {theme} {path}");
            lock (Cache)
            {
                if (Cache.ContainsValue(entry)) entry.Wrap = wrap;
                else wrap.Dispose();
            }
        }
        catch (Exception ex)
        {
            entry.Failed = true;
            MapModule.Log.Warning(ex, $"[Mapify] Farbthema für {path} fehlgeschlagen");
        }
    }

    private static float Smooth(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Die eigentliche Umrechnung, Pixel für Pixel.</summary>
    private static byte[] Recolor(byte[] src, int count, MapColorTheme theme, Vector4 accent, float strength)
    {
        var (paper, ink) = Colors(theme);
        var acc = new Vector3(accent.X, accent.Y, accent.Z);

        // Automatische Tonwertkorrektur: 2 %- und 98 %-Perzentil der Helligkeit als Schwarz-/Weißpunkt
        var hist = new int[256];
        var n = 0;
        for (var i = 0; i < count; i += 3)
        {
            var o = i * 4;
            if (src[o + 3] < 32) continue;
            hist[(src[o] * 29 + src[o + 1] * 150 + src[o + 2] * 77) >> 8]++;
            n++;
        }

        int lo = 0, hi = 255;
        if (n > 0)
        {
            var acc2 = 0;
            for (var v = 0; v < 256; v++)
            {
                acc2 += hist[v];
                if (acc2 >= n * 0.02f)
                {
                    lo = v;
                    break;
                }
            }

            acc2 = 0;
            for (var v = 255; v >= 0; v--)
            {
                acc2 += hist[v];
                if (acc2 >= n * 0.02f)
                {
                    hi = v;
                    break;
                }
            }
        }

        if (hi - lo < 40)
        {
            lo = Math.Max(0, lo - 20);
            hi = Math.Min(255, hi + 20);
        }

        var range = (hi - lo) / 255f;
        var low = lo / 255f;
        var waterTint = Vector3.Lerp(paper, acc, 0.55f);

        var dst = new byte[count * 4];
        for (var i = 0; i < count; i++)
        {
            var o = i * 4;
            var b = src[o] / 255f;
            var g = src[o + 1] / 255f;
            var r = src[o + 2] / 255f;
            var a = src[o + 3];

            var lum = 0.299f * r + 0.587f * g + 0.114f * b;
            var l = Math.Clamp((lum - low) / range, 0f, 1f);

            // Wasser: deutlich blauer als rot
            var water = Smooth(0.04f, 0.16f, b - r) * Smooth(0.05f, 0.2f, b);
            var inkAmount = MathF.Pow(1f - l, 1.35f);

            var basis = Vector3.Lerp(paper, waterTint, water * 0.9f);
            var col = Vector3.Lerp(basis, ink, inkAmount);
            // Ein Hauch der Originalfarbe für Tiefe (abhängig von der Stärke)
            var orig = new Vector3(r, g, b);
            col = Vector3.Lerp(orig, col, strength);

            dst[o] = (byte)(Math.Clamp(col.Z, 0f, 1f) * 255f);
            dst[o + 1] = (byte)(Math.Clamp(col.Y, 0f, 1f) * 255f);
            dst[o + 2] = (byte)(Math.Clamp(col.X, 0f, 1f) * 255f);
            dst[o + 3] = a;
        }

        return dst;
    }
}
