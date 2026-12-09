using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Game.Chat;

/// <summary>
/// Senden an das Spiel und Übernahme der Spiel-Eingabe: Öffnet das Spiel sein (ausgeblendetes) Chat-Eingabefeld
/// (Enter, „/“, Antworten …), wird es sofort wieder geschlossen und stattdessen die Simplify-Eingabe geöffnet.
/// Mit <see cref="ChatSettings.StrictActivation"/> öffnet nur Enter, „/“ (oder ein Klick) die Eingabe; jede andere Taste,
/// die das Spiel ins Eingabefeld leiten würde, wird verworfen statt im Chat zu landen.
/// </summary>
public static unsafe class ChatInput
{
    /// <summary>Kanäle zum Umschalten (Befehl ohne Text wechselt im Spiel den Kanal).</summary>
    public static readonly (string Label, string Command, ChatGroup Group)[] Channels =
    {
        ("Sagen", "/s", ChatGroup.Say),
        ("Gruppe", "/p", ChatGroup.Party),
        ("Allianz", "/a", ChatGroup.Alliance),
        ("Freie Gesellschaft", "/fc", ChatGroup.FreeCompany),
        ("Rufen", "/sh", ChatGroup.Shout),
        ("Schreien", "/y", ChatGroup.Yell),
        ("Neulingsnetzwerk", "/n", ChatGroup.Novice),
        ("PvP-Team", "/pt", ChatGroup.PvpTeam),
        ("LS 1", "/l1", ChatGroup.Linkshell), ("LS 2", "/l2", ChatGroup.Linkshell), ("LS 3", "/l3", ChatGroup.Linkshell), ("LS 4", "/l4", ChatGroup.Linkshell),
        ("LS 5", "/l5", ChatGroup.Linkshell), ("LS 6", "/l6", ChatGroup.Linkshell), ("LS 7", "/l7", ChatGroup.Linkshell), ("LS 8", "/l8", ChatGroup.Linkshell),
        ("CWLS 1", "/cwl1", ChatGroup.CrossLinkshell), ("CWLS 2", "/cwl2", ChatGroup.CrossLinkshell), ("CWLS 3", "/cwl3", ChatGroup.CrossLinkshell),
        ("CWLS 4", "/cwl4", ChatGroup.CrossLinkshell), ("CWLS 5", "/cwl5", ChatGroup.CrossLinkshell), ("CWLS 6", "/cwl6", ChatGroup.CrossLinkshell),
        ("CWLS 7", "/cwl7", ChatGroup.CrossLinkshell), ("CWLS 8", "/cwl8", ChatGroup.CrossLinkshell),
    };

    /// <summary>Die Simplify-Eingabe soll im nächsten Bild aktiv werden, mit diesem Text (null = nichts angefordert).</summary>
    public static string? RequestedText { get; private set; }

    /// <summary>Simplify-Eingabe ist gerade aktiv (vom Fenster gesetzt).</summary>
    public static bool InputActive { get; set; }

    /// <summary>Simplify-Chat ersetzt gerade das Original (vom Fenster gesetzt, sonst nichts abfangen).</summary>
    public static Func<bool>? Replacing;

    public static readonly List<string> History = new();
    private static bool initialized;
    private static int stealCooldown;

    private static ChatSettings C => Plugin.Configuration.GameUi.Chat;

    public static void Init()
    {
        if (initialized) return;
        Plugin.Framework.Update += OnUpdate;
        initialized = true;
    }

    public static void Dispose()
    {
        if (initialized) Plugin.Framework.Update -= OnUpdate;
        initialized = false;
        RequestedText = null;
    }

    /// <summary>Simplify-Eingabe öffnen (z. B. Klick auf „Flüstern“, Enter).</summary>
    public static void Open(string text = "") => RequestedText = text;

    /// <summary>Vom Fenster abgeholt.</summary>
    public static string? TakeRequest()
    {
        var t = RequestedText;
        RequestedText = null;
        return t;
    }

