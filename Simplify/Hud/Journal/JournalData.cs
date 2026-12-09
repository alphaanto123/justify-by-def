using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace Simplify.Hud.Journal;

/// <summary>Belohnung eines Auftrags (Gegenstand oder Währung).</summary>
public sealed record JournalReward(uint ItemId, string Name, uint Icon, int Count, bool Optional);

/// <summary>Eintrag in der Journal-Liste (laufend oder abgeschlossen).</summary>
public sealed class JournalQuest
{
    /// <summary>Quest-Id ohne 0x10000 (bzw. Leve-Id bei Freibriefen).</summary>
    public ushort Id { get; init; }
    public bool IsLeve { get; init; }
    public string Name { get; init; } = "";
    public string Genre { get; init; } = "";
    /// <summary>Oberer Abschnitt (Hauptszenario, Nebenaufträge …) für die Gruppierung.</summary>
    public string Section { get; init; } = "";
    public uint SectionId { get; init; }
    /// <summary>Kategorie (z. B. „Nebenaufträge (La Noscea)“), für abgeschlossene Aufträge.</summary>
    public string Category { get; init; } = "";
    public uint CategoryId { get; init; }
    public uint GenreIcon { get; init; }
    public int Level { get; init; }
    public bool IsMsq { get; init; }
    public bool Tracked { get; set; }
    /// <summary>Im Spiel-Journal ausgeblendet (QuestWork.IsHidden).</summary>
    public bool GameHidden { get; set; }
    /// <summary>Schlüssel für eigene Ausblendungen („q123“ / „l45“).</summary>
    public string Key => (IsLeve ? "l" : "q") + Id;
    /// <summary>Ausgeblendet (im Spiel oder im Simplify-Journal).</summary>
    public bool Hidden => GameHidden || Plugin.Configuration.Journal.HiddenQuests.Contains(Key);
    public bool Completed { get; init; }
    public byte Sequence { get; init; }
    public ushort SortKey { get; init; }
    public string NameLower { get; init; } = "";
}

/// <summary>Details eines Auftrags für die rechte Seite (wird beim Auswählen erzeugt und zwischengespeichert).</summary>
public sealed class JournalDetail
{
    public string Location { get; init; } = "";
    public List<QuestStep> Steps { get; init; } = new();
    public List<string> Log { get; init; } = new();
    public List<JournalReward> Rewards { get; init; } = new();
    public uint Gil { get; init; }
    public uint MapId { get; init; }
    public uint TerritoryId { get; init; }
    public bool CanCancel { get; init; }
    public string Description { get; init; } = "";
}

/// <summary>
/// Liest das Auftragsjournal: laufende Aufträge aus QuestManager.NormalQuests / LeveQuests, verfolgte aus TrackedQuests,
/// abgeschlossene über das Quest-Sheet (einmal je Sitzung, dann aus dem Zwischenspeicher). Texte (Beschreibung, Verlauf, Ziele)
/// stehen in quest/xxx/&lt;Schlüssel&gt; (…_SEQ_nn, …_TODO_nn).
/// </summary>
public static unsafe class JournalData
{
    public static List<JournalQuest> Active { get; private set; } = new();
    private static List<JournalQuest>? completed;
    private static DateTime nextRefresh = DateTime.MinValue;
    private static DateTime completedStamp = DateTime.MinValue;
    private static readonly Dictionary<(ushort, bool, byte), JournalDetail> DetailCache = new();
    private static readonly Dictionary<ushort, List<(string Key, string Text)>> TextCache = new();

