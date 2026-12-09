using System;
using System.Numerics;
using SharedUi.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace Mapify.Quests;

/// <summary>
/// Auftragsliste als eigenständiges Element am Bildschirm (Layout-Editor „mapify.quests“, Bereich Komponenten).
/// Position, Skalierung und Sperre stehen in <see cref="QuestListSettings"/>.
/// </summary>
public sealed class QuestListWindow : Window
{
    public const string LayoutId = "mapify.quests";

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar |
        ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav |
        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove;

    private readonly MapModule plugin;
    private readonly QuestListView view = new("w");
    private Vector2 lastSize;
    private float drawnScale = 1f;

    public QuestListWindow(MapModule plugin) : base("Auftragsliste###MapifyQuests", BaseFlags)
    {
        this.plugin = plugin;
        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    private static QuestListSettings Q => MapModule.Configuration.Quests;

    /// <summary>Rand um den Inhalt.</summary>
    private static float Pad => 8f * ImGuiHelpers.GlobalScale;

    public static float Scale => Math.Clamp(Q.Scale, 0.5f, 2.5f);

    /// <summary>Gespeicherte oder Standardposition des Inhalts (links oben).</summary>
    public Vector2 ContentPosition
    {
        get
        {
            var p = Q.Position;
            if (!float.IsNaN(p.X) && !float.IsNaN(p.Y)) return p;
            var vp = ImGui.GetMainViewport();
            var w = lastSize.X > 0 ? lastSize.X : MathF.Max(160f, Q.Width) * ImGuiHelpers.GlobalScale * Scale;
            return new Vector2(MathF.Round(vp.Pos.X + vp.Size.X - w - 24f * ImGuiHelpers.GlobalScale), MathF.Round(vp.Pos.Y + vp.Size.Y * 0.28f));
        }
    }

    public override bool DrawConditions()
    {
        var q = Q;
        if (!q.Enabled || !q.Floating) return false;
        if (LayoutHub.IsHiddenInEditor(LayoutId)) return false;
        if (!MapModule.ClientState.IsLoggedIn || MapModule.ObjectTable.LocalPlayer == null) return false;
        if (LayoutHub.Active) return true;
        if (MapModule.GameGui.GameUiHidden) return false;
        // Steht die Liste schon an der offenen Karte, nicht doppelt zeigen
        if (q.HideFloatingWithMap && plugin.MapWindow.IsOpen && QuestListSettings.SidebarShown && MapModule.Configuration.MapEnabled) return false;
        var c = MapModule.Condition;
        if (MapModule.ClientState.IsGPosing || c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] ||
            c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51])
            return false;
        return true;
    }

    private int colorDepth = -1;

    public override void PreDraw()
    {
        colorDepth = Simplify.Hud.ColorLevels.Enter(LayoutId, false);
        // Im Layout-Editor nimmt das gemeinsame Overlay die Maus, das Element selbst dann nichts.
        Flags = BaseFlags | (LayoutHub.Active ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None);
        Position = ContentPosition - new Vector2(Pad);
        PositionCondition = ImGuiCond.Always;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Pad));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar(3);
        SharedUi.ColorScopes.Exit(colorDepth);
        colorDepth = -1;
    }

    public override void Draw()
    {
        // Spielschrift (Axis) in exakter Größe statt der Dalamud-Schrift, auch für Tooltips
        using var uiFont = SharedUi.TextRenderer.PushUi();
        var dl = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var scale = Scale;
        var width = MathF.Max(160f, Q.Width) * ImGuiHelpers.GlobalScale * scale;
        var size = view.Draw(dl, origin, width, scale, Q.Panel, LayoutHub.Active);
        size = Vector2.Max(size, new Vector2(8f * ImGuiHelpers.GlobalScale * scale));
        drawnScale = scale;
        lastSize = size;
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(size);
    }

    /// <summary>Element für den gemeinsamen Layout-Editor.</summary>
    public SharedUi.Layout.LayoutElement ToLayoutElement(Action drawSettings, Action resetSettings) => new()
    {
        Id = LayoutId,
        HasSample = true,
        Label = "Auftragsliste",
        // Größe aus dem letzten Frame, auf die aktuelle Skalierung umgerechnet (gilt sofort beim Skalieren)
        GetRect = () => (ContentPosition, lastSize == Vector2.Zero
                                              ? new Vector2(MathF.Max(160f, Q.Width), 120f) * ImGuiHelpers.GlobalScale * Scale
                                              : lastSize / drawnScale * Scale),
        Move = (pos, final) =>
        {
            Q.Position = pos;
            if (final) MapModule.Configuration.Save();
        },
        IsLocked = () => Q.Locked,
        SetLocked = v =>
        {
            Q.Locked = v;
            MapModule.Configuration.Save();
        },
        IsVisible = () => Q.Enabled && Q.Floating,
        SetVisible = v =>
        {
            if (v) Q.Enabled = true;
            Q.Floating = v;
            MapModule.Configuration.Save();
        },
        WindowName = "###MapifyQuests",
        // Layout-Editor (Bereich HUD): ein Eintrag mit den Original-Auftragsanzeigen, Anzeige Original / Mapify / Aus
        Replaces = new[] { "_ToDoList", "ScenarioTree", "QuestRedoHud" },
        GetScale = () => Scale,
        SetScale = (s, final) =>
        {
            Q.Scale = Math.Clamp(s, 0.5f, 2.5f);
            if (final) MapModule.Configuration.Save();
        },
        MinScale = 0.5f,
        MaxScale = 2.5f,
        DrawSettings = drawSettings,
        ResetSettings = resetSettings,
    };
}
