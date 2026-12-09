using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Linq;
using SharedUi.Layout;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud;

/// <summary>
/// Spiel-Elemente (Original-HUD), die Simplify nicht ersetzt, als Komponenten im gemeinsamen Layout-Editor (Bereich „HUD“):
/// verschieben und skalieren direkt am Addon. Die Liste kommt aus der Tabelle des Spiels für sein eigenes HUD-Layout
/// (<see cref="HudLayoutAddon"/>), Namen aus dem Blatt „Hud“.
///
/// Gespeichert wird im HUD-Layout-Speicher des Spiels (AddonConfig, aktueller Slot 1–4), damit Positionen auch ohne Simplify
/// gelten. Format (gemessen): Eintrag per CRC32(„name_a“), X/Y in Prozent der Bildschirmgröße, bezogen auf einen
/// Ankerpunkt des Elements (ByteValue1 = 0–8: Zeile = /3, Spalte = %3 → 0, ½, 1 der Breite/Höhe), Scale = Addon-Skalierung.
/// Weil die Ankergröße nicht immer der Addon-Größe entspricht (z. B. Aufgabenliste), wird nur die Verschiebung übertragen.
/// </summary>
public static unsafe class NativeLayout
{
    public const string Area = LayoutHub.NativeArea;
    private const string IdPrefix = "simplify.native.";
    private const int MaxDumps = 6;

    private sealed class Native
    {
        public required string Addon;
        public required uint Row;
        public required string Label;
        public Vector2 LastPos;
        public Vector2 LastSize = new(100, 40);
        public float LastScale = 1f;

        /// <summary>Position/Skalierung beim Beginn der Änderung (seit dem letzten Speichern).</summary>
        public Vector2? StartPos;
        public float StartScale = 1f;
        public bool SavePending;
        public bool Registered;
    }

    private static readonly List<Native> Items = new();
    private static readonly List<Func<string, bool>> Exclusions = new();

    /// <summary>Simplify-Gegenstück eines Original-Addons: ersetzt es gerade? / ersetzen ein-aus / umschaltbar?</summary>
    private static readonly Dictionary<string, (Func<bool> Replaced, Action<bool> SetReplaced, Func<bool> CanToggle)> Counterparts = new();

    /// <summary>Von uns ausgeblendete Original-Addons (Schalter „aus“ ohne Simplify-Ersatz).</summary>
    private static readonly HashSet<string> HiddenByUs = new();

    /// <summary>
    /// Simplify-Variante eines Original-Elements anmelden. ist die eine Variante an, ist die andere aus. Der Schalter
    /// am Original im Layout-Editor schaltet beim Einschalten die Simplify-Variante ab; ausschalten blendet nur das Original aus.
    /// </summary>
    public static void AddCounterpart(string addon, Func<bool> replaced, Action<bool> setReplaced, Func<bool>? canToggle = null) =>
        Counterparts[addon] = (replaced, setReplaced, canToggle ?? (() => true));
    private static string? diagDir;
    private static int dumps;
    private static bool wasActive;

    /// <summary>Gerade nicht als Spiel-Element anbieten (z. B. weil Simplify es ersetzt oder ausblendet).</summary>
    public static void AddExclusion(Func<string, bool> excluded) => Exclusions.Add(excluded);

    public static bool Available { get; private set; }

    public static void Init(string? diagnosticsDir)
    {
        diagDir = diagnosticsDir;
        Items.Clear();
        AddExclusion(Game.GameUi.Hides);
        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Hud>();
            var seen = new HashSet<string>();
            foreach (var a in HudLayoutAddon.GetSpan())
            {
                var name = a.AddonName.ToString();
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                var label = "";
                try
                {
                    if (sheet != null && sheet.TryGetRow(a.HudRowId, out var row)) label = row.Unknown0.ExtractText();
                }
                catch (Exception)
                {
                    // Name bleibt leer
                }

                Items.Add(new Native { Addon = name, Row = a.HudRowId, Label = label.Length > 0 ? label : name });
            }

            // Angemeldet wird ein Element erst, wenn sein Addon einmal geladen war (sonst stünden PvP- und alle Jobanzeigen in der Liste)
            RegisterLoaded();
            // Ausgeschaltete Originale verschwinden auch im spieleigenen HUD-Layout
            foreach (var n in Items)
            {
                var name = n.Addon;
                SharedUi.NativeHud.HudLayoutFilter.Hide(name, () => UserHidden(name));
            }
            Available = Items.Count > 0;
            Plugin.Log.Information($"[Simplify] Spiel-Elemente im Layout-Editor: {Items.Count}");
        }
        catch (Exception ex)
        {
            Available = false;
            Plugin.Log.Warning(ex, "[Simplify] Liste der Spiel-Elemente nicht lesbar, Bereich Spiel-UI abgeschaltet");
        }

