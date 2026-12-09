using System;
using System.Numerics;

namespace Simplify.Hud;

/// <summary>
/// Feld-Darstellung und Aufleuchten einer Kommandoleiste (bzw. des kombinierten Elements).
/// Liegt je Element in <see cref="LayoutEntry.Slots"/>; neue Elemente übernehmen die Vorgaben aus der Konfiguration.
/// </summary>
[Serializable]
public class SlotLook
{
    public float SlotSize { get; set; } = 40f;
    public float SlotSpacing { get; set; } = 4f;
    public float SlotRounding { get; set; } = 0.2f;
    public bool ShowEmptySlots { get; set; } = true;
    public bool ShowProcGlow { get; set; } = true;
    public bool DimUnusable { get; set; } = true;
    public bool FlashEnabled { get; set; } = true;
    public FlashStyle FlashStyle { get; set; } = FlashStyle.Flash;
    public float FlashDuration { get; set; } = 0.25f;
    public float FlashStrength { get; set; } = 0.8f;
    /// <summary>Alpha 0 = Akzentfarbe.</summary>
    public Vector4 FlashColor { get; set; } = Vector4.Zero;
    /// <summary>Platz der gemeinsamen Farbpalette (null = eigene Farbe bzw. Akzent, wenn keine gesetzt).</summary>
    public string? FlashColorSlot { get; set; }
    public bool FlashWhileHeld { get; set; } = true;
    public bool ShowImmersifySprintKey { get; set; } = true;

    /// <summary>Kopie der bisherigen gemeinsamen Werte (Übernahme alter Einstellungen).</summary>
    public static SlotLook From(Configuration c) => new()
    {
        SlotSize = c.SlotSize,
        SlotSpacing = c.SlotSpacing,
        SlotRounding = c.SlotRounding,
        ShowEmptySlots = c.ShowEmptySlots,
        ShowProcGlow = c.ShowProcGlow,
        DimUnusable = c.DimUnusable,
        FlashEnabled = c.FlashEnabled,
        FlashStyle = c.FlashStyle,
        FlashDuration = c.FlashDuration,
        FlashStrength = c.FlashStrength,
        FlashColor = c.FlashColor,
        FlashColorSlot = c.FlashColorSlot,
        FlashWhileHeld = c.FlashWhileHeld,
        ShowImmersifySprintKey = c.ShowImmersifySprintKey,
    };
}
