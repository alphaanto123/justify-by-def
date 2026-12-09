using System;
using System.Numerics;

namespace Simplify.Hud.Character;

/// <summary>
/// Stellt das Modell der 3D-Ansicht frei (Hintergrund wie das Simplify-Fenster). Das Spiel rendert die
/// CharaView mit deckendem, grauem Verlauf. Wir kopieren das Bild jedes Bild in eine CPU-lesbare Textur (Ring aus 2,
/// gelesen wird die des Vorbilds, damit nichts auf die GPU wartet), schätzen den Hintergrund je Zeile aus den Rändern,
/// füllen von den Rändern aus alle hintergrundähnlichen Pixel (Flutfüllung, damit graue Kleidung keine Löcher bekommt)
/// und schreiben das Ergebnis mit Alpha in eine eigene Textur, die ImGui zeichnet.
/// </summary>
public static unsafe class CharaCutout
{
    private static void* device;
    private static void* context;
    private static readonly nint[] Staging = new nint[2];
    private static readonly bool[] StagingFilled = new bool[2];
    private static void* output;
    private static void* outputView;
    private static int ring;
    private static uint width, height;
    private static Fmt format;
    private static bool failed;
    private static string failReason = "";
    private static byte[] rgba = Array.Empty<byte>();
    private static byte[] mask = Array.Empty<byte>();
    private static int[] queue = Array.Empty<int>();
    private static bool haveOutput;
    private static int lastFrame = -1;

    public static string Status => failed ? failReason : "";

