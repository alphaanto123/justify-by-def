using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace Mapify.Map;

/// <summary>
/// Näherungsweg auf dem Kartenbild für Gebiete, in denen der Spieler nicht steht (vnavmesh kennt nur das aktuelle Gebiet).
/// A* über ein Raster der Kartentextur (4 px je Zelle). Helle, begehbar
/// gezeichnete Flächen sind billig, dunkle Linien (Mauern, Klippen), Wasser und Schrift teuer, durchsichtige Bereiche gesperrt.
/// Rechnet im Hintergrund, Ergebnis je (Karte, Start, Ziel) gecacht. Findet sich nichts, liefert es eine leere Liste.
/// </summary>
public static class MapPathfinder
{
    private const int Cell = 4;

    private sealed class Grid
    {
        public int W, H;
        public float[] Cost = Array.Empty<float>();
    }

    private static readonly Dictionary<uint, Grid?> Grids = new();
    private static readonly Dictionary<(uint, int, int, int, int), List<Vector2>> Results = new();
    private static readonly HashSet<(uint, int, int, int, int)> Pending = new();

    /// <summary>Weg in Texturkoordinaten (0…TextureSize), null = wird noch berechnet, leer = kein Weg.</summary>
    public static List<Vector2>? Get(MapContext map, Vector2 fromTex, Vector2 toTex)
    {
        var q = MapContext.TextureSize / 128f; // Start/Ziel auf grobes Raster runden, damit kleine Änderungen den Cache treffen
        var key = (map.MapId, (int)(fromTex.X / q), (int)(fromTex.Y / q), (int)(toTex.X / q), (int)(toTex.Y / q));
        lock (Results)
        {
            if (Results.TryGetValue(key, out var r)) return r;
            if (!Pending.Add(key)) return null;
        }

        var path = map.TexturePath;
        var mapId = map.MapId;
        Task.Run(() =>
        {
            List<Vector2> result;
            try
            {
                result = Solve(mapId, path, fromTex, toTex);
            }
            catch (Exception ex)
            {
                MapModule.Log.Debug(ex, $"[Simplify] Wegweisung: Kartenweg für {mapId} fehlgeschlagen");
                result = new List<Vector2>();
            }

            lock (Results)
            {
                Results[key] = result;
                Pending.Remove(key);
            }
        });
        return null;
    }

    private static Grid? GetGrid(uint mapId, string texPath)
    {
        lock (Grids)
            if (Grids.TryGetValue(mapId, out var g)) return g;
        var grid = BuildGrid(texPath);
        lock (Grids) Grids[mapId] = grid;
        return grid;
    }

    private static Grid? BuildGrid(string texPath)
    {
        var tex = MapModule.DataManager.GetFile<Lumina.Data.Files.TexFile>(texPath);
        if (tex == null) return null;
        int w = tex.Header.Width, h = tex.Header.Height;
        var px = tex.ImageData; // B8G8R8A8
        if (px.Length < w * h * 4) return null;
        int gw = w / Cell, gh = h / Cell;
        var lum = new float[gw * gh];
        var blue = new float[gw * gh];
        var alpha = new float[gw * gh];
        var hist = new int[256];
        for (var gy = 0; gy < gh; gy++)
        for (var gx = 0; gx < gw; gx++)
        {
            float l = 0, b = 0, a = 0, minL = 255;
            for (var y = 0; y < Cell; y++)
            for (var x = 0; x < Cell; x++)
            {
                var i = ((gy * Cell + y) * w + gx * Cell + x) * 4;
                var lv = (px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8;
                l += lv;
                if (lv < minL) minL = lv;
                b += px[i] - (px[i + 2] + px[i + 1]) / 2f;
                a += px[i + 3];
            }

            var n = Cell * Cell;
            var c = gy * gw + gx;
            // Mittel und Minimum mischen: dünne dunkle Mauerlinien sollen auch in einer Zelle mit viel Boden zählen
            lum[c] = (l / n) * 0.5f + minL * 0.5f;
            blue[c] = b / n;
            alpha[c] = a / n;
            if (alpha[c] > 128) hist[Math.Clamp((int)lum[c], 0, 255)]++;
        }

        // Bezugshelligkeit = 85 %-Perzentil der sichtbaren Zellen (heller Boden)
        var total = 0;
        foreach (var v in hist) total += v;
        if (total == 0) return null;
        var target = total * 0.85f;
        var acc = 0;
        var lref = 200f;
        for (var i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= target)
            {
                lref = i;
                break;
            }
        }

        var grid = new Grid { W = gw, H = gh, Cost = new float[gw * gh] };
        for (var c = 0; c < gw * gh; c++)
        {
            if (alpha[c] < 100)
            {
                grid.Cost[c] = float.PositiveInfinity;
                continue;
            }

            var dark = Math.Clamp((lref - lum[c]) / MathF.Max(30f, lref * 0.35f), 0f, 1f);
            var cost = 1f + 80f * dark * dark * dark;
            if (blue[c] > 18f) cost += 40f; // Wasser
            grid.Cost[c] = cost;
        }

        return grid;
    }

