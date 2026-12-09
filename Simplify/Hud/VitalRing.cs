using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Simplify.Hud;

/// <summary>Form der Vitalleiste.</summary>
public enum VitalShape
{
    Bars,
    Ring,
}

/// <summary>Kreis-Form: LP und MP je als Halbkreis (LP links, MP rechts) oder als zwei ganze Ringe (LP außen).</summary>
public enum RingStyle
{
    Halves,
    Rings,
}

/// <summary>Wo die Werte im Kreis stehen.</summary>
public enum RingValuePos
{
    /// <summary>Ausgefüllte Halbkreise: in den Halbkreisen, sonst in der Mitte.</summary>
    Auto,
    Center,
    InHalves,
}

/// <summary>Wo der Kreis am kombinierten Element sitzt.</summary>
public enum RingPlace
{
    Top,
    Left,
    Right,
}

[Serializable]
public class VitalRingSettings
{
    /// <summary>Form der eigenständigen Vitalleiste.</summary>
    public VitalShape StandaloneShape { get; set; } = VitalShape.Bars;
    /// <summary>Form der Vitalleiste im kombinierten Element.</summary>
    public VitalShape CombinedShape { get; set; } = VitalShape.Bars;
    public RingPlace CombinedPlace { get; set; } = RingPlace.Top;
    public RingStyle Style { get; set; } = RingStyle.Halves;
    /// <summary>Durchmesser in Pixeln (bei Skalierung 1).</summary>
    public float Size { get; set; } = 120f;
    public float Thickness { get; set; } = 10f;
    /// <summary>Lücke zwischen den Halbkreisen bzw. Ringen.</summary>
    public float Gap { get; set; } = 3f;
    public bool ShowValues { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    /// <summary>Abstand zwischen Kreis und Leisten im kombinierten Element.</summary>
    public float Spacing { get; set; } = 6f;
    /// <summary>Kombiniertes Element: Hintergrund des Elements umschließt auch den Kreis (eine gemeinsame Fläche).</summary>
    public bool Background { get; set; } = true;
    /// <summary>Halbkreise als ausgefüllte Halbscheiben statt als Bogen; der Füllstand steigt von unten nach oben.</summary>
    public bool Filled { get; set; }
    /// <summary>Position der Werte (bei gefüllten Halbkreisen jeweils im eigenen Halbkreis).</summary>
    public RingValuePos ValuePos { get; set; } = RingValuePos.Auto;
}

/// <summary>Zeichnet LP/MP als Kreis (Halbkreise oder Ringe), mit Schadensspur, Schild und Warnfarbe wie die Leisten.</summary>
public static class VitalRing
{
    private static Configuration Cfg => Plugin.Configuration;
    private static float S => HudScale.S;

    private static readonly BarAnim HpAnim = new();
    private static readonly BarAnim ResAnim = new();
    private static uint lastJob;

    public static float Diameter => Cfg.Ring.Size * S;

