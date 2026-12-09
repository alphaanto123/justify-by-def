using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Game;

/// <summary>Dienste, die nur die Spiel-UI-Elemente brauchen (per PluginInterface.Create gefüllt).</summary>
public sealed class GameServices
{
    [PluginService] public ITargetManager Targets { get; private set; } = null!;

    public static GameServices Instance { get; private set; } = null!;

    public static void Init() => Instance = Plugin.PluginInterface.Create<GameServices>()!;
}

// ---------------------------------------------------------------------------------------------
/// <summary>Fortschrittsbalken (Wirken, Teleport, Reittier rufen …) des eigenen Charakters.</summary>
public sealed class CastBarWindow : GameUiWindow
{
    public CastBarWindow() : base("simplify.castbar", "Fortschrittsbalken") { }

    private static CastBarSettings C => Ui.CastBar;
    public override ElementSettings Settings => C;
    public override string[] NativeAddons { get; } = { "_CastBar" };
    public override bool NativeRestorable => Plugin.ObjectTable.LocalPlayer?.IsCasting == true;
    protected override bool HasSample => true;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X / 2f - size.X / 2f), MathF.Round(screen.Y * 0.62f));

    public override bool DrawConditions()
    {
        if (!base.DrawConditions()) return false;
        return LayoutMode.Active || C.AlwaysShow || Plugin.ObjectTable.LocalPlayer?.IsCasting == true;
    }

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var size = new Vector2(WidthPx(C.Width), C.Height * S);
        var cast = Sample ? SampleData.Cast() : GameDraw.CastOf(Plugin.ObjectTable.LocalPlayer);
        if (cast == null && layout) cast = new GameDraw.Cast(Loc.T("Fortschrittsbalken"), 0.6f, 1.2f, 0, false);
        var color = ColorPalette.Resolve(C.ColorSlot, C.Color);
        if (cast != null)
            GameDraw.CastBar(dl, origin, size, cast.Value, color, C.ShowIcon, C.ShowName, C.ShowTime, C.TextName, C.TextTime);
        else
            GameDraw.Bar(dl, origin, size, 0f, color, string.Empty, C.TextName, string.Empty, C.TextTime);
        return size;
    }
}

// ---------------------------------------------------------------------------------------------
/// <summary>Zielinfo bzw. Fokusziel: Name, Stufe, LP, Wirken, Statuseffekte, Ziel des Ziels.</summary>
public sealed class TargetWindow : GameUiWindow
{
    private readonly bool focus;

    public TargetWindow(bool focus) : base(focus ? "simplify.focus" : "simplify.target", focus ? "Fokusziel" : "Zielinfo")
    {
        this.focus = focus;
        NativeAddons = focus
            ? new[] { "_FocusTargetInfo" }
            : new[] { "_TargetInfo", "_TargetInfoMainTarget", "_TargetInfoCastBar", "_TargetInfoBuffDebuff" };
    }

    private TargetSettings T => focus ? Ui.Focus : Ui.Target;
    public override ElementSettings Settings => T;
    public override string[] NativeAddons { get; }
    public override bool NativeRestorable => Current != null;
    protected override bool HasSample => true;

