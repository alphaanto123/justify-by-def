using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;

namespace Simplify.Hud;

/// <summary>
/// Gemeinsame Darstellung jedes Elements: Hintergrundfläche, Rand, Ecken und Innenabstand.
/// Liegt je Element in <see cref="LayoutEntry.Look"/> und wird im Panel des Layout-Editors eingestellt.
/// </summary>
[Serializable]
public class PanelStyle
{
    public bool Enabled { get; set; }
    /// <summary>Flächenfarbe; Alpha 0 = Fensterfarbe des Designs.</summary>
    public Vector4 Color { get; set; } = Vector4.Zero;
    public string? ColorSlot { get; set; }
    public float Opacity { get; set; } = 0.78f;
    public bool Border { get; set; } = true;
    /// <summary>Randfarbe; Alpha 0 = Randfarbe des Designs.</summary>
    public Vector4 BorderColor { get; set; } = Vector4.Zero;
    public string? BorderColorSlot { get; set; }
    public float BorderWidth { get; set; } = 1f;
    public float Rounding { get; set; } = 10f;
    public float Padding { get; set; } = 8f;
    /// <summary>Farbverlauf der Fläche (statt Vollfarbe), eigene Panel-Gruppe „Farbverlauf“.</summary>
    /// <summary>Nur noch zum Übernehmen aus 0.1.117 (Verlauf liegt jetzt in den Farbebenen).</summary>
    public GradientFill? Gradient { get; set; }

    private static float S => HudScale.S;

    public float PadPx => Enabled ? Padding * S : 0f;

    public Vector4 FillColor => !string.IsNullOrEmpty(ColorSlot) ? ColorPalette.Resolve(ColorSlot, Vector4.One)
        : Color.W > 0 ? Color : Theme.P.WindowBg;
    public Vector4 LineColor => !string.IsNullOrEmpty(BorderColorSlot) ? ColorPalette.Resolve(BorderColorSlot, Vector4.One)
        : BorderColor.W > 0 ? BorderColor : Theme.P.Border;

    public void Draw(ImDrawListPtr dl, Vector2 min, Vector2 max)
    {
        if (!Enabled) return;
        var r = Rounding * S;
        SharedUi.Gradient.Rect(dl, min, max, ColorScopes.Gradient, FillColor with { W = Opacity }, r);
        if (Border && BorderWidth > 0)
            dl.AddRect(min, max, Theme.U32(LineColor with { W = MathF.Min(1f, Opacity + 0.15f) }), r, ImDrawFlags.None, BorderWidth * S);
    }

    /// <summary>Einstellungen im Panel des Layout-Editors.</summary>
    public bool DrawSettings(string id)
    {
        var changed = false;
        Widgets.Section("Hintergrund", "Fläche hinter dem Element, wie beim kombinierten Element.");
        Widgets.BeginCard();
        var en = Enabled;
        if (Widgets.Toggle($"{Loc.T("Hintergrundfläche")}##pe{id}", ref en))
        {
            Enabled = en;
            changed = true;
        }

        if (Enabled)
        {
            var op = Opacity;
            if (Widgets.SliderPercent($"{Loc.T("Deckkraft")}##po{id}", ref op, 0f, 1f))
            {
                Opacity = op;
                changed = true;
            }

            var slot = ColorSlot;
            var col = FillColor;
            if (Widgets.ColorSlotRow(Loc.T("Farbe") + "##pc" + id, ref slot, ref col))
            {
                ColorSlot = slot;
                Color = col with { W = 1f };
                changed = true;
            }

            var pad = Padding;
            if (Widgets.Slider($"{Loc.T("Innenabstand")}##pp{id}", ref pad, 0f, 24f, "%.0f px"))
            {
                Padding = pad;
                changed = true;
            }

            var rnd = Rounding;
            if (Widgets.Slider($"{Loc.T("Ecken")}##pr{id}", ref rnd, 0f, 24f, "%.0f px"))
            {
                Rounding = rnd;
                changed = true;
            }

            var b = Border;
            if (Widgets.Toggle($"{Loc.T("Rand")}##pb{id}", ref b))
            {
                Border = b;
                changed = true;
            }

            if (Border)
            {
                var bw = BorderWidth;
                if (Widgets.Slider($"{Loc.T("Randstärke")}##pw{id}", ref bw, 0.5f, 4f, "%.1f px"))
                {
                    BorderWidth = bw;
                    changed = true;
                }

                var bslot = BorderColorSlot;
                var bc = LineColor;
                if (Widgets.ColorSlotRow(Loc.T("Randfarbe") + "##pbc" + id, ref bslot, ref bc))
                {
                    BorderColorSlot = bslot;
                    BorderColor = bc with { W = 1f };
                    changed = true;
                }
            }
        }

        Widgets.EndCard();
        return changed;
    }
}
