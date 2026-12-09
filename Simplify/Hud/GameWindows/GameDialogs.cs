using System;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.GameWindows;

/// <summary>
/// Ersatz für Spielabfragen (was hinter Simplify-Fenstern landen könnte, wird ersetzt). Solange ein
/// Simplify-Spielfenster offen ist, werden „SelectYesno“ (Ja/Nein, z. B. Wegwerfen) und „InputNumeric“ (Menge, z. B.
/// Teilen) versteckt und als eigenes Fenster über allem gezeigt. Antworten gehen als Rückruf an das Spielfenster, wie ein
/// Klick auf dessen Knöpfe (Ja = 0, Nein = 1; Menge = Wert).
/// </summary>
public sealed unsafe class GameDialogs : Window
{
    private const string Yesno = "SelectYesno";
    private const string Numeric = "InputNumeric";
    private static GameDialogs? instance;

    private enum Kind { None, Yesno, Numeric }

    private Kind kind;
    private nint addonPtr;
    private string text = "";
    private bool needsCheck;
    private bool checkedBox;
    private int value, min, max;
    private bool focusInput;

    private GameDialogs() : base("###SimplifyGameDialog",
        ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings)
    {
        RespectCloseHotkey = false;
        IsOpen = false;
    }

    public static void Init(WindowSystem ws)
    {
        if (instance != null) return;
        instance = new GameDialogs();
        ws.AddWindow(instance);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, new[] { Yesno, Numeric }, OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, new[] { Yesno, Numeric }, OnFinalize);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreHide, new[] { Yesno, Numeric }, OnFinalize);
    }

    public static void Dispose(WindowSystem ws)
    {
        if (instance == null) return;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, new[] { Yesno, Numeric }, OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, new[] { Yesno, Numeric }, OnFinalize);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreHide, new[] { Yesno, Numeric }, OnFinalize);
        ws.RemoveWindow(instance);
        instance = null;
    }

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        var self = instance;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (self == null || addon == null) return;
        // Nur ersetzen, solange ein Simplify-Fenster offen ist (sonst liegt nichts darüber) oder wir es schon zeigen
        if (!GameWindow.AnyOpen && self.addonPtr != (nint)addon) return;
        if (addon->IsVisible) addon->IsVisible = false;
        if (self.addonPtr == (nint)addon && self.IsOpen) return;
        self.Capture(args.AddonName, addon);
    }

    private static void OnFinalize(AddonEvent type, AddonArgs args)
    {
        var self = instance;
        if (self != null && self.addonPtr == args.Addon.Address) self.Release();
    }

    private void Capture(string name, AtkUnitBase* addon)
    {
        addonPtr = (nint)addon;
        checkedBox = false;
        if (name == Yesno)
        {
            var y = (AddonSelectYesno*)addon;
            kind = Kind.Yesno;
            text = y->PromptText != null ? y->PromptText->NodeText.ToString() : "";
            needsCheck = y->ConfirmCheckBox != null && y->ConfirmCheckBox->AtkComponentButton.AtkComponentBase.OwnerNode != null &&
                         y->ConfirmCheckBox->AtkComponentButton.AtkComponentBase.OwnerNode->AtkResNode.IsVisible();
        }
        else
        {
            var n = (AddonInputNumeric*)addon;
            kind = Kind.Numeric;
            text = n->PromptText != null ? n->PromptText->NodeText.ToString() : "";
            if (n->NumericInput != null)
            {
                value = n->NumericInput->Value;
                min = n->NumericInput->Data.Min;
                max = n->NumericInput->Data.Max;
            }
            else
            {
                value = min = 1;
                max = 999;
            }

            focusInput = true;
        }

        text = Clean(text);
        IsOpen = true;
    }

    private void Release()
    {
        kind = Kind.None;
        addonPtr = 0;
        IsOpen = false;
    }

    private static string Clean(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s)
            if (c == '\n' || (!char.IsControl(c) && c < '')) sb.Append(c);
        return sb.ToString().Trim();
    }

    private AtkUnitBase* Addon()
    {
        if (addonPtr == 0) return null;
        // Noch dasselbe Fenster geladen?
        var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(kind == Kind.Yesno ? Yesno : Numeric).Address;
        return (nint)a == addonPtr ? a : null;
    }

    public override void PreDraw()
    {
        var io = ImGui.GetIO();
        ImGui.SetNextWindowPos(io.DisplaySize / 2f, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowFocus();
    }

    public override void Draw()
    {
        if (Addon() == null)
        {
            Release();
            return;
        }

        var s = ImGuiHelpers.GlobalScale;
        using var font = TextRenderer.PushUi(1f);
        var w = MathF.Min(420f * s, MathF.Max(260f * s, ImGui.CalcTextSize(text).X + 20f * s));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(w, 6f * s));

        if (kind == Kind.Yesno)
        {
            if (needsCheck) Widgets.Toggle(Loc.T("Bestätigen"), ref checkedBox);
            var bw = (w - 8f * s) / 2f;
            ImGui.BeginDisabled(needsCheck && !checkedBox);
            if (SharedUi.Widgets.Button(Loc.T("Ja") + "##gdyes", new Vector2(bw, 0))) Answer(0);
            ImGui.EndDisabled();
            ImGui.SameLine(0, 8f * s);
            if (SharedUi.Widgets.Button(Loc.T("Nein") + "##gdno", new Vector2(bw, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape)) Answer(1);
        }
        else
        {
            ImGui.SetNextItemWidth(w);
            if (focusInput)
            {
                ImGui.SetKeyboardFocusHere();
                focusInput = false;
            }

            ImGui.InputInt("##gdnum", ref value, 1, 10);
            value = Math.Clamp(value, min, max);
            ImGui.SetNextItemWidth(w);
            ImGui.SliderInt("##gdslider", ref value, min, max);
            var bw = (w - 8f * s) / 2f;
            if (SharedUi.Widgets.Button("OK##gdok", new Vector2(bw, 0)) || ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter))
                Answer(value);
            ImGui.SameLine(0, 8f * s);
            if (SharedUi.Widgets.Button(Loc.T("Abbrechen") + "##gdcancel", new Vector2(bw, 0)) || ImGui.IsKeyPressed(ImGuiKey.Escape)) Cancel();
        }
    }

    private void Answer(int v)
    {
        var ptr = addonPtr;
        var k = kind;
        Release();
        Plugin.Framework.RunOnTick(() =>
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(k == Kind.Yesno ? Yesno : Numeric).Address;
            if ((nint)a != ptr || a == null) return;
            if (k == Kind.Numeric && ((AddonInputNumeric*)a)->NumericInput != null) ((AddonInputNumeric*)a)->NumericInput->SetValue(v);
            a->FireCallbackInt(v);
        });
    }

    private void Cancel()
    {
        var ptr = addonPtr;
        Release();
        Plugin.Framework.RunOnTick(() =>
        {
            var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Numeric).Address;
            if ((nint)a == ptr && a != null) a->Close(true);
        });
    }
}