    private IGameObject? Current
    {
        get
        {
            var tm = GameServices.Instance?.Targets;
            if (tm == null) return null;
            return focus ? tm.FocusTarget : tm.SoftTarget ?? tm.Target;
        }
    }

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) => focus
        ? new Vector2(MathF.Round(screen.X * 0.25f), MathF.Round(screen.Y * 0.30f))
        : new Vector2(MathF.Round(screen.X / 2f - size.X / 2f), MathF.Round(screen.Y * 0.12f));

    public override bool DrawConditions()
    {
        if (!base.DrawConditions()) return false;
        return LayoutMode.Active || Current != null;
    }

    public override bool HasContent => Current != null;

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var t = T;
        var obj = Current;
        var w = WidthPx(t.Width);
        var barH = t.BarHeight * S;
        var nameAuto = MathF.Max(12f * S, barH * 0.95f);
        var smallAuto = MathF.Max(10f * S, barH * 0.75f);
        var cur = origin;

        if (Sample) return DrawSample(dl, origin, t, w, barH, nameAuto, smallAuto);

        if (obj == null)
        {
            // Layout-Editor ohne Ziel: Fläche in voller Größe
            var h = CalcHeight(t, nameAuto, smallAuto);
            Placeholder(dl, origin, origin + new Vector2(w, h), focus ? "Fokusziel" : "Zielinfo");
            return new Vector2(w, h);
        }

        var chara = obj as IBattleChara;
        var rel = GameDraw.RelationOf(obj);
        var color = rel switch
        {
            GameDraw.Relation.Enemy => ColorPalette.Resolve(t.ColorEnemySlot, t.ColorEnemy),
            GameDraw.Relation.Friend => ColorPalette.Resolve(t.ColorFriendSlot, t.ColorFriend),
            _ => ColorPalette.Resolve(t.ColorNeutralSlot, t.ColorNeutral),
        };

        // Zeile 1: Name (+ Stufe), rechts Entfernung
        var name = obj.Name.TextValue;
        if (t.ShowLevel && chara != null && chara.Level > 0) name = $"{Loc.T("St.")} {chara.Level}  {name}";
        var dist = t.ShowDistance ? $"{obj.YalmDistanceX} m" : string.Empty;
        cur.Y += NameRow(dl, cur, w, name, dist, t, nameAuto, smallAuto) + 3f * S;

        // Zeile 2: LP
        if (chara != null && chara.MaxHp > 0)
        {
            var frac = (float)chara.CurrentHp / chara.MaxHp;
            GameDraw.Bar(dl, cur, new Vector2(w, barH), frac, color, string.Empty, t.TextValue,
                         GameDraw.HpText(chara.CurrentHp, chara.MaxHp, t.HpText), t.TextValue, chara.ShieldPercentage / 100f);
        }
        else
            GameDraw.Bar(dl, cur, new Vector2(w, barH), 1f, color, string.Empty, t.TextValue, string.Empty, t.TextValue);

        cur.Y += barH;

        // Zeile 3: Wirken (Platz bleibt reserviert, damit nichts springt)
        if (t.ShowCast)
        {
            cur.Y += 3f * S;
            var ch = CastHeight(t);
            var cast = GameDraw.CastOf(chara);
            if (cast != null)
                GameDraw.CastBar(dl, cur, new Vector2(w, ch), cast.Value, ColorPalette.Resolve(t.ColorCastSlot, t.ColorCast), true, true, true,
                                 t.TextValue, t.TextValue);
            cur.Y += ch;
        }

        // Zeile 4: Statuseffekte
        if (t.ShowStatus)
        {
            cur.Y += 4f * S;
            GameDraw.StatusRow(dl, cur, w, chara, t.StatusIconSize * S, t.MaxStatus, t.OwnStatusOnly, true);
            cur.Y += StatusHeight(t);
        }

        // Zeile 5: Ziel des Ziels
        if (t.ShowTargetOfTarget)
        {
            cur.Y += 3f * S;
            var tot = obj.TargetObject;
            if (tot != null)
            {
                var txt = "› " + tot.Name.TextValue;
                if (tot is ICharacter tc && tc.MaxHp > 0) txt += $"  {Bars.Percent((float)tc.CurrentHp / tc.MaxHp)}";
                TextRenderer.DrawAligned(dl, cur, cur + new Vector2(w, SmallLine(t, smallAuto)), txt, t.TextSmall, smallAuto, 0f, 0f);
            }

            cur.Y += SmallLine(t, smallAuto);
        }

        return new Vector2(w, cur.Y - origin.Y);
    }

    /// <summary>Beispieldaten im Layout-Editor: Gegner mit LP, Wirken, Statuseffekten und Ziel des Ziels.</summary>
    private Vector2 DrawSample(ImDrawListPtr dl, Vector2 origin, TargetSettings t, float w, float barH, float nameAuto, float smallAuto)
    {
        var cur = origin;
        var sample = SampleData.Target;
        var focusMember = SampleData.Party[1];
        var name = focus ? focusMember.Name : sample.Name;
        var level = focus ? focusMember.Level : sample.Level;
        if (t.ShowLevel) name = $"{Loc.T("St.")} {level}  {name}";
        var dist = t.ShowDistance ? (focus ? "8 m" : "3 m") : string.Empty;
        cur.Y += NameRow(dl, cur, w, name, dist, t, nameAuto, smallAuto) + 3f * S;

        var color = focus ? ColorPalette.Resolve(t.ColorFriendSlot, t.ColorFriend) : ColorPalette.Resolve(t.ColorEnemySlot, t.ColorEnemy);
        var frac = focus ? focusMember.Hp : sample.Hp;
        var max = focus ? focusMember.MaxHp : sample.MaxHp;
        GameDraw.Bar(dl, cur, new Vector2(w, barH), frac, color, string.Empty, t.TextValue, GameDraw.HpText((uint)(max * frac), max, t.HpText),
                     t.TextValue, focus ? 0.2f : 0f);
        cur.Y += barH;

        if (t.ShowCast)
        {
            cur.Y += 3f * S;
            var ch = CastHeight(t);
            GameDraw.CastBar(dl, cur, new Vector2(w, ch), SampleData.Cast(0.3f, focus ? 0.5f : 0f), ColorPalette.Resolve(t.ColorCastSlot, t.ColorCast),
                             true, true, true, t.TextValue, t.TextValue);
            cur.Y += ch;
        }

        if (t.ShowStatus)
        {
            cur.Y += 4f * S;
            SampleData.StatusRow(dl, cur, w, t.StatusIconSize * S, t.MaxStatus, true, focus ? 3 : 0);
            cur.Y += StatusHeight(t);
        }

        if (t.ShowTargetOfTarget)
        {
            cur.Y += 3f * S;
            TextRenderer.DrawAligned(dl, cur, cur + new Vector2(w, SmallLine(t, smallAuto)), $"› {sample.TargetOf}  {Bars.Percent(SampleData.Party[0].Hp)}",
                                     t.TextSmall, smallAuto, 0f, 0f);
            cur.Y += SmallLine(t, smallAuto);
        }

        return new Vector2(w, cur.Y - origin.Y);
    }

    private static float CastHeight(TargetSettings t) => MathF.Max(10f * S, t.BarHeight * S * 0.8f);
    private static float StatusHeight(TargetSettings t) => t.StatusIconSize * S + MathF.Round(t.StatusIconSize * S * 0.42f);
    /// <summary>Sichtbare Zeilenhöhe (Großbuchstaben-Oberkante bis Unterlänge), damit Abstände nach oben und unten gleich wirken.</summary>
    private static float InkLine(TextStyle style, float auto)
    {
        var ink = TextRenderer.MeasureInk(style, "Ag", auto);
        return ink.Empty ? 0f : MathF.Ceiling(ink.Bottom - ink.CapTop);
    }

    private static float SmallLine(TargetSettings t, float auto) => InkLine(t.TextSmall, auto);

    /// <summary>
    /// Zeile 1: Name links, Entfernung rechts, beide auf derselben Grundlinie; Name wird verkleinert statt die Entfernung zu berühren.
    /// Gibt die Zeilenhöhe zurück.
    /// </summary>
    private static float NameRow(ImDrawListPtr dl, Vector2 cur, float w, string name, string dist, TargetSettings t, float nameAuto, float smallAuto)
    {
        var line = MathF.Max(InkLine(t.TextName, nameAuto), dist.Length > 0 ? InkLine(t.TextSmall, smallAuto) : 0f);
        var nameInk = TextRenderer.MeasureInk(t.TextName, name, nameAuto);
        var baseBox = cur + new Vector2(w, nameInk.Empty ? line : nameInk.CapHeight);
        var di = dist.Length > 0 ? TextRenderer.DrawAligned(dl, cur, baseBox, dist, t.TextSmall, smallAuto, 1f, 1f) : default;
        var maxName = w - (di.Empty ? 0f : di.Width + Spacing.Sm * S);
        var f = nameInk.Width > maxName && maxName > 0 ? MathF.Max(0.3f, maxName / nameInk.Width) : 1f;
        // Verkleinerter Name: Grundlinie bleibt
        TextRenderer.DrawAligned(dl, cur, baseBox, name, t.TextName, nameAuto, 0f, 1f, 0f, f);
        return line;
    }

    private float CalcHeight(TargetSettings t, float nameAuto, float smallAuto)
    {
        var h = MathF.Max(InkLine(t.TextName, nameAuto), t.ShowDistance ? InkLine(t.TextSmall, smallAuto) : 0f) + 3f * S + t.BarHeight * S;
        if (t.ShowCast) h += 3f * S + CastHeight(t);
        if (t.ShowStatus) h += 4f * S + StatusHeight(t);
        if (t.ShowTargetOfTarget) h += 3f * S + SmallLine(t, smallAuto);
        return h;
    }
}

