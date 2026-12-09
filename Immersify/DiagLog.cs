using System;
using System.Globalization;
using System.IO;
using System.Text;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Config;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using GameCameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;

namespace Immersify;

/// <summary>
/// Diagnose-Aufnahme: schreibt pro Frame Kamerawinkel, Mausbewegung, Eingabequelle, Tasten und Hook-Daten
/// als CSV in den Ordner "logs" neben dem Plugin-Projekt. Ein-/Ausschalten mit /immersify log.
/// </summary>
public static unsafe class DiagLog
{
    public static bool Recording { get; private set; }
    public static string? CurrentFile { get; private set; }
    private static StreamWriter? writer;
    private static long startMs, frame;
    private const int MaxSeconds = 60;

    // Von den Hooks gesetzt (gelten für den letzten Spiel-Frame)
    public static int InputSrcOrig = -1, InputSrcRet = -1, InputSrcCalls;
    public static float UpdPreH = float.NaN, UpdPostH = float.NaN, UpdPreV = float.NaN, UpdPostV = float.NaN;
    public static int UpdCalls;
    public static float YawIn = float.NaN, YawOut = float.NaN, PitchOut = float.NaN;
    public static int YawCalls;
    // Von der Action Cam gesetzt
    public static int MouseDx, MouseDy;
    public static string Event = "";

