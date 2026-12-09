using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SharedUi.Layout;

/// <summary>
/// Gemeinsame Layout-Steuerung von Simplify und Immersify. Steckt in jedem Plugin (über SharedUi mitkompiliert)
/// und funktioniert allein. Sind mehrere Plugins geladen, finden sie sich per Dalamud-IPC:
/// <list type="bullet">
/// <item>Broadcast „Hello“/„Bye“ mit Plugin-Name und <see cref="ModuleVersion"/>,</item>
/// <item>Broadcast „Mode“: Layout-Modus für alle an/aus,</item>
/// <item>pro Plugin „List“ (Elemente als JSON), „Move“, „Lock“ und (ab Modulversion 5) „Scale“.</item>
/// </list>
/// Das Overlay (Raster, Rahmen, Ziehen) zeichnet genau ein Plugin, der Leiter: das mit der höchsten
/// Modulversion, bei Gleichstand Simplify (hat die meisten Elemente und Fenster), sonst alphabetisch das erste. Ältere Plugins bleiben steuerbar, solange das
/// IPC-Protokoll (<see cref="Protocol"/>, Teil der Kanalnamen) gleich bleibt.
/// </summary>
public static class LayoutHub
{
    /// <summary>Version dieses Moduls. Bei jeder Änderung am Layout-Modul erhöhen.</summary>
    public const int ModuleVersion = 37;

    /// <summary>IPC-Protokoll. Nur bei inkompatiblen Änderungen an Kanälen/Daten erhöhen.</summary>
    public const string Protocol = "v1";

    private const string Prefix = "SharedUi.Layout." + Protocol + ".";

    private static IDalamudPluginInterface? pi;
    private static Func<LayoutSettings>? getSettings;
    private static Action<LayoutSettings>? saveSettings;
    private static readonly List<LayoutElement> Local = new();
    private static readonly Dictionary<string, int> Peers = new(StringComparer.Ordinal);

    private static ICallGateProvider<string, int, object>? helloP;
    private static ICallGateSubscriber<string, int, object>? helloS;
    private static ICallGateProvider<string, object>? byeP;
    private static ICallGateSubscriber<string, object>? byeS;
    private static ICallGateProvider<bool, string, object>? modeP;
    private static ICallGateSubscriber<bool, string, object>? modeS;
    private static ICallGateProvider<string>? listP;
    private static ICallGateProvider<string, float, float, bool, bool>? moveP;
    private static ICallGateProvider<string, bool, bool>? lockP;
    private static ICallGateProvider<string, float, bool, bool>? scaleP;
    private static ICallGateProvider<string, bool, bool>? visibleP;
    private static ICallGateProvider<string>? actionsP;
    private static ICallGateProvider<string, bool>? runP;

    /// <summary>Knöpfe im Editor-Menü, die ein Plugin für einen Bereich anbietet (z. B. „Original-HUD-Layout öffnen“).</summary>
    private static readonly List<(LayoutAction Info, Action Run)> LocalActions = new();
    private static ICallGateProvider<string, string, object>? panelP;
    private static ICallGateSubscriber<string, string, object>? panelS;
    private static ICallGateProvider<string, object>? areaP;
    private static ICallGateSubscriber<string, object>? areaS;
    private static ICallGateProvider<string, object>? hiddenP;
    private static ICallGateSubscriber<string, object>? hiddenS;
    private static ICallGateProvider<string, object>? sampleP;
    private static ICallGateSubscriber<string, object>? sampleS;

    /// <summary>Elemente mit Beispieldaten („Plugin|Id“, <see cref="AllSamples"/> = alle), vom Leiter per IPC verteilt.</summary>
    private static readonly HashSet<string> SampleKeys = new(StringComparer.Ordinal);

    internal const string AllSamples = "*";

    /// <summary>
    /// Im Layout-Editor Beispieldaten für dieses Element zeigen (Schalter im Panel bzw. „Beispieldaten in allen Komponenten“).
    /// Außerhalb des Editors immer false.
    /// </summary>
    public static bool ShowSample(string id) =>
        Active && !GameLayoutOpen && (SampleKeys.Contains(AllSamples) || SampleKeys.Contains(PluginName + "|" + id));

    internal static bool IsSampleKey(string key) => SampleKeys.Contains(key);

    /// <summary>Im Editor per Auge ausgeblendete Elemente aller Plugins („Plugin|Id“), vom Leiter per IPC verteilt.</summary>
    private static readonly HashSet<string> HiddenKeys = new(StringComparer.Ordinal);

    internal static bool IsHiddenKey(string key) => HiddenKeys.Contains(key);

    /// <summary>
    /// Dieses Element ist im Layout-Editor per Auge ausgeblendet: dann nicht zeichnen (z. B. in DrawConditions bzw. vor dem Zeichnen
    /// prüfen). Außerhalb des Editors immer false.
    /// </summary>
    /// <remarks>Auch Elemente anderer Bereiche sind im Editor verborgen (sonst schienen sie z. B. im Reiter „Native Komponenten“ durch).</remarks>
    /// <remarks>Ist das spieleigene HUD-Layout offen, sind alle Elemente verborgen (dort zeigt das Spiel seine eigenen Platzhalter).</remarks>
    public static bool IsHiddenInEditor(string id) =>
        GameLayoutOpen ||
        (Active && (HiddenKeys.Contains(PluginName + "|" + id) || (LocalElement(id) is { } e && !InView(PluginName, id, e.Area))));

