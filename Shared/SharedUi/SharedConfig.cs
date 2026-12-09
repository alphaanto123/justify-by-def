using System;
using System.IO;

namespace SharedUi;

/// <summary>
/// Gemeinsamer Einstellungsordner von Simplify und Immersify (pluginConfigs\SharedUi): Palette, Schriften, Größen,
/// Bewegung, Gamecontroller und weitere geteilte Dateien.
/// </summary>
public static partial class SharedConfig
{
    public const string FolderName = "SharedUi";

    private static bool prepared;

    /// <summary>Gemeinsamer Ordner unterhalb von <paramref name="root"/> (pluginConfigs).</summary>
    public static string Dir(string root)
    {
        if (!prepared)
        {
            prepared = true;
            try { PrepareFolder(root); }
            catch (Exception) { /* ohne Vorbereitung weiter */ }
        }
        return Path.Combine(root, FolderName);
    }

    /// <summary>Optionaler Schritt vor dem ersten Zugriff (z. B. Übernahme älterer Einstellungen).</summary>
    static partial void PrepareFolder(string root);
}
