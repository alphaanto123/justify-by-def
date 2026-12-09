using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SharedUi.NativeHud;

/// <summary>
/// Spielfenster liegen vorn: Alles, was ein Plugin per ImGui über den äußeren
/// Rand eines sichtbaren Spielfensters zeichnet, wird jedes Bild ausgestanzt, und Mausklicks gehen dort ans Spiel.
/// ImGui zeichnet immer nach der Spiel-UI; statt Ebenen zu tauschen, teilen wir jeden Zeichenbefehl unserer Fenster
/// in bis zu vier Stücke, deren Beschnitt das Loch ausspart (gleiche Dreiecke, andere ClipRects).
/// Eigentum: Fenster, die zwischen <see cref="BeginFrame"/> und <see cref="EndFrame"/> dieses Plugins begonnen wurden
/// (BeginOrderWithinContext), dazu die Teile der Vorder-/Hintergrund-Zeichenliste aus dieser Zeit.
/// Schalter gemeinsam für Simplify und Immersify in pluginConfigs\SharedUi\punch.json.
/// </summary>
public static unsafe class NativePunch
{
    private sealed class PunchFile
    {
        public bool Enabled { get; set; } = true;
    }

    /// <summary>Wird nie ausgestanzt: Vollbild-/HUD-artige Addons ohne „_“ am Anfang.</summary>
    private static readonly string[] ExcludedPrefixes =
    {
        "NamePlate", "ChatLog", "Fade", "ScreenFrame", "ScreenLog", "ScreenInfo", "CursorAddon", "LoadingScreen",
        "NowLoading", "Logo", "TitleLogo", "Title", "CharaSelect", "_",
        // HUD ohne „_“ (aus logs\punch_addons.txt)
        "CastBarEnemy", "ScenarioTree",
    };

    private static IDalamudPluginInterface? pi;
    private static string? file;
    private static string? diagFile;
    private static PunchFile data = new();
    private static long nextCheck;
    private static DateTime stamp;

    private static readonly List<Vector4> Holes = new();
    private static readonly List<string> HoleNames = new();
    /// <summary>Wann jedes Loch-Fenster zuletzt nach vorn kam (Öffnen oder Klick), parallel zu <see cref="Holes"/>.</summary>
    private static readonly List<long> HoleStamps = new();
    /// <summary>Alle Löcher, die das gerade bearbeitete Fenster ausstanzen (älter als das Spielfenster).</summary>
    private static readonly List<Vector4> Active = new();
    /// <summary>Spielfenster (Addon-Zeiger) → Zeitpunkt, an dem es nach vorn kam.</summary>
    private static readonly Dictionary<nint, long> NativeFront = new();
    /// <summary>Unsere Wurzelfenster (ImGui-Id) → Zeitpunkt, an dem es nach vorn kam (Erscheinen oder Klick).</summary>
    private static readonly Dictionary<uint, long> OwnFront = new();
    private static readonly HashSet<nint> SeenNative = new();
    private static readonly List<nint> HoleKeys = new();
    private static readonly List<int> HoleNodes = new();
    private static long clock;
    private static readonly HashSet<string> Logged = new();
    private static readonly List<ImDrawCmd> Tmp = new();
    private static readonly List<Vector4> FragA = new();
    private static readonly List<Vector4> FragB = new();

    private static bool frameActive;
    private static int startOrder;
    private static int frameNo = -1;
    private static int fgStart = -1, bgStart = -1;
    private static ImDrawListPtr fgList, bgList;

    /// <summary>Wird an, wenn ein anderer Teil (Layout-Editor) gerade alles sehen will.</summary>
    public static Func<bool>? Suspended { get; set; }

