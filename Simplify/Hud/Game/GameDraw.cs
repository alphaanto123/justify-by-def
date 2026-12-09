using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Textures;

namespace Simplify.Hud.Game;

/// <summary>Zeichenbausteine der Spiel-UI-Elemente (Leisten, Statussymbole, Wirken), im selben Stil wie die Vitalleisten.</summary>
public static class GameDraw
{
    private static float S => HudScale.S;
    private static Configuration Cfg => Plugin.Configuration;

    /// <summary>Einfache Leiste mit Text links/rechts (Rundung und Hintergrund wie die Vitalleisten).</summary>
    public static void Bar(ImDrawListPtr dl, Vector2 pos, Vector2 size, float frac, Vector4 color, string left, TextStyle leftStyle,
                           string right, TextStyle rightStyle, float shield = 0f)
    {
        var r = MathF.Min(size.Y / 2f, size.Y * Cfg.VitalsRounding);
        Bars.Track(dl, pos, size, r);
        if (frac > 0.001f) Bars.FillPart(dl, pos, size, 0f, frac, r, color);
        if (Cfg.VitalsGloss && frac > 0.01f)
        {
            var glossEnd = new Vector2(pos.X + size.X * Math.Clamp(frac, 0f, 1f), pos.Y + size.Y * 0.45f);
            if (glossEnd.X - pos.X > 2f)
                dl.AddRectFilled(pos + new Vector2(1, 1), glossEnd, Theme.U32(new Vector4(1, 1, 1, 0.12f)), r, ImDrawFlags.RoundCornersTop);
        }

        if (shield > 0.001f)
        {
            var sh = MathF.Max(2f * S, size.Y * 0.25f);
            Bars.FillPart(dl, new Vector2(pos.X, pos.Y + size.Y - sh), new Vector2(size.X, sh), 0f, MathF.Min(shield, 1f), MathF.Min(r, sh / 2f),
                          Cfg.ColorShieldResolved);
        }

        dl.AddRect(pos, pos + size, Theme.U32(new Vector4(1, 1, 1, 0.10f)), r, ImDrawFlags.None, 1f);
        Bars.Labels(dl, pos, size, r, left, leftStyle, right, rightStyle, TextAlign.Right);
    }

    public static string HpText(uint cur, uint max, ValueText mode)
    {
        var frac = max > 0 ? (float)cur / max : 0f;
        var num = TextRenderer.Number(cur, Cfg.VitalsNumberFormat);
        return mode switch
        {
            ValueText.Value => num,
            ValueText.Percent => Bars.Percent(frac),
            ValueText.ValueAndPercent => $"{num}  ·  {Bars.Percent(frac)}",
            _ => string.Empty,
        };
    }

    // ---- Wirken ----

    public readonly record struct Cast(string Name, float Frac, float Remaining, uint Icon, bool Interruptible);

    private static readonly Dictionary<(byte, uint), (string, uint)> CastNames = new();

    /// <summary>Wirken eines Charakters (Name, Fortschritt, Restzeit), null wenn er nicht wirkt.</summary>
    public static Cast? CastOf(IBattleChara? c)
    {
        if (c == null || !c.IsCasting || c.TotalCastTime <= 0f) return null;
        var (name, icon) = CastName(c.CastActionType, c.CastActionId);
        // Interaktionen ohne Tabellennamen (Abbauen, Aufsammeln, Untersuchen …): Text wie im Original-Fortschrittsbalken
        if (string.IsNullOrEmpty(name) && c.Address == (Plugin.ObjectTable.LocalPlayer?.Address ?? nint.Zero))
            name = OwnCastBarText();
        var frac = Math.Clamp(c.CurrentCastTime / c.TotalCastTime, 0f, 1f);
        return new Cast(name, frac, MathF.Max(0f, c.TotalCastTime - c.CurrentCastTime), icon, c.IsCastInterruptible);
    }