    /// <summary>
    /// Hintergrund des kombinierten Elements als EINE Fläche: Rechteck der Leisten plus runde Ausbuchtung um den Kreis
    /// (mit Hals zur Leiste). Gleiche Farbe, Deckkraft und Rand wie <paramref name="look"/>. Ohne Fläche nur ein runder Hintergrund.
    /// </summary>
    public static void DrawMergedPanel(ImDrawListPtr dl, PanelStyle look, Vector2 min, Vector2 max, RingPlace place, Vector2 center, float radius)
    {
        var fill = Theme.U32(look.FillColor with { W = look.Opacity });
        var line = Theme.U32(look.LineColor with { W = MathF.Min(1f, look.Opacity + 0.15f) });
        var bw = look.Border && look.BorderWidth > 0 ? look.BorderWidth * S : 0f;
        var grad = ColorScopes.Gradient;
        var gStart = Gradient.Mark(dl);
        if (!look.Enabled)
        {
            dl.AddCircleFilled(center, radius, fill, 96);
            if (grad is { Enabled: true }) Gradient.Recolor(dl, gStart, center - new Vector2(radius), center + new Vector2(radius), grad);
            if (bw > 0) dl.AddCircle(center, radius, line, 96, bw);
            return;
        }

        var size = max - min;
        var r = MathF.Min(look.Rounding * S, MathF.Min(size.X, size.Y) / 2f);

        // Kante mit der Ausbuchtung: t = Laufrichtung (im Uhrzeigersinn), n = nach außen, p0 = Anfang der geraden Kante
        Vector2 t, n, p0;
        float len;
        switch (place)
        {
            case RingPlace.Left:
                t = new Vector2(0, -1); n = new Vector2(-1, 0); p0 = new Vector2(min.X, max.Y - r); len = size.Y - 2 * r;
                break;
            case RingPlace.Right:
                t = new Vector2(0, 1); n = new Vector2(1, 0); p0 = new Vector2(max.X, min.Y + r); len = size.Y - 2 * r;
                break;
            default:
                t = new Vector2(1, 0); n = new Vector2(0, -1); p0 = new Vector2(min.X + r, min.Y); len = size.X - 2 * r;
                break;
        }

        var cu = Vector2.Dot(center - p0, t);
        var cn = Vector2.Dot(center - p0, n);
        var w = MathF.Min(radius * 0.62f, len / 2f);
        var nNeck = cn - MathF.Sqrt(MathF.Max(0f, radius * radius - w * w)); // Höhe, in der der Hals auf den Kreis trifft
        if (nNeck < 0f)
        {
            // Kreis reicht über die Kante: Sehne direkt auf der Kante
            nNeck = 0f;
            w = MathF.Min(MathF.Sqrt(MathF.Max(0f, radius * radius - cn * cn)), len / 2f);
        }

        Vector2 P(float u, float v) => p0 + t * u + n * v;
        Vector2 Circ(float phi) => center + t * (MathF.Cos(phi) * radius) + n * (MathF.Sin(phi) * radius);

        // Bogen der Ausbuchtung (von der linken zur rechten Halsseite über die Außenseite)
        var dn = nNeck - cn;
        var a0 = MathF.Atan2(dn, -w) + 2f * MathF.PI;
        var a1 = MathF.Atan2(dn, w);
        var seg = Math.Clamp((int)((a0 - a1) * radius / 4f), 12, 128);
        var arc = new Vector2[seg + 1];
        for (var i = 0; i <= seg; i++) arc[i] = Circ(a0 + (a1 - a0) * i / seg);

        // Füllung ohne Kantenglättung, damit zwischen den Teilflächen keine Nähte entstehen
        var flags = dl.Flags;
        dl.Flags &= ~ImDrawListFlags.AntiAliasedFill;
        dl.AddRectFilled(min, max, fill, r);
        if (nNeck > 0.5f)
        {
            dl.PathClear();
            dl.PathLineTo(P(cu - w, 0));
            dl.PathLineTo(P(cu - w, nNeck));
            dl.PathLineTo(P(cu + w, nNeck));
            dl.PathLineTo(P(cu + w, 0));
            dl.PathFillConvex(fill);
        }

        dl.PathClear();
        foreach (var a in arc) dl.PathLineTo(a);
        dl.PathFillConvex(fill);
        dl.Flags = flags;
        if (grad is { Enabled: true })
            Gradient.Recolor(dl, gStart, Vector2.Min(min, center - new Vector2(radius)), Vector2.Max(max, center + new Vector2(radius)), grad);

        if (bw <= 0) return;
        // Umriss der gemeinsamen Fläche: Rechteck im Uhrzeigersinn, Ausbuchtung an der passenden Kante eingefügt
        dl.PathClear();
        void Corner(Vector2 c, float from) => dl.PathArcTo(c, r, from, from + MathF.PI / 2f, 8);
        void Bump()
        {
            dl.PathLineTo(P(cu - w, 0));
            if (nNeck > 0.5f) dl.PathLineTo(P(cu - w, nNeck));
            foreach (var a in arc) dl.PathLineTo(a);
            if (nNeck > 0.5f) dl.PathLineTo(P(cu + w, nNeck));
            dl.PathLineTo(P(cu + w, 0));
        }

        Corner(new Vector2(min.X + r, min.Y + r), MathF.PI);
        if (place == RingPlace.Top) Bump();
        Corner(new Vector2(max.X - r, min.Y + r), MathF.PI * 1.5f);
        if (place == RingPlace.Right) Bump();
        Corner(new Vector2(max.X - r, max.Y - r), 0f);
        Corner(new Vector2(min.X + r, max.Y - r), MathF.PI / 2f);
        if (place == RingPlace.Left) Bump();
        dl.PathStroke(line, ImDrawFlags.Closed, bw);
    }

