using System;
using System.Reflection;

namespace SharedUi;

/// <summary>Hilfe für „Standardeinstellungen zurücksetzen“: kopiert benannte Eigenschaften aus einer frischen Konfiguration.</summary>
public static class ConfigReset
{
    /// <summary>
    /// Setzt die Eigenschaften <paramref name="names"/> von <paramref name="target"/> auf die Werte aus
    /// <paramref name="defaults"/> (z. B. <c>new Configuration()</c>). Listen/Mengen werden als neue Instanz
    /// übernommen. Unbekannte Namen lösen eine Ausnahme aus, damit Tippfehler beim Bauen/Testen auffallen.
    /// </summary>
    public static void Copy(object target, object defaults, params string[] names)
    {
        var type = target.GetType();
        foreach (var name in names)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                       ?? throw new ArgumentException($"Eigenschaft {name} gibt es in {type.Name} nicht.");
            prop.SetValue(target, prop.GetValue(defaults));
        }
    }
}
