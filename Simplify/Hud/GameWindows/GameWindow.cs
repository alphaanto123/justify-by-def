using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SharedUi;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace Simplify.Hud.GameWindows;

/// <summary>
/// Gemeinsame Basis für Simplify-Fenster, die ein Spielfenster ersetzen (Stil wie das Simplify-Journal): Rahmen, Kopfzeile mit
/// Symbol, Titel, optionalen Reitern (<see cref="DrawHeaderCenter"/>) und Knöpfen (Original öffnen, Layout-Editor, Schließen),
/// Ziehen an der Kopfzeile, Größengriff unten rechts, Skalierung/Position/Sperre über <see cref="Configuration.Entry"/>,
/// Vorschau im Layout-Editor (eigener Bereich), Panel aus <see cref="PanelGroup"/>s mit eigenem Zurücksetzen.
/// Unterklassen zeichnen nur <see cref="DrawBody"/> und liefern optional <see cref="SettingsGroups"/>.
/// Schriften: nur Palettenschriften (Text/Titel) in exakter Größe, nichts per FontScale hochrechnen.
/// </summary>
public abstract class GameWindow : Window
{
    /// <summary>Alle Spielfenster von Simplify (für Ersatz von Spielabfragen, die sonst dahinter lägen).</summary>
    private static readonly List<GameWindow> Instances = new();

    /// <summary>Ist gerade irgendein Simplify-Spielfenster offen?</summary>
    public static bool AnyOpen
    {
        get
        {
            foreach (var w in Instances)
                if (w.IsOpen)
                    return true;
            return false;
        }
    }

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoMove |
        ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoDocking;

    public const float MinScaleValue = 0.6f;
    public const float MaxScaleValue = 1.8f;

    public string ElementId { get; }
    public string Area { get; }
    /// <summary>Deutscher Name (wird per Loc.T übersetzt).</summary>
    public string Label { get; }
    public FontAwesomeIcon Icon { get; }
    public string WindowId => "###Simplify_" + ElementId;

    /// <summary>Umleitung des Originals (für den Knopf „Original öffnen“); optional.</summary>
    public NativeRedirect? Redirect { get; set; }

    private (int Colors, int Vars) pushed;
    private bool openedForEditor;
    private bool bringToFront;
    private bool dragging;
    private bool resizing;
    private Vector2 dragStart;
    private Vector2 posStart;
    private Vector2 sizeStart;

    protected GameWindow(string elementId, string label, FontAwesomeIcon icon, string area) : base(label + "###Simplify_" + elementId, BaseFlags)
    {
        ElementId = elementId;
        Label = label;
        Icon = icon;
        Area = area;
        RespectCloseHotkey = true;
        Instances.Add(this);
        DisableWindowSounds = false;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
        IsOpen = false;
    }

    // ------------------------------------------------------------------ Für Unterklassen

    /// <summary>Standardgröße bei 100 % (px vor Dalamud-Skalierung).</summary>
    protected abstract Vector2 DefaultSize { get; }
    protected virtual Vector2 MinSize => new(320f, 220f);
    protected virtual Vector2 MaxSize => new(1800f, 1300f);
    /// <summary>Standardposition: Bildschirmmitte + Versatz (px bei 100 %), damit Vorschauen im Editor nicht aufeinanderliegen.</summary>
    protected virtual Vector2 DefaultOffset => Vector2.Zero;
    protected virtual bool EnabledByDefault => true;
    /// <summary>Innenabstand des Inhalts (px bei 100 %).</summary>
    protected virtual Vector2 BodyPadding => new(16f, 16f);
    /// <summary>Kurzbeschreibung des Originals für den Knopf „Original öffnen“; null = kein Knopf.</summary>
    protected virtual string? OriginalTooltip => CanReplaceNative ? "Original-Fenster des Spiels öffnen" : null;
    /// <summary>Gibt es ein Original, das ersetzt wird (Gruppe „Verhalten“, Knopf „Original öffnen“)? Standard: wenn <see cref="Redirect"/> gesetzt ist.</summary>
    protected virtual bool CanReplaceNative => Redirect != null;

    /// <summary>Inhalt zeichnen (im Kindfenster unter der Kopfzeile). <paramref name="editor"/> = Vorschau im Layout-Editor.</summary>
    protected abstract void DrawBody(float s, bool editor);