// ---------------------------------------------------------------------------------------------
/// <summary>Gruppenliste (auch Begleiter, Vertraute und Gruppen-Suche).</summary>
public sealed unsafe class PartyWindow : GameUiWindow
{
    public PartyWindow() : base("simplify.party", "Gruppenliste") { }

    private static PartySettings P => Ui.Party;
    public override ElementSettings Settings => P;
    public override string[] NativeAddons { get; } = { "_PartyList" };
    protected override bool Interactive => P.Clickable;
    protected override bool HasSample => true;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(24f * S), MathF.Round(screen.Y * 0.28f));

    private readonly record struct Member(int Index, uint EntityId, string Name, IBattleChara? Chara);

    private static int Collect(Member[] into)
    {
        var hud = AgentHUD.Instance();
        if (hud == null) return 0;
        var n = 0;
        var count = Math.Min((int)hud->PartyMemberCount, hud->PartyMembers.Length);
        for (var i = 0; i < count && n < into.Length; i++)
        {
            ref var m = ref hud->PartyMembers[i];
            if (m.EntityId == 0 && m.Object == null) continue;
            IBattleChara? chara = m.Object != null ? Plugin.ObjectTable.CreateObjectReference((nint)m.Object) as IBattleChara : null;
            var name = chara?.Name.TextValue ?? m.Name.ToString() ?? string.Empty;
            into[n++] = new Member(i, m.EntityId, name, chara);
        }

        return n;
    }

    public override bool DrawConditions()
    {
        if (!base.DrawConditions()) return false;
        return LayoutMode.Active || HasContent;
    }

    public override bool HasContent
    {
        get
        {
            if (P.ShowWhenSolo) return true;
            var hud = AgentHUD.Instance();
            return hud != null && hud->PartyMemberCount > 1;
        }
    }

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var p = P;
        var members = new Member[10];
        var n = Collect(members);
        var rowH = p.RowHeight * S;
        var sp = p.Spacing * S;
        var iconW = MathF.Round(rowH * 0.6f * 0.75f);
        var statusW = p.ShowStatus ? p.MaxStatus * (iconW + 2f * S) + 4f * S : 0f;
        // Als Teil der Kombi-Komponente: vorgegebene Breite gilt für Leisten + Statusspalte zusammen
        var w = ForcedWidth is { } fw ? MathF.Max(60f * S, fw - statusW) : WidthPx(p.Width);

        if (Sample)
        {
            // Beispieldaten im Layout-Editor: volle Gruppe
            var sc = origin;
            for (var k = 0; k < SampleData.Party.Length; k++)
            {
                SampleRow(dl, sc, w, rowH, SampleData.Party[k], k == 0);
                if (p.ShowStatus)
                    SampleData.StatusRow(dl, new Vector2(sc.X + w + 4f * S, sc.Y + 2f * S), statusW, rowH * 0.6f, Math.Min(p.MaxStatus, 1 + k % 4), false, k * 2);
                sc.Y += rowH + sp;
            }

            return new Vector2(w + statusW, sc.Y - sp - origin.Y);
        }

        if (n == 0)
        {
            var h = 4 * rowH + 3 * sp;
            Placeholder(dl, origin, origin + new Vector2(w, h), "Gruppenliste");
            return new Vector2(w + statusW, h);
        }

        var target = GameServices.Instance?.Targets?.Target?.EntityId ?? 0;
        var cur = origin;
        for (var k = 0; k < n; k++)
        {
            DrawRow(dl, cur, w, rowH, members[k], target, layout);
            if (p.ShowStatus && members[k].Chara != null)
                GameDraw.StatusRow(dl, new Vector2(cur.X + w + 4f * S, cur.Y + 2f * S), statusW, members[k].Chara, rowH * 0.6f, p.MaxStatus, false, false);
            cur.Y += rowH + sp;
        }

        return new Vector2(w + statusW, cur.Y - sp - origin.Y);
    }

    private void DrawRow(ImDrawListPtr dl, Vector2 pos, float w, float rowH, Member m, uint target, bool layout)
    {
        var p = P;
        var c = m.Chara;
        var inRange = c != null;
        var alpha = inRange ? 1f : 0.45f;
        var x = pos.X;

        if (p.HighlightTarget && target != 0 && m.EntityId == target)
            dl.AddRectFilled(pos - new Vector2(3f * S), pos + new Vector2(w, rowH) + new Vector2(3f * S),
                             Theme.U32(Theme.Alpha(Theme.Accent, 0.22f)), 6f * S);

        if (p.ShowJobIcon)
        {
            if (c != null) GameDraw.JobIcon(dl, pos, rowH, c.ClassJob.RowId);
            x += rowH + 4f * S;
        }

        var bw = pos.X + w - x;
        var nameH = MathF.Round(rowH * 0.42f);
        var hpH = MathF.Round(rowH * (p.ShowResource ? 0.36f : 0.52f));
        var mpH = p.ShowResource ? MathF.Max(2f, rowH - nameH - hpH - 2f * S) : 0f;

        // Name links, Wirken rechts in der Namenszeile
        PartyName(dl, x, pos.Y, bw, nameH, m.Name, alpha);
        var cast = p.ShowCast ? GameDraw.CastOf(c) : null;
        if (cast != null)
        {
            var cw = bw * 0.33f;
            var cp = new Vector2(x + bw - cw, pos.Y + nameH * 0.25f);
            Bars.Track(dl, cp, new Vector2(cw, nameH * 0.5f), nameH * 0.25f);
            Bars.FillPart(dl, cp, new Vector2(cw, nameH * 0.5f), 0f, cast.Value.Frac, nameH * 0.25f, ColorPalette.Resolve(ColorPalette.Gold, Vector4.One));
        }

        var hpPos = new Vector2(x, pos.Y + nameH);
        if (c != null && c.MaxHp > 0)
        {
            var hpCol = ColorPalette.Resolve(p.ColorHpSlot, p.ColorHp);
            var frac = (float)c.CurrentHp / c.MaxHp;
            if (frac <= Plugin.Configuration.HpLowThreshold && c.CurrentHp > 0) hpCol = Plugin.Configuration.ColorHpLowResolved;
            GameDraw.Bar(dl, hpPos, new Vector2(bw, hpH), frac, hpCol, string.Empty, p.TextValue,
                         TextRenderer.Number(c.CurrentHp, Plugin.Configuration.VitalsNumberFormat), p.TextValue, c.ShieldPercentage / 100f);
            if (p.ShowResource)
            {
                var (_, rc, rm, _) = Resource(c);
                var mp = new Vector2(x, hpPos.Y + hpH + 2f * S);
                Bars.Track(dl, mp, new Vector2(bw, mpH), mpH / 2f);
                if (rm > 0) Bars.FillPart(dl, mp, new Vector2(bw, mpH), 0f, (float)rc / rm, mpH / 2f, ColorPalette.Resolve(p.ColorMpSlot, p.ColorMp));
            }
        }
        else
            GameDraw.Bar(dl, hpPos, new Vector2(bw, hpH), 0f, Theme.P.TextDim, string.Empty, p.TextValue, string.Empty, p.TextValue);

        // Klicks: links = Ziel, rechts = Menü des Spiels
        if (!layout && p.Clickable)
        {
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton($"##pm{m.Index}", new Vector2(w, rowH), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            if (ImGui.IsItemClicked(ImGuiMouseButton.Left) && c != null && GameServices.Instance?.Targets != null)
                GameServices.Instance.Targets.Target = c;
            else if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                OpenMenu(m.Index);
        }
    }

    /// <summary>
    /// Name in der Namenszeile: Grundlinie bei 74 % der Zeile, damit Unterlängen nicht auf der LP-Leiste darunter liegen
    /// (vorher stand der Text ab Zeilenoberkante in voller Zeilenhöhe und berührte die Leiste).
    /// </summary>
    private static void PartyName(ImDrawListPtr dl, float x, float top, float bw, float nameH, string name, float alpha)
    {
        var p = P;
        var auto = nameH * 0.92f;
        var maxW = bw * 0.65f;
        var ink = TextRenderer.MeasureInk(p.TextName, name, auto);
        var shown = ink.Width > maxW ? Widgets.Ellipsize(name, maxW) : name;
        TextRenderer.DrawAligned(dl, new Vector2(x, top), new Vector2(x + bw, top + MathF.Round(nameH * 0.74f)), shown, p.TextName, auto, 0f, 1f,
                                 0f, 1f, alpha);
    }

    private static void SampleRow(ImDrawListPtr dl, Vector2 pos, float w, float rowH, SampleData.Member m, bool targeted)
    {
        var p = P;
        var x = pos.X;
        if (p.HighlightTarget && targeted)
            dl.AddRectFilled(pos - new Vector2(3f * S), pos + new Vector2(w, rowH) + new Vector2(3f * S),
                             Theme.U32(Theme.Alpha(Theme.Accent, 0.22f)), 6f * S);
        if (p.ShowJobIcon)
        {
            GameDraw.JobIcon(dl, pos, rowH, m.Job);
            x += rowH + 4f * S;
        }

        var bw = pos.X + w - x;
        var nameH = MathF.Round(rowH * 0.42f);
        var hpH = MathF.Round(rowH * (p.ShowResource ? 0.36f : 0.52f));
        var mpH = p.ShowResource ? MathF.Max(2f, rowH - nameH - hpH - 2f * S) : 0f;
        PartyName(dl, x, pos.Y, bw, nameH, m.Name, 1f);
        if (p.ShowCast && m.Casting)
        {
            var cw = bw * 0.33f;
            var cp = new Vector2(x + bw - cw, pos.Y + nameH * 0.25f);
            Bars.Track(dl, cp, new Vector2(cw, nameH * 0.5f), nameH * 0.25f);
            Bars.FillPart(dl, cp, new Vector2(cw, nameH * 0.5f), 0f, SampleData.Cast().Frac, nameH * 0.25f, ColorPalette.Resolve(ColorPalette.Gold, Vector4.One));
        }

        var hpPos = new Vector2(x, pos.Y + nameH);
        var hpCol = ColorPalette.Resolve(p.ColorHpSlot, p.ColorHp);
        if (m.Hp <= Plugin.Configuration.HpLowThreshold) hpCol = Plugin.Configuration.ColorHpLowResolved;
        GameDraw.Bar(dl, hpPos, new Vector2(bw, hpH), m.Hp, hpCol, string.Empty, p.TextValue,
                     TextRenderer.Number((uint)(m.MaxHp * m.Hp), Plugin.Configuration.VitalsNumberFormat), p.TextValue);
        if (p.ShowResource)
        {
            var mp = new Vector2(x, hpPos.Y + hpH + 2f * S);
            Bars.Track(dl, mp, new Vector2(bw, mpH), mpH / 2f);
            Bars.FillPart(dl, mp, new Vector2(bw, mpH), 0f, m.Mp, mpH / 2f, ColorPalette.Resolve(p.ColorMpSlot, p.ColorMp));
        }
    }

    private static (string, uint, uint, Vector4) Resource(IBattleChara c)
    {
        var job = c.ClassJob.RowId;
        if (job is >= 8 and <= 15) return ("CP", c.CurrentCp, c.MaxCp, Vector4.One);
        if (job is >= 16 and <= 18) return ("GP", c.CurrentGp, c.MaxGp, Vector4.One);
        return ("MP", c.CurrentMp, c.MaxMp, Vector4.One);
    }

    private static void OpenMenu(int index)
    {
        try
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("_PartyList").Address;
            var hud = AgentHUD.Instance();
            if (addon == null || hud == null) return;
            hud->OpenContextMenuFromPartyAddon(addon->Id, index);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "[Simplify] Gruppenmenü konnte nicht geöffnet werden");
        }
    }
}

