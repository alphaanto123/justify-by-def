using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace Immersify;

/// <summary>
/// Prüft jeden Frame die Haltetaste und setzt Control.IsWalking (bzw. IsWalkingDuringAutorun),
/// solange die Taste gedrückt ist. Beim Loslassen wird der vorherige Zustand wiederhergestellt.
/// </summary>
public sealed unsafe class WalkController : IDisposable
{
    private bool active;          // wir greifen gerade ein
    private bool savedWalking;    // Zustand vor dem Drücken
    private bool savedWalkingAutorun;

    public bool IsActive => Plugin.Configuration.Mode == HoldMode.Run ? runHeld : active;

    // Modus „Rennen“: standardmäßig gehen, mit gehaltener Taste rennen
    private bool runModeOn;       // wir steuern gerade Gehen/Rennen dauerhaft
    private bool runHeld;         // Taste gerade gehalten (rennen)
    private bool runSavedWalking, runSavedWalkingAuto; // Zustand vor dem Einschalten des Modus

    private const uint SprintActionId = 3;
    private bool keyWasDown;
    private long lastTapMs = -100000;
    private bool sprintTriggered;   // nach Doppeltipp bis zum Loslassen nicht gehen
    private long pendingDumpAt;

    // Autorun übernimmt Rennen/Sprint: wird Autorun eingeschaltet, während gerannt wird, läuft er rennend weiter.
    private bool autorunWas, autorunLatched, restoreAfterAutorun;
    private long lastRunningMs = -100000;

    private static bool AutorunActive()
    {
        try { return FFXIVClientStructs.FFXIV.Client.Game.Control.InputManager.IsAutoRunning(); }
        catch { return false; }
    }

    private void UpdateAutorunLatch(bool running)
    {
        var now = Environment.TickCount64;
        if (running) lastRunningMs = now;
        var auto = Plugin.Configuration.Enabled && AutorunActive();
        // kurze Nachsicht: Autorun-Taste und Loslassen von Shift fallen oft ins selbe Bild
        if (auto && !autorunWas && now - lastRunningMs <= 200) autorunLatched = true;
        if (!auto && autorunLatched)
        {
            autorunLatched = false;
            if (restoreAfterAutorun)
            {
                var ctrl = Control.Instance();
                if (ctrl != null) { ctrl->IsWalking = tapWalking; ctrl->IsWalkingDuringAutorun = tapWalkingAuto; }
            }
        }
        if (!auto) restoreAfterAutorun = false;
        autorunWas = auto;

        // Im Modus „Gehen“: nach einem Sprint im Autorun rennend halten
        if (autorunLatched && restoreAfterAutorun && Plugin.Configuration.Mode != HoldMode.Run)
        {
            var ctrl = Control.Instance();
            if (ctrl != null && ctrl->IsWalkingDuringAutorun) ctrl->IsWalkingDuringAutorun = false;
        }
    }
    private string pendingReason = "Doppeltipp-Sprint";
    private int lastRejected, rejectDumps;

    public WalkController()
    {
        ShiftFilter.Start();
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        ShiftFilter.Stop();
        Release();
        StopRunMode();
    }

    private void OnUpdate(IFramework framework)
    {
        var cfg = Plugin.Configuration;
        var loggedIn = Plugin.ClientState.IsLoggedIn && Plugin.ObjectTable.LocalPlayer != null;
        if (cfg.Enabled && cfg.Mode == HoldMode.Run && loggedIn)
        {
            if (active) Release();
            UpdateRunMode();
            return;
        }

        StopRunMode();
        UpdateAutorunLatch(sprintTriggered);
        HandleDoubleTap();
        var want = !sprintTriggered && ShouldHold();
        if (want && !active) Press();
        else if (!want && active) Release();
        else if (want && active) Apply(); // falls das Spiel den Wert zwischendurch zurücksetzt
    }

    private bool ShouldHold()
    {
        var cfg = Plugin.Configuration;
        if (!cfg.Enabled) return false;
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer == null) return false;