    /// <summary>Platz zwischen Titel und Knöpfen (Reiter, Suche …). Gibt das rechte Ende des Gezeichneten zurück.</summary>
    protected virtual float DrawHeaderCenter(float x, float right, float mid, float s) => x;

    /// <summary>Kennung des gezeigten Inhalts (Reiter/Seite). Ändert sie sich, blendet der Inhalt neu ein.</summary>
    protected virtual string ContentKey => "";

    /// <summary>Spielsymbol statt des FontAwesome-Symbols in der Kopfzeile (0 = FontAwesome).</summary>
    protected virtual uint HeaderGameIcon => 0;

    /// <summary>Weitere Panel-Gruppen (nach „Fenster“ und „Verhalten“).</summary>
    protected virtual IEnumerable<PanelGroup> SettingsGroups() => Enumerable.Empty<PanelGroup>();

    /// <summary>Warum das Fenster gerade nicht selbst zählt (z. B. im Sammelfenster enthalten); null = frei.</summary>
    public virtual string? BlockedReason() => null;

    /// <summary>Original öffnen (Knopf in der Kopfzeile).</summary>
    // Spielfunktionen im Spieltakt aufrufen, nicht aus dem Zeichnen heraus
    protected virtual void OpenOriginal() => Plugin.Framework.RunOnTick(() => Redirect?.OpenOriginal());

    /// <summary>Zusätzliche Bedingung, damit das Fenster ersetzt (z. B. Hauptschalter einer Gruppe).</summary>
    public virtual bool Active => Cfg.Enabled && W.Enabled && BlockedReason() == null;

    /// <summary>Wird gezeichnet, nachdem das Fenster gezeichnet ist (z. B. angeheftete Gegenstandsfenster).</summary>
    protected virtual void AfterDraw() { }

    /// <summary>Gamecontroller L1/R1 (dir ±1): Reiter bzw. Seite wechseln. Standard: an die Unterreiter der Seite weitergeben.</summary>
    protected virtual void OnGamepadTab(int dir) => Gamepad.Repost(dir, 2);

    // ------------------------------------------------------------------ Zustand

    protected static Configuration Cfg => Plugin.Configuration;
    public GameWindowSettings W => GameWindowSettings.For(ElementId, EnabledByDefault);
    public LayoutEntry Entry => Cfg.Entry(ElementId);
    /// <summary>Grundgröße „Fenster“ (alle Plugins) × Skalierung dieses Fensters.</summary>
    public float CompScale => Math.Clamp(Entry.Scale, MinScaleValue, MaxScaleValue) * SizeScopes.Area(SizeScopes.Windows);

    /// <summary>Größe eines Teils („header“ / „body“) relativ zum Fenster.</summary>
    public float PartScale(string part) => SizeScopes.Part(Entry.PartScales, part);

    /// <summary>Skalierung des Inhalts (Fenster × Teil „Inhalt“); Kopfzeile siehe <see cref="HeaderScale"/>.</summary>
    public float Scale => CompScale * PartScale("body");
    public float HeaderScale => CompScale * PartScale("header");
    public float S => ImGuiHelpers.GlobalScale * Scale;
    public static TextFont BodyFont => FontPalette.Get(FontPalette.Text).Font;
    public static TextFont TitleFont => FontPalette.Get(FontPalette.Title).Font;
    public static Vector4 TitleColor { get { var t = FontPalette.Get(FontPalette.Title); return ColorPalette.Resolve(t.ColorSlot, t.Color); } }

    public Vector2 BaseSize
    {
        get
        {
            var v = W.SizeOr(DefaultSize);
            return Vector2.Clamp(v, MinSize, MaxSize);
        }
    }

    public Vector2 PixelSize => BaseSize * ImGuiHelpers.GlobalScale * CompScale;

    public Vector2 PixelPosition
    {
        get
        {
            var p = Entry.Position;
            if (!float.IsNaN(p.X) && !float.IsNaN(p.Y)) return p;
            var vp = ImGui.GetMainViewport();
            return vp.Pos + (vp.Size - PixelSize) / 2f + DefaultOffset * ImGuiHelpers.GlobalScale;
        }
    }

    /// <summary>Öffnen und nach vorn holen.</summary>
    public void Show()
    {
        IsOpen = true;
        bringToFront = true;
    }

