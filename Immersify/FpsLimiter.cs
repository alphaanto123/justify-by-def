using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Immersify;

/// <summary>Situationen, in denen die Bildrate begrenzt werden kann.</summary>
public enum FpsSituation
{
    NpcDialog,
    QuestEvent,
    Cutscene,
    Combat,
    Crafting,
    BardPerformance,
    DutiesAny,
    DutiesHighEnd,
    DutyRecorder,
    GPose,
    InsideEstate,
    IslandSanctuary,
}

/// <summary>Regel je Situation: an/aus und Ziel-Bildrate.</summary>
[Serializable]
public class FpsRule
{
    public bool Enabled { get; set; }
    public int Fps { get; set; } = 30;
}

/// <summary>
/// Eigener Bildratenbegrenzer: wartet in jedem Framework-Update so lange, bis die Ziel-Bildzeit erreicht ist.
/// Es wird keine Spieleinstellung verändert. Entladen oder ein Absturz des Plugins hinterlässt daher nichts,
/// das wiederhergestellt werden müsste: Ohne das Plugin läuft das Spiel einfach mit seiner normalen Rate.
/// </summary>
public sealed class FpsLimiter : IDisposable
{
    public const int MinFps = 5;
    public const int MaxFps = 240;

    /// <summary>Reihenfolge und Beschriftung (deutsch, Loc übersetzt) der Situationen in der Oberfläche.</summary>
    public static readonly (FpsSituation Id, string Label, string? Hint)[] Situations =
    {
        (FpsSituation.NpcDialog, "NPC-Dialoge", "Normale Gespräche mit NPCs (Textfenster und Antwortauswahl)."),
        (FpsSituation.Cutscene, "Zwischensequenzen", "Abgespielte Zwischensequenzen."),
        (FpsSituation.QuestEvent, "Ereignisse (Quest/NPC)", "Solange das Spiel dich in einem Ereignis festhält, z. B. Quest-Abgabe, Händler, Sammelstelle."),
        (FpsSituation.BardPerformance, "Musizieren", "Barden-Vorstellung (Instrument spielen)."),
        (FpsSituation.Combat, "Kampf", null),
        (FpsSituation.Crafting, "Handwerk", null),
        (FpsSituation.DutiesAny, "Inhalte – alle", "Jede Instanz (Dungeons, Prüfungen, Raids …)."),
        (FpsSituation.DutiesHighEnd, "Inhalte – High End", "Nur Extrem-/Savage-/Ultimate-Inhalte."),
        (FpsSituation.DutyRecorder, "Inhaltsaufzeichnung", "Wiedergabe einer Inhaltsaufzeichnung."),
        (FpsSituation.GPose, "Gruppenposen-Modus", null),
        (FpsSituation.InsideEstate, "In einem Haus", "Innerhalb eines Hauses, einer Wohnung oder eines Zimmers."),
        (FpsSituation.IslandSanctuary, "Inselparadies", null),
    };

    public static Dictionary<FpsSituation, FpsRule> DefaultRules()
    {
        var d = new Dictionary<FpsSituation, FpsRule>();
        foreach (var s in Situations)
            d[s.Id] = new FpsRule { Enabled = s.Id is FpsSituation.NpcDialog or FpsSituation.Cutscene, Fps = 30 };
        return d;
    }

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

    private bool timerRaised;
    private long lastFrame;
    private long holdUntil;        // Nachlaufzeit: Begrenzung bleibt bis hierhin bestehen
    private int holdFps;
    private uint highEndTerritory = uint.MaxValue;
    private bool highEndCached;

    // Anzeige im Einstellungsfenster
    public int CurrentLimit { get; private set; }
    public FpsSituation? CurrentSituation { get; private set; }
    public float MeasuredFps { get; private set; }
    private long fpsWindowStart;
    private int fpsFrames;

    public FpsLimiter()
    {
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        SetTimerResolution(false);
    }

    private void OnUpdate(IFramework framework)
    {
        try { Tick(); }
        catch (Exception ex)
        {
            // Lieber ohne Begrenzung weiterlaufen als das Spiel aufzuhalten
            CurrentLimit = 0;
            SetTimerResolution(false);
            Plugin.Log.Error(ex, "[Immersify] Bildratenbegrenzer");
        }
    }

    private void Tick()
    {
        var cfg = Plugin.Configuration;
        var now = Stopwatch.GetTimestamp();
        MeasureFps(now);

        var (limit, situation) = cfg.FpsLimitEnabled ? Evaluate(cfg) : (0, null);
        if (limit > 0)
        {
            holdFps = limit;
            holdUntil = now + (long)(Stopwatch.Frequency * Math.Clamp(cfg.FpsLimitReleaseMs, 0, 5000) / 1000.0);
            CurrentSituation = situation;
        }
        else if (cfg.FpsLimitEnabled && holdFps > 0 && now < holdUntil && !Loading())
        {
            limit = holdFps; // kurz weiter begrenzen, damit es zwischen zwei Textzeilen nicht hin und her springt
        }
        else
        {
            holdFps = 0;
            CurrentSituation = null;
        }

        CurrentLimit = limit;
        if (limit <= 0)
        {
            SetTimerResolution(false);
            lastFrame = now;
            return;
        }

        SetTimerResolution(true);
        var period = Stopwatch.Frequency / Math.Clamp(limit, MinFps, MaxFps);
        var target = lastFrame + period;
        if (lastFrame == 0 || now >= target)
        {
            lastFrame = now; // schon zu spät (oder erster Frame): nicht warten, neu ausrichten
            return;
        }

        WaitUntil(target);
        lastFrame = target;
    }