    private static int gameLayoutFrame = -1;
    private static bool gameLayoutOpen;

    /// <summary>Das spieleigene HUD-Layout ist gerade offen (Agent aktiv), einmal je Bild abgefragt.</summary>
    public static unsafe bool GameLayoutOpen
    {
        get
        {
            var f = ImGui.GetFrameCount();
            if (f == gameLayoutFrame) return gameLayoutOpen;
            gameLayoutFrame = f;
            try
            {
                var m = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentModule.Instance();
                var a = m == null ? null : m->GetAgentByInternalId(FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentId.HudLayout);
                gameLayoutOpen = a != null && a->IsAgentActive();
            }
            catch (Exception)
            {
                gameLayoutOpen = false;
            }

            return gameLayoutOpen;
        }
    }

    /// <summary>Standardbereich des Layout-Editors (HUD-Komponenten).</summary>
    public const string DefaultArea = "Komponenten";

    /// <summary>
    /// Angezeigter Name von <see cref="DefaultArea"/>. Ein gemeinsamer Bereich „HUD“ für die
    /// Komponenten aller Plugins und die Original-Elemente des Spiels; zusammengehörige Varianten stehen als ein Eintrag in der Liste.
    /// </summary>
    public const string DefaultAreaLabel = "HUD";

    /// <summary>Bereich für Original-Elemente des Spiels (Simplify): seit ModuleVersion 22 derselbe wie <see cref="DefaultArea"/>.</summary>
    public const string NativeArea = DefaultArea;

    /// <summary>Aktiver Bereich im Layout-Editor (für alle Plugins gleich).</summary>
    public static string CurrentArea { get; private set; } = DefaultArea;

    /// <summary>Ist der Layout-Editor offen und zeigt den Bereich <paramref name="area"/>?</summary>
    public static bool IsEditing(string area) => Active && CurrentArea == area;

    /// <summary>
    /// Auswahl „Fenster“ im Layout-Editor, solange noch kein Fenster gewählt ist (Auswahl nur noch
    /// „HUD“ und „Fenster“; unter „Fenster“ erscheint immer nur das eine gewählte Fenster, z. B. Karte, Journal, Inventar).
    /// Alle Elemente mit einem anderen Bereich als <see cref="DefaultArea"/> gelten als Fenster.
    /// </summary>
    public const string WindowsArea = "Fenster";

    /// <summary>Unter „Fenster“ gewähltes Fenster („Plugin|Id“), leer = keins. <see cref="CurrentArea"/> ist dann dessen Bereich.</summary>
    public static string FocusKey { get; private set; } = "";

    /// <summary>Editor steht auf „Fenster“ (statt „HUD“).</summary>
    public static bool WindowMode => CurrentArea != DefaultArea;

    /// <summary>Zeigt der Editor gerade das Element (<paramref name="plugin"/>, <paramref name="id"/>) mit Bereich <paramref name="area"/>?</summary>
    public static bool InView(string plugin, string id, string? area)
    {
        if (string.IsNullOrEmpty(area)) area = DefaultArea;
        if (!WindowMode) return area == DefaultArea;
        if (FocusKey.Length > 0) return FocusKey == plugin + "|" + id;
        return area == CurrentArea;
    }

    /// <summary>
    /// Ist der Layout-Editor offen und zeigt dieses eigene Element? Für Fenster, die sich im Editor als Vorschau öffnen
    /// (statt <see cref="IsEditing"/>, das bei mehreren Fenstern eines Bereichs alle öffnen würde).
    /// </summary>
    public static bool IsEditingElement(string id) =>
        Active && !GameLayoutOpen && LocalElement(id) is { } e && InView(PluginName, id, e.Area);