    public new void Toggle()
    {
        if (IsOpen) IsOpen = false;
        else Show();
    }

    // ------------------------------------------------------------------ Window

    public override void OnOpen() => bringToFront = !openedForEditor;

    public override void PreOpenCheck()
    {
        // Im Layout-Editor (eigener Bereich) als Vorschau zeigen, danach wieder schließen
        var editing = LayoutHub.IsEditingElement(ElementId) && Active;
        if (editing && !IsOpen)
        {
            IsOpen = true;
            openedForEditor = true;
        }
        else if (!editing && openedForEditor)
        {
            IsOpen = false;
            openedForEditor = false;
        }
    }

    public override bool DrawConditions()
    {
        if (!Active) return false;
        if (LayoutHub.IsHiddenInEditor(ElementId)) return false;
        if (Plugin.ObjectTable.LocalPlayer == null) return false;
        return !LayoutHub.Active || LayoutHub.IsEditingElement(ElementId);
    }

    public override void PreDraw()
    {
        var editor = LayoutHub.Active;
        Flags = BaseFlags | (editor ? ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoFocusOnAppearing : ImGuiWindowFlags.None);
        // Öffnen: Fenster blendet ein und gleitet von etwas weiter unten an seinen Platz (nicht im Layout-Editor)
        var appear = editor ? 1f : Motion.Appear("gw:" + ElementId, 0.22f);
        Position = PixelPosition + new Vector2(0, MathF.Round((1f - appear) * 14f * ImGuiHelpers.GlobalScale));
        PositionCondition = ImGuiCond.Always;
        Size = PixelSize / ImGuiHelpers.GlobalScale; // Dalamud rechnet Size mit GlobalScale
        SizeCondition = ImGuiCond.Always;
        if (bringToFront && !editor) ImGui.SetNextWindowFocus();
        bringToFront = false;
        colorDepth = ColorLevels.Enter(ElementId, true);
        pushed = Theme.Push(Vector2.Zero, ColorScopes.Gradient != null ? 0f : Math.Clamp(W.Opacity, 0.4f, 1f));
        Motion.BeginWindowFade("gw:" + ElementId, 0.22f);
    }

    private int colorDepth = -1;

    public override void PostDraw()
    {
        Motion.EndWindowFade();
        Theme.Pop(pushed);
        ColorScopes.Exit(colorDepth);
        colorDepth = -1;
        if (!LayoutHub.Active) AfterDraw();
    }

    public override void Draw()
    {
        var s = S;
        var p = Theme.P;
        ImGui.SetWindowFontScale(1f);
        using var bodyFont = TextRenderer.PushUi(Scale, BodyFont);
        var origin = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var dl = ImGui.GetWindowDrawList();
        var editor = LayoutHub.Active;
        // Gamecontroller: L1/R1 wechseln die Reiter/Seiten dieses Fensters (ohne eigene Reiter: die Unterreiter der Seite)
        if (!editor && Gamepad.TakeTab(out var padTab, 1)) OnGamepadTab(padTab);
        if (ColorScopes.Gradient is { } cg) Gradient.WindowBackground(cg, Math.Clamp(W.Opacity, 0.4f, 1f));

        // ---- Kopfzeile ----
        var hs = ImGuiHelpers.GlobalScale * HeaderScale;
        var headerH = 56f * hs;
        using (ColorLevels.Part(ElementId, "header", origin, origin + new Vector2(size.X, headerH), Math.Clamp(W.Opacity, 0.4f, 1f), 12f * ImGuiHelpers.GlobalScale,
                                 ImDrawFlags.RoundCornersTop))
        {
            var hp = Theme.P;
            if (ColorLevels.PartOf(ElementId, "header")?.Gradient is not { Enabled: true })
                dl.AddRectFilled(origin, origin + new Vector2(size.X, headerH), Theme.U32(Theme.Alpha(hp.Sidebar, 0.9f)), 12f * ImGuiHelpers.GlobalScale,
                                 ImDrawFlags.RoundCornersTop);
            dl.AddLine(origin + new Vector2(0, headerH), origin + new Vector2(size.X, headerH), Theme.U32(hp.Border));
            // Kopfzeile mit eigener Größe (Teil „header“): Schrift relativ zum Inhalt umrechnen
            using (TextRenderer.PushUi(HeaderScale / MathF.Max(0.01f, Scale), BodyFont))
                DrawHeader(dl, origin, size, headerH, hs);
        }

        // Ziehen an freien Stellen der Kopfzeile (im Editor zieht das Overlay)
        var mouse = ImGui.GetMousePos();
        if (!editor && !Entry.Locked && !dragging && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsAnyItemHovered() &&
            ImGui.IsWindowHovered() && mouse.Y < origin.Y + headerH)
        {
            dragging = true;
            dragStart = mouse;
            posStart = PixelPosition;
        }

        if (dragging)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                Entry.Position = posStart + mouse - dragStart;
            else
            {
                dragging = false;
                Cfg.Save();
            }
        }

