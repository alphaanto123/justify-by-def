using System;
using System.Numerics;

namespace Simplify.Hud.GameWindows;

/// <summary>
/// Gemeinsame Einstellungen eines ersetzten Spielfensters (Inventar, Charakter, Kommandoliste …), gespeichert in
/// <see cref="Configuration.GameWindows"/> unter der Element-Id. Position, Skalierung und Sperre stehen wie bei allen
/// Elementen in <see cref="Configuration.Entry"/>.
/// </summary>
[Serializable]
public class GameWindowSettings
{
    /// <summary>Simplify übernimmt das Fenster (Seite „Fenster“ bzw. Anzeige im Layout-Editor).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Taste/Hauptmenü öffnen dieses Fenster statt des Originals.</summary>
    public bool ReplaceNative { get; set; } = true;

    /// <summary>Größe bei 100 % (px vor Dalamud-Skalierung). 0 = Standardgröße des Fensters.</summary>
    public float Width { get; set; }
    public float Height { get; set; }

    /// <summary>Deckkraft des Fensterhintergrunds.</summary>
    public float Opacity { get; set; } = 0.96f;

    /// <summary>Fensterhintergrund als Farbverlauf.</summary>
    /// <summary>Nur noch zum Übernehmen aus 0.1.117 (Verlauf liegt jetzt in den Farbebenen).</summary>
    public SharedUi.GradientFill? Gradient { get; set; }

    /// <summary>Einstellungen eines Fensters (legt sie beim ersten Zugriff an).</summary>
    public static GameWindowSettings For(string id, bool enabledByDefault = true)
    {
        var all = Plugin.Configuration.GameWindows;
        if (!all.TryGetValue(id, out var s)) all[id] = s = new GameWindowSettings { Enabled = enabledByDefault };
        return s;
    }

    public Vector2 SizeOr(Vector2 def) => new(Width > 0 ? Width : def.X, Height > 0 ? Height : def.Y);
}
