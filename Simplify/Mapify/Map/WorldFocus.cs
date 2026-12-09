using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Mapify.Map;

/// <summary>
/// Gehört das markierte Kartensymbol (<see cref="MapPin"/>) zu einem NPC/Objekt in der Nähe, leuchtet auch dessen
/// Symbol über dem Kopf im selben Fokus-Stil. Zuordnung: nächstes Ereignis-Objekt
/// (kein Spieler/Gegner) höchstens <see cref="MatchRadius"/> Yalm von der Markierung entfernt.
/// Position: Markierungssymbol bzw. Namenssymbol der Namensplakette, sonst über dem Namen, sonst über der Figur.
/// </summary>
public static unsafe class WorldFocus
{
    private const float MatchRadius = 4f;
    private static ulong objectId;
    private static long nextSearch;

    public static void Draw()
    {
        if (!MapPin.Active || MapModule.ClientState.MapId != MapPin.MapId || MapModule.GameGui.GameUiHidden) return;
        var c = MapModule.Condition;
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78] ||
            c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]) return;

        var obj = Find();
        if (obj == null) return;

        var sc = ImGuiHelpers.GlobalScale;
        if (!PlateIcon(obj.Address, out var center, out var size, out var hasGameIcon))
        {
            if (!MapModule.GameGui.WorldToScreen(obj.Position + new Vector3(0, 2.4f, 0), out center)) return;
            size = 36f * sc;
            hasGameIcon = false;
        }

        size = Math.Clamp(size, 18f * sc, 90f * sc);
        var dl = ImGui.GetBackgroundDrawList();
        MapRenderer.DrawFocus(dl, center, size);
        // Kartensymbol immer mittig im Leuchten (Ring war leer, der Knoten der Namensplakette war sichtbar,
        // zeigte aber kein Bild). Liegt das gleiche Spielsymbol darunter, deckt es sich.
        _ = hasGameIcon;
        MapRenderer.DrawIcon(dl, MapPin.IconId, center, size * 0.85f);
    }

    private static Dalamud.Game.ClientState.Objects.Types.IGameObject? Find()
    {
        var now = Environment.TickCount64;
        if (now >= nextSearch)
        {
            nextSearch = now + 250;
            objectId = 0;
            var best = MatchRadius;
            var pin = new Vector2(MapPin.World.X, MapPin.World.Z);
            foreach (var o in MapModule.ObjectTable)
            {
                if (o.ObjectKind is ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.Companion or ObjectKind.Mount
                    or ObjectKind.Ornament or ObjectKind.None) continue;
                if (!o.IsTargetable) continue;
                var d = Vector2.Distance(pin, new Vector2(o.Position.X, o.Position.Z));
                if (d >= best) continue;
                best = d;
                objectId = o.GameObjectId;
            }
        }

        if (objectId == 0) return null;
        foreach (var o in MapModule.ObjectTable)
            if (o.GameObjectId == objectId) return o;
        return null;
    }

    /// <summary>Mitte und Größe des Symbols über dem Kopf aus der Namensplakette des Objekts.</summary>
    private static bool PlateIcon(nint address, out Vector2 center, out float size, out bool hasGameIcon)
    {
        center = default;
        size = 0;
        hasGameIcon = false;
        var ui = UIModule.Instance();
        var ui3d = ui == null ? null : ui->GetUI3DModule();
        var addon = (AddonNamePlate*)RaptureAtkUnitManager.Instance()->GetAddonByName("NamePlate");
        if (ui3d == null || addon == null || addon->NamePlateObjectArray == null) return false;
        var count = Math.Min(ui3d->NamePlateObjectInfoCount, ui3d->NamePlateObjectInfoPointers.Length);
        for (var i = 0; i < count; i++)
        {
            var info = ui3d->NamePlateObjectInfoPointers[i].Value;
            if (info == null || (nint)info->GameObject != address) continue;
            var idx = info->NamePlateIndex;
            if (idx < 0 || idx >= 50) return false;
            var plate = &addon->NamePlateObjectArray[idx];
            if (!plate->IsVisible) return false;
            var rootScale = addon->AtkUnitBase.Scale * (info->NamePlateScale > 0 ? info->NamePlateScale : 1f);
            if (Node(plate->MarkerIcon, rootScale, out center, out size))
            {
                hasGameIcon = true;
                return true;
            }

            if (Node(plate->NameIcon, rootScale, out center, out size)) return true;
            if (plate->NameText != null && plate->NameText->AtkResNode.IsVisible())
            {
                var n = &plate->NameText->AtkResNode;
                var w = plate->TextW * rootScale;
                size = 30f * rootScale;
                center = new Vector2(n->ScreenX + w / 2f, n->ScreenY - size * 0.6f);
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool Node(AtkImageNode* img, float rootScale, out Vector2 center, out float size)
    {
        center = default;
        size = 0;
        if (img == null) return false;
        var n = &img->AtkResNode;
        if (!n->IsVisible() || n->Width == 0) return false;
        var w = n->Width * n->ScaleX * rootScale;
        var h = n->Height * n->ScaleY * rootScale;
        center = new Vector2(n->ScreenX + w / 2f, n->ScreenY + h / 2f);
        size = MathF.Max(w, h);
        return true;
    }
}