        // ---- Inhalt ----
        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + headerH));
        using (ColorLevels.Part(ElementId, "body", new Vector2(origin.X, origin.Y + headerH), origin + size, Math.Clamp(W.Opacity, 0.4f, 1f),
                                 12f * ImGuiHelpers.GlobalScale, ImDrawFlags.RoundCornersBottom))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, BodyPadding * s))
        using (var child = ImRaii.Child("##gwbody", new Vector2(size.X, size.Y - headerH), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (child.Success)
            {
                try
                {
                    // Reiter-/Seitenwechsel: Inhalt blendet ein und gleitet leicht nach oben
                    using var reveal = Motion.PageReveal("gw:" + ElementId, ContentKey);
                    DrawBody(s, editor);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Error(ex, $"[Simplify] Fenster {ElementId}");
                    ImGui.TextColored(new Vector4(1f, 0.5f, 0.4f, 1f), ex.Message);
                }
            }
        }

        if (!editor) DrawResizeGrip(dl, origin, size, s);
    }

    private void DrawHeader(ImDrawListPtr dl, Vector2 origin, Vector2 size, float headerH, float s)
    {
        var mid = origin.Y + headerH / 2f;
        var r = 14f * s;
        var c = new Vector2(origin.X + 18f * s + r, mid);
        dl.AddCircleFilled(c, r, Theme.U32(Theme.Alpha(Theme.Accent, 0.22f)), 32);
        if (HeaderGameIcon != 0)
        {
            var wrap = SharedUi.GameIcons.Wrap(Plugin.TextureProvider, new Dalamud.Interface.Textures.GameIconLookup(HeaderGameIcon));
            var half = new Vector2(MathF.Round(r * 0.78f));
            dl.AddImage(wrap.Handle, c - half, c + half);
        }
        else DrawIcon(dl, c, Icon, Theme.Accent, HeaderScale);

        // Rechts: Knöpfe (Platz vorab berechnen, damit Titel und Reiter nicht darunter rutschen)
        var bs = 30f * s;
        var buttons = OriginalTooltip != null ? 3 : 2;
        var buttonsLeft = origin.X + size.X - 14f * s - buttons * bs - (buttons - 1) * 6f * s;

        var tx = c.X + r + 10f * s;
        Vector2 ts;
        using (TextRenderer.PushUi(1.3f, TitleFont))
        {
            var title = Widgets.Ellipsize(Loc.T(Label), MathF.Max(0f, buttonsLeft - 12f * s - tx));
            ts = ImGui.CalcTextSize(title);
            dl.AddText(new Vector2(tx, mid - ts.Y / 2f), Theme.U32(TitleColor), title);
        }

        var x = MathF.Min(tx + ts.X + 22f * s, buttonsLeft - 12f * s);

        var bx = origin.X + size.X - 14f * s - bs;
        ImGui.SetCursorScreenPos(new Vector2(bx, mid - bs / 2f));
        if (Widgets.IconButton("##gwclose", FontAwesomeIcon.Times, Loc.T("Schließen (Esc)"), size: bs)) IsOpen = false;
        bx -= bs + 6f * s;
        ImGui.SetCursorScreenPos(new Vector2(bx, mid - bs / 2f));
        if (Widgets.EditorButton("##gweditor", Loc.T("Im Layout-Editor anpassen: Position, Größe und Einstellungen"), bs))
            LayoutHub.Configure(ElementId);
        if (OriginalTooltip is { } tip)
        {
            bx -= bs + 6f * s;
            ImGui.SetCursorScreenPos(new Vector2(bx, mid - bs / 2f));
            if (Widgets.IconButton("##gworig", FontAwesomeIcon.ExternalLinkAlt, Loc.T(tip), size: bs))
            {
                Plugin.Log.Information($"[Simplify] Knopf „Original öffnen“: {ElementId}");
                IsOpen = false;
                OpenOriginal();
            }
        }

        DrawHeaderCenter(x, bx - 12f * s, mid, s);
    }

    private void DrawResizeGrip(ImDrawListPtr dl, Vector2 origin, Vector2 size, float s)
    {
        var g = 18f * s;
        var gp = origin + size - new Vector2(g);
        var m = ImGui.GetMousePos();
        var hovered = m.X >= gp.X && m.Y >= gp.Y && m.X <= gp.X + g && m.Y <= gp.Y + g &&
                      ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        if (hovered && !resizing && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            resizing = true;
            dragStart = m;
            sizeStart = BaseSize;
        }

        if (resizing)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var v = Vector2.Clamp(sizeStart + (m - dragStart) / (ImGuiHelpers.GlobalScale * CompScale), MinSize, MaxSize);
                W.Width = v.X;
                W.Height = v.Y;
            }
            else
            {
                resizing = false;
                Cfg.Save();
            }
        }

        if (hovered || resizing) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNwse);
        var col = Theme.U32(Theme.Alpha(Theme.Accent, hovered || resizing ? 0.9f : 0.35f));
        var c = origin + size - new Vector2(6f * s);
        for (var i = 1; i <= 3; i++)
            dl.AddLine(c - new Vector2(i * 4f * s, 0), c - new Vector2(0, i * 4f * s), col, 1.2f * s);
    }

    // ------------------------------------------------------------------ Helfer für Unterklassen

    /// <summary>FontAwesome-Symbol zentriert zeichnen (Symbolschrift ist keine Textschrift, daher hier FontScale).</summary>
    public static void DrawIcon(ImDrawListPtr dl, Vector2 center, FontAwesomeIcon icon, Vector4 color, float scale)
    {
        // Nach den Glyphengrenzen zentriert (SharedUi.Spacing), sonst sitzen Symbole je nach Form schief
        Spacing.Icon(dl, center, icon, Theme.U32(color), scale);
    }

    /// <summary>Reiter-Chip (wie im Journal).</summary>
    public static bool Chip(string label, bool selected, float s, string? id = null)
    {
        var p = Theme.P;
        var h = ImGui.GetFrameHeight();
        var w = ImGui.CalcTextSize(label).X + 24f * s;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id ?? label, new Vector2(w, h));
        var hovered = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var bg = selected ? Theme.Accent : hovered ? p.SurfaceActive : p.SurfaceHover;
        dl.AddRectFilled(pos, pos + new Vector2(w, h), Theme.U32(bg), h / 2f);
        var ts = ImGui.CalcTextSize(label);
        dl.AddText(pos + (new Vector2(w, h) - ts) / 2f, Theme.U32(selected ? Theme.OnAccent : p.Text), label);
        return clicked;
    }

    /// <summary>Breite eines Chips (zum Vorausplanen).</summary>
    public static float ChipWidth(string label, float s) => ImGui.CalcTextSize(label).X + 24f * s;

    /// <summary>Abschnittsüberschrift im Inhalt (Akzentfarbe, Großbuchstaben).</summary>
    public static void SectionTitle(string text, float s, string? right = null)
    {
        var p = Theme.P;
        ImGui.Dummy(new Vector2(0, 2f * s));
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var dl = ImGui.GetWindowDrawList();
        dl.AddText(pos, Theme.U32(Theme.Alpha(Theme.Accent, 0.9f)), Widgets.Ellipsize(text.ToUpperInvariant(), w - 60f * s));
        if (right != null)
        {
            var rs = ImGui.CalcTextSize(right);
            dl.AddText(new Vector2(pos.X + w - rs.X, pos.Y), Theme.U32(p.TextDim), right);
        }

        ImGui.Dummy(new Vector2(w, ImGui.GetTextLineHeight() + 4f * s));
    }

    // ------------------------------------------------------------------ Panel / Layout-Editor

    /// <summary>Alle Panel-Gruppen: „Fenster“ (Skalierung, Größe, Deckkraft), „Verhalten“ (Original ersetzen), dann eigene.</summary>
    public IEnumerable<PanelGroup> AllGroups()
    {
        var w = W;
        yield return new PanelGroup("gw.size." + ElementId, FontAwesomeIcon.Expand, "Größe", () =>
            SizeScopes.DrawParts("gw.size." + ElementId, SizeScopes.Windows, () => Math.Clamp(Entry.Scale, MinScaleValue, MaxScaleValue), () =>
            {
            var changed = false;
            var scale = Entry.Scale;
            if (LayoutHub.ScaleSlider("Skalierung", ref scale, MinScaleValue, MaxScaleValue, basePixels: LayoutHub.BaseWidth(ElementId)))
            {
                Entry.Scale = scale;
                changed = true;
            }

            var size = BaseSize;
            var wv = size.X;
            if (Widgets.Slider("Breite", ref wv, MinSize.X, MaxSize.X, "%.0f px"))
            {
                w.Width = wv;
                w.Height = size.Y;
                changed = true;
            }

            var hv = size.Y;
            if (Widgets.Slider("Höhe", ref hv, MinSize.Y, MaxSize.Y, "%.0f px", "Größe auch mit dem Griff unten rechts im Fenster."))
            {
                w.Width = size.X;
                w.Height = hv;
                changed = true;
            }

            return changed;
            }, Entry.PartScales, ColorLevels.WindowParts), () =>
        {
            Entry.Scale = 1f;
            Entry.PartScales.Clear();
            w.Width = 0;
            w.Height = 0;
        }, $"{SizeScopes.Summary(Math.Clamp(Entry.Scale, MinScaleValue, MaxScaleValue), Entry.PartScales)} · {BaseSize.X:0} × {BaseSize.Y:0}", true);

        yield return new PanelGroup("gw.win." + ElementId, FontAwesomeIcon.WindowRestore, "Fenster", () =>
        {
            var changed = false;
            var o = w.Opacity;
            if (Widgets.SliderPercent("Deckkraft", ref o, 0.4f, 1f))
            {
                w.Opacity = o;
                changed = true;
            }

            return changed;
        }, () => w.Opacity = new GameWindowSettings().Opacity, SizeScopes.Percent(w.Opacity));

        yield return ColorLevels.Group(ElementId, true, ColorLevels.WindowParts);

        if (CanReplaceNative)
        {
            yield return new PanelGroup("gw.behave." + ElementId, FontAwesomeIcon.SlidersH, "Verhalten", () =>
            {
                var v = w.ReplaceNative;
                if (!Widgets.Toggle("Original-Fenster ersetzen", ref v,
                                    "Taste und Hauptmenü öffnen dieses Fenster statt des Originals. Das Original bleibt über den Knopf oben im Fenster erreichbar."))
                    return false;
                w.ReplaceNative = v;
                return true;
            }, () => w.ReplaceNative = true, null, true);
        }

        foreach (var g in SettingsGroups()) yield return g;
    }

    public LayoutElement ToLayoutElement() => new()
    {
        Id = ElementId,
        Label = Label,
        Area = Area,
        GetRect = () => (PixelPosition, PixelSize),
        Move = (pos, final) =>
        {
            Entry.Position = pos;
            if (final) Cfg.Save();
        },
        IsLocked = () => Entry.Locked,
        SetLocked = locked =>
        {
            Entry.Locked = locked;
            Cfg.Save();
        },
        GetScale = () => Math.Clamp(Entry.Scale, MinScaleValue, MaxScaleValue),
        SetScale = (scale, final) =>
        {
            Entry.Scale = Math.Clamp(scale, MinScaleValue, MaxScaleValue);
            if (final) Cfg.Save();
        },
        MinScale = MinScaleValue,
        MaxScale = MaxScaleValue,
        WindowName = WindowId,
        IsVisible = () => Active && Plugin.ObjectTable.LocalPlayer != null,
        SetVisible = on =>
        {
            if (on) Cfg.Enabled = true;
            W.Enabled = on;
            Cfg.Save();
        },
        BlockedBy = BlockedReason,
        DrawSettings = () =>
        {
            if (PanelGroups.Draw(AllGroups())) Cfg.Save();
        },
        ResetSettings = () =>
        {
            PanelGroups.ResetAll(AllGroups());
            Cfg.Save();
        },
    };
}