// ---------------------------------------------------------------------------------------------
/// <summary>Feindliste: Gegner, die gerade Feindseligkeit gegen dich haben.</summary>
public sealed unsafe class EnemyWindow : GameUiWindow
{
    public EnemyWindow() : base("simplify.enemies", "Feindliste") { }

    private static EnemySettings E => Ui.Enemies;
    public override ElementSettings Settings => E;
    public override string[] NativeAddons { get; } = { "_EnemyList" };
    protected override bool Interactive => E.Clickable;
    protected override bool HasSample => true;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X - size.X - 40f * S), MathF.Round(screen.Y * 0.40f));

    private static int Count()
    {
        var ui = UIState.Instance();
        return ui == null ? 0 : Math.Clamp(ui->Hater.HaterCount, 0, ui->Hater.Haters.Length);
    }

    public override bool DrawConditions()
    {
        if (!base.DrawConditions()) return false;
        return LayoutMode.Active || Count() > 0;
    }

    public override bool HasContent => Count() > 0;

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var e = E;
        var w = WidthPx(e.Width);
        var rowH = e.RowHeight * S;
        var sp = e.Spacing * S;
        if (Sample)
        {
            // Beispieldaten im Layout-Editor
            var sn = Math.Min(SampleData.Enemies.Length, Math.Max(1, e.MaxRows));
            var sc = origin;
            for (var i = 0; i < sn; i++)
            {
                var se = SampleData.Enemies[i];
                if (i == 0)
                    dl.AddRectFilled(sc - new Vector2(3f * S), sc + new Vector2(w, rowH) + new Vector2(3f * S),
                                     Theme.U32(Theme.Alpha(Theme.Accent, 0.22f)), 5f * S);
                if (e.ShowCast && i == 1)
                    GameDraw.CastBar(dl, sc, new Vector2(w, rowH), SampleData.Cast(0.4f), ColorPalette.Resolve(ColorPalette.Gold, Vector4.One), false, true, true,
                                     e.TextName, e.TextName);
                else
                    GameDraw.Bar(dl, sc, new Vector2(w, rowH), se.Hp, ColorPalette.Resolve(e.ColorHpSlot, e.ColorHp), Widgets.Ellipsize(se.Name, w * 0.7f),
                                 e.TextName, e.ShowEnmity ? $"{se.Enmity} %" : Bars.Percent(se.Hp), e.TextName);
                sc.Y += rowH + sp;
            }

            return new Vector2(w, sc.Y - sp - origin.Y);
        }

        var n = Math.Min(Count(), Math.Max(1, e.MaxRows));
        if (n == 0)
        {
            var h = 3 * rowH + 2 * sp;
            Placeholder(dl, origin, origin + new Vector2(w, h), "Feindliste");
            return new Vector2(w, h);
        }

        var ui = UIState.Instance();
        var target = GameServices.Instance?.Targets?.Target?.EntityId ?? 0;
        var cur = origin;
        for (var i = 0; i < n; i++)
        {
            var hater = ui->Hater.Haters[i];
            var chara = Plugin.ObjectTable.SearchByEntityId(hater.EntityId) as IBattleChara;
            var name = chara?.Name.TextValue ?? hater.NameString;
            var frac = chara != null && chara.MaxHp > 0 ? (float)chara.CurrentHp / chara.MaxHp : 0f;

            if (target != 0 && hater.EntityId == target)
                dl.AddRectFilled(cur - new Vector2(3f * S), cur + new Vector2(w, rowH) + new Vector2(3f * S),
                                 Theme.U32(Theme.Alpha(Theme.Accent, 0.22f)), 5f * S);

            var right = e.ShowEnmity ? $"{hater.Enmity} %" : Bars.Percent(frac);
            var cast = e.ShowCast ? GameDraw.CastOf(chara) : null;
            if (cast != null)
                GameDraw.CastBar(dl, cur, new Vector2(w, rowH), cast.Value, ColorPalette.Resolve(ColorPalette.Gold, Vector4.One), false, true, true,
                                 e.TextName, e.TextName);
            else
                GameDraw.Bar(dl, cur, new Vector2(w, rowH), frac, ColorPalette.Resolve(e.ColorHpSlot, e.ColorHp), Widgets.Ellipsize(name, w * 0.7f),
                             e.TextName, right, e.TextName);

            if (!layout && e.Clickable && chara != null)
            {
                ImGui.SetCursorScreenPos(cur);
                if (ImGui.InvisibleButton($"##en{i}", new Vector2(w, rowH)) && GameServices.Instance?.Targets != null)
                    GameServices.Instance.Targets.Target = chara;
            }

            cur.Y += rowH + sp;
        }

        return new Vector2(w, cur.Y - sp - origin.Y);
    }
}

