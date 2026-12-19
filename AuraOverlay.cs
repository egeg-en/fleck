using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Fleck;

/// <summary>
/// AuraOverlay'i kendi ayrı STA UI thread'inde çalıştırır.
/// Böylece tam ekran aura + kar çizimi ana Form1'in 144Hz dönüş FPS'ini milisaniye bile etkilemez.
/// </summary>
internal sealed class AuraOverlayHost : IDisposable
{
    private Thread? uiThread;
    private AuraOverlay? overlay;
    private readonly ManualResetEventSlim ready = new(false);
    private bool disposed;
    private volatile float sharedBlend;

    public void SetColorBlend(float blend)
    {
        sharedBlend = blend;
        var ov = overlay;
        if (ov != null) ov.SetColorBlend(blend);
    }

    public void SetRecordingActive(bool active, Rectangle screenBounds, int refreshHz)
    {
        if (disposed) return;
        if (active && uiThread == null) StartThread();
        if (overlay == null) return;

        ready.Wait(1000);
        if (overlay != null && overlay.IsHandleCreated && !overlay.IsDisposed)
        {
            try { overlay.BeginInvoke(new Action(() => overlay.SetRecordingActive(active, screenBounds, refreshHz))); }
            catch { }
        }
    }

    private void StartThread()
    {
        uiThread = new Thread(() =>
        {
            overlay = new AuraOverlay();
            overlay.SetColorBlend(sharedBlend);
            var _ = overlay.Handle; // handle'ı hazırla
            ready.Set();
            Application.Run(overlay);
        })
        {
            IsBackground = true,
            Name = "FleckAuraThread"
        };
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        ready.Wait(1500);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (overlay != null && overlay.IsHandleCreated && !overlay.IsDisposed)
        {
            try { overlay.BeginInvoke(new Action(() => { overlay.Close(); Application.ExitThread(); })); }
            catch { }
        }
        ready.Dispose();
    }
}

/// <summary>
/// Kayıt açıkken aktif ekranın en dış kenarlarında kibar, yumuşak mavi ↔ yeşil parıltı ve seyrek minimal kar yağışı.
/// %100 click-through, odak çalmaz, Alt+Tab'da görünmez, ayrı thread'de akıcı çalışır.
/// </summary>
internal sealed class AuraOverlay : Form
{
    private const int FlakeCount = 22;

    private struct SnowFlake
    {
        public float X, Y, Vy, Phase, DriftAmp, DriftFreq, BaseAlpha;
        public int SpriteIdx;
        public int PrevX, PrevY, PrevSize;
    }

    private struct FlakeSprite
    {
        public int Size;
        public byte[] Alpha;
    }

    private readonly SnowFlake[] flakes = new SnowFlake[FlakeCount];
    private readonly FlakeSprite[] sprites;
    private readonly Random rnd = new();

    private IntPtr screenDc;
    private IntPtr memDc;
    private IntPtr hDib;
    private IntPtr oldObj;
    private IntPtr dibBits;
    private int bufW, bufH;

    private byte[] auraMap = Array.Empty<byte>();
    private int borderX, borderY;

    private float fade;
    private float targetFade;
    private volatile float colorBlend; // 0 = Fleck buz mavisi, 1 = Fleck nane yeşili (Form1 recBlend ile tam senkron)
    private double elapsed;
    private double lastTickSec;
    private readonly Stopwatch watch = new();

    // Monitör Hz'ine göre uyarlanan VSync bölücüsü (60Hz -> 60 FPS, 144Hz -> 72 FPS, 240Hz -> 60 FPS)
    private readonly ManualResetEventSlim wake = new(false);
    private readonly Thread pacerThread;
    private volatile bool closing;
    private volatile int vsyncDivisor = 1;
    private int framePending;

    public AuraOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;

        sprites = new[]
        {
            BuildFlakeSprite(5),
            BuildFlakeSprite(7),
            BuildFlakeSprite(10)
        };