    private static void Arc(ImDrawListPtr dl, Vector2 c, float r, float a0, float a1, Vector4 col, float thick, GradientFill? g = null)
    {
        if (MathF.Abs(a1 - a0) < 0.002f) return;
        var seg = Math.Clamp((int)(MathF.Abs(a1 - a0) * r / 3f), 6, 256);
        var m = Gradient.Mark(dl);
        dl.PathArcTo(c, r, a0, a1, seg);
        dl.PathStroke(Theme.U32(col), ImDrawFlags.None, thick);
        if (g != null)
        {
            var e = new Vector2(r + thick / 2f);
            Gradient.Recolor(dl, m, c - e, c + e, g, col);
        }
    }

    /// <summary>Eine Spur (Halbkreis oder Ring) von <paramref name="start"/> über <paramref name="span"/> (Vorzeichen = Richtung).</summary>
    private static void Track(ImDrawListPtr dl, Vector2 c, float r, float thick, float start, float span, BarAnim anim, Vector4 color,
                              float shield, bool trail)
    {
        var cfg = Cfg;
        Arc(dl, c, r, start, start + span, Bars.BgColor, thick, ColorScopes.TrackGradient);
        if (trail && cfg.VitalsDamageTrail && anim.Trail > anim.Shown + 0.001f)
            Arc(dl, c, r, start + span * anim.Shown, start + span * anim.Trail, cfg.ColorTrailResolved, thick, ColorScopes.FillGradient);
        if (anim.Shown > 0.001f)
        {
            Arc(dl, c, r, start, start + span * anim.Shown, color, thick, ColorScopes.FillGradient);
            if (cfg.VitalsGloss)
                Arc(dl, c, r + thick * 0.22f, start, start + span * anim.Shown, new Vector4(1, 1, 1, 0.14f), thick * 0.35f);
        }

        if (shield > 0.001f)
        {
            var sw = MathF.Max(2f * S, thick * 0.3f);
            Arc(dl, c, r + thick / 2f + sw / 2f + 1f * S, start, start + span * MathF.Min(shield, 1f), cfg.ColorShieldResolved, sw, ColorScopes.FillGradient);
        }
    }

    /// <summary>Halbscheibe (links oder rechts, um <paramref name="dx"/> von der Mitte abgerückt) als Umriss-Punkte.</summary>
    private static System.Collections.Generic.List<Vector2> HalfDisc(Vector2 c, float r, bool left, float dx)
    {
        var pts = new System.Collections.Generic.List<Vector2>();
        const int Seg = 48;
        for (var i = 0; i <= Seg; i++)
        {
            // links: von unten (π/2) über links (π) nach oben (3π/2); rechts: von oben (-π/2) über rechts (0) nach unten (π/2)
            var a = left ? MathF.PI / 2f + MathF.PI * i / Seg : -MathF.PI / 2f + MathF.PI * i / Seg;
            var x = MathF.Cos(a) * r;
            var y = MathF.Sin(a) * r;
            pts.Add(new Vector2(c.X + x + (left ? -dx : dx), c.Y + y));
        }

        return pts;
    }

