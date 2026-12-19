using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Fleck;

/// <summary>
/// Tek pencere (per-pixel alpha):
/// - 6 kristal dal kökünden bağımsız ama kesintisiz biçimde çok hafif salınır
/// - Her monitör yenileme hızına (60/75/120/144/165/240Hz) otomatik uyarlanan VSync döngüsü
/// - Boşta mavi, kayıtta mavi ↔ yeşil döner, durunca 60° katına oturur; yarım sn sonra düz dosya ikonu süzülerek düşer
/// - Kayıtta ayrı thread'de zümrüt yeşili ekran kenar aurası & seyrek minimal kar yağışı
/// </summary>
public partial class Form1 : Form
{
    private const string AppTitle = "Fleck - System Sound Recorder";

    // --- Kayıt ---
    private readonly object recordLock = new();
    private WasapiLoopbackCapture? capture;
    private WaveFileWriter? writer;
    private bool isRecording;
    private string lastFilePath = "";
    private bool hasFile;

    // --- Görsel & dönme fiziği ---
    private const double MaxSpinSpeed = 132.0;    // derece / saniye
    private const double AccelRate = 270.0;       // derece / saniye²
    private const double SnapStep = 60.0;         // 6 kollu kar tanesi simetrisi (60° katları)
    private const float ShadowSpriteMargin = 0.18f;
    private const int BlendSteps = 20;            // 21 ön-harmanlı mavi -> yeşil dilimli set

    // 6 kolun merkez açıları (+15° ön-döndürülmüş sprite uzayında -> GDI+ 0/90/180/270° eksen-hizalı titreme bug'ı tamamen yok!)
    private const float SpriteBakeAngle = 15f;
    private static readonly double[] ArmAnglesRad =
    {
        (-90 + SpriteBakeAngle) * Math.PI / 180.0,
        (-30 + SpriteBakeAngle) * Math.PI / 180.0,
        ( 30 + SpriteBakeAngle) * Math.PI / 180.0,
        ( 90 + SpriteBakeAngle) * Math.PI / 180.0,
        (150 + SpriteBakeAngle) * Math.PI / 180.0,
        (210 + SpriteBakeAngle) * Math.PI / 180.0
    };
    private const float CoreInnerRatio = 0.125f;  // C şeklinin göbek vadi yarıçapı 0.119 -> tam boyun hizası
    private const float CoreOuterRatio = 0.155f;
    private const float PivotRadiusRatio = 0.138f;

    private sealed class SliceSprite : IDisposable
    {
        public Bitmap Bmp = null!;
        public RectangleF LocalRect;              // [-DrawSize/2 .. +DrawSize/2] uzayında kırpılmış konum
        public void Dispose() => Bmp.Dispose();
    }

    private sealed class SlicedSnowflake : IDisposable
    {
        public SliceSprite Core = null!;
        public SliceSprite[] Arms = null!;       // 6 dal
        public void Dispose()
        {
            Core.Dispose();
            foreach (var a in Arms) a.Dispose();
        }
    }

    private readonly SlicedSnowflake[] blendedRigs;
    private readonly Bitmap shadowImg;
    private readonly SolidBrush hitBrush = new(Color.FromArgb(1, 0, 0, 0)); // dallar arası boşluklarda hover/tıklama kopmasın diye gözle görülmez 1/255 alan
    private readonly int shapeBox;

    // Kalıcı zero-alloc DIBSection
    private IntPtr dibScreenDc;
    private IntPtr dibMemDc;
    private IntPtr dibHandle;
    private IntPtr dibOldObj;
    private Bitmap? frameBmp;
    private Graphics? frameGraphics;

    private double angle;
    private double angularVel;
    private bool stopping;
    private double stopStartAngle;
    private double stopTargetAngle;
    private double stopElapsed;
    private double stopDuration;
    private float recBlend;
    private double recCyclePhase;
    private double swayTime;
    private float swayAmp = 1.45f;                // yumuşak geçişli salınım genliği

    // --- Ekran aurası (ayrı thread) & animasyonlar ---
    private readonly AuraOverlayHost auraOverlay = new();
    private float iconProgress;
    private float iconTarget;
    private float hoverFileAnim;
    private float hoverShapeAnim;
    private float dragDimAnim;
    private double dragRestoreAtSec;
    private Bitmap? fileIconCache;
    private float cachedFileHover = -1f;
    private Bitmap? dragSnowflakeCache;
    private double cachedSnowAngle = double.NaN;
    private int cachedSnowRig = -1;
    private double cachedSnowTime = -1;

    // --- Fırlatma / kayma fiziği & dosya ikonu geriden gelme (trailing) ---
    private struct DragSample { public double Time; public int X, Y; }
    private readonly DragSample[] dragHistory = new DragSample[10];
    private int dragHistHead;
    private int dragHistCount;

    private bool draggingShape;
    private Point dragStartScreen;
    private Point formStartPos;
    private int dragMinLeft, dragMaxLeft, dragMinTop, dragMaxTop;
    private bool gliding;
    private double glideX, glideY;
    private double throwVx, throwVy;

    private float fileLagX, fileLagY;             // dosya ikonu sürükleme/kayma sırasında hafif geriden gelir
    private float fileLagVx, fileLagVy;
    private string lastScreenDevice = "";

    // --- Evrensel VSync zamanlayıcı ---
    private readonly Stopwatch frameWatch = new();
    private double lastTickSec;
    private readonly ManualResetEventSlim animWake = new(true); // dalların hafif salınımı için açık başlar
    private readonly Thread vsyncThread;
    private volatile bool closing;
    private volatile int currentHz = 60;
    private volatile int activeDivisor = 1;
    private volatile int idleDivisor = 2;
    private volatile bool highRateMode;
    private int framePending;

    // --- Etkileşim ---
    private bool hoverShape;
    private bool pressedShape;
    private bool draggingFile;
    private bool isExternalDragging;
    private bool hoverFile;
    private Point pressLocal;
    private DragGhostHost? dragGhost;

    private readonly ContextMenuStrip mainMenu;
    private readonly ContextMenuStrip fileMenu;
    private Icon? appBigIcon;
    private Icon? appSmallIcon;

    private float S => DeviceDpi / 96f;
    private int Px(float v) => (int)Math.Round(v * S);
    private float DrawSize => Px(156);
    private PointF ShapeCenter => new(shapeBox / 2f, shapeBox / 2f);

    private RectangleF FileIconRect
    {
        get
        {
            float w = Px(42), h = Px(52);
            float x = (shapeBox - w) / 2f + Px(2.5f); // sağ üst köşe katlı olduğu için optik merkezleme
            float y = ShapeCenter.Y + DrawSize / 2f + Px(24);
            return new RectangleF(x, y, w, h);
        }
    }

    private RectangleF FileIconHitRect => RectangleF.Inflate(FileIconRect, Px(5), Px(5));

    private bool OnFileIcon(Point p) => hasFile && iconProgress > 0.35f && FileIconHitRect.Contains(p);

    private bool OnShape(Point p)
    {
        float dx = p.X - ShapeCenter.X;
        float dy = p.Y - ShapeCenter.Y;
        float r = DrawSize * 0.51f;
        return dx * dx + dy * dy <= r * r;
    }