        pacerThread = new Thread(PacerLoop) { IsBackground = true, Name = "FleckAuraVSync" };
        pacerThread.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    private void PacerLoop()
    {
        int counter = 0;
        while (!closing)
        {
            wake.Wait();
            if (closing) break;

            if (Native.DwmFlush() != 0) Thread.Sleep(16);
            if (closing || !wake.IsSet) continue;

            int div = vsyncDivisor;
            counter++;
            if (counter < div) continue;
            counter = 0;

            if (Interlocked.Exchange(ref framePending, 1) == 0)
            {
                try { BeginInvoke(new Action(StepFrame)); }
                catch { Interlocked.Exchange(ref framePending, 0); }
            }
        }
    }

    public void SetColorBlend(float blend)
    {
        colorBlend = MathCompat.Clamp(blend, 0f, 1f);
    }

    public void SetRecordingActive(bool active, Rectangle screenBounds, int refreshHz)
    {
        // Her monitörde tam VSync katı olarak 60..100 FPS arası akıcı hız: 60->1, 75->1, 120->2, 144->2, 180->3, 240->4
        vsyncDivisor = Math.Max(1, refreshHz / 60);
        targetFade = active ? 1f : 0f;
        if (active)
        {
            if (Bounds != screenBounds || hDib == IntPtr.Zero)
            {
                Bounds = screenBounds;
                EnsureSurface(screenBounds.Width, screenBounds.Height);
                InitFlakes();
            }
            if (!Visible) Show();
            if (!wake.IsSet)
            {
                watch.Restart();
                lastTickSec = 0;
                wake.Set();
            }
        }
    }