        var key = cfg.HoldKey;
        if (!Util.IsHoldKeyDown(key)) return false;

        // Während eines aktiven Eingriffs nicht wegen Tippen abbrechen – sonst flackert es.
        if (!active && cfg.IgnoreWhileTyping && IsTyping()) return false;

        if (!active && cfg.IgnoreWithOtherModifiers && !IsModifier(key, VirtualKey.CONTROL) && !IsModifier(key, VirtualKey.MENU))
        {
            if (Util.IsKeyDown(VirtualKey.CONTROL) || Util.IsKeyDown(VirtualKey.MENU)) return false;
        }
        return true;
    }

    private bool tapWalking, tapWalkingAuto; // Zustand vor dem ersten Tipp

    private void HandleDoubleTap()
    {
        var cfg = Plugin.Configuration;
        var key = cfg.HoldKey;
        var down = cfg.Enabled && Util.IsHoldKeyDown(key);
        var ctrl = Control.Instance();
        if (down && !keyWasDown)
        {
            var now = Environment.TickCount64;
            if (cfg.DoubleTapSprint && now - lastTapMs <= cfg.DoubleTapWindowMs
                && !(cfg.IgnoreWhileTyping && IsTyping())
                && Plugin.ClientState.IsLoggedIn && Plugin.ObjectTable.LocalPlayer != null)
            {
                // Laufenden Geh-Eingriff beenden, ohne zurückzusetzen – nach dem Loslassen stellen wir tapWalking wieder her.
                active = false;
                sprintTriggered = true;
                lastTapMs = -100000;
                TrySprint();
                SprintIpc.NotifySprint();
                if (ShiftFilter.IsShift(key)) pendingDumpAt = now + 400; // Diagnose: Tastenfolge kurz danach festhalten
                Plugin.Log.Debug($"[Immersify] Doppeltipp: Sprint, rennen bis Loslassen (vorher gehen={tapWalking})");
            }
            else
            {
                lastTapMs = now;
                if (ctrl != null && !active)
                {
                    tapWalking = ctrl->IsWalking;
                    tapWalkingAuto = ctrl->IsWalkingDuringAutorun;
                }
            }
        }

        if (sprintTriggered && ctrl != null)
        {
            if (down)
            {
                // Solange nach dem Doppeltipp gehalten wird: rennen erzwingen.
                if (ctrl->IsWalking) ctrl->IsWalking = false;
                if (ctrl->IsWalkingDuringAutorun) ctrl->IsWalkingDuringAutorun = false;
            }
            else if (Plugin.Configuration.Mode == HoldMode.Run || !autorunLatched)
            {
                ctrl->IsWalking = tapWalking;
                ctrl->IsWalkingDuringAutorun = tapWalkingAuto;
            }
            else
            {
                // Autorun läuft, während gesprintet wurde: weiter rennen, bis der Autorun endet (UpdateAutorunLatch stellt dann zurück).
                restoreAfterAutorun = true;
            }
        }
        // Ein Shift-Druck, während dessen eine andere Taste kam (Shift+Taste, Maus-Makro), zählt nicht als erster Tipp.
        if (!down && keyWasDown && ShiftFilter.IsShift(key) && ShiftFilter.PressWasCombo) lastTapMs = -100000;
        if (!down) sprintTriggered = false;
        keyWasDown = down;

        // Diagnose: verworfene (künstliche/eingespielte) Shift-Drücke einige Male protokollieren
        var nowMs = Environment.TickCount64;
        if (ShiftFilter.Rejected != lastRejected)
        {
            lastRejected = ShiftFilter.Rejected;
            if (rejectDumps < 3 && pendingDumpAt == 0) { rejectDumps++; pendingDumpAt = nowMs + 400; pendingReason = "künstliches/eingespieltes Shift verworfen"; }
        }
        if (pendingDumpAt != 0 && nowMs >= pendingDumpAt)
        {
            ShiftFilter.Dump(pendingReason);
            pendingDumpAt = 0;
            pendingReason = "Doppeltipp-Sprint";
        }
    }

    private void UpdateRunMode()
    {
        var ctrl = Control.Instance();
        if (ctrl == null) return;
        if (!runModeOn)
        {
            runSavedWalking = ctrl->IsWalking;
            runSavedWalkingAuto = ctrl->IsWalkingDuringAutorun;
            runModeOn = true;
        }

        // Doppeltipp-Sprint funktioniert auch hier; er rennt ohnehin, solange die Taste gehalten wird.
        HandleDoubleTap();
        runHeld = ShouldHoldRun();
        UpdateAutorunLatch(runHeld || sprintTriggered);
        var walk = !runHeld && !sprintTriggered && !autorunLatched;
        if (ctrl->IsWalking != walk) ctrl->IsWalking = walk;
        if (ctrl->IsWalkingDuringAutorun != walk) ctrl->IsWalkingDuringAutorun = walk;
    }

    /// <summary>Taste gehalten (mit denselben Ausnahmen wie beim Gehen per Taste)?</summary>
    private bool ShouldHoldRun()
    {
        var cfg = Plugin.Configuration;
        var key = cfg.HoldKey;
        if (!Util.IsHoldKeyDown(key)) return false;
        if (!runHeld && cfg.IgnoreWhileTyping && IsTyping()) return false;
        if (!runHeld && cfg.IgnoreWithOtherModifiers && !IsModifier(key, VirtualKey.CONTROL) && !IsModifier(key, VirtualKey.MENU)
            && (Util.IsKeyDown(VirtualKey.CONTROL) || Util.IsKeyDown(VirtualKey.MENU))) return false;
        return true;
    }

    /// <summary>Modus „Rennen“ verlassen (ausgeschaltet, anderer Modus, ausgeloggt): vorherigen Zustand wiederherstellen.</summary>
    private void StopRunMode()
    {
        if (!runModeOn) return;
        runModeOn = false;
        runHeld = false;
        var ctrl = Control.Instance();
        if (ctrl == null) return;
        ctrl->IsWalking = runSavedWalking;
        ctrl->IsWalkingDuringAutorun = runSavedWalkingAuto;
    }

    private static void TrySprint()
    {
        var am = ActionManager.Instance();
        if (am == null) return;
        var status = am->GetActionStatus(ActionType.Action, SprintActionId);
        if (status != 0)
        {
            Plugin.Log.Debug($"[Immersify] Sprint nicht verfügbar (Status {status})");
            return;
        }
        am->UseAction(ActionType.Action, SprintActionId);
    }

    private static bool IsModifier(VirtualKey key, VirtualKey modifier) => modifier switch
    {
        VirtualKey.CONTROL => key is VirtualKey.CONTROL or VirtualKey.LCONTROL or VirtualKey.RCONTROL,
        VirtualKey.MENU => key is VirtualKey.MENU or VirtualKey.LMENU or VirtualKey.RMENU,
        _ => key == modifier,
    };

    private static bool IsTyping() => Util.IsTyping();

    private void Press()
    {
        var ctrl = Control.Instance();
        if (ctrl == null) return;
        savedWalking = ctrl->IsWalking;
        savedWalkingAutorun = ctrl->IsWalkingDuringAutorun;
        active = true;
        Apply();
    }

    private void Apply()
    {
        var ctrl = Control.Instance();
        if (ctrl == null) return;
        var walk = Plugin.Configuration.Mode == HoldMode.Walk || !savedWalking;
        var walkAuto = Plugin.Configuration.Mode == HoldMode.Walk || !savedWalkingAutorun;
        if (ctrl->IsWalking != walk) ctrl->IsWalking = walk;
        if (ctrl->IsWalkingDuringAutorun != walkAuto) ctrl->IsWalkingDuringAutorun = walkAuto;
    }

    private void Release()
    {
        if (!active) return;
        active = false;
        var ctrl = Control.Instance();
        if (ctrl == null) return;
        ctrl->IsWalking = savedWalking;
        ctrl->IsWalkingDuringAutorun = savedWalkingAutorun;
    }
}