    /// <summary>Laufende Aufträge neu einlesen, höchstens alle 500 ms.</summary>
    public static void Refresh(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && now < nextRefresh) return;
        nextRefresh = now.AddMilliseconds(500);
        try
        {
            Active = ReadActive();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Journal konnte nicht gelesen werden");
        }
    }

    /// <summary>Abgeschlossene Aufträge (Ergebnis wird 30 s zwischengespeichert).</summary>
    public static List<JournalQuest> Completed
    {
        get
        {
            if (completed == null || DateTime.UtcNow - completedStamp > TimeSpan.FromSeconds(30))
            {
                try
                {
                    completed = ReadCompleted();
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "[Simplify] Abgeschlossene Aufträge nicht lesbar");
                    completed ??= new List<JournalQuest>();
                }

                completedStamp = DateTime.UtcNow;
            }

            return completed;
        }
    }

    private static List<JournalQuest> ReadActive()
    {
        var list = new List<JournalQuest>();
        var qm = QuestManager.Instance();
        if (qm == null) return list;

        var tracked = new HashSet<(bool Leve, int Index)>();
        foreach (var t in qm->TrackedQuests)
            if (t.QuestType is 1 or 2)
                tracked.Add((t.QuestType == 2, t.Index));

        var sheet = Plugin.DataManager.GetExcelSheet<Quest>();
        var normal = qm->NormalQuests;
        for (var i = 0; i < normal.Length; i++)
        {
            ref var w = ref normal[i];
            if (w.QuestId == 0) continue;
            if (!sheet.TryGetRow(0x10000u + w.QuestId, out var q)) continue;
            var entry = FromQuest(q, w.QuestId, false, w.Sequence);
            entry.Tracked = tracked.Contains((false, i));
            entry.GameHidden = w.IsHidden;
            list.Add(entry);
        }

        var leveSheet = Plugin.DataManager.GetExcelSheet<Leve>();
        var leves = qm->LeveQuests;
        for (var i = 0; i < leves.Length; i++)
        {
            ref var w = ref leves[i];
            if (w.LeveId == 0) continue;
            if (!leveSheet.TryGetRow(w.LeveId, out var lv)) continue;
            var name = lv.Name.ExtractText();
            list.Add(new JournalQuest
            {
                Id = w.LeveId,
                IsLeve = true,
                Name = name,
                NameLower = name.ToLowerInvariant(),
                Genre = lv.LeveAssignmentType.IsValid ? lv.LeveAssignmentType.Value.Name.ExtractText() : "",
                Section = Loc("Freibriefe"),
                SectionId = 1000,
                GenreIcon = lv.LeveAssignmentType.IsValid ? (uint)Math.Max(0, lv.LeveAssignmentType.Value.Icon) : 0,
                Level = lv.ClassJobLevel,
                Sequence = w.Sequence,
                Tracked = tracked.Contains((true, i)),
                GameHidden = w.IsHidden,
            });
        }

        // Hauptszenario zuerst, dann nach Abschnitt, Stufe, Name
        list.Sort(Compare);
        return list;
    }

    private static int Compare(JournalQuest a, JournalQuest b)
    {
        if (a.IsMsq != b.IsMsq) return a.IsMsq ? -1 : 1;
        var c = a.SectionId.CompareTo(b.SectionId);
        if (c != 0) return c;
        c = a.Level.CompareTo(b.Level);
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
    }

    private static List<JournalQuest> ReadCompleted()
    {
        var list = new List<JournalQuest>();
        var sheet = Plugin.DataManager.GetExcelSheet<Quest>();
        foreach (var q in sheet)
        {
            if (q.RowId < 0x10000 || q.Name.IsEmpty) continue;
            var id = (ushort)(q.RowId - 0x10000);
            if (!QuestManager.IsQuestComplete(id)) continue;
            list.Add(FromQuest(q, id, true, 0xFF));
        }

        // Nach Abschnitt/Kategorie, dann in Story-Reihenfolge (SortKey) bzw. Stufe
        list.Sort((a, b) =>
        {
            var c = a.SectionId.CompareTo(b.SectionId);
            if (c != 0) return c;
            c = a.CategoryId.CompareTo(b.CategoryId);
            if (c != 0) return c;
            c = a.Level.CompareTo(b.Level);
            if (c != 0) return c;
            c = a.SortKey.CompareTo(b.SortKey);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
        return list;
    }

    private static JournalQuest FromQuest(Quest q, ushort id, bool done, byte seq)
    {
        string genre = "", category = "", section = "";
        uint sectionId = 999, categoryId = 999, icon = 0;
        if (q.JournalGenre.IsValid)
        {
            var g = q.JournalGenre.Value;
            genre = g.Name.ExtractText();
            icon = (uint)Math.Max(0, g.Icon);
            if (g.JournalCategory.IsValid)
            {
                var c = g.JournalCategory.Value;
                category = c.Name.ExtractText();
                categoryId = c.RowId;
                if (c.JournalSection.IsValid)
                {
                    section = c.JournalSection.Value.Name.ExtractText();
                    sectionId = c.JournalSection.Value.RowId;
                }
            }
        }

        if (section.Length == 0) section = genre.Length > 0 ? genre : Loc("Sonstige");
        var name = q.Name.ExtractText();
        // Hauptszenario: Symbolfamilie 71200 (wie Mapify MarkerKinds) bzw. der aktuelle Hauptszenario-Auftrag
        var ev = q.EventIconType.IsValid ? q.EventIconType.Value.MapIconAvailable : 0;
        var msq = (ev >= 71200 && ev < 71220) || (QuestData.Msq is { } m && m.QuestId == id);
        return new JournalQuest
        {
            Id = id,
            Name = name,
            NameLower = name.ToLowerInvariant(),
            Genre = genre,
            Category = category,
            CategoryId = categoryId,
            Section = section,
            SectionId = sectionId,
            GenreIcon = icon,
            Level = q.ClassJobLevel.Count > 0 ? q.ClassJobLevel[0] : 0,
            IsMsq = msq,
            Completed = done,
            Sequence = seq,
            SortKey = q.SortKey,
        };
    }

    // ---------------- Auftragsfenster (Annahme/Abschluss) ----------------

    private static Dictionary<string, uint>? questByName;
    private static Dictionary<string, uint>? leveByName;

    /// <summary>Auftrag zum Titel eines Auftragsfensters: zuerst laufende Aufträge/Freibriefe, sonst Quest- bzw. Leve-Sheet.</summary>
    public static (JournalQuest Quest, JournalDetail Detail)? FindForDialog(string title)
    {
        var t = title.Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        try
        {
            Refresh(true);
            var a = Active.Find(q => q.NameLower.Trim() == t);
            if (a != null) return (a, Detail(a));

            var qs = Plugin.DataManager.GetExcelSheet<Quest>();
            if (questByName == null)
            {
                questByName = new Dictionary<string, uint>();
                foreach (var row in qs)
                {
                    var n = row.Name.ExtractText().Trim().ToLowerInvariant();
                    if (n.Length > 0) questByName.TryAdd(n, row.RowId);
                }
            }

            if (questByName.TryGetValue(t, out var id) && qs.TryGetRow(id, out var q))
            {
                var e = FromQuest(q, (ushort)(id - 0x10000u), false, 0);
                return (e, Detail(e));
            }

            var ls = Plugin.DataManager.GetExcelSheet<Leve>();
            if (leveByName == null)
            {
                leveByName = new Dictionary<string, uint>();
                foreach (var row in ls)
                {
                    var n = row.Name.ExtractText().Trim().ToLowerInvariant();
                    if (n.Length > 0) leveByName.TryAdd(n, row.RowId);
                }
            }

            if (leveByName.TryGetValue(t, out var lid) && ls.TryGetRow(lid, out var lv))
            {
                var name = lv.Name.ExtractText();
                var e = new JournalQuest { Id = (ushort)lid, IsLeve = true, Name = name, NameLower = name.ToLowerInvariant(), Level = lv.ClassJobLevel };
                return (e, Detail(e));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"[Simplify] Auftrag „{title}“ nicht gefunden");
        }

        return null;
    }

    // ---------------- Details ----------------

    public static JournalDetail Detail(JournalQuest e)
    {
        var key = (e.Id, e.IsLeve, e.Sequence);
        if (DetailCache.TryGetValue(key, out var d))
        {
            // Ziele verfolgter Aufträge kommen live aus der Auftragsliste des Spiels (Fortschritt 2/5 usw.)
            return e.Completed || e.IsLeve ? d : WithLiveSteps(e, d);
        }

        try
        {
            d = e.IsLeve ? LeveDetail(e) : QuestDetail(e);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"[Simplify] Journal-Details für {e.Id} nicht lesbar");
            d = new JournalDetail();
        }

        if (DetailCache.Count > 200) DetailCache.Clear();
        DetailCache[key] = d;
        return e.Completed || e.IsLeve ? d : WithLiveSteps(e, d);
    }

    private static JournalDetail WithLiveSteps(JournalQuest e, JournalDetail d)
    {
        var live = QuestData.Tracked.Find(t => !t.IsLeve && t.QuestId == e.Id);
        if (live == null || live.Steps.Count == 0) return d;
        return new JournalDetail
        {
            Location = d.Location, Steps = live.Steps, Log = d.Log, Rewards = d.Rewards, Gil = d.Gil,
            MapId = live.MapId != 0 ? live.MapId : d.MapId, TerritoryId = live.MapId != 0 ? live.TerritoryId : d.TerritoryId,
            CanCancel = d.CanCancel, Description = d.Description,
        };
    }

    private static JournalDetail QuestDetail(JournalQuest e)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Quest>();
        if (!sheet.TryGetRow(0x10000u + e.Id, out var q)) return new JournalDetail();
        var texts = Texts(e.Id, q);

        // Aktueller Todo-Eintrag
        var todo = e.Completed ? -1 : TodoIndex(q, e.Sequence);
        var steps = new List<QuestStep>();
        Level? level = null;
        if (todo >= 0)
        {
            var t = TextFor(texts, "_TODO_", todo);
            if (t.Length > 0) steps.Add(new QuestStep(t, "", false));
            var loc = q.TodoParams[todo].ToDoLocation[0];
            if (loc.RowId != 0 && loc.IsValid) level = loc.Value;
        }

        if (level == null && q.IssuerLocation.RowId != 0 && q.IssuerLocation.IsValid) level = q.IssuerLocation.Value;

        // Verlauf: Journaltexte …_SEQ_nn bis zum aktuellen Stand (abgeschlossen: alle)
        var seqTexts = texts.Where(t => t.Key.Contains("_SEQ_", StringComparison.Ordinal)).Select(t => t.Text).Where(t => t.Length > 0).ToList();
        var shown = e.Completed ? seqTexts.Count : Math.Clamp(todo + 1, 1, seqTexts.Count);
        var log = seqTexts.Take(shown).ToList();
        var description = log.Count > 0 ? log[0] : "";
        if (log.Count > 0) log.RemoveAt(0);

        string location = "";
        if (q.PlaceName.IsValid && q.PlaceName.RowId != 0) location = q.PlaceName.Value.Name.ExtractText();
        if (location.Length == 0 && level is { } lv0 && lv0.Territory.IsValid && lv0.Territory.Value.PlaceName.IsValid)
            location = lv0.Territory.Value.PlaceName.Value.Name.ExtractText();

        return new JournalDetail
        {
            Location = location,
            Steps = steps,
            Log = log,
            Description = description,
            Rewards = Rewards(q),
            Gil = q.GilReward,
            MapId = level?.Map.RowId ?? 0,
            TerritoryId = level?.Territory.RowId ?? 0,
            CanCancel = q.CanCancel,
        };
    }

    private static JournalDetail LeveDetail(JournalQuest e)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Leve>();
        if (!sheet.TryGetRow(e.Id, out var lv)) return new JournalDetail();
        Level? level = lv.LevelStart.IsValid && lv.LevelStart.RowId != 0 ? lv.LevelStart.Value : null;
        var live = QuestData.Tracked.Find(t => t.IsLeve && t.QuestId == e.Id);
        return new JournalDetail
        {
            Location = lv.PlaceNameStart.IsValid ? lv.PlaceNameStart.Value.Name.ExtractText() : "",
            Description = lv.Description.ExtractText(),
            Steps = live?.Steps ?? new List<QuestStep>(),
            Gil = lv.GilReward,
            MapId = live?.MapId is > 0 ? live.MapId : level?.Map.RowId ?? 0,
            TerritoryId = live?.MapId is > 0 ? live.TerritoryId : level?.Territory.RowId ?? 0,
            CanCancel = true,
        };
    }

    private static List<JournalReward> Rewards(Quest q)
    {
        var list = new List<JournalReward>();
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        for (var i = 0; i < q.Reward.Count; i++)
        {
            var r = q.Reward[i];
            if (r.RowId == 0 || !r.Is<Item>()) continue;
            if (!items.TryGetRow(r.RowId, out var it) || it.Name.IsEmpty) continue;
            var count = i < q.ItemCountReward.Count ? q.ItemCountReward[i] : (byte)1;
            list.Add(new JournalReward(it.RowId, it.Name.ExtractText(), it.Icon, Math.Max(1, (int)count), false));
        }

        for (var i = 0; i < q.OptionalItemReward.Count; i++)
        {
            var r = q.OptionalItemReward[i];
            if (r.RowId == 0 || !r.IsValid || r.Value.Name.IsEmpty) continue;
            var count = i < q.OptionalItemCountReward.Count ? q.OptionalItemCountReward[i] : (byte)1;
            list.Add(new JournalReward(r.RowId, r.Value.Name.ExtractText(), r.Value.Icon, Math.Max(1, (int)count), true));
        }

        if (q.CurrencyReward.RowId != 0 && q.CurrencyReward.IsValid && q.CurrencyRewardCount > 0)
            list.Add(new JournalReward(q.CurrencyReward.RowId, q.CurrencyReward.Value.Name.ExtractText(), q.CurrencyReward.Value.Icon,
                                       (int)q.CurrencyRewardCount, false));
        return list;
    }

    /// <summary>Welcher Todo-Eintrag des Quest-Sheets zur aktuellen Sequenz gehört.</summary>
    private static int TodoIndex(Quest quest, byte seq)
    {
        var last = -1;
        for (var i = 0; i < quest.TodoParams.Count; i++)
        {
            var s = quest.TodoParams[i].ToDoCompleteSeq;
            if (s == 0 && i > 0) break;
            last = i;
            if (s == seq) return i;
        }

        return seq == 0xFF ? last : -1;
    }

    private static string TextFor(List<(string Key, string Text)> texts, string kind, int index)
    {
        var suffix = kind + index.ToString("00");
        foreach (var (k, t) in texts)
            if (k.EndsWith(suffix, StringComparison.Ordinal))
                return t;
        return "";
    }

    /// <summary>Alle Texte aus quest/xxx/&lt;Id&gt; in Dateireihenfolge.</summary>
    private static List<(string Key, string Text)> Texts(ushort id, Quest quest)
    {
        if (TextCache.TryGetValue(id, out var texts)) return texts;
        texts = new List<(string, string)>();
        try
        {
            var key = quest.Id.ExtractText();
            var sheet = Plugin.DataManager.GetExcelSheet<RawRow>(name: $"quest/{id / 100:000}/{key}");
            foreach (var row in sheet)
            {
                var k = row.ReadStringColumn(0).ExtractText();
                if (k.Length == 0) continue;
                texts.Add((k, Clean(row.ReadStringColumn(1).ExtractText())));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"[Simplify] Quest-Texte für {id} nicht lesbar");
        }

        if (TextCache.Count > 300) TextCache.Clear();
        TextCache[id] = texts;
        return texts;
    }

    /// <summary>Leere Zeilen und doppelte Leerzeichen aus Spieltexten entfernen.</summary>
    private static string Clean(string s) => string.Join("\n", s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    private static string Loc(string german) => SharedUi.Loc.T(german);

    // ---------------- Aktionen ----------------

    /// <summary>Auftrag auf der Karte zeigen (Mapify fängt das ab, zentriert und lässt ihn aufleuchten).</summary>
    public static void ShowOnMap(JournalQuest e, JournalDetail d)
    {
        var entry = new QuestEntry(e.Id, e.IsLeve, e.Name, 0, d.Location, d.Steps, d.TerritoryId, d.MapId, !e.Completed);
        if (d.MapId == 0)
        {
            Plugin.Chat.Print("[Simplify] " + Loc("Für diesen Auftrag ist kein Ort bekannt."));
            return;
        }

        QuestData.OpenOnMap(entry);
    }

    /// <summary>Im Original-Journal öffnen (dort: verfolgen, abbrechen, Gegenstände übergeben …).</summary>
    public static void OpenInOriginal(JournalQuest e)
    {
        JournalNative.AllowOriginalOnce();
        try
        {
            var agent = AgentQuestJournal.Instance();
            if (agent == null) return;
            agent->OpenForQuest(e.Id, e.IsLeve ? 2u : 1u);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] Original-Journal konnte nicht geöffnet werden");
        }
    }

    public static bool HasMap(JournalDetail d) => d.MapId != 0;
}
