using System;
using System.Collections.Generic;

namespace Simplify.Hud.Menus;

/// <summary>
/// Einstellungen der übrigen Spielmenüs (Kommandoliste, Sammlung, Erfolge), in <see cref="Configuration.Menus"/>.
/// Fensterrahmen (an/aus, Original ersetzen, Größe, Deckkraft) liegen in der gemeinsamen Fensterbasis.
/// </summary>
[Serializable]
public class MenuSettings
{
    /// <summary>Einstellungen je Seite (Schlüssel = Element-Id, z. B. „simplify.mounts“).</summary>
    public Dictionary<string, MenuPageSettings> Pages { get; set; } = new();

    /// <summary>Kommandoliste auch ins Bündelfenster „Sammlung“ aufnehmen (an/aus des Bündels: GameWindows["simplify.collection"]).</summary>
    public bool BundleActions { get; set; }

    /// <summary>Zuletzt offener Reiter im Bündel.</summary>
    public string BundleTab { get; set; } = "simplify.mounts";

    public MenuPageSettings Page(string id)
    {
        if (!Pages.TryGetValue(id, out var p))
        {
            p = new MenuPageSettings();
            Pages[id] = p;
        }

        return p;
    }
}

[Serializable]
public class MenuPageSettings
{
    /// <summary>0 = Kacheln, 1 = Liste.</summary>
    public int View { get; set; }

    /// <summary>Kachelgröße (px bei 100 %).</summary>
    public float TileSize { get; set; } = 56f;

    /// <summary>Noch nicht erhaltene Einträge zeigen (abgedunkelt mit Schloss).</summary>
    public bool ShowLocked { get; set; }

    /// <summary>Namen unter den Kacheln zeigen.</summary>
    public bool ShowNames { get; set; } = true;

    /// <summary>0 = Spielreihenfolge, 1 = Name, 2 = Stufe/neueste zuerst.</summary>
    public int Sort { get; set; }

    /// <summary>Favoriten (stehen oben in eigener Gruppe).</summary>
    public HashSet<uint> Favorites { get; set; } = new();

    /// <summary>Zuletzt gewählte Gruppe (Reiterchip), leer = alle.</summary>
    public string Group { get; set; } = "";

    /// <summary>Klick benutzt den Eintrag sofort (sonst nur Doppelklick).</summary>
    public bool SingleClickUse { get; set; } = true;
}
