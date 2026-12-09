using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using AgentId = Dalamud.Game.Agent.AgentId;

namespace Simplify.Hud.Menus;

/// <summary>
/// Timer (Original: ContentsTimer): nächste Zurücksetzungen (täglich, wöchentlich, Staatliche Gesellschaft) als Countdown in
/// Ortszeit, erledigte Zufallsinhalte des Tages und eine laufende Inhaltssuche-Sperre.
/// </summary>
public sealed unsafe class TimersPage : MenuPage
{
    private List<(byte Id, string Name, string Category)>? roulettes;

    public override string Id => "simplify.timers";
    public override string Title => "Timer";
    public override FontAwesomeIcon Icon => FontAwesomeIcon.Hourglass;
    public override string Info => "Nächste Zurücksetzungen mit Countdown und erledigte Zufallsinhalte des Tages";
    public override AgentId[] Agents => new[] { AgentId.ContentsTimer };
    public override string[] Addons => new[] { "ContentsTimer" };
    public override bool Collection => false;
    public override Vector2 DefaultSize => new(520, 540);

    private static DateTime NextDaily(DateTime now, int hourUtc)
    {
        var t = new DateTime(now.Year, now.Month, now.Day, hourUtc, 0, 0, DateTimeKind.Utc);
        return t > now ? t : t.AddDays(1);
    }

    private static DateTime NextWeekly(DateTime now)
    {
        var t = new DateTime(now.Year, now.Month, now.Day, 8, 0, 0, DateTimeKind.Utc);
        var days = ((int)DayOfWeek.Tuesday - (int)t.DayOfWeek + 7) % 7;
        t = t.AddDays(days);
        return t > now ? t : t.AddDays(7);
    }

    private static string Left(TimeSpan d) =>
        d.TotalDays >= 1 ? $"{(int)d.TotalDays} {Loc.T("T.")} {d.Hours:00}:{d.Minutes:00}:{d.Seconds:00}" : $"{d.Hours:00}:{d.Minutes:00}:{d.Seconds:00}";

    private List<(byte Id, string Name, string Category)> Roulettes => roulettes ??= Plugin.DataManager.GetExcelSheet<ContentRoulette>()
        .Where(r => r.RowId is > 0 and < 256 && r.IsInDutyFinder && !r.IsGoldSaucer && NoteData.T(r.Name).Length > 0)
        .OrderBy(r => r.SortKey)
        .Select(r => ((byte)r.RowId, NoteData.T(r.Name), NoteData.T(r.Category)))
        .ToList();

    public override void Draw(Vector2 size, float s, bool editor)
    {
        var pad = Spacing.Lg * s;
        using var padS = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(pad, Spacing.Md * s));
        using var child = ImRaii.Child("##body" + Id, size, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
        if (!child.Success) return;

        var now = DateTime.UtcNow;
        SectionHeader(Loc.T("Zurücksetzungen"), -1, s);
        Row(FontAwesomeIcon.Sun, Loc.T("Täglich (Zufallsinhalte, Stammaufträge)"), NextDaily(now, 15), now, s);
        Row(FontAwesomeIcon.Flag, Loc.T("Staatliche Gesellschaft (Lieferungen)"), NextDaily(now, 20), now, s);
        Row(FontAwesomeIcon.CalendarWeek, Loc.T("Wöchentlich (Agenda, Obergrenzen)"), NextWeekly(now), now, s);

        var ic = FFXIVClientStructs.FFXIV.Client.Game.UI.InstanceContent.Instance();
        if (ic != null)
        {
            var pen = ic->GetPenaltyRemainingInMinutes(0);
            if (pen > 0)
            {
                Spacing.Gap(Spacing.Sm);
                ImGui.TextColored(new Vector4(1f, 0.55f, 0.45f, 1f), string.Format(Loc.T("Inhaltssuche gesperrt: noch {0} Min."), pen));
            }
        }

        Spacing.Gap(Spacing.Md);
        var list = Roulettes;
        var done = ic == null ? 0 : list.Count(r => ic->IsRouletteComplete(r.Id));
        SectionHeader(Loc.T("Zufallsinhalte heute"), -1, s);
        ImGui.TextColored(P.TextDim, string.Format(Loc.T("{0} von {1} erledigt"), done, list.Count));
        Spacing.Gap(Spacing.Xs);
        var dl = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        foreach (var r in list)
        {
            var complete = ic != null && ic->IsRouletteComplete(r.Id);
            var pos = ImGui.GetCursorScreenPos();
            var w = ImGui.GetContentRegionAvail().X;
            var h = lineH + Spacing.Sm * s;
            ImGui.Dummy(new Vector2(w, h));
            var c = new Vector2(pos.X + 9f * s, pos.Y + h / 2f);
            Spacing.Icon(dl, c, complete ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.Circle,
                         Theme.U32(complete ? new Vector4(0.35f, 0.85f, 0.45f, 1f) : P.TextDim), s * 0.85f);
            Spacing.TextLeft(dl, pos.X + 24f * s, pos.Y, h, Widgets.Ellipsize(r.Name, w - 24f * s), Theme.U32(complete ? P.TextDim : P.Text));
        }
    }

    public override PageSummary? Summary()
    {
        var ic = FFXIVClientStructs.FFXIV.Client.Game.UI.InstanceContent.Instance();
        var list = Roulettes;
        if (ic == null || list.Count == 0) return null;
        var done = list.Count(r => ic->IsRouletteComplete(r.Id));
        var left = NextDaily(DateTime.UtcNow, 15) - DateTime.UtcNow;
        return new PageSummary($"{done} / {list.Count}", Loc.T("Zufallsinhalte heute"), (float)done / list.Count,
                               string.Format(Loc.T("Neu in {0}"), $"{(int)left.TotalHours}:{left.Minutes:00}"));
    }

    private static void Row(FontAwesomeIcon icon, string label, DateTime at, DateTime now, float s)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var lineH = ImGui.GetTextLineHeight();
        var h = lineH * 2f + Spacing.Sm * 2f * s;
        ImGui.Dummy(new Vector2(w, h));
        dl.AddRectFilled(pos, pos + new Vector2(w, h - Spacing.Xs * s), Theme.U32(Theme.Alpha(P.Surface, 0.6f)), 8f * s);
        Spacing.Icon(dl, new Vector2(pos.X + 18f * s, pos.Y + h / 2f), icon, Theme.U32(Theme.Accent), s);
        var tx = pos.X + 36f * s;
        var left = Left(at - now);
        var lw = ImGui.CalcTextSize(left).X;
        dl.AddText(new Vector2(tx, pos.Y + Spacing.Sm * s), Theme.U32(P.Text), Widgets.Ellipsize(label, w - (tx - pos.X) - lw - Spacing.Lg * s));
        dl.AddText(new Vector2(tx, pos.Y + Spacing.Sm * s + lineH), Theme.U32(P.TextDim), at.ToLocalTime().ToString("ddd HH:mm"));
        dl.AddText(new Vector2(pos.X + w - lw - Spacing.Md * s, pos.Y + (h - lineH) / 2f), Theme.U32(Theme.Accent), left);
    }
}
