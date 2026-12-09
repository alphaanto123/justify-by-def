using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.GamePad;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Config;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameCameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;

namespace Immersify;

/// <summary>
/// Action Cam (ähnlich GW2): Die Kamera folgt der Maus ohne Klicken, der Mauszeiger ist versteckt und
/// wird jeden Frame in die Fenstermitte gesetzt, in der Mitte sitzt ein Fadenkreuz.
/// Links-/Rechtsklick wirken dadurch auf das, was unter dem Fadenkreuz liegt.
/// </summary>
public sealed unsafe class ActionCamController : IDisposable
{
    private bool enabled;        // per Taste eingeschaltet
    private bool running;        // eingeschaltet und gerade nicht pausiert
    private bool cursorHidden;
    private bool toggleWasDown;
    private nint hwnd;
    private bool haveTarget;          // eigene Soll-Winkel gesetzt?
    private float targetH, targetV;   // Kamerawinkel, die allein die Maus bestimmt
    private bool imguiWindowFocused; // in Draw ermittelt: hat ein Dalamud-/Plugin-Fenster den Fokus?

    public bool Enabled => enabled;
    public bool Running => running;
    public string PauseReason { get; private set; } = "";

    // ---- Hooks auf die Spielkamera ----
    // Das Spiel verändert DirH/DirV innerhalb seines Kamera-Updates selbst (Nachführen hinter dem Charakter,
    // A/D-Drehen im Legacy-Modus, eigene Maus-Ziehbewegung bei Klicks). Ein Schreiben in Framework.Update kommt
    // dafür zu früh. Deshalb setzen wir unsere Winkel direkt vor und nach dem Update und vor der Berechnung
    // der tatsächlichen Szenenkamera-Drehung.
    private delegate void CameraUpdateDelegate(CameraBase* cam);
    private delegate float CameraCalcDelegate(CameraBase* cam);
    private Hook<CameraUpdateDelegate>? updateHook;
    private Hook<CameraCalcDelegate>? yawHook;
    private Hook<CameraCalcDelegate>? pitchHook;
    private bool hookFailed;

    // Das Spiel führt die Kamera nur dann nicht nach, wenn es glaubt, sie werde per Maus gezogen (Taste gehalten).
    // Diese Funktion liefert die Eingabequelle der Kamera; solange die Action Cam läuft, melden wir "MouseDrag".
    private const string InputSourceSig = "48 83 EC ?? 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 84 C0 74 ?? B8";
    private delegate int InputSourceDelegate(nint a1);
    private Hook<InputSourceDelegate>? inputSourceHook;
    private string inputSourceError = "";

    // Diagnose: wie oft wurden die Hooks aufgerufen (im Einstellungsfenster sichtbar)
    public long UpdateCalls, YawCalls, InputSourceCalls;
    public string HookStatus => hookFailed ? "Kamera-Hooks fehlgeschlagen (siehe /xllog)"
        : updateHook == null ? "Kamera-Hooks noch nicht gesetzt"
        : $"Update {UpdateCalls}, Yaw {YawCalls}, Eingabequelle {(inputSourceHook == null ? "fehlt: " + inputSourceError : InputSourceCalls.ToString())}";

    // ---- Legacy-Steuerung erzwingen ----
    private uint? savedMoveMode;

    public ActionCamController()
    {
        Plugin.Framework.Update += OnUpdate;
        Plugin.PluginInterface.UiBuilder.Draw += DrawCrosshair;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.PluginInterface.UiBuilder.Draw -= DrawCrosshair;
        Stop();
        RestoreMoveMode();
        inputSourceHook?.Dispose();
        updateHook?.Dispose();
        yawHook?.Dispose();
        pitchHook?.Dispose();
    }

