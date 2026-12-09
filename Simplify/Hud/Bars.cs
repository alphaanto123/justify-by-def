using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace Simplify.Hud;

/// <summary>
/// Zeichenbausteine für Leisten (LP, MP, Limitrausch, Erfahrung). Werden von den eigenständigen
/// Elementen und vom kombinierten Kommandoleisten-Element gemeinsam genutzt, damit alles gleich aussieht.
/// </summary>
public static class Bars
{
    private static Configuration Cfg => Plugin.Configuration;
    private static float S => HudScale.S;

    public static readonly BarAnim HpAnim = new();
    public static readonly BarAnim ResAnim = new();
    public static readonly BarAnim LbAnim = new();
    public static readonly BarAnim ExpAnim = new();
    private static uint lastJob;

    /// <summary>Einmal pro Frame aufrufen: Jobwechsel erkennen (keine Spur vom alten Wert).</summary>
    public static void CheckJob(IPlayerCharacter player)
    {
        var job = player.ClassJob.RowId;
        if (job == lastJob) return;
        HpAnim.Reset();
        ResAnim.Reset();
        ExpAnim.Reset();
        lastJob = job;
    }

    public static Vector4 BgColor => new(0.05f, 0.06f, 0.08f, Cfg.VitalsBackgroundAlpha);

    /// <summary>MP für Kampfklassen, SP für Sammler (Klassen 16–18), HP für Handwerker (8–15).</summary>
    public static (string Label, uint Cur, uint Max, Vector4 Color) Resource(IPlayerCharacter p)
    {
        var job = p.ClassJob.RowId;
        if (job is >= 8 and <= 15) return (Loc.English ? "CP" : "HP", p.CurrentCp, p.MaxCp, Cfg.ColorCpResolved);
        if (job is >= 16 and <= 18) return (Loc.English ? "GP" : "SP", p.CurrentGp, p.MaxGp, Cfg.ColorGpResolved);
        return ("MP", p.CurrentMp, p.MaxMp, Cfg.ColorMpResolved);
    }

    /// <summary>LP-Leiste mit Schild, Niedrig-Warnung und Schadensspur.</summary>
    public static void Hp(ImDrawListPtr dl, Vector2 pos, Vector2 size, IPlayerCharacter p, float dt)
    {
        var cfg = Cfg;
        var frac = p.MaxHp > 0 ? (float)p.CurrentHp / p.MaxHp : 0f;
        var col = frac <= cfg.HpLowThreshold && p.CurrentHp > 0
            ? Theme.Mix(cfg.ColorHpLowResolved, cfg.ColorHpResolved, 0.25f + 0.25f * MathF.Sin((float)ImGui.GetTime() * 6f))
            : cfg.ColorHpResolved;
        var shield = cfg.VitalsShowShield ? p.ShieldPercentage / 100f : 0f;
        HpAnim.Update(frac, dt);
        Bar(dl, pos, size, HpAnim, col, shield, Loc.English ? "HP" : "LP", p.CurrentHp, frac, true);
    }

    /// <summary>MP/SP/HP-Leiste. Gibt false zurück, wenn die Klasse keine hat.</summary>
    public static bool Res(ImDrawListPtr dl, Vector2 pos, Vector2 size, IPlayerCharacter p, float dt)
    {
        var (label, cur, max, col) = Resource(p);
        if (max == 0) return false;
        var frac = (float)cur / max;
        ResAnim.Update(frac, dt);
        Bar(dl, pos, size, ResAnim, col, 0f, label, cur, frac, false);
        return true;
    }

    public static void Bar(ImDrawListPtr dl, Vector2 pos, Vector2 size, BarAnim anim, Vector4 color, float shield,
                           string label, uint cur, float frac, bool trail)
    {
        var cfg = Cfg;
        var r = MathF.Min(size.Y / 2f, size.Y * cfg.VitalsRounding);
        var end = pos + size;

        Track(dl, pos, size, r);

        if (trail && cfg.VitalsDamageTrail && anim.Trail > anim.Shown + 0.001f)
            FillPart(dl, pos, size, anim.Shown, anim.Trail, r, cfg.ColorTrailResolved);

        if (anim.Shown > 0.001f)
        {
            FillPart(dl, pos, size, 0f, anim.Shown, r, color);
            if (cfg.VitalsGloss)
            {
                var glossEnd = new Vector2(pos.X + size.X * anim.Shown, pos.Y + size.Y * 0.45f);
                if (glossEnd.X - pos.X > 2f)
                    dl.AddRectFilled(pos + new Vector2(1, 1), glossEnd, Theme.U32(new Vector4(1, 1, 1, 0.14f)), r, ImDrawFlags.RoundCornersTop);
            }
        }

        if (shield > 0.001f)
        {
            var sh = MathF.Max(3f * S, size.Y * 0.28f);
            FillPart(dl, new Vector2(pos.X, end.Y - sh), new Vector2(size.X, sh), 0f, MathF.Min(shield, 1f), MathF.Min(r, sh / 2f), cfg.ColorShieldResolved);
        }

        dl.AddRect(pos, end, Theme.U32(new Vector4(1, 1, 1, 0.10f)), r, ImDrawFlags.None, 1f);

        var num = TextRenderer.Number(cur, cfg.VitalsNumberFormat);
        var text = cfg.VitalsText switch
        {
            ValueText.Value => num,
            ValueText.Percent => Percent(frac),
            ValueText.ValueAndPercent => $"{num}  ·  {Percent(frac)}",
            _ => string.Empty,
        };
        Labels(dl, pos, size, r, label, cfg.TextVitalsLabel, text, cfg.TextVitalsValue, cfg.VitalsValueAlign);
    }