// ---------------------------------------------------------------------------------------------
public enum ChipKind
{
    Money,
    Inventory,
}

/// <summary>Kleine Anzeige: Gil oder belegte Inventarplätze.</summary>
public sealed unsafe class ChipWindow : GameUiWindow
{
    private readonly ChipKind kind;

    public ChipWindow(ChipKind kind) : base(kind == ChipKind.Money ? "simplify.money" : "simplify.inventory",
                                            kind == ChipKind.Money ? "Gil" : "Inventarplätze")
    {
        this.kind = kind;
        NativeAddons = kind == ChipKind.Money ? new[] { "_Money" } : new[] { "_BagWidget" };
    }

    private ChipSettings C => kind == ChipKind.Money ? Ui.Money : Ui.Inventory;

    /// <summary>Gil/Inventar nur an einer Stelle: steckt es schon in einer Kombi, ist das eigene Element gesperrt.</summary>
    protected override string? Blocked => kind == ChipKind.Money
        ? MainMenuWindow.CombinesGil ? MainMenuWindow.InMainMenuText : GameUi.CombinedGilActive ? InCombinedText : null
        : MainMenuWindow.CombinesInventory ? MainMenuWindow.InMainMenuText : null;

    protected override bool Enabled => base.Enabled && Blocked == null;
    public override ElementSettings Settings => C;
    protected override bool HasSample => true;
    public override string[] NativeAddons { get; }

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) => kind == ChipKind.Money
        ? new Vector2(MathF.Round(screen.X - size.X - 30f * S), MathF.Round(screen.Y - size.Y - 90f * S))
        : new Vector2(MathF.Round(screen.X - size.X - 30f * S), MathF.Round(screen.Y - size.Y - 60f * S));

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        ChipDraw.UseSample = Sample;
        try { return ChipDraw.Draw(dl, origin, kind, C, SharedChips.Height(kind, S)); }
        finally { ChipDraw.UseSample = false; }
    }
}