    /// <summary>Unter „Fenster“ genau dieses Fenster im Editor zeigen (gilt für alle Plugins).</summary>
    public static void FocusWindow(string plugin, string id, string area)
    {
        if (string.IsNullOrEmpty(area) || area == DefaultArea) return;
        SendArea(area + "\n" + plugin + "|" + id);
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Wurde <see cref="Init"/> aufgerufen?</summary>
    public static bool Initialized => pi != null;

    /// <summary>Pfad der Plugin-DLL (für Diagnosedateien).</summary>
    internal static string AssemblyLocation => pi?.AssemblyLocation?.FullName ?? "";

    /// <summary>Name dieses Plugins (z. B. „Mapify“).</summary>
    public static string PluginName { get; private set; } = "";

    /// <summary>True, solange irgendein Plugin den Layout-Modus geöffnet hat. Dann alle Elemente anzeigen und selbst nicht ziehen.</summary>
    public static bool Active { get; private set; }

    /// <summary>Andere geladene Plugins mit ihrer Modulversion.</summary>
    public static IReadOnlyDictionary<string, int> Connected => Peers;

    /// <summary>Plugin, das das Overlay zeichnet.</summary>
    public static string Leader
    {
        get
        {
            var best = PluginName;
            var bestV = ModuleVersion;
            foreach (var (name, v) in Peers)
            {
                if (v > bestV || (v == bestV && LeadsBefore(name, best)))
                {
                    best = name;
                    bestV = v;
                }
            }

            return best;
        }
    }

    public static bool IsLeader => Leader == PluginName;

    /// <summary>
    /// Reihenfolge bei gleicher Modulversion (Bug: nach Neuladen leitete immer Immersify, weil es alphabetisch
    /// vorne liegt): Simplify zuerst, dann alphabetisch. Ab ModuleVersion 35; ältere Plugins verlieren ohnehin.
    /// </summary>
    private static bool LeadsBefore(string a, string b)
    {
        var pa = a == "Simplify" ? 0 : 1;
        var pb = b == "Simplify" ? 0 : 1;
        return pa != pb ? pa < pb : string.CompareOrdinal(a, b) < 0;
    }

    internal static LayoutSettings Settings => getSettings?.Invoke() ?? new LayoutSettings();
    internal static void SaveSettings() => saveSettings?.Invoke(Settings);

    /// <summary>Einmal beim Start aufrufen. <paramref name="save"/> speichert die Konfiguration.</summary>
    public static void Init(IDalamudPluginInterface pluginInterface, string pluginName, Func<LayoutSettings> settings, Action<LayoutSettings> save)
    {
        if (pi != null) return;
        pi = pluginInterface;
        // Spielfenster stanzen sich durch unsere Fenster (vor allen Zeichenanmeldungen, siehe NativePunch.Init)
        try
        {
            NativeHud.NativePunch.Suspended ??= () => Active;
            NativeHud.NativePunch.Init(pluginInterface);
        }
        catch (Exception) { /* ohne */ }
        // Gemeinsame Farbpalette (Simplify und Immersify); bisheriges Schema dieses Plugins als Startwert
        try
        {
            var legacy = Theme.Settings?.Invoke() ?? (UiThemePreset.Graphit, Vector4.Zero);
            ColorPalette.Init(pluginInterface, pluginName, legacy);
        }
        catch (Exception)
        {
            // ohne Palette gelten die Einstellungen des Plugins
        }

        // Ladebildschirm/Gebietswechsel erkennen: keine Fenster öffnen oder zeigen (alle Plugins)
        try { LoadingScreen.Init(pluginInterface); }
        catch (Exception) { /* ohne */ }

        // Esc schließt Plugin-Fenster wie Spielfenster (nicht im Layout-Editor, der hat eigene Esc-Logik)
        try
        {
            EscClose.Suspended ??= () => Active;
            EscClose.EditorOwnsEscape ??= () => Active && IsLeader;
            EscClose.EditorWantsArrows ??= () => Active && IsLeader && LayoutOverlay.HasMovableSelection;
            EscClose.Init(pluginInterface, pluginName);
        }
        catch (Exception) { /* ohne */ }

        // Gamecontroller in Plugin-Fenstern (Menüsteuerung, gemeinsam für Simplify und Immersify)
        try { Gamepad.Init(pluginInterface, pluginName); }
        catch (Exception) { /* ohne Controller */ }

        // Größenangaben in Prozent oder Pixeln (gemeinsam für Simplify und Immersify)
        try { SizeUnits.Init(pluginInterface); }
        catch (Exception) { /* Standard Prozent */ }

        // Animationen (an/aus, Tempo; gemeinsam für Simplify und Immersify)
        try { Motion.Init(pluginInterface); }
        catch (Exception) { /* Standard an */ }

        // Gemeinsame Schriftpalette (Stile für Textoptionen)
        // Wechsel zwischen den Einstellungsfenstern der Plugins (Auswahl oben links)
        try { PluginSwitch.Init(pluginInterface, pluginName); }
        catch (Exception) { /* ohne Wechsel */ }

        // Größe je Bereich (HUD / Fenster) für alle Plugins
        try { SizeScopes.Init(pluginInterface, pluginName); }
        catch (Exception) { /* ohne: 100 % */ }

        try { FontPalette.Init(pluginInterface, pluginName); }
        catch (Exception) { /* ohne Schriftpalette gelten eigene Stile */ }

        PluginName = pluginName;
        getSettings = settings;
        saveSettings = save;

        try
        {
            helloP = pi.GetIpcProvider<string, int, object>(Prefix + "Hello");
            helloS = pi.GetIpcSubscriber<string, int, object>(Prefix + "Hello");
            byeP = pi.GetIpcProvider<string, object>(Prefix + "Bye");
            byeS = pi.GetIpcSubscriber<string, object>(Prefix + "Bye");
            modeP = pi.GetIpcProvider<bool, string, object>(Prefix + "Mode");
            modeS = pi.GetIpcSubscriber<bool, string, object>(Prefix + "Mode");
            panelP = pi.GetIpcProvider<string, string, object>(Prefix + "Panel");
            panelS = pi.GetIpcSubscriber<string, string, object>(Prefix + "Panel");
            areaP = pi.GetIpcProvider<string, object>(Prefix + "Area");
            areaS = pi.GetIpcSubscriber<string, object>(Prefix + "Area");
            hiddenP = pi.GetIpcProvider<string, object>(Prefix + "Hidden");
            hiddenS = pi.GetIpcSubscriber<string, object>(Prefix + "Hidden");
            sampleP = pi.GetIpcProvider<string, object>(Prefix + "Sample");
            sampleS = pi.GetIpcSubscriber<string, object>(Prefix + "Sample");

            listP = pi.GetIpcProvider<string>(Prefix + pluginName + ".List");
            listP.RegisterFunc(ListJson);
            moveP = pi.GetIpcProvider<string, float, float, bool, bool>(Prefix + pluginName + ".Move");
            moveP.RegisterFunc((id, x, y, final) => MoveLocal(id, new Vector2(x, y), final));
            lockP = pi.GetIpcProvider<string, bool, bool>(Prefix + pluginName + ".Lock");
            lockP.RegisterFunc(LockLocal);
            scaleP = pi.GetIpcProvider<string, float, bool, bool>(Prefix + pluginName + ".Scale");
            scaleP.RegisterFunc(ScaleLocal);
            visibleP = pi.GetIpcProvider<string, bool, bool>(Prefix + pluginName + ".Visible");
            visibleP.RegisterFunc(VisibleLocal);
            actionsP = pi.GetIpcProvider<string>(Prefix + pluginName + ".Actions");
            actionsP.RegisterFunc(() => JsonSerializer.Serialize(TranslatedActions(), Json));
            runP = pi.GetIpcProvider<string, bool>(Prefix + pluginName + ".RunAction");
            runP.RegisterFunc(RunLocalAction);

            helloS.Subscribe(OnHello);
            byeS.Subscribe(OnBye);
            modeS.Subscribe(OnMode);
            panelS.Subscribe(OnPanel);
            areaS.Subscribe(OnArea);
            hiddenS.Subscribe(OnHidden);
            sampleS.Subscribe(OnSample);
            helloP.SendMessage(PluginName, ModuleVersion);
        }
        catch (Exception)
        {
            // Ohne IPC läuft das Plugin allein weiter.
        }

        pi.UiBuilder.Draw += LayoutOverlay.Draw;
        pi.UiBuilder.Draw += LayoutPanel.Draw;
    }

    /// <summary>Beim Entladen des Plugins aufrufen (Plugin.Dispose).</summary>
    public static void Dispose()
    {
        ChangeHistory.Dispose(); // gleicher Aufrufpunkt in Plugin.Dispose
        NativeHud.HudLayoutFilter.Dispose(); // ebenso (nichts zu tun, wenn nicht initialisiert)
        ColorPalette.Dispose();
        FontPalette.Dispose();
        SizeScopes.Dispose();
        Gamepad.Dispose();
        EscClose.Dispose();
        LoadingScreen.Dispose();
        PluginSwitch.Dispose();
        NativeHud.NativePunch.Dispose();
        if (pi == null) return;
        pi.UiBuilder.Draw -= LayoutOverlay.Draw;
        pi.UiBuilder.Draw -= LayoutPanel.Draw;
        try
        {
            // Editor bleibt beim Entladen offen (z. B. Neuladen): ein anderes Plugin übernimmt, das neu geladene holt sich die
            // Leitung über „Hello“ zurück und bekommt dabei den offenen Editor gemeldet
            byeP?.SendMessage(PluginName);
            helloS?.Unsubscribe(OnHello);
            byeS?.Unsubscribe(OnBye);
            modeS?.Unsubscribe(OnMode);
            panelS?.Unsubscribe(OnPanel);
            areaS?.Unsubscribe(OnArea);
            hiddenS?.Unsubscribe(OnHidden);
            sampleS?.Unsubscribe(OnSample);
            listP?.UnregisterFunc();
            moveP?.UnregisterFunc();
            lockP?.UnregisterFunc();
            scaleP?.UnregisterFunc();
            visibleP?.UnregisterFunc();
            actionsP?.UnregisterFunc();
            runP?.UnregisterFunc();
        }
        catch (Exception)
        {
            // ignorieren
        }

        Local.Clear();
        LocalActions.Clear();
        Peers.Clear();
        Active = false;
        pi = null;
    }

    /// <summary>Element anmelden (gleiche Id ersetzt das alte).</summary>
    public static void Register(LayoutElement element)
    {
        Local.RemoveAll(e => e.Id == element.Id);
        Local.Add(element);
    }

    public static void Unregister(string id) => Local.RemoveAll(e => e.Id == id);

    /// <summary>Alle Elemente dieses Plugins (z. B. für gespeicherte Layouts).</summary>
    public static IReadOnlyList<LayoutElement> LocalElements => Local;

    /// <summary>Layout-Modus für alle Plugins öffnen oder schließen.</summary>
    public static void Toggle() => SetActive(!Active);

    public static void SetActive(bool active)
    {
        if (modeP != null)
        {
            try
            {
                modeP.SendMessage(active, PluginName); // kommt auch bei uns selbst an
                return;
            }
            catch (Exception)
            {
                // ohne IPC: nur lokal
            }
        }

        Active = active;
    }

    // ------------------------------------------------------------------ IPC-Empfang

    private static void OnHidden(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            HiddenKeys.Clear();
            foreach (var k in list) HiddenKeys.Add(k);
            // auch selbst merken, falls dieses Plugin später den Editor leitet
            var st = Settings;
            st.EditorHidden = list;
            SaveSettings();
        }
        catch (Exception)
        {
            // ignorieren
        }
    }