    private void EnsureHooks()
    {
        if (updateHook != null || hookFailed) return;
        var mgr = GameCameraManager.Instance();
        if (mgr == null) return;
        var cam = mgr->GetActiveCamera();
        if (cam == null) return;
        try
        {
            var vt = cam->CameraBase.VirtualTable;
            updateHook = Plugin.Interop.HookFromAddress<CameraUpdateDelegate>((nint)vt->Update, UpdateDetour);
            yawHook = Plugin.Interop.HookFromAddress<CameraCalcDelegate>((nint)vt->CalculateSceneCameraYaw, YawDetour);
            pitchHook = Plugin.Interop.HookFromAddress<CameraCalcDelegate>((nint)vt->CalculateSceneCameraPitch, PitchDetour);
            updateHook.Enable();
            yawHook.Enable();
            pitchHook.Enable();
            Plugin.Log.Information("[Immersify] Kamera-Hooks gesetzt");
        }
        catch (Exception e)
        {
            hookFailed = true;
            Plugin.Log.Error(e, "[Immersify] Kamera-Hooks konnten nicht gesetzt werden");
        }

        try
        {
            inputSourceHook = Plugin.Interop.HookFromSignature<InputSourceDelegate>(InputSourceSig, InputSourceDetour);
            inputSourceHook.Enable();
            Plugin.Log.Information("[Immersify] Eingabequellen-Hook gesetzt");
        }
        catch (Exception e)
        {
            inputSourceError = e.Message;
            Plugin.Log.Error(e, "[Immersify] Eingabequellen-Hook konnte nicht gesetzt werden");
        }
    }

    private int InputSourceDetour(nint a1)
    {
        var result = inputSourceHook!.Original(a1);
        var ret = result;
        try
        {
            if (running)
            {
                InputSourceCalls++;
                // Nur "keine Eingabe" und "Tastatur" ersetzen; Gamepad (2) bleibt unangetastet.
                if (result is 0 or 1) ret = 3; // CameraInputSource.MouseDrag
            }
            DiagLog.InputSrcOrig = result; DiagLog.InputSrcRet = ret; DiagLog.InputSrcCalls++;
        }
        catch { }
        return ret;
    }

    private static bool IsActiveCam(CameraBase* cam)
    {
        var mgr = GameCameraManager.Instance();
        return mgr != null && (CameraBase*)mgr->GetActiveCamera() == cam;
    }

    private bool Controls(CameraBase* cam)
    {
        if (!running || !haveTarget) return false;
        var mgr = GameCameraManager.Instance();
        return mgr != null && (CameraBase*)mgr->GetActiveCamera() == cam;
    }

    private void ApplyTarget(CameraBase* cam)
    {
        var c = (Camera*)cam;
        c->DirH = targetH;
        c->DirV = targetV;
        c->InputDeltaH = 0;
        c->InputDeltaV = 0;
        c->InputDeltaHAdjusted = 0;
        c->InputDeltaVAdjusted = 0;
    }

    private void UpdateDetour(CameraBase* cam)
    {
        var mine = false;
        var active = IsActiveCam(cam);
        InputManager* im = null;
        var savedHeld = 0;
        try
        {
            if (active) { DiagLog.UpdCalls++; DiagLog.UpdPreH = ((Camera*)cam)->DirH; DiagLog.UpdPreV = ((Camera*)cam)->DirV; }
            mine = Controls(cam);
            if (mine)
            {
                UpdateCalls++;
                ApplyTarget(cam);
                // Laut Diagnose-Log rechnet das Spiel nur dann keinen Vorlauf-Versatz und keine Glättung auf die
                // Blickrichtung, wenn die rechte Maustaste gehalten wird. Für die Dauer des Kamera-Updates melden
                // wir deshalb "rechte Maustaste gehalten" (Bit 2) und stellen den echten Zustand danach wieder her.
                im = InputManager.Instance();
                if (im != null)
                {
                    savedHeld = im->MouseButtonHoldStateRaw;
                    im->MouseButtonHoldStateRaw = savedHeld | 2;
                }
            }
        }
        catch { }
        updateHook!.Original(cam);
        try
        {
            if (im != null) im->MouseButtonHoldStateRaw = savedHeld;
            if (active) { DiagLog.UpdPostH = ((Camera*)cam)->DirH; DiagLog.UpdPostV = ((Camera*)cam)->DirV; }
            if (mine) ApplyTarget(cam);
        }
        catch { }
    }

    private float YawDetour(CameraBase* cam)
    {
        var active = IsActiveCam(cam);
        var mine = false;
        InputManager* im = null;
        var savedHeld = 0;
        try
        {
            if (active) { DiagLog.YawCalls++; DiagLog.YawIn = ((Camera*)cam)->DirH; }
            mine = Controls(cam);
            if (mine)
            {
                YawCalls++;
                ApplyTarget(cam);
                im = InputManager.Instance();
                if (im != null) { savedHeld = im->MouseButtonHoldStateRaw; im->MouseButtonHoldStateRaw = savedHeld | 2; }
            }
        }
        catch { }
        var yaw = yawHook!.Original(cam);
        try { if (im != null) im->MouseButtonHoldStateRaw = savedHeld; } catch { }
        if (active) DiagLog.YawOut = yaw;
        return yaw;
    }

