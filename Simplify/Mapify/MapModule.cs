using System;
using System.IO;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Mapify.Map;
using Mapify.Windows;
using SPlugin = Simplify.Plugin;

namespace Mapify;

/// <summary>
/// Karte, Minimap, Kompass und Auftragsliste (früher eigenes Plugin „Mapify“, seit Simplify 0.1.59 Teil von Simplify).
/// Die Einstellungen liegen in <c>Simplify.Configuration.Map</c>; beim ersten Start werden sie aus pluginConfigs\Mapify.json übernommen.
/// Solange das alte Mapify-Plugin noch geladen ist, bleibt dieser Teil aus (keine doppelte Karte/Minimap).
/// </summary>
public sealed class MapModule : IDisposable
{
    // Dienste kommen vom Simplify-Plugin
    internal static IDalamudPluginInterface PluginInterface => SPlugin.PluginInterface;
    internal static ITextureProvider TextureProvider => SPlugin.TextureProvider;
    internal static ICommandManager CommandManager => SPlugin.CommandManager;
    internal static IClientState ClientState => SPlugin.ClientState;
    internal static IObjectTable ObjectTable => SPlugin.ObjectTable;
    internal static IPartyList PartyList => SPlugin.PartyList;
    internal static IFateTable FateTable => SPlugin.FateTable;
    internal static IDataManager DataManager => SPlugin.DataManager;
    internal static IGameGui GameGui => SPlugin.GameGui;
    internal static ICondition Condition => SPlugin.Condition;
    internal static IFramework Framework => SPlugin.Framework;
    internal static IAddonLifecycle AddonLifecycle => SPlugin.AddonLifecycle;
    internal static IAgentLifecycle AgentLifecycle => SPlugin.AgentLifecycle;
    internal static IPluginLog Log => SPlugin.Log;
    internal static IGameInteropProvider Interop => SPlugin.Interop;

    internal static Configuration Configuration => SPlugin.Configuration.Map;
    public static string VersionString => SPlugin.VersionString;

    /// <summary>Karte, Minimap, Kompass und Auftragsliste laufen (false, solange das alte Mapify-Plugin geladen ist).</summary>
    public static bool Active { get; private set; }


    private readonly SPlugin host;
    public MapCache Maps { get; } = new();
    public MapWindow MapWindow { get; private set; } = null!;
    public MinimapWindow MinimapWindow { get; private set; } = null!;
    public CompassWindow CompassWindow { get; private set; } = null!;
    public Quests.QuestListWindow QuestListWindow { get; private set; } = null!;
    public MapSettings Settings { get; private set; } = null!;
    private NativeUiController? nativeUi;
    private DateTime nextCheck = DateTime.MinValue;
    private bool warned;

    public MapModule(SPlugin host)
    {
        this.host = host;
        MapSettings.InitOnce();
        if (OldMapifyLoaded())
            WarnOldMapify();
        else
            Start();
        Framework.Update += OnUpdate;
    }