    private static (string Name, uint Icon) CastName(byte type, uint id)
    {
        if (CastNames.TryGetValue((type, id), out var v)) return v;
        v = (string.Empty, 0);
        try
        {
            switch (type)
            {
                case 1: // Aktion
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var a))
                        v = (a.Name.ExtractText(), a.Icon);
                    break;
                case 2: // Gegenstand
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow(id, out var it))
                        v = (it.Name.ExtractText(), it.Icon);
                    break;
                case 3: // Schlüsselgegenstand
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.EventItem>().TryGetRow(id, out var ei))
                        v = (ei.Singular.ExtractText(), ei.Icon);
                    break;
                case 4: // Ereignis-Aktion (Abbauen, Aufsammeln, Untersuchen …)
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.EventAction>().TryGetRow(id, out var ea))
                        v = (ea.Name.ExtractText(), ea.Icon);
                    break;
                case 5: // allgemeine Aktion
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.GeneralAction>().TryGetRow(id, out var ga))
                        v = (ga.Name.ExtractText(), (uint)Math.Max(0, ga.Icon));
                    break;
                case 6: // Chocobo-Begleiter
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.BuddyAction>().TryGetRow(id, out var ba))
                        v = (ba.Name.ExtractText(), (uint)Math.Max(0, ba.Icon));
                    break;
                case 8: // Begleiter
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Companion>().TryGetRow(id, out var co))
                        v = (co.Singular.ExtractText(), co.Icon);
                    break;
                case 9: // Handwerksaktion
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.CraftAction>().TryGetRow(id, out var ca))
                        v = (ca.Name.ExtractText(), ca.Icon);
                    break;
                case 11: // Begleiteraktion
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.PetAction>().TryGetRow(id, out var pa))
                        v = (pa.Name.ExtractText(), (uint)Math.Max(0, pa.Icon));
                    break;
                case 20: // Accessoire
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Ornament>().TryGetRow(id, out var orn))
                        v = (orn.Singular.ExtractText(), orn.Icon);
                    break;
                case 13: // Reittier
                    if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Mount>().TryGetRow(id, out var m))
                        v = (m.Singular.ExtractText(), m.Icon);
                    break;
            }
        }
        catch
        {
            // unbekannte Art: ohne Namen anzeigen
        }

        CastNames[(type, id)] = v;
        return v;
    }

    /// <summary>Text, den das (verborgene) Original _CastBar gerade zeigt; leer, wenn es keinen hat.</summary>
    private static unsafe string OwnCastBarText()
    {
        try
        {
            var addon = (FFXIVClientStructs.FFXIV.Client.UI.AddonCastBar*)Plugin.GameGui.GetAddonByName("_CastBar").Address;
            if (addon == null) return string.Empty;
            var text = addon->CastName.ToString();
            return string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Wirkbalken: Symbol links (optional), Name und Restzeit in der Leiste.</summary>
    public static void CastBar(ImDrawListPtr dl, Vector2 pos, Vector2 size, Cast cast, Vector4 color, bool icon, bool name, bool time,
                               TextStyle nameStyle, TextStyle timeStyle)
    {
        var x = pos.X;
        if (icon && cast.Icon != 0)
        {
            var s = size.Y;
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(cast.Icon));
            dl.AddImageRounded(wrap.Handle, pos, pos + new Vector2(s), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 3f * S);
            x += s + 4f * S;
        }

        var col = cast.Interruptible
            ? Theme.Mix(color, new Vector4(1f, 0.35f, 0.35f, 1f), 0.4f + 0.3f * MathF.Sin((float)ImGui.GetTime() * 8f))
            : color;
        Bar(dl, new Vector2(x, pos.Y), new Vector2(pos.X + size.X - x, size.Y), cast.Frac, col,
            name ? cast.Name : string.Empty, nameStyle, time ? cast.Remaining.ToString("0.0", Loc.Culture) : string.Empty, timeStyle);
    }

    // ---- Statussymbole ----

    /// <summary>
    /// Statussymbole eines Charakters in einer Zeile (bricht nicht um, hört bei <paramref name="maxWidth"/> auf).
    /// Gibt die gezeichnete Höhe zurück (0 ohne Symbole).
    /// </summary>
    public static float StatusRow(ImDrawListPtr dl, Vector2 pos, float maxWidth, IBattleChara? c, float iconH, int max, bool ownOnly, bool timer,
                                  TextStyle? timerStyle = null)
    {
        if (c == null || max <= 0) return 0f;
        var iconW = MathF.Round(iconH * 0.75f);
        var gap = 2f * S;
        var textH = timer ? MathF.Round(iconH * 0.42f) : 0f;
        var me = Plugin.ObjectTable.LocalPlayer?.EntityId ?? 0;
        var x = pos.X;
        var n = 0;
        foreach (var st in c.StatusList)
        {
            if (st == null || st.StatusId == 0 || !st.GameData.IsValid) continue;
            var row = st.GameData.Value;
            if (row.Icon == 0) continue;
            if (ownOnly && st.SourceId != me) continue;
            if (x + iconW > pos.X + maxWidth + 0.5f || n >= max) break;
            var icon = row.Icon;
            if (row.MaxStacks > 1 && st.Param > 1) icon += (uint)Math.Min(st.Param, row.MaxStacks) - 1;
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(icon));
            var p = new Vector2(x, pos.Y);
            dl.AddImage(wrap.Handle, p, p + new Vector2(iconW, iconH));
            if (timer && st.RemainingTime > 0.05f)
            {
                var t = st.RemainingTime >= 60f ? $"{(int)MathF.Ceiling(st.RemainingTime / 60f)}m" : ((int)MathF.Ceiling(st.RemainingTime)).ToString();
                var style = timerStyle ?? Cfg.TextStatusTimer;
                // Mittig unter dem Symbol, 2 px Luft (vorher überlappte die Zahl das Symbol)
                var cx = p.X + iconW / 2f;
                TextRenderer.DrawAligned(dl, new Vector2(cx - iconW, p.Y + iconH + 2f * S), new Vector2(cx + iconW, p.Y + iconH + textH), t, style, textH * 0.95f,
                                         0.5f, 0f);
            }

            if (ImGui.IsMouseHoveringRect(p, p + new Vector2(iconW, iconH)))
                Cards.StatusCard.Tooltip(st.StatusId, icon, row.Name.ExtractText(), st.RemainingTime, row.MaxStacks > 0 ? st.Param : 0);
            x += iconW + gap;
            n++;
        }

        return n > 0 ? iconH + textH : 0f;
    }

    // ---- Freund/Feind ----

    public enum Relation
    {
        Enemy,
        Friend,
        Neutral,
    }

    public static Relation RelationOf(IGameObject o)
    {
        if (o.ObjectKind == ObjectKind.Pc) return Relation.Friend;
        if (o.ObjectKind == ObjectKind.BattleNpc)
            return o.SubKind == 5 ? Relation.Enemy : Relation.Friend; // 5 = Gegner
        return Relation.Neutral;
    }

    /// <summary>Jobsymbol (62100 + Job-Id), quadratisch.</summary>
    public static void JobIcon(ImDrawListPtr dl, Vector2 pos, float size, uint job)
    {
        if (job == 0) return;
        var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(62100 + job));
        dl.AddImage(wrap.Handle, pos, pos + new Vector2(size));
    }
}