    private float PitchDetour(CameraBase* cam)
    {
        try { if (Controls(cam)) ApplyTarget(cam); } catch { }
        var pitch = pitchHook!.Original(cam);
        if (IsActiveCam(cam)) DiagLog.PitchOut = pitch;
        return pitch;
    }

    private void ForceLegacy()
    {
        if (!Plugin.Configuration.ActionCamForceLegacy || savedMoveMode != null) return;
        try
        {
            if (Plugin.GameConfig.TryGet(UiControlOption.MoveMode, out uint mode))
            {
                savedMoveMode = mode;
                if (mode != 1) Plugin.GameConfig.Set(UiControlOption.MoveMode, 1u);
            }
        }
        catch (Exception e) { Plugin.Log.Warning($"[Immersify] Legacy-Modus nicht setzbar: {e.Message}"); }
    }

    private void RestoreMoveMode()
    {
        if (savedMoveMode is not { } mode) return;
        savedMoveMode = null;
        try { Plugin.GameConfig.Set(UiControlOption.MoveMode, mode); }
        catch (Exception e) { Plugin.Log.Warning($"[Immersify] Steuerungsmodus nicht wiederherstellbar: {e.Message}"); }
    }

    public void Toggle()
    {
        enabled = !enabled;
        DiagLog.Event += enabled ? "camOn;" : "camOff;";
        if (enabled) ForceLegacy();
        else { Stop(); RestoreMoveMode(); }
        Plugin.Log.Debug($"[Immersify] Action Cam {(enabled ? "an" : "aus")}");
    }

    private void OnUpdate(IFramework framework)
    {
        var cfg = Plugin.Configuration;

        // Umschalttaste (Flanke)
        var key = cfg.ActionCamToggleKey;
        var down = Util.IsKeyDown(key);
        // Im Layout-Editor gehören Tasten wie Alt (frei schieben) dem Editor, nicht der Action Cam
        if (down && !toggleWasDown && cfg.ActionCamFeature && !Util.IsTyping() && !SharedUi.Layout.LayoutHub.Active) Toggle();
        toggleWasDown = down;
        PadButtons(cfg);

        if (!cfg.ActionCamFeature && enabled) { enabled = false; Stop(); RestoreMoveMode(); }
        if (enabled || DiagLog.Recording) EnsureHooks();

        var reason = enabled ? GetPauseReason() : "aus";
        PauseReason = reason;
        var shouldRun = enabled && reason.Length == 0;

        if (shouldRun && !running) Start();
        else if (!shouldRun && running) Stop();

        if (running) Rotate();
        DiagLog.WriteFrame(this, targetH, targetV);
    }

    /// <summary>
    /// Gamecontroller: Zusatztaste + Taste schaltet um (Standard L1 + R3), bei laufender Action Cam wählt die Zieltaste
    /// (Standard R3) das Objekt unter dem Fadenkreuz. Diese Tasten bekommt das Spiel dann nicht (gemeinsamer Gamepad-Baustein).
    /// </summary>
    private void PadButtons(Configuration cfg)
    {
        var strip = GamepadButtonsFlags.None;
        try
        {
            if (!cfg.ActionCamFeature || !cfg.ActionCamPad || SharedUi.Gamepad.MenuActive) return;
            var gp = Plugin.GamepadState;
            var mod = (GamepadButtons)cfg.ActionCamPadToggleMod;
            var btn = (GamepadButtons)cfg.ActionCamPadToggleBtn;
            var tgt = (GamepadButtons)cfg.ActionCamPadTargetBtn;
            var foc = (GamepadButtons)cfg.ActionCamPadFocusBtn;
            // Fokus-Taste gehört der Action Cam nur mit Ziel bzw. aktivem Fokus; sonst bekommt das Spiel sie (L3 = Waffe ziehen)
            var canFocus = running && foc != GamepadButtons.None && (focusId != 0 || Plugin.TargetManager.Target != null);
            if (canFocus) strip |= (GamepadButtonsFlags)foc;
            if (canFocus && gp.Pressed(foc) > 0) ToggleFocus();
            var modHeld = mod == GamepadButtons.None || gp.Raw(mod) > 0;
            if (btn != GamepadButtons.None && modHeld) strip |= (GamepadButtonsFlags)btn;
            if (running && tgt != GamepadButtons.None) strip |= (GamepadButtonsFlags)tgt;

            if (btn != GamepadButtons.None && modHeld && gp.Pressed(btn) > 0)
            {
                if (!Util.IsTyping() && !SharedUi.Layout.LayoutHub.Active) Toggle();
            }
            else if (running && tgt != GamepadButtons.None && gp.Pressed(tgt) > 0)
                TargetUnderCrosshair();
        }
        catch (Exception)
        {
            // ohne Controller
        }
        finally
        {
            SharedUi.Gamepad.SetStrip(strip);
        }
    }

