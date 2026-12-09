using System.Collections.Generic;
using System.Numerics;
using Lumina.Excel.Sheets;

namespace Mapify.Map;

/// <summary>
/// Ein statischer Marker aus dem MapMarker-Sheet (Ätheryten, Händler, Ortsnamen ...).
/// Position ist bereits in Kartentextur-Koordinaten (0..2048).
/// </summary>
public readonly record struct StaticMarker(Vector2 TexPos, uint IconId, string Label, bool IsLabelOnly, uint LinkMapId,
                                           Vector4? Region = null, byte Orientation = 0);

/// <summary>
/// Kapselt eine Karte aus dem Map-Sheet: Textur-Pfade, Umrechnung Welt ↔ Textur ↔ Ingame-Koordinaten
/// und die statischen Marker. Alle Kartentexturen sind logisch 2048×2048 Pixel groß.
/// </summary>
public sealed class MapContext
{
    public const float TextureSize = 2048f;

    public uint MapId { get; }
    public uint TerritoryId { get; }
    public string Name { get; }
    /// <summary>PlaceName der Region (z. B. „Dunkelwald“), für die Suche nach der übergeordneten Karte.</summary>
    public uint RegionPlaceNameId { get; }
    public uint PlaceNameId { get; }
    public string TexturePath { get; }
    public string? BackgroundPath { get; }
    public float Scale { get; }
    public Vector2 Offset { get; }
    public IReadOnlyList<StaticMarker> Markers { get; }

    /// <summary>
    /// Bereich der Kartentextur, der tatsächlich Inhalt hat (nicht transparent), in Texturkoordinaten.
    /// Manche Karten (z. B. die Weltkarte) haben oben/unten leere Ränder. Bis zur Berechnung: ganze Textur.
    /// </summary>
    public (Vector2 Min, Vector2 Max) ContentBounds { get; private set; } = (Vector2.Zero, new Vector2(TextureSize));

    private MapContext(Lumina.Excel.Sheets.Map map)
    {
        MapId = map.RowId;
        TerritoryId = map.TerritoryType.RowId;
        Scale = map.SizeFactor / 100f;
        RegionPlaceNameId = map.PlaceNameRegion.RowId;
        PlaceNameId = map.PlaceName.RowId;
        Offset = new Vector2(map.OffsetX, map.OffsetY);

        var placeName = map.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty;
        var subName = map.PlaceNameSub.ValueNullable?.Name.ToString() ?? string.Empty;
        Name = string.IsNullOrEmpty(subName) ? placeName : $"{placeName} – {subName}";

        // Beispiel: Id "s1f1/00" → ui/map/s1f1/00/s1f100_m.tex
        var id = map.Id.ToString();
        var flat = id.Replace("/", string.Empty);
        TexturePath = $"ui/map/{id}/{flat}_m.tex";
        var bg = $"ui/map/{id}/{flat}m_m.tex";
        BackgroundPath = MapModule.DataManager.FileExists(bg) ? bg : null;

        Markers = LoadMarkers(map.MapMarkerRange);
        System.Threading.Tasks.Task.Run(ComputeContentBounds);
    }