    /// <summary>
    /// Mapify-Einstellungen einmalig aus pluginConfigs\Mapify.json übernehmen (Typnamen „…, Mapify“ → „…, Simplify“).
    /// </summary>
    internal static Configuration? LoadOldMapifyConfig()
    {
        try
        {
            var dir = PluginInterface.ConfigFile.DirectoryName;
            if (dir == null) return null;
            var file = new FileInfo(Path.Combine(dir, "Mapify.json"));
            if (!file.Exists) return null;
            // Typnamen „…, Mapify“ (auch in generischen Typen „[[…, Mapify]]“) zeigen jetzt auf die Simplify-Assembly
            var json = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file.FullName), @", Mapify(?=[\]""])", ", Simplify");
            var cfg = Newtonsoft.Json.JsonConvert.DeserializeObject<Configuration>(json, new Newtonsoft.Json.JsonSerializerSettings
            {
                TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Objects,
                ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace,
                Error = (_, e) => e.ErrorContext.Handled = true,
            });
            if (cfg != null)
                Log.Information("[Simplify] Karten-Einstellungen aus Mapify.json übernommen");
            return cfg;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Simplify] Mapify.json konnte nicht übernommen werden, Karte startet mit Standardwerten");
            return null;
        }
    }

    private static bool OldMapifyLoaded()
    {
        try
        {
            return PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, "Mapify", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private void WarnOldMapify()
    {
        if (warned) return;
        warned = true;
        Log.Warning("[Simplify] Das alte Plugin Mapify ist noch geladen: Karte, Minimap, Kompass und Auftragsliste von Simplify bleiben aus, bis Mapify entfernt ist.");
        SPlugin.Chat.Print("[Simplify] Karte, Minimap, Kompass und Auftragsliste sind jetzt Teil von Simplify. Bitte das alte Plugin Mapify deaktivieren bzw. entfernen, danach übernimmt Simplify automatisch.");
    }

    /// <summary>Jede Sekunde prüfen, ob das alte Mapify geladen oder entfernt wurde.</summary>
    private void OnUpdate(IFramework _)
    {
        // Wegweisung über vnavmesh (optional): jeden Frame Ergebnis übernehmen, Anfragen gedrosselt
        if (Active)
        {
            try { NavRoute.Update(); }
            catch (Exception ex) { Log.Debug($"[Simplify] Wegweisung: {ex.Message}"); }
        }

        if (DateTime.UtcNow < nextCheck) return;
        nextCheck = DateTime.UtcNow.AddSeconds(1);
        var old = OldMapifyLoaded();
        if (old && Active)
        {
            Stop();
            WarnOldMapify();
        }
        else if (!old && !Active)
        {
            Start();
            if (warned) SPlugin.Chat.Print("[Simplify] Mapify ist entfernt, Karte und Minimap laufen jetzt in Simplify.");
            warned = false;
        }
    }

    private void Start()
    {
        if (Active) return;
        NeighborQuests.Maps = Maps;
        MapWindow = new MapWindow(this);
        MinimapWindow = new MinimapWindow(this);
        CompassWindow = new CompassWindow(this);
        QuestListWindow = new Quests.QuestListWindow(this);
        Settings = new MapSettings(this);
        host.WindowSystem.AddWindow(MapWindow);
        host.WindowSystem.AddWindow(MinimapWindow);
        host.WindowSystem.AddWindow(CompassWindow);
        host.WindowSystem.AddWindow(QuestListWindow);

        // Klick auf einen Auftrag: direkt die eigene Karte öffnen, solange sie die Originalkarte ersetzt
        Quests.QuestData.MapOpener = q =>
        {
            if (!Configuration.MapReplacesNativeMap()) return false;
            MapWindow.Open(q.MapId, q.IsLeve ? 0u : 0x10000u + q.QuestId, q.Name);
            return true;
        };

        nativeUi = new NativeUiController(this);
        Settings.RegisterLayout();

        // Befehle: /simplify map|minimap|compass (Plugin.OnCommand)
        Active = true;
        Log.Information("[Simplify] Karte, Minimap, Kompass und Auftragsliste gestartet");
    }

    private void Stop()
    {
        if (!Active) return;
        Active = false;
        Settings.UnregisterLayout();
        Quests.QuestData.MapOpener = null;
        nativeUi?.Dispose();
        nativeUi = null;
        host.WindowSystem.RemoveWindow(MapWindow);
        host.WindowSystem.RemoveWindow(MinimapWindow);
        host.WindowSystem.RemoveWindow(CompassWindow);
        host.WindowSystem.RemoveWindow(QuestListWindow);
        MapStyle.Dispose();
        LabelFont.Dispose();
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        Stop();
    }

    /// <summary>Vor WindowSystem.Draw: im Layout-Editor-Bereich „Karte“ die große Karte öffnen und danach wieder schließen.</summary>
    public void PreDraw()
    {
        if (!Active) return;
        try
        {
            Map.WorldFocus.Draw();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "[Mapify] Fokus über dem Kopf");
        }

        var editing = SharedUi.Layout.LayoutHub.IsEditingElement("mapify.map") && Configuration.MapEnabled;
        if (editing && !MapWindow.IsOpen)
        {
            MapWindow.Open(0);
            MapWindow.OpenedForEditor = true;
        }
        else if (!editing && MapWindow.OpenedForEditor)
        {
            MapWindow.OpenedForEditor = false;
            MapWindow.IsOpen = false;
        }
    }

    public void ToggleConfigUi() => host.ToggleConfigUi();

    public void ToggleMap()
    {
        if (!Active) return;
        if (!Configuration.MapEnabled)
        {
            // Große Karte ist aus: Einstellungen öffnen statt der eigenen Karte
            MapWindow.IsOpen = false;
            host.ToggleConfigUi();
            return;
        }

        if (MapWindow.IsOpen) MapWindow.IsOpen = false;
        else MapWindow.Open(0);
    }

    public void ToggleCompass()
    {
        Configuration.CompassEnabled = !Configuration.CompassEnabled;
        Configuration.Save();
    }

    public void ToggleMinimap()
    {
        Configuration.MinimapEnabled = !Configuration.MinimapEnabled;
        Configuration.Save();
    }
}
