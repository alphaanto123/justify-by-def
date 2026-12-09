using System.Collections.Generic;
using SharedUi.Layout;

namespace Simplify.Hud;

/// <summary>
/// Verbindung der Simplify-Elemente zum gemeinsamen Layout-Editor von Simplify und Immersify
/// (<see cref="LayoutHub"/> in SharedUi). Raster, Einrasten, Ziehen und Sperren zeichnet das Modul selbst;
/// Simplify liefert nur Rechtecke, nimmt Positionen entgegen und speichert sie.
/// </summary>
public static class LayoutMode
{
    /// <summary>Alle verschiebbaren Elemente von Simplify (Reihenfolge = Zeichenreihenfolge).</summary>
    public static readonly List<HudWindow> Elements = new();

    /// <summary>Layout-Editor offen (in Simplify oder Immersify)?</summary>
    public static bool Active => LayoutHub.Active;

    public static void Toggle() => LayoutHub.Toggle();

    /// <summary>Alle Elemente beim gemeinsamen Layout-Editor anmelden (nach LayoutHub.Init).</summary>
    public static void RegisterAll()
    {
        foreach (var e in Elements)
            LayoutHub.Register(e.ToLayoutElement());
    }
}
