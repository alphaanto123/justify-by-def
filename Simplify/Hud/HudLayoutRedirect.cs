using System;
using SharedUi;
using SharedUi.Layout;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Simplify.Hud;

/// <summary>
/// Ist Simplify aktiv, öffnet das HUD-Layout des Spiels stattdessen unseren Layout-Editor (Bereich „HUD“),
/// aber nur, wenn alle geladenen Spiel-Elemente erkannt und speicherbar sind; sonst bleibt das Original. Rückweg: Knopf im Editor,
/// Knopf auf der Seite „Allgemein“ oder „/simplify hudlayout“ öffnen einmalig das Original.
/// Umsetzung: Wird der Agent des HUD-Layouts aktiv, wird er sofort wieder geschlossen (Agent.Hide, wie beim Schließen-Knopf).
/// </summary>
public static unsafe class HudLayoutRedirect
{
    public const string ActionId = "simplify.hudlayout.original";

    /// <summary>Original ausdrücklich gewünscht: gilt, bis das Original wieder geschlossen ist.</summary>
    private static bool bypass;
    /// <summary>Bilder, die wir nach einem Öffnen-Wunsch auf den Agenten warten, bevor der Wunsch verfällt.</summary>
    private static int bypassWait;
    private static bool wasActive;
    private static int notices;
    private static bool lastActive;
    private static int traceLater;
    private static int sinceClose = -1;

    public static void Init()
    {
        LayoutHub.AddAction(LayoutHub.NativeArea, ActionId, "Original-HUD-Layout des Spiels öffnen", OpenOriginal,
                            "Für Einstellungen, die nur das Spiel bietet (z. B. Form der Kommandoleisten). Der Layout-Editor wird dafür geschlossen.");
        Plugin.Framework.Update += OnUpdate;
        Plugin.PluginInterface.UiBuilder.Draw += DrawBackButton;
    }

    public static void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.PluginInterface.UiBuilder.Draw -= DrawBackButton;
        LayoutHub.RemoveAction(ActionId);
    }

    private static AgentInterface* Agent()
    {
        var m = AgentModule.Instance();
        return m == null ? null : m->GetAgentByInternalId(AgentId.HudLayout);
    }

    /// <summary>Spieleigenes HUD-Layout öffnen, ohne dass es umgeleitet wird.</summary>
    public static void OpenOriginal()
    {
        bypass = true;
        bypassWait = 120;
        if (LayoutHub.Active) LayoutHub.SetActive(false);
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var a = Agent();
            if (a != null && !a->IsAgentActive()) a->Show();
        });
    }

    /// <summary>Vom Original-HUD-Layout zurück in unseren Editor (Bereich „HUD“).</summary>
    public static void OpenEditor()
    {
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var a = Agent();
            if (a != null && a->IsAgentActive()) a->Hide();
            LayoutHub.SetActive(true);
            LayoutHub.SetArea(LayoutHub.NativeArea);
        });
    }

    /// <summary>Rückweg im Original-HUD-Layout: Knopf oben mittig über der Spieloberfläche.</summary>
    private static void DrawBackButton()
    {
        var cfg = Plugin.Configuration;
        if (!cfg.Enabled || !cfg.NativeLayoutEnabled || !NativeLayout.Available || !LayoutHub.GameLayoutOpen) return;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(vp.Pos.X + vp.Size.X / 2f, vp.Pos.Y + 6f), ImGuiCond.Always, new Vector2(0.5f, 0f));
        var pushed = Theme.Push(new Vector2(8f, 6f), 0.94f);
        if (ImGui.Begin("###SimplifyHudLayoutBack",
                        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings |
                        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove))
        {
            if (Widgets.AccentButton(Loc.T("Zum Layout-Editor wechseln") + "##hudback")) OpenEditor();
            if (ImGui.IsItemHovered())
                Widgets.Tooltip(Loc.T("Schließt das HUD-Layout des Spiels und öffnet den Layout-Editor („HUD“). Änderungen hier vorher im Spiel speichern."));
        }

        ImGui.End();
        Theme.Pop(pushed);
    }

    private static bool Enabled
    {
        get
        {
            var cfg = Plugin.Configuration;
            return cfg.Enabled && cfg.NativeLayoutEnabled && cfg.HudLayoutUseEditor && LayoutHub.Initialized && NativeLayout.Available;
        }
    }

    private static void OnUpdate(IFramework framework)
    {
        try
        {
            var a = Agent();
            if (a == null) return;
            var active = a->IsAgentActive();
            // Protokoll: Zustand gespeicherter Elemente rund um das Original-HUD-Layout
            if (active != lastActive)
            {
                NativeLayout.TraceWatched(active ? "HUD-Layout auf" : "HUD-Layout zu");
                traceLater = active ? 30 : 0;
                lastActive = active;
                sinceClose = active ? -1 : 0;
            }

            // Nach dem Schließen des Original-HUD-Layouts mehrmals unsere gespeicherten Positionen wiederherstellen (das Spiel setzt
            // verschobene Elemente dabei auf die Grundposition zurück, teils erst ein paar Bilder später)
            if (sinceClose >= 0)
            {
                if (sinceClose is 0 or 1 or 3 or 10 or 30 or 60) NativeLayout.RestoreAfterGameLayout($"HUD-Layout zu +{sinceClose}");
                if (++sinceClose > 60) sinceClose = -1;
            }
            else if (traceLater > 0 && --traceLater == 0)
            {
                NativeLayout.TraceWatched("HUD-Layout +30 Bilder");
            }

            if (!active)
            {
                if (wasActive) bypass = false; // Original geschlossen → nächstes Öffnen wieder umleiten
                else if (bypass && --bypassWait <= 0) bypass = false;
                wasActive = false;
                return;
            }

            if (wasActive || bypass || !Enabled)
            {
                wasActive = true;
                return;
            }

            // Gerade geöffnet: nur umleiten, wenn unser Editor alle Spiel-Elemente bedienen kann
            var missing = NativeLayout.Missing();
            if (missing.Count > 0)
            {
                wasActive = true;
                Plugin.Log.Information("[Simplify] HUD-Layout: Original geöffnet, nicht erkannt: " + string.Join(", ", missing));
                if (notices++ < 3)
                    Plugin.Chat.Print(string.Format(Loc.T("[Simplify] Original-HUD-Layout geöffnet, weil {0} Spiel-Element(e) nicht erkannt wurden: {1}"),
                                                    missing.Count, string.Join(", ", missing)));
                return;
            }

            a->Hide();
            LayoutHub.SetActive(true);
            LayoutHub.SetArea(LayoutHub.NativeArea);
            Plugin.Log.Information("[Simplify] HUD-Layout → Layout-Editor (HUD)");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] HUD-Layout umleiten");
            Plugin.Framework.Update -= OnUpdate;
        }
    }
}