    /// <summary>
    /// Möglichst früh im Plugin-Konstruktor aufrufen (vor allen anderen UiBuilder.Draw-Anmeldungen), damit alle
    /// Fenster des Plugins nach <see cref="BeginFrame"/> begonnen werden. Mehrfachaufruf ist harmlos.
    /// </summary>
    public static void Init(IDalamudPluginInterface pluginInterface)
    {
        if (pi != null) return;
        pi = pluginInterface;
        try
        {
            var root = pluginInterface.ConfigDirectory.Parent?.FullName ?? pluginInterface.ConfigDirectory.FullName;
            file = Path.Combine(SharedConfig.Dir(root), "punch.json");
        }
        catch (Exception)
        {
            file = null;
        }

        try
        {
            var logs = Path.Combine(pluginInterface.AssemblyLocation.Directory?.Parent?.FullName ?? pluginInterface.GetPluginConfigDirectory(), "logs");
            diagFile = Path.Combine(logs, "punch_addons.txt");
        }
        catch (Exception)
        {
            diagFile = null;
        }

        Reload();
        pluginInterface.UiBuilder.Draw += BeginFrame;
        pluginInterface.UiBuilder.Draw += EndFrame;
    }

    public static void Dispose()
    {
        if (pi == null) return;
        pi.UiBuilder.Draw -= BeginFrame;
        pi.UiBuilder.Draw -= EndFrame;
        pi = null;
    }

    /// <summary>Spielfenster stanzen sich durch unsere Fenster (Standard an, gilt für Simplify und Immersify).</summary>
    public static bool Enabled
    {
        get
        {
            Check();
            return data.Enabled;
        }
        set
        {
            data.Enabled = value;
            Write();
        }
    }

    public static bool DrawSettings()
    {
        var on = Enabled;
        if (!Widgets.Toggle("Spielfenster im Vordergrund", ref on,
                "Spielfenster, Dialoge, Kontextmenüs und Spiel-Tooltips können über den Plugin-Fenstern liegen: Vorn liegt, was zuletzt geöffnet oder angeklickt wurde. Liegt ein Spielfenster vorn, wird unser Fenster dort ausgespart, und Klicks gehen ans Spiel. Gilt für Simplify und Immersify."))
            return false;
        Enabled = on;
        return true;
    }

    // ------------------------------------------------------------------ Bildablauf

    private static void BeginFrame()
    {
        frameActive = false;
        PollMouse();
        // Ende immer als letzten Zeichenschritt dieses Plugins halten (wirkt ab dem nächsten Bild)
        if (pi != null)
        {
            pi.UiBuilder.Draw -= EndFrame;
            pi.UiBuilder.Draw += EndFrame;
        }

        try
        {
            if (!Enabled || (Suspended?.Invoke() ?? false)) return;
            var ctx = ImGui.GetCurrentContext();
            if (ctx.IsNull) return;
            CollectHoles();
            if (Holes.Count == 0) return;

            startOrder = ctx.WindowsActiveCount;
            frameNo = ctx.FrameCount;

            // Neue Befehlsgrenze in den gemeinsamen Listen: alles danach stammt von diesem Plugin
            fgList = ImGui.GetForegroundDrawList();
            bgList = ImGui.GetBackgroundDrawList();
            fgList.AddDrawCmd();
            fgStart = fgList.CmdBuffer.Size - 1;
            bgList.AddDrawCmd();
            bgStart = bgList.CmdBuffer.Size - 1;
            frameActive = true;
        }
        catch (Exception)
        {
            frameActive = false;
        }
    }

