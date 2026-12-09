using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud;

/// <summary>
/// Gemeinsames Verbergen von Spiel-Addons. IsVisible=false allein reicht nicht: beim Schließen spielt das Spiel eine
/// Ausblend-Animation (Hide mit Übergang), in der das Addon kurz wieder zu sehen ist (z. B. Zielinfo beim Abwählen).
/// Solange wir ein Addon verbergen, wird der Übergang abgeschaltet (DisableHideTransition) und nach Show/Hide sofort
/// wieder verborgen. Zusätzlich Messprotokoll logs\targetflicker_*.txt beim Zielwechsel.
/// </summary>
public static unsafe class NativeHide
{
    /// <summary>Lifecycle-Ereignisse, bei denen verborgene Addons erneut verborgen werden.</summary>
    public static readonly AddonEvent[] Events =
    {
        AddonEvent.PreDraw, AddonEvent.PreShow, AddonEvent.PostShow, AddonEvent.PreHide, AddonEvent.PostHide,
        AddonEvent.PostUpdate, AddonEvent.PostRequestedUpdate,
    };

    private static readonly Dictionary<string, bool> savedTransition = new();
    private static readonly Dictionary<string, HashSet<string>> owners = new();

    public static void Register(IEnumerable<string> addons, IAddonLifecycle.AddonEventDelegate handler)
    {
        foreach (var e in Events) Plugin.AddonLifecycle.RegisterListener(e, addons, handler);
    }

    public static void Unregister(IEnumerable<string> addons, IAddonLifecycle.AddonEventDelegate handler)
    {
        foreach (var e in Events) Plugin.AddonLifecycle.UnregisterListener(e, addons, handler);
    }

    /// <summary>Verbergen und Ausblend-Übergang abschalten. Gibt true zurück, wenn das Addon sichtbar war.</summary>
    /// <summary>Für die Diagnose: wer verbirgt dieses Addon gerade?</summary>
    public static string OwnersOf(string name)
        => owners.TryGetValue(name, out var set) && set.Count > 0 ? string.Join("+", set) : "";

    /// <summary>Für die Diagnose: alle von uns verborgenen Addons mit Besitzern.</summary>
    public static string DescribeOwners()
        => string.Join(", ", owners.Where(kv => kv.Value.Count > 0).Select(kv => $"{kv.Key}={string.Join("+", kv.Value)}"));

    public static bool Hide(AtkUnitBase* addon, string name, string owner)
    {
        if (addon == null) return false;
        if (!owners.TryGetValue(name, out var set)) owners[name] = set = new HashSet<string>();
        set.Add(owner);
        if (!savedTransition.ContainsKey(name))
            savedTransition[name] = addon->DisableHideTransition;
        addon->DisableHideTransition = true;
        if (!addon->IsVisible) return false;
        addon->IsVisible = false;
        return true;
    }

    /// <summary>Unser Verbergen endet: Übergangs-Einstellung des Spiels wiederherstellen.</summary>
    public static void Release(AtkUnitBase* addon, string name, string owner)
    {
        if (!owners.TryGetValue(name, out var set) || !set.Remove(owner) || set.Count > 0) return;
        owners.Remove(name);
        if (savedTransition.Remove(name, out var v) && addon != null)
            addon->DisableHideTransition = v;
    }

    /// <summary>Addon ist entladen: gemerkten Zustand dieses Besitzers verwerfen.</summary>
    public static void Forget(string name, string owner)
    {
        if (!owners.TryGetValue(name, out var set) || !set.Remove(owner) || set.Count > 0) return;
        owners.Remove(name);
        savedTransition.Remove(name);
    }

    /// <summary>Beim Entladen des Plugins: Übergänge aller noch verborgenen Addons zurücksetzen.</summary>
    public static void RestoreAll()
    {
        foreach (var (name, v) in savedTransition)
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (a != null) a->DisableHideTransition = v;
        }
        savedTransition.Clear();
        owners.Clear();
    }

    // ---------------------------------------------------------------- Diagnose
    private static readonly string[] DiagAddons = { "_TargetInfo", "_TargetInfoMainTarget", "_TargetInfoCastBar", "_TargetInfoBuffDebuff", "_FocusTargetInfo" };
    private static string? diagDir;
    private static ulong lastTarget = ulong.MaxValue;
    private static int framesLeft, filesWritten, frame;
    private static StringBuilder? log;

    public static void InitDiagnostics(string dir)
    {
        diagDir = dir;
        Plugin.Framework.Update += OnUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreShow, DiagAddons, OnDiagEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreHide, DiagAddons, OnDiagEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostHide, DiagAddons, OnDiagEvent);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, DiagAddons, OnDiagEvent);
    }

    public static void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreShow, DiagAddons, OnDiagEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreHide, DiagAddons, OnDiagEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostHide, DiagAddons, OnDiagEvent);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, DiagAddons, OnDiagEvent);
        Flush();
        RestoreAll();
    }

    private static void OnDiagEvent(AddonEvent type, AddonArgs args)
    {
        if (log == null) return;
        if (type == AddonEvent.PreDraw)
        {
            var a = (AtkUnitBase*)args.Addon.Address;
            if (a == null || !a->IsVisible) return;
            log.AppendLine($"  [{frame}] {args.AddonName} PreDraw (sichtbar beim Zeichnen) {State(a)}");
            return;
        }

        log.AppendLine($"  [{frame}] {args.AddonName} {type} {State((AtkUnitBase*)args.Addon.Address)}");
    }

    private static void OnUpdate(IFramework fw)
    {
        frame++;
        var t = Game.GameServices.Instance?.Targets.Target?.GameObjectId ?? 0;
        if (t != lastTarget)
        {
            var first = lastTarget == ulong.MaxValue;
            lastTarget = t;
            if (!first && framesLeft == 0 && filesWritten < 3)
            {
                log = new StringBuilder();
                log.AppendLine($"{DateTime.Now:HH:mm:ss.fff} Zielwechsel → {(t == 0 ? "kein Ziel" : t.ToString("X"))}, Simplify verbirgt: " +
                               string.Join(", ", Array.ConvertAll(DiagAddons, n => $"{n}={Game.GameUi.Hides(n)}")));
                framesLeft = 90;
            }
        }

        if (log == null) return;
        foreach (var n in DiagAddons)
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(n).Address;
            log.AppendLine($"[{frame}] {n}: {(a == null ? "nicht geladen" : State(a))}");
        }

        if (--framesLeft <= 0) Flush();
    }

    private static string State(AtkUnitBase* a)
    {
        if (a == null) return "null";
        var r = a->RootNode;
        return $"vis {(a->IsVisible ? 1 : 0)} state {a->VisibilityState} applied {a->AppliedVisibilityState} flags 0x{a->VisibilityFlags:X} alpha {a->Alpha} " +
               $"noTrans {(a->DisableHideTransition ? 1 : 0)} root {(r == null ? "-" : $"{(r->IsVisible() ? 1 : 0)}/{r->Alpha_2}")}";
    }

    private static void Flush()
    {
        if (log == null) return;
        var text = log.ToString();
        log = null;
        framesLeft = 0;
        if (diagDir == null) return;
        try
        {
            Directory.CreateDirectory(diagDir);
            File.WriteAllText(Path.Combine(diagDir, $"targetflicker_{DateTime.Now:yyyyMMdd_HHmmss}_{filesWritten}.txt"), text);
            filesWritten++;
        }
        catch (Exception)
        {
            // Protokoll darf nicht stören
        }
    }
}