    /// <summary>Automatische Schriftgröße für eine Leiste dieser Höhe.</summary>
    public static float AutoTextSize(float barHeight) => Math.Clamp(barHeight - 4f * S, 9f * S, 26f * S);

    /// <summary>Beschriftung links und Wert (links, mittig oder rechts) in einer Leiste.</summary>
    public static void Labels(ImDrawListPtr dl, Vector2 pos, Vector2 size, float r, string left, TextStyle leftStyle,
                              string right, TextStyle rightStyle, TextAlign align)
    {
        // Abstände und senkrechte Mitte nach sichtbaren Grenzen (TextRenderer.DrawAligned), nicht nach Zeilenhöhe:
        // sonst sitzen Werte je nach Schrift zu tief und kleben am Rand bzw. an der Beschriftung
        var pad = MathF.Max(6f * S, r * 0.8f);
        var auto = AutoTextSize(size.Y);
        var end = pos + size;
        var labelEnd = pos.X; // rechte Kante der Beschriftung (Tinte)
        if (left.Length > 0 && leftStyle.Visible)
        {
            var li = TextRenderer.DrawAligned(dl, pos, end, left, leftStyle, auto, 0f, 0.5f, pad);
            labelEnd = pos.X + pad + li.Width;
        }

        if (right.Length == 0 || !rightStyle.Visible) return;
        var start = labelEnd + pad; // frühester Beginn des Werts (ohne Beschriftung: Innenabstand)
        var vi = TextRenderer.MeasureInk(rightStyle, right, auto);
        // Platz rechts neben der Beschriftung; passt der Wert nicht, wird er verkleinert statt die Beschriftung zu überdecken
        var free = end.X - pad - start;
        var f = vi.Width > free && vi.Width > 0 ? MathF.Max(0.55f, free / vi.Width) : 1f;
        var w = vi.Width * f;
        switch (align)
        {
            case TextAlign.Left:
                TextRenderer.DrawAligned(dl, new Vector2(start - pad, pos.Y), end, right, rightStyle, auto, 0f, 0.5f, pad, f);
                break;
            case TextAlign.Center:
                // Mitte der Leiste; würde das die Beschriftung berühren, Mitte der freien Fläche daneben
                var cx = pos.X + (size.X - w) / 2f;
                var min = cx < start ? new Vector2(start - pad, pos.Y) : pos;
                TextRenderer.DrawAligned(dl, min, end, right, rightStyle, auto, 0.5f, 0.5f, pad, f);
                break;
            default:
                TextRenderer.DrawAligned(dl, pos, end, right, rightStyle, auto, 1f, 0.5f, pad, f);
                break;
        }
    }

    public static string Percent(float frac) => (frac * 100f).ToString(frac is > 0f and < 0.995f ? "0.#" : "0", Loc.Culture) + " %";