    private static void EndFrame()
    {
        if (!frameActive) return;
        frameActive = false;
        try
        {
            var ctx = ImGui.GetCurrentContext();
            if (ctx.IsNull || ctx.FrameCount != frameNo) return;
            var mouse = rawMouse ?? ImGui.GetIO().MousePos;
            // Klicks aufs Spiel sieht ImGui nicht immer (nur wenn es die Maus will) → zusätzlich Windows direkt fragen
            var clicked = rawClicked || ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right);
            var hovered = ctx.HoveredWindow;
            uint hoveredRoot = 0;
            if (!hovered.IsNull && !hovered.RootWindow.IsNull) hoveredRoot = hovered.RootWindow.ID;

            ref var windows = ref ctx.Windows;

            // 1) Eigene Fenster dieses Bildes, Reihenfolge-Stempel pflegen
            Mine.Clear();
            for (var i = 0; i < windows.Size; i++)
            {
                var w = windows.Data[i];
                if (w.IsNull) continue;
                if (w.LastFrameActive != frameNo || w.BeginOrderWithinContext < startOrder) continue;
                if (!w.Active || w.Hidden) continue;
                var isRoot = w.RootWindow.IsNull || w.RootWindow.Handle == w.Handle;
                var rootId = isRoot ? w.ID : w.RootWindow.ID;
                // Unbekannt und nicht gerade erschienen (z. B. schon offen, bevor das erste Spielfenster kam) = ganz hinten
                if (!OwnFront.ContainsKey(rootId))
                    OwnFront[rootId] = w.Appearing ? ++clock : 0;
                else if (w.Appearing && isRoot)
                    OwnFront[rootId] = ++clock;
                Mine.Add((w, rootId, isRoot));
            }

            // 2) Ein Klick hat genau ein Ziel: das vorderste Fenster unter der Maus.
            //    Unser Fenster gewinnt, wenn die Maus auf seinem sichtbaren Teil liegt (in keinem Loch, das es gerade
            //    ausstanzt) und es Eingaben annimmt; sonst das Spielfenster unter der Maus.
            if (clicked)
            {
                long best = -1;
                uint bestRoot = 0;
                string bestName = "";
                foreach (var (w, rootId, isRoot) in Mine)
                {
                    if (!isRoot) continue;
                    if ((w.Flags & ImGuiWindowFlags.NoMouseInputs) != 0) continue;
                    var rect = new Vector4(w.Pos.X, w.Pos.Y, w.Pos.X + w.Size.X, w.Pos.Y + w.Size.Y);
                    if (!Contains(rect, mouse)) continue;
                    var own = OwnFront[rootId];
                    SelectHoles(rect, own);
                    if (InAny(Active, mouse)) continue;
                    if (own > best)
                    {
                        best = own;
                        bestRoot = rootId;
                        bestName = Name(w);
                    }
                }

                if (best >= 0)
                {
                    var now = ++clock;
                    OwnFront[bestRoot] = now;
                    LogClick($"eigen {bestName} hovered={(hoveredRoot == bestRoot ? "ja" : "nein")} vorher={best} jetzt={now} roh={rawClicked} maus={mouse.X:0},{mouse.Y:0}");
                }
                else
                {
                    var now = 0L;
                    for (var h = 0; h < Holes.Count; h++)
                        if (Contains(Holes[h], mouse))
                        {
                            if (now == 0) now = ++clock;
                            NativeFront[HoleKeys[h]] = now;
                        }

                    if (now != 0)
                    {
                        var first = "";
                        for (var h = 0; h < Holes.Count; h++)
                            if (NativeFront.TryGetValue(HoleKeys[h], out var f) && f == now)
                            {
                                HoleStamps[h] = now;
                                if (first.Length == 0) first = HoleNames[h];
                            }

                        var hv = hovered.IsNull ? "-" : Name(hovered);
                        LogClick($"spiel {first} jetzt={now} imgui-hover={hv} roh={rawClicked}");
                    }
                    else
                        LogClick($"ohne Ziel maus={mouse.X:0},{mouse.Y:0} roh={rawClicked} löcher={Holes.Count}");
                }
            }

            // 3) Ausstanzen nach Reihenfolge
            foreach (var (w, rootId, _) in Mine)
            {
                var own = OwnFront[rootId];
                var rect = new Vector4(w.Pos.X, w.Pos.Y, w.Pos.X + w.Size.X, w.Pos.Y + w.Size.Y);
                SelectHoles(rect, own);
                if (Active.Count == 0) continue;
                Cut(w.DrawList, 0);

                // Klicks im Loch ans Spiel: ImGui lässt die Maus durch dieses Rechteck (eins je Fenster: das unter der Maus)
                var mouseHole = -1;
                for (var h = 0; h < Active.Count; h++)
                    if (Contains(Active[h], mouse))
                    {
                        mouseHole = h;
                        break;
                    }

                if (mouseHole >= 0)
                {
                    var hole = Active[mouseHole];
                    var off = new Vector2(hole.X, hole.Y) - w.Pos;
                    var size = new Vector2(hole.Z - hole.X, hole.W - hole.Y);
                    w.HitTestHoleOffset = new ImVec2Ih { X = ClampShort(off.X), Y = ClampShort(off.Y) };
                    w.HitTestHoleSize = new ImVec2Ih { X = ClampShort(MathF.Max(1, size.X)), Y = ClampShort(MathF.Max(1, size.Y)) };
                }
            }

            // Freie Zeichnungen (Symbole, Fadenkreuz …) haben keine Reihenfolge: Spielfenster immer vorn
            Active.Clear();
            Active.AddRange(Holes);
            if (!fgList.IsNull && fgStart >= 0) Cut(fgList, fgStart);
            if (!bgList.IsNull && bgStart >= 0) Cut(bgList, bgStart);
        }
        catch (Exception)
        {
            // nie das Zeichnen stören
        }
    }

    private static bool InAny(List<Vector4> rects, Vector2 p)
    {
        foreach (var r in rects)
            if (Contains(r, p))
                return true;
        return false;
    }

    private static string Name(ImGuiWindowPtr w)
    {
        try { return w.Name == null ? "?" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)w.Name) ?? "?"; }
        catch (Exception) { return "?"; }
    }

    private static int clickLines;
    private static readonly List<(ImGuiWindowPtr W, uint Root, bool IsRoot)> Mine = new();

    /// <summary>Diagnose (höchstens 60 Zeilen je Sitzung): wer bei einem Klick nach vorn kam.</summary>
    private static void LogClick(string text)
    {
        if (diagFile == null || clickLines >= 120) return;
        clickLines++;
        try { File.AppendAllText(diagFile, $"{DateTime.Now:HH:mm:ss.fff} Klick {text}\n"); }
        catch (Exception) { /* egal */ }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT p);

    private static bool prevDown;
    private static bool rawClicked;
    private static Vector2? rawMouse;

    /// <summary>Maustasten und Zeigerposition direkt von Windows (einmal je Bild, Flanke = Klick).</summary>
    private static void PollMouse()
    {
        try
        {
            var down = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;
            rawClicked = down && !prevDown;
            prevDown = down;
            rawMouse = null;
            if (GetCursorPos(out var pt))
            {
                // ImGui rechnet mit Mehrfach-Ansichten in Bildschirmkoordinaten; ohne sie relativ zum Spielfenster
                var io = ImGui.GetIO();
                var viewports = (io.ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0;
                rawMouse = viewports ? new Vector2(pt.X, pt.Y) : null;
            }
        }
        catch (Exception)
        {
            rawClicked = false;
            rawMouse = null;
        }
    }

    private static short ClampShort(float v) => (short)Math.Clamp((int)MathF.Round(v), short.MinValue, short.MaxValue);

    // ------------------------------------------------------------------ Löcher

    private static void CollectHoles()
    {
        Holes.Clear();
        HoleNames.Clear();
        HoleStamps.Clear();
        HoleKeys.Clear();
        HoleNodes.Clear();
        SeenNative.Clear();
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return;
        var vpPos = ImGui.GetMainViewport().Pos;
        var vpSize = ImGui.GetMainViewport().Size;
        var screenArea = MathF.Max(1, vpSize.X * vpSize.Y);

        ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.AllLoadedUnitsList;
        var count = Math.Min((int)list.Count, list.Entries.Length);
        for (var i = 0; i < count; i++)
        {
            var unit = list.Entries[i].Value;
            if (unit == null || !unit->IsVisible) continue;
            var root = unit->RootNode;
            if (root == null || !root->IsVisible() || root->Alpha_2 == 0) continue;
            var name = unit->NameString;
            if (name.Length == 0 || IsExcluded(name)) continue;

            var scale = unit->Scale <= 0 ? 1f : unit->Scale;
            var w = root->Width * scale;
            var h = root->Height * scale;
            if (w < 4 || h < 4) continue;
            if (w * h > screenArea * 0.8f) continue; // Vollbild-Ebenen (Überblendungen, Ladebildschirm …)

            var x = vpPos.X + unit->X;
            var y = vpPos.Y + unit->Y;
            var r = new Vector4(x, y, x + w, y + h);
            // ganz außerhalb des Bildes (z. B. von Simplify beiseite gelegte Originale)
            if (r.Z <= vpPos.X || r.W <= vpPos.Y || r.X >= vpPos.X + vpSize.X || r.Y >= vpPos.Y + vpSize.Y) continue;
            var key = (nint)unit;
            SeenNative.Add(key);
            // neu sichtbar = kommt nach vorn
            if (!NativeFront.TryGetValue(key, out var front)) NativeFront[key] = front = ++clock;
            // Form: sichtbare Bausteine des Fensters statt des äußeren Rechtecks
            CollectShape(unit, vpPos, r);
            foreach (var part in Shape)
            {
                Holes.Add(part);
                HoleNames.Add(name);
                HoleStamps.Add(front);
                HoleKeys.Add(key);
                HoleNodes.Add(lastNodes);
            }
        }

        // geschlossene Spielfenster vergessen (beim nächsten Öffnen wieder vorn)
        if (NativeFront.Count > SeenNative.Count)
            foreach (var k in new List<nint>(NativeFront.Keys))
                if (!SeenNative.Contains(k))
                    NativeFront.Remove(k);
        if (Shapes.Count > SeenNative.Count)
            foreach (var k in new List<nint>(Shapes.Keys))
                if (!SeenNative.Contains(k))
                    Shapes.Remove(k);

        LogNew();
    }

    private static readonly List<Vector4> Shape = new();
    private static readonly List<Vector4> Parts = new();
    private static readonly List<float> Ys = new();
    private const int MaxParts = 160;
    private static int lastNodes;

    /// <summary>
    /// Sammelt die sichtbaren Bausteine eines Spielfensters (Bild-, Neunfeld-, Text-, Zähler- und Komponentenknoten der
    /// obersten Knotenliste; Container und Klickflächen zählen nicht) und fasst ihre Vereinigung zu wenigen,
    /// überschneidungsfreien Rechtecken zusammen. Ergebnis in <see cref="Shape"/>; ohne Bausteine das äußere Rechteck.
    /// </summary>
    private sealed class ShapeCache
    {
        public long Until;
        public Vector2 Size;
        public int Nodes;
        public readonly List<Vector4> Rel = new();
    }

    /// <summary>Form je Spielfenster, relativ zur linken oberen Ecke; alle 200 ms oder bei Größenänderung neu.</summary>
    private static readonly Dictionary<nint, ShapeCache> Shapes = new();

    private static void CollectShape(AtkUnitBase* unit, Vector2 vpPos, Vector4 outer)
    {
        var origin = new Vector2(outer.X, outer.Y);
        var size = new Vector2(outer.Z - outer.X, outer.W - outer.Y);
        var now = Environment.TickCount64;
        if (Shapes.TryGetValue((nint)unit, out var c) && now < c.Until && c.Size == size)
        {
            Shape.Clear();
            lastNodes = c.Nodes;
            foreach (var q in c.Rel) Shape.Add(new Vector4(q.X + origin.X, q.Y + origin.Y, q.Z + origin.X, q.W + origin.Y));
            return;
        }

        BuildShape(unit, vpPos, outer);
        c ??= new ShapeCache();
        c.Until = now + 200;
        c.Size = size;
        c.Nodes = lastNodes;
        c.Rel.Clear();
        foreach (var q in Shape) c.Rel.Add(new Vector4(q.X - origin.X, q.Y - origin.Y, q.Z - origin.X, q.W - origin.Y));
        Shapes[(nint)unit] = c;
    }

    private static void BuildShape(AtkUnitBase* unit, Vector2 vpPos, Vector4 outer)
    {
        Shape.Clear();
        Parts.Clear();
        try
        {
            var count = unit->UldManager.NodeListCount;
            var nodes = unit->UldManager.NodeList;
            if (nodes != null)
                for (var i = 0; i < count; i++)
                {
                    var n = nodes[i];
                    if (n == null) continue;
                    var t = n->Type;
                    if (t == NodeType.Res || t == NodeType.Collision) continue;
                    if (n->Width < 2 || n->Height < 2) continue;
                    if (!EffectivelyVisible(n, out var sx, out var sy)) continue;
                    var x = vpPos.X + n->ScreenX;
                    var y = vpPos.Y + n->ScreenY;
                    var r = new Vector4(x, y, x + n->Width * sx, y + n->Height * sy);
                    // auf das Fenster begrenzen (Schatten/Überstände außerhalb des Wurzelrechtecks zählen nicht)
                    r = new Vector4(MathF.Max(r.X, outer.X), MathF.Max(r.Y, outer.Y), MathF.Min(r.Z, outer.Z), MathF.Min(r.W, outer.W));
                    if (r.Z - r.X < 2 || r.W - r.Y < 2) continue;
                    Parts.Add(r);
                    if (Parts.Count > 256) break;
                }
        }
        catch (Exception)
        {
            Parts.Clear();
        }

        if (Parts.Count == 0)
        {
            lastNodes = 0;
            Shape.Add(outer);
            return;
        }

        lastNodes = Parts.Count;
        Union();
        if (Shape.Count == 0 || Shape.Count > MaxParts)
        {
            Shape.Clear();
            Shape.Add(outer);
        }
    }

    /// <summary>Sichtbar samt aller Eltern, Deckkraft &gt; 0; gibt die aufmultiplizierte Skalierung zurück.</summary>
    private static bool EffectivelyVisible(AtkResNode* n, out float sx, out float sy)
    {
        sx = 1f;
        sy = 1f;
        var depth = 0;
        for (var p = n; p != null && depth < 64; p = p->ParentNode, depth++)
        {
            if (!p->IsVisible() || p->Alpha_2 == 0) return false;
            sx *= p->ScaleX;
            sy *= p->ScaleY;
        }

        return sx > 0 && sy > 0;
    }

    private static readonly List<(float A, float B)> Spans = new();

    /// <summary>Vereinigung von <see cref="Parts"/>: zwischen je zwei waagerechten Kanten die überdeckten x-Spannen
    /// bestimmen, gleiche Spannen untereinander zu einem Rechteck zusammenlegen.</summary>
    private static void Union()
    {
        Ys.Clear();
        foreach (var r in Parts)
        {
            Ys.Add(MathF.Round(r.Y));
            Ys.Add(MathF.Round(r.W));
        }

        Dedupe(Ys);
        var ny = Ys.Count - 1;
        if (ny <= 0) return;

        var open = new Dictionary<(float, float), int>();
        var next = new Dictionary<(float, float), int>();
        for (var j = 0; j < ny; j++)
        {
            var cy = (Ys[j] + Ys[j + 1]) * 0.5f;
            Spans.Clear();
            foreach (var r in Parts)
                if (cy >= r.Y && cy < r.W)
                    Spans.Add((MathF.Round(r.X), MathF.Round(r.Z)));
            Spans.Sort((u, v) => u.A.CompareTo(v.A));
            next.Clear();
            var i = 0;
            while (i < Spans.Count)
            {
                var x1 = Spans[i].A;
                var x2 = Spans[i].B;
                i++;
                while (i < Spans.Count && Spans[i].A <= x2 + 1f)
                {
                    x2 = MathF.Max(x2, Spans[i].B);
                    i++;
                }

                var k = (x1, x2);
                if (open.TryGetValue(k, out var idx))
                {
                    var s0 = Shape[idx];
                    Shape[idx] = new Vector4(s0.X, s0.Y, s0.Z, Ys[j + 1]);
                    next[k] = idx;
                }
                else
                {
                    Shape.Add(new Vector4(x1, Ys[j], x2, Ys[j + 1]));
                    next[k] = Shape.Count - 1;
                }
            }

            (open, next) = (next, open);
        }
    }

    private static void Dedupe(List<float> v)
    {
        v.Sort();
        var w = 0;
        for (var i = 0; i < v.Count; i++)
            if (w == 0 || v[i] - v[w - 1] >= 1f)
                v[w++] = v[i];
        v.RemoveRange(w, v.Count - w);
    }

    private static bool IsExcluded(string name)
    {
        foreach (var p in ExcludedPrefixes)
            if (name.StartsWith(p, StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>Diagnose: jedes Addon, das zum ersten Mal ein Loch stanzt, landet einmal in logs\punch_addons.txt.</summary>
    private static void LogNew()
    {
        if (diagFile == null) return;
        StringBuilder? sb = null;
        for (var i = 0; i < HoleNames.Count; i++)
        {
            if (!Logged.Add(HoleNames[i])) continue;
            var parts = 0;
            for (var j = 0; j < HoleNames.Count; j++)
                if (HoleNames[j] == HoleNames[i]) parts++;
            var r = Holes[i];
            sb ??= new StringBuilder();
            sb.Append($"{DateTime.Now:HH:mm:ss} {HoleNames[i]} x={r.X:0} y={r.Y:0} w={r.Z - r.X:0} h={r.W - r.Y:0} teile={parts} knoten={HoleNodes[i]}\n");
        }

        if (sb == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(diagFile)!);
            File.AppendAllText(diagFile, sb.ToString());
        }
        catch (Exception)
        {
            diagFile = null;
        }
    }

    // ------------------------------------------------------------------ Zeichenbefehle teilen

    private static void Cut(ImDrawListPtr dl, int start)
    {
        ref var cmds = ref dl.CmdBuffer;
        var n = cmds.Size;
        if (n <= start) return;
        Tmp.Clear();
        var changed = false;
        for (var i = start; i < n; i++)
        {
            var cmd = cmds.Data[i];
            if (cmd.UserCallback != null)
            {
                Tmp.Add(cmd);
                continue;
            }

            if (cmd.ElemCount == 0)
            {
                changed = true; // leere Befehle fallen weg, am Ende kommt ein frischer dazu
                continue;
            }

            var clip = cmd.ClipRect;
            if (!Subtract(clip))
            {
                Tmp.Add(cmd);
                continue;
            }

            changed = true;
            foreach (var f in FragA)
            {
                var c = cmd;
                c.ClipRect = f;
                Tmp.Add(c);
            }
        }

        if (!changed) return;
        cmds.Resize(start + Tmp.Count);
        for (var i = 0; i < Tmp.Count; i++) cmds.Data[start + i] = Tmp[i];
        // Letzter Befehl muss wieder zum aktuellen Kopf (Beschnitt/Textur) passen, sonst hängen spätere Zeichnungen an
        dl.AddDrawCmd();
    }

    /// <summary>Zieht alle Löcher vom Beschnitt ab. Ergebnis in FragA; false = unverändert.</summary>
    private static bool Subtract(Vector4 clip)
    {
        var touched = false;
        FragA.Clear();
        FragA.Add(clip);
        foreach (var h in Active)
        {
            if (!Intersects(clip, h)) continue;
            touched = true;
            FragB.Clear();
            foreach (var a in FragA)
            {
                if (!Intersects(a, h))
                {
                    FragB.Add(a);
                    continue;
                }

                // oben, unten (volle Breite), links, rechts (Höhe des Lochs)
                if (h.Y > a.Y) FragB.Add(new Vector4(a.X, a.Y, a.Z, h.Y));
                if (h.W < a.W) FragB.Add(new Vector4(a.X, h.W, a.Z, a.W));
                var y1 = MathF.Max(a.Y, h.Y);
                var y2 = MathF.Min(a.W, h.W);
                if (h.X > a.X) FragB.Add(new Vector4(a.X, y1, h.X, y2));
                if (h.Z < a.Z) FragB.Add(new Vector4(h.Z, y1, a.Z, y2));
            }

            FragA.Clear();
            FragA.AddRange(FragB);
        }

        return touched;
    }

    /// <summary>Löcher, die dieses Fenster berühren und deren Spielfenster neuer vorn ist als das Fenster.</summary>
    private static void SelectHoles(Vector4 r, long ownFront)
    {
        Active.Clear();
        for (var h = 0; h < Holes.Count; h++)
            if (HoleStamps[h] > ownFront && Intersects(r, Holes[h]))
                Active.Add(Holes[h]);
    }

    private static bool Intersects(Vector4 a, Vector4 b) => a.X < b.Z && b.X < a.Z && a.Y < b.W && b.Y < a.W;

    private static bool Contains(Vector4 r, Vector2 p) => p.X >= r.X && p.X < r.Z && p.Y >= r.Y && p.Y < r.W;

    // ------------------------------------------------------------------ Einstellung (gemeinsame Datei)

    private static void Check()
    {
        var now = Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 1000;
        Reload();
    }

    private static void Reload()
    {
        try
        {
            if (file == null || !File.Exists(file)) return;
            var t = File.GetLastWriteTimeUtc(file);
            if (t == stamp) return;
            stamp = t;
            var d = JsonSerializer.Deserialize<PunchFile>(File.ReadAllText(file));
            if (d != null) data = d;
        }
        catch (Exception)
        {
            // alter Wert bleibt
        }
    }

    private static void Write()
    {
        try
        {
            if (file == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(data));
            stamp = File.GetLastWriteTimeUtc(file);
        }
        catch (Exception)
        {
            // nur für diese Sitzung
        }
    }
}
