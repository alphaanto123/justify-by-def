using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;

namespace Simplify.Hud;

/// <summary>Kombiniertes Element: Limitrausch, LP/MP, Kommandoleiste(n) und Erfahrung in einem Block.</summary>
public sealed class CombinedWindow : HudWindow
{
    public CombinedWindow() : base("simplify.combined", "Kommandoleiste (kombiniert)") { }

    protected override bool Combined => true;

    protected override bool Enabled => Visibility.CombinedActive;
    protected override void SetEnabled(bool on)
    {
        if (on)
        {
            Cfg.HotbarsEnabled = true;
            Cfg.HotbarForm = HotbarForm.Combined;
        }
        else
            Cfg.HotbarForm = HotbarForm.Classic;
    }

    protected override bool Interactive => true;
    protected override bool OwnPanel => true;
    protected override bool HasSample => StatusEffects.Active || Cfg.CombinedGil;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X / 2f - size.X / 2f), MathF.Round(screen.Y - size.Y - 36f * S));

    /// <summary>Vitalleiste als Kreis neben/über den Leisten (statt als Leistenzeile)?</summary>
    private static bool RingActive => Cfg.CombinedVitals && Cfg.Ring.CombinedShape == VitalShape.Ring && Plugin.ObjectTable.LocalPlayer != null;

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        // Statuseffekt-Bereiche links/rechts/oben reservieren, die Leisten liegen dazwischen
        (float, float, float, float) reserved;
        using (HudScale.Push(Fs)) reserved = StatusEffects.Reserve();
        var (left, right, top, bottom) = reserved;
        var ring = RingActive;
        var place = Cfg.Ring.CombinedPlace;
        float d;
        using (HudScale.Push(Fv)) d = ring ? VitalRing.Diameter : 0f;
        var gap = ring ? Cfg.Ring.Spacing * S : 0f;
        // Oben: Kreis mittig über den Leisten, obere Statuseffekte links und rechts daneben
        // Gemeinsamer Hintergrund um den Kreis ragt um den Innenabstand über den Kreis hinaus: mit einplanen,
        // sonst schneidet das Fenster die Rundung ab, wenn daneben kein Statusbereich liegt
        var over = ring && Cfg.Ring.Background ? MathF.Max(4f * S, Entry.Look.PadPx) : 0f;
        if (ring && place == RingPlace.Top) top = MathF.Max(top, d + gap + over);
        var ringL = ring && place == RingPlace.Left ? d + gap + over : 0f;
        var ringR = ring && place == RingPlace.Right ? d + gap + over : 0f;
        var bodyH = BodyHeight();
        var shiftY = ring && place != RingPlace.Top && d + 2f * over > bodyH ? (d + 2f * over - bodyH) / 2f : 0f;

        var bodyMin = origin + new Vector2(left + ringL, top + shiftY);
        var bodySize = new Vector2(BodyWidth(), bodyH);
        var ringMin = place switch
        {
            RingPlace.Left => new Vector2(bodyMin.X - gap - d, bodyMin.Y + (bodySize.Y - d) / 2f),
            RingPlace.Right => new Vector2(bodyMin.X + bodySize.X + gap, bodyMin.Y + (bodySize.Y - d) / 2f),
            _ => new Vector2(bodyMin.X + (bodySize.X - d) / 2f, bodyMin.Y - gap - d),
        };

        // Gemeinsamer Hintergrund für Leisten und Kreis (statt der Rechteck-Fläche in DrawBody)
        mergedPanel = ring && Cfg.Ring.Background;
        if (mergedPanel)
            VitalRing.DrawMergedPanel(dl, Entry.Look, bodyMin, bodyMin + bodySize, place, ringMin + new Vector2(d / 2f),
                                      d / 2f + MathF.Max(4f * S, Entry.Look.PadPx));
        var body = DrawBody(dl, bodyMin, layout);
        mergedPanel = false;
        StatusEffects.TopHole = null;
        if (ring)
        {
            var player = Plugin.ObjectTable.LocalPlayer!;
            var rp = new Vector2(MathF.Max(2f * S, Entry.Look.PadPx * 0.5f));
            using (HudScale.Push(Fv))
            using (ColorLevels.Part(Id, "vitals", ringMin - rp, ringMin + new Vector2(d) + rp, Entry.Look.Opacity, d / 2f + rp.X, ImDrawFlags.None, dl))
                VitalRing.Draw(dl, ringMin, player, ImGui.GetIO().DeltaTime);
            if (place == RingPlace.Top) StatusEffects.TopHole = (ringMin.X - 4f * S, ringMin.X + d + 4f * S);
        }

        // Statuseffekte um Leisten + seitlichen Kreis herum
        var extMin = new Vector2(bodyMin.X - ringL, bodyMin.Y - shiftY);
        var extMax = new Vector2(bodyMin.X + body.X + ringR, bodyMin.Y + body.Y + shiftY);
        using (HudScale.Push(Fs))
        using (ColorLevels.Part(Id, "status")) StatusEffects.Draw(dl, extMin, extMax, layout, Sample);
        StatusEffects.TopHole = null;
        var total = new Vector2(left + ringL + body.X + ringR + right, top + body.Y + 2f * shiftY + bottom);

        // Panel im Layout-Editor: Teil unter der Maus markieren (Gruppen-Ids aus ConfigWindow.DrawCombinedGroups)
        if (layout && Widgets.GroupUnderMouse is { } part && part.StartsWith("cmb.", StringComparison.Ordinal))
        {
            Parts.Clear();
            switch (part)
            {
                case "cmb.bars": if (barsRect is { } b) Parts.Add(b); break;
                case "cmb.vitals":
                    if (ring) Parts.Add((ringMin, ringMin + new Vector2(d)));
                    else if (vitalsRect is { } v) Parts.Add(v);
                    break;
                case "cmb.exp": if (expRect is { } e) Parts.Add(e); break;
                case "cmb.status":
                    if (left > 0) Parts.Add((origin, origin + new Vector2(left, total.Y)));
                    if (right > 0) Parts.Add((origin + new Vector2(total.X - right, 0), origin + total));
                    if (top > 0 && !(ring && place == RingPlace.Top && top <= d + gap)) Parts.Add((origin + new Vector2(left, 0), origin + new Vector2(total.X - right, top)));
                    if (bottom > 0) Parts.Add((origin + new Vector2(left, total.Y - bottom), origin + new Vector2(total.X - right, total.Y)));
                    break;
                default: Parts.Add((origin, origin + total)); break;
            }

            var acc = Theme.Accent;
            foreach (var (a, z) in Parts)
            {
                dl.AddRectFilled(a - new Vector2(2f * S), z + new Vector2(2f * S), ImGui.GetColorU32(acc with { W = 0.18f }), 4f * S);
                dl.AddRect(a - new Vector2(2f * S), z + new Vector2(2f * S), ImGui.GetColorU32(acc), 4f * S, ImDrawFlags.None, 2f * S);
            }
        }

        return total;
    }

    private static readonly System.Collections.Generic.List<(Vector2, Vector2)> Parts = new();
    private (Vector2, Vector2)? barsRect, vitalsRect, expRect;

    private bool mergedPanel;

    // Größe der Teile (Panel „Größe“, Teil-Ids wie bei den Farben): Leisten, Vitalleisten, Erfahrung, Statuseffekte
    private static float Fb => HudScale.Part("bars");
    private static float Fv => HudScale.Part("vitals");
    private static float Fe => HudScale.Part("exp");
    private static float Fs => HudScale.Part("status");

    private float BodyWidth()
    {
        var look0 = Cfg.SlotsFor("simplify.combined");
        return 12 * look0.SlotSize * S * Fb + 11 * look0.SlotSpacing * S * Fb + 2 * Entry.Look.PadPx;
    }

    private float BodyHeight()
    {
        var look0 = Cfg.SlotsFor("simplify.combined");
        return CalcHeight(look0.SlotSize * S * Fb, look0.SlotSpacing * S * Fb, Entry.Look.PadPx);
    }

    private Vector2 DrawBody(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var cfg = Cfg;
        var player = Plugin.ObjectTable.LocalPlayer;
        var dt = ImGui.GetIO().DeltaTime;
        var look0 = cfg.SlotsFor("simplify.combined");
        var slot = look0.SlotSize * S * Fb;
        var sp = look0.SlotSpacing * S * Fb;
        var look = Entry.Look;
        var inner = look.PadPx;
        var width = 12 * slot + 11 * sp;
        var height = CalcHeight(slot, sp, inner);

        if (!mergedPanel) look.Draw(dl, origin, origin + new Vector2(width + inner * 2, height));

        var cur = origin + new Vector2(inner);
        barsRect = vitalsRect = expRect = null;
        if (player != null) Bars.CheckJob(player);

        // Erfahrungsleiste wahlweise ganz oben
        void DrawExp()
        {
            using var part = HudScale.Push(Fe);
            var h = cfg.ExpHeight * S;
            var textTop = cur;
            var above = Bars.ExpTextAboveHeight(h);
            using var ep = ColorLevels.Part(Id, "exp", textTop - PartPad(sp), textTop + new Vector2(width, above + h) + PartPad(sp), look.Opacity,
                                            PartRound(look, above + h + sp), ImDrawFlags.None, dl);
            cur.Y += above;
            Bars.Exp(dl, cur, new Vector2(width, h), dt);
            expRect = (textTop, cur + new Vector2(width, h));
            cur.Y += h + sp;
        }

        if (cfg.CombinedExp && cfg.CombinedExpTop) DrawExp();

        if (cfg.CombinedLimitBreak && (Bars.HasLimitBreak() || layout))
        {
            var h = LbHeight;
            using (HudScale.Push(Fv)) Bars.LimitBreak(dl, cur, new Vector2(width, h), dt);
            cur.Y += h + sp;
        }

        if (cfg.CombinedVitals && player != null && !RingActive)
        {
            var h = cfg.VitalsBarHeight * S * Fv;
            using var vp = ColorLevels.Part(Id, "vitals", cur - PartPad(sp), cur + new Vector2(width, h) + PartPad(sp), look.Opacity,
                                            PartRound(look, h + sp), ImDrawFlags.None, dl);
            var (_, _, resMax, _) = Bars.Resource(player);
            var showRes = cfg.VitalsShowResource && resMax > 0;
            var hpW = showRes ? (width - sp) / 2f : width;
            using (HudScale.Push(Fv))
            {
                Bars.Hp(dl, cur, new Vector2(hpW, h), player, dt);
                if (showRes)
                    Bars.Res(dl, cur + new Vector2(hpW + sp, 0), new Vector2(hpW, h), player, dt);
            }
            vitalsRect = (cur, cur + new Vector2(width, h));
            cur.Y += h + sp;
        }

        var barsTop = cur;
        var rowsH = cfg.CombinedRows * (slot + sp) - sp;
        using (cfg.CombinedRows > 0
                   ? ColorLevels.Part(Id, "bars", barsTop - PartPad(sp), barsTop + new Vector2(width, rowsH) + PartPad(sp), look.Opacity,
                                      PartRound(look, rowsH + sp), ImDrawFlags.None, dl)
                   : ColorLevels.PartScope.None)
        for (var r = 0; r < cfg.CombinedRows; r++)
        {
            Vector2 size;
            using (HudScale.Push(Fb)) size = HotbarSlots.DrawBar(dl, cur, r, 12, layout);
            cur.Y += size.Y + sp;
        }

        barsRect = (barsTop, new Vector2(barsTop.X + width, cur.Y - sp));

        if (cfg.CombinedExp && !cfg.CombinedExpTop) DrawExp();

        if (cfg.CombinedGil)
        {
            // Gil unten rechts (geteilte Komponente, Game.SharedChips)
            Game.ChipDraw.UseSample = Sample;
            var size = Game.ChipDraw.Measure(Game.ChipKind.Money, cfg.GameUi.Money, GilRowHeight);
            Game.ChipDraw.Draw(dl, new Vector2(cur.X + width - size.X, cur.Y), Game.ChipKind.Money, cfg.GameUi.Money, GilRowHeight);
            Game.ChipDraw.UseSample = false;
        }

        return new Vector2(width + inner * 2, height);
    }

    /// <summary>Rand der eigenen Fläche eines Teils (halber Abstand zwischen den Teilen).</summary>
    private static Vector2 PartPad(float sp) => new(MathF.Max(1f, sp * 0.5f));

    private static float PartRound(PanelStyle look, float h) => MathF.Min(look.Rounding * S * 0.6f, h / 2f);

    private static float GilRowHeight => Game.SharedChips.Height(Game.ChipKind.Money, S);

    private static float LbHeight => MathF.Max(5f * S * Fv, Cfg.VitalsBarHeight * S * Fv * 0.4f);

    private float CalcHeight(float slot, float sp, float inner)
    {
        var cfg = Cfg;
        var h = inner * 2;
        if (cfg.CombinedLimitBreak && (Bars.HasLimitBreak() || LayoutMode.Active)) h += LbHeight + sp;
        if (cfg.CombinedVitals && !RingActive) h += cfg.VitalsBarHeight * S * Fv + sp;
        h += cfg.CombinedRows * (slot + sp);
        if (cfg.CombinedExp)
            using (HudScale.Push(Fe))
                h += cfg.ExpHeight * S + Bars.ExpTextAboveHeight(cfg.ExpHeight * S);
        else h -= sp;
        if (cfg.CombinedGil) h += sp + Game.ChipDraw.Measure(Game.ChipKind.Money, cfg.GameUi.Money, GilRowHeight).Y;
        return h;
    }
}

