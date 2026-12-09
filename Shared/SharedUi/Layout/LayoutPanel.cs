using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace SharedUi.Layout;

/// <summary>
/// Einstellungspanel eines Elements im Layout-Modus. Zeichnet das Plugin, dem das Element gehört (nicht der Leiter),
/// weil nur es die Einstellungen kennt. Der Leiter legt das Fenster „###SharedLayoutPanel.&lt;Plugin&gt;“ über das Overlay
/// und nimmt dort keine Klicks an.
/// </summary>
internal static class LayoutPanel
{
    internal const string WindowPrefix = "###SharedLayoutPanel.";

    private static string lastKey = "";
    private static float contentHeight;

    /// <summary>Größe, die zuletzt vorgegeben wurde; weicht das Fenster davon ab, zieht der Nutzer gerade am Rand.</summary>
    private static Vector2 wantSize;
    private static bool resizing;

    /// <summary>Seiten der Seitenleiste aus dem letzten Bild (Gruppen des Panels).</summary>
    private static System.Collections.Generic.List<Widgets.SideItem> sideItems = new();

    private static float S => ImGuiHelpers.GlobalScale;

    private static void DrawResetConfirm(LayoutElement e)
    {
        using var popup = Dalamud.Interface.Utility.Raii.ImRaii.Popup("##lmpanelresetconfirm");
        if (!popup.Success) return;
        ImGui.TextUnformatted(Loc.T("Standardeinstellungen zurücksetzen?"));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.P.TextDim);
        ImGui.TextUnformatted(Loc.T("Alle Einstellungen dieses Elements werden auf den Standard gesetzt."));
        ImGui.PopStyleColor();
        ImGui.Spacing();
        if (Widgets.AccentButton(Loc.T("Zurücksetzen") + "##lmprs"))
        {
            try { e.ResetSettings?.Invoke(); }
            catch (Exception) { /* ignorieren */ }
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (SharedUi.Widgets.Button(Loc.T("Abbrechen") + "##lmprc")) ImGui.CloseCurrentPopup();
    }