    /// <summary>Teil einer abgerundeten Leiste füllen (von a bis b, als Anteil 0..1).</summary>
    public static void FillPart(ImDrawListPtr dl, Vector2 pos, Vector2 size, float a, float b, float r, Vector4 color)
    {
        a = Math.Clamp(a, 0f, 1f);
        b = Math.Clamp(b, 0f, 1f);
        if (b - a <= 0f) return;
        var p0 = new Vector2(pos.X + size.X * a, pos.Y);
        var p1 = new Vector2(pos.X + size.X * b, pos.Y + size.Y);
        var flags = ImDrawFlags.None;
        if (a <= 0.001f) flags |= ImDrawFlags.RoundCornersLeft;
        if (b >= 0.999f) flags |= ImDrawFlags.RoundCornersRight;
        float rr;
        if (flags == ImDrawFlags.None)
        {
            flags = ImDrawFlags.RoundCornersNone;
            rr = 0f;
        }
        else
        {
            rr = MathF.Min(r, (p1.X - p0.X) / 2f);
        }

        if (ColorScopes.FillGradient is { } g)
        {
            // Verlauf über die ganze Leiste (nicht nur den gefüllten Teil), damit er beim Füllen stehen bleibt
            var m = Gradient.Mark(dl);
            dl.AddRectFilled(p0, p1, Theme.U32(color), rr, flags);
            Gradient.Recolor(dl, m, pos, pos + size, g, color);
        }
        else
        {
            dl.AddRectFilled(p0, p1, Theme.U32(color), rr, flags);
        }
    }

    /// <summary>Hintergrund einer Leiste: Vollfarbe oder Verlauf „Leistenhintergrund“ der aufgelegten Farb-Ebenen.</summary>
    public static void Track(ImDrawListPtr dl, Vector2 pos, Vector2 size, float r)
        => Gradient.Rect(dl, pos, pos + size, ColorScopes.TrackGradient, BgColor, r, ImDrawFlags.None, BgColor);

    public static void Shadowed(ImDrawListPtr dl, Vector2 pos, string text, Vector4 color)
    {
        dl.AddText(pos + new Vector2(1, 1), Theme.U32(new Vector4(0, 0, 0, 0.75f * color.W)), text);
        dl.AddText(pos, Theme.U32(color), text);
    }

    /// <summary>Hat die Gruppe gerade einen Limitrausch (oder soll er immer gezeigt werden)?</summary>
    public static unsafe bool HasLimitBreak()
    {
        var lb = LimitBreakController.Instance();
        return Cfg.VitalsLimitBreakAlways || (lb != null && lb->BarCount > 0 && lb->BarUnits > 0);
    }

    /// <summary>Limitrausch als 1–3 Segmente in der gegebenen Fläche.</summary>
    public static unsafe void LimitBreak(ImDrawListPtr dl, Vector2 pos, Vector2 size, float dt)
    {
        var cfg = Cfg;
        var lb = LimitBreakController.Instance();
        int bars = lb != null ? lb->BarCount : 0;
        int unitsPerBar = lb != null ? lb->BarUnits : 0;
        int current = lb != null ? lb->CurrentUnits : 0;
        if (bars <= 0 || unitsPerBar == 0)
        {
            bars = 3;
            unitsPerBar = 1;
            current = 0;
        }

        LbAnim.Update((float)current / (bars * unitsPerBar), dt);

        var h = size.Y;
        var gap = MathF.Max(3f * S, cfg.VitalsSpacing * S);
        var segW = (size.X - gap * (bars - 1)) / bars;
        var r = MathF.Min(h / 2f, h * cfg.VitalsRounding * 2f);
        var pulse = 0.55f + 0.45f * MathF.Sin((float)ImGui.GetTime() * 4f);

        for (var i = 0; i < bars; i++)
        {
            var p = pos + new Vector2(i * (segW + gap), 0);
            var seg = new Vector2(segW, h);
            var fill = Math.Clamp(LbAnim.Shown * bars - i, 0f, 1f);
            Track(dl, p, seg, r);
            if (fill > 0.001f)
            {
                var full = fill >= 0.999f;
                var col = full ? Theme.Mix(cfg.ColorLimitBreakResolved, Vector4.One, 0.25f * pulse) : Theme.Alpha(cfg.ColorLimitBreakResolved, 0.75f);
                FillPart(dl, p, seg, 0f, fill, r, col);
                if (full)
                    dl.AddRect(p - Vector2.One, p + seg + Vector2.One, Theme.U32(Theme.Alpha(cfg.ColorLimitBreakResolved, 0.6f * pulse)), r + 1f, ImDrawFlags.None, 2f);
            }

            dl.AddRect(p, p + seg, Theme.U32(new Vector4(1, 1, 1, 0.10f)), r);
        }
    }

    /// <summary>Schriftgröße (automatisch) für den Text über einer sehr flachen Erfahrungsleiste.</summary>
    public static float ExpTextAboveSize => 12f * S;

    /// <summary>Höhe, die der Text über einer sehr flachen Erfahrungsleiste braucht (0 = Text steht in der Leiste).</summary>
    public static float ExpTextAboveHeight(float barHeight)
    {
        var cfg = Cfg;
        if (barHeight >= 9f * S || (!cfg.TextExpLevel.Visible && !cfg.TextExpValue.Visible)) return 0f;
        var h = MathF.Max(TextRenderer.Measure(cfg.TextExpLevel, "St. 100", ExpTextAboveSize).Y,
                          TextRenderer.Measure(cfg.TextExpValue, "0", ExpTextAboveSize).Y);
        return h + 2f * S;
    }

