using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;

namespace Simplify.Hud.Game;

/// <summary>
/// Beispieldaten für den Layout-Editor (Schalter „Beispieldaten anzeigen“): füllen leere Komponenten
/// (Gruppe, Ziel, Feinde, Statuseffekte …) und zeichnen für Original-Elemente des Spiels eine Vorschau, damit man sieht,
/// wie sie später aussehen. Alle Namen sind erfunden.
/// </summary>
public static class SampleData
{
    private static float S => HudScale.S;

    public readonly record struct Member(string Name, uint Job, uint Level, float Hp, uint MaxHp, float Mp, bool Casting);

    /// <summary>Gruppe mit acht Mitgliedern (Tank, Heiler, Angreifer).</summary>
    public static readonly Member[] Party =
    {
        new("Aria Sternwind", 19, 100, 1.00f, 128_400, 1.00f, false),
        new("Bran Eisenfaust", 21, 100, 0.64f, 131_900, 1.00f, false),
        new("Cyra Morgentau", 24, 100, 0.92f, 84_200, 0.71f, true),
        new("Dorn Kessler", 28, 100, 0.37f, 83_600, 0.55f, false),
        new("Elin Falkenruh", 22, 100, 0.81f, 96_100, 1.00f, false),
        new("Fenn Silberblatt", 30, 100, 1.00f, 93_800, 1.00f, false),
        new("Gwen Aschenfeld", 23, 100, 0.58f, 90_300, 1.00f, false),
        new("Hal Torvik", 25, 100, 0.12f, 82_700, 0.34f, true),
    };

    public readonly record struct Enemy(string Name, float Hp, int Enmity);

    public static readonly Enemy[] Enemies =
    {
        new("Trainingspuppe", 0.72f, 100),
        new("Wilder Morbol", 0.45f, 86),
        new("Sandwurm", 0.91f, 64),
        new("Kobold-Späher", 0.18f, 41),
        new("Ahriman", 1.00f, 22),
        new("Steinkoloss", 0.63f, 15),
        new("Sumpfkröte", 0.33f, 9),
        new("Feuerdrache", 0.05f, 4),
    };

    public static readonly (string Name, uint Level, float Hp, uint MaxHp, string TargetOf) Target =
        ("Trainingspuppe", 100, 0.72f, 1_250_000, "Aria Sternwind");

    /// <summary>Wirken, das sich langsam füllt (läuft in Schleife).</summary>
    public static GameDraw.Cast Cast(float speed = 0.35f, float offset = 0f)
    {
        var (name, icon) = CastAction();
        var frac = (float)((ImGui.GetTime() * speed + offset) % 1.0);
        const float total = 2.8f;
        return new GameDraw.Cast(name, frac, total * (1f - frac), icon, false);
    }

    private static (string Name, uint Icon)? castAction;

    private static (string Name, uint Icon) CastAction()
    {
        if (castAction != null) return castAction.Value;
        castAction = (Loc.T("Feuga"), 0u);
        try
        {
            // Aktion 152 = Feuga (Schwarzmagier)
            if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(152, out var a) && a.Icon != 0)
                castAction = (a.Name.ExtractText(), a.Icon);
        }
        catch
        {
            // ohne Symbol
        }

