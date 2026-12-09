using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Ipc;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using SharedUi;

namespace Mapify.Map;

/// <summary>
/// Wegweisung zum Fokusziel (markiertes Symbol bzw. Flagge) über das Plugin vnavmesh („Stufe 3“).
/// Optional: Ist vnavmesh geladen, wird per IPC (vnavmesh.Nav.Pathfind) der Laufweg berechnet und auf Karte und Minimap als
/// Linie gezeichnet, regelmäßig neu. Ist es nicht geladen, zeigen Kartenleiste und Panels einen Hinweis mit Verweis.
/// Es wird nur angezeigt, nie gelaufen. vnavmesh wird jede Sekunde neu gesucht, auch Nachinstallieren wirkt ohne Neustart.
/// IPC (awgil/ffxiv_navmesh, IPCProvider.cs): Nav.IsReady → bool, Nav.BuildProgress → float (−1 = lädt nicht),
/// Nav.Pathfind(Vector3 from, Vector3 to, bool fly) → Task&lt;List&lt;Vector3&gt;&gt;, Query.Mesh.FlagToPoint → Vector3?,
/// Query.Mesh.PointOnFloor(Vector3 p, bool allowUnlandable, float halfExtentXZ) → Vector3?,
/// Query.Mesh.NearestPointReachable(Vector3 p, float halfExtentXZ, float halfExtentY) → Vector3?.
/// </summary>
public static class NavRoute
{
    public const string PluginName = "vnavmesh";
    public const string RepoUrl = "https://puni.sh/api/repository/veyn";
    public const string ProjectUrl = "https://github.com/awgil/ffxiv_navmesh";

    public enum State
    {
        /// <summary>Wegweisung aus oder kein Fokusziel.</summary>
        Idle,
        Missing,
        OtherMap,
        Building,
        Computing,
        NoPath,
        Ready,
    }

    public static State Status { get; private set; } = State.Idle;
    public static bool Installed { get; private set; }
    public static float BuildProgress { get; private set; } = -1f;
    /// <summary>Länge des Restwegs in Yalm (ab Spieler).</summary>
    public static float Length { get; private set; }
    /// <summary>Gibt es irgendwo ein Fokusziel (für den Hinweis in der Kartenleiste)?</summary>
    public static bool HasGoal { get; private set; }

    private const float UnknownY = -100000f;

    private static ICallGateSubscriber<bool>? ipcReady;
    private static ICallGateSubscriber<float>? ipcProgress;
    private static ICallGateSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>? ipcPathfind;
    private static ICallGateSubscriber<Vector3?>? ipcFlagPoint;
    private static ICallGateSubscriber<Vector3, bool, float, Vector3?>? ipcFloor;
    private static ICallGateSubscriber<Vector3, float, float, Vector3?>? ipcNearest;

    private static List<Vector3> path = new();
    private static Task<List<Vector3>>? pending;
    private static (uint Map, Vector3 World, bool Flag)? goalKey;
    private static Vector3? goalPoint;
    private static Vector3 lastFrom;
    private static uint lastTerritory;
    private static DateTime nextCheck = DateTime.MinValue;
    private static DateTime nextPath = DateTime.MinValue;
    private static DateTime nextGoal = DateTime.MinValue;
    private static bool lastFly;
    private static (uint Map, Vector3 World, bool Flag)? lastPin, lastFlag;
    private static DateTime pinTime, flagTime;
    /// <summary>Erstes Bild nach dem Start: vorhandene Flagge und Markierung nicht gegenseitig löschen.</summary>
    private static bool primed;
    private static (uint Map, Vector3 World, bool Flag)? dismissed, activeGoal;

    /// <summary>Wegweisung für das aktuelle Ziel beenden; ein neues Ziel startet sie wieder.</summary>
    public static void Dismiss()
    {
        dismissed = activeGoal;
        Reset(State.Idle);
    }
    /// <summary>Liegt das Ziel in einem anderen Gebiet: Name des Orts hinter dem Übergang, zu dem der Weg führt.</summary>
    public static string? ViaName { get; private set; }
    /// <summary>Kartenkette (aktuelle Karte … Zielkarte), wenn das Ziel in einem anderen Gebiet liegt.</summary>
    public static List<uint>? RouteChain { get; private set; }
    private static (uint Map, Vector3 World) FinalGoal;
    private static int trimIndex;
    private static Vector3 trimPoint;
    private static double copiedAt = -10;