/// <summary>Zeichnet Gil bzw. belegte Inventarplätze (Symbol + Zahl); genutzt vom eigenen Element, dem Hauptmenü und der kombinierten Leiste.</summary>
public static unsafe class ChipDraw
{
    private static float S => HudScale.S;

    /// <summary>Beispielwerte statt echter (Layout-Editor, „Beispieldaten anzeigen“); nur während des Zeichnens gesetzt.</summary>
    public static bool UseSample { get; set; }

    public static string Text(ChipKind kind, ChipSettings c)
    {
        if (UseSample) return kind == ChipKind.Money ? TextRenderer.Number(1_234_567, c.Format) : "112/140";
        var inv = InventoryManager.Instance();
        if (kind == ChipKind.Money)
            return TextRenderer.Number(inv != null ? inv->GetGil() : 0, c.Format);
        var free = inv != null ? inv->GetEmptySlotsInBag() : 0;
        return $"{140 - free}/140";
    }

    /// <summary>Breite und Höhe bei Mindesthöhe <paramref name="minH"/>, ohne zu zeichnen.</summary>
    public static Vector2 Measure(ChipKind kind, ChipSettings c, float minH, string? text = null)
    {
        var auto = minH * 0.9f;
        var ts = TextRenderer.Measure(c.Text, text ?? Text(kind, c), auto);
        var h = MathF.Max(ts.Y, minH);
        return new Vector2((c.ShowIcon ? h + Gap(h) : 0f) + ts.X, h);
    }