/// <summary>Eine einzelne Kommandoleiste (klassische Form).</summary>
public sealed class HotbarWindow : HudWindow
{
    private readonly int bar;

    public HotbarWindow(int bar) : base($"simplify.bar{bar + 1}", $"Kommandoleiste {bar + 1}") => this.bar = bar;

    protected override bool Enabled => Visibility.StandaloneBar(bar);
    protected override string? Blocked => Visibility.InCombined(bar) ? InCombinedText : null;
    protected override string[] ReplacesAddons => new[] { bar == 0 ? "_ActionBar" : $"_ActionBar{bar:00}" };
    protected override void SetEnabled(bool on)
    {
        Cfg.Bars[bar].Enabled = on;
        if (on) Cfg.HotbarsEnabled = true;
    }

    protected override bool Interactive => true;

    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X / 2f - size.X / 2f), MathF.Round(screen.Y - 60f * S - (bar + 1) * (size.Y + 6f * S)));

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout) =>
        HotbarSlots.DrawBar(dl, origin, bar, Cfg.Bars[bar].Columns, layout);
}

/// <summary>Eigenständige Vitalleisten (LP, MP/SP/HP, Limitrausch).</summary>
public sealed class VitalsWindow : HudWindow
{
    public VitalsWindow() : base("simplify.vitals", "Vitalleisten") { }