    /// <summary>Auge im Editor-Menü: Element nur im Editor aus-/einblenden (für alle Plugins).</summary>
    internal static void SetHiddenInEditor(LayoutElementInfo e, bool hidden)
    {
        var key = e.Plugin + "|" + e.Id;
        if (hidden) HiddenKeys.Add(key);
        else HiddenKeys.Remove(key);
        var json = JsonSerializer.Serialize(HiddenKeys.ToList());
        try
        {
            if (hiddenP != null)
            {
                hiddenP.SendMessage(json); // kommt auch bei uns selbst an
                return;
            }
        }
        catch (Exception)
        {
            // ohne IPC: nur lokal
        }

        OnHidden(json);
    }

    /// <summary>Gemerkte Augen-Zustände beim Start des Editors verteilen (nur der Leiter).</summary>
    internal static void BroadcastHidden()
    {
        try
        {
            if (HiddenKeys.Count == 0)
                foreach (var k in Settings.EditorHidden ?? new List<string>()) HiddenKeys.Add(k);
            hiddenP?.SendMessage(JsonSerializer.Serialize(HiddenKeys.ToList()));
            if (SampleKeys.Count == 0)
                foreach (var k in Settings.EditorSamples ?? new List<string>()) SampleKeys.Add(k);
            sampleP?.SendMessage(JsonSerializer.Serialize(SampleKeys.ToList()));
        }
        catch (Exception)
        {
            // ignorieren
        }
    }

