using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using CursorType = FFXIVClientStructs.FFXIV.Component.GUI.AtkCursor.CursorType;
using DObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Immersify;

/// <summary>
/// Interaktions-Symbole für die Action Cam:
/// 1. Neben dem Fadenkreuz das Symbol, das der Mauszeiger gerade hätte (z. B. Sprechblase über einem NPC).
/// 2. Vorn am Namensschild ansprechbarer NPCs/Objekte das passende Symbol.
/// Die Symbole sind die Original-Mauszeiger des Spiels: Sie werden aus dem Windows-Cursor gelesen, sobald das Spiel ihn
/// einmal gesetzt hat, und im Plugin-Konfigordner zwischengespeichert. Bis dahin gibt es ein ähnliches Ersatzsymbol.
/// </summary>
public sealed unsafe class InteractionIcons : IDisposable
{
    private readonly ActionCamController cam;

    // Original-Cursorbilder je Cursor-Typ
    private readonly Dictionary<CursorType, IDalamudTextureWrap> textures = new();
    private readonly Dictionary<nint, CursorType> handleType = new();
    private CursorType lastType = CursorType.Arrow;
    // Cursorbilder, die nur der normale Pfeil sind (Windows-Pfeil oder Spiel-Pfeil): nie als Symbol übernehmen
    private readonly HashSet<nint> arrowHandles = new();
    // Bilder der Windows-Standardzeiger (Pfeil, Verschieben, Textcursor …): sind nie ein Spielsymbol
    private readonly List<byte[]> systemCursors = new();
    private readonly HashSet<nint> systemHandles = new();
    private int sameTypeFrames;

    // Gelernte Zuordnung Objektart -> Cursor-Typ (wenn das Spiel beim Überfahren etwas anderes zeigt als unsere Vorgabe)
    private readonly Dictionary<DObjectKind, CursorType> learned = new();