    /// <summary>Erfahrungsleiste („Routineleiste“) mit Stufe und Ruhebonus.</summary>
    public static unsafe void Exp(ImDrawListPtr dl, Vector2 pos, Vector2 size, float dt)
    {
        var cfg = Cfg;
        var ps = PlayerState.Instance();
        if (ps == null) return;

        int level = ps->IsLevelSynced ? ps->SyncedLevel : ps->CurrentLevel;
        var maxLevel = ps->GetCurrentClassJobMaxLevel();
        var cur = ps->GetCurrentClassJobExp();
        var need = ps->GetCurrentClassJobNeededExp();
        var atMax = need == 0 || (maxLevel > 0 && level >= maxLevel && !ps->IsLevelSynced);
        var frac = atMax ? 1f : Math.Clamp((float)cur / need, 0f, 1f);
        var rested = cfg.ExpShowRested && !atMax && need > 0 ? Math.Clamp((float)ps->BaseRestedExperience / need, 0f, 1f - frac) : 0f;

        ExpAnim.Update(frac, dt);
        var r = MathF.Min(size.Y / 2f, size.Y * cfg.VitalsRounding);
        Track(dl, pos, size, r);
        if (rested > 0.001f)
            FillPart(dl, pos, size, ExpAnim.Shown, ExpAnim.Shown + rested, r, cfg.ColorRestedResolved);
        if (ExpAnim.Shown > 0.001f)
            FillPart(dl, pos, size, 0f, ExpAnim.Shown, r, atMax ? Theme.Alpha(cfg.ColorExpResolved, 0.5f) : cfg.ColorExpResolved);
        dl.AddRect(pos, pos + size, Theme.U32(new Vector4(1, 1, 1, 0.10f)), r);

        if (!cfg.TextExpLevel.Visible && !cfg.TextExpValue.Visible) return;
        var lvl = $"{(Loc.English ? "Lv." : "St.")} {level}{(ps->IsLevelSynced ? "*" : string.Empty)}";
        var right = atMax
            ? (Loc.English ? "max. level" : "Höchststufe")
            : $"{TextRenderer.Number(cur, cfg.ExpNumberFormat)} / {TextRenderer.Number(need, cfg.ExpNumberFormat)}  ·  {Percent(frac)}";
        if (size.Y >= 9f * S)
        {
            Labels(dl, pos, size, r, lvl, cfg.TextExpLevel, right, cfg.TextExpValue, TextAlign.Right);
        }
        else
        {
            // Zu flach für Text in der Leiste: Text darüber (Stufe links, Werte rechts)
            // Grundlinie mit 3 px Luft über der Leiste, links/rechts bündig mit den Leistenenden
            var auto = ExpTextAboveSize;
            var boxMin = new Vector2(pos.X, pos.Y - ExpTextAboveHeight(size.Y));
            var boxMax = new Vector2(pos.X + size.X, pos.Y - 3f * S);
            var li = TextRenderer.DrawAligned(dl, boxMin, boxMax, lvl, cfg.TextExpLevel, auto, 0f, 1f);
            var vi = TextRenderer.MeasureInk(cfg.TextExpValue, right, auto);
            var free = size.X - li.Width - 8f * S;
            var f = vi.Width > free && vi.Width > 0 ? MathF.Max(0.55f, free / vi.Width) : 1f;
            TextRenderer.DrawAligned(dl, boxMin, boxMax, right, cfg.TextExpValue, auto, 1f, 1f, 0f, f);
        }
    }
}

/// <summary>Weich animierter Anteil plus Schadensspur.</summary>
public sealed class BarAnim
{
    private float holdTimer;
    private bool init;

    public float Shown { get; private set; }
    public float Trail { get; private set; }

    public void Reset() => init = false;

    public void Update(float target, float dt)
    {
        target = Math.Clamp(target, 0f, 1f);
        if (!init)
        {
            Shown = Trail = target;
            init = true;
            return;
        }

        Shown += (target - Shown) * MathF.Min(1f, dt * 14f);
        if (MathF.Abs(target - Shown) < 0.0005f) Shown = target;

        if (target >= Trail)
        {
            Trail = target;
            holdTimer = 0.45f;
        }
        else if (holdTimer > 0f)
        {
            holdTimer -= dt;
        }
        else
        {
            Trail = MathF.Max(target, Trail - dt * 0.6f);
        }
    }
}
