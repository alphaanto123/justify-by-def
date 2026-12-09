using System;

namespace Mapify.Map;

/// <summary>
/// Schrift für Ortsnamen auf der Karte: Spiel-/Palettenschrift in exakter Pixelgröße über SharedUi.TextRenderer,
/// damit vergrößerte Namen scharf bleiben (nie die UI-Schrift hochskalieren). „Standard“ wird als Axis gezeichnet.
/// </summary>
public static class LabelFont
{
    /// <summary>Schrift in der gewünschten Pixelgröße auf den ImGui-Stapel legen (null, solange nicht geladen).</summary>
    public static IDisposable? Push(float sizePx) => Push(sizePx, SharedUi.TextFont.Axis);

    /// <summary>Wie <see cref="Push(float)"/>, mit Schriftfamilie.</summary>
    public static IDisposable? Push(float sizePx, SharedUi.TextFont font)
    {
        // TextRenderer rechnet die globale Skalierung des Font-Atlas selbst heraus (sonst doppelt skaliert)
        var h = SharedUi.TextRenderer.SizedHandle(font, Math.Clamp(sizePx, 8f, 64f));
        return h is { Available: true } ? h.Push() : null;
    }

    /// <summary>Die Schrift-Handles verwaltet TextRenderer; hier gibt es nichts mehr freizugeben.</summary>
    public static void Dispose()
    {
    }
}