    public InteractionIcons(ActionCamController cam)
    {
        this.cam = cam;
        ReadSystemCursors();
        LoadCache();
        Plugin.PluginInterface.UiBuilder.Draw += Draw;
        Plugin.NamePlateGui.OnNamePlateUpdate += OnNamePlateUpdate;
        Plugin.AddonLifecycle.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, "NamePlate", OnNamePlatePreDraw);
        // Auch direkt nach dem Update des Spiels anwenden: dort setzt das Spiel die Symbollage zurück und berechnet die Bildschirmlage
        Plugin.AddonLifecycle.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PostUpdate, "NamePlate", OnNamePlatePreDraw);
        Plugin.AddonLifecycle.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PostRequestedUpdate, "NamePlate", OnNamePlatePreDraw);
    }

    public void Dispose()
    {
        Plugin.PluginInterface.UiBuilder.Draw -= Draw;
        Plugin.NamePlateGui.OnNamePlateUpdate -= OnNamePlateUpdate;
        Plugin.AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, "NamePlate", OnNamePlatePreDraw);
        Plugin.AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PostUpdate, "NamePlate", OnNamePlatePreDraw);
        Plugin.AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PostRequestedUpdate, "NamePlate", OnNamePlatePreDraw);
        embedActive = false;
        embedTargets.Clear();
        try { ApplyEmbed(); } catch { }
        try { DestroyExtras(); } catch { }
        Plugin.NamePlateGui.RequestRedraw();
        foreach (var t in textures.Values) t.Dispose();
        textures.Clear();
    }

    // ---------------------------------------------------------------- Zeichnen

    private void Draw()
    {
        try
        {
            // 1,5 s warten: Bis dahin sind die eingebetteten Symbole gesetzt (EmbedWanted erzwingt sie während der Aufnahme)
            // Automatische Aufnahme alle 4 s, solange Symbole eingebettet werden (logs\namediag_auto_N.txt, 8 rollierend)
            if (false && !snapshotRequested && embedActive && (DateTime.Now - lastAuto).TotalSeconds > 4)
            {
                lastAuto = DateTime.Now;
                snapshotRequested = true;
                snapshotAt = DateTime.Now.AddSeconds(-2);
                autoSnap = true;
            }
            if (snapshotRequested && (DateTime.Now - snapshotAt).TotalSeconds > 1.5)
            {
                snapshotRequested = false;
                snap = new System.Text.StringBuilder();
                var c0 = Plugin.Configuration;
                Snap($"Immersify {Plugin.PluginInterface.Manifest.AssemblyVersion}  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                Snap($"ActionCam running={cam.Running} pause='{cam.PauseReason}'  IconsEnabled={c0.InteractionIconsEnabled} NameIconsEnabled={c0.NameIconsEnabled} OnlyActionCam={c0.NameIconsOnlyActionCam} Mode={c0.NameIconsMode} MaxDist={c0.NameIconsMaxDistance} Talk={c0.NameIconsTalk} Interact={c0.NameIconsInteract} Attack={c0.NameIconsAttack} Original={c0.InteractionIconsOriginal}");
                Snap($"GameUiHidden={Plugin.GameGui.GameUiHidden} Cutscene={InCutscene()} Editor={SharedUi.Layout.LayoutHub.Active} HiddenInEditor={SharedUi.Layout.LayoutHub.IsHiddenInEditor("immersify.nameicons")} Viewport={ImGui.GetMainViewport().Pos} {ImGui.GetMainViewport().Size} Cached={textures.Count}");
                if (lastEmbedDiag.Length > 0) Snap("Eingebettete Symbole (letztes PreDraw):\n" + lastEmbedDiag.TrimEnd());
                foreach (var (di, dv) in drift) Snap($"   Abweichung Schild {di}: Text bewegt nach PreDraw max dx={dv.MaxDx:0.0} dy={dv.MaxDy:0.0}, TextW {dv.MinW}..{dv.MaxW}, linker Rand relativ {dv.MinRel:0.0}..{dv.MaxRel:0.0} ({dv.N} Bilder)");
                drift.Clear();
            }
            try
            {
                var npAddon = (AddonNamePlate*)RaptureAtkUnitManager.Instance()->GetAddonByName("NamePlate");
                if (npAddon != null && npAddon->NamePlateObjectArray != null)
                {
                    MeasureDrift(npAddon);
                    if (trace != null)
                        foreach (var idx in embedOrig.Keys)
                        {
                            var pl = &npAddon->NamePlateObjectArray[idx];
                            if (pl->NameIcon == null || pl->NameText == null) continue;
                            var ic = &pl->NameIcon->AtkResNode;
                            var tx = &pl->NameText->AtkResNode;
                            T("D", idx, "", $"iconScreen={ic->ScreenX:0.0},{ic->ScreenY:0.0} textScreen={tx->ScreenX:0.0},{tx->ScreenY:0.0} iconLocal={ic->X:0.0},{ic->Y:0.0} s={ic->ScaleX:0.000} {ic->Width}x{ic->Height} vis={ic->IsVisible()} textW={pl->TextW}");
                        }
                }
                predicted.Clear();
            }
            catch { }
            try { DrawAll(); }
            finally { FinishSnapshot(); }
        }
        catch (Exception e)
        {
            Plugin.Log.Verbose($"[Immersify] Interaktions-Symbole: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- Symbole IM Namensschild (Spiel-Symbolplatz)

    private bool embedActive;
    // Zähler für die Diagnose: wie oft das Spiel Namensschilder aktualisiert und wie viele Symbole wir gesetzt haben
    private int embedCalls, embedHandlers, embedSet;
    private string embedLast = "";
    private string embedKey = "";

    /// <summary>Sollen gerade Spiel-Symbole in die Namensschilder gesetzt werden?</summary>
    private bool EmbedWanted()
    {
        var cfg = Plugin.Configuration;
        return cfg.InteractionIconsEnabled && cfg.NameIconsEnabled && cfg.NameIconsEmbed
               && (cam.Running || !cfg.NameIconsOnlyActionCam || DateTime.Now < forceEmbedUntil)
               && !SharedUi.Layout.LayoutHub.IsHiddenInEditor("immersify.nameicons");
    }

    /// <summary>Jedes Bild prüfen, ob sich etwas geändert hat; dann die Namensschilder neu aufbauen lassen.</summary>
    private void UpdateEmbedState()
    {
        var cfg = Plugin.Configuration;
        embedActive = EmbedWanted();
        // Ziele werden in DrawNameIcons neu gesammelt; ohne Einbettung keine
        embedTargets.Clear();
        var hover = embedActive ? (Plugin.TargetManager.MouseOverTarget?.Address ?? 0) ^ (Plugin.TargetManager.SoftTarget?.Address ?? 0) : 0;
        var key = $"{embedActive}|{hover}|{CurrentWorldCursor()}|{cfg.NameIconsMode}|{cfg.NameIconsMaxDistance}|{cfg.NameIconsTalk}{cfg.NameIconsInteract}{cfg.NameIconsAttack}|{cfg.NameIconTalkId},{cfg.NameIconInteractId},{cfg.NameIconAttackId}";
        if (key == embedKey) return;
        embedKey = key;
        Plugin.NamePlateGui.RequestRedraw();
    }

    private void OnNamePlateUpdate(Dalamud.Game.Gui.NamePlate.INamePlateUpdateContext context,
        IReadOnlyList<Dalamud.Game.Gui.NamePlate.INamePlateUpdateHandler> handlers)
    {
        embedCalls++;
        embedHandlers = handlers.Count;
        // Welches Symbol zeigt das Spiel selbst vor dem Namen (z. B. Buchstabe A/B/C bei gleichnamigen Gegnern, Online-Status)?
        // Diese Objekte bekommen unser Symbol in einen EIGENEN Bildknoten daneben, der Spiel-Knoten bleibt unberührt.
        try
        {
            foreach (var h in handlers)
            {
                var obj = h.GameObject;
                if (obj == null || obj.Address == 0) continue;
                gameIcon[obj.Address] = (uint)Math.Max(0, h.NameIconId);
                // Spiel soll sein Symbol neu laden (wir hatten den Knoten belegt): einmal 0, im nächsten Update wieder sein Wert
                if (embedReset.Remove(obj.Address)) h.NameIconId = 0;
            }
        }
        catch (Exception e) { Plugin.Log.Verbose($"[Immersify] Namensschild-Symbole: {e.Message}"); }
        if (!embedActive) return;
        try
        {
            var set = 0;
            var last = new System.Text.StringBuilder();
            var cfg = Plugin.Configuration;
            var mouseOver = Plugin.TargetManager.MouseOverTarget?.Address ?? 0;
            var soft = Plugin.TargetManager.SoftTarget?.Address ?? 0;
            var hoverType = CurrentWorldCursor();
            var lp = Plugin.ObjectTable.LocalPlayer;
            foreach (var h in handlers)
            {
                var obj = h.GameObject;
                if (obj == null || obj.Address == 0) continue;
                var go = (GameObject*)obj.Address;
                var isHover = obj.Address == mouseOver || obj.Address == soft;
                if (cfg.NameIconsMode == 1 && !isHover) continue;
                if (!go->GetIsTargetable()) continue;
                var dist = lp == null ? 0f : Vector3.Distance(lp.Position, obj.Position);
                if (dist > cfg.NameIconsMaxDistance && !isHover) continue;
                var kind = (DObjectKind)go->ObjectKind;
                var type = isHover && hoverType != null ? hoverType : IconFor(kind, go);
                if (type == null) continue;
                var id = GameIconFor(type.Value);
                if (id == 0) continue;
                var before = h.NameIconId;
                // NameIconId setzen: das Spiel lädt die Textur dann selbst richtig (eigenes LoadIconTexture ergab ein schwarzes Kästchen);
                // Lage und Sichtbarkeit setzt ApplyEmbed
                // (Versuch 0.2.78: NameIconId NICHT setzen – das Spiel entlädt das Bild sonst bei NPCs)
                set++;
                if (last.Length < 300) last.Append($"{obj.Name.TextValue}: {before}->{h.NameIconId} ({h.NamePlateKind}); ");
            }
            embedSet = set;
            embedLast = last.ToString();
        }
        catch (Exception e)
        {
            Plugin.Log.Verbose($"[Immersify] Namensschild-Symbole: {e.Message}");
        }
    }

    // ---- Symbol direkt in den Bildknoten des Namensschilds setzen (das Spiel zeigt NameIconId bei NPCs nicht an)

    // Ziel je Spielobjekt; welches Namensschild dazugehört, wird erst in PreDraw bestimmt (das Spiel sortiert die Schilder jedes Bild neu)
    private readonly record struct EmbedTarget(nint GameObject, uint IconId, byte Alpha);
    private readonly List<EmbedTarget> embedTargets = new();
    // Geänderte Bildknoten: Original-Zustand zum Zurücksetzen
    private readonly Dictionary<int, (float X, float Y, float Sx, float Sy, bool Visible, byte Alpha, uint Icon /* Original-Farbe RGBA */, ushort W, ushort H, ushort PU, ushort PV, ushort PW, ushort PH)> embedOrig = new();
    private readonly Dictionary<int, uint> embedLoaded = new();
    public int EmbedShown { get; private set; }

    private Dalamud.Game.Addon.Lifecycle.AddonEvent embedPhase;
    private void OnNamePlatePreDraw(Dalamud.Game.Addon.Lifecycle.AddonEvent type, Dalamud.Game.Addon.Lifecycle.AddonArgTypes.AddonArgs args)
    {
        embedPhase = type;
        try { ApplyEmbed(); }
        catch (Exception e) { Plugin.Log.Verbose($"[Immersify] Namensschild-Symbol: {e.Message}"); }
    }

    // ---- Bild-für-Bild-Mitschnitt (logs\embedtrace_*.csv): startet 5 s nach dem Laden automatisch für 20 s, oder per /immersify trace
    private System.Text.StringBuilder? trace;
    private DateTime traceStart = DateTime.MaxValue, traceEnd = DateTime.MinValue; // nur per /immersify trace
    private int traceFrame;
    private readonly System.Diagnostics.Stopwatch traceClock = System.Diagnostics.Stopwatch.StartNew();
    public void StartTrace() { traceStart = DateTime.Now; traceEnd = DateTime.Now.AddSeconds(20); trace = null; Plugin.Chat.Print("[Immersify] Mitschnitt läuft 20 s …"); }
    private bool Tracing
    {
        get
        {
            var now = DateTime.Now;
            if (now < traceStart) return false;
            if (now <= traceEnd)
            {
                trace ??= new System.Text.StringBuilder("phase;frame;ms;plate;name;info\n");
                return true;
            }
            if (trace != null)
            {
                try
                {
                    var dir = DiagLog.LogDir();
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, $"embedtrace_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                    File.WriteAllText(file, trace.ToString());
                    Plugin.Chat.Print($"[Immersify] Mitschnitt gespeichert: {file}");
                }
                catch { }
                trace = null;
            }
            return false;
        }
    }
    private void T(string phase, int plate, string name, string info) => trace?.Append($"{phase};{traceFrame};{traceClock.ElapsedMilliseconds};{plate};{name};{info}\n");

    private void ApplyEmbed()
    {
        var tracing = Tracing;
        if (tracing && embedPhase == Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw) traceFrame++;
        var addon = (AddonNamePlate*)RaptureAtkUnitManager.Instance()->GetAddonByName("NamePlate");
        if (addon == null || addon->NamePlateObjectArray == null) { embedOrig.Clear(); embedLoaded.Clear(); extras.Clear(); return; }

        var wanted = new HashSet<int>();
        var wantedExtra = new HashSet<int>();
        var diag = new System.Text.StringBuilder();
        var diagFrame = snapshotRequested || (++embedFrame % 20) == 0;
        var cfg = Plugin.Configuration;
        var byObj = new Dictionary<nint, EmbedTarget>();
        foreach (var t in embedTargets) byObj[t.GameObject] = t;
        if (tracing) T("P0", -1, "", $"targets={embedTargets.Count} mouseOver={(Plugin.TargetManager.MouseOverTarget?.Name.TextValue ?? "-")} soft={(Plugin.TargetManager.SoftTarget?.Name.TextValue ?? "-")} target={(Plugin.TargetManager.Target?.Name.TextValue ?? "-")}");
        var ui3d = UIModule.Instance() == null ? null : UIModule.Instance()->GetUI3DModule();
        var count = ui3d == null ? 0 : Math.Min(ui3d->NamePlateObjectInfoCount, ui3d->NamePlateObjectInfoPointers.Length);
        for (var i = 0; i < count && byObj.Count > 0; i++)
        {
            var info = ui3d->NamePlateObjectInfoPointers[i].Value;
            if (info == null || info->GameObject == null) continue;
            if (!byObj.TryGetValue((nint)info->GameObject, out var t)) continue;
            var plateIdx = info->NamePlateIndex;
            if (plateIdx < 0 || plateIdx >= 50) continue;
            var plate = &addon->NamePlateObjectArray[plateIdx];
            var img = plate->NameIcon;
            if (img == null || plate->NameText == null) continue;
            if (PlateAlpha(plate) <= 0.02f) { if (tracing) T("S", plateIdx, info->GameObject->NameString, "PlateAlpha 0"); continue; }
            // iconIsOurs immer true: der Bildknoten ist hier unser Platz. Sonst wurde unser eigenes, noch sichtbares Symbol nach einem
            // kurzen Zurücksetzen (z. B. beim Zielen mit dem Fadenkreuz) als Spiel-Symbol gewertet und alles um eine Symbolbreite verschoben.
            if (!NameLeft(plate, true, out var left, out var midY, out var scale, chain: true, key: (nint)info->GameObject)) { if (tracing) T("S", plateIdx, info->GameObject->NameString, $"NameLeft false textW={plate->TextW}"); continue; }
            // Zeigt das Spiel hier selbst ein Symbol? Dann NICHT überschreiben, sondern eigenen Knoten links daneben setzen.
            var objAddr = (nint)info->GameObject;
            var gameId = gameIcon.TryGetValue(objAddr, out var gi) ? gi : 0u;
            if (gameId == t.IconId) gameId = 0;
            if (gameId == 0)
            {
                var curNow = TextureIcon(img, out _);
                var ours = embedLoaded.TryGetValue(plateIdx, out var lo) ? lo : 0u;
                // Spiel hat seine Textur in den Knoten geladen (über unsere) oder zeigt sichtbar ein fremdes Symbol
                if (curNow != 0 && curNow != t.IconId && curNow != ours && img->AtkResNode.IsVisible() && (ours != 0 || !embedOrig.ContainsKey(plateIdx)))
                {
                    gameId = curNow;
                    gameIcon[objAddr] = curNow;
                }
            }
            if (gameId != 0)
            {
                // Spiel-Symbol-Lage gilt erst, wenn unser alter Zustand zurückgesetzt ist (geschieht unten in diesem Durchlauf)
                if (!embedOrig.ContainsKey(plateIdx) && NameLeft(plate, false, out var gl, out var gmy, out var gsc, chain: true, key: objAddr))
                    ApplyExtra(addon, plate, plateIdx, t, gl, gmy, gsc, wantedExtra);
                if (tracing) T("G", plateIdx, info->GameObject->NameString, $"Spiel-Symbol {gameId} -> eigener Knoten");
                continue;
            }
            embedPlateObj[plateIdx] = objAddr;
            var node = &img->AtkResNode;
            var es = 30f * Math.Clamp(cfg.NameIconScale, 0.4f, 3f) * scale; // Spiel-Icons haben Rand, daher größer als 20
            // Auf ganze Pixel runden, sonst zittert das Symbol gegenüber dem (pixelgenau gezeichneten) Namen
            // Nicht runden: das Symbol soll sich exakt (auch subpixelgenau) mit dem Namen bewegen
            var targetX = left - cfg.NameIconGap - es + cfg.NameIconOffsetX;
            var targetY = midY - es / 2f + cfg.NameIconOffsetY;
                        var tPlate = plateIdx;
            wanted.Add(tPlate);
            var beforeX = node->X; var beforeY = node->Y; var beforeScr = node->ScreenX;
            if (!embedOrig.ContainsKey(tPlate))
            {
                var p0 = img->PartsList != null && img->PartsList->Parts != null && img->PartId < img->PartsList->PartCount ? &img->PartsList->Parts[img->PartId] : null;
                embedOrig[tPlate] = (node->X, node->Y, node->ScaleX, node->ScaleY, node->IsVisible() && !embedLoaded.ContainsKey(tPlate), node->Color.A, node->Color.RGBA,
                    node->Width, node->Height, p0 != null ? p0->U : (ushort)0, p0 != null ? p0->V : (ushort)0, p0 != null ? p0->Width : (ushort)32, p0 != null ? p0->Height : (ushort)32);
            }
            // Textur selbst laden (das Spiel lädt bei NPCs nichts und entlädt sogar, wenn NameIconId gesetzt ist).
            // Die Spiel-Icons sind 96×96 (hr), der Bildteil des Namensschilds zeigt aber nur 32×32 – daher das frühere
            // schwarze Kästchen (nur die linke obere Ecke). Teil und Knoten auf die volle Texturgröße setzen.
            var cur = TextureIcon(img, out var curVer);
            var pl0 = img->PartsList;
            AtkUldPart* part = pl0 != null && pl0->Parts != null && img->PartId < pl0->PartCount ? &pl0->Parts[img->PartId] : null;
            var texType = part != null && part->UldAsset != null ? (int)part->UldAsset->AtkTexture.TextureType : -1;
            if (!embedLoaded.TryGetValue(tPlate, out var loaded) || loaded != t.IconId || texType == 0)
            {
                img->LoadIconTexture(t.IconId, 0);
                embedLoaded[tPlate] = t.IconId;
                embedLoads++;
            }
            uint texW = 0, texH = 0;
            if (part != null && part->UldAsset != null) { texW = part->UldAsset->AtkTexture.GetTextureWidth(); texH = part->UldAsset->AtkTexture.GetTextureHeight(); }
            // Bildteil und Knoten JEDES Bild auf die volle Texturgröße setzen. Das Spiel setzt den Knoten zwischendurch auf
            // 32×32 zurück; vorher wechselten dadurch Darstellung und Abstand ständig.
            if (part != null && texW > 1)
            {
                part->U = 0; part->V = 0; part->Width = (ushort)texW; part->Height = (ushort)texH;
                node->Width = (ushort)texW; node->Height = (ushort)texH;
            }
            var w = node->Width > 0 ? node->Width : (ushort)32;
            var k = es / w;
            var text = &plate->NameText->AtkResNode;
            // Lage aus den AKTUELLEN lokalen Werten der Knotenkette berechnen (ScreenX/Y sind erst nach dem Zeichnen
            // aktuell, und der Elternknoten des Symbols ist anders skaliert als das ganze Namensschild).
            var tp = ChainTransform(text, out var ts);
            // Abstand zum Textknoten auf ganze Pixel runden (nicht die absolute Lage): so haben Symbol und Name denselben
            // Subpixel-Anteil und werden beim Zeichnen gleich gerastert – kein Gegeneinander-Zittern bei Kamerabewegung.
            targetX = tp.X + MathF.Round(targetX - tp.X);
            targetY = tp.Y + MathF.Round(targetY - tp.Y);
            es = MathF.Round(es);
            k = es / w;
            predicted[tPlate] = (tp.X, tp.Y, plate->TextW, left);
            ChainTransform(node->ParentNode, out var ps, out var parentPos);
            if (ps <= 0.0001f) ps = 1f;
            var ns = k / ps;
            node->SetScale(ns, ns);
            node->SetPositionFloat((targetX - parentPos.X) / ps - node->OriginX * (1f - ns), (targetY - parentPos.Y) / ps - node->OriginY * (1f - ns));
            if (tracing)
                T(embedPhase == Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw ? "P" : embedPhase == Dalamud.Game.Addon.Lifecycle.AddonEvent.PostUpdate ? "U" : "Q", tPlate, info->GameObject->NameString, $"before={beforeX:0.0},{beforeY:0.0} beforeScreenX={beforeScr:0.0} textW={plate->TextW} textLocal={text->X:0.0},{text->Y:0.0} textW/H={text->Width}x{text->Height} textScale={text->ScaleX:0.000} tp={tp.X:0.0},{tp.Y:0.0} left={left:0.0} midY={midY:0.0} target={targetX:0.0},{targetY:0.0} es={es:0.0} setIcon={node->X:0.0},{node->Y:0.0} s={node->ScaleX:0.000} {node->Width}x{node->Height} vis={node->IsVisible()} orig={embedOrig.ContainsKey(tPlate)} parent={parentPos.X:0.0},{parentPos.Y:0.0} ps={ps:0.000} sameParent={text->ParentNode == node->ParentNode} text='{plate->NameText->NodeText.ToString().Replace('\n','|').Replace('\r','|')}'");
            // Farbe weiß (sonst färbt eine schwarze Grundfarbe das Bild schwarz), Deckkraft aus den Einstellungen
            node->Color.R = 255; node->Color.G = 255; node->Color.B = 255;
            node->Color.A = t.Alpha;
            node->MultiplyRed = node->MultiplyGreen = node->MultiplyBlue = 100;
            node->AddRed = node->AddGreen = node->AddBlue = 0;
            // Erst zeigen, wenn die Symboltextur geladen ist (vorher zeichnet der Knoten ein schwarzes Kästchen)
            var ready = texW > 1 && cur == t.IconId;
            if (node->IsVisible() != ready) node->ToggleVisibility(ready);
            if (diagFrame)
                diag.AppendLine($"   PreDraw Schild {tPlate} ({info->GameObject->NameString}): Ziel {targetX:0.0},{targetY:0.0} Größe {es:0.0} Icon {t.IconId} geladen={img->PartsList != null} origin={text->OriginX:0},{text->OriginY:0}/{node->OriginX:0},{node->OriginY:0} text={tp.X:0.0},{tp.Y:0.0} (Skala {ts:0.000}, ScreenX {text->ScreenX:0.0},{text->ScreenY:0.0}) Eltern={parentPos.X:0.0},{parentPos.Y:0.0} Skala {ps:0.000} gleicherEltern={text->ParentNode == node->ParentNode} -> lokal {node->X:0.0},{node->Y:0.0} scale {node->ScaleX:0.000} bereit={ready} vis={node->IsVisible()} flags={(int)node->NodeFlags:X} parentVis={(node->ParentNode != null && node->ParentNode->IsVisible())} prio={node->Priority} Ladungen {embedLoads} loadState {(part != null && part->UldAsset != null ? part->UldAsset->AtkTexture.GetLoadState() : -9)} TexIcon {cur} v{curVer} tex {texW}x{texH} type {(part != null && part->UldAsset != null ? (int)part->UldAsset->AtkTexture.TextureType : -1)} part {(part != null ? $"{part->U},{part->V} {part->Width}x{part->Height}" : "-")} node {node->Width}x{node->Height} texReady={TextureReady(img)} wait={(embedWait.TryGetValue(tPlate, out var dw) ? dw : 0)} Farbe {node->Color.RGBA:X8} Mul {node->MultiplyRed},{node->MultiplyGreen},{node->MultiplyBlue}");
        }

        if (tracing) foreach (var idx in embedOrig.Keys) if (!wanted.Contains(idx)) T("R", idx, "", "zurückgesetzt");
        // Nicht mehr gewünschte Knoten zurücksetzen
        if (embedOrig.Count > wanted.Count)
            foreach (var idx in new List<int>(embedOrig.Keys))
            {
                if (wanted.Contains(idx)) continue;
                var o = embedOrig[idx];
                embedOrig.Remove(idx);
                var prevObj = embedPlateObj.TryGetValue(idx, out var po) ? po : 0;
                embedPlateObj.Remove(idx);
                var gameHas = prevObj != 0 && gameIcon.TryGetValue(prevObj, out var pg) && pg != 0;
                var restoreImg = addon->NamePlateObjectArray[idx].NameIcon;
                if (gameHas && restoreImg != null && embedLoaded.TryGetValue(idx, out var li) && TextureIcon(restoreImg, out _) == li)
                {
                    // Unsere Textur liegt noch im Knoten: das Spiel lädt seine nur neu, wenn sich die Symbol-ID ändert
                    embedReset.Add(prevObj);
                    needRedraw = true;
                }
                if (o.Visible || gameHas) embedLoaded.Remove(idx);
                embedWait.Remove(idx); // zeigte vorher ein Spiel-Symbol: beim nächsten Mal neu laden
                var img = addon->NamePlateObjectArray[idx].NameIcon;
                if (img == null) continue;
                var node = &img->AtkResNode;
                node->SetScale(o.Sx, o.Sy);
                node->SetPositionFloat(o.X, o.Y);
                node->Color.RGBA = o.Icon;
                node->Width = o.W; node->Height = o.H;
                if (img->PartsList != null && img->PartsList->Parts != null && img->PartId < img->PartsList->PartCount)
                {
                    var p1 = &img->PartsList->Parts[img->PartId];
                    p1->U = o.PU; p1->V = o.PV; p1->Width = o.PW; p1->Height = o.PH;
                }
                var vis = o.Visible || gameHas;
                if (node->IsVisible() != vis) node->ToggleVisibility(vis);
            }
        // Eigene Zusatzknoten, die gerade nicht gebraucht werden, ausblenden (sie bleiben angelegt)
        foreach (var (idx, ex) in extras)
            if (!wantedExtra.Contains(idx) && ex.Node->AtkResNode.IsVisible()) ex.Node->AtkResNode.ToggleVisibility(false);
        if (needRedraw) { needRedraw = false; Plugin.NamePlateGui.RequestRedraw(); }
        EmbedShown = wanted.Count + wantedExtra.Count;
        if (diagFrame) lastEmbedDiag = diag.ToString();
    }

    private string lastEmbedDiag = "";
    private int embedFrame;
    private int embedVariant = -1;
    private int embedLoads;
    // Diagnose Abstand: in PreDraw vorhergesagte Textlage vs. tatsächliche ScreenX nach dem Zeichnen
    private readonly Dictionary<int, (float X, float Y, short TextW, float Left)> predicted = new();
    private readonly Dictionary<int, (float MaxDx, float MaxDy, short MinW, short MaxW, float MinRel, float MaxRel, int N)> drift = new();
    private void MeasureDrift(AddonNamePlate* addon)
    {
        foreach (var (idx, p) in predicted)
        {
            var t = addon->NamePlateObjectArray[idx].NameText;
            if (t == null) continue;
            var dx = MathF.Abs(t->AtkResNode.ScreenX - p.X);
            var dy = MathF.Abs(t->AtkResNode.ScreenY - p.Y);
            var rel = p.Left - p.X; // linker Rand relativ zum Textknoten
            (float MaxDx, float MaxDy, short MinW, short MaxW, float MinRel, float MaxRel, int N) d = drift.TryGetValue(idx, out var o) ? o : (0f, 0f, short.MaxValue, short.MinValue, float.MaxValue, float.MinValue, 0);
            drift[idx] = (MathF.Max(d.MaxDx, dx), MathF.Max(d.MaxDy, dy), Math.Min(d.MinW, p.TextW), Math.Max(d.MaxW, p.TextW), MathF.Min(d.MinRel, rel), MathF.Max(d.MaxRel, rel), d.N + 1);
        }
    }

    private readonly Dictionary<int, int> embedWait = new();
    // Symbol-ID, die das Spiel selbst je Objekt vor den Namen setzt (aus OnNamePlateUpdate; 0 = keins)
    private readonly Dictionary<nint, uint> gameIcon = new();
    // Welchem Objekt gehörte ein von uns belegter Spiel-Bildknoten (fürs Zurücksetzen)
    private readonly Dictionary<int, nint> embedPlateObj = new();
    private bool needRedraw;

    // ---- Eigener Bildknoten je Namensschild (für Objekte, bei denen das Spiel selbst ein Symbol zeigt)
    // Hat eigene Teileliste und Textur: die Texturen des Spiels werden nie angefasst.
    private struct ExtraNode
    {
        public AtkImageNode* Node;
        public AtkUldPartsList* Parts;
        public AtkUldPart* Part;
        public AtkUldAsset* Asset;
        public AtkComponentBase* Component;
        public uint Loaded;
    }
    private readonly Dictionary<int, ExtraNode> extras = new();
    private const uint ExtraNodeIdBase = 0x494D0000; // "IM" + Schildindex

    private static bool InSiblings(AtkResNode* anchor, AtkResNode* node)
    {
        if (anchor == null || node == null) return false;
        var n = 0;
        for (var c = anchor; c != null && n < 64; c = c->PrevSiblingNode, n++) if (c == node) return true;
        n = 0;
        for (var c = anchor; c != null && n < 64; c = c->NextSiblingNode, n++) if (c == node) return true;
        return false;
    }

    /// <summary>Zusatzknoten für dieses Schild holen (prüft, dass er noch im Baum hängt) oder anlegen.</summary>
    private bool GetExtra(AddonNamePlate.NamePlateObject* plate, int idx, out ExtraNode ex)
    {
        ex = default;
        var img = plate->NameIcon;
        if (img == null || plate->RootComponentNode == null || plate->RootComponentNode->Component == null) return false;
        var comp = plate->RootComponentNode->Component;
        if (extras.TryGetValue(idx, out ex))
        {
            if (ex.Component == comp && InSiblings(&img->AtkResNode, &ex.Node->AtkResNode)) return true;
            // Namensschild wurde vom Spiel neu aufgebaut: alten Knoten vergessen (gehört jetzt dem Spiel bzw. ist weg)
            extras.Remove(idx);
            ex = default;
        }
        if (extraFailed) return false;
        try
        {
            var space = FFXIVClientStructs.FFXIV.Client.System.Memory.IMemorySpace.GetUISpace();
            var node = space->Create<AtkImageNode>();
            if (node == null) { extraFailed = true; return false; }
            var asset = (AtkUldAsset*)space->Malloc((ulong)sizeof(AtkUldAsset), 8);
            var part = (AtkUldPart*)space->Malloc((ulong)sizeof(AtkUldPart), 8);
            var parts = (AtkUldPartsList*)space->Malloc((ulong)sizeof(AtkUldPartsList), 8);
            NativeMemory.Clear(asset, (nuint)sizeof(AtkUldAsset));
            NativeMemory.Clear(part, (nuint)sizeof(AtkUldPart));
            NativeMemory.Clear(parts, (nuint)sizeof(AtkUldPartsList));
            asset->Id = 1;
            asset->AtkTexture.Ctor();
            part->UldAsset = asset;
            part->Width = part->Height = 32;
            parts->Id = 1;
            parts->PartCount = 1;
            parts->Parts = part;
            node->PartsList = parts;
            node->PartId = 0;
            node->WrapMode = img->WrapMode;
            node->Flags = img->Flags;
            var r = &node->AtkResNode;
            var src = &img->AtkResNode;
            r->Type = NodeType.Image;
            r->NodeId = ExtraNodeIdBase + (uint)idx;
            r->NodeFlags = src->NodeFlags;
            r->DrawFlags = src->DrawFlags;
            r->Priority = src->Priority;
            r->Width = r->Height = 32;
            r->SetScale(1f, 1f);
            r->Color.R = r->Color.G = r->Color.B = r->Color.A = 255;
            r->MultiplyRed = r->MultiplyGreen = r->MultiplyBlue = 100;
            r->ToggleVisibility(false);
            // Direkt neben den Spiel-Symbolknoten in dieselbe Elternliste hängen
            var parent = src->ParentNode;
            r->ParentNode = parent;
            if (parent != null && parent->ChildNode == src && src->NextSiblingNode == null)
            {
                // Liste läuft von ChildNode über PrevSiblingNode: dahinter einfügen
                r->NextSiblingNode = src;
                r->PrevSiblingNode = src->PrevSiblingNode;
                if (src->PrevSiblingNode != null) src->PrevSiblingNode->NextSiblingNode = r;
                src->PrevSiblingNode = r;
            }
            else
            {
                r->PrevSiblingNode = src;
                r->NextSiblingNode = src->NextSiblingNode;
                if (src->NextSiblingNode != null) src->NextSiblingNode->PrevSiblingNode = r;
                src->NextSiblingNode = r;
            }
            if (parent != null) parent->ChildCount++;
            var m = &comp->UldManager;
            if (m->NodeListCount + 1 > m->NodeListSize) m->ExpandNodeListSize((ushort)(m->NodeListCount + 4));
            m->UpdateDrawNodeList();
            ex = new ExtraNode { Node = node, Parts = parts, Part = part, Asset = asset, Component = comp };
            extras[idx] = ex;
            return true;
        }
        catch (Exception e)
        {
            extraFailed = true;
            Plugin.Log.Warning($"[Immersify] Zusatz-Symbolknoten nicht angelegt: {e.Message}");
            return false;
        }
    }
    private bool extraFailed;

    /// <summary>Unser Symbol im eigenen Knoten links vom Spiel-Symbol (left = linker Rand inkl. Spiel-Symbol).</summary>
    private void ApplyExtra(AddonNamePlate* addon, AddonNamePlate.NamePlateObject* plate, int idx, EmbedTarget t, float left, float midY, float scale, HashSet<int> wantedExtra)
    {
        if (!GetExtra(plate, idx, out var ex)) return;
        var cfg = Plugin.Configuration;
        var r = &ex.Node->AtkResNode;
        if (ex.Loaded != t.IconId)
        {
            if (ex.Loaded != 0) ex.Asset->AtkTexture.ReleaseTexture();
            ex.Asset->AtkTexture.LoadIconTexture(t.IconId, 0);
            ex.Loaded = t.IconId;
            extras[idx] = ex;
        }
        var texW = ex.Asset->AtkTexture.GetTextureWidth();
        var texH = ex.Asset->AtkTexture.GetTextureHeight();
        if (texW <= 1 || texH <= 1) { if (r->IsVisible()) r->ToggleVisibility(false); return; }
        ex.Part->U = 0; ex.Part->V = 0; ex.Part->Width = (ushort)texW; ex.Part->Height = (ushort)texH;
        r->Width = (ushort)texW; r->Height = (ushort)texH;
        var es = MathF.Round(30f * Math.Clamp(cfg.NameIconScale, 0.4f, 3f) * scale);
        var targetX = left - cfg.NameIconGap - es + cfg.NameIconOffsetX;
        var targetY = midY - es / 2f + cfg.NameIconOffsetY;
        var tp = ChainTransform(&plate->NameText->AtkResNode, out _);
        targetX = tp.X + MathF.Round(targetX - tp.X);
        targetY = tp.Y + MathF.Round(targetY - tp.Y);
        ChainTransform(r->ParentNode, out var ps, out var parentPos);
        if (ps <= 0.0001f) ps = 1f;
        var ns = es / texW / ps;
        r->SetScale(ns, ns);
        r->SetPositionFloat((targetX - parentPos.X) / ps - r->OriginX * (1f - ns), (targetY - parentPos.Y) / ps - r->OriginY * (1f - ns));
        r->Color.R = r->Color.G = r->Color.B = 255;
        r->Color.A = t.Alpha;
        if (!r->IsVisible()) r->ToggleVisibility(true);
        wantedExtra.Add(idx);
    }

    /// <summary>Zusatzknoten aus dem Baum lösen und freigeben (beim Entladen).</summary>
    private void DestroyExtras()
    {
        var addon = (AddonNamePlate*)RaptureAtkUnitManager.Instance()->GetAddonByName("NamePlate");
        foreach (var (idx, ex) in extras)
        {
            try
            {
                if (addon == null || addon->NamePlateObjectArray == null) continue;
                var plate = &addon->NamePlateObjectArray[idx];
                if (plate->NameIcon == null || plate->RootComponentNode == null || plate->RootComponentNode->Component != ex.Component) continue;
                var r = &ex.Node->AtkResNode;
                if (!InSiblings(&plate->NameIcon->AtkResNode, r)) continue; // gehört nicht mehr uns: nicht anfassen
                r->ToggleVisibility(false);
                if (r->PrevSiblingNode != null) r->PrevSiblingNode->NextSiblingNode = r->NextSiblingNode;
                if (r->NextSiblingNode != null) r->NextSiblingNode->PrevSiblingNode = r->PrevSiblingNode;
                var parent = r->ParentNode;
                if (parent != null)
                {
                    if (parent->ChildNode == r) parent->ChildNode = r->PrevSiblingNode != null ? r->PrevSiblingNode : r->NextSiblingNode;
                    if (parent->ChildCount > 0) parent->ChildCount--;
                }
                r->ParentNode = r->PrevSiblingNode = r->NextSiblingNode = null;
                ex.Component->UldManager.UpdateDrawNodeList();
                if (ex.Loaded != 0) ex.Asset->AtkTexture.ReleaseTexture();
                ex.Node->PartsList = null;
                r->Destroy(true);
                FFXIVClientStructs.FFXIV.Client.System.Memory.IMemorySpace.Free(ex.Parts, (ulong)sizeof(AtkUldPartsList));
                FFXIVClientStructs.FFXIV.Client.System.Memory.IMemorySpace.Free(ex.Part, (ulong)sizeof(AtkUldPart));
                FFXIVClientStructs.FFXIV.Client.System.Memory.IMemorySpace.Free(ex.Asset, (ulong)sizeof(AtkUldAsset));
            }
            catch (Exception e) { Plugin.Log.Verbose($"[Immersify] Zusatzknoten {idx}: {e.Message}"); }
        }
        extras.Clear();
    }
    private readonly HashSet<nint> embedReset = new();

    private static uint TextureIcon(AtkImageNode* img, out int version)
    {
        version = -1;
        var pl = img->PartsList;
        if (pl == null || pl->Parts == null || img->PartId >= pl->PartCount) return 0;
        var asset = pl->Parts[img->PartId].UldAsset;
        if (asset == null || asset->AtkTexture.Resource == null) return 0;
        version = asset->AtkTexture.Resource->Version;
        return asset->AtkTexture.Resource->IconId;
    }

    private static bool TextureReady(AtkImageNode* img)
    {
        var pl = img->PartsList;
        if (pl == null || pl->Parts == null || img->PartId >= pl->PartCount) return false;
        var asset = pl->Parts[img->PartId].UldAsset;
        return asset != null && asset->AtkTexture.IsTextureReady();
    }

    /// <summary>Bildschirmlage und Gesamtskalierung eines Knotens aus den lokalen Werten der Elternkette (ohne Drehung).</summary>
    private static Vector2 ChainTransform(AtkResNode* n, out float scale)
    {
        ChainTransform(n, out scale, out var pos, includeSelf: true);
        return pos;
    }

    private static void ChainTransform(AtkResNode* n, out float scale, out Vector2 pos, bool includeSelf = true)
    {
        // includeSelf=true: Lage DES Knotens und Skalierung einschließlich seiner eigenen (für Eltern = Bezugsraum der Kinder)
        var chain = new List<nint>();
        for (var c = n; c != null && chain.Count < 32; c = c->ParentNode) chain.Add((nint)c);
        scale = 1f;
        pos = Vector2.Zero;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var c = (AtkResNode*)chain[i];
            // Skalierung wirkt um den Ursprung (OriginX/Y): linke obere Ecke verschiebt sich um Origin·(1−Skala)
            var sx = c->ScaleX;
            var sy = c->ScaleY;
            pos = new Vector2(pos.X + (c->X + c->OriginX * (1f - sx)) * scale, pos.Y + (c->Y + c->OriginY * (1f - sy)) * scale);
            if (i > 0 || includeSelf) scale *= sx;
        }
    }

    private static uint GameIconFor(CursorType t)
    {
        var cfg = Plugin.Configuration;
        return t switch
        {
            CursorType.ChatPointer or CursorType.ChatBubble => cfg.NameIconTalkId,
            CursorType.Interact or CursorType.Hand => cfg.NameIconInteractId,
            CursorType.Attack => cfg.NameIconAttackId,
            _ => 0,
        };
    }

    private void DrawAll()
    {
        UpdateEmbedState();
        {
            CaptureCursor();
            var cfg = Plugin.Configuration;
            var editing = SharedUi.Layout.LayoutHub.Active;
            if (!cfg.InteractionIconsEnabled && !editing) { Snap("Interaktions-Symbole aus"); return; }
            if (Plugin.GameGui.GameUiHidden || InCutscene()) { Snap("UI verborgen / Zwischensequenz"); return; }

            // Im Layout-Editor per Augensymbol ausgeblendete Elemente nicht zeichnen
            var hideNames = SharedUi.Layout.LayoutHub.IsHiddenInEditor("immersify.nameicons");
            var hideHover = SharedUi.Layout.LayoutHub.IsHiddenInEditor("immersify.hovericon");
            if (cfg.NameIconsEnabled && !hideNames && (cam.Running || !cfg.NameIconsOnlyActionCam))
            {
                // Eingebettet zeichnet das Spiel selbst; ausgewertet wird trotzdem (für Diagnose und Zähler)
                dryRun = cfg.NameIconsEmbed;
                if (cfg.NameIconsEmbed) Snap($"Modus: im Namensschild (Spiel-Symbol), aktiv={embedActive}, Updates={embedCalls}, Schilder={embedHandlers}, gesetzt={embedSet}: {embedLast}");
                try { DrawNameIcons(); }
                catch (Exception e) { NameDiag = "Fehler: " + e.Message; Snap("FEHLER: " + e); }
                finally { dryRun = false; }
            }
            else
            {
                NameDiag = "nicht aktiv (Action Cam aus oder Symbole an Namen aus)";
                if (snap != null && cfg.NameIconsEnabled)
                {
                    // Für die Diagnose trotzdem auswerten, nur ohne zu zeichnen
                    Snap(NameDiag + " – Auswertung ohne Zeichnen:");
                    if (cfg.NameIconsEmbed) Snap($"Einbettung: aktiv={embedActive}, Updates={embedCalls}, Schilder={embedHandlers}, gesetzt={embedSet}: {embedLast}");
                    dryRun = true;
                    try { DrawNameIcons(); }
                    catch (Exception e) { Snap("FEHLER: " + e); }
                    finally { dryRun = false; }
                }
            }
            if (cfg.NameIconsEnabled && !hideNames && editing) DrawNamePreview();
            if (cfg.HoverIconEnabled && !hideHover && (cam.Running || editing)) DrawHoverIcon(editing && !cam.Running);
        }
    }

    private static bool InCutscene()
    {
        var c = Plugin.Condition;
        return c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78]
               || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51];
    }

    /// <summary>Symbol, das der Mauszeiger gerade hätte, oder null (normaler Pfeil, UI-Zeiger …).</summary>
    /// <summary>Aktueller Cursor-Typ des Spiels und ob dafür ein Original-Bild vorliegt (Diagnose).</summary>
    public string HoverDiag
    {
        get
        {
            var stage = AtkStage.Instance();
            if (stage == null) return "–";
            var t = stage->AtkCursor.Type;
            return $"{t}" + (IsWorldType(t) ? (textures.ContainsKey(t) ? " (Originalbild)" : " (Ersatzsymbol)") : "");
        }
    }

    private static CursorType? CurrentWorldCursor()
    {
        var stage = AtkStage.Instance();
        if (stage == null) return null;
        var t = stage->AtkCursor.Type;
        return IsWorldType(t) ? t : null;
    }

    private static bool IsWorldType(CursorType t) => t is CursorType.ChatPointer or CursorType.ChatBubble or CursorType.Interact
        or CursorType.Attack or CursorType.Search or CursorType.Hand or CursorType.Boot or CursorType.NoAccess;

    // ---- 1. Symbol am Fadenkreuz

    private static float HoverSize => 32f * Math.Clamp(Plugin.Configuration.HoverIconScale, 0.4f, 3f);

    private static Vector2 HoverCenter()
    {
        var cfg = Plugin.Configuration;
        return ImGui.GetMainViewport().GetCenter()
               + new Vector2(cfg.CrosshairOffsetX, cfg.CrosshairOffsetY)
               + new Vector2(cfg.HoverIconOffsetX, cfg.HoverIconOffsetY);
    }

    /// <summary>Bildschirmrechteck des Symbols am Fadenkreuz (Layout-Editor).</summary>
    public static (Vector2 Pos, Vector2 Size) HoverRect()
    {
        var s = HoverSize;
        return (HoverCenter() - new Vector2(s / 2f), new Vector2(s));
    }

    /// <summary>Symbol verschieben (Layout-Editor); gespeichert wird der Abstand zum Fadenkreuz.</summary>
    public static void HoverMove(Vector2 pos, bool final)
    {
        var cfg = Plugin.Configuration;
        var center = pos + new Vector2(HoverSize / 2f);
        var cross = ImGui.GetMainViewport().GetCenter() + new Vector2(cfg.CrosshairOffsetX, cfg.CrosshairOffsetY);
        cfg.HoverIconOffsetX = MathF.Round(center.X - cross.X);
        cfg.HoverIconOffsetY = MathF.Round(center.Y - cross.Y);
        if (final) cfg.Save();
    }

    private void DrawHoverIcon(bool preview)
    {
        var type = CurrentWorldCursor();
        if (type == null)
        {
            if (!preview) return;
            type = CursorType.ChatPointer; // Beispiel im Layout-Editor
        }

        var s = HoverSize;
        var hc = HoverCenter();
        if (Util.GameWindowCovers(hc - new Vector2(s / 2f), hc + new Vector2(s / 2f))) return;
        DrawIcon(Util.HudDrawList(), type.Value, hc, s, Plugin.Configuration.HoverIconOpacity);
    }

    // ---- 2. Symbole am Namensschild

    // Diagnose für die Einstellungsseite: was beim letzten Bild mit den Namensschildern passiert ist
    public string NameDiag { get; private set; } = "–";

    // Einmal-Aufnahme für die Fehlersuche: schreibt beim nächsten Bild alle Namensschild-Daten in logs\namediag_*.txt
    private bool snapshotRequested;
    private System.Text.StringBuilder? snap;
    public string? LastSnapshotFile { get; private set; }
    private DateTime snapshotAt;
    private bool dryRun;
    // Der Chat-Befehl pausiert die Action Cam (Texteingabe). Deshalb warten, bis sie wieder läuft (höchstens 5 s).
    private DateTime forceEmbedUntil;
    public void RequestNameSnapshot() { snapshotRequested = true; snapshotAt = DateTime.Now; forceEmbedUntil = DateTime.Now.AddSeconds(3); }

    private void Snap(string line) => snap?.AppendLine(line);
    private DateTime lastAuto;
    private bool autoSnap;
    private int autoN;

    private void FinishSnapshot()
    {
        if (snap == null) return;
        try
        {
            var dir = DiagLog.LogDir();
            Directory.CreateDirectory(dir);
            if (autoSnap)
            {
                autoSnap = false;
                File.WriteAllText(Path.Combine(dir, $"namediag_auto_{autoN++ % 8}.txt"), snap.ToString());
                snap = null;
                return;
            }
            var file = Path.Combine(dir, $"namediag_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            File.WriteAllText(file, snap.ToString());
            LastSnapshotFile = file;
            Plugin.Chat.Print($"[Immersify] Namensschild-Diagnose gespeichert: {file}");
        }
        catch (Exception e)
        {
            Plugin.Chat.PrintError($"[Immersify] Diagnose nicht gespeichert: {e.Message}");
        }
        snap = null;
    }

    private void DrawNameIcons()
    {
        var cfg = Plugin.Configuration;
        var ui3d = UIModule.Instance() == null ? null : UIModule.Instance()->GetUI3DModule();
        if (ui3d == null) { NameDiag = "UI3DModule fehlt"; Snap(NameDiag); return; }
        var addon = (AddonNamePlate*)RaptureAtkUnitManager.Instance()->GetAddonByName("NamePlate");
        if (addon == null || addon->NamePlateObjectArray == null) { NameDiag = "NamePlate-Addon fehlt"; Snap(NameDiag); return; }
        Snap($"NamePlate addon visible={addon->AtkUnitBase.IsVisible} pos={addon->AtkUnitBase.X},{addon->AtkUnitBase.Y} scale={addon->AtkUnitBase.Scale}  InfoCount={ui3d->NamePlateObjectInfoCount}");
        int nInfo = 0, nTarget = 0, nDist = 0, nKind = 0, nIdx = 0, nNoText = 0, nPos = 0, nDrawn = 0;

        var mouseOver = Plugin.TargetManager.MouseOverTarget?.Address ?? 0;
        var soft = Plugin.TargetManager.SoftTarget?.Address ?? 0;
        var hoverType = CurrentWorldCursor();
        var dl = ImGui.GetBackgroundDrawList();
        var size = 22f * Math.Clamp(cfg.NameIconScale, 0.4f, 3f);

        var count = Math.Min(ui3d->NamePlateObjectInfoCount, ui3d->NamePlateObjectInfoPointers.Length);
        for (var i = 0; i < count; i++)
        {
            var info = ui3d->NamePlateObjectInfoPointers[i].Value;
            if (info == null || info->GameObject == null) continue;
            var go = info->GameObject;
            nInfo++;
            var addr = (nint)go;
            var isHover = addr == mouseOver || addr == soft;
            if (snap != null)
            {
                var nm = go->NameString;
                var w2s = Plugin.GameGui.WorldToScreen(new Vector3(go->Position.X, go->Position.Y + go->Height, go->Position.Z), out var sp);
                Snap($"#{i} '{nm}' kind={(DObjectKind)go->ObjectKind} sub={go->SubKind} targetable={go->GetIsTargetable()} plateIdx={info->NamePlateIndex} hover={isHover} head={(w2s ? sp.ToString() : "offscreen")}");
            }

            if (cfg.NameIconsMode == 1 && !isHover) continue;            // nur unter dem Fadenkreuz
            if (!go->GetIsTargetable()) { nTarget++; Snap("   -> nicht anvisierbar"); continue; }
            var lp = Plugin.ObjectTable.LocalPlayer;
            var dist = lp == null ? 0f : Vector3.Distance(lp.Position, go->Position);
            if (dist > cfg.NameIconsMaxDistance && !isHover) { nDist++; Snap($"   -> zu weit ({dist:0.0})"); continue; }

            var kind = (DObjectKind)go->ObjectKind;
            CursorType? type = isHover && hoverType != null ? hoverType : IconFor(kind, go);
            if (type == null) { nKind++; Snap("   -> kein Symbol für diese Art"); continue; }
            if (isHover && hoverType != null) Learn(kind, hoverType.Value);

            var idx = info->NamePlateIndex;
            if (idx >= 50) { nIdx++; Snap("   -> Index ungültig"); continue; }
            var plate = &addon->NamePlateObjectArray[idx];
            if (plate->NameText == null) { nNoText++; Snap("   -> NameText null"); continue; }
            // Nur zeichnen, wenn das Spiel den Namen selbst zeigt (verdeckte Namen hinter Wänden blendet es aus)
            var plateAlpha = PlateAlpha(plate);
            if (plateAlpha <= 0.02f) { nPos++; Snap($"   -> Namensschild ausgeblendet (sichtbar={plate->IsVisible}, alpha={plateAlpha:0.00})"); continue; }
            if (snap != null)
            {
                var tn = &plate->NameText->AtkResNode;
                Snap($"   plate visible={plate->IsVisible} text visible={tn->IsVisible()} screen={tn->ScreenX:0.0},{tn->ScreenY:0.0} size={tn->Width}x{tn->Height} scale={tn->ScaleX:0.00} textW={plate->TextW} text='{plate->NameText->NodeText}' font={plate->NameText->FontSize} spacing={plate->NameText->LineSpacing} align={plate->NameText->AlignmentFontType & 0x0F} color={(plate->NameIcon != null ? plate->NameIcon->AtkResNode.Color.RGBA.ToString("X8") : "-")} icon={(plate->NameIcon != null && plate->NameIcon->AtkResNode.IsVisible())} iconPos={(plate->NameIcon != null ? $"{plate->NameIcon->AtkResNode.ScreenX:0},{plate->NameIcon->AtkResNode.ScreenY:0} {plate->NameIcon->AtkResNode.Width}x{plate->NameIcon->AtkResNode.Height}" : "-")}");
            }

            if (!NameLeft(plate, embedOrig.ContainsKey(idx) || embedLoaded.ContainsKey(idx), out var left, out var midY, out var scale, key: (nint)go)) { nPos++; Snap("   -> Name unsichtbar"); continue; }
            var s = size * Math.Clamp(scale, 0.5f, 2f);
            var center = new Vector2(left - cfg.NameIconGap - s / 2f + cfg.NameIconOffsetX, midY + cfg.NameIconOffsetY);
            var alpha = plateAlpha * cfg.NameIconOpacity * (cfg.NameIconsMode == 0 && cfg.NameIconsHighlightHover && !isHover ? 0.65f : 1f);
            if (embedActive && cfg.NameIconsEmbed)
            {
                // Im Namensschild: das Spiel zeichnet; nur Lage/Größe/Symbol vormerken (Anwenden in PreDraw)
                var es = 20f * Math.Clamp(cfg.NameIconScale, 0.4f, 3f) * scale;
                var gid = GameIconFor(type.Value);
                if (gid != 0)
                {
                    var ex = left - cfg.NameIconGap - es + cfg.NameIconOffsetX;
                    var ey = midY - es / 2f + cfg.NameIconOffsetY;
                    var hl = cfg.NameIconsMode == 0 && cfg.NameIconsHighlightHover && !isHover ? 0.65f : 1f;
                    embedTargets.Add(new EmbedTarget((nint)go, gid, (byte)(255 * Math.Clamp(cfg.NameIconOpacity * hl, 0f, 1f))));
                    Snap($"   -> eingebettet: Icon {gid} bei {ex:0},{ey:0} Größe {es:0.0}");
                    nDrawn++;
                }
                continue;
            }
            if (Util.GameWindowCovers(center - new Vector2(s / 2f), center + new Vector2(s / 2f), out var by)) { Snap($"   -> verdeckt von {by}"); continue; }
            Snap($"   -> gezeichnet: {type.Value} bei {center} Größe {s:0.0} alpha {alpha:0.00}");
            if (!dryRun) DrawIcon(dl, type.Value, center, s, alpha);
            nDrawn++;
        }
        Snap($"Summe: {nInfo} Schilder, {nDrawn} gezeichnet");
        NameDiag = $"{nInfo} Schilder, {nDrawn} Symbole (nicht anvisierbar {nTarget}, zu weit {nDist}, ohne Symbol {nKind}, Index {nIdx}, ohne Text {nNoText}, unsichtbar {nPos})";
    }

    /// <summary>Beispiel-Namensschild im Layout-Editor, damit sich die Symbole an Namen auswählen und einstellen lassen.</summary>
    public static (Vector2 Pos, Vector2 Size) NamePreviewRect()
    {
        var vp = ImGui.GetMainViewport();
        var k = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var size = new Vector2(240f, 36f) * k;
        var pos = new Vector2(vp.Pos.X + (vp.Size.X - size.X) / 2f, vp.Pos.Y + vp.Size.Y * 0.68f);
        return (pos, size);
    }

    private void DrawNamePreview()
    {
        var cfg = Plugin.Configuration;
        var (pos, size) = NamePreviewRect();
        var dl = SharedUi.Layout.LayoutHub.OnTopDrawList();
        var name = SharedUi.Loc.T("Beispiel-NPC");
        using var font = SharedUi.TextRenderer.PushUi(); // Spielschrift Axis in passender Pixelgröße
        // Name nach sichtbarer Schrift mittig in der Vorschaufläche, Symbol auf derselben Mittellinie
        var ink = SharedUi.TextRenderer.InkOfCurrent(name);
        var iconSize = 22f * Math.Clamp(cfg.NameIconScale, 0.4f, 3f);
        var mid = new Vector2(pos.X + size.X / 2f + iconSize / 2f, pos.Y + size.Y / 2f);
        SharedUi.TextRenderer.AddTextAt(dl, mid + Vector2.One, name, 0xC0000000);
        SharedUi.TextRenderer.AddTextAt(dl, mid, name, 0xFFFFFFFF);
        var textLeft = mid.X - ink.Width / 2f;
        var center = new Vector2(textLeft - cfg.NameIconGap - iconSize / 2f + cfg.NameIconOffsetX, mid.Y + cfg.NameIconOffsetY);
        DrawIcon(dl, CursorType.ChatPointer, center, iconSize, cfg.NameIconOpacity);
    }

    /// <summary>Sichtbarkeit des Namensschilds wie im Spiel (0 = ausgeblendet, z. B. hinter einer Wand), samt Ein-/Ausblenden.</summary>
    private static float PlateAlpha(AddonNamePlate.NamePlateObject* plate)
    {
        if (!plate->IsVisible) return 0f;
        var a = 1f;
        var root = plate->RootComponentNode == null ? null : &plate->RootComponentNode->AtkResNode;
        if (root != null)
        {
            if (!root->IsVisible()) return 0f;
            a *= root->Color.A / 255f;
        }
        var text = &plate->NameText->AtkResNode;
        if (!text->IsVisible()) return 0f;
        a *= text->Color.A / 255f;
        return a;
    }

    /// <summary>Linker Rand des Namens (bzw. des Spiel-Symbols davor) und Mitte in Y.</summary>
    private static readonly Dictionary<nint, (short W, string Text)> lastTextW = new();

    private static bool NameLeft(AddonNamePlate.NamePlateObject* plate, bool iconIsOurs, out float left, out float midY, out float scale, bool chain = false, nint key = 0)
    {
        left = midY = 0;
        scale = 1f;
        var text = &plate->NameText->AtkResNode;
        if (!text->IsVisible()) return false;
        var root = plate->RootComponentNode == null ? null : &plate->RootComponentNode->AtkResNode;
        // Der Textknoten ist halb skaliert (doppelt aufgelöste Schrift), TextW ist aber schon die Breite in Bildschirmpixeln.
        // Für Symbolgröße und Textbreite zählt deshalb nur die Skalierung des ganzen Namensschilds.
        var nodeScale = text->ScaleX * (root != null ? root->ScaleX : 1f);
        if (nodeScale <= 0.01f) nodeScale = 1f;
        scale = root != null && root->ScaleX > 0.01f ? root->ScaleX : 1f;
        // chain: Lage aus den aktuellen lokalen Werten (in PreDraw sind ScreenX/Y noch vom letzten Bild)
        var tScreen = new Vector2(text->ScreenX, text->ScreenY);
        if (chain)
        {
            tScreen = ChainTransform(text, out var cs);
            if (cs > 0.0001f) { nodeScale = cs; scale = text->ScaleX > 0.01f ? cs / text->ScaleX : cs; }
        }

        var nodeW = text->Width * nodeScale;
        // TextW ist in manchen Bildern 0 (Namensschild wird gerade neu aufgebaut) – dann sprang das Symbol um die halbe
        // Knotenbreite nach links. Letzten gültigen Wert je Objekt und Text merken; ohne gültigen Wert nichts zeigen.
        var rawText = plate->NameText->NodeText.ToString();
        short tw = plate->TextW;
        if (tw > 0 && tw < text->Width) { if (key != 0) lastTextW[key] = (tw, rawText); }
        else if (key != 0 && lastTextW.TryGetValue(key, out var lt) && lt.Text == rawText) tw = lt.W;
        else return false;
        var textW = tw * scale;
        var centerX = tScreen.X + nodeW / 2f;

        // Mehrzeilige Namen (Name + Titel): Symbol an die ERSTE Zeile setzen
        var raw = rawText;
        var lines = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var n = Math.Max(1, lines.Length);
        if (n > 1)
        {
            var maxLen = 1;
            foreach (var l in lines) maxLen = Math.Max(maxLen, l.Length);
            textW *= Math.Clamp(lines[0].Length / (float)maxLen, 0.1f, 1f);
        }
        left = centerX - textW / 2f;

        var tn = plate->NameText;
        var lineH = (tn->LineSpacing > 0 ? tn->LineSpacing : tn->FontSize) * nodeScale;
        if (lineH <= 1f) lineH = text->Height * nodeScale;
        var nodeH = text->Height * nodeScale;
        var totalH = n * lineH;
        var vAlign = (tn->AlignmentFontType & 0x0F) / 3; // 0 oben, 1 Mitte, 2 unten
        var firstTop = vAlign switch
        {
            0 => tScreen.Y,
            1 => tScreen.Y + (nodeH - totalH) / 2f,
            _ => tScreen.Y + nodeH - totalH,
        };
        midY = firstTop + lineH / 2f;

        // Zeigt das Spiel selbst ein Symbol vor dem Namen (z. B. Status), unser Symbol davor setzen
        // (nicht, wenn der Bildknoten gerade unser eingebettetes Symbol zeigt: das würde sich selbst nach links schieben)
        if (plate->NameIcon != null && !iconIsOurs)
        {
            var icon = &plate->NameIcon->AtkResNode;
            var ix = chain ? ChainTransform(icon, out _).X : icon->ScreenX;
            if (icon->IsVisible() && icon->Width > 0 && ix < left)
                left = MathF.Min(left, ix);
        }
        return true;
    }

    /// <summary>Welches Symbol bekommt diese Objektart (oder keins)?</summary>
    private CursorType? IconFor(DObjectKind kind, GameObject* go)
    {
        var cfg = Plugin.Configuration;
        CursorType? t = kind switch
        {
            DObjectKind.EventNpc when cfg.NameIconsTalk => CursorType.ChatPointer,
            DObjectKind.EventObj or DObjectKind.Aetheryte or DObjectKind.Treasure or DObjectKind.GatheringPoint
                or DObjectKind.HousingEventObject when cfg.NameIconsInteract => CursorType.Interact,
            DObjectKind.BattleNpc when cfg.NameIconsAttack && IsHostile(go) => CursorType.Attack,
            _ => null,
        };
        if (t != null && learned.TryGetValue(kind, out var l) && kind != DObjectKind.BattleNpc) t = l;
        return t;
    }

    private static bool IsHostile(GameObject* go) => go->SubKind == 5; // BattleNpcSubKind.Enemy

    private void Learn(DObjectKind kind, CursorType t)
    {
        if (kind == DObjectKind.BattleNpc || t is CursorType.Boot or CursorType.NoAccess or CursorType.Search) return;
        learned[kind] = t;
    }

    // ---- gemeinsames Zeichnen

    private void DrawIcon(ImDrawListPtr dl, CursorType type, Vector2 center, float size, float alpha)
    {
        alpha = Math.Clamp(alpha, 0f, 1f);
        if (Plugin.Configuration.InteractionIconsOriginal && textures.TryGetValue(type, out var tex))
        {
            var w = tex.Width;
            var h = tex.Height;
            var k = size / MathF.Max(w, h);
            var half = new Vector2(w * k, h * k) / 2f;
            dl.AddImage(tex.Handle, center - half, center + half, Vector2.Zero, Vector2.One,
                ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, alpha)));
            return;
        }

        // Ersatz: rundes Symbol mit FontAwesome-Zeichen
        var r = size / 2f;
        dl.AddCircleFilled(center, r, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.08f, 0.1f, 0.75f * alpha)));
        dl.AddCircle(center, r, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.85f, 0.45f, 0.9f * alpha)), 0, MathF.Max(1f, size / 16f));
        // Nach Glyphengrenzen mittig im Kreis (Spacing.Icon), nicht nach Zeilenhöhe
        SharedUi.Spacing.Icon(dl, center, Fallback(type), ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, alpha)), 1f, size * 0.55f);
    }

    private static FontAwesomeIcon Fallback(CursorType t) => t switch
    {
        CursorType.ChatPointer or CursorType.ChatBubble => FontAwesomeIcon.CommentDots,
        CursorType.Interact or CursorType.Hand => FontAwesomeIcon.HandPointer,
        CursorType.Attack => FontAwesomeIcon.FistRaised,
        CursorType.Search => FontAwesomeIcon.Search,
        CursorType.Boot => FontAwesomeIcon.ShoePrints,
        CursorType.NoAccess => FontAwesomeIcon.Ban,
        _ => FontAwesomeIcon.MousePointer,
    };

    // ---------------------------------------------------------------- Original-Cursor einlesen

    /// <summary>Merkt sich zu jedem Cursor-Typ des Spiels das Windows-Cursorbild (sobald es stabil gesetzt ist).</summary>
    private void CaptureCursor()
    {
        var stage = AtkStage.Instance();
        if (stage == null) return;
        var type = stage->AtkCursor.Type;
        if (type != lastType) { lastType = type; sameTypeFrames = 0; return; }
        if (++sameTypeFrames < 3) return;

        var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        if (!Native.GetCursorInfo(ref ci) || ci.hCursor == 0) return;
        // Im Pfeil-Zustand gesehene Cursorbilder merken: Das ist nie ein Interaktions-Symbol
        if (type == CursorType.Arrow && !cam.Running && (ci.flags & 1) != 0) { arrowHandles.Add(ci.hCursor); return; }
        if (!IsWorldType(type) || textures.ContainsKey(type)) return;
        // Bei laufender Action Cam oder verstecktem Zeiger zeigt Windows nicht das Spielsymbol
        if (cam.Running || (ci.flags & 1) == 0) return;
        // Liegt die Maus auf einem Plugin-Fenster oder läuft der Layout-Editor, zeigt Windows dessen Zeiger
        if (ImGui.GetIO().WantCaptureMouse || SharedUi.Layout.LayoutHub.Active) return;
        if (arrowHandles.Contains(ci.hCursor) || systemHandles.Contains(ci.hCursor)) return;
        // Ein Cursorbild, das schon für einen anderen Typ steht, nicht doppelt vergeben
        if (handleType.TryGetValue(ci.hCursor, out var other) && other != type) return;

        if (!TryReadCursor(ci.hCursor, out var w, out var h, out var bgra)) return;
        if (IsSystemCursor(bgra)) { arrowHandles.Add(ci.hCursor); return; }
        try
        {
            var tex = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(w, h), bgra, $"Immersify cursor {type}");
            textures[type] = tex;
            handleType[ci.hCursor] = type;
            SaveCache(type, w, h, bgra);
            Plugin.Log.Debug($"[Immersify] Cursor-Symbol {type} übernommen ({w}×{h})");
        }
        catch (Exception e)
        {
            Plugin.Log.Debug($"[Immersify] Cursor-Symbol {type} nicht lesbar: {e.Message}");
        }
    }

    private static bool TryReadCursor(nint hCursor, out int w, out int h, out byte[] bgra)
    {
        w = h = 0;
        bgra = Array.Empty<byte>();
        if (!Native.GetIconInfo(hCursor, out var ii)) return false;
        try
        {
            if (ii.hbmColor == 0) return false; // einfarbiger Cursor: Ersatzsymbol
            if (Native.GetObject(ii.hbmColor, Marshal.SizeOf<Native.BITMAP>(), out var bm) == 0) return false;
            w = bm.bmWidth;
            h = bm.bmHeight;
            if (w <= 0 || h <= 0 || w > 256 || h > 256) return false;

            bgra = new byte[w * h * 4];
            var bi = new Native.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32,
            };
            var dc = Native.GetDC(0);
            try
            {
                if (Native.GetDIBits(dc, ii.hbmColor, 0, (uint)h, bgra, ref bi, 0) == 0) return false;
                // Ohne Alphakanal: Maske verwenden
                var anyAlpha = false;
                for (var i = 3; i < bgra.Length; i += 4) if (bgra[i] != 0) { anyAlpha = true; break; }
                if (!anyAlpha && ii.hbmMask != 0)
                {
                    var mask = new byte[w * h * 4];
                    var mi = bi;
                    if (Native.GetDIBits(dc, ii.hbmMask, 0, (uint)h, mask, ref mi, 0) != 0)
                        for (var i = 0; i < bgra.Length; i += 4) bgra[i + 3] = (byte)(mask[i] == 0 ? 255 : 0);
                }
            }
            finally
            {
                Native.ReleaseDC(0, dc);
            }
            return true;
        }
        finally
        {
            if (ii.hbmColor != 0) Native.DeleteObject(ii.hbmColor);
            if (ii.hbmMask != 0) Native.DeleteObject(ii.hbmMask);
        }
    }

    // ---- Zwischenspeicher im Konfigordner, damit die Symbole beim nächsten Start sofort da sind

    // "cursors2": der alte Ordner "cursors" konnte fälschlich den Windows-Pfeil enthalten und wird verworfen
    private static string CacheDir => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "cursors2");
    private static string OldCacheDir => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "cursors");

    private void ReadSystemCursors()
    {
        // IDC_ARROW, IBEAM, WAIT, CROSS, UPARROW, SIZENWSE, SIZENESW, SIZEWE, SIZENS, SIZEALL, NO, HAND, APPSTARTING, HELP
        foreach (var id in new[] { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651 })
        {
            var h = Native.LoadCursor(0, id);
            if (h == 0) continue;
            systemHandles.Add(h);
            if (TryReadCursor(h, out _, out _, out var b)) systemCursors.Add(b);
        }
    }

    private bool IsSystemCursor(byte[] bgra)
    {
        foreach (var c in systemCursors)
            if (bgra.AsSpan().SequenceEqual(c)) return true;
        return false;
    }

    private static void SaveCache(CursorType type, int w, int h, byte[] bgra)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            using var f = File.Create(Path.Combine(CacheDir, $"{(int)type}.bgra"));
            using var bw = new BinaryWriter(f);
            bw.Write(w);
            bw.Write(h);
            bw.Write(bgra);
        }
        catch { }
    }

    private void LoadCache()
    {
        try
        {
            try { if (Directory.Exists(OldCacheDir)) Directory.Delete(OldCacheDir, true); } catch { }
            if (!Directory.Exists(CacheDir)) return;
            foreach (var file in Directory.GetFiles(CacheDir, "*.bgra"))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var t)) continue;
                using var br = new BinaryReader(File.OpenRead(file));
                var w = br.ReadInt32();
                var h = br.ReadInt32();
                if (w <= 0 || h <= 0 || w > 256 || h > 256) continue;
                var bgra = br.ReadBytes(w * h * 4);
                if (bgra.Length != w * h * 4) continue;
                if (IsSystemCursor(bgra)) { br.Dispose(); try { File.Delete(file); } catch { } continue; }
                textures[(CursorType)t] = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(w, h), bgra, $"Immersify cursor {t}");
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Debug($"[Immersify] Cursor-Zwischenspeicher nicht lesbar: {e.Message}");
        }
    }

    /// <summary>Gespeicherte Original-Symbole verwerfen (werden beim nächsten Überfahren neu eingelesen).</summary>
    public void ClearCache()
    {
        foreach (var t in textures.Values) t.Dispose();
        textures.Clear();
        handleType.Clear();
        arrowHandles.Clear();
        try { if (Directory.Exists(CacheDir)) Directory.Delete(CacheDir, true); } catch { }
    }

    public int CachedCount => textures.Count;

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct CURSORINFO { public int cbSize; public int flags; public nint hCursor; public POINT ptScreenPos; }

        [StructLayout(LayoutKind.Sequential)]
        public struct ICONINFO { public bool fIcon; public int xHotspot; public int yHotspot; public nint hbmMask; public nint hbmColor; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        public const int IDC_ARROW = 32512;
        [DllImport("user32.dll")] public static extern bool GetCursorInfo(ref CURSORINFO pci);
        [DllImport("user32.dll")] public static extern nint LoadCursor(nint hInstance, int lpCursorName);
        [DllImport("user32.dll")] public static extern bool GetIconInfo(nint hIcon, out ICONINFO info);
        [DllImport("gdi32.dll")] public static extern int GetObject(nint h, int c, out BITMAP bm);
        [DllImport("gdi32.dll")] public static extern int GetDIBits(nint hdc, nint hbm, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint h);
        [DllImport("user32.dll")] public static extern nint GetDC(nint hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(nint hwnd, nint hdc);
    }
}
