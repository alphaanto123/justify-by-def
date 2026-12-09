using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Character;

/// <summary>
/// 3D-Ansicht des Charakters im Simplify-Charakterfenster. Das Spiel rendert das Modell nur, solange sein
/// Charakterfenster (Agent Status) aktiv ist. Daher läuft das Original während unserer Anzeige unsichtbar im Hintergrund
/// (Addons per IsVisible=false in PreDraw, Umleitung ausgesetzt), und wir zeichnen die Render-Textur der CharaView
/// (RenderTargetManager.GetCharaViewTexture, D3D11-SRV direkt als ImGui-Textur). Drehen per Ziehen, Zoom per Mausrad.
/// Wird die Ansicht ~0,5 s nicht mehr gezeichnet (Fenster zu, anderer Reiter), wird das Original wieder geschlossen.
/// </summary>
public static unsafe class CharaPreview
{
    private static readonly string[] Addons = { "Character", "CharacterStatus", "CharacterProfile", "CharacterClass", "CharacterRepute" };

    /// <summary>Simplify hält das Original gerade selbst offen.</summary>
    public static bool Hosting { get; private set; }
    private static long lastDrawn;
    private static bool initialized;
    private static bool rotating;
    private static Vector2 lastMouse;
    /// <summary>0 = Original per IsVisible=false verbergen, 1 = sichtbar lassen, aber aus dem Bild schieben (falls es versteckt nicht rendert).</summary>
    private static int mode;
    private static long noTextureSince;
    private static readonly System.Collections.Generic.Dictionary<string, (short X, short Y)> SavedPos = new();
    private static string diag = "";
    private static string lastLogged = "";

    private static readonly AddonEvent[] ConcealEvents = { AddonEvent.PostSetup, AddonEvent.PostShow, AddonEvent.PostUpdate, AddonEvent.PostRequestedUpdate };
    private static readonly System.Collections.Generic.HashSet<nint> Concealed = new();

    /// <summary>Original sofort unsichtbar machen: Flag, übernommener Sichtbarkeitszustand und Deckkraft der Wurzel.</summary>
    private static void Conceal(AtkUnitBase* addon)
    {
        if (addon->IsVisible) addon->IsVisible = false;
        try
        {
            addon->UpdateAppliedVisibilityState();
        }
        catch
        {
            // ältere Spielversion: Flag allein muss reichen
        }

        var root = addon->RootNode;
        if (root != null && root->Alpha_2 != 0)
        {
            root->SetAlpha(0);
            Concealed.Add((nint)addon);
        }
    }