    private static void EnsureSubscribers()
    {
        if (ipcReady != null) return;
        var pi = MapModule.PluginInterface;
        ipcReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
        ipcProgress = pi.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
        ipcPathfind = pi.GetIpcSubscriber<Vector3, Vector3, bool, Task<List<Vector3>>>("vnavmesh.Nav.Pathfind");
        ipcFlagPoint = pi.GetIpcSubscriber<Vector3?>("vnavmesh.Query.Mesh.FlagToPoint");
        ipcFloor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
        ipcNearest = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
    }

    private static bool IsLoaded()
    {
        try
        {
            return MapModule.PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, PluginName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static void Reset(State state)
    {
        Status = state;
        path = new List<Vector3>();
        pending = null;
        goalPoint = null;
        goalKey = null;
        Length = 0;
        trimIndex = 0;
    }

    /// <summary>Jeden Frame aus MapModule (Framework.Update): Ziel bestimmen, Weg anfragen, Ergebnis übernehmen.</summary>
    public static unsafe void Update()
    {
        var cfg = MapModule.Configuration;
        var now = DateTime.UtcNow;
        if (now >= nextCheck)
        {
            nextCheck = now.AddSeconds(1);
            var was = Installed;
            Installed = IsLoaded();
            if (Installed != was)
            {
                MapModule.Log.Information($"[Simplify] Wegweisung: vnavmesh {(Installed ? "gefunden" : "nicht geladen")}");
                Reset(State.Idle);
            }
        }

        // Fokusziel: das zuletzt gesetzte gewinnt (markiertes Symbol oder Flagge). Früher hatte die Markierung immer Vorrang;
        // lag sie in einem anderen Gebiet, blieb eine neue Flagge im eigenen Gebiet wirkungslos.
        (uint Map, Vector3 World, bool Flag)? pinGoal = MapPin.Active ? (MapPin.MapId, MapPin.World, false) : null;
        (uint Map, Vector3 World, bool Flag)? flagGoal = null;
        var agent = AgentMap.Instance();
        if (agent != null && agent->FlagMarkerCount > 0)
        {
            var f = agent->FlagMapMarkers[0];
            // Höhe unbekannt: fester Wert statt NaN, sonst gilt das Ziel jedes Bild als „neu“ (NaN != NaN)
            flagGoal = (f.MapId, new Vector3(f.XFloat, UnknownY, f.YFloat), true);
        }

        // Nur EIN Fokusziel: neue Markierung entfernt die Flagge, neue Flagge hebt die Markierung auf
        var pinChanged = pinGoal != lastPin;
        var flagChanged = flagGoal != lastFlag;
        if (pinChanged)
        {
            lastPin = pinGoal;
            if (pinGoal != null) pinTime = now;
        }

        if (flagChanged)
        {
            lastFlag = flagGoal;
            if (flagGoal != null) flagTime = now;
        }

        if (pinChanged && pinGoal != null && flagGoal != null && primed)
        {
            Windows.MapWindow.ClearFlag();
            flagGoal = null;
            lastFlag = null;
        }
        else if (flagChanged && flagGoal != null && pinGoal != null && primed)
        {
            MapPin.Clear();
            pinGoal = null;
            lastPin = null;
        }

        primed = true;

        var goal = pinGoal != null && flagGoal != null ? (pinTime >= flagTime ? pinGoal : flagGoal) : pinGoal ?? flagGoal;
        // Beendet (Knopf im Infofenster): bleibt aus, bis ein neues Ziel gesetzt wird; Flagge/Markierung selbst bleiben
        if (dismissed != null && goal != dismissed) dismissed = null;
        if (dismissed != null) goal = null;
        activeGoal = goal;

        HasGoal = goal != null;
        var player = MapModule.ObjectTable.LocalPlayer;
        if (!cfg.NavRouteEnabled || goal == null || player == null)
        {
            if (Status != State.Idle) Reset(State.Idle);
            return;
        }

        if (!Installed)
        {
            if (Status != State.Missing) Reset(State.Missing);
            return;
        }

        // Ziel in einem anderen Gebiet: Weg zum Übergang dieser Karte, über den man auf kürzestem Weg hinkommt
        var currentMap = MapModule.ClientState.MapId;
        ViaName = null;
        RouteChain = null;
        if (goal.Value.Map != currentMap)
        {
            var map = NeighborQuests.Maps?.Get(currentMap);
            var idx = map != null ? NeighborQuests.ExitIndex(map, goal.Value.Map) : -1;
            if (map == null || idx < 0)
            {
                if (Status != State.OtherMap) Reset(State.OtherMap);
                return;
            }

            RouteChain = NeighborQuests.Chain(currentMap, goal.Value.Map);
            FinalGoal = (goal.Value.Map, goal.Value.World);
            var exit = map.Markers[idx];
            var w = map.TextureToWorld(exit.TexPos);
            ViaName = NeighborQuests.Maps?.Get(exit.LinkMapId)?.Name is { Length: > 0 } n ? n : exit.Label;
            goal = (currentMap, new Vector3(w.X, UnknownY, w.Z), false);
        }

        if (MapModule.ClientState.TerritoryType != lastTerritory)
        {
            lastTerritory = MapModule.ClientState.TerritoryType;
            Reset(State.Building);
        }

        EnsureSubscribers();
        bool ready;
        try
        {
            ready = ipcReady!.InvokeFunc();
            if (!ready) BuildProgress = ipcProgress!.InvokeFunc();
        }
        catch (Exception)
        {
            // Plugin geladen, IPC aber (noch) nicht bereit
            if (Status != State.Building) Reset(State.Building);
            BuildProgress = -1f;
            return;
        }

        if (!ready)
        {
            if (Status != State.Building) Reset(State.Building);
            return;
        }

        // Ergebnis einer laufenden Anfrage übernehmen
        if (pending is { IsCompleted: true } done)
        {
            pending = null;
            if (done.IsCompletedSuccessfully && done.Result is { Count: > 0 } result)
            {
                path = result;
                trimIndex = 0;
                Status = State.Ready;
            }
            else if (path.Count == 0)
                Status = State.NoPath;
            // sonst: alten Weg behalten, die nächste Anfrage kommt gleich
        }

        // Zielpunkt auf dem Navmesh (Höhe ist bei Flagge/Kartensymbol meist unbekannt)
        if (goalKey != goal || (goalPoint == null && now >= nextGoal))
        {
            var changed = goalKey != goal;
            goalKey = goal;
            goalPoint = ResolveGoal(goal.Value.World, goal.Value.Flag);
            nextGoal = now.AddSeconds(2);
            if (changed)
            {
                path = new List<Vector3>();
                Status = State.Computing;
                nextPath = DateTime.MinValue;
            }
        }

        if (goalPoint is not { } to)
        {
            Status = State.NoPath;
            return;
        }

        var from = player.Position;
        var fly = cfg.NavRouteFly && (MapModule.Condition[ConditionFlag.InFlight] || MapModule.Condition[ConditionFlag.Diving]);
        UpdateTrim(from);
        if (pending == null && now >= nextPath)
        {
            var moved = Vector3.Distance(from, lastFrom);
            var offRoute = path.Count > 0 && Vector3.Distance(from, trimPoint) > 6f;
            if (path.Count == 0 || moved > 3f || offRoute || fly != lastFly || now >= nextPath.AddSeconds(8))
            {
                try
                {
                    pending = ipcPathfind!.InvokeFunc(from, to, fly);
                    lastFrom = from;
                    lastFly = fly;
                    if (path.Count == 0 && Status != State.NoPath) Status = State.Computing;
                }
                catch (Exception ex)
                {
                    MapModule.Log.Debug($"[Simplify] Wegweisung: Pathfind fehlgeschlagen: {ex.Message}");
                    Status = State.NoPath;
                }

                nextPath = now.AddSeconds(Math.Clamp(cfg.NavRouteInterval, 0.5f, 10f));
            }
        }

        Length = RemainingLength(from);
    }

    private static Vector3? ResolveGoal(Vector3 world, bool flag)
    {
        try
        {
            if (flag && ipcFlagPoint!.InvokeFunc() is { } fp) return fp;
            var hasY = !float.IsNaN(world.Y) && world.Y > UnknownY + 1f && MathF.Abs(world.Y) > 0.01f;
            if (hasY && ipcNearest!.InvokeFunc(world, 5f, 10f) is { } near) return near;
            var top = new Vector3(world.X, 1024f, world.Z);
            return ipcFloor!.InvokeFunc(hasY ? world with { Y = world.Y + 5f } : top, false, 5f)
                   ?? ipcFloor!.InvokeFunc(top, false, 15f)
                   ?? ipcFloor!.InvokeFunc(top, true, 30f)
                   ?? (MapModule.ObjectTable.LocalPlayer is { } pl ? ipcNearest!.InvokeFunc(new Vector3(world.X, pl.Position.Y, world.Z), 40f, 512f) : null);
        }
        catch (Exception ex)
        {
            MapModule.Log.Debug($"[Simplify] Wegweisung: Zielpunkt nicht gefunden: {ex.Message}");
            return null;
        }
    }

    /// <summary>Nächsten Punkt auf dem Weg zum Spieler suchen, damit die Linie zwischen zwei Berechnungen mitwandert.</summary>
    private static void UpdateTrim(Vector3 from)
    {
        if (path.Count == 0) return;
        var best = float.MaxValue;
        var bestIndex = trimIndex;
        var bestPoint = path[Math.Min(trimIndex, path.Count - 1)];
        // Nur ein paar Abschnitte voraus suchen, sonst springt die Linie bei Schleifen
        var end = Math.Min(path.Count - 1, trimIndex + 6);
        for (var i = Math.Max(0, trimIndex); i < end; i++)
        {
            var q = ClosestOnSegment(from, path[i], path[i + 1]);
            var d = Vector3.DistanceSquared(from, q);
            if (d < best)
            {
                best = d;
                bestIndex = i;
                bestPoint = q;
            }
        }

        if (path.Count == 1) bestPoint = path[0];
        trimIndex = bestIndex;
        trimPoint = bestPoint;
    }

    private static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len = ab.LengthSquared();
        if (len < 1e-4f) return a;
        var t = Math.Clamp(Vector3.Dot(p - a, ab) / len, 0f, 1f);
        return a + ab * t;
    }

    private static float RemainingLength(Vector3 from)
    {
        if (path.Count == 0) return 0;
        var len = Vector3.Distance(from, trimPoint);
        var prev = trimPoint;
        for (var i = trimIndex + 1; i < path.Count; i++)
        {
            len += Vector3.Distance(prev, path[i]);
            prev = path[i];
        }

        return len;
    }

    // ------------------------------------------------------------------ Zeichnen

    private static readonly List<List<Vector2>> Runs = new();

    /// <summary>Weg auf Karte bzw. Minimap zeichnen (nur auf der Karte, auf der der Spieler steht).</summary>
    public static void Draw(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip, bool minimap)
    {
        var cfg = MapModule.Configuration;
        if (!cfg.NavRouteEnabled || (minimap ? !cfg.NavRouteOnMinimap : !cfg.NavRouteOnMap)) return;
        if (map.MapId != MapModule.ClientState.MapId)
        {
            if (!minimap) DrawPreview(dl, map, view, clip, cfg);
            return;
        }

        if (Status != State.Ready || path.Count == 0) return;
        if (map.MapId != MapModule.ClientState.MapId) return;
        DrawLine(dl, map, view, clip, minimap, cfg);
    }

    /// <summary>Echter Weg (vnavmesh) auf der Karte, auf der der Spieler steht.</summary>
    private static void DrawLine(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip, bool minimap, Configuration cfg)
    {
        var player = MapModule.ObjectTable.LocalPlayer;
        if (player == null) return;

        var pts = new List<Vector2>(path.Count + 2) { view.ToScreen(map.WorldToTexture(player.Position)) };
        pts.Add(view.ToScreen(map.WorldToTexture(trimPoint)));
        for (var i = trimIndex + 1; i < path.Count; i++)
            pts.Add(view.ToScreen(map.WorldToTexture(path[i])));

        // Abschnitte fein unterteilen und nur Stücke innerhalb des Ausschnitts behalten (Kreis/abgerundete Minimap)
        Runs.Clear();
        List<Vector2>? run = null;
        var step = 5f * ImGuiHelpers.GlobalScale;
        for (var i = 0; i + 1 < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            var n = Math.Clamp((int)(Vector2.Distance(a, b) / step) + 1, 1, 400);
            for (var k = (i == 0 ? 0 : 1); k <= n; k++)
            {
                var p = Vector2.Lerp(a, b, k / (float)n);
                if (clip.Contains(p))
                {
                    if (run == null)
                    {
                        run = new List<Vector2>();
                        Runs.Add(run);
                    }

                    run.Add(p);
                }
                else
                    run = null;
            }
        }

        var sc = ImGuiHelpers.GlobalScale;
        var width = (minimap ? 3f : 4f) * Math.Clamp(cfg.NavRouteWidth, 0.5f, 3f) * sc;
        var col = cfg.NavRouteColorResolved();
        var outline = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.55f * col.W));
        var main = ImGui.ColorConvertFloat4ToU32(col);
        foreach (var r in Runs)
        {
            if (r.Count < 2) continue;
            foreach (var p in r) dl.PathLineTo(p);
            dl.PathStroke(outline, ImDrawFlags.None, width + 3f * sc);
        }

