using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SharedUi;

/// <summary>
/// Wechsel zwischen den Einstellungsfenstern der Plugins (Auswahl am Namen oben links im <see cref="ModernWindow"/>).
/// Jedes Plugin stellt per IPC bereit:
///   SharedUi.Switch.v1.Brand.&lt;Plugin&gt; → "Name\nFontAwesome-Code" (zum Zeichnen in der Auswahl)
///   SharedUi.Switch.v1.Open.&lt;Plugin&gt;(x, y, w, h) → öffnet das Einstellungsfenster an dieser Stelle.
/// Ältere Builds ohne diese Kanäle werden über Dalamud (OpenConfigUi) geöffnet.
/// </summary>
public static class PluginSwitch
{
    /// <summary>Bekannte Plugins (InternalName), auch wenn sie den Kanal noch nicht kennen.</summary>
    private static readonly string[] Known = { "Simplify", "Immersify", "Mapify" };

    public readonly record struct Entry(string Name, FontAwesomeIcon Icon, bool Ipc, IExposedPlugin? Plugin);

    private static IDalamudPluginInterface? pi;
    private static string self = "";
    private static ICallGateProvider<string>? brandGate;
    private static ICallGateProvider<float, float, float, float, bool>? openGate;
    private static readonly List<ModernWindow> Windows = new();
    private static List<Entry> cache = new();
    private static long cacheAt;

    public static bool Initialized => pi != null;

    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName)
    {
        if (pi != null) return;
        pi = pluginInterface;
        self = pluginName;
        try
        {
            brandGate = pi.GetIpcProvider<string>("SharedUi.Switch.v1.Brand." + pluginName);
            brandGate.RegisterFunc(() =>
            {
                var w = Windows.FirstOrDefault();
                return w == null ? "" : w.Brand + "\n" + (int)w.BrandIcon;
            });
            openGate = pi.GetIpcProvider<float, float, float, float, bool>("SharedUi.Switch.v1.Open." + pluginName);
            openGate.RegisterFunc((x, y, w, h) =>
            {
                var win = Windows.FirstOrDefault();
                if (win == null) return false;
                win.OpenAt(new Vector2(x, y), new Vector2(w, h));
                return true;
            });
        }
        catch (Exception)
        {
            // ohne Kanal ist dieses Plugin nur über Dalamud erreichbar
        }
    }

    public static void Register(ModernWindow window)
    {
        if (!Windows.Contains(window)) Windows.Add(window);
    }

    public static void Dispose()
    {
        try { brandGate?.UnregisterFunc(); } catch (Exception) { }
        try { openGate?.UnregisterFunc(); } catch (Exception) { }
        brandGate = null;
        openGate = null;
        Windows.Clear();
        cache = new();
        pi = null;
    }

    /// <summary>Andere geladene Plugins mit Einstellungsfenster (alle 2 s neu ermittelt).</summary>
    public static IReadOnlyList<Entry> Others()
    {
        if (pi == null) return Array.Empty<Entry>();
        var now = Environment.TickCount64;
        if (now - cacheAt < 2000) return cache;
        cacheAt = now;
        var list = new List<Entry>();
        try
        {
            foreach (var p in pi.InstalledPlugins)
            {
                if (!p.IsLoaded || p.InternalName == self) continue;
                string? brand = null;
                try { brand = pi.GetIpcSubscriber<string>("SharedUi.Switch.v1.Brand." + p.InternalName).InvokeFunc(); }
                catch (Exception) { /* Kanal fehlt */ }

                if (!string.IsNullOrEmpty(brand))
                {
                    var parts = brand.Split('\n');
                    var icon = parts.Length > 1 && int.TryParse(parts[1], out var code) ? (FontAwesomeIcon)code : FontAwesomeIcon.Cog;
                    list.Add(new Entry(parts[0], icon, true, p));
                }
                else if (Array.IndexOf(Known, p.InternalName) >= 0 && p.HasConfigUi)
                {
                    var icon = p.InternalName switch
                    {
                        "Simplify" => FontAwesomeIcon.ThLarge,
                        "Immersify" => FontAwesomeIcon.Walking,
                        "Mapify" => FontAwesomeIcon.MapMarkedAlt,
                        _ => FontAwesomeIcon.Cog,
                    };
                    list.Add(new Entry(p.InternalName, icon, false, p));
                }
            }
        }
        catch (Exception)
        {
            // Liste bleibt leer
        }

        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        cache = list;
        return cache;
    }

    /// <summary>Öffnet das Einstellungsfenster eines anderen Plugins an derselben Stelle. true = hat geklappt.</summary>
    public static bool Open(Entry e, Vector2 pos, Vector2 size)
    {
        if (pi == null || e.Plugin == null) return false;
        if (e.Ipc)
        {
            try
            {
                if (pi.GetIpcSubscriber<float, float, float, float, bool>("SharedUi.Switch.v1.Open." + e.Plugin.InternalName)
                      .InvokeFunc(pos.X, pos.Y, size.X, size.Y))
                    return true;
            }
            catch (Exception) { /* weiter mit Dalamud */ }
        }

        try
        {
            e.Plugin.OpenConfigUi();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
