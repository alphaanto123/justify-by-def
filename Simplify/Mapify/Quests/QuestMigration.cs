using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json.Linq;

namespace Mapify.Quests;

/// <summary>
/// Übernimmt beim ersten Start mit Auftragsliste die Einstellungen aus Simplify (bis Simplify 0.1.40 lag die
/// Auftragsliste dort): Objekt „Quests“ und Position/Skalierung/Sperre aus Layout["simplify.quests"].
/// </summary>
public static class QuestMigration
{
    public static void Run(Configuration cfg)
    {
        if (cfg.QuestsMigrated) return;
        cfg.QuestsMigrated = true;
        try
        {
            var dir = MapModule.PluginInterface.ConfigFile.DirectoryName;
            var file = dir == null ? null : new FileInfo(Path.Combine(dir, "Simplify.json"));
            if (file is not { Exists: true })
            {
                MapModule.Log.Information("[Mapify] Auftragsliste: keine Simplify-Einstellungen gefunden, Standard bleibt");
                return;
            }

            var root = JObject.Parse(File.ReadAllText(file.FullName));
            if (root["Quests"] is JObject quests)
            {
                StripTypes(quests);
                var migrated = quests.ToObject<QuestListSettings>();
                if (migrated != null)
                {
                    // In Simplify gab es diese Felder noch nicht: Standardwerte von Mapify behalten
                    var fresh = new QuestListSettings();
                    migrated.Floating = fresh.Floating;
                    migrated.MapMode = fresh.MapMode;
                    migrated.SidebarWidth = fresh.SidebarWidth;
                    migrated.SidebarOpen = fresh.SidebarOpen;
                    migrated.HideFloatingWithMap = fresh.HideFloatingWithMap;
                    // Hauptschalter von Simplify zählt nur, wenn Simplify selbst an war
                    var simplifyOn = root["Enabled"]?.Type != JTokenType.Boolean || root["Enabled"]!.Value<bool>();
                    migrated.Enabled = quests["Enabled"]?.Value<bool>() == true && simplifyOn;
                    cfg.Quests = migrated;
                }
            }

            if (root["Layout"] is JObject layout && layout["simplify.quests"] is JObject entry)
            {
                if (entry["Position"] is JObject pos)
                {
                    var x = ReadFloat(pos["X"]);
                    var y = ReadFloat(pos["Y"]);
                    if (!float.IsNaN(x) && !float.IsNaN(y)) cfg.Quests.Position = new Vector2(x, y);
                }

                var scale = ReadFloat(entry["Scale"]);
                if (!float.IsNaN(scale) && scale > 0) cfg.Quests.Scale = scale;
                if (entry["Locked"]?.Type == JTokenType.Boolean) cfg.Quests.Locked = entry["Locked"]!.Value<bool>();
            }

            MapModule.Log.Information($"[Mapify] Auftragsliste aus Simplify übernommen (an: {cfg.Quests.Enabled})");
        }
        catch (Exception ex)
        {
            MapModule.Log.Warning(ex, "[Mapify] Auftragsliste: Simplify-Einstellungen konnten nicht übernommen werden");
        }
        finally
        {
            cfg.Save();
        }
    }

    private static float ReadFloat(JToken? t)
    {
        if (t == null) return float.NaN;
        try
        {
            return t.Type switch
            {
                JTokenType.Float or JTokenType.Integer => t.Value<float>(),
                JTokenType.String => float.TryParse(t.Value<string>(), System.Globalization.NumberStyles.Float,
                                                    System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : float.NaN,
                _ => float.NaN,
            };
        }
        catch
        {
            return float.NaN;
        }
    }

    /// <summary>Typangaben von Simplify ($type „…, Simplify“) entfernen, sonst sucht Json.NET nach Simplify-Typen.</summary>
    private static void StripTypes(JToken token)
    {
        if (token is JObject o)
        {
            o.Remove("$type");
            foreach (var p in o.Properties().ToList()) StripTypes(p.Value);
        }
        else if (token is JArray a)
        {
            foreach (var c in a) StripTypes(c);
        }
    }
}