    public static void Draw()
    {
        if (!LayoutHub.Active) { lastKey = ""; return; }
        var (plugin, id) = LayoutHub.PanelTarget;
        if (plugin != LayoutHub.PluginName) { lastKey = ""; return; }
        var e = LayoutHub.LocalElement(id);
        if (e?.DrawSettings == null) return;

        var vp = ImGui.GetMainViewport();
        var ls = LayoutHub.Settings;
        var width = ls.PanelW > 0 ? ls.PanelW * S : (sideItems.Count > 0 ? 430f : 380f) * S;
        width = Math.Clamp(width, 300f * S, MathF.Max(300f * S, vp.Size.X - 20f * S));
        var maxH = vp.Size.Y * 0.8f;
        var key = plugin + "|" + id;
        var initPos = Vector2.Zero;
        if (key != lastKey)
        {
            // neben das Element legen (rechts, sonst links), danach frei verschiebbar
            lastKey = key;
            contentHeight = 0f;
            sideItems = new System.Collections.Generic.List<Widgets.SideItem>();
            var (pos, size) = e.GetRect();
            var gap = 14f * S;
            var x = pos.X + size.X + gap;
            if (x + width > vp.Pos.X + vp.Size.X) x = pos.X - width - gap;
            x = Math.Clamp(x, vp.Pos.X + 8f * S, MathF.Max(vp.Pos.X + 8f * S, vp.Pos.X + vp.Size.X - width - 8f * S));
            var y = Math.Clamp(pos.Y, vp.Pos.Y + 8f * S, MathF.Max(vp.Pos.Y + 8f * S, vp.Pos.Y + vp.Size.Y - maxH - 8f * S));
            WindowDrag.Reset("panel");
            initPos = new Vector2(x, y);
            ImGui.SetNextWindowFocus();
        }

        // Größe: gespeichert (Nutzer hat gezogen) oder Höhe nach Inhalt. Während der Nutzer zieht, nichts vorgeben.
        var h = ls.PanelH > 0
                    ? Math.Clamp(ls.PanelH * S, 160f * S, MathF.Max(160f * S, vp.Size.Y - 20f * S))
                    : contentHeight > 0 ? Math.Clamp(contentHeight, 160f * S, MathF.Max(160f * S, maxH)) : 300f * S;
        if (!resizing)
        {
            wantSize = new Vector2(MathF.Floor(width), MathF.Floor(h));
            ImGui.SetNextWindowSize(wantSize, ImGuiCond.Always);
        }

        ImGui.SetNextWindowSizeConstraints(new Vector2(300f * S, 160f * S), vp.Size - new Vector2(20f * S));
        // Editor-Look: getönter Hintergrund und Rahmen in der Editor-Farbe (hebt sich von den Komponenten ab)
        // Position selbst führen (vor Begin): kein Hinterherhängen beim Ziehen, Einrasten und Bildschirmgrenzen
        WindowDrag.PreBegin("panel", initPos);
        var pushed = Theme.PushEditor(new Vector2(14f, 12f) * S);
        // Panel blendet beim Öffnen (und beim Wechsel zu einem anderen Element) ein
        Motion.BeginWindowFade("lmpanel:" + e.Id, 0.16f);
        var open = ImGui.Begin(Loc.T(e.Label) + WindowPrefix + LayoutHub.PluginName,
                               ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse |
                               ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove);
        var panelFont = TextRenderer.PushUi();
        try
        {
            // Größe am Rand oder Griff gezogen? Beim Loslassen für alle Panels merken
            var nowSize = ImGui.GetWindowSize();
            if (!resizing && Vector2.DistanceSquared(nowSize, wantSize) > 2.25f && ImGui.IsMouseDown(ImGuiMouseButton.Left)) resizing = true;
            if (resizing && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                resizing = false;
                ls.PanelW = nowSize.X / S;
                ls.PanelH = nowSize.Y / S;
                LayoutHub.SaveSettings();
            }

            if (open)
            {
                var start = ImGui.GetCursorPosY();
                var wp = ImGui.GetWindowPos();
                var headH = ImGui.GetFrameHeight() + ImGui.GetStyle().WindowPadding.Y + 6f * S;
                ImGui.PushClipRect(wp, wp + ImGui.GetWindowSize(), false);
                ImGui.GetWindowDrawList().AddRectFilled(wp, new Vector2(wp.X + ImGui.GetWindowSize().X, wp.Y + headH),
                                                        Theme.U32(Theme.Alpha(Theme.EditorColor, 0.16f)), 12f * S, ImDrawFlags.RoundCornersTop);
                ImGui.PopClipRect();
                // Kopf (bleibt stehen): Name, Zurücksetzen, Schließen
                var close = ImGui.GetFrameHeight();
                // Titel vor den Knöpfen rechts kürzen (sonst läuft er bei langen Namen darunter)
                var titleRoom = ImGui.GetContentRegionAvail().X - close * (e.ResetSettings != null ? 2f : 1f) - 6f * S - Spacing.Sm * S;
                ImGui.AlignTextToFramePadding();
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.EditorColor);
                ImGui.TextUnformatted(Widgets.Ellipsize(LayoutHub.PluginName + " · " + Loc.T(e.Label), titleRoom));
                ImGui.PopStyleColor();
                if (e.ResetSettings != null)
                {
                    ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - close * 2f - 6f * S);
                    if (Widgets.IconButton("##lmpanelreset", FontAwesomeIcon.Undo, Loc.T("Standardeinstellungen dieses Elements wiederherstellen")))
                        ImGui.OpenPopup("##lmpanelresetconfirm");
                    DrawResetConfirm(e);
                }

                ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - close);
                if (Widgets.IconButton("##lmpanelclose", FontAwesomeIcon.Times, Loc.T("Schließen")))
                    LayoutHub.OpenPanel("", "");
                ImGui.Dummy(new Vector2(0, 4f * S));
                var style = ImGui.GetStyle();
                var headerUsed = ImGui.GetCursorPosY() - start;