    /// <summary>Freigestellte Ansicht der Textur liefern (SRV) oder null, wenn nicht möglich (dann Original zeichnen).</summary>
    public static nint Process(FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture* tex, float tolerance)
    {
        if (failed || tex == null || tex->D3D11Texture2D == null) return 0;
        // Mehrfach im selben Bild gezeichnet (Sammelfenster + Einzelfenster): Ergebnis wiederverwenden
        var frame = Dalamud.Bindings.ImGui.ImGui.GetFrameCount();
        if (frame == lastFrame) return haveOutput ? (nint)outputView : 0;
        lastFrame = frame;
        try
        {
            var src = tex->D3D11Texture2D;
            TexDesc sd;
            ((delegate* unmanaged[Stdcall]<void*, TexDesc*, void>)V(src, 10))(src, &sd);
            if (sd.SampleDesc.Count != 1) return Fail($"MSAA {sd.SampleDesc.Count}");
            var w = Math.Min(tex->ActualWidth, sd.Width);
            var h = Math.Min(tex->ActualHeight, sd.Height);
            if (w < 16 || h < 16) return 0;
            if (!Supported(sd.Format)) return Fail($"Format {sd.Format}");
            if (device == null)
            {
                void* dev;
                ((delegate* unmanaged[Stdcall]<void*, void**, void>)V(src, 3))(src, &dev);
                device = dev;
                void* ctx;
                ((delegate* unmanaged[Stdcall]<void*, void**, void>)V(device, 40))(device, &ctx);
                context = ctx;
            }

            if (w != width || h != height || sd.Format != format) Recreate(w, h, sd.Format);
            if (failed) return 0;

            // Aktuelles Bild in den Ring kopieren
            var box = new Box { left = 0, top = 0, front = 0, right = w, bottom = h, back = 1 };
            Copy((void*)Staging[ring], src, &box);
            StagingFilled[ring] = true;
            var read = ring ^ 1;
            ring = read;
            if (!StagingFilled[read]) return haveOutput ? (nint)outputView : 0;

            Mapped map;
            if (Map((void*)Staging[read], 1, &map) < 0)
                return haveOutput ? (nint)outputView : 0;
            try
            {
                Decode((byte*)map.pData, map.RowPitch, (int)w, (int)h, sd.Format);
            }
            finally
            {
                Unmap((void*)Staging[read]);
            }

            Key((int)w, (int)h, tolerance);

            Mapped om;
            if (Map(output, 4, &om) < 0) return Fail("Map Ausgabe");
            fixed (byte* p = rgba)
            {
                for (var y = 0; y < h; y++)
                    Buffer.MemoryCopy(p + y * w * 4, (byte*)om.pData + y * om.RowPitch, w * 4, w * 4);
            }

            Unmap(output);
            haveOutput = true;
            return (nint)outputView;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "[Simplify] 3D-Ansicht freistellen");
            return Fail(ex.Message);
        }
    }

    /// <summary>Größe der freigestellten Textur (= sichtbarer Teil der Spieltextur).</summary>
    public static Vector2 Size => new(width, height);

    private static bool Supported(Fmt f) => f is Fmt.R8G8B8A8_UNORM or Fmt.R8G8B8A8_UNORM_SRGB
        or Fmt.B8G8R8A8_UNORM or Fmt.B8G8R8A8_UNORM_SRGB or Fmt.B8G8R8X8_UNORM
        or Fmt.B8G8R8X8_UNORM_SRGB or Fmt.R10G10B10A2_UNORM or Fmt.R8G8B8A8_TYPELESS
        or Fmt.B8G8R8A8_TYPELESS;

    private static bool IsSrgb(Fmt f) => f is Fmt.R8G8B8A8_UNORM_SRGB or Fmt.B8G8R8A8_UNORM_SRGB
        or Fmt.B8G8R8X8_UNORM_SRGB;

    private static nint Fail(string why)
    {
        failed = true;
        failReason = why;
        Plugin.Log.Information($"[Simplify] 3D-Ansicht: Freistellen nicht möglich ({why}), zeige Originalbild.");
        Release();
        return 0;
    }

    private static void Recreate(uint w, uint h, Fmt f)
    {
        ReleaseTextures();
        width = w;
        height = h;
        format = f;
        var sd = new TexDesc
        {
            Width = w, Height = h, MipLevels = 1, ArraySize = 1, Format = f,
            SampleDesc = new SampleDesc { Count = 1, Quality = 0 },
            Usage = 3, BindFlags = 0, CPUAccessFlags = 0x20000u, MiscFlags = 0,
        };
        for (var i = 0; i < 2; i++)
        {
            void* t;
            if (CreateTex(&sd, &t) < 0)
            {
                Fail("Staging-Textur");
                return;
            }

            Staging[i] = (nint)t;
            StagingFilled[i] = false;
        }

        var od = new TexDesc
        {
            Width = w, Height = h, MipLevels = 1, ArraySize = 1,
            Format = IsSrgb(f) ? Fmt.R8G8B8A8_UNORM_SRGB : Fmt.R8G8B8A8_UNORM,
            SampleDesc = new SampleDesc { Count = 1, Quality = 0 },
            Usage = 2, BindFlags = 0x8u,
            CPUAccessFlags = 0x10000u, MiscFlags = 0,
        };
        void* o;
        if (CreateTex(&od, &o) < 0)
        {
            Fail("Ausgabe-Textur");
            return;
        }

        output = o;
        void* v;
        if (((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)V(device, 7))(device, output, null, &v) < 0)
        {
            Fail("Ausgabe-Ansicht");
            return;
        }

        outputView = v;
        var n = (int)(w * h);
        rgba = new byte[n * 4];
        mask = new byte[n];
        queue = new int[n];
        haveOutput = false;
        ring = 0;
    }

    /// <summary>Spielbild nach RGBA (8 Bit) wandeln.</summary>
    private static void Decode(byte* src, uint pitch, int w, int h, Fmt f)
    {
        var bgr = f is Fmt.B8G8R8A8_UNORM or Fmt.B8G8R8A8_UNORM_SRGB or Fmt.B8G8R8X8_UNORM
            or Fmt.B8G8R8X8_UNORM_SRGB or Fmt.B8G8R8A8_TYPELESS;
        var ten = f == Fmt.R10G10B10A2_UNORM;
        fixed (byte* dst0 = rgba)
        {
            for (var y = 0; y < h; y++)
            {
                var s = src + y * pitch;
                var d = dst0 + y * w * 4;
                if (ten)
                {
                    var s32 = (uint*)s;
                    for (var x = 0; x < w; x++)
                    {
                        var v = s32[x];
                        d[x * 4] = (byte)((v & 0x3FF) >> 2);
                        d[x * 4 + 1] = (byte)(((v >> 10) & 0x3FF) >> 2);
                        d[x * 4 + 2] = (byte)(((v >> 20) & 0x3FF) >> 2);
                        d[x * 4 + 3] = 255;
                    }
                }
                else if (bgr)
                {
                    for (var x = 0; x < w; x++)
                    {
                        d[x * 4] = s[x * 4 + 2];
                        d[x * 4 + 1] = s[x * 4 + 1];
                        d[x * 4 + 2] = s[x * 4];
                        d[x * 4 + 3] = 255;
                    }
                }
                else
                {
                    Buffer.MemoryCopy(s, d, w * 4, w * 4);
                    for (var x = 0; x < w; x++) d[x * 4 + 3] = 255;
                }
            }
        }
    }

    /// <summary>
    /// Hintergrund je Zeile aus beiden Rändern schätzen (linear dazwischen), hintergrundähnliche Pixel per Flutfüllung
    /// vom Rand aus markieren, dort Alpha nach Abstand zum Hintergrund setzen und Farbe vom Hintergrund befreien.
    /// </summary>
    private static void Key(int w, int h, float tolerance)
    {
        const int edge = 4;
        var t0 = Math.Max(1f, tolerance);
        var t1 = t0 + 26f;
        var bgL = new Vector3[h];
        var bgR = new Vector3[h];
        fixed (byte* pinned = rgba)
        {
            var px = pinned;
            Vector3 Avg(int y, int x0)
            {
                var sum = Vector3.Zero;
                for (var x = x0; x < x0 + edge; x++)
                {
                    var p = px + (y * w + x) * 4;
                    sum += new Vector3(p[0], p[1], p[2]);
                }

                return sum / edge;
            }

            var prevL = Avg(0, 1);
            var prevR = Avg(0, w - 1 - edge);
            for (var y = 0; y < h; y++)
            {
                var l = Avg(y, 1);
                var r = Avg(y, w - 1 - edge);
                // Ragt das Modell an einen Rand, den Wert der Zeile darüber bzw. der anderen Seite nehmen
                var lOk = MaxDiff(l, prevL) < t1;
                var rOk = MaxDiff(r, prevR) < t1;
                if (!lOk && rOk) l = r;
                else if (!rOk && lOk) r = l;
                else if (!lOk && !rOk)
                {
                    l = prevL;
                    r = prevR;
                }

                bgL[y] = l;
                bgR[y] = r;
                prevL = l;
                prevR = r;
            }

            // Flutfüllung von allen Randpixeln über hintergrundähnliche Pixel (Abstand < t1)
            Array.Clear(mask);
            var head = 0;
            var tail = 0;

            bool Similar(int i, int x, int y)
            {
                var p = px + i * 4;
                var bg = Vector3.Lerp(bgL[y], bgR[y], w <= 1 ? 0f : x / (float)(w - 1));
                return MaxDiff(new Vector3(p[0], p[1], p[2]), bg) < t1;
            }

            void Seed(int x, int y)
            {
                var i = y * w + x;
                if (mask[i] != 0 || !Similar(i, x, y)) return;
                mask[i] = 1;
                queue[tail++] = i;
            }

            for (var x = 0; x < w; x++)
            {
                Seed(x, 0);
                Seed(x, h - 1);
            }

            for (var y = 0; y < h; y++)
            {
                Seed(0, y);
                Seed(w - 1, y);
            }

            while (head < tail)
            {
                var i = queue[head++];
                var x = i % w;
                var y = i / w;
                if (x > 0) Seed(x - 1, y);
                if (x < w - 1) Seed(x + 1, y);
                if (y > 0) Seed(x, y - 1);
                if (y < h - 1) Seed(x, y + 1);
            }

            // Alpha setzen und Farbe vom Hintergrund befreien
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    if (mask[i] == 0) continue;
                    var p = px + i * 4;
                    var c = new Vector3(p[0], p[1], p[2]);
                    var bg = Vector3.Lerp(bgL[y], bgR[y], w <= 1 ? 0f : x / (float)(w - 1));
                    var a = Math.Clamp((MaxDiff(c, bg) - t0) / (t1 - t0), 0f, 1f);
                    if (a <= 0.004f)
                    {
                        p[3] = 0;
                        continue;
                    }

                    var f = Vector3.Clamp((c - bg * (1f - a)) / a, Vector3.Zero, new Vector3(255f));
                    p[0] = (byte)f.X;
                    p[1] = (byte)f.Y;
                    p[2] = (byte)f.Z;
                    p[3] = (byte)(a * 255f);
                }
            }
        }
    }

    private static float MaxDiff(Vector3 a, Vector3 b)
    {
        var d = Vector3.Abs(a - b);
        return MathF.Max(d.X, MathF.Max(d.Y, d.Z));
    }

    private static void ReleaseTextures()
    {
        for (var i = 0; i < 2; i++)
        {
            if (Staging[i] != 0) Rel((void*)Staging[i]);
            Staging[i] = 0;
            StagingFilled[i] = false;
        }

        if (outputView != null) Rel(outputView);
        outputView = null;
        if (output != null) Rel(output);
        output = null;
        haveOutput = false;
        width = height = 0;
    }

    /// <summary>Alles freigeben (Plugin-Ende oder Ansicht geschlossen).</summary>
    public static void Release()
    {
        ReleaseTextures();
        if (context != null) Rel(context);
        context = null;
        if (device != null) Rel(device);
        device = null;
    }

    /// <summary>Nach Optionswechsel erneut versuchen.</summary>
    public static void Reset()
    {
        failed = false;
        failReason = "";
    }

    // --- Minimaler D3D11-Zugriff über die COM-Vtable (keine zusätzliche Bibliothek nötig) ---
    private enum Fmt : uint
    {
        R10G10B10A2_UNORM = 24, R8G8B8A8_TYPELESS = 27, R8G8B8A8_UNORM = 28, R8G8B8A8_UNORM_SRGB = 29,
        B8G8R8A8_UNORM = 87, B8G8R8X8_UNORM = 88, B8G8R8A8_TYPELESS = 90, B8G8R8A8_UNORM_SRGB = 91, B8G8R8X8_UNORM_SRGB = 93,
    }

    private struct SampleDesc
    {
        public uint Count, Quality;
    }

    private struct TexDesc
    {
        public uint Width, Height, MipLevels, ArraySize;
        public Fmt Format;
        public SampleDesc SampleDesc;
        public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }

    private struct Box
    {
        public uint left, top, front, right, bottom, back;
    }

    private struct Mapped
    {
        public void* pData;
        public uint RowPitch, DepthPitch;
    }

    private static void* V(void* obj, int index) => (*(void***)obj)[index];
    private static void Rel(void* obj) => ((delegate* unmanaged[Stdcall]<void*, uint>)V(obj, 2))(obj);
    private static int CreateTex(TexDesc* d, void** t) => ((delegate* unmanaged[Stdcall]<void*, TexDesc*, void*, void**, int>)V(device, 5))(device, d, null, t);
    private static void Copy(void* dst, void* src, Box* box) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, uint, void*, uint, Box*, void>)V(context, 46))(context, dst, 0, 0, 0, 0, src, 0, box);
    private static int Map(void* res, uint mapType, Mapped* m) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, Mapped*, int>)V(context, 14))(context, res, 0, mapType, 0, m);
    private static void Unmap(void* res) => ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)V(context, 15))(context, res, 0);
}