    public static void Init()
    {
        if (initialized) return;
        initialized = true;
        Plugin.Framework.Update += OnUpdate;
        // Global angemeldet: das Messprotokoll zeigte, dass namensgebundene Listener das ERSTE Bild eines neu erzeugten
        // Addons nicht sehen – genau dann blitzte das Original auf
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, OnPreDraw);
        // Zusätzlich vor dem ersten Bild verbergen: IsVisible wirkt erst, wenn das Spiel den Zustand übernimmt
        // (AppliedVisibilityState) – sonst ist ein neu geöffnetes Original für ein Bild sichtbar
        foreach (var ev in ConcealEvents) Plugin.AddonLifecycle.RegisterListener(ev, OnPreDraw);
        Plugin.AgentLifecycle.RegisterListener(AgentEvent.PreHide, Dalamud.Game.Agent.AgentId.Status, OnAgentPreHide);
    }

    /// <summary>Kurzer Zustand für das Messprotokoll.</summary>
    public static string TraceState => $"Hosting {Hosting} Modus {mode} closing {(closingUntil == 0 ? 0 : closingUntil - Environment.TickCount64)}ms zuletzt gezeichnet vor {Environment.TickCount64 - lastDrawn}ms";

    private static bool selfHide;
    private static float yawSum;
    private static bool resetYaw;
    private static long closingUntil;
    private static bool toggleRequested;

    /// <summary>
    /// Das Spiel schließt das versteckte Original (Taste C, Esc des Spiels …): nicht zulassen, sonst müssten wir es neu
    /// öffnen und es blitzt kurz auf. Stattdessen unser Charakterfenster umschalten (wie der Spieler es erwartet).
    /// </summary>
    private static void OnAgentPreHide(AgentEvent type, AgentArgs args)
    {
        if (!Hosting || selfHide) return;
        CharaTrace.Start("Spiel schließt das versteckte Original (z. B. Taste C)");
        args.PreventOriginal();
        toggleRequested = true;
    }

    /// <summary>Agent selbst schließen, ohne dass die Ausblend-Animation der Originale sichtbar wird.</summary>
    private static void HideAgentQuietly(AgentStatus* agent)
    {
        foreach (var a in Addons)
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(a).Address;
            if (addon == null) continue;
            addon->DisableHideTransition = true;
            addon->IsVisible = false;
        }

        selfHide = true;
        try
        {
            if (agent != null && agent->IsAgentActive()) agent->Hide();
        }
        finally
        {
            selfHide = false;
        }
    }

    public static void Dispose()
    {
        if (!initialized) return;
        initialized = false;
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, OnPreDraw);
        foreach (var ev in ConcealEvents) Plugin.AddonLifecycle.UnregisterListener(ev, OnPreDraw);
        Plugin.AgentLifecycle.UnregisterListener(AgentEvent.PreHide, Dalamud.Game.Agent.AgentId.Status, OnAgentPreHide);
        Stop();
        CharaCutout.Release();
    }

    private static AgentStatus* Agent => AgentStatus.Instance();

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        if (Array.IndexOf(Addons, args.AddonName) < 0) return;
        if (!Hosting && Environment.TickCount64 < closingUntil)
        {
            // Gerade geschlossen: bis das Spiel es wirklich zu hat, unsichtbar halten (sonst kurz sichtbar)
            var closing = (AtkUnitBase*)args.Addon.Address;
            if (closing != null) Conceal(closing);
            return;
        }

        if (!Hosting)
        {
            // Original bewusst offen (Rückweg): normales Verhalten wiederherstellen
            var orig = (AtkUnitBase*)args.Addon.Address;
            if (orig == null) return;
            if (orig->DisableHideTransition) orig->DisableHideTransition = false;
            // Von uns ausgeblendete Wurzel wieder zeigen (Original bewusst offen)
            if (Concealed.Remove((nint)orig) && orig->RootNode != null && orig->RootNode->Alpha_2 == 0) orig->RootNode->SetAlpha(255);
            return;
        }

        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null) return;
        addon->DisableHideTransition = true;
        if (mode == 0)
        {
            Conceal(addon);
            return;
        }

        // Modus 1: sichtbar lassen (damit das Spiel rendert), aber außerhalb des Bildschirms
        if (!SavedPos.ContainsKey(args.AddonName)) SavedPos[args.AddonName] = (addon->X, addon->Y);
        if (addon->X != -6000) addon->SetPosition(-6000, -6000);
        if (args.AddonName == "Character" && !addon->IsVisible) addon->IsVisible = true;
    }

    private static void OnUpdate(IFramework fw)
    {
        if (!Hosting && closingUntil != 0 && Environment.TickCount64 >= closingUntil)
        {
            closingUntil = 0;
            RestorePositions();
        }

        if (toggleRequested)
        {
            toggleRequested = false;
            CharacterUi.CloseCharacterFromGame();
        }

        var wanted = Environment.TickCount64 - lastDrawn < 500 && Plugin.Configuration.Character.ShowModel;
        var agent = Agent;
        if (agent == null) return;
        if (wanted && !Hosting)
        {
            Hosting = true;
            CharaTrace.Start("Charakterfenster geöffnet (Original versteckt öffnen)");
            if (!agent->IsAgentActive()) agent->Show();
        }
        else if (!wanted && Hosting) Stop();
        else if (Hosting && !agent->IsAgentActive() && Environment.TickCount64 - lastDrawn < 200)
        {
            // Spiel hat das Original geschlossen (z. B. Esc): neu öffnen, solange wir es brauchen
            agent->Show();
        }

        if (!Hosting) return;
        UpdateDiag(agent);
        // Neigung auch vor der Spiellogik setzen (falls das Spiel die Lage je Bild neu schreibt)
        if (pitch != 0f || pitchObj != 0) ApplyPitch(agent);
    }

    /// <summary>„Original öffnen“, während wir es versteckt offen halten: einfach sichtbar lassen und nicht mehr anfassen.</summary>
    public static void HandOver()
    {
        // Verstecktes Original leise schließen und alles zurücksetzen; der Aufrufer öffnet es danach normal neu
        // (einfach sichtbar schalten geht nicht: Unterfenster/Reiter des Originals wären dann falsch)
        lastDrawn = 0;
        if (!Hosting) return;
        CharaTrace.Note("HandOver: leise schließen");
        HideAgentQuietly(Agent);
        Hosting = false;
        closingUntil = 0;
        RestorePositions();
    }

    private static void RestorePositions()
    {
        foreach (var (name, pos) in SavedPos)
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (addon != null) addon->SetPosition(pos.X, pos.Y);
        }

        SavedPos.Clear();
    }

    // ---- Neigung (hoch/runter) über das Modell selbst ----
    private static float pitch;
    private static nint pitchObj;
    private static Vector3 basePos, lastPos;
    private static Quaternion baseRot, lastRot;

    /// <summary>
    /// Modell um die waagerechte Achse der Kamera kippen, Drehpunkt = Blickpunkt der Kamera (Bildmitte). Ändert das Spiel
    /// die Lage selbst (Drehen, neues Modell), wird dessen Wert als neue Grundlage übernommen.
    /// </summary>
    private static void ApplyPitch(AgentStatus* agent)
    {
        try
        {
            var chara = agent->CharaView.GetCharacter();
            if (chara == null || chara->GameObject.DrawObject == null) return;
            var obj = &chara->GameObject.DrawObject->Object;
            Vector3 pos = obj->Position;
            Quaternion rot = obj->Rotation;
            if ((nint)obj != pitchObj)
            {
                pitchObj = (nint)obj;
                basePos = lastPos = pos;
                baseRot = lastRot = rot;
            }
            else
            {
                // Position und Drehung getrennt prüfen: schreibt das Spiel nur eins davon neu (z. B. die Drehung beim
                // Drehen nach links/rechts), darf das andere nicht unseren gekippten Wert als Grundlage übernehmen –
                // sonst summiert sich die Neigung auf und das Modell wandert weg
                if (!Near(pos, lastPos)) basePos = pos;
                if (!Near(rot, lastRot)) baseRot = rot;
            }

            Vector3 center;
            var right = Vector3.UnitX;
            var cam = agent->CharaView.Camera;
            if (cam != null)
            {
                Vector3 look = cam->LookAtVector;
                Vector3 eye = cam->Object.Position;
                center = new Vector3(basePos.X, look.Y, basePos.Z);
                var f = look - eye;
                f.Y = 0f;
                if (f.LengthSquared() > 1e-6f) right = Vector3.Normalize(Vector3.Cross(Vector3.Normalize(f), Vector3.UnitY));
            }
            else
            {
                center = basePos + new Vector3(0f, 0.8f, 0f);
            }

            var q = Quaternion.CreateFromAxisAngle(right, pitch);
            var newPos = center + Vector3.Transform(basePos - center, q);
            var newRot = Quaternion.Normalize(Quaternion.Concatenate(baseRot, q));
            obj->Position = newPos;
            obj->Rotation = newRot;
            lastPos = newPos;
            lastRot = newRot;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "[Simplify] Neigung der 3D-Ansicht");
        }
    }

    private static bool Near(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b) < 1e-8f;
    private static bool Near(Quaternion a, Quaternion b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y) + MathF.Abs(a.Z - b.Z) + MathF.Abs(a.W - b.W) < 1e-5f;

    private static void Stop()
    {
        yawSum = 0f;
        pitch = 0f;
        pitchObj = 0;
        if (!Hosting) return;
        // Erst unsichtbar schließen; Positionen erst zurücksetzen, wenn das Spiel es wirklich geschlossen hat
        CharaTrace.Start("Charakterfenster geschlossen bzw. Reiter gewechselt (Stop)");
        HideAgentQuietly(Agent);
        Hosting = false;
        closingUntil = Environment.TickCount64 + 800;
    }

    private static FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture* Texture(AgentStatus* agent)
    {
        if (agent == null || !agent->IsAgentActive()) return null;
        var rtm = RenderTargetManager.Instance();
        if (rtm == null) return null;
        var tex = rtm->GetCharaViewTexture(agent->CharaView.ClientObjectIndex);
        if (tex != null && tex->D3D11ShaderResourceView != null) return tex;
        // Rückfall: erste vorhandene CharaView-Textur (meist gibt es nur eine aktive Ansicht)
        foreach (var t in rtm->CharaViewTextures)
            if (t.Value != null && t.Value->D3D11ShaderResourceView != null && t.Value->ActualWidth > 0) return t.Value;
        return tex;
    }

    private static int CountTextures()
    {
        var rtm = RenderTargetManager.Instance();
        if (rtm == null) return 0;
        var n = 0;
        foreach (var t in rtm->CharaViewTextures)
            if (t.Value != null) n++;
        return n;
    }

    /// <summary>Zustand messen; rendert das versteckte Original nicht, auf Modus 1 (außerhalb des Bildschirms) wechseln.</summary>
    private static void UpdateDiag(AgentStatus* agent)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("Character").Address;
        var tex = Texture(agent);
        var cv = &agent->CharaView;
        var ok = tex != null && tex->D3D11ShaderResourceView != null && tex->AllocatedWidth > 0;
        diag = $"Agent {(agent->IsAgentActive() ? "an" : "aus")} · Fenster {(addon == null ? "fehlt" : addon->IsVisible ? "sichtbar" : "versteckt")} · " +
               $"State {cv->State} · Obj {cv->ClientObjectIndex} · Modell {(cv->CharacterLoaded ? "ja" : "nein")} · " +
               $"Textur {(tex == null ? "keine" : $"{tex->ActualWidth}x{tex->ActualHeight}{(tex->D3D11ShaderResourceView == null ? " ohne SRV" : "")}")} · Modus {mode} · Ansichten {CountTextures()}";
        if (diag != lastLogged)
        {
            lastLogged = diag;
            Plugin.Log.Information($"[Simplify] 3D-Ansicht: {diag}");
        }

        if (ok || !agent->IsAgentActive())
        {
            noTextureSince = 0;
            return;
        }

        if (noTextureSince == 0) noTextureSince = Environment.TickCount64;
        else if (mode == 0 && Environment.TickCount64 - noTextureSince > 1500)
        {
            mode = 1;
            noTextureSince = 0;
            Plugin.Log.Information("[Simplify] 3D-Ansicht: verstecktes Original rendert nicht, schiebe es stattdessen aus dem Bild");
        }
    }

    /// <summary>Ansicht in ein Rechteck zeichnen (im Simplify-Fenster).</summary>
    public static void Draw(Vector2 size, float s, bool editor)
    {
        if (!editor) lastDrawn = Environment.TickCount64;
        var p = Theme.P;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var cutout = Plugin.Configuration.Character.ModelCutout && !editor;
        if (!cutout || !Hosting) dl.AddRectFilled(pos, pos + size, Theme.U32(Theme.Alpha(p.Surface, 0.5f)), 10f * s);
        ImGui.InvisibleButton("##charaview", size);
        var hovered = ImGui.IsItemHovered() && !editor;

        var agent = Agent;
        var tex = Hosting && agent != null ? Texture(agent) : null;

        if (tex == null || tex->D3D11ShaderResourceView == null || tex->AllocatedWidth == 0)
        {
            var t = Loc.T(editor ? "3D-Ansicht" : "3D-Ansicht lädt …");
            var ts = ImGui.CalcTextSize(t);
            dl.AddText(pos + (size - ts) / 2f, Theme.U32(p.TextDim), t);
            if (!editor && diag.Length > 0)
            {
                // Diagnose klein darunter (für Rückmeldungen)
                using (TextRenderer.PushUi(0.75f))
                {
                    ImGui.PushClipRect(pos, pos + size, true);
                    var y = pos.Y + size.Y / 2f + ts.Y;
                    foreach (var line in diag.Split(" · "))
                    {
                        var ds = ImGui.CalcTextSize(line);
                        dl.AddText(new Vector2(pos.X + MathF.Max(4f * s, (size.X - ds.X) / 2f), y), Theme.U32(Theme.Alpha(p.TextDim, 0.7f)), line);
                        y += ds.Y;
                    }
                    ImGui.PopClipRect();
                }
            }

            return;
        }

        // Bild mit Seitenverhältnis der Textur einpassen
        var uv1 = new Vector2((float)tex->ActualWidth / tex->AllocatedWidth, (float)tex->ActualHeight / tex->AllocatedHeight);
        var aspect = tex->ActualHeight == 0 ? 1f : (float)tex->ActualWidth / tex->ActualHeight;
        var w = size.X;
        var h = w / aspect;
        if (h > size.Y)
        {
            h = size.Y;
            w = h * aspect;
        }

        var ip = pos + (size - new Vector2(w, h)) / 2f;
        // Freigestellt (Hintergrund durchsichtig) oder das Spielbild unverändert
        var keyed = cutout ? CharaCutout.Process(tex, Plugin.Configuration.Character.ModelCutoutTolerance) : 0;
        if (keyed != 0)
            dl.AddImage(new ImTextureID((ulong)keyed), ip, ip + new Vector2(w, h), Vector2.Zero, Vector2.One);
        else
        {
            if (cutout) dl.AddRectFilled(pos, pos + size, Theme.U32(Theme.Alpha(p.Surface, 0.5f)), 10f * s);
            dl.AddImageRounded(new ImTextureID((ulong)(nint)tex->D3D11ShaderResourceView), ip, ip + new Vector2(w, h), Vector2.Zero, uv1, 0xFFFFFFFFu, 10f * s);
        }

        if (editor) return;
        // Drehen (Ziehen links), Neigen (vertikal), Zoom (Mausrad)
        var m = ImGui.GetMousePos();
        if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            rotating = true;
            lastMouse = m;
        }

        if (rotating)
        {
            // SetCameraYawAndPitch wirkt als Schritt pro Aufruf (nicht als absoluter Winkel): nur die Mausbewegung
            // dieses Bildes übergeben, damit das Modell 1:1 der Maus folgt und beim Loslassen stehen bleibt
            var down = ImGui.IsMouseDown(ImGuiMouseButton.Left);
            var d = down ? m - lastMouse : Vector2.Zero;
            lastMouse = m;
            try
            {
                var k = Plugin.Configuration.Character.ModelRotateSpeed;
                // Links/rechts: Kamera des Spiels. Hoch/runter: das Spiel sperrt die Neigung in dieser Ansicht, daher kippen
                // wir das Modell selbst um die Bildmitte (sieht aus wie eine Kamera, die über/unter das Modell fährt)
                agent->CharaView.SetCameraYawAndPitch(d.X * k, 0f);
                yawSum += d.X * k;
                pitch = Math.Clamp(pitch + d.Y * k * 0.012f, -1.2f, 1.2f);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "[Simplify] Drehen der 3D-Ansicht");
            }

            if (!down) rotating = false;
        }

        if (resetYaw)
        {
            resetYaw = false;
            try { agent->CharaView.SetCameraYawAndPitch(-yawSum, 0f); }
            catch (Exception ex) { Plugin.Log.Debug(ex, "[Simplify] 3D-Ansicht zurücksetzen"); }
            yawSum = 0f;
        }

        ApplyPitch(agent);

        if (hovered)
        {
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                // Gerade und frontal: Kippen zurück, Drehung links/rechts um die Summe der eigenen Schritte zurück
                pitch = 0f;
                resetYaw = true;
            }
            var wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0f)
                agent->CharaView.ZoomRatio = Math.Clamp(agent->CharaView.ZoomRatio + wheel * 0.08f, 0f, 1f);
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            if (!rotating) Widgets.Tooltip(Loc.T("Ziehen: um das Modell drehen (links/rechts, hoch/runter) · Doppelklick: gerade · Mausrad: zoomen"));
        }
    }
}