        foreach (var r in Runs)
        {
            if (r.Count < 2) continue;
            foreach (var p in r) dl.PathLineTo(p);
            dl.PathStroke(main, ImDrawFlags.None, width);
        }

        if (!cfg.NavRouteAnimated) return;
        // Helle Punkte, die in Laufrichtung über die Linie wandern
        var spacing = (minimap ? 16f : 22f) * sc;
        var offset = (float)(Environment.TickCount64 / 1000.0 * 26.0 * sc % spacing);
        var light = ImGui.ColorConvertFloat4ToU32(Theme.Mix(col, new Vector4(1f), 0.65f) with { W = 0.9f * col.W });
        foreach (var r in Runs)
        {
            var next = offset;
            var walked = 0f;
            for (var i = 0; i + 1 < r.Count; i++)
            {
                var seg = Vector2.Distance(r[i], r[i + 1]);
                while (next <= walked + seg && seg > 0)
                {
                    var p = Vector2.Lerp(r[i], r[i + 1], (next - walked) / seg);
                    dl.AddCircleFilled(p, width * 0.32f + 0.6f * sc, light, 8);
                    next += spacing;
                }

                walked += seg;
            }
        }
    }

    /// <summary>
    /// Vorschau auf einer fremden Karte der Route: vnavmesh kennt nur das aktuelle Gebiet, daher eine
    /// gestrichelte Linie vom Eintrittsübergang zum Ziel bzw. zum Übergang ins nächste Gebiet der Kette.
    /// </summary>
    private static void DrawPreview(ImDrawListPtr dl, MapContext map, in MapView view, in ViewClip clip, Configuration cfg)
    {
        if (RouteChain is not { Count: >= 2 } chain || Status is State.Missing or State.Idle) return;
        var k = chain.IndexOf(map.MapId);
        if (k <= 0) return;
        var last = k == chain.Count - 1;
        Vector2? targetTex = last ? map.WorldToTexture(FinalGoal.World with { Y = 0 }) : null;
        if (!last)
        {
            var nextMap = chain[k + 1];
            foreach (var m in map.Markers)
                if (m.LinkMapId == nextMap) { targetTex = m.TexPos; break; }
        }

        if (targetTex is not { } target) return;
        // Eintritt: Übergang zur vorherigen Karte, bei mehreren der zum Ziel nächste
        Vector2? entry = null;
        var best = float.MaxValue;
        foreach (var m in map.Markers)
        {
            if (m.LinkMapId != chain[k - 1]) continue;
            var d = Vector2.DistanceSquared(m.TexPos, target);
            if (d < best)
            {
                best = d;
                entry = m.TexPos;
            }
        }

        // Rückfall: Übergang zu irgendeiner früheren Karte der Kette (manche Übergänge verweisen auf Teilkarten)
        if (entry == null)
            foreach (var m in map.Markers)
            {
                var ci = m.LinkMapId == 0 ? -1 : chain.IndexOf(m.LinkMapId);
                if (ci < 0 || ci >= k) continue;
                var d = Vector2.DistanceSquared(m.TexPos, target);
                if (d < best)
                {
                    best = d;
                    entry = m.TexPos;
                }
            }

        if (entry is not { } from) return;
        var sc = ImGuiHelpers.GlobalScale;
        var width = 3.5f * Math.Clamp(cfg.NavRouteWidth, 0.5f, 3f) * sc;
        var col = cfg.NavRouteColorResolved();
        var main = ImGui.ColorConvertFloat4ToU32(col with { W = col.W * 0.9f });
        var outline = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.5f * col.W));

        // Eintrittsübergang markieren (Ring in Wegfarbe), auch wenn (noch) kein Weg da ist
        var ea = view.ToScreen(from);
        if (clip.Contains(ea))
        {
            dl.AddCircle(ea, 13f * sc, outline, 32, 4.5f * sc);
            dl.AddCircle(ea, 13f * sc, main, 32, 2.5f * sc);
        }

        // Näherungsweg aus dem Kartenbild, statt Luftlinie
        if (MapPathfinder.Get(map, from, target) is not { Count: >= 2 } texPath) return;
        var pts = new List<Vector2>(texPath.Count);
        foreach (var t in texPath) pts.Add(view.ToScreen(t));

        // Gestrichelt entlang der Linie (zeigt: Näherung), Striche wandern in Laufrichtung, wenn „Laufende Punkte“ an ist
        var dash = 12f * sc;
        var gap = 7f * sc;
        var period = dash + gap;
        var shift = cfg.NavRouteAnimated ? (float)(Environment.TickCount64 / 1000.0 * 18.0 * sc % period) : 0f;
        for (var pass = 0; pass < 2; pass++)
        {
            var colPass = pass == 0 ? outline : main;
            var w = pass == 0 ? width + 3f * sc : width;
            var walked = 0f;
            for (var i = 0; i + 1 < pts.Count; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                var len = Vector2.Distance(a, b);
                if (len < 0.01f) continue;
                var dir = (b - a) / len;
                // Strichanfänge in diesem Abschnitt: Phase relativ zur bisherigen Länge
                var phase = (walked - shift) % period;
                if (phase < 0) phase += period;
                for (var t = -phase; t < len; t += period)
                {
                    var t0 = MathF.Max(0f, t);
                    var t1 = MathF.Min(len, t + dash);
                    if (t1 <= t0) continue;
                    var p0 = a + dir * t0;
                    var p1 = a + dir * t1;
                    if (!clip.Contains(p0) || !clip.Contains(p1)) continue;
                    dl.AddLine(p0, p1, colPass, w);
                }

                walked += len;
            }
        }
    }

    // ------------------------------------------------------------------ Kartenleiste und Panels

    /// <summary>Kurzer Zustandstext für die Kartenleiste, oder null (nichts zeigen).</summary>
    public static string? StatusText() => Status switch
    {
        State.Missing => Loc.T("Wegweisung: vnavmesh fehlt"),
        State.OtherMap => Loc.T("Ziel nur per Teleport erreichbar"),
        State.Building => BuildProgress >= 0
                              ? $"{Loc.T("Navmesh wird geladen")} {BuildProgress * 100f:0} %"
                              : Loc.T("Navmesh wird geladen …"),
        State.Computing => Loc.T("Weg wird berechnet …"),
        State.NoPath => Loc.T("Kein Weg gefunden"),
        State.Ready => ViaName != null
                           ? $"{Loc.T("Weg zum Übergang")} ({ViaName}): {Length:0} Yalm"
                           : $"{Loc.T("Weg:")} {Length:0} Yalm",
        _ => null,
    };

    /// <summary>Plakette in der Kartenleiste (rechtsbündig bis <paramref name="right"/>). Klick öffnet das Infofenster.</summary>
    public static void DrawToolbarChip(float left, float right, float centerY)
    {
        var cfg = MapModule.Configuration;
        if (!cfg.NavRouteEnabled || !cfg.NavRouteToolbar) return;
        if (StatusText() is not { } text) return;
        var s = ImGuiHelpers.GlobalScale;
        var missing = Status == State.Missing;
        var icon = missing ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.Route;
        var iconW = 16f * s;
        var pad = new Vector2(10f, 5f) * s;
        var avail = right - left;
        if (avail < 80f * s) return;
        text = Widgets.Ellipsize(text, avail - iconW - pad.X * 2 - 6f * s);
        var ts = ImGui.CalcTextSize(text);
        var size = new Vector2(pad.X * 2 + iconW + 6f * s + ts.X, MathF.Max(ts.Y, iconW) + pad.Y * 2);
        var min = new Vector2(right - size.X, centerY - size.Y / 2f);
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton("##navroute.chip", size);
        var hovered = ImGui.IsItemHovered();
        var gid = ImGui.GetID("##navroute.chip");
        var ht = Motion.Toggle(gid, hovered, 0.12f);
        var dl = ImGui.GetWindowDrawList();
        var p = Theme.P;
        var tone = missing ? new Vector4(1f, 0.72f, 0.25f, 1f) : Theme.Accent;
        var r = MathF.Min(size.Y / 2f, 8f * s);
        dl.AddRectFilled(min, min + size, Theme.U32(Theme.Mix(p.WindowBg, tone, 0.12f + 0.12f * ht) with { W = 0.92f }), r);
        dl.AddRect(min, min + size, Theme.U32(tone with { W = 0.45f + 0.45f * ht }), r, ImDrawFlags.None, 1.2f * s);
        Spacing.IconIn(dl, min + new Vector2(pad.X, 0), min + new Vector2(pad.X + iconW, size.Y), icon, Theme.U32(tone));
        dl.AddText(Spacing.Snap(new Vector2(min.X + pad.X + iconW + 6f * s, centerY - ts.Y / 2f)), Theme.U32(missing ? p.Text : Theme.Mix(p.TextDim, p.Text, 0.5f + 0.5f * ht)), text);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(missing ? "Klicken: so richtest du die Wegweisung ein" : "Klicken: Details oder Wegweisung beenden");
        }

        if (clicked) ImGui.OpenPopup("##navroute.info");
        // Gemeinsamer Tooltip-/Kartenstil (Innenabstand, Rand, Rundung), sonst erbt das Popup den Innenabstand 0 der Kartenleiste
        using (Widgets.TooltipStyle())
        {
            ImGui.SetNextWindowSize(new Vector2(380f * s, 0));
            if (ImGui.BeginPopup("##navroute.info"))
            {
                DrawInfo(false);
                ImGui.EndPopup();
            }
        }
    }

    /// <summary>Inhalt für Panels und das Infofenster: Zustand bzw. ausführlicher Hinweis, wenn vnavmesh fehlt.</summary>
    public static bool DrawInfo(bool inPanel)
    {
        var changed = false;
        var s = ImGuiHelpers.GlobalScale;
        if (!inPanel && activeGoal != null && Status != State.Idle)
        {
            if (Widgets.AccentButton(Loc.T("Wegweisung beenden")))
            {
                Dismiss();
                ImGui.CloseCurrentPopup();
            }

            Widgets.Hint("Flagge bzw. Markierung bleiben. Setzt du ein neues Ziel, startet die Wegweisung wieder.");
            ImGui.Dummy(new Vector2(0, Spacing.Xs * s));
        }

        if (!Installed)
        {
            var warn = new Vector4(1f, 0.72f, 0.25f, 1f);
            ImGui.PushStyleColor(ImGuiCol.Text, warn);
            ImGui.TextUnformatted(Loc.T("vnavmesh ist nicht installiert"));
            ImGui.PopStyleColor();
            Widgets.Hint("Die Wegweisung zeigt den echten Laufweg zur Flagge bzw. zum markierten Symbol als Linie auf Karte und Minimap. "
                         + "Den Weg berechnet das kostenlose Plugin vnavmesh (von veyn). Simplify zeigt ihn nur an und läuft nie selbst.");
            ImGui.Dummy(new Vector2(0, 4f * s));
            Widgets.Hint("So installierst du es:");
            Widgets.Hint("1. Dalamud-Einstellungen → Experimentell → Eigene Plugin-Repositorys: die Adresse unten einfügen, auf + klicken und speichern.");
            Widgets.Hint("2. Im Plugin-Installer nach „vnavmesh“ suchen und installieren.");
            Widgets.Hint("3. Fertig: Simplify erkennt vnavmesh sofort, ohne Neustart.");
            ImGui.Dummy(new Vector2(0, 4f * s));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
            ImGui.TextUnformatted(RepoUrl);
            ImGui.PopStyleColor();
            var copied = Environment.TickCount64 / 1000.0 - copiedAt < 2.0;
            // Knöpfe fließen: passt der nächste nicht mehr in die Zeile, beginnt eine neue (schmale Popups/Panels)
            var first = true;
            void Next(string text)
            {
                if (first)
                {
                    first = false;
                    return;
                }

                var gap = Spacing.Sm * s;
                var w = ImGui.CalcTextSize(text).X + ImGui.GetStyle().FramePadding.X * 2f;
                var lineStart = ImGui.GetCursorScreenPos().X;
                var limit = lineStart + ImGui.GetContentRegionAvail().X;
                // sonst: neue Zeile mit dem normalen Zeilenabstand
                if (ImGui.GetItemRectMax().X + gap + w <= limit) ImGui.SameLine(0, gap);
            }

            var copyLabel = Loc.T(copied ? "Kopiert" : "Adresse kopieren");
            Next(copyLabel);
            if (Widgets.AccentButton(copyLabel))
            {
                ImGui.SetClipboardText(RepoUrl);
                copiedAt = Environment.TickCount64 / 1000.0;
            }

            var settingsLabel = Loc.T("Einstellungen öffnen");
            Next(settingsLabel);
            if (Widgets.Button(settingsLabel))
                MapModule.PluginInterface.OpenDalamudSettingsTo(SettingsOpenKind.Experimental);
            var installerLabel = Loc.T("Plugin-Installer");
            Next(installerLabel);
            if (Widgets.Button(installerLabel))
                MapModule.PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins, PluginName);
            var githubLabel = Loc.T("Projektseite (GitHub)");
            Next(githubLabel);
            if (Widgets.Button(githubLabel))
                Dalamud.Utility.Util.OpenLink(ProjectUrl);
            return changed;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.45f, 0.85f, 0.45f, 1f));
        ImGui.TextUnformatted(Loc.T("vnavmesh ist geladen"));
        ImGui.PopStyleColor();
        Widgets.Hint(Status switch
        {
            State.Idle => MapModule.Configuration.NavRouteEnabled
                              ? "Setze eine Flagge oder markiere ein Symbol per Mittelklick auf der großen Karte, dann erscheint der Weg."
                              : "Die Wegweisung ist ausgeschaltet.",
            State.OtherMap => "Das Ziel liegt in einem anderen Gebiet, das zu Fuß nicht über Übergänge erreichbar ist (oder mehr als 6 Gebiete entfernt). Teleportiere dich in die Nähe, dann erscheint der Weg.",
            State.Building => "vnavmesh lädt bzw. erstellt gerade das Navmesh für dieses Gebiet. Beim ersten Besuch kann das einige Minuten dauern.",
            State.Computing => "Der Weg wird berechnet …",
            State.NoPath => "vnavmesh hat keinen Weg zum Ziel gefunden (z. B. Ziel außerhalb begehbarer Flächen).",
            State.Ready => ViaName != null
                               ? $"{Loc.T("Das Ziel liegt in einem anderen Gebiet. Der Weg führt zum Übergang nach")} {ViaName}: {Length:0} Yalm"
                               : $"{Loc.T("Restweg:")} {Length:0} Yalm",
            _ => "",
        });
        return changed;
    }
}