        Plugin.Framework.Update += OnUpdate;
        Plugin.PluginInterface.UiBuilder.Draw += DrawSamples;
        // Vor dem Zeichnen noch einmal verbergen, sonst blitzen ausgeschaltete Originale beim Ein-/Ausblenden des Spiels kurz auf
        lifecycleAddons = Items.Select(n => n.Addon).ToList();
        NativeHide.Register(lifecycleAddons, OnPreDraw);
    }

    private static List<string> lifecycleAddons = new();

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        var u = (AtkUnitBase*)args.Addon.Address;
        if (u == null || !UserHidden(args.AddonName)) return;
        if (NativeHide.Hide(u, args.AddonName, "nativelayout")) HiddenByUs.Add(args.AddonName);
    }

    public static void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.PluginInterface.UiBuilder.Draw -= DrawSamples;
        NativeHide.Unregister(lifecycleAddons, OnPreDraw);
        foreach (var name in HiddenByUs)
        {
            var u = Unit(name);
            if (u != null) u->IsVisible = true;
        }

        HiddenByUs.Clear();
        foreach (var n in Items)
            if (n.Registered) LayoutHub.Unregister(IdPrefix + n.Addon);
        Items.Clear();
    }

    private static bool Excluded(string addon)
    {
        if (Plugin.Instance?.NativeHud.Replaces(addon) == true) return true;
        foreach (var f in Exclusions)
        {
            try
            {
                if (f(addon)) return true;
            }
            catch (Exception)
            {
                // ignorieren
            }
        }

        return false;
    }

    private static AtkUnitBase* Unit(string addon) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(addon).Address;

    /// <summary>Vom Nutzer im Layout-Editor ausgeschaltet (ohne Simplify-Ersatz)?</summary>
    private static bool UserHidden(string addon)
    {
        var cfg = Plugin.Configuration;
        return cfg.Enabled && cfg.NativeLayoutEnabled && cfg.NativeHidden.Contains(addon) && !Excluded(addon);
    }

    /// <summary>Original-Element ist an (geladen, nicht ersetzt, nicht ausgeschaltet).</summary>
    private static bool Shown(Native n)
    {
        if (!Plugin.Configuration.Enabled || !Plugin.Configuration.NativeLayoutEnabled) return false;
        return Unit(n.Addon) != null && !Excluded(n.Addon) && !Plugin.Configuration.NativeHidden.Contains(n.Addon);
    }

    /// <summary>Original lässt sich hier nicht einschalten, weil Simplify es ersetzt und das nicht umschaltbar ist.</summary>
    private static string? BlockedReason(string addon)
    {
        if (!Excluded(addon)) return null;
        if (Counterparts.TryGetValue(addon, out var c))
        {
            try
            {
                if (c.CanToggle()) return null;
            }
            catch (Exception)
            {
                // als gesperrt behandeln
            }

            return Visibility.CombinedActive ? HudWindow.InCombinedText : "Von Simplify ersetzt";
        }

        return "Von Simplify ersetzt oder ausgeblendet (Einstellungen von Simplify)";
    }

    private static void SetShown(Native n, bool on)
    {
        var cfg = Plugin.Configuration;
        if (on)
        {
            cfg.NativeHidden.Remove(n.Addon);
            // Original an → Simplify-Variante aus
            if (Counterparts.TryGetValue(n.Addon, out var c) && c.CanToggle())
            {
                try
                {
                    if (c.Replaced()) c.SetReplaced(false);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, $"[Simplify] Simplify-Variante von {n.Addon} abschalten");
                }
            }
        }
        else if (!cfg.NativeHidden.Contains(n.Addon))
        {
            cfg.NativeHidden.Add(n.Addon);
        }

        cfg.Save();
    }

    /// <summary>
    /// Beispieldaten für Original-Elemente: im Layout-Editor eine Vorschau im Rechteck des Addons zeichnen,
    /// z. B. eine volle Allianzliste, solange man in keiner Allianz ist.
    /// </summary>
    private static void DrawSamples()
    {
        if (!LayoutHub.Active) return;
        try
        {
            foreach (var n in Items)
            {
                var id = IdPrefix + n.Addon;
                if (!SampleOn(n)) continue;
                if (LayoutHub.IsHiddenInEditor(id) || !Shown(n)) continue;
                if (n.LastSize.X < 4f || n.LastSize.Y < 4f) continue;
                var dl = LayoutHub.OnTopDrawList();
                Game.SampleData.DrawNative(dl, n.Addon, n.Label, n.LastPos, n.LastPos + n.LastSize);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Verbose(ex, "[Simplify] Beispieldaten der Spiel-Elemente");
        }
    }

    /// <summary>Beispieldaten an: für dieses Element oder einen Teil derselben Spiel-Anzeige (z. B. Zielinfo und ihre getrennten Teile).</summary>
    private static bool SampleOn(Native n)
    {
        if (LayoutHub.ShowSample(IdPrefix + n.Addon)) return true;
        foreach (var grp in Game.SampleData.NativeGroups)
        {
            if (Array.IndexOf(grp, n.Addon) < 0) continue;
            foreach (var o in grp)
                if (LayoutHub.ShowSample(IdPrefix + o)) return true;
        }

        return false;
    }

    /// <summary>Panel eines Original-Elements im Layout-Editor (Schalter „Beispieldaten anzeigen“ zeichnet der Editor darüber).</summary>
    private static void DrawNativePanel(Native n)
    {
        SharedUi.Widgets.Hint(Game.SampleData.HasNative(n.Addon)
            ? "Original-Element des Spiels. Mit „Beispieldaten anzeigen“ siehst du eine Vorschau mit Beispielinhalten, auch wenn es gerade leer ist. Position und Größe speichert Simplify im HUD-Layout des Spiels."
            : "Original-Element des Spiels. Position und Größe speichert Simplify im HUD-Layout des Spiels.");
    }

    private static LayoutElement Element(Native n) => new()
    {
        Id = IdPrefix + n.Addon,
        Label = n.Label,
        Area = Area,
        NativeAddon = n.Addon,
        HasSample = Game.SampleData.HasNative(n.Addon),
        DrawSettings = () => DrawNativePanel(n),
        IsVisible = () => Shown(n),
        SetVisible = on => SetShown(n, on),
        BlockedBy = () => BlockedReason(n.Addon),
        GetRect = () =>
        {
            var u = Unit(n.Addon);
            if (u != null)
            {
                n.LastPos = new Vector2(u->X, u->Y);
                var root = u->RootNode;
                if (root != null && root->Width > 0 && root->Height > 0) n.LastSize = new Vector2(root->Width, root->Height) * u->Scale;
                n.LastScale = u->Scale;
            }

            return (n.LastPos, n.LastSize);
        },
        Move = (pos, final) =>
        {
            var u = Unit(n.Addon);
            if (u == null) return;
            BeginChange(n, u);
            u->SetPosition((short)MathF.Round(pos.X), (short)MathF.Round(pos.Y));
            n.LastPos = new Vector2(u->X, u->Y);
            if (final)
            {
                n.SavePending = true;
                Trace($"{n.Addon}: verschoben auf {u->X},{u->Y} (Start {n.StartPos})");
            }
        },
        GetScale = () =>
        {
            var u = Unit(n.Addon);
            return u != null ? u->Scale : n.LastScale;
        },
        SetScale = (s, final) =>
        {
            var u = Unit(n.Addon);
            if (u == null) return;
            var root = u->RootNode;
            BeginChange(n, u);
            u->SetScale(s, true);
            if (final)
            {
                n.SavePending = true;
                Trace($"{n.Addon}: skaliert auf {s:0.###} (Start {n.StartScale:0.###})");
            }
            n.LastScale = s;
            if (root != null) n.LastSize = new Vector2(root->Width, root->Height) * s;
        },
        MinScale = 0.4f,
        MaxScale = 3f,
    };

    private static void BeginChange(Native n, AtkUnitBase* u)
    {
        if (n.StartPos != null) return;
        n.StartPos = new Vector2(u->X, u->Y);
        n.StartScale = u->Scale;
    }

    /// <summary>Eintrag dieses Addons im aktuell gewählten HUD-Layout-Slot des Spiels.</summary>
    private static AddonConfigEntry* SlotEntry(string addon)
    {
        var cfg = AddonConfig.Instance();
        if (cfg == null || !cfg->IsLoaded) return null;
        var set = cfg->ActiveDataSet;
        if (set == null) return null;
        var slot = set->CurrentHudLayout;
        if (slot < 0 || slot > 3) return null;
        var hash = Crc(addon + "_a");
        var entries = set->HudLayoutConfigEntries;
        for (var i = 0; i < 112 && slot * 112 + i < entries.Length; i++)
        {
            var e = (AddonConfigEntry*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref entries[slot * 112 + i]);
            if (e->AddonNameHash == hash && e->HasValue) return e;
        }

        return null;
    }

    /// <summary>
    /// Eintrag des Addons in der aktiven Kopie des HUD-Layouts: liegt im Datensatz zwischen den allgemeinen Einträgen (ab +0x88,
    /// gleiches Format) und den vier Slots, gefunden über den Namens-Hash.
    /// </summary>
    private static AddonConfigEntry* ActiveEntry(string addon)
    {
        var cfg = AddonConfig.Instance();
        if (cfg == null || !cfg->IsLoaded) return null;
        var set = cfg->ActiveDataSet;
        if (set == null) return null;
        var hash = Crc(addon + "_a");
        var start = (byte*)set + 0x88;
        var end = (byte*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref set->HudLayoutConfigEntries[0]);
        for (var p = start; p + sizeof(AddonConfigEntry) <= end; p += sizeof(AddonConfigEntry))
        {
            var c = (AddonConfigEntry*)p;
            if (c->AddonNameHash == hash && c->HasValue) return c;
        }

        return null;
    }

    /// <summary>Verschiebung/Skalierung seit <see cref="Native.StartPos"/> in den HUD-Layout-Speicher des Spiels übertragen.</summary>
    private static void Save(Native n)
    {
        n.SavePending = false;
        var u = Unit(n.Addon);
        if (u == null || n.StartPos == null)
        {
            Trace($"{n.Addon}: nicht gespeichert (Addon {(u == null ? "fehlt" : "da")}, Start {(n.StartPos == null ? "fehlt" : "da")})");
            return;
        }
        var start = n.StartPos.Value;
        var startScale = n.StartScale;
        n.StartPos = null;
        var e = SlotEntry(n.Addon);
        var dev = Device.Instance();
        if (e == null || dev == null || dev->Width == 0 || dev->Height == 0)
        {
            Plugin.Log.Warning($"[Simplify] Spiel-Element {n.Addon}: kein Eintrag im HUD-Layout, Position nur vorübergehend");
            Trace($"{n.Addon}: kein Eintrag im HUD-Layout (Eintrag {(e == null ? "fehlt" : "da")}, Gerät {(dev == null ? "fehlt" : $"{dev->Width}x{dev->Height}")})");
            return;
        }

        var anchor = e->ByteValue1 <= 8 ? e->ByteValue1 : 0;
        var ax = anchor % 3 * 0.5f;
        var ay = anchor / 3 * 0.5f;
        var root = u->RootNode;
        var w = root != null ? root->Width : 0;
        var h = root != null ? root->Height : 0;
        // Immer aus der Addon-Position berechnen (Ankerpunkt in % des Bildschirms). Die frühere Delta-Rechnung ging schief, wenn
        // das Spiel das Addon zwischendurch auf seine Grundposition gesetzt hatte.
        var aw = e->Width > 0 ? e->Width : w;
        var ah = e->Height > 0 ? e->Height : h;
        var before = $"x {e->X:0.###} y {e->Y:0.###} s {e->Scale:0.###}";
        var nx = (u->X + ax * aw * u->Scale) / dev->Width * 100f;
        var ny = (u->Y + ay * ah * u->Scale) / dev->Height * 100f;
        _ = start;
        e->X = nx;
        e->Y = ny;
        if (MathF.Abs(u->Scale - startScale) > 0.0001f && startScale > 0.0001f) e->Scale = MathF.Round(e->Scale * u->Scale / startScale, 2);

        // Aktive Kopie des Layouts (vor den Slots im Datensatz): auf sie setzt das Spiel beim Schließen seines HUD-Layouts ohne
        // Speichern zurück (gefunden per Speichersuche). Mit denselben Werten überschreiben.
        var c = ActiveEntry(n.Addon);
        if (c != null)
        {
            c->X = e->X;
            c->Y = e->Y;
            c->Scale = e->Scale;
        }
        else
        {
            Trace($"{n.Addon}: keine aktive Kopie gefunden");
        }
        var cfg = AddonConfig.Instance();
        var saved = false;
        if (cfg != null)
        {
            ((UserFileManager.UserFileEvent*)cfg)->HasChanges = true;
            // Sofort in die Datei des Spiels schreiben: verwirft der Nutzer Änderungen im Original-HUD-Layout, lädt das Spiel
            // offenbar den gespeicherten Stand neu (Slot und aktive Kopie enthalten unsere Werte, trotzdem springt es zurück).
            try
            {
                ((UserFileManager.UserFileEvent*)cfg)->SaveFile(true);
                saved = true;
            }
            catch (Exception ex)
            {
                Trace($"{n.Addon}: Speichern der Spieldatei fehlgeschlagen: {ex.Message}");
            }
        }

        var msg = $"{n.Addon} gespeichert ({(c != null ? "mit aktiver Kopie" : "ohne Kopie")}{(saved ? ", Datei" : "")}, Slot {cfg->ActiveDataSet->CurrentHudLayout + 1}, Anker {anchor}, Addon {u->X},{u->Y} s {u->Scale:0.###}): {before} → x {e->X:0.###} y {e->Y:0.###} s {e->Scale:0.###}";
        Plugin.Log.Information("[Simplify] Spiel-Element " + msg);
        Trace(msg);
        Watch.Add(n.Addon);
        Plugin.Configuration.NativePositions[n.Addon] = new NativePos
        {
            X = u->X, Y = u->Y, Scale = u->Scale, EntryX = e->X, EntryY = e->Y, Slot = cfg != null ? cfg->ActiveDataSet->CurrentHudLayout : 0,
        };
        Plugin.Configuration.Save();
    }

    /// <summary>
    /// Geladene, nicht ersetzte Spiel-Elemente, die der Editor nicht vollständig bedienen kann (nicht angemeldet oder ohne Eintrag im
    /// HUD-Layout-Speicher). Leer = unser Editor kann das spieleigene HUD-Layout ersetzen.
    /// </summary>
    public static List<string> Missing()
    {
        var list = new List<string>();
        if (!Available) { list.Add("Liste der Spiel-Elemente"); return list; }
        RegisterLoaded();
        foreach (var n in Items)
        {
            if (Unit(n.Addon) == null || Excluded(n.Addon)) continue;
            if (!n.Registered || SlotEntry(n.Addon) == null) list.Add($"{n.Label} ({n.Addon})");
        }

        return list;
    }

    private static int registerTick;

    /// <summary>Gespeicherte Elemente dieser Sitzung: beim Öffnen des Original-HUD-Layouts wird ihr Zustand protokolliert.</summary>
    private static readonly HashSet<string> Watch = new();

    /// <summary>Protokoll fürs Speichern nativer Elemente: logs\nativesave_&lt;Datum&gt;.txt.</summary>
    internal static void Trace(string line)
    {
        if (diagDir == null) return;
        try
        {
            Directory.CreateDirectory(diagDir);
            File.AppendAllText(Path.Combine(diagDir, $"nativesave_{DateTime.Now:yyyyMMdd}.txt"), $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Protokoll darf nicht stören
        }
    }

    /// <summary>Zustand der gespeicherten Elemente (Addon und Eintrag) ins Protokoll, z. B. beim Öffnen/Schließen des Original-HUD-Layouts.</summary>
    internal static void TraceWatched(string when)
    {
        foreach (var name in Watch)
        {
            var u = Unit(name);
            var e = SlotEntry(name);
            var c = ActiveEntry(name);
            Trace($"[{when}] {name}: Addon {(u == null ? "fehlt" : $"{u->X},{u->Y} s {u->Scale:0.###}")} | Eintrag {(e == null ? "fehlt" : $"x {e->X:0.###} y {e->Y:0.###} s {e->Scale:0.###}")} | Kopie {(c == null ? "fehlt" : $"x {c->X:0.###} y {c->Y:0.###} s {c->Scale:0.###}")}" + OtherSets(name));
        }
    }

    /// <summary>
    /// Nach dem Schließen des Original-HUD-Layouts: das Spiel setzt dabei von uns verschobene Elemente auf ihre Grundposition
    /// (aus der Uld-Datei) zurück, obwohl Slot und aktive Kopie unsere Werte enthalten. Solange der Slot-Eintrag noch unseren Stand
    /// hat (also im Original nichts anderes gespeichert wurde), stellen wir Position und Skalierung wieder her.
    /// </summary>
    public static void RestoreAfterGameLayout(string when)
    {
        var map = Plugin.Configuration.NativePositions;
        if (map.Count == 0) return;
        var cfg = AddonConfig.Instance();
        if (cfg == null || !cfg->IsLoaded || cfg->ActiveDataSet == null) return;
        List<string>? drop = null;
        foreach (var (addon, p) in map)
        {
            var u = Unit(addon);
            if (u == null) continue;
            var e = SlotEntry(addon);
            if (e == null) continue;
            if (cfg->ActiveDataSet->CurrentHudLayout != p.Slot || MathF.Abs(e->X - p.EntryX) > 0.05f || MathF.Abs(e->Y - p.EntryY) > 0.05f)
            {
                // Im Original anders gespeichert oder anderer Slot: der Stand des Spiels gilt
                (drop ??= new()).Add(addon);
                Trace($"[{when}] {addon}: Eintrag geändert (x {e->X:0.###} y {e->Y:0.###}, Slot {cfg->ActiveDataSet->CurrentHudLayout + 1}), eigene Position verworfen");
                continue;
            }

            var changed = false;
            if (MathF.Abs(u->Scale - p.Scale) > 0.001f)
            {
                u->SetScale(p.Scale, true);
                changed = true;
            }

            if (u->X != p.X || u->Y != p.Y)
            {
                Trace($"[{when}] {addon}: vom Spiel auf {u->X},{u->Y} gesetzt, wiederhergestellt {p.X},{p.Y}");
                u->SetPosition(p.X, p.Y);
                changed = true;
            }

            if (changed)
            {
                var n = Items.Find(i => i.Addon == addon);
                if (n != null) n.LastPos = new Vector2(u->X, u->Y);
            }
        }

        if (drop == null) return;
        foreach (var a in drop) map.Remove(a);
        Plugin.Configuration.Save();
    }

    /// <summary>Werte des Addons in den übrigen Datensätzen von AddonConfig (fürs Protokoll).</summary>
    private static string OtherSets(string addon)
    {
        var cfg = AddonConfig.Instance();
        if (cfg == null || !cfg->IsLoaded) return "";
        var hash = Crc(addon + "_a");
        var sb = new StringBuilder();
        var di = 0;
        foreach (var ds in cfg->DataSets)
        {
            var d = ds.Value;
            if (d != null && d != cfg->ActiveDataSet)
            {
                sb.Append($" | Satz{di} „{d->Name}“ Slot {d->CurrentHudLayout}:");
                var entries = d->HudLayoutConfigEntries;
                var slot = d->CurrentHudLayout is >= 0 and < 4 ? d->CurrentHudLayout : 0;
                for (var i = 0; i < 112; i++)
                    if (entries[slot * 112 + i].AddonNameHash == hash) sb.Append($" x {entries[slot * 112 + i].X:0.###} y {entries[slot * 112 + i].Y:0.###}");
                var conf = d->ConfigEntries;
                for (var i = 0; i < conf.Length; i++)
                    if (conf[i].AddonNameHash == hash) sb.Append($" Kopie[{i}] x {conf[i].X:0.###} y {conf[i].Y:0.###}");
            }

            di++;
        }

        return sb.ToString();
    }

    private static void RegisterLoaded()
    {
        foreach (var n in Items)
        {
            if (n.Registered || Unit(n.Addon) == null) continue;
            n.Registered = true;
            LayoutHub.Register(Element(n));
        }
    }

    private static void OnUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        if (++registerTick % 30 == 0) RegisterLoaded();
        foreach (var n in Items)
            if (n.SavePending) Save(n);


        // Ausgeschaltete Originale ausblenden (wie NativeHud: das Spiel blendet Addons gelegentlich selbst wieder ein)
        foreach (var n in Items)
        {
            var u = Unit(n.Addon);
            if (u == null)
            {
                HiddenByUs.Remove(n.Addon);
                NativeHide.Forget(n.Addon, "nativelayout");
                continue;
            }

            if (UserHidden(n.Addon))
            {
                if (NativeHide.Hide(u, n.Addon, "nativelayout")) HiddenByUs.Add(n.Addon);
            }
            else
            {
                NativeHide.Release(u, n.Addon, "nativelayout");
                if (HiddenByUs.Remove(n.Addon))
                    u->IsVisible = true;
            }
        }

        var active = LayoutHub.Active;
        if (active && !wasActive && diagDir != null && dumps < MaxDumps)
        {
            dumps++;
            try
            {
                Dump();
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "[Simplify] Messdatei Spiel-Elemente");
            }
        }

        wasActive = active;
    }

    // ---- Messdatei: Addon-Positionen neben den Einträgen im HUD-Layout-Speicher des Spiels ----

    private static readonly uint[] CrcTable = BuildCrc();

    private static uint[] BuildCrc()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }

        return t;
    }

    private static uint Crc(string s)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in Encoding.UTF8.GetBytes(s)) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static string Entry(AddonConfigEntry* e) =>
        $"hash {e->AddonNameHash:X8} x {e->X:0.###} y {e->Y:0.###} s {e->Scale:0.###} flags {e->ElementFlags:X} w {e->Width} h {e->Height} b {e->ByteValue1}/{e->ByteValue2}/{e->ByteValue3} a {e->Alpha} val {(e->HasValue ? 1 : 0)} open {(e->IsOpen ? 1 : 0)}";

    /// <summary>
    /// Sucht weitere Kopien des HUD-Layouts im Speicher (das Spiel setzt beim Schließen seines HUD-Layouts auf einen
    /// älteren Stand zurück, der nicht in den Slots steht). Sucht den Namens-Hash der Menüleiste und der Zieldetails ab AddonConfig,
    /// Datensatz und Agent des HUD-Layouts, zwei Zeigerebenen tief, nur mit geschütztem Lesen. Ergebnis: logs\nativescan_*.txt.
    /// </summary>
    public static void ScanForCopies()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Simplify Speichersuche {DateTime.Now:yyyy-MM-dd HH:mm:ss} Version {Plugin.VersionString}");
        var cfg = AddonConfig.Instance();
        var set = cfg != null ? cfg->ActiveDataSet : null;
        var am = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentModule.Instance();
        var agent = am == null ? null : am->GetAgentByInternalId(FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentId.HudLayout);
        var names = new[] { "_MainCommand", "_TargetInfoMainTarget", "_ToDoList" };
        var hashes = new uint[names.Length];
        for (var i = 0; i < names.Length; i++) hashes[i] = Crc(names[i] + "_a");

        var known = new HashSet<nint>();
        if (set != null)
        {
            var entries = set->HudLayoutConfigEntries;
            for (var i = 0; i < entries.Length; i++)
                known.Add((nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref entries[i]));
        }

        sb.AppendLine($"# AddonConfig {(nint)cfg:X} Datensatz {(nint)set:X} Agent {(nint)agent:X}, Eintragsgröße {sizeof(AddonConfigEntry)}");
        var visited = new HashSet<nint>();
        var hits = 0;

        // Alter Stand der Menüleiste, auf den das Spiel zurücksetzt (99,792 % / 99,63 %, bzw. 1595/1025 px)
        var patterns = new (string Name, byte[] Bytes, int Step)[]
        {
            ("Menüleiste alt %", Concat(BitConverter.GetBytes(99.79167f), BitConverter.GetBytes(99.62963f)), 4),
            ("Menüleiste alt % (gerundet)", Concat(BitConverter.GetBytes(99.792f), BitConverter.GetBytes(99.63f)), 4),
            ("Menüleiste px float", Concat(BitConverter.GetBytes(1595f), BitConverter.GetBytes(1025f)), 4),
            ("Menüleiste px short", Concat(BitConverter.GetBytes((short)1595), BitConverter.GetBytes((short)1025)), 2),
        };

        static byte[] Concat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            a.CopyTo(r, 0);
            b.CopyTo(r, a.Length);
            return r;
        }

        void SearchPatterns(nint start, byte[] data, string path)
        {
            foreach (var (pname, bytes, step) in patterns)
            {
                for (var off = 0; off + bytes.Length <= data.Length; off += step)
                {
                    var ok = true;
                    for (var i = 0; i < bytes.Length && ok; i++)
                    {
                        // Floats nur in den ersten zwei Nachkommastellen vergleichen: oberste Bytes müssen passen
                        if (step == 4 && (i % 4) == 0) continue;
                        ok = data[off + i] == bytes[i];
                    }

                    if (!ok) continue;
                    var hex = BitConverter.ToString(data, Math.Max(0, off - 8), Math.Min(32, data.Length - Math.Max(0, off - 8)));
                    sb.AppendLine($"[{pname}] @ {start + off:X} ({path} +{off:X}) | {hex}");
                    if (++hits > 400) return;
                }
            }
        }

        void Search(nint start, byte[] data, string path)
        {
            SearchPatterns(start, data, path);
            for (var off = 0; off + 16 <= data.Length; off += 4)
            {
                var v = BitConverter.ToUInt32(data, off);
                for (var k = 0; k < hashes.Length; k++)
                {
                    if (v != hashes[k]) continue;
                    var addr = start + off;
                    var isSlot = known.Contains(addr);
                    var x = BitConverter.ToSingle(data, off + 4);
                    var y = BitConverter.ToSingle(data, off + 8);
                    var sc = off + 12 + 4 <= data.Length ? BitConverter.ToSingle(data, off + 12) : float.NaN;
                    var hex = BitConverter.ToString(data, off, Math.Min(32, data.Length - off));
                    sb.AppendLine($"{names[k]} @ {addr:X} ({path} +{off:X}){(isSlot ? " [Slot]" : "")}: f4 {x:0.###} f8 {y:0.###} fC {sc:0.###} | {hex}");
                    if (++hits > 400) return;
                }
            }
        }

        byte[]? Read(nint addr, int size)
        {
            foreach (var sz in new[] { size, 0x4000, 0x1000, 0x200 })
            {
                if (sz > size) continue;
                if (Dalamud.SafeMemory.ReadBytes(addr, sz, out var b)) return b;
            }

            return null;
        }

        void Walk(nint root, string path, int depth, int rootSize)
        {
            if (root == 0 || visited.Count > 5000 || !visited.Add(root) || hits > 400) return;
            var data = Read(root, rootSize);
            if (data == null) return;
            Search(root, data, path);
            if (depth <= 0) return;
            var scanLen = Math.Min(data.Length, depth >= 2 ? 0x1000 : 0x400);
            for (var off = 0; off + 8 <= scanLen; off += 8)
            {
                var p = (nint)BitConverter.ToInt64(data, off);
                if (p < 0x10000 || p > 0x7FFF_FFFF_FFFF || (p & 7) != 0) continue;
                Walk(p, $"{path}+{off:X}->", depth - 1, depth > 1 ? 0x4000 : 0x10000);
            }
        }

        try
        {
            if (set != null) Walk((nint)set, "Datensatz", 0, 0x40000);
            if (cfg != null)
            {
                var di = 0;
                foreach (var ds in cfg->DataSets)
                {
                    var d = ds.Value;
                    sb.AppendLine($"# Datensatz {di}: {(nint)d:X}{(d == set ? " (aktiv)" : "")} „{(d != null ? d->Name.ToString() : "")}“ Slot {(d != null ? d->CurrentHudLayout : -1)}");
                    if (d != null && d != set) Walk((nint)d, $"Datensatz{di}", 0, 0xDC50);
                    di++;
                }

                if (cfg->TempDataPtr != 0) Walk(cfg->TempDataPtr, "TempData", 0, (int)Math.Clamp(cfg->TempDataBytesWritten, 0x100u, 0x40000u));
            }

            Walk((nint)cfg, "AddonConfig", 2, 0x1000);
            Walk((nint)agent, "Agent", 2, 0x10000);
            var screen = Unit("_HudLayoutScreen");
            if (screen != null) Walk((nint)screen, "_HudLayoutScreen", 2, 0x1000);
            var mc = Unit("_MainCommand");
            if (mc != null) Walk((nint)mc, "_MainCommand", 1, 0x1000);
            var fw = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
            var ui = fw != null ? fw->GetUIModule() : null;
            if (ui != null) Walk((nint)ui, "UIModule", 2, 0x4000);
            var atk = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkModule.Instance();
            if (atk != null) Walk((nint)atk, "RaptureAtkModule", 1, 0x10000);
        }
        catch (Exception ex)
        {
            sb.AppendLine("Fehler: " + ex);
        }

        sb.AppendLine($"# Treffer: {hits}, Bereiche: {visited.Count}");
        foreach (var name in names)
        {
            var u = Unit(name);
            if (u != null) sb.AppendLine($"# {name}: Addon {u->X},{u->Y} s {u->Scale:0.###}");
        }

        if (diagDir == null) return;
        Directory.CreateDirectory(diagDir);
        var file = Path.Combine(diagDir, $"nativescan_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(file, sb.ToString());
        Plugin.Log.Information($"[Simplify] Speichersuche: {file}");
    }

    /// <summary>Messdatei auf Wunsch (/simplify nativedump).</summary>
    public static void DumpNow()
    {
        try { Dump(); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "[Simplify] Messdatei Spiel-Elemente"); }
        try { ScanForCopies(); }
        catch (Exception ex) { Plugin.Log.Warning(ex, "[Simplify] Speichersuche"); }
    }

    private static void Dump()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Simplify Messdatei Spiel-Elemente {DateTime.Now:yyyy-MM-dd HH:mm:ss} Version {Plugin.VersionString}");
        var dev = Device.Instance();
        if (dev != null) sb.AppendLine($"# Bildschirm {dev->Width}x{dev->Height}");
        var cfg = AddonConfig.Instance();
        var set = cfg != null ? cfg->ActiveDataSet : null;
        sb.AppendLine($"# AddonConfig {(cfg == null ? "fehlt" : $"geladen {cfg->IsLoaded}")} Datensatz {(set == null ? "fehlt" : $"„{set->Name}“ HUD-Layout {set->CurrentHudLayout}")}");
        sb.AppendLine("# Addon | Hud-Zeile | Name | Addon x y Skalierung Breite Höhe sichtbar | crc(name_a) | Eintrag per Name (Index im Datensatz) | Eintrag im aktuellen HUD-Layout-Slot (gleicher Hash)");

        var slotBase = set != null ? set->CurrentHudLayout * 112 : 0;
        foreach (var n in Items)
        {
            var u = Unit(n.Addon);
            var addonText = u == null ? "nicht geladen" : $"{u->X} {u->Y} {u->Scale:0.###} {(u->RootNode != null ? u->RootNode->Width : 0)} {(u->RootNode != null ? u->RootNode->Height : 0)} {(u->IsVisible ? 1 : 0)}";
            var crc = Crc(n.Addon + "_a");
            var byName = "";
            if (cfg != null)
            {
                var e = cfg->GetConfigEntryByAddonName(n.Addon);
                if (e != null)
                {
                    var idx = -1L;
                    if (set != null)
                    {
                        var start = (byte*)set + 0x88;
                        var off = (byte*)e - start;
                        if (off >= 0 && off % sizeof(AddonConfigEntry) == 0) idx = off / sizeof(AddonConfigEntry);
                    }

                    byName = $"[{idx}] {Entry(e)}";
                }
            }

            var slot = "";
            if (set != null)
            {
                var entries = set->HudLayoutConfigEntries;
                for (var i = 0; i < 112 && slotBase + i < entries.Length; i++)
                {
                    var e = (AddonConfigEntry*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref entries[slotBase + i]);
                    if (e->AddonNameHash == crc || e->AddonNameHash == ~crc)
                    {
                        slot = $"[{i}] {Entry(e)}";
                        break;
                    }
                }
            }

            sb.AppendLine($"{n.Addon} | {n.Row} | {n.Label} | {addonText} | {crc:X8} | {byName} | {slot}");
        }

        if (set != null)
        {
            sb.AppendLine("# Alle Einträge des aktuellen HUD-Layout-Slots:");
            var entries = set->HudLayoutConfigEntries;
            for (var i = 0; i < 112 && slotBase + i < entries.Length; i++)
            {
                var e = (AddonConfigEntry*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref entries[slotBase + i]);
                sb.AppendLine($"{i} {Entry(e)}");
            }
        }

        // Übrige Einträge des Datensatzes (ConfigEntries): möglicherweise die aktuell angewandte Kopie des HUD-Layouts
        if (set != null)
        {
            sb.AppendLine("# ConfigEntries (nicht leer):");
            var ce = set->ConfigEntries;
            for (var i = 0; i < ce.Length; i++)
            {
                var e = (AddonConfigEntry*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref ce[i]);
                if (e->AddonNameHash == 0 && !e->HasValue) continue;
                var who = "";
                foreach (var n in Items)
                {
                    if (e->AddonNameHash == Crc(n.Addon + "_a")) who = n.Addon + "_a";
                    else if (e->AddonNameHash == Crc(n.Addon)) who = n.Addon;
                    else if (e->AddonNameHash == Crc(n.Addon.ToLowerInvariant())) who = n.Addon + " (klein)";
                    if (who.Length > 0) break;
                }

                sb.AppendLine($"{i} {Entry(e)} {who}");
            }

            sb.AppendLine("# Alle Slots (1–4) für die Menüleiste und die Zieldetails:");
            var entries = set->HudLayoutConfigEntries;
            foreach (var name in new[] { "_MainCommand", "_TargetInfoMainTarget" })
            {
                var crc = Crc(name + "_a");
                for (var i = 0; i < entries.Length; i++)
                {
                    var e = (AddonConfigEntry*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref entries[i]);
                    if (e->AddonNameHash == crc) sb.AppendLine($"{name} [{i}] Slot {i / 112 + 1}: {Entry(e)}");
                }
            }
        }

        Directory.CreateDirectory(diagDir!);
        var file = Path.Combine(diagDir!, $"nativelayout_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        File.WriteAllText(file, sb.ToString());
        Plugin.Log.Information($"[Simplify] Messdatei Spiel-Elemente: {file}");
    }
}