    private void ComputeContentBounds()
    {
        try
        {
            var tex = MapModule.DataManager.GetFile<Lumina.Data.Files.TexFile>(TexturePath);
            if (tex == null) return;
            int w = tex.Header.Width, h = tex.Header.Height;
            var bgra = tex.ImageData;
            if (bgra.Length < w * h * 4) return;

            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (var y = 0; y < h; y++)
            {
                var row = y * w * 4;
                for (var x = 0; x < w; x++)
                {
                    // Leer = durchsichtig oder (fast) schwarz (die Weltkarte hat unten einen schwarzen Bereich)
                    var i = row + x * 4;
                    if (bgra[i + 3] < 16) continue;
                    if (bgra[i] < 12 && bgra[i + 1] < 12 && bgra[i + 2] < 12) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < minX || maxY < minY) return;
            var f = TextureSize / w;
            var g = TextureSize / h;
            ContentBounds = (new Vector2(minX * f, minY * g), new Vector2((maxX + 1) * f, (maxY + 1) * g));
            MapModule.Log.Information($"[Mapify] Inhaltsbereich {Name} ({MapId}): {ContentBounds.Min} – {ContentBounds.Max} (Textur {w}×{h})");
        }
        catch (System.Exception ex)
        {
            MapModule.Log.Debug(ex, $"[Mapify] Inhaltsbereich von {TexturePath} nicht ermittelbar");
        }
    }

    public static MapContext? Create(uint mapId)
    {
        if (mapId == 0)
            return null;
        if (!MapModule.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().TryGetRow(mapId, out var row))
            return null;
        return new MapContext(row);
    }

    /// <summary>Welt-Position (X/Z) → Kartentextur-Pixel.</summary>
    public Vector2 WorldToTexture(Vector3 world)
        => new Vector2(world.X + Offset.X, world.Z + Offset.Y) * Scale + new Vector2(TextureSize / 2f);

    /// <summary>Kartentextur-Pixel → Welt-Position (Y = 0).</summary>
    public Vector3 TextureToWorld(Vector2 tex)
    {
        var v = (tex - new Vector2(TextureSize / 2f)) / Scale - Offset;
        return new Vector3(v.X, 0, v.Y);
    }

    /// <summary>Kartentextur-Pixel → Ingame-Koordinaten, wie sie das Spiel anzeigt (z. B. X: 11.2 Y: 14.8).</summary>
    public Vector2 TextureToMapCoords(Vector2 tex)
        => new Vector2(41f / Scale * (tex.X / TextureSize) + 1f, 41f / Scale * (tex.Y / TextureSize) + 1f);

    /// <summary>
    /// Klickbereich eines Markers (MapMarkerRegion), wie ihn die Weltkarte für Regionen nutzt.
    /// Die Spalten sind in Lumina noch unbenannt; wir lesen sie als X, Y, Breite, Höhe und
    /// übernehmen den Bereich nur, wenn er plausibel ist (absolut oder relativ zum Marker).
    /// </summary>
    private static Vector4? ReadRegion(MapMarker m)
    {
        if (m.MapMarkerRegion.RowId == 0 || m.MapMarkerRegion.ValueNullable is not { } r) return null;
        float x = r.X, y = r.Unknown4, w = r.Unknown5, h = r.Unknown6;
        if (w < 8 || h < 8 || w > TextureSize || h > TextureSize) return null;

        var pos = new Vector2(m.X, m.Y);
        bool Inside(float rx, float ry) => pos.X >= rx - 16 && pos.X <= rx + w + 16 && pos.Y >= ry - 16 && pos.Y <= ry + h + 16;
        if (Inside(x, y)) return new Vector4(x, y, w, h);
        if (Inside(pos.X + x, pos.Y + y)) return new Vector4(pos.X + x, pos.Y + y, w, h);
        return null;
    }

    public static List<StaticMarker> LoadMarkers(uint range)
    {
        var list = new List<StaticMarker>();
        if (range == 0)
            return list;

        var sheet = MapModule.DataManager.GetSubrowExcelSheet<MapMarker>();
        if (!sheet.TryGetRow(range, out var subrows))
            return list;

        var mapSheet = MapModule.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
        // Gebiet (TerritoryType) -> Position des ersten Markers, der darauf verweist
        var linkedTerritories = new Dictionary<uint, Vector2>();
        foreach (var m in subrows)
        {
            var label = m.PlaceNameSubtext.ValueNullable?.Name.ToString() ?? string.Empty;
            if (m.Icon == 0 && string.IsNullOrEmpty(label))
                continue;
            // DataType 1/2: Marker verweist auf eine andere Karte (Gebiet auf Regions-/Weltkarte)
            var link = m.DataType is 1 or 2 ? m.DataKey.RowId : 0u;
            if (link != 0 && mapSheet.TryGetRow(link, out var linked) && linked.TerritoryType.RowId != 0)
            {
                // Wohngebiete haben für die Erweiterung („Unterbezirk“) eine eigene Karte desselben Gebiets,
                // deren Fläche als versetzte Kopie eingetragen ist. Die Original-Karte zeigt nur die erste.
                // Teilstücke an derselben Position (z. B. Limsa, Ul'dah) bleiben erhalten.
                var pos = new Vector2(m.X, m.Y);
                if (linkedTerritories.TryGetValue(linked.TerritoryType.RowId, out var first))
                {
                    if (first != pos)
                        continue;
                }
                else
                {
                    linkedTerritories[linked.TerritoryType.RowId] = pos;
                }
            }
            list.Add(new StaticMarker(new Vector2(m.X, m.Y), m.Icon, label, m.Icon == 0, link, ReadRegion(m), m.SubtextOrientation));
        }

        return list;
    }
}
