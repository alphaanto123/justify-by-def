using System;
using System.IO;
using System.Text.Json;
using Dalamud.Plugin;

namespace SharedUi;

/// <summary>Wie Größen von Elementen angezeigt und eingegeben werden.</summary>
public enum SizeUnit
{
    Prozent,
    Pixel,
}

/// <summary>
/// Gemeinsame Vorgabe von Simplify und Immersify: Elementgrößen im Layout-Editor und in den Panels
/// entweder als Prozent oder als Pixel. Gespeichert in pluginConfigs\SharedUi\units.json, jedes Plugin liest die Datei
/// höchstens einmal pro Sekunde neu ein (Änderung in einem Plugin gilt so sofort überall).
/// </summary>
public static class SizeUnits
{
    public static readonly string[] Names = { "Prozent", "Pixel" };

    private sealed class UnitsFile
    {
        public SizeUnit Unit { get; set; } = SizeUnit.Prozent;
    }

    private static string? file;
    private static SizeUnit unit = SizeUnit.Prozent;
    private static long nextCheck;
    private static DateTime stamp;

    public static void Init(IDalamudPluginInterface pluginInterface)
    {
        if (file != null) return;
        try
        {
            var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
            file = Path.Combine(SharedConfig.Dir(root), "units.json");
        }
        catch (Exception)
        {
            file = null;
        }

        Reload();
    }

    /// <summary>Aktuelle Einheit (Standard Prozent).</summary>
    public static SizeUnit Unit
    {
        get
        {
            var now = Environment.TickCount64;
            if (now >= nextCheck)
            {
                nextCheck = now + 1000;
                Reload();
            }

            return unit;
        }
        set
        {
            unit = value;
            try
            {
                if (file == null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, JsonSerializer.Serialize(new UnitsFile { Unit = value }));
                stamp = File.GetLastWriteTimeUtc(file);
            }
            catch (Exception)
            {
                // nur für diese Sitzung
            }
        }
    }

    public static bool Pixel => Unit == SizeUnit.Pixel;

    private static void Reload()
    {
        try
        {
            if (file == null || !File.Exists(file)) return;
            var t = File.GetLastWriteTimeUtc(file);
            if (t == stamp) return;
            stamp = t;
            var d = JsonSerializer.Deserialize<UnitsFile>(File.ReadAllText(file));
            if (d != null) unit = d.Unit;
        }
        catch (Exception)
        {
            // alter Wert bleibt
        }
    }

    /// <summary>Größe eines Elements als Text: „120 %“ bzw. „264 × 264 px“.</summary>
    public static string Format(float scale, float w, float h) =>
        Pixel && w > 0 && h > 0
            ? $"{MathF.Round(w):0} × {MathF.Round(h):0} px"
            : (scale * 100f).ToString("0", Loc.Culture) + " %";

    /// <summary>
    /// Regler für eine Elementgröße als Skalierungsfaktor. <paramref name="basePixels"/> = Breite bei 100 % (0 = unbekannt,
    /// dann immer Prozent).
    /// </summary>
    public static bool ScaleSlider(string label, ref float scale, float min, float max, float basePixels, string? tooltip = null)
    {
        if (Pixel && basePixels > 0)
        {
            var px = scale * basePixels;
            if (!Widgets.Slider(label, ref px, min * basePixels, max * basePixels, "%.0f px", tooltip)) return false;
            scale = px / basePixels;
            return true;
        }

        return Widgets.SliderPercent(label, ref scale, min, max, tooltip);
    }

    /// <summary>Regler für eine Größe, die in Pixeln gespeichert ist; im Prozent-Modus relativ zu <paramref name="basePixels"/>.</summary>
    public static bool PixelSlider(string label, ref float pixels, float min, float max, float basePixels, string? tooltip = null)
    {
        if (Pixel || basePixels <= 0)
            return Widgets.Slider(label, ref pixels, min, max, "%.0f px", tooltip);

        var s = pixels / basePixels;
        if (!Widgets.SliderPercent(label, ref s, min / basePixels, max / basePixels, tooltip)) return false;
        pixels = MathF.Round(s * basePixels);
        return true;
    }

    /// <summary>Auswahl „Größenangaben“ (für die Einstellungen „Layout“).</summary>
    public static bool DrawChoice()
    {
        var i = (int)Unit;
        if (!Widgets.Choice("Größenangaben", "sizeunit", ref i, Names,
                            "Wie die Größe von Elementen im Layout-Editor und in den Panels angezeigt wird: in Prozent der Standardgröße oder in Pixeln. Gilt für Simplify und Immersify."))
            return false;
        Unit = (SizeUnit)i;
        return true;
    }
}
