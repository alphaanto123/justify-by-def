using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Immersify.Windows;

namespace Immersify;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IGamepadState GamepadState { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] internal static INamePlateGui NamePlateGui { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;

    private const string Cmd = "/immersify";

    internal static Configuration Configuration { get; private set; } = null!;

    public readonly WindowSystem WindowSystem = new("Immersify");
    private ConfigWindow ConfigWindow { get; }
    internal WalkController Walk { get; }
    internal ActionCamController ActionCam { get; }
    internal InteractionIcons Icons { get; }
    internal FpsLimiter Fps { get; }


    public Plugin()
    {
        MigrateOldConfig();
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (!Configuration.RunModeMigrated)
        {
            // Bestehende Einstellungen einmalig auf den neuen Standard umstellen: gehen, mit Taste rennen
            Configuration.Mode = HoldMode.Run;
            Configuration.RunModeMigrated = true;
            Configuration.Save();
        }
        if (Configuration.CrosshairOffsetX != 0 || Configuration.CrosshairOffsetY != 0)
        {
            // Das Fadenkreuz ist nicht mehr verschiebbar und sitzt immer in der Bildschirmmitte
            Configuration.CrosshairOffsetX = 0;
            Configuration.CrosshairOffsetY = 0;
            Configuration.Save();
        }

        // Spielfenster im Vordergrund: muss vor allen anderen Zeichenanmeldungen stehen
        SharedUi.NativeHud.NativePunch.Init(PluginInterface);
        Walk = new WalkController();
        ActionCam = new ActionCamController();
        Icons = new InteractionIcons(ActionCam);
        foreach (var (id, _, _) in FpsLimiter.Situations) // neue Situationen in alten Einstellungen ergänzen
            Configuration.FpsRules.TryAdd(id, new FpsRule());
        Fps = new FpsLimiter();
        ConfigWindow = new ConfigWindow(this);
        WindowSystem.AddWindow(ConfigWindow);
        SharedUi.EscClose.Track(WindowSystem); // Esc schließt das zuletzt benutzte Plugin-Fenster
        SprintIpc.Init();

        CommandManager.AddHandler(Cmd, new CommandInfo(OnCommand)
        {
            HelpMessage = SharedUi.Loc.T("Einstellungen öffnen. „/immersify on|off|toggle“ schaltet das Gehen per Taste an/aus, „/immersify cam“ die Action Cam, „/immersify fps on|off“ die Bildratenbegrenzung, „/immersify layout“ öffnet den Layout-Editor."),
        });

        PluginInterface.UiBuilder.Draw += DrawWindows;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;

        Log.Information($"[Immersify] Version {VersionString} geladen");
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

    /// <summary>Übernimmt beim ersten Start die Einstellungen aus der Zeit, als das Plugin noch „Immerseify“ hieß.</summary>
    private static void MigrateOldConfig()
    {
        try
        {
            var target = PluginInterface.ConfigFile;
            if (target.Exists) return;
            var dir = target.DirectoryName!;
            var old = new System.IO.FileInfo(System.IO.Path.Combine(dir, "Immerseify.json"));
            if (!old.Exists) return;
            var json = System.IO.File.ReadAllText(old.FullName)
                .Replace("Immerseify.", "Immersify.")
                .Replace(", Immerseify\"", ", Immersify\"");
            System.IO.File.WriteAllText(target.FullName, json);

            // Änderungsverlauf und gemeinsame Einstellungen aus dem alten Konfigordner
            var oldDir = System.IO.Path.Combine(dir, "Immerseify");
            var newDir = PluginInterface.GetPluginConfigDirectory();
            if (System.IO.Directory.Exists(oldDir))
                foreach (var f in System.IO.Directory.GetFiles(oldDir, "*.json"))
                {
                    var dest = System.IO.Path.Combine(newDir, System.IO.Path.GetFileName(f));
                    if (!System.IO.File.Exists(dest)) System.IO.File.Copy(f, dest);
                }

            Log.Information("[Immersify] Einstellungen von Immerseify übernommen");
        }
        catch (System.Exception ex)
        {
            Log.Warning(ex, "[Immersify] Alte Immerseify-Einstellungen konnten nicht übernommen werden");
        }
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().Split(' ', System.StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } w ? w[0].ToLowerInvariant() : "")
        {
            case "on": SetEnabled(true); break;
            case "off": SetEnabled(false); break;
            case "toggle": SetEnabled(!Configuration.Enabled); break;
            case "log": DiagLog.Toggle(); break;
            case "namelog": Icons.RequestNameSnapshot(); break;
            case "trace": Icons.StartTrace(); break;
            case "icondump":
            {
                var parts = args.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
                var from = parts.Length > 1 && int.TryParse(parts[1], out var f) ? f : 60000;
                var to = parts.Length > 2 && int.TryParse(parts[2], out var t) ? t : 67000;
                IconDump.Start(from, to);
                break;
            }
            case "layout": SharedUi.Layout.LayoutHub.Toggle(); break;
            case "cam": ActionCam.Toggle(); break;
            case "fps":
            {
                var parts = args.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
                var arg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "toggle";
                Configuration.FpsLimitEnabled = arg == "on" || (arg != "off" && !Configuration.FpsLimitEnabled);
                Configuration.Save();
                Chat.Print($"[Immersify] Bildrate begrenzen {(Configuration.FpsLimitEnabled ? "an" : "aus")}.");
                break;
            }
            default: ToggleConfigUi(); break;
        }
    }

    private static void SetEnabled(bool enabled)
    {
        Configuration.Enabled = enabled;
        Configuration.Save();
        Chat.Print($"[Immersify] Gehen per Taste {(enabled ? "an" : "aus")}.");
    }

    /// <summary>Fenster zeichnen, außer im Ladebildschirm (gemeinsame Regel von Simplify und Immersify).</summary>
    private void DrawWindows() => SharedUi.LoadingScreen.Draw(WindowSystem);

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= DrawWindows;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUi;
        CommandManager.RemoveHandler(Cmd);
        SprintIpc.Dispose();
        SharedUi.Layout.LayoutHub.Dispose();
        DiagLog.Stop("Plugin entladen");
        Fps.Dispose();
        Icons.Dispose();
        ActionCam.Dispose();
        Walk.Dispose();
        WindowSystem.RemoveAllWindows();
    }

    public void ToggleConfigUi() => ConfigWindow.Toggle();
}