    public static string LogDir()
    {
        // prebuilt\Immersify.dll -> <Projekt>\logs ; bin\x64\Release\... -> ebenfalls Projektordner suchen
        var dir = Plugin.PluginInterface.AssemblyLocation.Directory;
        for (var d = dir; d != null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Immersify.sln"))) return Path.Combine(d.FullName, "logs");
        }
        return Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "logs");
    }

    public static void Toggle()
    {
        if (Recording) Stop("manuell beendet");
        else Start();
    }

    public static void Start()
    {
        try
        {
            var dir = LogDir();
            Directory.CreateDirectory(dir);
            CurrentFile = Path.Combine(dir, $"camera_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            writer = new StreamWriter(CurrentFile, false, new UTF8Encoding(false)) { AutoFlush = false };
            Plugin.GameConfig.TryGet(UiControlOption.MoveMode, out uint move);
            Plugin.GameConfig.TryGet(UiControlOption.KeyboardCameraInterpolationType, out uint kb);
            writer.WriteLine($"# Immersify {Plugin.VersionString}, MoveMode={move}, KeyboardCameraInterpolationType={kb}, Empfindlichkeit={Plugin.Configuration.ActionCamSensitivity}");
            writer.WriteLine("# Hook-Spalten (inSrc*, upd*, yaw*) beziehen sich auf den vorherigen Spiel-Frame.");
            writer.WriteLine("ms,frame,camOn,running,pause,mouseDx,mouseDy,targetH,targetV,dirH,dirV,inDH,inDV,inDHadj,inDVadj,ctrlMode,inSrcOrig,inSrcRet,inSrcCalls,updCalls,updPreH,updPostH,updPreV,updPostV,yawCalls,yawIn,yawOut,pitchOut,playerRot,W,A,S,D,Q,E,LMB,RMB,heldMouse,walking,event");
            startMs = Environment.TickCount64;
            frame = 0;
            Recording = true;
            Plugin.Chat.Print($"[Immersify] Diagnose-Aufnahme läuft (max. {MaxSeconds} s): {CurrentFile}");
        }
        catch (Exception e)
        {
            Plugin.Chat.PrintError($"[Immersify] Aufnahme nicht möglich: {e.Message}");
            writer = null;
            Recording = false;
        }
    }

    public static void Stop(string reason)
    {
        if (!Recording) return;
        Recording = false;
        try { writer?.Flush(); writer?.Dispose(); } catch { }
        writer = null;
        Plugin.Chat.Print($"[Immersify] Diagnose-Aufnahme beendet ({reason}, {frame} Frames).");
    }

    private static string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.#####", CultureInfo.InvariantCulture);
    private static int K(VirtualKey k) => Plugin.KeyState.IsVirtualKeyValid(k) && Plugin.KeyState[k] ? 1 : 0;

    /// <summary>Am Ende jedes Framework-Updates aufrufen.</summary>
    public static void WriteFrame(ActionCamController cam, float targetH, float targetV)
    {
        if (!Recording || writer == null) return;
        var ms = Environment.TickCount64 - startMs;
        if (ms > MaxSeconds * 1000) { Stop("Zeitlimit"); return; }
        try
        {
            float dirH = float.NaN, dirV = float.NaN, idh = float.NaN, idv = float.NaN, idha = float.NaN, idva = float.NaN;
            var ctrl = -1;
            var mgr = GameCameraManager.Instance();
            var c = mgr == null ? null : mgr->GetActiveCamera();
            if (c != null)
            {
                dirH = c->DirH; dirV = c->DirV;
                idh = c->InputDeltaH; idv = c->InputDeltaV; idha = c->InputDeltaHAdjusted; idva = c->InputDeltaVAdjusted;
                ctrl = (int)c->ControlMode;
            }
            var rot = Plugin.ObjectTable.LocalPlayer?.Rotation ?? float.NaN;
            var im = InputManager.Instance();
            var held = im == null ? -1 : im->MouseButtonHoldStateRaw;
            var control = Control.Instance();
            var walking = control != null && control->IsWalking ? 1 : 0;

            var sb = new StringBuilder(256);
            sb.Append(ms).Append(',').Append(frame++).Append(',')
              .Append(cam.Enabled ? 1 : 0).Append(',').Append(cam.Running ? 1 : 0).Append(',')
              .Append('"').Append(cam.PauseReason.Replace("\"", "'")).Append("\",")
              .Append(MouseDx).Append(',').Append(MouseDy).Append(',')
              .Append(F(targetH)).Append(',').Append(F(targetV)).Append(',')
              .Append(F(dirH)).Append(',').Append(F(dirV)).Append(',')
              .Append(F(idh)).Append(',').Append(F(idv)).Append(',').Append(F(idha)).Append(',').Append(F(idva)).Append(',')
              .Append(ctrl).Append(',')
              .Append(InputSrcOrig).Append(',').Append(InputSrcRet).Append(',').Append(InputSrcCalls).Append(',')
              .Append(UpdCalls).Append(',').Append(F(UpdPreH)).Append(',').Append(F(UpdPostH)).Append(',').Append(F(UpdPreV)).Append(',').Append(F(UpdPostV)).Append(',')
              .Append(YawCalls).Append(',').Append(F(YawIn)).Append(',').Append(F(YawOut)).Append(',').Append(F(PitchOut)).Append(',')
              .Append(F(rot)).Append(',')
              .Append(K(VirtualKey.W)).Append(',').Append(K(VirtualKey.A)).Append(',').Append(K(VirtualKey.S)).Append(',').Append(K(VirtualKey.D)).Append(',')
              .Append(K(VirtualKey.Q)).Append(',').Append(K(VirtualKey.E)).Append(',')
              .Append(K(VirtualKey.LBUTTON)).Append(',').Append(K(VirtualKey.RBUTTON)).Append(',')
              .Append(held).Append(',').Append(walking).Append(',').Append(Event);
            writer.WriteLine(sb.ToString());
            if (frame % 120 == 0) writer.Flush();
        }
        catch (Exception e)
        {
            Plugin.Log.Warning($"[Immersify] Diagnose-Zeile fehlgeschlagen: {e.Message}");
        }
        finally
        {
            InputSrcOrig = InputSrcRet = -1; InputSrcCalls = 0;
            UpdCalls = 0; UpdPreH = UpdPostH = UpdPreV = UpdPostV = float.NaN;
            YawCalls = 0; YawIn = YawOut = PitchOut = float.NaN;
            MouseDx = MouseDy = 0; Event = "";
        }
    }
}