    private static void OnSample(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            SampleKeys.Clear();
            foreach (var k in list) SampleKeys.Add(k);
            Settings.EditorSamples = list;
            SaveSettings();
        }
        catch (Exception)
        {
            // ignorieren
        }
    }

    /// <summary>Beispieldaten für ein Element („Plugin|Id“) bzw. alle (<see cref="AllSamples"/>) ein-/ausschalten, für alle Plugins.</summary>
    internal static void SetSample(string key, bool on)
    {
        if (on) SampleKeys.Add(key);
        else SampleKeys.Remove(key);
        var json = JsonSerializer.Serialize(SampleKeys.ToList());
        try
        {
            if (sampleP != null)
            {
                sampleP.SendMessage(json); // kommt auch bei uns selbst an
                return;
            }
        }
        catch (Exception)
        {
            // ohne IPC: nur lokal
        }

        OnSample(json);
    }

    private static void OnHello(string name, int version)
    {
        if (name == PluginName) return;
        var known = Peers.ContainsKey(name);
        Peers[name] = version;
        // Neuen Teilnehmer begrüßen, damit er uns auch kennt (nur einmal, sonst Endlosschleife)
        if (!known)
        {
            try
            {
                helloP?.SendMessage(PluginName, ModuleVersion);
                if (Active)
                {
                    modeP?.SendMessage(true, PluginName);
                    if (CurrentArea != DefaultArea) areaP?.SendMessage(FocusKey.Length > 0 ? CurrentArea + "\n" + FocusKey : CurrentArea);
                    if (IsLeader)
                    {
                        hiddenP?.SendMessage(JsonSerializer.Serialize(HiddenKeys.ToList()));
                        sampleP?.SendMessage(JsonSerializer.Serialize(SampleKeys.ToList()));
                    }
                }
            }
            catch (Exception)
            {
                // ignorieren
            }
        }
    }

    private static void OnBye(string name)
    {
        if (name != PluginName) Peers.Remove(name);
    }

    private static void OnMode(bool active, string from)
    {
        var was = Active;
        Active = active;
        if (active && !was && IsLeader) BroadcastHidden();
        if (!active)
        {
            LayoutOverlay.Reset();
            PanelTarget = ("", "");
            CurrentArea = DefaultArea;
            FocusKey = "";
        }
    }

    /// <summary>Nachricht „Bereich“ oder „Bereich\nPlugin|Id“ (gewähltes Fenster unter „Fenster“).</summary>
    private static void OnArea(string msg)
    {
        var area = msg ?? "";
        var focus = "";
        var nl = area.IndexOf('\n');
        if (nl >= 0)
        {
            focus = area[(nl + 1)..];
            area = area[..nl];
        }

        if (string.IsNullOrEmpty(area)) area = DefaultArea;
        if (area == DefaultArea) focus = "";
        if (area == CurrentArea && focus == FocusKey) return;
        CurrentArea = area;
        FocusKey = focus;
        PanelTarget = ("", "");
        LayoutOverlay.Reset();
        LayoutOverlay.ClearSelection();
    }

    /// <summary>Bereich im Layout-Editor wechseln (gilt für alle Plugins). <see cref="WindowsArea"/> = Auswahl „Fenster“ ohne gewähltes Fenster.</summary>
    public static void SetArea(string area) => SendArea(area);

    private static void SendArea(string msg)
    {
        if (areaP != null)
        {
            try
            {
                areaP.SendMessage(msg); // kommt auch bei uns selbst an
                return;
            }
            catch (Exception)
            {
                // ohne IPC: nur lokal
            }
        }

        OnArea(msg);
    }

    private static void OnPanel(string plugin, string id)
    {
        PanelTarget = (plugin, id);
        LayoutOverlay.OnPanel(plugin, id);
    }

    /// <summary>Element, dessen Einstellungspanel gerade offen ist (Plugin, Id); leer = keins.</summary>
    public static (string Plugin, string Id) PanelTarget { get; private set; } = ("", "");

    /// <summary>Einstellungspanel eines Elements öffnen (leere Werte = schließen); gilt für alle Plugins.</summary>
    public static void OpenPanel(string plugin, string id)
    {
        if (panelP != null)
        {
            try
            {
                panelP.SendMessage(plugin, id); // kommt auch bei uns selbst an
                return;
            }
            catch (Exception)
            {
                // ohne IPC: nur lokal
            }
        }

        OnPanel(plugin, id);
    }

    /// <summary>Layout-Modus öffnen, eigenes Element auswählen und sein Einstellungspanel zeigen.</summary>
    public static void Configure(string id)
    {
        SetActive(true);
        var area = LocalElement(id)?.Area;
        if (string.IsNullOrEmpty(area) || area == DefaultArea) SetArea(DefaultArea);
        else FocusWindow(PluginName, id, area);
        OpenPanel(PluginName, id);
    }

    /// <summary>
    /// Knopf „Im Layout-Modus anpassen“ für die Einstellungsseite eines Elements. Im Layout-Modus (also im Panel selbst) unsichtbar.
    /// </summary>
    public static bool ConfigureButton(string id)
    {
        if (Active) return false;
        var clicked = Widgets.IconButton("##lmcfg" + id, Dalamud.Interface.FontAwesomeIcon.VectorSquare,
                                         Loc.T("Im Layout-Editor anpassen: Position, Größe und diese Einstellungen direkt am Element"));
        ImGui.SameLine(0, 6f * ImGuiHelpers.GlobalScale);
        ImGui.AlignTextToFramePadding();
        var text = Loc.T("Im Layout-Editor anpassen");
        ImGui.TextUnformatted(text);
        if (ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsItemClicked()) clicked = true;
        if (clicked) Configure(id);
        return clicked;
    }

    /// <summary>
    /// Knopf im Editor-Menü anmelden, sichtbar, solange <paramref name="area"/> gewählt ist. Wird vom Leiter angezeigt, auch wenn
    /// dieses Plugin nicht der Leiter ist (IPC &lt;Plugin&gt;.Actions / RunAction).
    /// </summary>
    public static void AddAction(string area, string id, string label, Action run, string? tooltip = null)
    {
        LocalActions.RemoveAll(a => a.Info.Id == id);
        LocalActions.Add((new LayoutAction { Id = id, Area = area, Label = label, Tooltip = tooltip, Plugin = PluginName }, run));
    }

    public static void RemoveAction(string id) => LocalActions.RemoveAll(a => a.Info.Id == id);

    /// <summary>Texte in der Sprache dieses Plugins (der Leiter kennt fremde Übersetzungstabellen nicht).</summary>
    private static List<LayoutAction> TranslatedActions() => LocalActions.ConvertAll(a => new LayoutAction
    {
        Id = a.Info.Id,
        Plugin = a.Info.Plugin,
        Area = a.Info.Area,
        Label = Loc.T(a.Info.Label),
        Tooltip = a.Info.Tooltip != null ? Loc.T(a.Info.Tooltip) : null,
    });

    private static bool RunLocalAction(string id)
    {
        foreach (var a in LocalActions)
        {
            if (a.Info.Id != id) continue;
            try { a.Run(); }
            catch (Exception) { return false; }
            return true;
        }

        return false;
    }

    /// <summary>Knöpfe aller Plugins (eigene direkt, fremde per IPC; ältere Plugins ohne Kanal liefern keine).</summary>
    internal static List<LayoutAction> AllActions()
    {
        var all = TranslatedActions();
        foreach (var name in Peers.Keys.ToList())
        {
            try
            {
                var json = pi!.GetIpcSubscriber<string>(Prefix + name + ".Actions").InvokeFunc();
                var items = JsonSerializer.Deserialize<List<LayoutAction>>(json, Json);
                if (items != null) all.AddRange(items);
            }
            catch (Exception)
            {
                // Plugin ohne Knöpfe oder älteres Modul
            }
        }

        return all;
    }

    internal static void RunAction(LayoutAction a)
    {
        if (a.Plugin == PluginName)
        {
            RunLocalAction(a.Id);
            return;
        }

        try { pi?.GetIpcSubscriber<string, bool>(Prefix + a.Plugin + ".RunAction").InvokeFunc(a.Id); }
        catch (Exception) { /* Plugin nicht erreichbar */ }
    }

    private static string? BlockedText(LayoutElement e)
    {
        try
        {
            var r = e.BlockedBy?.Invoke();
            return string.IsNullOrEmpty(r) ? null : Loc.T(r);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int canvasFrame = -1;
    private static ImDrawListPtr canvasList;

    /// <summary>Name des Zeichenfensters für Elemente ohne eigenes Fenster (je Plugin).</summary>
    internal static string CanvasName => "###SharedCanvas." + PluginName;

    /// <summary>
    /// Zeichenfläche für Elemente ohne eigenes Fenster (Fadenkreuz, Symbole …), statt ImGui.GetForegroundDrawList():
    /// außerhalb des Editors der Vordergrund wie bisher, im Editor ein durchsichtiges Vollbildfenster, das das Overlay über den
    /// Blackout, aber unter Menü und Panels legt (der Vordergrund läge über allem, auch über dem Editor). Das Element dazu mit
    /// <see cref="LayoutElement.UsesCanvas"/> anmelden.
    /// </summary>
    public static ImDrawListPtr OnTopDrawList()
    {
        if (!Active) return ImGui.GetForegroundDrawList();
        var f = ImGui.GetFrameCount();
        if (f == canvasFrame) return canvasList;
        canvasFrame = f;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos);
        ImGui.SetNextWindowSize(vp.Size);
        ImGui.Begin(CanvasName,
                    ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing |
                    ImGuiWindowFlags.NoBringToFrontOnFocus);
        canvasList = ImGui.GetWindowDrawList();
        ImGui.End();
        return canvasList;
    }

    internal static LayoutElement? LocalElement(string id) => Local.FirstOrDefault(e => e.Id == id);

    /// <summary>Breite eines eigenen Elements bei 100 % (für Größenangaben in Pixeln), 0 = unbekannt.</summary>
    public static float BaseWidth(string id)
    {
        try
        {
            if (LocalElement(id) is not { } e) return 0f;
            var sc = e.GetScale?.Invoke() ?? 1f;
            return sc > 0.01f ? e.GetRect().Size.X / sc : 0f;
        }
        catch (Exception)
        {
            return 0f;
        }
    }

    // ------------------------------------------------------------------ lokale Elemente

    private static string ListJson() => JsonSerializer.Serialize(LocalInfos(), Json);

    internal static List<LayoutElementInfo> LocalInfos()
    {
        var list = new List<LayoutElementInfo>(Local.Count);
        foreach (var e in Local)
        {
            try
            {
                var (pos, size) = e.GetRect();
                list.Add(new LayoutElementInfo
                {
                    Id = e.Id,
                    Plugin = PluginName,
                    Label = Loc.T(e.Label),
                    X = pos.X,
                    Y = pos.Y,
                    W = size.X,
                    H = size.Y,
                    Locked = e.IsLocked(),
                    Visible = e.IsVisible(),
                    Scalable = e.Scalable,
                    Scale = e.GetScale?.Invoke() ?? 1f,
                    MinScale = e.MinScale,
                    MaxScale = e.MaxScale,
                    WindowName = e.WindowName ?? (e.UsesCanvas && Active ? CanvasName : null),
                    HasSettings = e.DrawSettings != null,
                    CanHide = e.SetVisible != null,
                    OnTop = e.DrawnOnTop,
                    Area = e.Area,
                    Blocked = BlockedText(e),
                    Replaces = e.Replaces,
                    Native = e.NativeAddon,
                    HasSample = e.HasSample,
                    Combined = e.Combined,
                });
            }
            catch (Exception)
            {
                // Element gerade nicht verfügbar
            }
        }

        return list;
    }

    private static bool MoveLocal(string id, Vector2 pos, bool final)
    {
        var e = Local.FirstOrDefault(x => x.Id == id);
        if (e == null || e.IsLocked()) return false;
        e.Move(pos, final);
        return true;
    }

    private static bool ScaleLocal(string id, float scale, bool final)
    {
        var e = Local.FirstOrDefault(x => x.Id == id);
        if (e == null || e.IsLocked() || e.SetScale == null) return false;
        e.SetScale(Math.Clamp(scale, e.MinScale, e.MaxScale), final);
        return true;
    }

    private static bool VisibleLocal(string id, bool visible)
    {
        var e = Local.FirstOrDefault(x => x.Id == id);
        if (e?.SetVisible == null) return false;
        e.SetVisible(visible);
        return true;
    }

    internal static void SetVisible(LayoutElementInfo e, bool visible)
    {
        if (e.Plugin == PluginName)
        {
            VisibleLocal(e.Id, visible);
            return;
        }

        try
        {
            pi?.GetIpcSubscriber<string, bool, bool>(Prefix + e.Plugin + ".Visible").InvokeFunc(e.Id, visible);
        }
        catch (Exception)
        {
            // älteres Plugin ohne Ein-/Ausblenden
        }
    }

    private static bool LockLocal(string id, bool locked)
    {
        var e = Local.FirstOrDefault(x => x.Id == id);
        if (e == null) return false;
        e.SetLocked(locked);
        return true;
    }

    // ------------------------------------------------------------------ für das Overlay (Leiter)

    /// <summary>Alle Elemente aller verbundenen Plugins (eigene direkt, fremde per IPC).</summary>
    internal static List<LayoutElementInfo> AllElements()
    {
        var all = LocalInfos();
        foreach (var name in Peers.Keys.ToList())
        {
            try
            {
                var json = pi!.GetIpcSubscriber<string>(Prefix + name + ".List").InvokeFunc();
                var items = JsonSerializer.Deserialize<List<LayoutElementInfo>>(json, Json);
                if (items != null) all.AddRange(items);
            }
            catch (Exception)
            {
                // Plugin nicht (mehr) erreichbar, z. B. ohne Abmeldung entladen
                Peers.Remove(name);
            }
        }

        return all;
    }

    internal static void Move(LayoutElementInfo e, Vector2 pos, bool final)
    {
        if (e.Plugin == PluginName)
        {
            MoveLocal(e.Id, pos, final);
            return;
        }

        try
        {
            pi?.GetIpcSubscriber<string, float, float, bool, bool>(Prefix + e.Plugin + ".Move").InvokeFunc(e.Id, pos.X, pos.Y, final);
        }
        catch (Exception)
        {
            // ignorieren
        }
    }

    internal static void Scale(LayoutElementInfo e, float scale, bool final)
    {
        if (e.Plugin == PluginName)
        {
            ScaleLocal(e.Id, scale, final);
            return;
        }

        try
        {
            pi?.GetIpcSubscriber<string, float, bool, bool>(Prefix + e.Plugin + ".Scale").InvokeFunc(e.Id, scale, final);
        }
        catch (Exception)
        {
            // älteres Plugin ohne Skalierung
        }
    }

    internal static void Lock(LayoutElementInfo e, bool locked)
    {
        if (e.Plugin == PluginName)
        {
            LockLocal(e.Id, locked);
            return;
        }

        try
        {
            pi?.GetIpcSubscriber<string, bool, bool>(Prefix + e.Plugin + ".Lock").InvokeFunc(e.Id, locked);
        }
        catch (Exception)
        {
            // ignorieren
        }
    }

    // ------------------------------------------------------------------ Einstellungen (für die Allgemein-Seite)

    /// <summary>
    /// Regler „Skalierung“ für die Einstellungsseite eines Elements. Bindet dieselbe Konfigurationseigenschaft wie
    /// <see cref="LayoutElement.GetScale"/>/<see cref="LayoutElement.SetScale"/> und ist dadurch mit dem Layout-Modus synchron.
    /// </summary>
    public static bool ScaleSlider(string label, ref float scale, float min = 0.5f, float max = 2.5f, string? tooltip = null, float basePixels = 0f)
    {
        var v = scale;
        if (!SizeUnits.ScaleSlider(label, ref v, min, max, basePixels, tooltip ?? "Größe des Elements. Auch im Layout-Editor an den Rändern und Ecken des Elements einstellbar."))
            return false;
        scale = MathF.Round(v * 100f) / 100f;
        return true;
    }

    /// <summary>Fertiger Abschnitt „Layout“ für die Einstellungen eines Plugins.</summary>
    /// <param name="extra">Zusätzliche Felder des Plugins in derselben Karte (z. B. Simplify: Layout-Vorlagen und eigene Layouts), unter dem Editor-Knopf.</param>
    public static bool DrawSettingsCard(Func<bool>? extra = null)
    {
        var changed = false;
        Widgets.Section("Layout", "Elemente von Simplify und Immersify gemeinsam verschieben, ausrichten und sperren.");
        Widgets.BeginCard();
        if (Widgets.AccentButton(Active ? "  Layout-Editor beenden  " : "  Layout-Editor öffnen  "))
            Toggle();

        if (extra != null)
        {
            changed |= extra();
            ImGui.Dummy(new Vector2(0, 2f * ImGuiHelpers.GlobalScale));
            ImGui.Separator();
            ImGui.Dummy(new Vector2(0, 2f * ImGuiHelpers.GlobalScale));
        }

        var s = Settings;
        var grid = s.ShowGrid;
        if (Widgets.Toggle("Raster anzeigen", ref grid))
        {
            s.ShowGrid = grid;
            changed = true;
        }

        var snap = s.Snap;
        if (Widgets.Toggle("Einrasten", ref snap, "An Bildschirmrändern, der Bildschirmmitte, anderen Elementen und am Raster, auch beim Skalieren. Alt gedrückt halten = frei verschieben."))
        {
            s.Snap = snap;
            changed = true;
        }

        changed |= SizeUnits.DrawChoice();
        changed |= Motion.DrawSettings();
        changed |= NativeHud.NativePunch.DrawSettings();

        float size = s.GridSize;
        if (Widgets.Slider("Rastergröße", ref size, 4f, 64f, "%.0f px"))
        {
            s.GridSize = (int)MathF.Round(size);
            changed = true;
        }

        var black = s.Blackout;
        if (Widgets.Toggle("Blackout", ref black, "Spielbild hinter dem Layout abdunkeln bzw. schwärzen. Elemente, Raster und Werkzeugleiste bleiben sichtbar."))
        {
            s.Blackout = black;
            changed = true;
        }

        if (s.Blackout)
        {
            var ba = s.BlackoutAlpha;
            if (Widgets.SliderPercent("Blackout-Deckkraft", ref ba, 0.1f, 1f))
            {
                s.BlackoutAlpha = ba;
                changed = true;
            }
        }

        if (s.ToolbarMoved && SharedUi.Widgets.Button(Loc.T("Werkzeugleiste zurücksetzen") + "##lmtbreset"))
        {
            s.ToolbarMoved = false;
            changed = true;
        }

        var names = new List<string> { PluginName };
        names.AddRange(Peers.Keys);
        names.Sort(StringComparer.Ordinal);
        Widgets.Hint(Loc.T("Verbunden:") + " " + string.Join(", ", names) + "  ·  " + Loc.T("Steuerung:") + " " + Leader);
        Widgets.EndCard();
        if (changed) SaveSettings();
        return changed;
    }
}
