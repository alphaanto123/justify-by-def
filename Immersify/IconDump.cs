using System;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;

namespace Immersify;

/// <summary>
/// Entwicklerwerkzeug: schreibt Spiel-Icons eines ID-Bereichs als Kontaktbögen (je 1000 IDs, 40×25 Felder à 32 px, BGRA roh)
/// nach logs\icons, damit passende Icons für die Namensschilder ausgesucht werden können. Befehl: /immersify icondump [von] [bis]
/// </summary>
internal static class IconDump
{
    private const int Cell = 32, Cols = 40, Rows = 25, PerSheet = Cols * Rows;
    public static bool Running { get; private set; }

    public static void Start(int from, int to)
    {
        if (Running) { Plugin.Chat.Print("[Immersify] Icon-Ausgabe läuft schon."); return; }
        Running = true;
        Task.Run(async () =>
        {
            var found = 0;
            try
            {
                var dir = Path.Combine(DiagLog.LogDir(), "icons");
                Directory.CreateDirectory(dir);
                for (var start = from - from % PerSheet; start < to; start += PerSheet)
                {
                    var sheet = new byte[Cols * Cell * Rows * Cell * 4];
                    var any = false;
                    for (var i = 0; i < PerSheet; i++)
                    {
                        var id = start + i;
                        if (id < from || id >= to) continue;
                        var lookup = new GameIconLookup((uint)id);
                        if (!Plugin.TextureProvider.TryGetIconPath(lookup, out _)) continue;
                        try
                        {
                            using var wrap = await Plugin.TextureProvider.GetFromGameIcon(lookup).RentAsync();
                            var (spec, data) = await Plugin.TextureReadback.GetRawImageAsync(wrap,
                                new TextureModificationArgs { DxgiFormat = 87, NewWidth = Cell, NewHeight = Cell }, true);
                            if (spec.Width != Cell || spec.Height != Cell) continue;
                            int cx = i % Cols * Cell, cy = i / Cols * Cell;
                            for (var y = 0; y < Cell; y++)
                                Buffer.BlockCopy(data, y * spec.Pitch, sheet, ((cy + y) * Cols * Cell + cx) * 4, Cell * 4);
                            any = true;
                            found++;
                        }
                        catch (Exception e)
                        {
                            Plugin.Log.Debug($"[Immersify] Icon {id}: {e.Message}");
                        }
                    }
                    if (any) await File.WriteAllBytesAsync(Path.Combine(dir, $"sheet_{start:000000}.bgra"), sheet);
                }
                Plugin.Chat.Print($"[Immersify] Icon-Ausgabe fertig: {found} Icons in {dir}");
            }
            catch (Exception e)
            {
                Plugin.Chat.PrintError($"[Immersify] Icon-Ausgabe fehlgeschlagen: {e.Message}");
            }
            finally
            {
                Running = false;
            }
        });
    }
}