    protected override bool HasSample => StatusEffects.Active;

    protected override bool Enabled => Visibility.StandaloneVitals;
    protected override string? Blocked => Visibility.CombinedActive && Cfg.CombinedVitals ? InCombinedText : null;
    protected override string[] ReplacesAddons => new[] { "_ParameterWidget" };
    protected override void SetEnabled(bool on) => Cfg.VitalsEnabled = on;


    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X / 2f - size.X / 2f), MathF.Round(screen.Y * 0.70f));

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        // Statuseffekt-Bereiche links/rechts/oben reservieren, die Leisten liegen dazwischen
        var (left, right, top, bottom) = StatusEffects.Reserve();
        var bodyMin = origin + new Vector2(left, top);
        var body = DrawBody(dl, bodyMin, layout);
        StatusEffects.Draw(dl, bodyMin, bodyMin + body, layout, Sample);
        return new Vector2(left + body.X + right, top + body.Y + bottom);
    }

    private Vector2 DrawBody(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var cfg = Cfg;
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null) return Vector2.Zero;
        Bars.CheckJob(player);

        var dt = ImGui.GetIO().DeltaTime;
        if (cfg.Ring.StandaloneShape == VitalShape.Ring)
        {
            // Kreis-Form: Kreis, darunter optional der Limitrausch in Kreisbreite
            var d = VitalRing.Diameter;
            VitalRing.Draw(dl, origin, player, dt);
            var bottomR = origin.Y + d;
            if (cfg.VitalsShowLimitBreak && (Bars.HasLimitBreak() || layout))
            {
                var lbH = MathF.Max(5f * S, cfg.VitalsBarHeight * S * 0.45f);
                Bars.LimitBreak(dl, new Vector2(origin.X, bottomR + cfg.VitalsSpacing * S), new Vector2(d, lbH), dt);
                bottomR += cfg.VitalsSpacing * S + lbH;
            }

            return new Vector2(d, bottomR - origin.Y);
        }

        var width = cfg.VitalsWidth * S;
        var h = cfg.VitalsBarHeight * S;
        var gap = cfg.VitalsSpacing * S;
        var (_, _, resMax, _) = Bars.Resource(player);
        var showRes = cfg.VitalsShowResource && resMax > 0;

        Vector2 resPos;
        float barW;
        if (cfg.VitalsLayout == VitalsLayout.SideBySide && showRes)
        {
            barW = (width - gap) / 2f;
            resPos = origin + new Vector2(barW + gap, 0);
        }
        else
        {
            barW = width;
            resPos = origin + new Vector2(0, h + gap);
        }

        Bars.Hp(dl, origin, new Vector2(showRes ? barW : width, h), player, dt);
        var bottom = origin.Y + h;
        if (showRes)
        {
            Bars.Res(dl, resPos, new Vector2(barW, h), player, dt);
            bottom = MathF.Max(bottom, resPos.Y + h);
        }

        if (cfg.VitalsShowLimitBreak && (Bars.HasLimitBreak() || layout))
        {
            var lbH = MathF.Max(5f * S, h * 0.45f);
            Bars.LimitBreak(dl, new Vector2(origin.X, bottom + gap), new Vector2(width, lbH), dt);
            bottom += gap + lbH;
        }

        return new Vector2(width, bottom - origin.Y);
    }
}