    /// <summary>Abstand Symbol–Zahl, relativ zur Höhe (gleich an allen Orten).</summary>
    private static float Gap(float h) => MathF.Round(h * 0.28f);

    public static Vector2 Draw(ImDrawListPtr dl, Vector2 origin, ChipKind kind, ChipSettings c, float minH, string? text = null)
    {
        text ??= Text(kind, c);
        var auto = minH * 0.9f;
        var ts = TextRenderer.Measure(c.Text, text, auto);
        var h = MathF.Max(ts.Y, minH);
        var x = origin.X;
        if (c.ShowIcon)
        {
            if (kind == ChipKind.Money)
            {
                var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new GameIconLookup(65002));
                dl.AddImage(wrap.Handle, origin, origin + new Vector2(h));
            }
            else
            {
                // Nach Glyphengrenzen mittig im Symbolfeld (Spacing.Icon), nicht nach Zeilenhöhe
                Spacing.Icon(dl, origin + new Vector2(h / 2f), FontAwesomeIcon.Briefcase, Theme.U32(c.Text.TextColor), 1f, h * 0.72f);
            }

            x += h + Gap(h);
        }

        TextRenderer.DrawAligned(dl, new Vector2(x, origin.Y), new Vector2(x + ts.X, origin.Y + h), text, c.Text, auto, 0f, 0.5f);
        return new Vector2(x - origin.X + ts.X, h);
    }
}