    // ---- Fokus-Modus: Kamera folgt dem Ziel (wie die Zielfixierung des Spiels, die die Action Cam sonst überschreibt) ----
    private ulong focusId;

    public bool Focused => focusId != 0;
    public string FocusName { get; private set; } = "";

    public void ToggleFocus()
    {
        if (focusId != 0)
        {
            focusId = 0;
            FocusName = "";
            return;
        }

        var t = Plugin.TargetManager.Target;
        if (t == null) return;
        focusId = t.GameObjectId;
        FocusName = t.Name.TextValue;
    }

    /// <summary>Aktuelles Fokusziel; wechselt mit dem Ziel des Spielers, endet ohne Ziel.</summary>
    private Dalamud.Game.ClientState.Objects.Types.IGameObject? FocusObject()
    {
        if (focusId == 0) return null;
        var t = Plugin.TargetManager.Target;
        if (t == null || !t.IsValid())
        {
            focusId = 0;
            FocusName = "";
            return null;
        }

        if (t.GameObjectId != focusId)
        {
            focusId = t.GameObjectId;
            FocusName = t.Name.TextValue;
        }

        return t;
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }

    /// <summary>
    /// Kamera waagerecht auf das Fokusziel drehen. Der Zusammenhang zwischen DirH und Blickrichtung wird jeden Frame aus der
    /// Szenenkamera gemessen (Position → LookAt), damit keine Vorzeichen-/Nullpunkt-Annahme nötig ist.
    /// </summary>
    private bool FocusRotate(Camera* cam, Configuration cfg)
    {
        var obj = FocusObject();
        var me = Plugin.ObjectTable.LocalPlayer;
        if (obj == null || me == null) return false;
        ref var sc = ref cam->CameraBase.SceneCamera;
        var view = sc.LookAtVector - sc.Position;
        if (view.X * view.X + view.Z * view.Z < 1e-4f) return false;
        var to = obj.Position - me.Position;
        if (to.X * to.X + to.Z * to.Z < 0.04f) return true; // direkt am Ziel: Richtung unbestimmt, halten
        var viewYaw = MathF.Atan2(view.X, view.Z);
        var offset = Wrap(cam->DirH - viewYaw);
        var want = Wrap(MathF.Atan2(to.X, to.Z) + offset);
        var dt = (float)Math.Clamp(Plugin.Framework.UpdateDelta.TotalSeconds, 0d, 0.1d);
        var k = 1f - MathF.Exp(-Math.Clamp(cfg.ActionCamFocusRate, 1f, 30f) * dt);
        targetH = Wrap(targetH + Wrap(want - targetH) * k);
        return true;
    }

    /// <summary>Objekt unter dem Fadenkreuz als Ziel wählen (wie ein Linksklick dorthin).</summary>
    private static void TargetUnderCrosshair()
    {
        var obj = Plugin.TargetManager.MouseOverTarget;
        if (obj == null)
        {
            var ts = TargetSystem.Instance();
            if (ts != null)
            {
                var c = CrosshairCenter() - ImGui.GetMainViewport().Pos;
                var go = ts->GetMouseOverObject((int)c.X, (int)c.Y);
                if (go != null) obj = Plugin.ObjectTable.CreateObjectReference((nint)go);
            }
        }

        if (obj != null) Plugin.TargetManager.Target = obj;
    }

    private string GetPauseReason()
    {
        var cfg = Plugin.Configuration;
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer == null) return "nicht eingeloggt";
        if (!IsGameForeground()) return "Spiel nicht im Vordergrund";
        if (Util.IsTyping()) return "Texteingabe";
        if (SharedUi.Layout.LayoutHub.Active) return "Layout-Editor offen";