    private static void WaitUntil(long target)
    {
        var freq = (double)Stopwatch.Frequency;
        while (true)
        {
            var remainingMs = (target - Stopwatch.GetTimestamp()) * 1000.0 / freq;
            if (remainingMs <= 0) return;
            if (remainingMs > 2.0) Thread.Sleep((int)(remainingMs - 1.5));
            else if (remainingMs > 0.3) Thread.Yield();
            else Thread.SpinWait(50);
        }
    }

    private void SetTimerResolution(bool on)
    {
        if (on == timerRaised) return;
        try
        {
            if (on) timeBeginPeriod(1);
            else timeEndPeriod(1);
        }
        catch (Exception) { /* nur Genauigkeit */ }
        timerRaised = on;
    }

    private void MeasureFps(long now)
    {
        if (fpsWindowStart == 0) fpsWindowStart = now;
        fpsFrames++;
        var elapsed = (now - fpsWindowStart) / (double)Stopwatch.Frequency;
        if (elapsed >= 0.5)
        {
            MeasuredFps = (float)(fpsFrames / elapsed);
            fpsFrames = 0;
            fpsWindowStart = now;
        }
    }

    private static bool Loading() =>
        Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51];

    /// <summary>Niedrigste Ziel-Bildrate aller gerade zutreffenden, eingeschalteten Situationen (0 = keine).</summary>
    private (int Fps, FpsSituation? Situation) Evaluate(Configuration cfg)
    {
        if (!Plugin.ClientState.IsLoggedIn || Loading()) return (0, null);

        var best = 0;
        FpsSituation? which = null;
        foreach (var (id, _, _) in Situations)
        {
            if (!cfg.FpsRules.TryGetValue(id, out var rule) || !rule.Enabled) continue;
            if (!IsActive(id)) continue;
            var fps = Math.Clamp(rule.Fps, MinFps, MaxFps);
            if (best == 0 || fps < best)
            {
                best = fps;
                which = id;
            }
        }

        return (best, which);
    }

    private bool IsActive(FpsSituation s)
    {
        var c = Plugin.Condition;
        switch (s)
        {
            case FpsSituation.NpcDialog:
                if (AddonVisible("Talk")) return true;
                // Antwortauswahl während eines Gesprächs
                return (c[ConditionFlag.OccupiedInQuestEvent] || c[ConditionFlag.OccupiedInEvent])
                       && (AddonVisible("SelectString") || AddonVisible("SelectIconString") || AddonVisible("CutSceneSelectString"));
            case FpsSituation.QuestEvent:
                return c[ConditionFlag.OccupiedInQuestEvent] || c[ConditionFlag.OccupiedInEvent];
            case FpsSituation.Cutscene:
                return c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.OccupiedInCutSceneEvent];
            case FpsSituation.Combat:
                return c[ConditionFlag.InCombat];
            case FpsSituation.Crafting:
                return c[ConditionFlag.Crafting] || c[ConditionFlag.ExecutingCraftingAction];
            case FpsSituation.BardPerformance:
                return c[ConditionFlag.Performing];
            case FpsSituation.DutiesAny:
                return InDuty();
            case FpsSituation.DutiesHighEnd:
                return InDuty() && IsHighEndTerritory();
            case FpsSituation.DutyRecorder:
                return c[ConditionFlag.DutyRecorderPlayback];
            case FpsSituation.GPose:
                return Plugin.ClientState.IsGPosing;
            case FpsSituation.InsideEstate:
                return IsInsideHouse();
            case FpsSituation.IslandSanctuary:
                return IsOnIsland();
            default:
                return false;
        }
    }

    private static bool InDuty()
    {
        var c = Plugin.Condition;
        return c[ConditionFlag.BoundByDuty] || c[ConditionFlag.BoundByDuty56] || c[ConditionFlag.BoundByDuty95];
    }

    private bool IsHighEndTerritory()
    {
        uint t = Plugin.ClientState.TerritoryType;
        if (t != highEndTerritory)
        {
            highEndTerritory = t;
            highEndCached = false;
            var row = Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(t);
            if (row is { } tt && tt.ContentFinderCondition.ValueNullable is { } cfc)
                highEndCached = cfc.HighEndDuty;
        }

        return highEndCached;
    }

    private static unsafe bool IsInsideHouse()
    {
        var hm = HousingManager.Instance();
        return hm != null && hm->IsInside();
    }

    private static unsafe bool IsOnIsland()
    {
        var mji = MJIManager.Instance();
        return mji != null && mji->IsPlayerInSanctuary;
    }

    private static unsafe bool AddonVisible(string name)
    {
        var mgr = RaptureAtkUnitManager.Instance();
        if (mgr == null) return false;
        var u = mgr->GetAddonByName(name);
        return u != null && u->IsVisible;
    }
}
