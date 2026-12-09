using System;
using System.Collections.Generic;
using System.Numerics;
using SharedUi;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Simplify.Hud.Character;

/// <summary>
/// Rechtsklick-Menü für Gegenstandsfelder (das Spielmenü öffnete sich HINTER dem Simplify-Fenster und
/// schloss sofort wieder – Spielfenster liegen immer unter Plugin-Fenstern). Wir lassen das Spiel sein Menü wie gewohnt
/// füllen (AgentInventoryContext.OpenForItemSlot, im Spieltakt), verstecken dessen Fenster „ContextMenu“ und zeigen die
/// Einträge als eigenes Menü über unserem Fenster. Eine Auswahl wird als Klick an das Spielmenü weitergegeben
/// (Rückruf 0, Index, 0, 0, 0 wie bei einem echten Klick); öffnet sie ein Untermenü, werden dessen Einträge übernommen.
/// </summary>
public static unsafe class SlotMenu
{
    private const string Addon = "ContextMenu";
    private static bool initialized;
    private static bool active;         // unser Menü ist offen (Spielmenü wird versteckt)
    private static bool openPopup;      // im nächsten Bild Popup öffnen
    private static int waitTicks;       // Takte, die wir nach dem Öffnen auf die Einträge warten
    private static Vector2 popupPos;
    private static readonly List<(string Label, bool Disabled)> Entries = new();
    private static int signature;
    private static uint ownerId;      // Popup gehört dem Fenster, das es geöffnet hat
    private static bool awaiting;     // Auswahl gesendet, Antwort des Spiels (Untermenü oder Schließen) steht aus

    public static void Init()
    {
        if (initialized) return;
        initialized = true;
        Plugin.Framework.Update += OnUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Addon, OnPreDraw);
    }

    public static void Dispose()
    {
        if (!initialized) return;
        initialized = false;
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Addon, OnPreDraw);
    }

    /// <summary>Menü für ein Feld anfordern (aus dem Zeichnen heraus; das Spiel wird im nächsten Takt gefragt).</summary>
    public static void Open(SlotRef r)
    {
        popupPos = ImGui.GetMousePos();
        ownerId = 0;
        Plugin.Framework.RunOnTick(() =>
        {
            try
            {
                var agent = AgentInventoryContext.Instance();
                if (agent == null) return;
                var inv = AgentInventory.Instance();
                var addonId = inv != null ? inv->GetAddonId() : 0u;
                active = true;
                var item = ItemSlots.Get(r.Type, r.Slot);
                ItemFinder.LastItem = item != null ? item->GetBaseItemId() : 0;
                Entries.Clear();
                signature = 0;
                waitTicks = 10;
                agent->OpenForItemSlot(r.Type, r.Slot, 0, addonId);
            }
            catch (Exception ex)
            {
                active = false;
                Plugin.Log.Warning(ex, "[Simplify] Kontextmenü fehlgeschlagen");
            }
        });
    }

    private static void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        if (!active) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon != null && addon->IsVisible) addon->IsVisible = false;
    }

    private static AtkUnitBase* MenuAddon()
    {
        var a = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Addon).Address;
        return a;
    }

    /// <summary>Einträge aus dem Agent lesen, sobald das Spielmenü steht.</summary>
    private static void OnUpdate(IFramework fw)
    {
        if (!active) return;
        var agent = AgentInventoryContext.Instance();
        var addon = MenuAddon();
        var open = agent != null && agent->IsAgentActive() && addon != null;
        if (!open)
        {
            if (waitTicks-- > 0) return;
            // Spielmenü zu (Auswahl ausgeführt oder abgebrochen)
            active = false;
            awaiting = false;
            Entries.Clear();
            return;
        }

        if (addon->IsVisible) addon->IsVisible = false;
        var start = agent->ContexItemStartIndex;
        var count = agent->ContextItemCount;
        var sig = HashCode.Combine(start, count, (int)agent->ContextItemDisabledMask, (nint)agent->TargetInventorySlot);
        if (sig == signature && Entries.Count > 0) return;
        var list = new List<(string, bool)>();
        var ps = agent->EventParams;
        for (var i = 0; i < count && start + i < ps.Length; i++)
        {
            var v = ps[start + i];
            var label = Clean(v.GetValueAsString());
            if (label.Length == 0) continue;
            list.Add((label, agent->IsContextItemDisabled(i)));
        }

        if (list.Count == 0) return;
        Entries.Clear();
        Entries.AddRange(list);
        signature = sig;
        awaiting = false;
        openPopup = true;
    }

    private static string Clean(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s)
            if (!char.IsControl(c) && c < '') sb.Append(c);
        return sb.ToString().Trim();
    }

    /// <summary>Im Fenster nach dem Raster aufrufen: zeichnet das Menü (Popup über allem).</summary>
    public static void Draw(float scale)
    {
        if (!active && !ImGui.IsPopupOpen("##simplifyslotmenu")) return;
        var id = ImGui.GetID("##simplifyslotmenu");
        if (ownerId != 0 && id != ownerId) return;
        var s = Theme.S * scale;
        if (openPopup && Entries.Count > 0)
        {
            openPopup = false;
            ownerId = id;
            ImGui.SetNextWindowPos(popupPos);
            ImGui.OpenPopup("##simplifyslotmenu");
        }

        using (TextRenderer.PushUi(scale))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6f, 6f) * s);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4f, 2f) * s);
            ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8f * s);
            ImGui.PushStyleColor(ImGuiCol.PopupBg, Theme.Alpha(Theme.P.Surface, 0.98f));
            if (ImGui.BeginPopup("##simplifyslotmenu"))
            {
                var w = 0f;
                foreach (var e in Entries) w = MathF.Max(w, ImGui.CalcTextSize(e.Label).X);
                w += 24f * s;
                for (var i = 0; i < Entries.Count; i++)
                {
                    var (label, disabled) = Entries[i];
                    if (disabled) ImGui.BeginDisabled();
                    if (ImGui.Selectable($"{label}##sm{i}", false, ImGuiSelectableFlags.None, new Vector2(w, 0)))
                    {
                        Choose(i);
                    }

                    if (disabled) ImGui.EndDisabled();
                }

                ImGui.EndPopup();
            }
            else if (active && !openPopup && !awaiting && Entries.Count > 0)
            {
                // Popup geschlossen (Klick daneben/Esc): Spielmenü ebenfalls schließen
                Cancel();
            }

            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
    }

    private static void Choose(int index)
    {
        // Entries bleiben bis zur Antwort des Spiels; Untermenüs füllen sie neu
        signature = 0;
        awaiting = true;
        Plugin.Framework.RunOnTick(() =>
        {
            var addon = MenuAddon();
            if (addon == null) return;
            var values = stackalloc AtkValue[5];
            values[0].SetInt(0);
            values[1].SetInt(index);
            values[2].SetUInt(0);
            values[3].SetInt(0);
            values[4].SetInt(0);
            addon->FireCallback(5, values, true);
            waitTicks = 10;
        });
    }

    private static void Cancel()
    {
        active = false;
        Entries.Clear();
        Plugin.Framework.RunOnTick(() =>
        {
            var agent = AgentInventoryContext.Instance();
            if (agent != null && agent->IsAgentActive()) agent->Hide();
        });
    }
}