        var free = cfg.ActionCamFreeCursorKey;
        if (Util.IsKeyDown(free)) return "Maus freigegeben (Taste gehalten)";

        var c = Plugin.Condition;
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78])
            return "Zwischensequenz";
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.LoggingOut]) return "Zonenwechsel";
        if (c[ConditionFlag.OccupiedInEvent] || c[ConditionFlag.OccupiedInQuestEvent] || c[ConditionFlag.OccupiedSummoningBell]
            || c[ConditionFlag.Occupied] || c[ConditionFlag.Occupied30] || c[ConditionFlag.Occupied33]
            || c[ConditionFlag.Occupied38] || c[ConditionFlag.Occupied39])
            return "Gespräch/Interaktion";

        if (cfg.ActionCamPauseOnGameWindows)
        {
            var name = FocusedGameWindow();
            if (name != null) return $"Spielfenster offen ({name})";
        }
        if (cfg.ActionCamPauseOnPluginWindows && imguiWindowFocused) return "Plugin-Fenster aktiv";
        return "";
    }

    /// <summary>Name des ersten fokussierten Spielfensters, das Maus braucht (Inventar, Charakter …), sonst null.</summary>
    private static string? FocusedGameWindow()
    {
        var stage = AtkStage.Instance();
        if (stage == null || stage->RaptureAtkUnitManager == null) return null;
        ref var list = ref stage->RaptureAtkUnitManager->AtkUnitManager.FocusedUnitsList;
        var count = Math.Min((int)list.Count, list.Entries.Length);
        for (var i = 0; i < count; i++)
        {
            var unit = list.Entries[i].Value;
            if (unit == null || !unit->IsVisible) continue;
            var name = unit->NameString;
            if (Util.IgnoredFocusAddons.Contains(name)) continue;
            return name;
        }
        return null;
    }

    private void Start()
    {
        CenterCursor();
        haveTarget = false; // beim ersten Frame vom aktuellen Kamerawinkel übernehmen
        LogControlMode();
        if (Plugin.Configuration.ActionCamHideCursor && !cursorHidden)
        {
            Native.ShowCursor(false);
            cursorHidden = true;
        }
        running = true;
    }

    private void Stop()
    {
        focusId = 0;
        FocusName = "";
        if (cursorHidden)
        {
            Native.ShowCursor(true);
            cursorHidden = false;
        }
        running = false;
    }

    private void Rotate()
    {
        if (!TryGetClientCenter(out var cx, out var cy)) return;
        if (!Native.GetCursorPos(out var p)) return;
        var dx = p.X - cx;
        var dy = p.Y - cy;
        Native.SetCursorPos(cx, cy);
        DiagLog.MouseDx = dx; DiagLog.MouseDy = dy;
        var cam = GameCameraManager.Instance() == null ? null : GameCameraManager.Instance()->GetActiveCamera();
        if (cam == null) return;

        if (!haveTarget)
        {
            targetH = cam->DirH;
            targetV = cam->DirV;
            haveTarget = true;
        }

        // Nur die Maus verändert die Soll-Winkel. Was das Spiel selbst dreht (automatische Nachführung beim Laufen,
        // A/D im Legacy-Modus …), wird jeden Frame überschrieben.
        var cfg = Plugin.Configuration;
        var rad = cfg.ActionCamSensitivity * (MathF.PI / 180f); // Grad pro Pixel
        var focusing = FocusRotate(cam, cfg);
        if (!focusing) targetH -= dx * rad * (cfg.ActionCamInvertX ? -1 : 1);
        targetV -= dy * rad * (cfg.ActionCamInvertY ? -1 : 1);

        if (targetH > MathF.PI) targetH -= 2 * MathF.PI;
        else if (targetH < -MathF.PI) targetH += 2 * MathF.PI;
        var lo = MathF.Min(cam->DirVMin, cam->DirVMax);
        var hi = MathF.Max(cam->DirVMin, cam->DirVMax);
        if (hi > lo) targetV = Math.Clamp(targetV, lo, hi);

        // Gamecontroller: rechter Stick dreht die Kamera (das Spiel selbst würde jeden Frame überschrieben)
        if (cfg.ActionCamPad) PadRotate(cfg, focusing);
        if (hi > lo) targetV = Math.Clamp(targetV, lo, hi);

        if (updateHook == null) ApplyTarget((CameraBase*)cam); // Fallback ohne Hooks
    }

    private void PadRotate(Configuration cfg, bool focusing)
    {
        var rs = Plugin.GamepadState.RightStick / 99f;
        var dz = Math.Clamp(SharedUi.Gamepad.Settings.Deadzone, 0.05f, 0.8f);

        float Curve(float v)
        {
            var a = MathF.Abs(v);
            if (a <= dz) return 0f;
            return MathF.Sign(v) * MathF.Pow(MathF.Min(1f, (a - dz) / (1f - dz)), 1.6f);
        }

        var x = focusing ? 0f : Curve(rs.X); // im Fokus-Modus bestimmt das Ziel die Richtung
        var y = Curve(rs.Y);
        if (x == 0f && y == 0f) return;
        var dt = (float)Math.Clamp(Plugin.Framework.UpdateDelta.TotalSeconds, 0d, 0.1d);
        var k = cfg.ActionCamPadSpeed * (MathF.PI / 180f) * dt;
        targetH -= x * k * (cfg.ActionCamPadInvertX ? -1 : 1);
        targetV += y * k * 0.75f * (cfg.ActionCamPadInvertY ? -1 : 1);
        if (targetH > MathF.PI) targetH -= 2 * MathF.PI;
        else if (targetH < -MathF.PI) targetH += 2 * MathF.PI;
    }

    private static void LogControlMode()
    {
        try
        {
            Plugin.GameConfig.TryGet(Dalamud.Game.Config.UiControlOption.MoveMode, out uint move);
            Plugin.GameConfig.TryGet(Dalamud.Game.Config.UiControlOption.KeyboardCameraInterpolationType, out uint kbInterp);
            Plugin.Log.Information($"[Immersify] Action Cam an: MoveMode={move} (0=Standard, 1=Legacy), KeyboardCameraInterpolationType={kbInterp}");
        }
        catch (Exception e)
        {
            Plugin.Log.Debug($"[Immersify] Steuerungsmodus nicht lesbar: {e.Message}");
        }
    }

    private void CenterCursor()
    {
        if (TryGetClientCenter(out var cx, out var cy)) Native.SetCursorPos(cx, cy);
    }

    private nint GameWindow()
    {
        if (hwnd == 0) hwnd = Process.GetCurrentProcess().MainWindowHandle;
        return hwnd;
    }

    private bool IsGameForeground()
    {
        var fg = Native.GetForegroundWindow();
        if (fg == 0) return false;
        Native.GetWindowThreadProcessId(fg, out var pid);
        if (pid != (uint)Environment.ProcessId) return false;
        hwnd = fg;
        return true;
    }

    private bool TryGetClientCenter(out int x, out int y)
    {
        x = y = 0;
        var h = GameWindow();
        if (h == 0 || !Native.GetClientRect(h, out var r)) return false;
        var pt = new Native.POINT { X = (r.Right - r.Left) / 2, Y = (r.Bottom - r.Top) / 2 };
        if (!Native.ClientToScreen(h, ref pt)) return false;
        x = pt.X; y = pt.Y;
        return true;
    }

    private static float CrosshairK => Math.Clamp(Plugin.Configuration.CrosshairScale, 0.5f, 4f);

    private static Vector2 CrosshairCenter()
        => ImGui.GetMainViewport().GetCenter() + new Vector2(Plugin.Configuration.CrosshairOffsetX, Plugin.Configuration.CrosshairOffsetY);

    /// <summary>Bildschirmrechteck des Fadenkreuzes (für den Layout-Editor).</summary>
    public static (Vector2 Pos, Vector2 Size) CrosshairRect()
    {
        var cfg = Plugin.Configuration;
        var half = (cfg.CrosshairGap + cfg.CrosshairSize + cfg.CrosshairThickness) * CrosshairK + 10f;
        return (CrosshairCenter() - new Vector2(half), new Vector2(half * 2f));
    }

    /// <summary>Fadenkreuz an eine Bildschirmposition setzen (Layout-Editor).</summary>
    public static void CrosshairMove(Vector2 pos, bool final)
    {
        // Das Fadenkreuz bleibt immer in der Bildschirmmitte, Verschieben wird ignoriert.
    }

    private nint lastNavWindow;

    /// <summary>
    /// Ermittelt, ob ein Dalamud-/Plugin-Fenster den Fokus hat. Schließt sich das fokussierte Fenster (z. B. die Karte),
    /// gibt ImGui den Fokus an ein anderes offenes Fenster weiter (Minimap, Leisten …). Das zählt nicht als aktiv:
    /// der Fokus wird dann gelöst, damit die Action Cam sofort weiterläuft.
    /// </summary>
    private unsafe void UpdateImGuiFocus()
    {
        var ctx = ImGui.GetCurrentContext();
        var nav = ctx.NavWindow;
        var navPtr = (nint)nav.Handle;
        if (navPtr != lastNavWindow && navPtr != 0 && lastNavWindow != 0)
        {
            var prev = new ImGuiWindowPtr((ImGuiWindow*)lastNavWindow);
            if (!prev.Active && !prev.WasActive && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseDown(ImGuiMouseButton.Right))
            {
                ImGuiP.FocusWindow(default);
                navPtr = 0;
            }
        }
        lastNavWindow = navPtr;
        imguiWindowFocused = navPtr != 0 && ImGui.IsWindowFocused(ImGuiFocusedFlags.AnyWindow);
    }

    private void DrawCrosshair()
    {
        UpdateImGuiFocus();
        var cfg = Plugin.Configuration;
        DrawFocusMarker(cfg);
        // Im Layout-Editor auch ohne laufende Action Cam zeigen, damit es sich platzieren lässt
        if (!(running || SharedUi.Layout.LayoutHub.Active) || !cfg.CrosshairEnabled) return;
        if (SharedUi.Layout.LayoutHub.IsHiddenInEditor("immersify.crosshair")) return;

        // Unter allen Dalamud-/Plugin-Fenstern; über Spielfenstern ausblenden (im Editor dessen Zeichenfläche)
        var (rp, rs) = CrosshairRect();
        if (Util.GameWindowCovers(rp, rp + rs)) return;
        var dl = Util.HudDrawList();
        var c = CrosshairCenter();
        var col = ImGui.ColorConvertFloat4ToU32(cfg.CrosshairColorResolved());
        var outline = ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, cfg.CrosshairColorResolved().W * 0.8f));
        var k = CrosshairK;
        float s = cfg.CrosshairSize * k, g = cfg.CrosshairGap * k, t = cfg.CrosshairThickness * k;

        void Line(Vector2 a, Vector2 b)
        {
            dl.AddLine(a, b, outline, t + 2);
            dl.AddLine(a, b, col, t);
        }

        if (s > 0)
        {
            Line(c + new Vector2(-g - s, 0), c + new Vector2(-g, 0));
            Line(c + new Vector2(g, 0), c + new Vector2(g + s, 0));
            Line(c + new Vector2(0, -g - s), c + new Vector2(0, -g));
            Line(c + new Vector2(0, g), c + new Vector2(0, g + s));
        }
        if (cfg.CrosshairDot)
        {
            dl.AddCircleFilled(c, t + 1, outline);
            dl.AddCircleFilled(c, t * 0.75f, col);
        }
    }

    /// <summary>Kleine Klammern um das Fokusziel (in der Fadenkreuz-Farbe).</summary>
    private void DrawFocusMarker(Configuration cfg)
    {
        if (!running || focusId == 0 || !cfg.ActionCamFocusMarker) return;
        var t = Plugin.TargetManager.Target;
        if (t == null || t.GameObjectId != focusId) return;
        var pos = t.Position + new Vector3(0, MathF.Max(0.5f, t.HitboxRadius) * 0.9f, 0);
        if (!Plugin.GameGui.WorldToScreen(pos, out var sp)) return;
        var r = 18f * SharedUi.Theme.S;
        if (Util.GameWindowCovers(sp - new Vector2(r), sp + new Vector2(r))) return;
        var dl = Util.HudDrawList();
        var col = ImGui.ColorConvertFloat4ToU32(cfg.CrosshairColorResolved());
        var outline = ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, 0.7f));
        var l = r * 0.45f;
        var th = 2f * SharedUi.Theme.S;
        foreach (var (sx, sy) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
        {
            var c = sp + new Vector2(sx * r, sy * r);
            foreach (var w in new[] { th + 2f, th })
            {
                var cc = w > th ? outline : col;
                dl.AddLine(c, c - new Vector2(sx * l, 0), cc, w);
                dl.AddLine(c, c - new Vector2(0, sy * l), cc, w);
            }
        }
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern int ShowCursor(bool show);
        [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetClientRect(nint hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(nint hwnd, ref POINT p);
    }
}