    /// <summary>Konvexes Vieleck auf den Teil unterhalb von <paramref name="yLevel"/> beschneiden (y wächst nach unten).</summary>
    private static System.Collections.Generic.List<Vector2> ClipBelow(System.Collections.Generic.List<Vector2> poly, float yLevel)
    {
        var res = new System.Collections.Generic.List<Vector2>();
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            var ain = a.Y >= yLevel;
            var bin = b.Y >= yLevel;
            if (ain) res.Add(a);
            if (ain != bin)
            {
                var t = (yLevel - a.Y) / (b.Y - a.Y);
                res.Add(new Vector2(a.X + (b.X - a.X) * t, yLevel));
            }
        }

        return res;
    }

    private static void FillPoly(ImDrawListPtr dl, System.Collections.Generic.List<Vector2> pts, Vector4 col, GradientFill? g = null,
                                 Vector2? gMin = null, Vector2? gMax = null)
    {
        if (pts.Count < 3 || col.W <= 0.001f) return;
        var m = Gradient.Mark(dl);
        dl.PathClear();
        foreach (var p in pts) dl.PathLineTo(p);
        dl.PathFillConvex(Theme.U32(col));
        if (g != null && gMin is { } a && gMax is { } b) Gradient.Recolor(dl, m, a, b, g, col);
    }

    /// <summary>Ausgefüllte Halbscheibe mit Füllstand von unten nach oben, Schadensspur und Schild wie bei den Bögen.</summary>
    private static void FilledHalf(ImDrawListPtr dl, Vector2 c, float r, bool left, float dx, BarAnim anim, Vector4 color, float shield, bool trail)
    {
        var cfg = Cfg;
        var disc = HalfDisc(c, r, left, dx);
        float Level(float f) => c.Y + r - 2f * r * Math.Clamp(f, 0f, 1f);
        var gMin = c - new Vector2(r);
        var gMax = c + new Vector2(r);
        FillPoly(dl, disc, Bars.BgColor, ColorScopes.TrackGradient, gMin, gMax);
        if (trail && cfg.VitalsDamageTrail && anim.Trail > anim.Shown + 0.001f)
            FillPoly(dl, ClipBelow(disc, Level(anim.Trail)), cfg.ColorTrailResolved, ColorScopes.FillGradient, gMin, gMax);
        if (anim.Shown > 0.001f)
        {
            FillPoly(dl, ClipBelow(disc, Level(anim.Shown)), color, ColorScopes.FillGradient, gMin, gMax);
            if (cfg.VitalsGloss)
            {
                // Glanz: heller Streifen an der Oberkante der Füllung
                var top = Level(anim.Shown);
                var band = ClipBelow(disc, top);
                var bandH = MathF.Max(2f * S, r * 0.08f);
                var below = ClipBelow(disc, top + bandH);
                if (below.Count >= 3 && band.Count >= 3)
                {
                    // Streifen = Füllung minus Teil weiter unten: als dünnes Rechteck in Breite der Füllung annähern
                    var minX = float.MaxValue;
                    var maxX = float.MinValue;
                    foreach (var p in band)
                        if (p.Y <= top + bandH)
                        {
                            minX = MathF.Min(minX, p.X);
                            maxX = MathF.Max(maxX, p.X);
                        }

                    if (maxX > minX) dl.AddRectFilled(new Vector2(minX, top), new Vector2(maxX, top + bandH * 0.6f), Theme.U32(new Vector4(1, 1, 1, 0.14f)));
                }
            }
        }

        if (shield > 0.001f)
        {
            var sw = MathF.Max(2f * S, r * 0.06f);
            var start = left ? MathF.PI / 2f : MathF.PI / 2f;
            var span = left ? MathF.PI : -MathF.PI;
            Arc(dl, c + new Vector2(left ? -dx : dx, 0), r + sw / 2f + 1f * S, start, start + span * MathF.Min(shield, 1f), cfg.ColorShieldResolved, sw, ColorScopes.FillGradient);
        }
    }