    public Form1()
    {
        InitializeComponent();

        // 2x Retina (312px) gerçek Lanczos3 ön-ölçekleme + 15° tek adım döndürme -> fotoğraftaki kadar jilet gibi net!
        int spriteDim = MathCompat.Clamp((int)Math.Ceiling(DrawSize * 2f), 288, 360);
        using var hiIdle = LoadImage("fleck.png", "Fleck.fleck.png");
        using var hiRec = LoadImage("fleck_rec.png", "Fleck.fleck_rec.png");
        using var baseIdle = ResizeLanczos3Rotated(hiIdle, spriteDim, SpriteBakeAngle);
        using var baseRec = ResizeLanczos3Rotated(hiRec, spriteDim, SpriteBakeAngle);

        blendedRigs = BakeBlendedRigs(baseIdle, baseRec, BlendSteps, DrawSize);
        shadowImg = BakeShadowSprite(baseIdle, 160, ShadowSpriteMargin, opacity: 0.18f);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Text = AppTitle;
        LoadAppIcons();
        if (appBigIcon != null) Icon = appBigIcon;
        ShowInTaskbar = true;
        KeyPreview = true;
        TopMost = LoadAlwaysOnTop();

        int pad = Px(26);
        shapeBox = (int)Math.Ceiling(DrawSize) + pad * 2;
        int totalH = (int)Math.Ceiling(FileIconRect.Bottom + Px(28)); // dosya ikonu geriden gelirken kesilmesin
        Size = new Size(shapeBox, totalH);
        InitDibSurface(shapeBox, totalH);

        var wa = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(wa.Left + (wa.Width - shapeBox) / 2, wa.Top + (wa.Height - shapeBox) / 2);
        UpdateRefreshRateForCurrentMonitor();

        mainMenu = BuildMainMenu();
        fileMenu = BuildFileMenu();

        MouseDown += Form_MouseDown;
        MouseMove += Form_MouseMove;
        MouseUp += Form_MouseUp;
        MouseLeave += Form_MouseLeave;
        QueryContinueDrag += Form_QueryContinueDrag;
        GiveFeedback += Form_GiveFeedback;
        MouseCaptureChanged += (s, e) => { if (!Capture && draggingShape) draggingShape = false; };
        MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left && OnFileIcon(e.Location)) OpenLastFile(); };
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        frameWatch.Start();
        vsyncThread = new Thread(VsyncLoop) { IsBackground = true, Name = "FleckVSync" };
        vsyncThread.Start();

        FormClosing += Form1_FormClosing;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (appBigIcon != null)
            Native.SendMessage(Handle, Native.WM_SETICON, (IntPtr)Native.ICON_BIG, appBigIcon.Handle);
        if (appSmallIcon != null)
            Native.SendMessage(Handle, Native.WM_SETICON, (IntPtr)Native.ICON_SMALL, appSmallIcon.Handle);
        RenderNow();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Program.ShowExistingMessage && Program.ShowExistingMessage != 0)
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            if (!Visible) Show();
            bool prevTop = TopMost;
            TopMost = true;
            TopMost = prevTop;
            BringToFront();
            Activate();
            return;
        }
        base.WndProc(ref m);
    }

    private void LoadAppIcons()
    {
        try
        {
            using var s1 = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fleck.fleck.ico");
            using var s2 = Assembly.GetExecutingAssembly().GetManifestResourceStream("Fleck.fleck.ico");
            if (s1 != null && s2 != null)
            {
                int bigPx = MathCompat.Clamp((int)Math.Round(24 * S), 24, 48);
                int smallPx = MathCompat.Clamp((int)Math.Round(16 * S), 16, 32);
                appBigIcon = new Icon(s1, bigPx, bigPx);
                appSmallIcon = new Icon(s2, smallPx, smallPx);
                return;
            }
        }
        catch { }

        try { appBigIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // Simge durumuna küçültülünce boşuna çizme (%0 CPU)
        if (WindowState == FormWindowState.Minimized) animWake.Reset();
        else if (!closing) { lastTickSec = frameWatch.Elapsed.TotalSeconds; animWake.Set(); }
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (!draggingShape && !gliding)
            UpdateRefreshRateForCurrentMonitor();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    // ===================== KALICI DIB YÜZEYİ =====================

    private void InitDibSurface(int w, int h)
    {
        FreeDibSurface();
        dibScreenDc = Native.GetDC(IntPtr.Zero);
        dibMemDc = Native.CreateCompatibleDC(dibScreenDc);

        var bmi = new Native.BITMAPINFO();
        bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>();
        bmi.bmiHeader.biWidth = w;
        bmi.bmiHeader.biHeight = -h;
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = 0;

        dibHandle = Native.CreateDIBSection(dibScreenDc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        dibOldObj = Native.SelectObject(dibMemDc, dibHandle);

        frameBmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        frameGraphics = Graphics.FromImage(frameBmp);
        frameGraphics.SmoothingMode = SmoothingMode.HighQuality;
        frameGraphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        frameGraphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        frameGraphics.CompositingQuality = CompositingQuality.HighSpeed;
    }

    private void FreeDibSurface()
    {
        frameGraphics?.Dispose(); frameGraphics = null;
        frameBmp?.Dispose(); frameBmp = null;
        if (dibHandle != IntPtr.Zero)
        {
            Native.SelectObject(dibMemDc, dibOldObj);
            Native.DeleteObject(dibHandle);
            dibHandle = IntPtr.Zero;
        }
        if (dibMemDc != IntPtr.Zero) { Native.DeleteDC(dibMemDc); dibMemDc = IntPtr.Zero; }
        if (dibScreenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, dibScreenDc); dibScreenDc = IntPtr.Zero; }
    }

    // ===================== SPRITE & 6 DAL DİLİMLEME =====================

    private static Bitmap LoadImage(string fileName, string resourceName)
    {
        string diskPath = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(diskPath))
        {
            using var fs = File.OpenRead(diskPath);
            return new Bitmap(fs);
        }
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"{fileName} bulunamadı.");
        return new Bitmap(stream);
    }

    private static double Lanczos3(double x)
    {
        x = Math.Abs(x);
        if (x < 1e-6) return 1.0;
        if (x >= 3.0) return 0.0;
        double px = Math.PI * x;
        return (Math.Sin(px) / px) * (Math.Sin(px / 3.0) / (px / 3.0));
    }

    /// <summary>
    /// Gerçek 2D Lanczos3 çekirdeğiyle tek adımda yüksek keskinlikte küçültme + 15° döndürme.
    /// Çift bulanıklaşma yapmaz; cam parlaklıklarını ve dış konturları orijinal fotoğraftaki kadar net korur.
    /// </summary>
    private static unsafe Bitmap ResizeLanczos3Rotated(Bitmap src, int target, float bakeRotateDeg)
    {
        int sw = src.Width, sh = src.Height;
        var sbd = src.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var dst = new Bitmap(target, target, PixelFormat.Format32bppPArgb);
        var dbd = dst.LockBits(new Rectangle(0, 0, target, target), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);

        try
        {
            int sStride = sbd.Stride / 4;
            int dStride = dbd.Stride / 4;

            double scale = (double)sw / target;
            double rad = -bakeRotateDeg * Math.PI / 180.0; // ters eşleme: hedeften kaynağa
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            double scx = sw * 0.5, scy = sh * 0.5;
            double dcx = target * 0.5, dcy = target * 0.5;
            double radius = 3.0 * Math.Max(1.0, scale);
            double invFilter = 1.0 / Math.Max(1.0, scale);

            IntPtr sBase = sbd.Scan0, dBase = dbd.Scan0;
            Parallel.For(0, target, dy =>
            {
                uint* pSLocal = (uint*)sBase;
                uint* rD = (uint*)dBase + dy * dStride;
                double uy = (dy + 0.5 - dcy) * scale;
                for (int dx = 0; dx < target; dx++)
                {
                    double ux = (dx + 0.5 - dcx) * scale;
                    double sx = scx + ux * cos - uy * sin - 0.5;
                    double sy = scy + ux * sin + uy * cos - 0.5;

                    int x0 = Math.Max(0, (int)Math.Floor(sx - radius));
                    int x1 = Math.Min(sw - 1, (int)Math.Ceiling(sx + radius));
                    int y0 = Math.Max(0, (int)Math.Floor(sy - radius));
                    int y1 = Math.Min(sh - 1, (int)Math.Ceiling(sy + radius));
                    if (x0 > x1 || y0 > y1) { rD[dx] = 0; continue; }

                    double aS = 0, rS = 0, gS = 0, bS = 0, wS = 0;
                    for (int iy = y0; iy <= y1; iy++)
                    {
                        double wy = Lanczos3((iy - sy) * invFilter);
                        if (wy == 0) continue;
                        uint* rSrow = pSLocal + iy * sStride;
                        for (int ix = x0; ix <= x1; ix++)
                        {
                            double w = wy * Lanczos3((ix - sx) * invFilter);
                            if (w == 0) continue;
                            uint c = rSrow[ix];
                            wS += w;
                            if (c == 0) continue;
                            aS += ((c >> 24) & 0xFF) * w;
                            rS += ((c >> 16) & 0xFF) * w;
                            gS += ((c >> 8) & 0xFF) * w;
                            bS += (c & 0xFF) * w;
                        }
                    }

                    if (wS <= 0 || aS <= 0.5) { rD[dx] = 0; continue; }
                    double invW = 1.0 / wS;
                    int oa = MathCompat.Clamp((int)Math.Round(aS * invW), 0, 255);
                    int or = MathCompat.Clamp((int)Math.Round(rS * invW), 0, oa);
                    int og = MathCompat.Clamp((int)Math.Round(gS * invW), 0, oa);
                    int ob = MathCompat.Clamp((int)Math.Round(bS * invW), 0, oa);
                    rD[dx] = ((uint)oa << 24) | ((uint)or << 16) | ((uint)og << 8) | (uint)ob;
                }
            });
        }
        finally
        {
            src.UnlockBits(sbd);
            dst.UnlockBits(dbd);
        }
        return dst;
    }

    /// <summary>
    /// Mavi ve yeşil PNG'ler arasındaki her ara rengi 1 göbek + 6 sıkı kırpılmış dal sprite'ına böler.
    /// Dallar göbeğin yumuşatılmış kenarının altına tam opak oturur -> salınırken sıfır dikiş, sıfır boşluk!
    /// </summary>
    private static unsafe SlicedSnowflake[] BakeBlendedRigs(Bitmap aBmp, Bitmap bBmp, int steps, float drawSize)
    {
        int w = aBmp.Width, h = aBmp.Height;
        float cx = w / 2f, cy = h / 2f;
        float rIn = w * CoreInnerRatio;
        float rOut = w * CoreOuterRatio;
        float scaleToLocal = drawSize / w;

        // Her piksel için merkez ağırlığı ve hangi 60° kola ait olduğu (bir kez hesaplanır)
        byte[] coreWeight = new byte[w * h];   // 0..255 (göbek kenarında yumuşak geçiş)
        sbyte[] armSector = new sbyte[w * h];  // -1 = göbek içi, 0..5 = ilgili dal

        for (int y = 0; y < h; y++)
        {
            float dy = y - cy;
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                float dx = x - cx;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                if (r <= rIn)
                {
                    coreWeight[row + x] = 255;
                    armSector[row + x] = -1;
                }
                else
                {
                    if (r < rOut)
                    {
                        float t = 1f - (r - rIn) / (rOut - rIn);
                        coreWeight[row + x] = (byte)Math.Round(t * t * (3f - 2f * t) * 255f);
                    }
                    double deg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                    double shifted = ((deg - SpriteBakeAngle + 120.0) % 360.0 + 360.0) % 360.0;
                    armSector[row + x] = (sbyte)Math.Min(5, (int)(shifted / 60.0));
                }
            }
        }

        // Göbek ve 6 dalın sıkı sınırlayıcı kutularını (bbox) bul
        var dA = aBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var dB = bBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int stride = dA.Stride / 4;
            uint* pA = (uint*)dA.Scan0;
            uint* pB = (uint*)dB.Scan0;

            Rectangle coreBox = FindBounds(pA, w, h, stride, (i) => coreWeight[i] > 0);
            Rectangle[] armBoxes = new Rectangle[6];
            for (int k = 0; k < 6; k++)
            {
                int kk = k;
                armBoxes[k] = FindBounds(pA, w, h, stride, (i) => armSector[i] == kk);
            }

            var rigs = new SlicedSnowflake[steps + 1];
            for (int step = 0; step <= steps; step++)
            {
                int t256 = (step * 256) / steps;
                int inv = 256 - t256;

                var coreSprite = BuildSlice(pA, pB, stride, coreBox, cx, cy, scaleToLocal, t256, inv,
                    (x, y) => coreWeight[y * w + x]);

                var arms = new SliceSprite[6];
                for (int k = 0; k < 6; k++)
                {
                    int kk = k;
                    arms[k] = BuildSlice(pA, pB, stride, armBoxes[k], cx, cy, scaleToLocal, t256, inv,
                        (x, y) => armSector[y * w + x] == kk ? (byte)255 : (byte)0);
                }

                rigs[step] = new SlicedSnowflake { Core = coreSprite, Arms = arms };
            }
            return rigs;
        }
        finally
        {
            aBmp.UnlockBits(dA);
            bBmp.UnlockBits(dB);
        }
    }

    private static unsafe Rectangle FindBounds(uint* p, int w, int h, int stride, Func<int, bool> pred)
    {
        int minX = w, minY = h, maxX = 0, maxY = 0;
        for (int y = 0; y < h; y++)
        {
            uint* row = p + y * stride;
            int idxRow = y * w;
            for (int x = 0; x < w; x++)
            {
                if (((row[x] >> 24) & 0xFF) == 0 || !pred(idxRow + x)) continue;
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
            }
        }
        minX = Math.Max(0, minX - 2);
        minY = Math.Max(0, minY - 2);
        maxX = Math.Min(w - 1, maxX + 2);
        maxY = Math.Min(h - 1, maxY + 2);
        return new Rectangle(minX, minY, Math.Max(1, maxX - minX + 1), Math.Max(1, maxY - minY + 1));
    }

    private static unsafe SliceSprite BuildSlice(uint* pA, uint* pB, int stride, Rectangle box,
        float cx, float cy, float scaleToLocal, int t256, int inv, Func<int, int, byte> weightFn)
    {
        var bmp = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppPArgb);
        var dO = bmp.LockBits(new Rectangle(0, 0, box.Width, box.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int oStride = dO.Stride / 4;
            uint* pO = (uint*)dO.Scan0;
            for (int dy = 0; dy < box.Height; dy++)
            {
                int sy = box.Top + dy;
                uint* rA = pA + sy * stride;
                uint* rB = pB + sy * stride;
                uint* rO = pO + dy * oStride;
                for (int dx = 0; dx < box.Width; dx++)
                {
                    int sx = box.Left + dx;
                    byte wgt = weightFn(sx, sy);
                    if (wgt == 0) { rO[dx] = 0; continue; }

                    uint ca = rA[sx], cb = rB[sx];
                    if (ca == 0 && cb == 0) { rO[dx] = 0; continue; }

                    uint a = (((ca >> 24) & 0xFF) * (uint)inv + ((cb >> 24) & 0xFF) * (uint)t256) >> 8;
                    uint r = (((ca >> 16) & 0xFF) * (uint)inv + ((cb >> 16) & 0xFF) * (uint)t256) >> 8;
                    uint g = (((ca >> 8) & 0xFF) * (uint)inv + ((cb >> 8) & 0xFF) * (uint)t256) >> 8;
                    uint b = ((ca & 0xFF) * (uint)inv + (cb & 0xFF) * (uint)t256) >> 8;

                    if (wgt < 255)
                    {
                        a = (a * wgt) / 255;
                        r = (r * wgt) / 255;
                        g = (g * wgt) / 255;
                        b = (b * wgt) / 255;
                    }
                    rO[dx] = (a << 24) | (r << 16) | (g << 8) | b;
                }
            }
        }
        finally { bmp.UnlockBits(dO); }

        var localRect = new RectangleF(
            (box.Left - cx) * scaleToLocal,
            (box.Top - cy) * scaleToLocal,
            box.Width * scaleToLocal,
            box.Height * scaleToLocal);

        return new SliceSprite { Bmp = bmp, LocalRect = localRect };
    }

    private static unsafe Bitmap BakeShadowSprite(Bitmap src, int size, float marginRatio, float opacity)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        float inner = size / (1f + 2f * marginRatio);
        float pad = (size - inner) / 2f;

        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(src, new RectangleF(pad, pad, inner, inner));
        }

        var bd = bmp.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            int stride = bd.Stride / 4;
            uint* p = (uint*)bd.Scan0;
            for (int y = 0; y < size; y++)
            {
                uint* row = p + y * stride;
                for (int x = 0; x < size; x++)
                {
                    uint a = (row[x] >> 24) & 0xFF;
                    if (a == 0) { row[x] = 0u; continue; }
                    uint sa = (uint)Math.Round(a * opacity);
                    uint r = (6 * sa) / 255;
                    uint g = (20 * sa) / 255;
                    uint b = (36 * sa) / 255;
                    row[x] = (sa << 24) | (r << 16) | (g << 8) | b;
                }
            }
        }
        finally { bmp.UnlockBits(bd); }

        BoxBlurPArgb(bmp, 3);
        BoxBlurPArgb(bmp, 3);
        return bmp;
    }

    private static unsafe void BoxBlurPArgb(Bitmap bmp, int r)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            int stride = data.Stride / 4;
            uint* p = (uint*)data.Scan0;
            var tmp = new uint[Math.Max(w, h)];

            for (int pass = 0; pass < 2; pass++)
            {
                int len = pass == 0 ? w : h, lines = pass == 0 ? h : w;
                for (int line = 0; line < lines; line++)
                {
                    for (int i = 0; i < len; i++)
                        tmp[i] = pass == 0 ? p[line * stride + i] : p[i * stride + line];

                    for (int i = 0; i < len; i++)
                    {
                        int aS = 0, rS = 0, gS = 0, bS = 0, n = 0;
                        for (int k = -r; k <= r; k++)
                        {
                            int j = MathCompat.Clamp(i + k, 0, len - 1);
                            uint c = tmp[j];
                            aS += (int)((c >> 24) & 0xFF);
                            rS += (int)((c >> 16) & 0xFF);
                            gS += (int)((c >> 8) & 0xFF);
                            bS += (int)(c & 0xFF);
                            n++;
                        }
                        uint v = ((uint)(aS / n) << 24) | ((uint)(rS / n) << 16) | ((uint)(gS / n) << 8) | (uint)(bS / n);
                        if (pass == 0) p[line * stride + i] = v; else p[i * stride + line] = v;
                    }
                }
            }
        }
        finally { bmp.UnlockBits(data); }
    }

    // ===================== ÇİZİM =====================

    private void RenderNow()
    {
        if (!IsHandleCreated || IsDisposed || frameGraphics == null || dibMemDc == IntPtr.Zero) return;

        var g = frameGraphics;
        g.Clear(Color.Transparent);

        float draw = DrawSize;
        float shadowSize = draw * (1f + 2f * ShadowSpriteMargin);
        float hs = shadowSize / 2f;
        float shapeLift = -hoverShapeAnim * Px(4.5f);

        // 0) Kar tanesinin dalları arasındaki boşluklarda imleç kopmasın diye görünmez (1/255 alpha) sabit etkileşim diski
        float hitR = draw * 0.46f;
        g.FillEllipse(hitBrush, ShapeCenter.X - hitR, ShapeCenter.Y - hitR, hitR * 2f, hitR * 2f);

        // 1) Yumuşak gölge (zaten bulanık olduğu için hızlı Bilinear yeterli)
        g.InterpolationMode = InterpolationMode.Bilinear;
        var st = g.Save();
        g.TranslateTransform(ShapeCenter.X, ShapeCenter.Y + Px(2.5f + hoverShapeAnim * 1.5f));
        g.RotateTransform((float)angle - SpriteBakeAngle);
        g.DrawImage(shadowImg, -hs, -hs, shadowSize, shadowSize);
        g.Restore(st);

        // 2) Dosya ikonu kar tanesinin arkasından yukarıdan aşağıya pırtlayıp iner (yerine oturunca zaten altta ayrı durur)
        if (iconProgress > 0.005f)
            DrawAnimatedFileIcon(g);

        // 3) Kar tanesi: sürükleme/kayma sırasında dallar ~24 FPS'te salınmaya devam ederken ara 144Hz kareler önbellekten 0.15ms'de çizilir!
        int rigIdx = MathCompat.Clamp((int)Math.Round(recBlend * BlendSteps), 0, BlendSteps);
        bool useDragCache = (draggingShape || gliding) && !isRecording && !stopping;
        if (useDragCache)
        {
            if (dragSnowflakeCache == null || cachedSnowRig != rigIdx || Math.Abs(angle - cachedSnowAngle) > 0.05 || (swayTime - cachedSnowTime) >= 0.042)
            {
                dragSnowflakeCache?.Dispose();
                dragSnowflakeCache = new Bitmap(shapeBox, shapeBox, PixelFormat.Format32bppPArgb);
                using var sg = Graphics.FromImage(dragSnowflakeCache);
                sg.SmoothingMode = SmoothingMode.HighQuality;
                sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                sg.CompositingQuality = CompositingQuality.HighSpeed;
                sg.Clear(Color.Transparent);
                DrawSnowflakeVector(sg, rigIdx, ShapeCenter.X, ShapeCenter.Y);
                cachedSnowRig = rigIdx;
                cachedSnowAngle = angle;
                cachedSnowTime = swayTime;
            }
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(dragSnowflakeCache, 0f, shapeLift, shapeBox, shapeBox);
        }
        else
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            DrawSnowflakeVector(g, rigIdx, ShapeCenter.X, ShapeCenter.Y + shapeLift);
        }

        Native.PushLayeredDC(Handle, dibScreenDc, dibMemDc, Width, Height);
    }

    private void DrawSnowflakeVector(Graphics g, int rigIdx, float cx, float cy)
    {
        var rig = blendedRigs[rigIdx];
        float pivotDist = DrawSize * PivotRadiusRatio;

        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform((float)angle - SpriteBakeAngle);

        for (int k = 0; k < 6; k++)
        {
            float swayDeg = (float)(Math.Sin(swayTime * 1.7 + k * 1.0472) * swayAmp);

            double aRad = ArmAnglesRad[k];
            float px = (float)Math.Cos(aRad) * pivotDist;
            float py = (float)Math.Sin(aRad) * pivotDist;

            var armSt = g.Save();
            g.TranslateTransform(px, py);
            g.RotateTransform(swayDeg);
            g.TranslateTransform(-px, -py);
            var arm = rig.Arms[k];
            g.DrawImage(arm.Bmp, arm.LocalRect);
            g.Restore(armSt);
        }

        // Göbek üstte çizilir -> dal kökleri yumuşak göbek kenarının altında kalır, dikiş/boşluk sıfır!
        g.DrawImage(rig.Core.Bmp, rig.Core.LocalRect);
        g.Restore(st);
    }

    private void DrawAnimatedFileIcon(Graphics g)
    {
        float p = MathCompat.Clamp(iconProgress, 0f, 1f);
        // Kar tanesinin altından hızlıca aşağıya fırlayıp hafifçe yaylanarak oturan "pırt" inişi
        float pm1 = p - 1f;
        float posEase = 1f + 2.2f * pm1 * pm1 * pm1 + 1.2f * pm1 * pm1;
        float sc = Math.Max(0.15f, 1f + 2.8f * pm1 * pm1 * pm1 + 1.95f * pm1 * pm1);
        float dimFactor = 1f - 0.64f * dragDimAnim;
        float alpha = Math.Min(1f, p * 4.0f) * dimFactor;
        float dropOffset = -(1f - posEase) * Px(44);

        var baseRect = FileIconRect;
        float w = baseRect.Width * sc;
        float h = baseRect.Height * sc;
        float cx = baseRect.Left + baseRect.Width / 2f + fileLagX;
        float cy = baseRect.Top + baseRect.Height / 2f + dropOffset + fileLagY;

        // Sürüklenirken hafif geriden gelen sarkaç eğimi (havalı takip hissi)
        float lagTilt = MathCompat.Clamp(-fileLagX * 0.45f, -14f, 14f);
        var iconSt = g.Save();
        if (MathF.Abs(lagTilt) > 0.05f)
        {
            g.TranslateTransform(cx, cy);
            g.RotateTransform(lagTilt);
            g.TranslateTransform(-cx, -cy);
        }

        // Yerine oturmuş ikon -> hazır önbellek (cache) bitmap'ten tek hamlede çiz (sıfır GDI+ tahsisi!)
        if (p >= 0.999f && dragDimAnim < 0.002f)
        {
            int pad = Px(10);
            int cw = (int)Math.Ceiling(baseRect.Width) + pad * 2;
            int ch = (int)Math.Ceiling(baseRect.Height) + pad * 2;
            bool dirty = fileIconCache == null
                || fileIconCache.Width != cw || fileIconCache.Height != ch
                || MathF.Abs(hoverFileAnim - cachedFileHover) > 0.004f;

            if (dirty)
            {
                fileIconCache?.Dispose();
                fileIconCache = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
                using var cg = Graphics.FromImage(fileIconCache);
                cg.SmoothingMode = SmoothingMode.HighQuality;
                cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                cg.CompositingQuality = CompositingQuality.HighSpeed;
                cg.Clear(Color.Transparent);
                DrawLiquidGlassFileCore(cg, cw / 2f, ch / 2f, baseRect.Width, baseRect.Height, 1f, 1f);
                cachedFileHover = hoverFileAnim;
            }

            g.InterpolationMode = MathF.Abs(lagTilt) > 0.05f ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
            g.DrawImage(fileIconCache!, cx - cw / 2f, cy - ch / 2f, cw, ch);
        }
        else
        {
            DrawLiquidGlassFileCore(g, cx, cy, w, h, sc, alpha);
        }
        g.Restore(iconSt);
    }

    private void DrawLiquidGlassFileCore(Graphics g, float cx, float cy, float w, float h, float sc, float alpha)
    {
        float l = cx - w / 2f, t = cy - h / 2f, r = l + w, b = t + h;
        float fold = Px(12) * sc;
        float rad = Px(5.0f) * sc;

        using (var page = BuildDocPath(l, t, r, b, fold, rad))
        {
            // 1) Gölge + hafif cam kostik parıltısı (sadece camın DIŞINA çizilir -> cam içi tertemiz şeffaf kalır!)
            float shY = Px(3.0f);
            var shClip = g.Save();
            g.SetClip(page, CombineMode.Exclude);
            using (var shOuter = BuildDocPath(l - Px(1.0f), t + shY + Px(1.4f), r + Px(1.0f), b + shY + Px(2.4f), fold, rad))
            using (var sb1 = new SolidBrush(Color.FromArgb((int)(24 * alpha), 4, 22, 44)))
                g.FillPath(sb1, shOuter);
            using (var shInner = BuildDocPath(l, t + shY, r, b + shY, fold, rad))
            using (var sb2 = new SolidBrush(Color.FromArgb((int)(42 * alpha), 4, 22, 44)))
                g.FillPath(sb2, shInner);
            // Camın altından dışarı sızan çok hafif buz-cam kostik ışıltısı
            var causticRect = new RectangleF(l, b - Px(2), Math.Max(1f, w), Px(7));
            using (var caustic = new LinearGradientBrush(causticRect,
                Color.FromArgb((int)((48 + 20 * hoverFileAnim) * alpha), 115, 232, 255),
                Color.FromArgb(0, 115, 232, 255), 90f) { WrapMode = WrapMode.TileFlipXY })
                g.FillRectangle(caustic, l + rad, b - Px(1), Math.Max(1f, w - rad * 2f), Px(5));
            g.Restore(shClip);

            // 2) Apple Liquid Glass gövdesi: ortası berrak su/cam şeffaflığında, kenarlara doğru canlı buz kırılması
            var pageBounds = RectangleF.Inflate(new RectangleF(l, t, Math.Max(1f, w), Math.Max(1f, h)), 1.5f, 1.5f);
            using (var glassFill = new LinearGradientBrush(pageBounds, Color.Transparent, Color.Transparent, 50f) { WrapMode = WrapMode.TileFlipXY })
            {
                glassFill.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 0.46f, 1f },
                    Colors = new[]
                    {
                        Color.FromArgb((int)((116 + 24 * hoverFileAnim) * alpha), 255, 255, 255),
                        Color.FromArgb((int)((72 + 18 * hoverFileAnim) * alpha), 218, 244, 255),
                        Color.FromArgb((int)((114 + 26 * hoverFileAnim) * alpha), 126, 218, 255)
                    }
                };
                g.FillPath(glassFill, page);
            }

            // 3) Kavisli 3D sıvı cam parıltıları (clipped to page; WrapMode.TileFlipXY -> sürüklerken sıfır 1px beyaz dikiş!)
            var innerClip = g.Save();
            g.SetClip(page);

            // Üst-sol kavisli cam kubbe yansıması (ıslak/canlı Liquid Glass hissi)
            var domeRect = new RectangleF(l - w * 0.25f, t - h * 0.36f, w * 1.38f, h * 0.80f);
            using (var domeBrush = new LinearGradientBrush(RectangleF.Inflate(domeRect, 2f, 2f),
                Color.FromArgb((int)((178 + 25 * hoverFileAnim) * alpha), 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255), 82f) { WrapMode = WrapMode.TileFlipXY })
                g.FillEllipse(domeBrush, domeRect);

            // Alt-sağ canlı turkuaz/buz cam kırılma yansıması (prizmatik canlılık)
            var botRefract = new RectangleF(l - w * 0.05f, b - h * 0.34f, w * 1.15f, h * 0.42f);
            using (var refractBrush = new LinearGradientBrush(RectangleF.Inflate(botRefract, 2f, 2f),
                Color.FromArgb(0, 95, 238, 235),
                Color.FromArgb((int)((122 + 28 * hoverFileAnim) * alpha), 110, 242, 240), 90f) { WrapMode = WrapMode.TileFlipXY })
                g.FillEllipse(refractBrush, botRefract);

            // İç Fresnel cam kalınlığı (kenarlarda yoğunlaşan ışık halkası)
            using (var fresnelBrush = new LinearGradientBrush(pageBounds, Color.Transparent, Color.Transparent, 46f) { WrapMode = WrapMode.TileFlipXY })
            {
                fresnelBrush.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 0.50f, 1f },
                    Colors = new[]
                    {
                        Color.FromArgb((int)((145 + 25 * hoverFileAnim) * alpha), 255, 255, 255),
                        Color.FromArgb((int)(34 * alpha), 182, 235, 255),
                        Color.FromArgb((int)((145 + 25 * hoverFileAnim) * alpha), 120, 236, 255)
                    }
                };
                using var fresnelPen = new Pen(fresnelBrush, Math.Max(2.2f, S * 2.6f));
                g.DrawPath(fresnelPen, page);
            }

            // Katlanan köşe altında ince kristal gölge
            var earShadow = new[]
            {
                new PointF(r - fold, t + fold),
                new PointF(r, t + fold),
                new PointF(r, t + fold + Px(3.5f) * sc),
                new PointF(r - fold - Px(1.5f) * sc, t + fold + Px(1.6f) * sc)
            };
            using (var esb = new SolidBrush(Color.FromArgb((int)(52 * alpha), 8, 42, 82)))
                g.FillPolygon(esb, earShadow);

            g.Restore(innerClip);

            // 4) Jilet gibi keskin parlak Liquid Glass kenar ışığı + ince dış kırılma konturu
            float inset = Math.Max(0.85f, S * 0.95f);
            using (var innerRim = BuildDocPath(l + inset, t + inset, r - inset, b - inset, Math.Max(1f, fold - inset * 0.7f), Math.Max(1f, rad - inset * 0.6f)))
            using (var rimBrush = new LinearGradientBrush(pageBounds, Color.Transparent, Color.Transparent, 48f) { WrapMode = WrapMode.TileFlipXY })
            {
                rimBrush.InterpolationColors = new ColorBlend
                {
                    Positions = new[] { 0f, 0.45f, 1f },
                    Colors = new[]
                    {
                        Color.FromArgb((int)((245 + 10 * hoverFileAnim) * alpha), 255, 255, 255),
                        Color.FromArgb((int)((150 + 25 * hoverFileAnim) * alpha), 208, 242, 255),
                        Color.FromArgb((int)((225 + 25 * hoverFileAnim) * alpha), 132, 236, 255)
                    }
                };
                using var rimPen = new Pen(rimBrush, Math.Max(1.1f, S * 1.15f));
                g.DrawPath(rimPen, innerRim);
            }

            using (var outerBorder = new Pen(Color.FromArgb((int)((102 + 24 * hoverFileAnim) * alpha), 12, 66, 128), Math.Max(0.95f, S * 1.0f)))
                g.DrawPath(outerBorder, page);
        }

        // 5) Kristal cam katlanan köşe
        var ear = new[] { new PointF(r - fold, t), new PointF(r - fold, t + fold), new PointF(r, t + fold) };
        var earRect = RectangleF.Inflate(new RectangleF(r - fold, t, Math.Max(1f, fold), Math.Max(1f, fold)), 1.5f, 1.5f);
        using (var fb = new LinearGradientBrush(earRect,
            Color.FromArgb((int)((210 + 25 * hoverFileAnim) * alpha), 255, 255, 255),
            Color.FromArgb((int)((134 + 24 * hoverFileAnim) * alpha), 162, 228, 255), 45f) { WrapMode = WrapMode.TileFlipXY })
            g.FillPolygon(fb, ear);
        using (var fp = new Pen(Color.FromArgb((int)(232 * alpha), 255, 255, 255), Math.Max(1.0f, S * 1.0f)))
            g.DrawLines(fp, ear);
        using (var fpOuter = new Pen(Color.FromArgb((int)(72 * alpha), 14, 68, 124), Math.Max(0.85f, S * 0.85f)))
            g.DrawLines(fpOuter, ear);
    }

    private static GraphicsPath BuildDocPath(float l, float t, float r, float b, float fold, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(l, t, d, d, 180, 90);
        p.AddLine(l + rad, t, r - fold, t);
        p.AddLine(r - fold, t, r, t + fold);
        p.AddLine(r, t + fold, r, b - rad);
        p.AddArc(r - d, b - d, d, d, 0, 90);
        p.AddLine(r - rad, b, l + rad, b);
        p.AddArc(l, b - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ===================== EVRENSEL VSYNC DÖNGÜSÜ =====================

    private void UpdateRefreshRateForCurrentMonitor()
    {
        var scr = Screen.FromControl(this);
        if (scr.DeviceName == lastScreenDevice && currentHz > 0) return;
        lastScreenDevice = scr.DeviceName;

        int hz = Native.GetMonitorRefreshRate(scr);
        currentHz = hz;
        activeDivisor = hz <= 180 ? 1 : Math.Max(2, hz / 120);
        // Sakin dal salınımında ~24 FPS -> sıfır netlik kaybı, çok daha düşük boşta CPU / pil tüketimi
        idleDivisor = Math.Max(1, (int)Math.Round(hz / 24.0));
    }

    private void VsyncLoop()
    {
        int counter = 0;
        while (!closing)
        {
            animWake.Wait();
            if (closing) break;

            if (Native.DwmFlush() != 0) Thread.Sleep(16);
            if (closing || !animWake.IsSet) continue;

            int div = highRateMode ? activeDivisor : idleDivisor;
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

    private void BeginSmoothStop()
    {
        double next = Math.Ceiling((angle + 0.001) / SnapStep) * SnapStep;
        if (next - angle < 18.0) next += SnapStep;

        stopStartAngle = angle;
        stopTargetAngle = next;
        double dist = stopTargetAngle - stopStartAngle;

        double v0 = Math.Max(angularVel, 65.0);
        stopDuration = MathCompat.Clamp(2.0 * dist / v0, 0.28, 1.35);
        stopElapsed = 0;
        stopping = true;
    }

    private static float MoveToward(float cur, float target, float maxDelta)
    {
        if (MathF.Abs(target - cur) <= maxDelta) return target;
        return cur + MathF.Sign(target - cur) * maxDelta;
    }

    private static float Damp(float cur, float target, float speed, float dt)
    {
        float next = cur + (target - cur) * (1f - MathF.Exp(-speed * dt));
        return MathF.Abs(target - next) < 0.002f ? target : next;
    }

    private static void StepSpring(ref float pos, ref float vel, float target, float stiffness, float damping, float dt)
    {
        float h = dt * 0.5f;
        for (int i = 0; i < 2; i++)
        {
            float acc = (target - pos) * stiffness - vel * damping;
            vel += acc * h;
            pos += vel * h;
        }
        if (MathF.Abs(target - pos) < 0.05f && MathF.Abs(vel) < 0.5f)
        {
            pos = target;
            vel = 0f;
        }
    }

    private void RecordDragSample(Point screenPt)
    {
        dragHistory[dragHistHead] = new DragSample { Time = frameWatch.Elapsed.TotalSeconds, X = screenPt.X, Y = screenPt.Y };
        dragHistHead = (dragHistHead + 1) % dragHistory.Length;
        if (dragHistCount < dragHistory.Length) dragHistCount++;
    }

    private void LaunchFlickGlide(Point releasePt)
    {
        if (dragHistCount < 2) return;
        double now = frameWatch.Elapsed.TotalSeconds;

        // En son hareketten beri 65ms'den fazla durulduysa fırlatma yapma (kullanıcı durup bıraktı)
        int latestIdx = (dragHistHead - 1 + dragHistory.Length) % dragHistory.Length;
        if (now - dragHistory[latestIdx].Time > 0.065) return;

        // Son ~75ms içindeki en eski örneği bul -> pürüzsüz, doğru fırlatma hızı
        DragSample anchor = dragHistory[latestIdx];
        for (int i = 1; i < dragHistCount; i++)
        {
            int idx = (dragHistHead - 1 - i + dragHistory.Length) % dragHistory.Length;
            var s = dragHistory[idx];
            if (now - s.Time > 0.085) break;
            anchor = s;
        }

        double dt = now - anchor.Time;
        if (dt < 0.005) return;

        double vx = (releasePt.X - anchor.X) / dt;
        double vy = (releasePt.Y - anchor.Y) / dt;
        double speed = Math.Sqrt(vx * vx + vy * vy);
        if (speed < 110.0) return;

        // Aşırı hızlı savurmaları estetik üst limitte tut
        const double maxSpeed = 3200.0;
        if (speed > maxSpeed)
        {
            double k = maxSpeed / speed;
            vx *= k;
            vy *= k;
        }

        glideX = Left;
        glideY = Top;
        throwVx = vx;
        throwVy = vy;
        gliding = true;
    }

    private void StepFrame()
    {
        try
        {
            if (IsDisposed || closing) return;

            double now = frameWatch.Elapsed.TotalSeconds;
            double dt = MathCompat.Clamp(now - lastTickSec, 0.001, 0.06);
            float dtf = (float)dt;
            lastTickSec = now;
            swayTime += dt;

            // 1) Dönüş
            if (isRecording)
            {
                angularVel = Math.Min(MaxSpinSpeed, angularVel + AccelRate * dt);
                angle = (angle + angularVel * dt) % 360.0;
            }
            else if (stopping)
            {
                stopElapsed += dt;
                double u = Math.Min(1.0, stopElapsed / stopDuration);
                double ease = 1.0 - (1.0 - u) * (1.0 - u);
                double dist = stopTargetAngle - stopStartAngle;

                angle = stopStartAngle + dist * ease;
                angularVel = (2.0 * dist * (1.0 - u)) / stopDuration;

                if (u >= 1.0)
                {
                    angle = Math.Round(stopTargetAngle / SnapStep) * SnapStep % 360.0;
                    angularVel = 0;
                    stopping = false;
                }
            }

            // 2) Kayıt süresince mavi <-> yeşil sürekli geçiş
            if (isRecording)
            {
                recCyclePhase += dt * 1.75;
                recBlend = (float)((1.0 - Math.Cos(recCyclePhase)) * 0.5);
            }
            else
            {
                recBlend = MoveToward(recBlend, 0f, 2.4f * dtf);
            }
            auraOverlay.SetColorBlend(recBlend);

            // 3) Kar tanesi tam durduğu anda (stopping == false) dosya ikonu bir anda "pırt" diye fırlar!
            if (hasFile && !isRecording && !stopping && iconTarget < 1f)
            {
                iconProgress = 0f;
                iconTarget = 1f;
            }

            float iconSpeed = iconTarget > iconProgress ? (1f / 0.30f) : (1f / 0.14f);
            iconProgress = MoveToward(iconProgress, iconTarget, iconSpeed * dtf);
            hoverFileAnim = Damp(hoverFileAnim, hoverFile ? 1f : 0f, 14f, dtf);
            hoverShapeAnim = Damp(hoverShapeAnim, hoverShape ? 1f : 0f, 14f, dtf);
            bool keepDimmed = isExternalDragging || now < dragRestoreAtSec;
            // Sürüklerken yumuşakça solar (~0.35s), bıraktıktan 0.40 sn sonra çok yumuşak ve yavaşça geri açılır (~1.4s)
            float dimSpeed = keepDimmed ? 7.5f : 1.65f;
            dragDimAnim = Damp(dragDimAnim, keepDimmed ? 1f : 0f, dimSpeed, dtf);
            swayAmp = Damp(swayAmp, isRecording ? 2.2f : 1.45f, 4.5f, dtf);

            // 4) Fırlatma / kayma fiziği (buz üstünde kayar gibi akıcı sönüm + ekran kenarından yumuşak sekme)
            if (gliding)
            {
                double oldX = glideX, oldY = glideY;
                glideX += throwVx * dt;
                glideY += throwVy * dt;

                // Yumuşak buz sürtünmesi
                double drag = Math.Exp(-3.1 * dt);
                throwVx *= drag;
                throwVy *= drag;

                // Ekran dışına uçmasın: görünür kar tanesi kenarı masaüstü sınırına değince yumuşakça seker
                var area = Screen.AllScreens.Length > 1 ? SystemInformation.VirtualScreen : Screen.FromControl(this).WorkingArea;
                double halfShape = DrawSize * 0.48;
                double minLeft = area.Left - (ShapeCenter.X - halfShape);
                double maxLeft = area.Right - (ShapeCenter.X + halfShape);
                double minTop = area.Top - (ShapeCenter.Y - halfShape);
                double maxTop = area.Bottom - (ShapeCenter.Y + halfShape);

                if (glideX < minLeft) { glideX = minLeft; throwVx = Math.Abs(throwVx) * 0.45; }
                else if (glideX > maxLeft) { glideX = maxLeft; throwVx = -Math.Abs(throwVx) * 0.45; }
                if (glideY < minTop) { glideY = minTop; throwVy = Math.Abs(throwVy) * 0.45; }
                else if (glideY > maxTop) { glideY = maxTop; throwVy = -Math.Abs(throwVy) * 0.45; }

                int nx = (int)Math.Round(glideX);
                int ny = (int)Math.Round(glideY);
                if (nx != Left || ny != Top)
                    Location = new Point(nx, ny);

                // Kayan pencerenin hareketi dosya ikonunu hafifçe geriden sürükler
                if (hasFile && iconProgress > 0.05f)
                {
                    fileLagX -= (float)(glideX - oldX) * 0.42f;
                    fileLagY -= (float)(glideY - oldY) * 0.42f;
                }

                if (throwVx * throwVx + throwVy * throwVy < 160.0)
                {
                    throwVx = 0;
                    throwVy = 0;
                    gliding = false;
                    UpdateRefreshRateForCurrentMonitor();
                }
            }

            // 5) Dosya ikonu geriden gelme yayı (sürükleme / kayma bitince yerine yumuşakça oturur)
            StepSpring(ref fileLagX, ref fileLagVx, 0f, stiffness: 150f, damping: 16.5f, dtf);
            StepSpring(ref fileLagY, ref fileLagVy, 0f, stiffness: 150f, damping: 16.5f, dtf);
            fileLagX = MathCompat.Clamp(fileLagX, -Px(28), Px(28));
            fileLagY = MathCompat.Clamp(fileLagY, -Px(16), Px(22));

            // Aktif animasyon varsa tam ekran Hz (144Hz); dosya yokken sürükleme zaten DWM donanım hızlandırmalı 144Hz!
            highRateMode = isRecording
                || stopping
                || gliding
                || (draggingShape && hasFile)
                || recBlend > 0f
                || iconProgress != iconTarget
                || hoverFileAnim != (hoverFile ? 1f : 0f)
                || hoverShapeAnim != (hoverShape ? 1f : 0f)
                || dragDimAnim != (keepDimmed ? 1f : 0f)
                || MathF.Abs(fileLagX) > 0.1f || MathF.Abs(fileLagY) > 0.1f;

            RenderNow();
        }
        finally
        {
            Interlocked.Exchange(ref framePending, 0);
        }
    }

    // ===================== MOUSE & MENÜ =====================

    private void Form_MouseLeave(object? sender, EventArgs e)
    {
        if (draggingShape) return;
        hoverShape = false;
        hoverFile = false;
        Cursor = Cursors.Default;
    }

    private void Form_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            if (OnFileIcon(e.Location)) fileMenu.Show(this, e.Location);
            else if (OnShape(e.Location)) mainMenu.Show(this, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        // Havada kayarken yakalarsan anında durur
        gliding = false;
        throwVx = 0;
        throwVy = 0;

        pressLocal = e.Location;
        dragStartScreen = Cursor.Position;
        formStartPos = Location;
        dragHistHead = 0;
        dragHistCount = 0;
        RecordDragSample(dragStartScreen);

        if (OnFileIcon(e.Location))
        {
            draggingFile = true;
            pressedShape = false;
        }
        else if (OnShape(e.Location))
        {
            pressedShape = true;
            draggingFile = false;
        }
    }

    private void Form_MouseMove(object? sender, MouseEventArgs e)
    {
        if (draggingShape)
        {
            Point cur = Cursor.Position;
            int prevLeft = Left, prevTop = Top;
            int newLeft = MathCompat.Clamp(formStartPos.X + (cur.X - dragStartScreen.X), dragMinLeft, dragMaxLeft);
            int newTop = MathCompat.Clamp(formStartPos.Y + (cur.Y - dragStartScreen.Y), dragMinTop, dragMaxTop);
            if (newLeft != prevLeft || newTop != prevTop)
                Native.MoveWindowFast(Handle, newLeft, newTop);
            RecordDragSample(cur);

            // Kar tanesi 1:1 sabit giderken dosya ikonu tatlı bir gecikmeyle geriden gelir
            if (hasFile && iconProgress > 0.05f)
            {
                fileLagX = MathCompat.Clamp(fileLagX - (newLeft - prevLeft) * 0.58f, -Px(28), Px(28));
                fileLagY = MathCompat.Clamp(fileLagY - (newTop - prevTop) * 0.58f, -Px(16), Px(22));
            }
            return;
        }

        bool overFile = OnFileIcon(e.Location);
        bool overShape = !overFile && OnShape(e.Location);

        hoverFile = overFile;
        hoverShape = overShape;
        Cursor = (overFile || overShape) ? Cursors.Hand : Cursors.Default;

        if (draggingFile)
        {
            if (Math.Abs(e.X - pressLocal.X) > 4 || Math.Abs(e.Y - pressLocal.Y) > 4)
            {
                draggingFile = false;
                if (File.Exists(lastFilePath))
                    StartFileDragDrop();
            }
            return;
        }

        if (pressedShape)
        {
            Point cur = Cursor.Position;
            if (Math.Abs(cur.X - dragStartScreen.X) > 5 || Math.Abs(cur.Y - dragStartScreen.Y) > 5)
            {
                pressedShape = false;
                draggingShape = true;
                Capture = true;

                // Ekran sınırlarını sürükleme başında 1 kez hesapla (sürüklerken sıfır yük, ekran dışına çıkamaz!)
                var area = Screen.AllScreens.Length > 1 ? SystemInformation.VirtualScreen : Screen.FromControl(this).WorkingArea;
                double halfShape = DrawSize * 0.48;
                dragMinLeft = (int)Math.Ceiling(area.Left - (ShapeCenter.X - halfShape));
                dragMaxLeft = (int)Math.Floor(area.Right - (ShapeCenter.X + halfShape));
                dragMinTop = (int)Math.Ceiling(area.Top - (ShapeCenter.Y - halfShape));
                dragMaxTop = (int)Math.Floor(area.Bottom - (ShapeCenter.Y + halfShape));

                RecordDragSample(cur);
                int prevLeft = Left, prevTop = Top;
                int newLeft = MathCompat.Clamp(formStartPos.X + (cur.X - dragStartScreen.X), dragMinLeft, dragMaxLeft);
                int newTop = MathCompat.Clamp(formStartPos.Y + (cur.Y - dragStartScreen.Y), dragMinTop, dragMaxTop);
                Native.MoveWindowFast(Handle, newLeft, newTop);
                if (hasFile && iconProgress > 0.05f)
                {
                    fileLagX = MathCompat.Clamp(fileLagX - (newLeft - prevLeft) * 0.58f, -Px(28), Px(28));
                    fileLagY = MathCompat.Clamp(fileLagY - (newTop - prevTop) * 0.58f, -Px(16), Px(22));
                }
            }
        }
    }

    private void Form_MouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        draggingFile = false;

        if (draggingShape)
        {
            draggingShape = false;
            Capture = false;
            LaunchFlickGlide(Cursor.Position);
            if (!gliding) UpdateRefreshRateForCurrentMonitor();
            return;
        }

        if (pressedShape)
        {
            pressedShape = false;
            ToggleRecord();
        }
    }

    private void StartFileDragDrop()
    {
        var baseRect = FileIconRect;
        int gw = (int)Math.Ceiling(baseRect.Width * 1.12f) + Px(24);
        int gh = (int)Math.Ceiling(baseRect.Height * 1.12f) + Px(24);

        using var ghostBmp = new Bitmap(gw, gh, PixelFormat.Format32bppPArgb);
        using (var cg = Graphics.FromImage(ghostBmp))
        {
            cg.SmoothingMode = SmoothingMode.HighQuality;
            cg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            cg.CompositingQuality = CompositingQuality.HighSpeed;
            cg.Clear(Color.Transparent);
            cg.TranslateTransform(gw / 2f, gh / 2f);
            cg.RotateTransform(-5.5f); // elde taşınan cam kart hissi
            cg.TranslateTransform(-gw / 2f, -gh / 2f);
            DrawLiquidGlassFileCore(cg, gw / 2f, gh / 2f, baseRect.Width * 1.04f, baseRect.Height * 1.04f, 1.04f, 0.96f);
        }

        dragGhost?.Dispose();
        dragGhost = new DragGhostHost(ghostBmp, Cursor.Position);

        isExternalDragging = true;
        dragDimAnim = 1f;
        RenderNow();
        lastTickSec = frameWatch.Elapsed.TotalSeconds;
        try
        {
            var data = new DataObject();
            data.SetFileDropList(new StringCollection { lastFilePath });
            DoDragDrop(data, DragDropEffects.Copy);
        }
        finally
        {
            isExternalDragging = false;
            lastTickSec = frameWatch.Elapsed.TotalSeconds;
            var ghost = dragGhost;
            dragGhost = null;

            // Dosya tam yerine (Flake'in altına) geri bırakıldıysa manyetik olarak yerine yapışsın (fade beklemeden!)
            var fr = FileIconRect;
            Point homeCenter = PointToScreen(new Point(
                (int)Math.Round(fr.Left + fr.Width / 2f),
                (int)Math.Round(fr.Top + fr.Height / 2f)));
            Point dropPt = Cursor.Position;
            double distToHome = Math.Sqrt(
                (dropPt.X - homeCenter.X) * (dropPt.X - homeCenter.X) +
                (dropPt.Y - homeCenter.Y) * (dropPt.Y - homeCenter.Y));

            if (distToHome <= Px(34))
            {
                dragRestoreAtSec = 0;
                if (ghost != null)
                {
                    ghost.FinishSnapBack(homeCenter, () =>
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            try { BeginInvoke(new Action(() => { if (!IsDisposed) { dragDimAnim = 0f; RenderNow(); } })); }
                            catch { }
                        }
                    });
                }
                else
                {
                    dragDimAnim = 0f;
                    RenderNow();
                }
            }
            else
            {
                dragRestoreAtSec = lastTickSec + 0.40; // başka yere bırakınca 0.40 sn bekleyip yavaşça fade-in ile geri gelir
                ghost?.FinishRelease();                // bırakılan noktada yumuşakça küçülüp soluklaşarak kaybolur
            }
        }
    }

    private void Form_QueryContinueDrag(object? sender, QueryContinueDragEventArgs e) { }
    private void Form_GiveFeedback(object? sender, GiveFeedbackEventArgs e) { }

    /// <summary>
    /// Cam dosya sürükleme hayaletini kendi ayrı STA UI thread'inde çalıştırır.
    /// Pencerenin sahibi kendi thread'i olduğu için OLE DoDragDrop döngüsü onu 1ms bile yavaşlatamaz;
    /// her monitörde (60/75/120/144/240Hz) DwmFlush VSync ile sıfır takılma, tereyağı gibi kayar!
    /// </summary>
    private sealed class DragGhostHost : IDisposable
    {
        private readonly Bitmap bmp;
        private readonly Thread thread;
        private volatile int mode; // 0 = tracking, 1 = release shrink, 2 = snap-back, 3 = abort
        private Point snapTarget;
        private Action? snapOnLanded;

        public DragGhostHost(Bitmap source, Point startCursor)
        {
            bmp = (Bitmap)source.Clone();
            thread = new Thread(() => RunLoop(startCursor)) { IsBackground = true, Name = "FleckDragGhost" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void FinishRelease() => mode = 1;

        public void FinishSnapBack(Point targetCenter, Action onLanded)
        {
            snapTarget = targetCenter;
            snapOnLanded = onLanded;
            mode = 2;
        }

        public void Dispose() => mode = 3;

        private void RunLoop(Point startCursor)
        {
            using var ghost = new GhostWindow(bmp);
            int halfW = bmp.Width / 2, halfH = bmp.Height / 2;
            ghost.Location = new Point(startCursor.X - halfW, startCursor.Y - halfH);
            ghost.Show();
            IntPtr hwnd = ghost.Handle;
            ghost.PushTransformed(1f, 1f, 0f);

            int lastX = ghost.Left, lastY = ghost.Top;

            // 1) Sürükleme takibi: kendi thread'inde DwmFlush VSync ile sıfır gecikme / sıfır takılma
            while (mode == 0)
            {
                if (Native.DwmFlush() != 0) Thread.Sleep(8);
                if (mode != 0) break;

                if (Native.GetCursorPos(out var pt))
                {
                    int nx = pt.X - halfW;
                    int ny = pt.Y - halfH;
                    if (nx != lastX || ny != lastY)
                    {
                        lastX = nx;
                        lastY = ny;
                        Native.MoveWindowFast(hwnd, nx, ny);
                    }
                }
                Application.DoEvents();
            }

            // 2) Bırakma veya manyetik geri yapışma animasyonu (yine tam VSync hızında!)
            if (mode == 1)
            {
                var sw = Stopwatch.StartNew();
                const float duration = 0.32f;
                while (mode == 1)
                {
                    if (Native.DwmFlush() != 0) Thread.Sleep(8);
                    float t = MathCompat.Clamp((float)sw.Elapsed.TotalSeconds / duration, 0f, 1f);
                    if (t >= 1f) break;
                    float ease = 1f - (1f - t) * (1f - t) * (1f - t);
                    ghost.PushTransformed(1f - 0.72f * ease, 1f - ease, 0f);
                }
            }
            else if (mode == 2)
            {
                int sx = lastX, sy = lastY;
                int tx = snapTarget.X - halfW, ty = snapTarget.Y - halfH;
                var sw = Stopwatch.StartNew();
                const float duration = 0.14f;
                while (mode == 2)
                {
                    if (Native.DwmFlush() != 0) Thread.Sleep(8);
                    float t = MathCompat.Clamp((float)sw.Elapsed.TotalSeconds / duration, 0f, 1f);
                    if (t >= 1f) break;
                    float ease = 1f - (1f - t) * (1f - t) * (1f - t);
                    int nx = (int)Math.Round(sx + (tx - sx) * ease);
                    int ny = (int)Math.Round(sy + (ty - sy) * ease);
                    Native.MoveWindowFast(hwnd, nx, ny);
                    ghost.PushTransformed(1f - (1f - 1f / 1.04f) * ease, 1f, 5.5f * ease);
                }
                snapOnLanded?.Invoke();
            }

            ghost.Close();
            bmp.Dispose();
        }

        private sealed class GhostWindow : Form
        {
            private readonly Bitmap src;
            public GhostWindow(Bitmap source)
            {
                src = source;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                Size = src.Size;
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

            public void PushTransformed(float sc, float alpha, float rotDeg)
            {
                using var frame = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.CompositingQuality = CompositingQuality.HighSpeed;

                    if (MathF.Abs(rotDeg) > 0.05f)
                    {
                        g.TranslateTransform(Width / 2f, Height / 2f);
                        g.RotateTransform(rotDeg);
                        g.TranslateTransform(-Width / 2f, -Height / 2f);
                    }

                    float dw = Width * sc, dh = Height * sc;
                    float dx = (Width - dw) / 2f, dy = (Height - dh) / 2f;
                    var cm = new ColorMatrix { Matrix33 = MathCompat.Clamp(alpha, 0f, 1f) };
                    using var ia = new ImageAttributes();
                    ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    g.DrawImage(src,
                        new[] { new PointF(dx, dy), new PointF(dx + dw, dy), new PointF(dx, dy + dh) },
                        new RectangleF(0, 0, src.Width, src.Height),
                        GraphicsUnit.Pixel, ia);
                }
                Native.PushLayeredBitmap(Handle, frame);
            }
        }
    }

    private ContextMenuStrip BuildMainMenu()
    {
        var menu = new ContextMenuStrip(components)
        {
            Renderer = new MinimalMenuRenderer(),
            Font = new Font("Segoe UI", 9.5f),
            ShowImageMargin = true
        };

        var folder = new ToolStripMenuItem("Open recordings folder");
        folder.Click += (s, e) =>
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "recordings");
            Directory.CreateDirectory(dir);
            Process.Start("explorer.exe", $"\"{dir}\"");
        };

        var onTop = new ToolStripMenuItem("Always on top") { CheckOnClick = true, Checked = TopMost };
        onTop.CheckedChanged += (s, e) =>
        {
            TopMost = onTop.Checked;
            SaveAlwaysOnTop(onTop.Checked);
        };

        var close = new ToolStripMenuItem("Close");
        close.Click += (s, e) => Close();

        menu.Items.Add(folder);
        menu.Items.Add(onTop);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(close);
        return menu;
    }

    private ContextMenuStrip BuildFileMenu()
    {
        var menu = new ContextMenuStrip(components)
        {
            Renderer = new MinimalMenuRenderer(),
            Font = new Font("Segoe UI", 9.5f),
            ShowImageMargin = false
        };

        var open = new ToolStripMenuItem("Open");
        open.Click += (s, e) => OpenLastFile();

        var folder = new ToolStripMenuItem("Show in folder");
        folder.Click += (s, e) =>
        {
            if (File.Exists(lastFilePath))
                Process.Start("explorer.exe", $"/select,\"{lastFilePath}\"");
        };

        var delete = new ToolStripMenuItem("Delete");
        delete.Click += (s, e) =>
        {
            if (lastFilePath == "" || !File.Exists(lastFilePath)) return;
            if (MessageBox.Show("You sure?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                File.Delete(lastFilePath);
                lastFilePath = "";
                hasFile = false;
                hoverFile = false;
                iconTarget = 0f;
                MessageBox.Show("Recording deleted.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error deleting file: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        menu.Items.Add(open);
        menu.Items.Add(folder);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(delete);
        return menu;
    }

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fleck", "settings.json");

    private static string LegacySettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Flake", "settings.json");

    private static bool LoadAlwaysOnTop()
    {
        try
        {
            string path = File.Exists(SettingsPath) ? SettingsPath : LegacySettingsPath;
            if (File.Exists(path))
            {
                string txt = File.ReadAllText(path);
                if (txt.IndexOf("false", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                if (txt.IndexOf("true", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
        }
        catch { }
        return true; // ilk açılışta varsayılan olarak tikli başlar
    }

    private static void SaveAlwaysOnTop(bool value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, value ? "{\"AlwaysOnTop\":true}" : "{\"AlwaysOnTop\":false}");
        }
        catch { }
    }

    private void OpenLastFile()
    {
        if (!File.Exists(lastFilePath)) return;
        try { Process.Start(new ProcessStartInfo(lastFilePath) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Cannot open file: " + ex.Message, AppTitle); }
    }

    // ===================== KAYIT =====================

    private void ToggleRecord()
    {
        if (!isRecording) StartRecording();
        else StopRecording();
    }

    private void StartRecording()
    {
        if (isRecording || capture != null) return;

        string recFolder = Path.Combine(AppContext.BaseDirectory, "recordings");
        Directory.CreateDirectory(recFolder);
        string path = Path.Combine(recFolder, $"record_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.wav");

        WasapiLoopbackCapture? cap = null;
        WaveFileWriter? wr = null;
        try
        {
            var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            cap = new WasapiLoopbackCapture(device);
            wr = new WaveFileWriter(path, cap.WaveFormat);

            var thisCap = cap;
            var thisWriter = wr;

            cap.DataAvailable += (s, e) =>
            {
                lock (recordLock)
                {
                    if (isRecording && writer == thisWriter)
                        thisWriter.Write(e.Buffer, 0, e.BytesRecorded);
                }
            };

            cap.RecordingStopped += (s, e) =>
            {
                lock (recordLock)
                {
                    thisWriter.Dispose();
                    if (writer == thisWriter) writer = null;
                }
                thisCap.Dispose();
                if (capture == thisCap) capture = null;

                if (IsDisposed) return;

                if (e.Exception != null)
                    MessageBox.Show("Recording error: " + e.Exception.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);

                if (File.Exists(path))
                {
                    lastFilePath = path;
                    hasFile = true;
                    iconProgress = 0f;
                    // Kar tanesi henüz durmadıysa durduğu an pırtlayacak; zaten durduysa hemen pırtlasın
                    iconTarget = (!isRecording && !stopping) ? 1f : 0f;
                }
            };

            lock (recordLock)
            {
                capture = cap;
                writer = wr;
                isRecording = true;
            }
            cap.StartRecording();
        }
        catch (Exception ex)
        {
            lock (recordLock) { isRecording = false; writer = null; }
            capture = null;
            wr?.Dispose();
            cap?.Dispose();
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            MessageBox.Show("Could not start recording: " + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        hasFile = false;
        hoverFile = false;
        iconTarget = 0f;
        fileLagX = fileLagY = fileLagVx = fileLagVy = 0f;
        stopping = false;
        recCyclePhase = Math.Acos(MathCompat.Clamp(1.0 - 2.0 * recBlend, -1.0, 1.0));

        UpdateRefreshRateForCurrentMonitor();
        var scr = Screen.FromControl(this);
        auraOverlay.SetRecordingActive(true, scr.Bounds, currentHz);
    }

    private void StopRecording()
    {
        if (!isRecording) return;

        lock (recordLock) { isRecording = false; }
        capture?.StopRecording();
        BeginSmoothStop();

        var scr = Screen.FromControl(this);
        auraOverlay.SetRecordingActive(false, scr.Bounds, currentHz);
    }

    private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
    {
        closing = true;
        animWake.Set();
        vsyncThread.Join(50);

        var cap = capture;
        lock (recordLock)
        {
            isRecording = false;
            writer?.Dispose();
            writer = null;
        }
        if (cap != null)
        {
            try { cap.StopRecording(); } catch { }
            try { cap.Dispose(); } catch { }
            capture = null;
        }
        auraOverlay.Dispose();
        foreach (var rig in blendedRigs) rig.Dispose();
        shadowImg.Dispose();
        hitBrush.Dispose();
        appBigIcon?.Dispose();
        appSmallIcon?.Dispose();
        fileIconCache?.Dispose();
        dragSnowflakeCache?.Dispose();
        dragGhost?.Dispose();
        FreeDibSurface();
        animWake.Dispose();
    }
}