                // Beispieldaten: leere Komponenten mit Beispielinhalten füllen
                if (e.HasSample)
                {
                    var skey = LayoutHub.PluginName + "|" + e.Id;
                    var all = LayoutHub.IsSampleKey(LayoutHub.AllSamples);
                    var on = all || LayoutHub.IsSampleKey(skey);
                    ImGui.BeginDisabled(all);
                    if (Widgets.Toggle("Beispieldaten anzeigen##lmsample", ref on,
                                       all
                                           ? "Im Editor-Menü ist „Beispieldaten in allen Komponenten“ eingeschaltet."
                                           : "Füllt die Komponente im Layout-Editor mit Beispielinhalten, damit du siehst, wie sie später aussieht. Gilt nur im Editor."))
                        LayoutHub.SetSample(skey, on);
                    ImGui.EndDisabled();
                    ImGui.Dummy(new Vector2(0, 2f * S));
                }

                // Inhalt scrollt unter dem Kopf
                var bodyH = MathF.Max(40f * S, ImGui.GetContentRegionAvail().Y);
                float bodyContent = 0;

                // Seitenleiste links: je Gruppe des Panels ein Symbol (statt Akkordeons)
                var iconSize = 30f * S;
                var sideH = 0f;
                if (sideItems.Count > 0)
                {
                    var sideW = iconSize + 6f * S;
                    var sideTop = ImGui.GetCursorScreenPos();
                    ImGui.BeginChild("##lmpanelside", new Vector2(sideW, bodyH), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                    var s0 = ImGui.GetCursorPosY();
                    Widgets.DrawSidebarIcons(key, sideItems, iconSize);
                    sideH = ImGui.GetCursorPosY() - s0;
                    ImGui.EndChild();
                    var lx = sideTop.X + sideW + 4f * S;
                    ImGui.GetWindowDrawList().AddLine(new Vector2(lx, sideTop.Y), new Vector2(lx, sideTop.Y + bodyH),
                                                      Theme.U32(Theme.Alpha(Theme.P.Border, 0.7f)));
                    ImGui.SameLine(0, 10f * S);
                }

                // Körper je Seite um einen kleinen Rand breiter als der Inhalt (in den Fensterrand hinein): Inhalt bleibt bündig mit
                // dem Kopf, klebt aber nicht an der Bildlaufleiste, sobald sie erscheint
                var gutter = Spacing.Sm * S;
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() - gutter);
                var bodyW = ImGui.GetContentRegionAvail().X + gutter;
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(gutter, 0));
                var bodyOpen = ImGui.BeginChild("##lmpanelbody", new Vector2(bodyW, bodyH), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
                ImGui.PopStyleVar();
                if (bodyOpen)
                {
                    var b0 = ImGui.GetCursorPosY();
                    Widgets.BeginSidebar(key);
                    try { e.DrawSettings(); }
                    catch (Exception) { /* Fehler im Plugin-Callback: Fenster trotzdem sauber schließen */ }
                    finally { sideItems = Widgets.EndSidebar(); }
                    bodyContent = ImGui.GetCursorPosY() - b0 + 4f * S;
                }

                ImGui.EndChild();
                contentHeight = headerUsed + MathF.Max(bodyContent, sideH + 4f * S) + style.WindowPadding.Y * 2f + 2f * S;
                WindowDrag.InWindow("panel");
            }
        }
        catch (Exception)
        {
            // Fehler im Plugin-Callback sollen das Overlay nicht stören
        }
        finally
        {
            panelFont?.Dispose();
            ImGui.End();
            Motion.EndWindowFade();
            Theme.Pop(pushed);
        }
    }
}
