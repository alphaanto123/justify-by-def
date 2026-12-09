using SharedUi.Layout;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Simplify.Hud;
using Simplify.Windows;

namespace Simplify;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static IFateTable FateTable { get; private set; } = null!;
    [PluginService] internal static IAgentLifecycle AgentLifecycle { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;

    private const string Cmd = "/simplify";

    internal static Configuration Configuration { get; private set; } = null!;
    internal static Plugin? Instance { get; private set; }

    public readonly WindowSystem WindowSystem = new("Simplify");
    private ConfigWindow ConfigWindow { get; }
    internal NativeHud NativeHud { get; }
    private readonly SlotFlash flash;
    private readonly ImmersifyBridge immersify;
    /// <summary>Karte, Minimap, Kompass und Auftragsliste (früher Plugin „Mapify“).</summary>
    internal Mapify.MapModule Map { get; }

    public Plugin()
    {
        Instance = this;
        Configuration = LoadConfiguration();
        Configuration.Normalize();
        // Seit 0.1.59 ist Mapify Teil von Simplify: Einstellungen einmalig aus Mapify.json übernehmen
        if (!Configuration.MapImported)
        {
            if (Mapify.MapModule.LoadOldMapifyConfig() is { } oldMap) Configuration.Map = oldMap;
            Configuration.MapImported = true;
            Configuration.Save();
        }

        Configuration.Map ??= new Mapify.Configuration();
        Configuration.Map.Quests ??= new Mapify.Quests.QuestListSettings();
        Mapify.Quests.QuestMigration.Run(Configuration.Map);
        Hud.ColorLevels.MigrateOld();
        // Texte der HUD-Elemente skalieren mit dem Element (gemeinsamer TextRenderer)
        SharedUi.TextRenderer.ScaleProvider = () => HudScale.S;
        LayoutHub.Init(PluginInterface, "Simplify", () => Configuration.LayoutSettings, _ => Configuration.Save());
        // Rahmen ersetzter Original-Elemente im spieleigenen HUD-Layout ausblenden (Anmeldung in NativeHud)
        // Diagnose (vorübergehend): beim Öffnen des HUD-Layouts eine Datei neben den Projektordner schreiben (…\Simplify\logs)
        var diag = System.IO.Path.Combine(PluginInterface.AssemblyLocation.Directory?.Parent?.FullName ?? PluginInterface.GetPluginConfigDirectory(), "logs");
        SharedUi.NativeHud.HudLayoutFilter.Init(AddonLifecycle, GameGui, Log, "Simplify", diag);
        Hud.FontProbe.Init(diag);
        Hud.StuckDiag.Init(diag, WindowSystem);

        // Verschiebbare Elemente (Reihenfolge = Zeichenreihenfolge)
        LayoutMode.Elements.Clear();
        LayoutMode.Elements.Add(new ExpWindow());
        LayoutMode.Elements.Add(new VitalsWindow());
        for (var i = 9; i >= 0; i--) LayoutMode.Elements.Add(new HotbarWindow(i));
        // Auftragsliste ist seit Simplify 0.1.41 / Mapify 0.1.78 in Mapify (Einstellungen in cfg.Quests übernimmt Mapify)
        LayoutMode.Elements.Add(new CombinedWindow());
        foreach (var e in LayoutMode.Elements) WindowSystem.AddWindow(e);
        LayoutMode.RegisterAll();
        // Weitere Spiel-UI (Fortschrittsbalken, Zielinfo, Gruppenliste …): eigene Fenster, Anmeldung und Ausblenden der Originale
        Hud.Game.GameUi.Init(WindowSystem);
        // Eigenes Journal (Bereich „Journal“ im Layout-Editor, ersetzt das Original-Journal)
        Hud.Journal.JournalUi.Init(WindowSystem);
        // Hauptmenü-Befehle abfangen (für ersetzte Spielfenster, Hud/GameWindows)
        Hud.GameWindows.MainCommands.Init();
        // Charakter, Inventar, Arsenal, Vermögen, Schlüsselgegenstände + Sammelfenster (Bereich „Charakter“)
        Hud.Character.CharacterUi.Init(WindowSystem);
        // Übrige Spielmenüs (Kommandoliste, Sammlung, Erfolge; Bereich „Menüs“)
        Hud.Menus.MenusUi.Init(WindowSystem);
        Hud.Categories.CategoryUi.Init(WindowSystem);
        RegisterHotkeys();

        // Karte, Minimap, Kompass, Auftragsliste (bleibt aus, solange das alte Mapify-Plugin geladen ist)
        Map = new Mapify.MapModule(this);
        ConfigWindow = new ConfigWindow(this);
        WindowSystem.AddWindow(ConfigWindow);
        // Esc schließt das zuletzt benutzte Plugin-Fenster (Journal, Einstellungen); HUD-Fenster haben RespectCloseHotkey = false
        SharedUi.EscClose.Track(WindowSystem);
        NativeHud = new NativeHud();
        // Nicht ersetzte Spiel-Elemente im Layout-Editor (Bereich „HUD“)
        NativeLayout.Init(diag);
        NativeHide.InitDiagnostics(diag);
        // HUD-Layout des Spiels → Layout-Editor (mit Rückweg zum Original)
        HudLayoutRedirect.Init();
        flash = new SlotFlash();
        immersify = new ImmersifyBridge();

        CommandManager.AddHandler(Cmd, new CommandInfo(OnCommand)
        {
            HelpMessage = SharedUi.Loc.T("Einstellungen öffnen. „/simplify layout“ öffnet den Layout-Editor, „/simplify map|minimap|compass“ schaltet Karte, Minimap und Kompassleiste, „/simplify journal“ öffnet das Journal, „/simplify hudlayout“ das Original-HUD-Layout des Spiels, „/simplify on|off“ schaltet Simplify an/aus."),
        });

        PluginInterface.UiBuilder.Draw += DrawUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;

        Log.Information($"[Simplify] Version {VersionString} geladen");
    }

    /// <summary>
    /// Einstellungen laden. Lässt sich eine vorhandene Simplify.json nicht lesen, wird sie vor dem Weiterarbeiten mit Standardwerten
    /// als Simplify.json.defekt-<Zeit> gesichert, damit nichts unbemerkt überschrieben wird.
    /// </summary>
    private static Configuration LoadConfiguration()
    {
        Configuration? cfg = null;
        try
        {
            cfg = PluginInterface.GetPluginConfig() as Configuration;
        }
        catch (System.Exception ex)
        {
            Log.Error(ex, "[Simplify] Einstellungen konnten nicht gelesen werden");
        }

        if (cfg != null) return cfg;
        try
        {
            var file = PluginInterface.ConfigFile;
            if (file.Exists)
            {
                var backup = file.FullName + ".defekt-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
                System.IO.File.Copy(file.FullName, backup, true);
                Log.Error($"[Simplify] Simplify.json war nicht lesbar und wurde nach {backup} gesichert; Simplify startet mit Standardwerten.");
            }
        }
        catch (System.Exception ex)
        {
            Log.Warning(ex, "[Simplify] Sicherung der Einstellungen fehlgeschlagen");
        }

        return new Configuration();
    }

    /// <summary>Version und Erstellungszeit der geladenen DLL, um zu prüfen, ob ein Update angekommen ist.</summary>
    public static string VersionString
    {
        get
        {
            var version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "?";
            var built = PluginInterface.AssemblyLocation.LastWriteTime;
            return $"{version} ({built:dd.MM. HH:mm})";
        }
    }

    private void OnCommand(string command, string args)
    {
        var cfg = Configuration;
        switch (args.Trim().ToLowerInvariant())
        {
            case "on":
                cfg.Enabled = true;
                break;
            case "off":
                cfg.Enabled = false;
                break;
            case "toggle":
                cfg.Enabled = !cfg.Enabled;
                break;
            case "layout":
            case "move":
                LayoutMode.Toggle();
                return;
            case var l when l.StartsWith("layout ", System.StringComparison.Ordinal):
                if (!LayoutPresets.ApplyByName(args.Trim()[7..]))
                    Chat.Print("[Simplify] " + SharedUi.Loc.T("Kein Layout mit diesem Namen."));
                return;
            case "map":
                if (Mapify.MapModule.Active) Map.ToggleMap();
                return;
            case "minimap":
                if (Mapify.MapModule.Active) Map.ToggleMinimap();
                return;
            case "compass":
            case "kompass":
                if (Mapify.MapModule.Active) Map.ToggleCompass();
                return;
            case "journal":
                Hud.Journal.JournalUi.Toggle();
                return;
            case var c when Hud.Character.CharacterUi.Command(c):
                return;
            case "hudlayout":
                HudLayoutRedirect.OpenOriginal();
                return;
            case "fenster":
            case "windows":
                Chat.Print("[Simplify] Fensterliste geschrieben: " + Hud.StuckDiag.Dump("Befehl"));
                return;
            case "nativedump":
                NativeLayout.DumpNow();
                Chat.Print("[Simplify] Messdateien geschrieben (logs\\nativelayout_*.txt, nativescan_*.txt).");
                return;
            default:
                ToggleConfigUi();
                return;
        }

        cfg.Save();
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= DrawUi;
        Hud.StuckDiag.Dispose();
        Map.Dispose();
        LayoutHub.Dispose();
        SharedUi.TextRenderer.Dispose();
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUi;
        CommandManager.RemoveHandler(Cmd);
        HudLayoutRedirect.Dispose();
        NativeLayout.Dispose();
        NativeHud.Dispose();
        Hud.Game.GameUi.Dispose();
        NativeHide.Dispose();
        Hud.Journal.JournalUi.Dispose();
        Hud.Hotkeys.Hotkeys.Clear();
        Hud.Categories.CategoryUi.Dispose();
        Hud.Menus.MenusUi.Dispose();
        Hud.Character.CharacterUi.Dispose();
        Hud.GameWindows.MainCommands.Dispose();
        flash.Dispose();
        immersify.Dispose();
        WindowSystem.RemoveAllWindows();
    }

    public void ToggleConfigUi() => ConfigWindow.Toggle();

    /// <summary>Aktionen für die Seite „Tastenkürzel“.</summary>
    private void RegisterHotkeys()
    {
        // Journal, Einstellungen und Layout-Editor bekommen keine eigenen Kürzel
        // Fenster, die ein Spielfenster ersetzen, laufen über die Spieltaste und stehen hier nicht
        const string cats = "Hauptmenü-Fenster";
        foreach (var cat in Hud.Game.MainMenuData.Categories)
        {
            var id = cat.Id;
            if (!Hud.Categories.CategoryUi.HasWindow(id)) continue;
            Hud.Hotkeys.Hotkeys.Register("cat." + id, cats, cat.Name, () => Hud.Categories.CategoryUi.Toggle(id), () => Hud.Categories.CategoryUi.On);
        }
    }

    private void DrawUi()
    {
        Hud.Hotkeys.Hotkeys.Tick();
        Map.PreDraw();
        LayoutPresets.Tick();
        Hud.FontProbe.Tick();
        SharedUi.LoadingScreen.Draw(WindowSystem); // im Ladebildschirm keine Fenster
        if (!SharedUi.Layout.LayoutHub.Active) Hud.Journal.JournalItems.DrawPinned();
    }
}