        return castAction.Value;
    }

    public readonly record struct Status(uint Icon, string Name, int Kind, float Remaining);

    private static List<Status>? statuses;

    /// <summary>Echte Statussymbole aus den Spieldaten: sechs positive, vier negative, zwei andere (Kind 1/2/0).</summary>
    public static IReadOnlyList<Status> Statuses
    {
        get
        {
            if (statuses != null) return statuses;
            statuses = new List<Status>();
            try
            {
                int buffs = 0, debuffs = 0, other = 0;
                float[] times = { 24f, 57f, 12f, 180f, 8f, 1200f, 15f, 30f, 6f, 45f, 0f, 0f };
                foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>())
                {
                    if (row.RowId < 2 || row.Icon == 0 || row.IsPermanent || row.IsFcBuff) continue;
                    var name = row.Name.ExtractText();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var kind = row.StatusCategory;
                    if (kind == 1 && buffs < 6) buffs++;
                    else if (kind == 2 && debuffs < 4) debuffs++;
                    else if (kind != 1 && kind != 2 && other < 2) other++;
                    else continue;
                    statuses.Add(new Status(row.Icon, name, kind is 1 or 2 ? kind : 0, times[statuses.Count % times.Length]));
                    if (buffs >= 6 && debuffs >= 4 && other >= 2) break;
                }
            }
            catch
            {
                // ohne Spieldaten: keine Symbole
            }

            return statuses;
        }
    }

    /// <summary>Zeile mit Beispiel-Statussymbolen (wie <see cref="GameDraw.StatusRow"/>). Gibt die Höhe zurück.</summary>
    public static float StatusRow(ImDrawListPtr dl, Vector2 pos, float maxWidth, float iconH, int max, bool timer, int skip = 0)
    {
        var list = Statuses;
        if (list.Count == 0 || max <= 0) return 0f;
        var iconW = MathF.Round(iconH * 0.75f);
        var gap = 2f * S;
        var textH = timer ? MathF.Round(iconH * 0.42f) : 0f;
        var x = pos.X;
        var n = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var st = list[(i + skip) % list.Count];
            if (x + iconW > pos.X + maxWidth + 0.5f || n >= max) break;
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(st.Icon));
            var p = new Vector2(x, pos.Y);
            dl.AddImage(wrap.Handle, p, p + new Vector2(iconW, iconH));
            if (timer && st.Remaining > 0.05f)
            {
                var t = st.Remaining >= 60f ? $"{(int)MathF.Ceiling(st.Remaining / 60f)}m" : ((int)MathF.Ceiling(st.Remaining)).ToString();
                var style = Plugin.Configuration.TextStatusTimer;
                var ts = TextRenderer.Measure(style, t, textH);
                TextRenderer.Draw(dl, new Vector2(p.X + iconW / 2f - ts.X / 2f, p.Y + iconH - 1f), t, style, textH);
            }

            x += iconW + gap;
            n++;
        }

        return n > 0 ? iconH + textH : 0f;
    }

    // ------------------------------------------------------------------ Vorschau für Original-Elemente des Spiels

    private enum NativeKind
    {
        Generic,
        Party,
        Alliance,
        Enemies,
        Target,
        TargetMain,
        TargetCast,
        TargetStatus,
        Focus,
        CastBar,
        Status,
        ContentGauge,
        Detail,
        Notification,
        Bag,
        Money,
        MainMenu,
        SpecialActions,
        LimitBreak,
        Scenario,
        ToDo,
        ServerInfo,
        Exp,
        Parameter,
        Minimap,
        Hotbar,
        Cross,
    }

    private static NativeKind KindOf(string addon) => addon switch
    {
        "_PartyList" => NativeKind.Party,
        "_AllianceList1" or "_AllianceList2" => NativeKind.Alliance,
        "_EnemyList" => NativeKind.Enemies,
        "_TargetInfo" => NativeKind.Target,
        "_TargetInfoMainTarget" => NativeKind.TargetMain,
        "_TargetInfoCastBar" => NativeKind.TargetCast,
        "_TargetInfoBuffDebuff" => NativeKind.TargetStatus,
        "_FocusTargetInfo" => NativeKind.Focus,
        "_CastBar" => NativeKind.CastBar,
        "_Status" or "_StatusCustom0" or "_StatusCustom1" or "_StatusCustom2" or "_StatusCustom3" => NativeKind.Status,
        "_ContentGauge" => NativeKind.ContentGauge,
        "ActionDetail" or "ItemDetail" => NativeKind.Detail,
        "_Notification" => NativeKind.Notification,
        "_BagWidget" => NativeKind.Bag,
        "_Money" => NativeKind.Money,
        "_MainCommand" => NativeKind.MainMenu,
        "_ActionContents" => NativeKind.SpecialActions,
        "_LimitBreak" => NativeKind.LimitBreak,
        "ScenarioTree" or "QuestRedoHud" => NativeKind.Scenario,
        "_ToDoList" => NativeKind.ToDo,
        "_DTR" => NativeKind.ServerInfo,
        "_Exp" => NativeKind.Exp,
        "_ParameterWidget" => NativeKind.Parameter,
        "_NaviMap" => NativeKind.Minimap,
        "_ActionCross" or "_ActionDoubleCrossL" or "_ActionDoubleCrossR" => NativeKind.Cross,
        _ when addon.StartsWith("_ActionBar", StringComparison.Ordinal) => NativeKind.Hotbar,
        _ => NativeKind.Generic,
    };

    /// <summary>Jedes Original-Element hat eine Vorschau (bekannte im Stil des Spiels, alle übrigen allgemein mit Namen).</summary>
    public static bool HasNative(string addon) => true;

    /// <summary>Teile, die im Spiel ein gemeinsames Element bilden: Beispieldaten für einen Teil gelten für alle.</summary>
    public static readonly string[][] NativeGroups =
    {
        new[] { "_TargetInfo", "_TargetInfoMainTarget", "_TargetInfoCastBar", "_TargetInfoBuffDebuff" },
        new[] { "_Status", "_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3" },
        new[] { "_AllianceList1", "_AllianceList2" },
        new[] { "ScenarioTree", "QuestRedoHud" },
    };

    private static readonly Vector4 Bg = new(0.06f, 0.07f, 0.09f, 0.78f);
    private static readonly Vector4 Hp = new(0.45f, 0.82f, 0.35f, 1f);
    private static readonly Vector4 Mp = new(0.85f, 0.45f, 0.78f, 1f);
    private static readonly Vector4 EnemyHp = new(0.88f, 0.32f, 0.30f, 1f);
    private static readonly Vector4 CastCol = new(0.95f, 0.78f, 0.35f, 1f);
    private static readonly Vector4 ExpCol = new(0.40f, 0.62f, 0.95f, 1f);
    private static readonly Vector4 Text = new(1f, 1f, 1f, 0.92f);
    private static readonly Vector4 Dim = new(1f, 1f, 1f, 0.55f);
    private static readonly Vector4 Gold = new(0.98f, 0.82f, 0.40f, 1f);

    /// <summary>Aktionssymbole für Leisten-Vorschauen (Lumina Action, erste mit Symbol), zwischengespeichert.</summary>
    private static List<uint>? actionIcons;

    private static IReadOnlyList<uint> ActionIcons
    {
        get
        {
            if (actionIcons != null) return actionIcons;
            actionIcons = new List<uint>();
            try
            {
                // Gängige Aktionen verschiedener Klassen (Id → Symbol aus den Spieldaten)
                uint[] ids = { 9, 15, 7, 16, 141, 142, 152, 158, 120, 124, 133, 135, 75, 78, 84, 97, 98, 100, 2240, 2242, 3, 4, 5, 6 };
                var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
                foreach (var id in ids)
                    if (sheet.TryGetRow(id, out var a) && a.Icon != 0) actionIcons.Add(a.Icon);
            }
            catch
            {
                // ohne Symbole: leere Felder
            }

            return actionIcons;
        }
    }

    /// <summary>
    /// Vorschau eines Original-Elements im Rechteck des Addons zeichnen (eigene Zeichnung im Stil des Spiels, kein echtes Addon).
    /// </summary>
    public static void DrawNative(ImDrawListPtr dl, string addon, string label, Vector2 min, Vector2 max)
    {
        var kind = KindOf(addon);
        var size = max - min;
        if (size.X < 8f || size.Y < 8f) return;
        var g = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        dl.AddRectFilled(min, max, Theme.U32(Bg), 6f * g);
        dl.AddRect(min, max, Theme.U32(Theme.Alpha(Theme.Accent, 0.55f)), 6f * g, ImDrawFlags.None, 1f * g);
        dl.PushClipRect(min, max, true);
        var pad = MathF.Min(6f * g, size.Y * 0.08f);
        var a = min + new Vector2(pad);
        var b = max - new Vector2(pad);
        var w = b.X - a.X;
        var h = b.Y - a.Y;
        switch (kind)
        {
            case NativeKind.Party:
                Rows(dl, a, b, 8, (p, s, i) => MemberRow(dl, p, s, Party[i], true));
                break;
            case NativeKind.Alliance:
                Rows(dl, a, b, 8, (p, s, i) => MemberRow(dl, p, s, Party[(i + (addon.EndsWith("2") ? 3 : 1)) % Party.Length], false));
                break;
            case NativeKind.Enemies:
                Rows(dl, a, b, Math.Clamp((int)(h / (22f * g)), 1, 8), (p, s, i) =>
                {
                    var e = Enemies[i];
                    var nameH = s.Y * 0.5f;
                    Label(dl, p, e.Name, nameH, Text);
                    Bar(dl, new Vector2(p.X, p.Y + nameH + 1f), new Vector2(s.X, MathF.Max(2f, s.Y - nameH - 2f)), e.Hp, EnemyHp);
                });
                break;
            case NativeKind.Target:
                Label(dl, a, $"{Loc.T("St.")} {Target.Level}  {Target.Name}", h * 0.3f, Text);
                Bar(dl, new Vector2(a.X, a.Y + h * 0.34f), new Vector2(w, h * 0.18f), Target.Hp, EnemyHp);
                CastRow(dl, new Vector2(a.X, a.Y + h * 0.56f), new Vector2(w * 0.6f, h * 0.14f));
                StatusRow(dl, new Vector2(a.X, a.Y + h * 0.74f), w, h * 0.24f, 10, false);
                break;
            case NativeKind.TargetMain:
                Label(dl, a, $"{Loc.T("St.")} {Target.Level}  {Target.Name}", h * 0.45f, Text);
                Bar(dl, new Vector2(a.X, a.Y + h * 0.55f), new Vector2(w, h * 0.35f), Target.Hp, EnemyHp);
                break;
            case NativeKind.TargetCast:
            case NativeKind.CastBar:
                CastRow(dl, a, b - a);
                break;
            case NativeKind.TargetStatus:
                StatusRow(dl, a, w, MathF.Min(h, 40f * g), 10, false);
                break;
            case NativeKind.Focus:
                Label(dl, a, Party[1].Name, h * 0.42f, Text);
                Bar(dl, new Vector2(a.X, a.Y + h * 0.5f), new Vector2(w, h * 0.3f), Party[1].Hp, Hp);
                break;
            case NativeKind.Status:
            {
                var skip = addon.EndsWith("1") ? 6 : addon.EndsWith("2") ? 10 : 0;
                StatusRow(dl, a, w, MathF.Min(h, 40f * g), 12, false, skip);
                break;
            }
            case NativeKind.ContentGauge:
                Label(dl, a, Loc.T("Fortschritt") + "  63 %", h * 0.5f, Text);
                Bar(dl, new Vector2(a.X, a.Y + h * 0.6f), new Vector2(w, h * 0.35f), 0.63f, CastCol);
                break;
            case NativeKind.Detail:
            {
                var icon = MathF.Min(h * 0.3f, 48f * g);
                var (name, ic) = CastAction();
                if (ic != 0) Icon(dl, a, icon, ic);
                Label(dl, new Vector2(a.X + icon + 6f * g, a.Y), name, icon * 0.55f, Text);
                Label(dl, new Vector2(a.X + icon + 6f * g, a.Y + icon * 0.6f), Loc.T("Zauber") + " · " + Loc.T("Reichweite") + " 25 m", icon * 0.35f, Dim);
                var y = a.Y + icon + 6f * g;
                Label(dl, new Vector2(a.X, y), Loc.T("Wirkzeit") + " 2,8 s   " + Loc.T("Wiederaufnahme") + " 2,5 s", h * 0.1f, Text);
                y += h * 0.14f;
                for (var i = 0; i < 3 && y + h * 0.1f < b.Y; i++)
                {
                    dl.AddRectFilled(new Vector2(a.X, y + h * 0.03f), new Vector2(a.X + w * (i == 2 ? 0.55f : 0.95f), y + h * 0.07f),
                                     Theme.U32(new Vector4(1, 1, 1, 0.18f)), 2f);
                    y += h * 0.11f;
                }

                break;
            }
            case NativeKind.Notification:
            {
                var icons = new[] { FontAwesomeIcon.Envelope, FontAwesomeIcon.Users, FontAwesomeIcon.Flag, FontAwesomeIcon.Bell };
                var cell = MathF.Min(h, w / icons.Length);
                for (var i = 0; i < icons.Length; i++)
                {
                    var p = new Vector2(a.X + i * cell, a.Y + (h - cell) / 2f);
                    FaIcon(dl, p, cell * 0.8f, icons[i], Text);
                    dl.AddCircleFilled(p + new Vector2(cell * 0.78f, cell * 0.18f), cell * 0.16f, Theme.U32(EnemyHp));
                    Label(dl, p + new Vector2(cell * 0.7f, cell * 0.06f), (i + 1).ToString(), cell * 0.28f, Text);
                }

                break;
            }
            case NativeKind.Bag:
            {
                Label(dl, a, "112/140", h * 0.45f, Text);
                var bw = (w - 3f * 3f) / 4f;
                float[] fill = { 1f, 1f, 0.8f, 0.4f };
                for (var i = 0; i < 4; i++)
                    Bar(dl, new Vector2(a.X + i * (bw + 3f), a.Y + h * 0.6f), new Vector2(bw, h * 0.3f), fill[i], Gold);
                break;
            }
            case NativeKind.Money:
            {
                Icon(dl, new Vector2(a.X, a.Y), h, 65002);
                Label(dl, new Vector2(a.X + h + 4f * g, a.Y + h * 0.1f), "1.234.567", h * 0.8f, Text);
                break;
            }
            case NativeKind.MainMenu:
            {
                var icons = new[]
                {
                    FontAwesomeIcon.User, FontAwesomeIcon.Briefcase, FontAwesomeIcon.Book, FontAwesomeIcon.Users, FontAwesomeIcon.Map,
                    FontAwesomeIcon.ShoppingCart, FontAwesomeIcon.Cog, FontAwesomeIcon.Bars,
                };
                var cell = MathF.Min(h, w / icons.Length);
                for (var i = 0; i < icons.Length; i++)
                    FaIcon(dl, new Vector2(a.X + i * (w / icons.Length) + (w / icons.Length - cell) / 2f, a.Y + (h - cell) / 2f), cell * 0.85f, icons[i], Text);
                break;
            }
            case NativeKind.SpecialActions:
                Slots(dl, a, b, 2, 1, 0);
                break;
            case NativeKind.LimitBreak:
            {
                var sw = (w - 2f * 4f) / 3f;
                float[] fill = { 1f, 1f, 0.45f };
                for (var i = 0; i < 3; i++)
                    Bar(dl, new Vector2(a.X + i * (sw + 4f), a.Y + h * 0.25f), new Vector2(sw, h * 0.5f), fill[i], ExpCol);
                break;
            }
            case NativeKind.Scenario:
                FaIcon(dl, a, h * 0.45f, FontAwesomeIcon.Star, Gold);
                Label(dl, new Vector2(a.X + h * 0.55f, a.Y), Loc.T("Hauptszenario"), h * 0.35f, Gold);
                Label(dl, new Vector2(a.X + h * 0.55f, a.Y + h * 0.45f), Loc.T("Ein neuer Morgen"), h * 0.35f, Text);
                break;
            case NativeKind.ToDo:
            {
                var lineH = MathF.Min(h / 7f, 22f * g);
                var y = a.Y;
                Label(dl, new Vector2(a.X, y), Loc.T("Aufgabenliste"), lineH, Gold);
                y += lineH * 1.3f;
                string[] quests = { "Ein neuer Morgen", "Die Spur des Kristalls", "Hilfe für Händler" };
                foreach (var q in quests)
                {
                    if (y + lineH * 2f > b.Y) break;
                    Label(dl, new Vector2(a.X, y), Loc.T(q), lineH, Text);
                    Label(dl, new Vector2(a.X + 10f * g, y + lineH), "• " + Loc.T("Sprich mit dem Wachmann"), lineH * 0.85f, Dim);
                    y += lineH * 2.2f;
                }

                break;
            }
            case NativeKind.ServerInfo:
                Label(dl, new Vector2(a.X, a.Y + h * 0.1f), "Welt  ·  ET 12:34  ·  LZ 03:35", h * 0.8f, Text);
                break;
            case NativeKind.Exp:
                Label(dl, a, $"{Loc.T("St.")} 100   EXP 1.234.567 / 2.000.000", h * 0.42f, Text);
                Bar(dl, new Vector2(a.X, a.Y + h * 0.55f), new Vector2(w, h * 0.35f), 0.62f, ExpCol);
                break;
            case NativeKind.Parameter:
            {
                var bw = (w - 8f * g) / 2f;
                Label(dl, a, "LP 98.765", h * 0.42f, Text);
                Bar(dl, new Vector2(a.X, a.Y + h * 0.55f), new Vector2(bw, h * 0.3f), 0.84f, Hp);
                Label(dl, new Vector2(a.X + bw + 8f * g, a.Y), "MP 10.000", h * 0.42f, Text);
                Bar(dl, new Vector2(a.X + bw + 8f * g, a.Y + h * 0.55f), new Vector2(bw, h * 0.3f), 0.66f, Mp);
                break;
            }
            case NativeKind.Minimap:
            {
                var c = (a + b) / 2f;
                var r = MathF.Min(w, h) / 2f;
                dl.AddCircleFilled(c, r, Theme.U32(new Vector4(0.22f, 0.30f, 0.22f, 0.9f)), 48);
                dl.AddCircle(c, r, Theme.U32(Gold), 48, 2f * g);
                dl.AddTriangleFilled(c + new Vector2(0, -r * 0.18f), c + new Vector2(-r * 0.1f, r * 0.1f), c + new Vector2(r * 0.1f, r * 0.1f),
                                     Theme.U32(Text));
                break;
            }
            case NativeKind.Hotbar:
            {
                var cols = w >= h ? 12 : 1;
                var rows = w >= h ? 1 : 12;
                if (w >= h && h > w / 4f) { cols = 6; rows = 2; }
                Slots(dl, a, b, cols, rows, addon.Length);
                break;
            }
            case NativeKind.Cross:
            {
                // zwei Rauten mit je vier Feldern
                var half = w / (addon == "_ActionCross" ? 2f : 1f);
                for (var k = 0; k < (addon == "_ActionCross" ? 2 : 1); k++)
                {
                    var c = new Vector2(a.X + half * (k + 0.5f), a.Y + h / 2f);
                    var s = MathF.Min(half, h) * 0.3f;
                    Vector2[] off = { new(0, -1), new(-1, 0), new(1, 0), new(0, 1) };
                    for (var i = 0; i < 4; i++)
                        SlotAt(dl, c + off[i] * s * 1.05f - new Vector2(s / 2f), s, k * 4 + i);
                }

                break;
            }
            default:
            {
                // Allgemein: Name des Elements und angedeutete Inhalte
                Label(dl, a, Loc.T(label), MathF.Min(h * 0.4f, 18f * g), Text);
                var y = a.Y + MathF.Min(h * 0.45f, 22f * g);
                for (var i = 0; y + 6f < b.Y && i < 4; i++)
                {
                    Bar(dl, new Vector2(a.X, y), new Vector2(w * (0.9f - i * 0.15f), MathF.Max(3f, MathF.Min(h * 0.12f, 8f * g))), 0.6f + 0.1f * i, ExpCol);
                    y += MathF.Max(6f, MathF.Min(h * 0.2f, 14f * g));
                }

                break;
            }
        }

        dl.PopClipRect();
        // Hinweis, dass es nur ein Beispiel ist
        var tag = Loc.T("Beispiel");
        var ts = ImGui.CalcTextSize(tag);
        if (ts.X + 8f * g < size.X)
            dl.AddText(new Vector2(max.X - ts.X - 4f * g, max.Y + 2f * g), Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), tag);
    }

    private static void Slots(ImDrawListPtr dl, Vector2 a, Vector2 b, int cols, int rows, int seed)
    {
        var w = b.X - a.X;
        var h = b.Y - a.Y;
        var s = MathF.Min(w / cols, h / rows);
        var gap = s * 0.08f;
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            SlotAt(dl, new Vector2(a.X + c * s + gap / 2f, a.Y + r * s + gap / 2f), s - gap, seed + r * cols + c);
    }

    private static void SlotAt(ImDrawListPtr dl, Vector2 p, float s, int index)
    {
        dl.AddRectFilled(p, p + new Vector2(s), Theme.U32(new Vector4(0, 0, 0, 0.55f)), s * 0.12f);
        var icons = ActionIcons;
        if (icons.Count > 0) Icon(dl, p + new Vector2(s * 0.06f), s * 0.88f, icons[index % icons.Count]);
    }

    private static void Icon(ImDrawListPtr dl, Vector2 p, float s, uint icon)
    {
        var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(icon));
        dl.AddImageRounded(wrap.Handle, p, p + new Vector2(s), Vector2.Zero, Vector2.One, 0xFFFFFFFF, s * 0.1f);
    }

    private static void FaIcon(ImDrawListPtr dl, Vector2 p, float s, FontAwesomeIcon icon, Vector4 col)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        try
        {
            var str = icon.ToIconString();
            var isz = ImGui.CalcTextSize(str);
            var f = s / MathF.Max(1f, isz.Y);
            dl.AddText(ImGui.GetFont(), ImGui.GetFontSize() * f, p + new Vector2((s - isz.X * f) / 2f, 0), Theme.U32(col), str);
        }
        finally
        {
            ImGui.PopFont();
        }
    }

    private static void Rows(ImDrawListPtr dl, Vector2 a, Vector2 b, int count, Action<Vector2, Vector2, int> row)
    {
        var gap = MathF.Max(1f, (b.Y - a.Y) * 0.02f);
        var h = ((b.Y - a.Y) - gap * (count - 1)) / count;
        if (h < 4f) return;
        for (var i = 0; i < count; i++)
            row(new Vector2(a.X, a.Y + i * (h + gap)), new Vector2(b.X - a.X, h), i);
    }

    private static void MemberRow(ImDrawListPtr dl, Vector2 p, Vector2 s, Member m, bool full)
    {
        var icon = s.Y;
        GameDraw.JobIcon(dl, p, icon, m.Job);
        var x = p.X + icon + 4f;
        var w = p.X + s.X - x;
        if (w < 10f) return;
        if (full)
        {
            var nameH = s.Y * 0.45f;
            Label(dl, new Vector2(x, p.Y), m.Name, nameH, Text);
            var hpY = p.Y + nameH + 1f;
            var hpH = MathF.Max(2f, s.Y * 0.28f);
            Bar(dl, new Vector2(x, hpY), new Vector2(w * 0.62f, hpH), m.Hp, Hp);
            var num = TextRenderer.Number((uint)(m.MaxHp * m.Hp), Plugin.Configuration.VitalsNumberFormat);
            Label(dl, new Vector2(x + w * 0.65f, hpY - hpH * 0.4f), num, MathF.Max(hpH * 1.6f, 8f), Dim);
            Bar(dl, new Vector2(x, hpY + hpH + 1f), new Vector2(w * 0.62f, MathF.Max(2f, s.Y * 0.14f)), m.Mp, Mp);
        }
        else
        {
            var nameH = s.Y * 0.5f;
            Label(dl, new Vector2(x, p.Y), m.Name, nameH, Text);
            Bar(dl, new Vector2(x, p.Y + nameH + 1f), new Vector2(w, MathF.Max(2f, s.Y * 0.3f)), m.Hp, Hp);
        }
    }

    private static void CastRow(ImDrawListPtr dl, Vector2 p, Vector2 s)
    {
        var c = Cast();
        var h = MathF.Max(3f, s.Y * 0.45f);
        Label(dl, p, c.Name, MathF.Max(8f, s.Y * 0.5f), Text);
        Bar(dl, new Vector2(p.X, p.Y + s.Y - h), new Vector2(s.X, h), c.Frac, CastCol);
    }

    private static void Bar(ImDrawListPtr dl, Vector2 p, Vector2 s, float frac, Vector4 col)
    {
        var r = s.Y / 2f;
        dl.AddRectFilled(p, p + s, Theme.U32(new Vector4(0, 0, 0, 0.6f)), r);
        if (frac > 0.001f) dl.AddRectFilled(p, new Vector2(p.X + s.X * Math.Clamp(frac, 0f, 1f), p.Y + s.Y), Theme.U32(col), r);
    }

    private static void Label(ImDrawListPtr dl, Vector2 p, string text, float height, Vector4 col)
    {
        var font = ImGui.GetFont();
        var size = Math.Clamp(height, 6f, 40f);
        dl.AddText(font, size, p, Theme.U32(col), text);
    }
}
