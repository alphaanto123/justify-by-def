using System.Collections.Generic;
using System.Linq;

namespace Mapify.Map;

public enum IconCategory
{
    Kartensymbol,
    Quest,
    Fate,
}

/// <summary>
/// Kennt alle Symbole, die auf Karte/Minimap vorkommen können, mit Namen. Grundstock ist die Legende des Spiels
/// (MapSymbol-Sheet); dazu kommen Symbole, die beim Zeichnen auftauchen (Quests, FATEs, Sonstiges).
/// </summary>
public static class IconRegistry
{
    public sealed record IconInfo(uint IconId, string Name, IconCategory Category);

    private static readonly Dictionary<uint, IconInfo> Entries = new();
    private static bool loaded;
    public static int Version { get; private set; }

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            foreach (var row in MapModule.DataManager.GetExcelSheet<Lumina.Excel.Sheets.MapSymbol>())
            {
                if (row.Icon <= 0) continue;
                var name = row.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name)) continue;
                Entries.TryAdd((uint)row.Icon, new IconInfo((uint)row.Icon, name, IconCategory.Kartensymbol));
            }
        }
        catch (System.Exception ex)
        {
            MapModule.Log.Warning(ex, "[Mapify] Kartenlegende nicht lesbar");
        }

        Version++;
    }

    /// <summary>Beim Zeichnen gemeldet: Symbol merken (falls neu) und zurückgeben, ob es gezeigt werden soll.</summary>
    public static bool Allow(Configuration cfg, uint iconId, bool minimap, string? label, IconCategory category)
    {
        if (iconId == 0) return true;
        EnsureLoaded();
        if (!Entries.ContainsKey(iconId))
        {
            var name = category switch
            {
                IconCategory.Quest => string.IsNullOrWhiteSpace(label) ? "Quest-/Event-Symbol" : $"Quest-/Event-Symbol (z. B. {Short(label)})",
                IconCategory.Fate => "FATE",
                _ => string.IsNullOrWhiteSpace(label) ? $"Symbol {iconId}" : Short(label),
            };
            Entries[iconId] = new IconInfo(iconId, name, category);
            Version++;
        }

        return cfg.IconVisible(iconId, minimap);
    }

    private static string Short(string s)
    {
        s = s.Replace('\n', ' ').Trim();
        return s.Length > 40 ? s[..40] + "…" : s;
    }

    /// <summary>Alle bekannten Symbole plus versteckte, die in dieser Sitzung noch nicht aufgetaucht sind.</summary>
    public static List<IconInfo> All(Configuration cfg)
    {
        EnsureLoaded();
        var list = Entries.Values.ToList();
        foreach (var id in cfg.HiddenIconsMap.Concat(cfg.HiddenIconsMinimap).Distinct())
            if (!Entries.ContainsKey(id))
                list.Add(new IconInfo(id, $"Symbol {id}", IconCategory.Kartensymbol));
        return list.OrderBy(i => i.Category).ThenBy(i => i.Name).ThenBy(i => i.IconId).ToList();
    }
}