    /// <summary>
    /// Zeilen untereinander, waagerecht um <paramref name="cx"/> und als Block senkrecht um <paramref name="cy"/> zentriert –
    /// nach sichtbarer Höhe (Großbuchstaben bis Grundlinie), Zeilenabstand 40 % der kleineren Zeile. Leere Zeilen entfallen.
    /// </summary>
    private static void DrawStack(ImDrawListPtr dl, float cx, float cy, float maxW, params (string Text, TextStyle Style, float Auto)[] lines)
    {
        var rows = new System.Collections.Generic.List<(string Text, TextStyle Style, float Auto, float F, TextRenderer.Ink Ink)>();
        foreach (var (text, style, auto) in lines)
        {
            if (string.IsNullOrEmpty(text) || !style.Visible) continue;
            var ink = TextRenderer.MeasureInk(style, text, auto);
            var f = ink.Width > maxW && ink.Width > 0 ? maxW / ink.Width : 1f;
            rows.Add((text, style, auto, f, f < 1f ? TextRenderer.MeasureInk(style, text, auto, f) : ink));
        }

        float Gap(int i) => MathF.Max(2f * S, 0.4f * MathF.Min(rows[i].Ink.CapHeight, rows[i + 1].Ink.CapHeight));
        var total = 0f;
        for (var i = 0; i < rows.Count; i++) total += rows[i].Ink.CapHeight + (i + 1 < rows.Count ? Gap(i) : 0f);
        var y = cy - total / 2f;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            TextRenderer.DrawAligned(dl, new Vector2(cx - maxW, y), new Vector2(cx + maxW, y + r.Ink.CapHeight), r.Text, r.Style, r.Auto, 0.5f, 0f, 0f, r.F);
            y += r.Ink.CapHeight + (i + 1 < rows.Count ? Gap(i) : 0f);
        }
    }

    /// <summary>Text nach „Inhalt“ (cfg.VitalsText): Hauptzeile und bei „Wert und Prozent“ die Prozentzeile darunter.</summary>
    private static (string Main, string Sub) ValueTexts(uint cur, uint max)
    {
        var cfg = Cfg;
        var frac = max > 0 ? (float)cur / max : 0f;
        return cfg.VitalsText switch
        {
            ValueText.Value => (TextRenderer.Number(cur, cfg.VitalsNumberFormat), string.Empty),
            ValueText.Percent => (Bars.Percent(frac), string.Empty),
            ValueText.ValueAndPercent => (TextRenderer.Number(cur, cfg.VitalsNumberFormat), Bars.Percent(frac)),
            _ => (string.Empty, string.Empty),
        };
    }

    /// <summary>LP-Wert mittig im linken, MP-Wert im rechten Halbkreis (Bezeichnung klein darüber).</summary>
    private static void DrawHalfValues(ImDrawListPtr dl, Vector2 c, float r, IPlayerCharacter p, bool hasRes, string resLabel, uint resCur, uint resMax)
    {
        var cfg = Cfg;
        var rs = cfg.Ring;
        var width = r * 0.78f;
        var auto = Math.Clamp(r * 0.36f, 8f * S, 26f * S);
        void One(float cx, string label, uint value, uint max)
        {
            var (text, subText) = ValueTexts(value, max);
            if (text.Length == 0) return;
            var showLabel = rs.ShowLabels && label.Length > 0 && cfg.TextVitalsLabel.Visible;
            // Bezeichnung, Wert, Prozent als Block nach sichtbarer Höhe senkrecht mittig im Halbkreis
            DrawStack(dl, cx, c.Y, width,
                      (showLabel ? label : string.Empty, cfg.TextVitalsLabel, auto * 0.6f),
                      (text, cfg.TextVitalsValue, auto),
                      (subText, cfg.TextVitalsValue, auto * 0.6f));
        }

        var off = r * 0.45f;
        var hpL = Loc.English ? "HP" : "LP";
        if (hasRes)
        {
            One(c.X - off, hpL, p.CurrentHp, p.MaxHp);
            One(c.X + off, resLabel, resCur, resMax);
        }
        else
            One(c.X, hpL, p.CurrentHp, p.MaxHp);
    }

    /// <summary>Kreis in das Quadrat ab <paramref name="min"/> (Seitenlänge <see cref="Diameter"/>) zeichnen.</summary>
    public static void Draw(ImDrawListPtr dl, Vector2 min, IPlayerCharacter p, float dt)
    {
        var cfg = Cfg;
        var rs = cfg.Ring;
        var job = p.ClassJob.RowId;
        if (job != lastJob)
        {
            HpAnim.Reset();
            ResAnim.Reset();
            lastJob = job;
        }

        var d = Diameter;
        var thick = MathF.Max(2f * S, rs.Thickness * S);
        var c = min + new Vector2(d / 2f);
        var r = d / 2f - thick / 2f - MathF.Max(2f * S, thick * 0.3f) - 1f * S; // Platz für den Schild außen

        var hpFrac = p.MaxHp > 0 ? (float)p.CurrentHp / p.MaxHp : 0f;
        var hpCol = hpFrac <= cfg.HpLowThreshold && p.CurrentHp > 0
            ? Theme.Mix(cfg.ColorHpLowResolved, cfg.ColorHpResolved, 0.25f + 0.25f * MathF.Sin((float)ImGui.GetTime() * 6f))
            : cfg.ColorHpResolved;
        var shield = cfg.VitalsShowShield ? p.ShieldPercentage / 100f : 0f;
        HpAnim.Update(hpFrac, dt);

        var (resLabel, resCur, resMax, resCol) = Bars.Resource(p);
        var hasRes = cfg.VitalsShowResource && resMax > 0;
        var resFrac = hasRes ? (float)resCur / resMax : 0f;
        if (hasRes) ResAnim.Update(resFrac, dt);

        const float Pi = MathF.PI;
        var gapA = rs.Gap * S / MathF.Max(1f, r); // Lücke als Winkel
        if (rs.Style == RingStyle.Halves && rs.Filled)
        {
            // Ausgefüllte Halbscheiben: LP links, MP rechts (ohne MP eine ganze Scheibe aus zwei LP-Hälften)
            var rf = r + thick / 2f;
            var dx = rs.Gap * S / 2f;
            FilledHalf(dl, c, rf, true, hasRes ? dx : 0f, HpAnim, hpCol, shield, true);
            if (hasRes) FilledHalf(dl, c, rf, false, dx, ResAnim, resCol, 0f, false);
            else FilledHalf(dl, c, rf, false, 0f, HpAnim, hpCol, 0f, true);
        }
        else if (rs.Style == RingStyle.Halves && hasRes)
        {
            // ImGui-Winkel: 0 = rechts, π/2 = unten, π = links. LP links von unten nach oben, MP rechts von unten nach oben.
            var span = Pi - gapA;
            Track(dl, c, r, thick, Pi / 2f + gapA / 2f, span, HpAnim, hpCol, shield, true);
            Track(dl, c, r, thick, Pi / 2f - gapA / 2f, -span, ResAnim, resCol, 0f, false);
        }
        else
        {
            // Ringe: LP außen, MP innen, jeweils oben beginnend im Uhrzeigersinn
            Track(dl, c, r, thick, -Pi / 2f, 2f * Pi, HpAnim, hpCol, shield, true);
            if (hasRes)
            {
                var ri = r - thick - rs.Gap * S;
                if (ri > thick) Track(dl, c, ri, thick * 0.8f, -Pi / 2f, 2f * Pi, ResAnim, resCol, 0f, false);
            }
        }

        if (!rs.ShowValues || cfg.VitalsText == ValueText.None) return;
        var inHalves = rs.Style == RingStyle.Halves && (rs.ValuePos == RingValuePos.InHalves || (rs.ValuePos == RingValuePos.Auto && rs.Filled));
        if (inHalves)
        {
            DrawHalfValues(dl, c, rs.Filled ? r + thick / 2f : r - thick / 2f, p, hasRes, resLabel, resCur, resMax);
            return;
        }

        // Werte in der Mitte: LP groß, MP darunter
        var inner = (rs.Style == RingStyle.Halves && rs.Filled ? r + thick / 2f : rs.Style == RingStyle.Rings && hasRes ? r - thick * 1.8f - rs.Gap * S : r - thick / 2f) * 2f * 0.8f;
        var autoBig = Math.Clamp(inner * 0.24f, 9f * S, 30f * S);
        var autoSmall = autoBig * 0.72f;
        var (hpText, hpSub) = ValueTexts(p.CurrentHp, p.MaxHp);
        var (resText, resSub) = hasRes ? ValueTexts(resCur, resMax) : (string.Empty, string.Empty);
        var hpL = rs.ShowLabels ? (Loc.English ? "HP" : "LP") : string.Empty;
        var resL = rs.ShowLabels && hasRes ? resLabel : string.Empty;

        var lines = new (string Label, string Value, float Auto, Vector4? Tint, string Sub)[]
        {
            (hpL, hpText, autoBig, null, hpSub),
            (resL, resText, autoSmall, resCol, resSub),
        };
        // Zeilen nach sichtbarer Höhe stapeln und als Block senkrecht mittig setzen; Bezeichnung steht auf der Grundlinie des Werts
        var rows = new System.Collections.Generic.List<(string Label, string Text, float Auto, float Factor, TextRenderer.Ink Ink, TextRenderer.Ink LabelInk, bool Sub)>();
        foreach (var (label, value, auto, _, subText) in lines)
        {
            if (value.Length == 0) continue;
            var li = label.Length > 0 && cfg.TextVitalsLabel.Visible ? TextRenderer.MeasureInk(cfg.TextVitalsLabel, label, auto * 0.7f) : default;
            var lw = li.Empty ? 0f : li.Width + 4f * S;
            var vi = TextRenderer.MeasureInk(cfg.TextVitalsValue, value, auto);
            var f = vi.Width + lw > inner && vi.Width > 0 ? MathF.Max(0.3f, (inner - lw) / vi.Width) : 1f;
            rows.Add((li.Empty ? string.Empty : label, value, auto, f, TextRenderer.MeasureInk(cfg.TextVitalsValue, value, auto, f), li, false));
            if (subText.Length > 0)
            {
                var si = TextRenderer.MeasureInk(cfg.TextVitalsValue, subText, auto * 0.55f);
                var sf = si.Width > inner && si.Width > 0 ? inner / si.Width : 1f;
                rows.Add((string.Empty, subText, auto * 0.55f, sf, TextRenderer.MeasureInk(cfg.TextVitalsValue, subText, auto * 0.55f, sf), default, true));
            }
        }

        float Gap(int i) => MathF.Max(2f * S, 0.4f * MathF.Min(rows[i].Ink.CapHeight, rows[i + 1].Ink.CapHeight));
        var total = 0f;
        for (var i = 0; i < rows.Count; i++) total += rows[i].Ink.CapHeight + (i + 1 < rows.Count ? Gap(i) : 0f);
        var y = c.Y - total / 2f;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var capH = row.Ink.CapHeight;
            var lw = row.Label.Length > 0 ? row.LabelInk.Width + 4f * S : 0f;
            var x = c.X - (row.Ink.Width + lw) / 2f;
            if (lw > 0)
                TextRenderer.DrawAligned(dl, new Vector2(x, y), new Vector2(x + row.LabelInk.Width, y + capH), row.Label, cfg.TextVitalsLabel, row.Auto * 0.7f, 0f, 1f);
            TextRenderer.DrawAligned(dl, new Vector2(x + lw, y), new Vector2(x + lw + row.Ink.Width, y + capH), row.Text, cfg.TextVitalsValue, row.Auto, 0f, 0f, 0f, row.Factor);
            y += capH + (i + 1 < rows.Count ? Gap(i) : 0f);
        }
    }
}