    private static FlakeSprite BuildFlakeSprite(int size)
    {
        var alpha = new byte[size * size];
        float c = (size - 1) / 2f;
        float rad = size / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / rad;
                float a = MathCompat.Clamp(1f - d, 0f, 1f);
                a = a * a * (3f - 2f * a);
                alpha[y * size + x] = (byte)Math.Round(a * 255f);
            }
        }
        return new FlakeSprite { Size = size, Alpha = alpha };
    }

    private void EnsureSurface(int w, int h)
    {
        FreeSurface();
        if (w <= 0 || h <= 0) return;

        bufW = w;
        bufH = h;
        screenDc = Native.GetDC(IntPtr.Zero);
        memDc = Native.CreateCompatibleDC(screenDc);

        var bmi = new Native.BITMAPINFO();
        bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>();
        bmi.bmiHeader.biWidth = w;
        bmi.bmiHeader.biHeight = -h;
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = 0;

        hDib = Native.CreateDIBSection(screenDc, ref bmi, 0, out dibBits, IntPtr.Zero, 0);
        oldObj = Native.SelectObject(memDc, hDib);

        auraMap = new byte[w * h];
        // Web sitesindeki gibi kibar, zarif ve uzun fade'li ekran kenarı genişliği
        borderX = MathCompat.Clamp((int)(w * 0.072f), 46, 136);
        borderY = MathCompat.Clamp((int)(h * 0.080f), 46, 128);

        for (int y = 0; y < h; y++)
        {
            float dy = y < borderY ? 1f - (float)y / borderY : (y >= h - borderY ? 1f - (float)(h - 1 - y) / borderY : 0f);
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                if (dy == 0f && x >= borderX && x < w - borderX)
                {
                    x = w - borderX - 1;
                    continue;
                }
                float dx = x < borderX ? 1f - (float)x / borderX : (x >= w - borderX ? 1f - (float)(w - 1 - x) / borderX : 0f);
                float edge = 1f - (1f - dx) * (1f - dy);
                // İpeksi uzun sönümleme -> hiç sert sınır olmadan kenardan erir
                float soft = edge * edge * edge * (2.2f - 1.2f * edge);
                auraMap[row + x] = (byte)MathCompat.Clamp((int)Math.Round(soft * 255f), 0, 255);
            }
        }
    }

    private void InitFlakes()
    {
        for (int i = 0; i < FlakeCount; i++)
        {
            flakes[i] = SpawnFlake(randomY: true);
            flakes[i].PrevSize = 0;
        }
    }

    private SnowFlake SpawnFlake(bool randomY)
    {
        int sIdx = rnd.NextDouble() < 0.50 ? 0 : (rnd.NextDouble() < 0.80 ? 1 : 2);
        return new SnowFlake
        {
            X = (float)(rnd.NextDouble() * bufW),
            Y = randomY ? (float)(rnd.NextDouble() * bufH) : -12f,
            Vy = 15f + (float)rnd.NextDouble() * 20f + sIdx * 5f,
            Phase = (float)(rnd.NextDouble() * Math.PI * 2),
            DriftAmp = 8f + (float)rnd.NextDouble() * 14f,
            DriftFreq = 0.35f + (float)rnd.NextDouble() * 0.45f,
            BaseAlpha = 0.13f + (float)rnd.NextDouble() * 0.18f,
            SpriteIdx = sIdx
        };
    }

    private unsafe void StepFrame()
    {
        try
        {
            if (!IsHandleCreated || IsDisposed || dibBits == IntPtr.Zero) return;

            double now = watch.Elapsed.TotalSeconds;
            float dt = (float)MathCompat.Clamp(now - lastTickSec, 0.002, 0.08);
            lastTickSec = now;
            elapsed += dt;

            float fadeRate = targetFade > fade ? 1.25f : 1.55f;
            if (Math.Abs(targetFade - fade) <= fadeRate * dt) fade = targetFade;
            else fade += Math.Sign(targetFade - fade) * fadeRate * dt;

            if (fade <= 0.001f && targetFade == 0f)
            {
                wake.Reset();
                watch.Stop();
                Hide();
                return;
            }

            // Web sitesiyle birebir uyumlu, çok daha kibar opaklık (~%13-%16) ve mavi <-> yeşil yumuşak dalga
            float t = colorBlend;
            int auraR = (int)Math.Round(96f + (72f - 96f) * t);
            int auraG = (int)Math.Round(178f + (212f - 178f) * t);
            int auraB = (int)Math.Round(228f + (134f - 228f) * t);

            int flakeR = (int)Math.Round(216f + (220f - 216f) * t);
            int flakeG = (int)Math.Round(240f + (255f - 240f) * t);
            int flakeB = (int)Math.Round(255f + (238f - 255f) * t);

            float maxAuraAlpha = (35f + 7f * MathF.Sin((float)elapsed * 1.6f)) * fade;
            int auraScale256 = (int)Math.Round((maxAuraAlpha / 255f) * 256f);

            uint* p = (uint*)dibBits;
            fixed (byte* am = auraMap)
            {
                for (int i = 0; i < FlakeCount; i++)
                {
                    int sz = flakes[i].PrevSize;
                    if (sz <= 0) continue;
                    int x0 = Math.Max(0, flakes[i].PrevX);
                    int y0 = Math.Max(0, flakes[i].PrevY);
                    int x1 = Math.Min(bufW, flakes[i].PrevX + sz);
                    int y1 = Math.Min(bufH, flakes[i].PrevY + sz);
                    for (int y = y0; y < y1; y++)
                    {
                        int row = y * bufW;
                        for (int x = x0; x < x1; x++)
                            p[row + x] = 0u;
                    }
                }

                DrawAuraBand(p, am, 0, 0, bufW, borderY, auraScale256, auraR, auraG, auraB);
                DrawAuraBand(p, am, 0, bufH - borderY, bufW, bufH, auraScale256, auraR, auraG, auraB);
                DrawAuraBand(p, am, 0, borderY, borderX, bufH - borderY, auraScale256, auraR, auraG, auraB);
                DrawAuraBand(p, am, bufW - borderX, borderY, bufW, bufH - borderY, auraScale256, auraR, auraG, auraB);

                for (int i = 0; i < FlakeCount; i++)
                {
                    ref var f = ref flakes[i];
                    f.Y += f.Vy * dt;
                    float drawX = f.X + MathF.Sin((float)elapsed * f.DriftFreq + f.Phase) * f.DriftAmp;

                    if (f.Y > bufH + 12f)
                    {
                        f = SpawnFlake(randomY: false);
                        drawX = f.X;
                    }

                    float vFade = 1f;
                    if (f.Y < 80f) vFade = MathCompat.Clamp(f.Y / 80f, 0f, 1f);
                    else if (f.Y > bufH - 120f) vFade = MathCompat.Clamp((bufH - f.Y) / 120f, 0f, 1f);

                    float flakeAlpha = f.BaseAlpha * vFade * fade;
                    var sp = sprites[f.SpriteIdx];
                    int ix = (int)Math.Round(drawX - sp.Size / 2f);
                    int iy = (int)Math.Round(f.Y - sp.Size / 2f);
                    f.PrevX = ix;
                    f.PrevY = iy;
                    f.PrevSize = sp.Size;

                    if (flakeAlpha < 0.01f) continue;

                    int x0 = Math.Max(0, ix), y0 = Math.Max(0, iy);
                    int x1 = Math.Min(bufW, ix + sp.Size), y1 = Math.Min(bufH, iy + sp.Size);
                    int fa256 = (int)Math.Round(flakeAlpha * 256f);

                    for (int y = y0; y < y1; y++)
                    {
                        int row = y * bufW;
                        int sy = (y - iy) * sp.Size;
                        for (int x = x0; x < x1; x++)
                        {
                            int sa = (sp.Alpha[sy + (x - ix)] * fa256) >> 8;
                            if (sa == 0) continue;

                            int fr = (flakeR * sa) / 255;
                            int fg = (flakeG * sa) / 255;
                            int fb = (flakeB * sa) / 255;

                            uint dst = p[row + x];
                            if (dst == 0u)
                            {
                                p[row + x] = ((uint)sa << 24) | ((uint)fr << 16) | ((uint)fg << 8) | (uint)fb;
                            }
                            else
                            {
                                int inv = 255 - sa;
                                int da = (int)((dst >> 24) & 0xFF);
                                int dr = (int)((dst >> 16) & 0xFF);
                                int dg = (int)((dst >> 8) & 0xFF);
                                int db = (int)(dst & 0xFF);

                                int oa = Math.Min(255, sa + (da * inv) / 255);
                                int or = Math.Min(oa, fr + (dr * inv) / 255);
                                int og = Math.Min(oa, fg + (dg * inv) / 255);
                                int ob = Math.Min(oa, fb + (db * inv) / 255);
                                p[row + x] = ((uint)oa << 24) | ((uint)or << 16) | ((uint)og << 8) | (uint)ob;
                            }
                        }
                    }
                }
            }

            Native.PushLayeredDC(Handle, screenDc, memDc, bufW, bufH);
        }
        finally
        {
            Interlocked.Exchange(ref framePending, 0);
        }
    }

    private unsafe void DrawAuraBand(uint* p, byte* am, int x0, int y0, int x1, int y1, int scale256, int cr, int cg, int cb)
    {
        for (int y = y0; y < y1; y++)
        {
            int row = y * bufW;
            for (int x = x0; x < x1; x++)
            {
                int a = (am[row + x] * scale256) >> 8;
                if (a == 0) { p[row + x] = 0u; continue; }
                uint r = (uint)((cr * a) / 255);
                uint g = (uint)((cg * a) / 255);
                uint b = (uint)((cb * a) / 255);
                p[row + x] = ((uint)a << 24) | (r << 16) | (g << 8) | b;
            }
        }
    }

    private void FreeSurface()
    {
        if (hDib != IntPtr.Zero)
        {
            Native.SelectObject(memDc, oldObj);
            Native.DeleteObject(hDib);
            hDib = IntPtr.Zero;
        }
        if (memDc != IntPtr.Zero) { Native.DeleteDC(memDc); memDc = IntPtr.Zero; }
        if (screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, screenDc); screenDc = IntPtr.Zero; }
        dibBits = IntPtr.Zero;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        closing = true;
        wake.Set();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        closing = true;
        wake.Set();
        pacerThread.Join(50);
        if (disposing) wake.Dispose();
        FreeSurface();
        base.Dispose(disposing);
    }
}