/// <summary>Eigenständige Erfahrungsleiste („Routineleiste“).</summary>
public sealed class ExpWindow : HudWindow
{
    public ExpWindow() : base("simplify.exp", "Erfahrungsleiste") { }

    protected override bool Enabled => Visibility.StandaloneExp;
    protected override string? Blocked => Visibility.CombinedActive && Cfg.CombinedExp ? InCombinedText : null;
    protected override string[] ReplacesAddons => new[] { "_Exp" };
    protected override void SetEnabled(bool on) => Cfg.ExpEnabled = on;


    protected override Vector2 DefaultPosition(Vector2 screen, Vector2 size) =>
        new(MathF.Round(screen.X / 2f - size.X / 2f), MathF.Round(screen.Y - size.Y - 12f * S));

    protected override Vector2 DrawContent(ImDrawListPtr dl, Vector2 origin, bool layout)
    {
        var size = new Vector2(Cfg.ExpWidth * S, Cfg.ExpHeight * S);
        // Bei sehr flacher Leiste steht der Text darüber: Platz dafür lassen
        var top = Bars.ExpTextAboveHeight(size.Y);
        Bars.Exp(dl, origin + new Vector2(0, top), size, ImGui.GetIO().DeltaTime);
        return size + new Vector2(0, top);
    }
}