    /// <summary>Text ans Spiel schicken (wie im Chat-Eingabefeld: Kanaltext oder /Befehl).</summary>
    public static void Send(string text)
    {
        text = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (text.Length == 0) return;
        if (History.Count == 0 || History[^1] != text) History.Add(text);
        if (History.Count > 50) History.RemoveAt(0);
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            try
            {
                // Dalamud-Befehle (/simplify, /xlplugins …) direkt, alles andere wie aus dem Chat-Eingabefeld
                if (text.StartsWith('/') && Plugin.CommandManager.ProcessCommand(text)) return;
                var bytes = System.Text.Encoding.UTF8.GetByteCount(text);
                if (bytes > 500)
                {
                    Plugin.Chat.PrintError(SharedUi.Loc.T("Nachricht zu lang (höchstens 500 Zeichen)."), "Simplify");
                    return;
                }

                var str = Utf8String.FromString(text);
                try
                {
                    // Nur Zeichen, die auch das Chat-Eingabefeld des Spiels zulässt
                    str->SanitizeString((AllowedEntities)0x27F, null);
                    if (str->Length == 0) return;
                    var ui = UIModule.Instance();
                    if (ui != null) ui->ProcessChatBoxEntry(str, nint.Zero, false);
                }
                finally
                {
                    str->Dtor(true);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "[Simplify] Chat senden fehlgeschlagen");
            }
        });
    }

    /// <summary>Aktueller Spielkanal (für die Anzeige vor der Eingabe).</summary>
    public static (string Label, ChatGroup Group) CurrentChannel()
    {
        try
        {
            var shell = RaptureShellModule.Instance();
            if (shell == null) return ("Sagen", ChatGroup.Say);
            var t = shell->ChatType;
            return t switch
            {
                0 => (SharedUi.Loc.T("Flüstern") + " " + shell->TellName.ToString(), ChatGroup.Tell),
                1 => ("Sagen", ChatGroup.Say),
                2 => ("Gruppe", ChatGroup.Party),
                3 => ("Allianz", ChatGroup.Alliance),
                4 => ("Schreien", ChatGroup.Yell),
                5 => ("Rufen", ChatGroup.Shout),
                6 => ("Freie Gesellschaft", ChatGroup.FreeCompany),
                7 => ("PvP-Team", ChatGroup.PvpTeam),
                8 => ("Neulingsnetzwerk", ChatGroup.Novice),
                >= 9 and <= 16 => ("CWLS " + (t - 8), ChatGroup.CrossLinkshell),
                >= 19 and <= 26 => ("LS " + (t - 18), ChatGroup.Linkshell),
                _ => ("Sagen", ChatGroup.Say),
            };
        }
        catch (Exception)
        {
            return ("Sagen", ChatGroup.Say);
        }
    }

    // ------------------------------------------------------------------ Spiel-Eingabe übernehmen

    private static void OnUpdate(IFramework framework)
    {
        try
        {
            if (Replacing?.Invoke() != true) return;
            if (stealCooldown > 0) stealCooldown--;
            var input = NativeInput(out var addon);
            if (input == null) return;
            var active = IsNativeActive(input);
            if (!active) return;

            // Text, den das Spiel schon eingetragen hat („/“, „/r Name “ beim Antworten …)
            var text = input->AtkComponentInputBase.RawString.ToString();
            input->SetText("");
            var module = RaptureAtkModule.Instance();
            if (module != null) module->ClearFocus();
            AtkStage.Instance()->ClearFocus();
            if (stealCooldown > 0) return;
            stealCooldown = 3;

            // Nur Enter (leer) oder „/…“ öffnen die Eingabe; andere Tasten gehen verloren statt im Chat zu landen
            if (C.StrictActivation && text.Length > 0 && !text.StartsWith('/')) return;
            Open(text);
        }
        catch (Exception)
        {
            // nie das Spiel stören
        }
    }

    private static bool IsNativeActive(AtkComponentTextInput* input)
    {
        var module = RaptureAtkModule.Instance();
        if (module == null || !module->IsTextInputActive()) return false;
        return module->TextInput.TargetTextInputEventInterface == &input->AtkTextInputEventInterface;
    }

    /// <summary>Eingabefeld des Original-Chats (ChatLog), sonst null.</summary>
    private static AtkComponentTextInput* NativeInput(out AtkUnitBase* addon)
    {
        addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("ChatLog").Address;
        if (addon == null) return null;
        var uld = addon->UldManager;
        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var node = uld.NodeList[i];
            if (node == null || (ushort)node->Type < 1000) continue;
            var comp = ((AtkComponentNode*)node)->Component;
            if (comp == null) continue;
            var info = (AtkUldComponentInfo*)comp->UldManager.Objects;
            if (info != null && info->ComponentType == ComponentType.TextInput)
                return (AtkComponentTextInput*)comp;
        }

        return null;
    }

    /// <summary>
    /// Rückfall, falls das Spiel bei ausgeblendetem Original kein Eingabefeld öffnet: Enter bzw. „/“ im ImGui-Eingang,
    /// solange nichts anderes Text annimmt. Vom Fenster je Bild aufgerufen.
    /// </summary>
    public static void PollKeys()
    {
        if (InputActive || RequestedText != null) return;
        var io = ImGui.GetIO();
        if (io.WantTextInput) return;
        var module = RaptureAtkModule.Instance();
        if (module != null && module->IsTextInputActive()) return; // anderes Spiel-Eingabefeld (z. B. Gruppensuche)
        // Hat ein Spielfenster den Fokus (Dialog, Ja/Nein …), gehört Enter ihm
        var stage = AtkStage.Instance();
        if (stage != null && stage->GetFocus() != null) return;
        if (ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false))
        {
            Open("");
            return;
        }

        for (var i = 0; i < io.InputQueueCharacters.Size; i++)
            if (io.InputQueueCharacters[i] == '/')
            {
                Open("/");
                return;
            }
    }
}