    private static List<Vector2> Solve(uint mapId, string texPath, Vector2 fromTex, Vector2 toTex)
    {
        var grid = GetGrid(mapId, texPath);
        if (grid == null) return new List<Vector2>();
        var scale = grid.W / MapContext.TextureSize; // Zellen je Textureinheit
        var start = Snap(grid, fromTex * scale);
        var goal = Snap(grid, toTex * scale);
        if (start < 0 || goal < 0) return new List<Vector2>();

        int w = grid.W, h = grid.H;
        var g = new float[w * h];
        Array.Fill(g, float.PositiveInfinity);
        var from = new int[w * h];
        var open = new PriorityQueue<int, float>();
        g[start] = 0;
        open.Enqueue(start, 0);
        int gx0 = goal % w, gy0 = goal / w;
        var steps = 0;
        while (open.TryDequeue(out var cur, out var f))
        {
            if (cur == goal) break;
            if (++steps > 600_000) return new List<Vector2>();
            int cx = cur % w, cy = cur / w;
            var gc = g[cur];
            // veraltete Einträge überspringen
            if (f > gc + Heuristic(cx, cy, gx0, gy0) + 0.01f) continue;
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int nx = cx + dx, ny = cy + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                var nc = ny * w + nx;
                var c = grid.Cost[nc];
                if (float.IsInfinity(c)) continue;
                var step = (dx != 0 && dy != 0 ? 1.4142f : 1f) * (c + grid.Cost[cur]) * 0.5f;
                var ng = gc + step;
                if (ng >= g[nc]) continue;
                g[nc] = ng;
                from[nc] = cur;
                open.Enqueue(nc, ng + Heuristic(nx, ny, gx0, gy0));
            }
        }

        if (float.IsInfinity(g[goal])) return new List<Vector2>();
        var cells = new List<int>();
        for (var c = goal; c != start; c = from[c]) cells.Add(c);
        cells.Add(start);
        cells.Reverse();

        // Ausdünnen (jede 3. Zelle) und in Texturkoordinaten umrechnen, danach zweimal glätten (Chaikin)
        var pts = new List<Vector2> { fromTex };
        for (var i = 3; i < cells.Count - 1; i += 3)
            pts.Add(new Vector2(cells[i] % w + 0.5f, cells[i] / w + 0.5f) / scale);
        pts.Add(toTex);
        for (var pass = 0; pass < 2; pass++) pts = Chaikin(pts);
        return pts;
    }

    private static float Heuristic(int x, int y, int gx, int gy)
    {
        float dx = Math.Abs(x - gx), dy = Math.Abs(y - gy);
        return MathF.Max(dx, dy) + 0.4142f * MathF.Min(dx, dy);
    }

    /// <summary>Nächste begehbare Zelle (Übergänge liegen oft am Rand außerhalb der Fläche).</summary>
    private static int Snap(Grid grid, Vector2 cell)
    {
        int cx = Math.Clamp((int)cell.X, 0, grid.W - 1), cy = Math.Clamp((int)cell.Y, 0, grid.H - 1);
        var best = -1;
        var bestScore = float.MaxValue;
        for (var r = 0; r <= 24 && best < 0; r++)
        for (var dy = -r; dy <= r; dy++)
        for (var dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x = cx + dx, y = cy + dy;
            if (x < 0 || y < 0 || x >= grid.W || y >= grid.H) continue;
            var c = grid.Cost[y * grid.W + x];
            if (float.IsInfinity(c) || c > 20f) continue;
            var score = dx * dx + dy * dy;
            if (score < bestScore)
            {
                bestScore = score;
                best = y * grid.W + x;
            }
        }

        return best;
    }

    private static List<Vector2> Chaikin(List<Vector2> p)
    {
        if (p.Count < 3) return p;
        var r = new List<Vector2>(p.Count * 2) { p[0] };
        for (var i = 0; i + 1 < p.Count; i++)
        {
            r.Add(Vector2.Lerp(p[i], p[i + 1], 0.25f));
            r.Add(Vector2.Lerp(p[i], p[i + 1], 0.75f));
        }

        r.Add(p[^1]);
        return r;
    }
}
