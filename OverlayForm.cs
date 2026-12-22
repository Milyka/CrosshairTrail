using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

namespace CrosshairTrailOverlay;

/// <summary>
/// Per-pixel alpha layered topmost click-through overlay window.
/// Uses a persistent 32-bpp top-down DIBSection + dedicated high-resolution render thread
/// for true 144-360 FPS presentation with zero per-frame GDI handle churn and 0% idle CPU.
/// </summary>
public sealed class OverlayForm : Form
{
    private readonly TrailEngine _engine;
    private readonly object _stateLock = new();
    private volatile bool _stopping;

    private AppSettings _settings;
    private int _windowX;
    private int _windowY;
    private int _canvasWidth = 1920;
    private int _canvasHeight = 1080;
    private int _screenWidth = 1920;
    private int _screenHeight = 1080;
    private bool _geometryDirty = true;
    private bool _visualDirty = true;

    // Foreground process cache
    private IntPtr _lastForegroundHwnd = IntPtr.Zero;
    private uint _lastForegroundPid;
    private bool _isCs2Foreground = true;
    private readonly char[] _processNameBuf = new char[512];

    private Thread? _renderThread;
    private IntPtr _hwndSnapshot;

    public OverlayForm(AppSettings settings, TrailEngine engine)
    {
        _settings = settings.Clone();
        _engine = engine;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.Black;

        UpdateWindowGeometry();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                        | NativeMethods.WS_EX_TRANSPARENT
                        | NativeMethods.WS_EX_TOPMOST
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Volatile.Write(ref _hwndSnapshot, Handle);
        ApplyWindowPosAtomic();
        StartRenderThread();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateWindowGeometry();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_NCHITTEST)
        {
            m.Result = new IntPtr(NativeMethods.HTTRANSPARENT);
            return;
        }

        if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            m.Result = new IntPtr(NativeMethods.MA_NOACTIVATE);
            return;
        }

        base.WndProc(ref m);
    }

    public void ApplySettings(AppSettings settings)
    {
        lock (_stateLock)
        {
            _settings = settings.Clone();
            _visualDirty = true;
        }
        UpdateWindowGeometry();
    }

    public void UpdateWindowGeometry()
    {
        int monitorIndex, maxRadius;
        lock (_stateLock)
        {
            monitorIndex = _settings.MonitorIndex;
            maxRadius = _settings.MaxTrailRadiusPx;
        }

        var screens = Screen.AllScreens;
        Screen? screen = screens.Length > 0
            ? screens[Math.Clamp(monitorIndex, 0, screens.Length - 1)]
            : Screen.PrimaryScreen;

        if (screen is null)
            return;

        int desiredDim = Math.Clamp(maxRadius * 2 + 80, 240, 6144);
        int newWidth = Math.Min(desiredDim, screen.Bounds.Width);
        int newHeight = Math.Min(desiredDim, screen.Bounds.Height);
        // Keep even dimensions for exact integer centering
        if ((newWidth & 1) != 0)
            newWidth--;
        if ((newHeight & 1) != 0)
            newHeight--;

        int x = screen.Bounds.X + (screen.Bounds.Width - newWidth) / 2;
        int y = screen.Bounds.Y + (screen.Bounds.Height - newHeight) / 2;

        lock (_stateLock)
        {
            if (_canvasWidth != newWidth || _canvasHeight != newHeight || _windowX != x || _windowY != y
                || _screenWidth != screen.Bounds.Width || _screenHeight != screen.Bounds.Height)
            {
                _canvasWidth = newWidth;
                _canvasHeight = newHeight;
                _windowX = x;
                _windowY = y;
                _screenWidth = screen.Bounds.Width;
                _screenHeight = screen.Bounds.Height;
                _geometryDirty = true;
                _visualDirty = true;
            }
        }

        ApplyWindowPosAtomic();
    }

    private void ApplyWindowPosAtomic()
    {
        if (!IsHandleCreated)
            return;

        int x, y, width, height;
        lock (_stateLock)
        {
            x = _windowX;
            y = _windowY;
            width = _canvasWidth;
            height = _canvasHeight;
        }

        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            x, y, width, height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed && !Disposing)
                    UpdateWindowGeometry();
            });
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void StartRenderThread()
    {
        if (_renderThread is not null)
            return;

        _renderThread = new Thread(RenderLoop)
        {
            Name = "CrosshairTrailRenderLoop",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _renderThread.Start();
    }

    private void RenderLoop()
    {
        var snapshot = new List<TrailPoint>(512);
        var frameClock = Stopwatch.StartNew();
        double lastFgCheckMs = -1000.0;

        // Persistent GDI DIBSection resources owned solely by this render thread
        IntPtr memDc = IntPtr.Zero;
        IntPtr dibHandle = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        Bitmap? dibBitmap = null;
        Graphics? dibGraphics = null;
        int currentWidth = 0;
        int currentHeight = 0;

        // Reusable GDI+ drawing tools (zero per-frame allocations)
        using var glowPen = new Pen(Color.Cyan, 4f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Round };
        using var corePen = new Pen(Color.Cyan, 2f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Round };
        using var capBrush = new SolidBrush(Color.Cyan);
        using var crossBrush = new SolidBrush(Color.Cyan);
        using var outlineBrush = new SolidBrush(Color.FromArgb(220, 0, 0, 0));

        // High-resolution waitable timer (Windows 10 1803+) with winmm fallback
        IntPtr waitTimer = NativeMethods.CreateWaitableTimerExW(
            IntPtr.Zero, null,
            NativeMethods.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            NativeMethods.TIMER_ALL_ACCESS);
        bool usedWinMm = false;
        if (waitTimer == IntPtr.Zero)
        {
            NativeMethods.timeBeginPeriod(1);
            usedWinMm = true;
        }

        bool lastFrameHadTrail = false;
        bool lastFrameWasCleared = false;
        double lastTopMostCheckMs = 0.0;

        try
        {
            while (!_stopping)
            {
                double frameStartMs = frameClock.Elapsed.TotalMilliseconds;

                try
                {
                    AppSettings settings;
                    int winX, winY, winW, winH, scrW, scrH;
                    bool geomDirty, visDirty;

                    lock (_stateLock)
                    {
                        settings = _settings;
                        winX = _windowX;
                        winY = _windowY;
                        winW = _canvasWidth;
                        winH = _canvasHeight;
                        scrW = _screenWidth;
                        scrH = _screenHeight;
                        geomDirty = _geometryDirty;
                        visDirty = _visualDirty;
                        _geometryDirty = false;
                        _visualDirty = false;
                    }

                    IntPtr hwnd = Volatile.Read(ref _hwndSnapshot);

                    // Recreate persistent DIBSection only when size changes
                    if (geomDirty || dibBitmap is null || currentWidth != winW || currentHeight != winH)
                    {
                        ReleaseDib(ref dibGraphics, ref dibBitmap, ref memDc, ref dibHandle, ref oldBitmap);
                        if (CreateDib(winW, winH, out memDc, out dibHandle, out oldBitmap, out dibBitmap, out dibGraphics))
                        {
                            currentWidth = winW;
                            currentHeight = winH;
                            visDirty = true;
                            lastFrameWasCleared = false;
                        }
                        else
                        {
                            Thread.Sleep(50);
                            continue;
                        }
                    }

                    // Poll foreground process at ~2.5 Hz when OnlyInCs2 is active
                    if (settings.OnlyInCs2 && (frameStartMs - lastFgCheckMs) >= 400.0)
                    {
                        lastFgCheckMs = frameStartMs;
                        bool wasCs2 = _isCs2Foreground;
                        _isCs2Foreground = CheckIsCs2Foreground();
                        if (wasCs2 != _isCs2Foreground)
                        {
                            visDirty = true;
                            if (_isCs2Foreground && hwnd != IntPtr.Zero)
                            {
                                NativeMethods.SetWindowPos(
                                    hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE
                                    | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER
                                    | NativeMethods.SWP_ASYNCWINDOWPOS);
                            }
                        }
                    }
                    else if (!settings.OnlyInCs2)
                    {
                        if (!_isCs2Foreground)
                        {
                            _isCs2Foreground = true;
                            visDirty = true;
                        }
                        if (_lastForegroundHwnd != IntPtr.Zero)
                        {
                            _lastForegroundHwnd = IntPtr.Zero;
                            _lastForegroundPid = 0;
                            lastFgCheckMs = -1000.0;
                        }
                    }

                    bool shouldDraw = settings.OverlayEnabled && (!settings.OnlyInCs2 || _isCs2Foreground);

                    if (!shouldDraw)
                    {
                        // Discard accumulated raw mouse deltas while hidden/alt-tabbed
                        // so no phantom line bursts across the screen on resume.
                        _engine.Clear();

                        if (!lastFrameWasCleared && !_stopping)
                        {
                            dibGraphics!.Clear(Color.Transparent);
                            PresentDib(hwnd, memDc, winX, winY, currentWidth, currentHeight);
                            lastFrameWasCleared = true;
                            lastFrameHadTrail = false;
                        }
                    }
                    else
                    {
                        // Periodically re-assert TOPMOST asynchronously so borderless games cannot bury the overlay.
                        if (hwnd != IntPtr.Zero && (frameStartMs - lastTopMostCheckMs) >= 2000.0)
                        {
                            lastTopMostCheckMs = frameStartMs;
                            NativeMethods.SetWindowPos(
                                hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE
                                | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER
                                | NativeMethods.SWP_ASYNCWINDOWPOS);
                        }

                        lastFrameWasCleared = false;

                        double nowMs = 0;
                        bool hasTrail = false;
                        if (settings.TrailEnabled)
                        {
                            _engine.UpdateAndSnapshot(settings, scrW, scrH, snapshot, out nowMs);
                            hasTrail = snapshot.Count >= 2;
                        }
                        else
                        {
                            _engine.Clear();
                            snapshot.Clear();
                        }

                        bool needsRedraw = visDirty || hasTrail || lastFrameHadTrail;

                        if (needsRedraw && !_stopping)
                        {
                            dibGraphics!.Clear(Color.Transparent);

                            float cx = currentWidth / 2f;
                            float cy = currentHeight / 2f;

                            if (hasTrail)
                            {
                                DrawTrail(dibGraphics, snapshot, settings, cx, cy, currentWidth, currentHeight, nowMs, glowPen, corePen, capBrush);
                            }

                            if (settings.ShowCrosshair)
                            {
                                DrawCrosshair(dibGraphics, settings, cx, cy, crossBrush, outlineBrush);
                            }

                            if (!_stopping)
                            {
                                PresentDib(hwnd, memDc, winX, winY, currentWidth, currentHeight);
                            }
                            lastFrameHadTrail = hasTrail;
                        }
                    }

                    // Precise frame pacing to TargetFps
                    double targetMs = 1000.0 / Math.Clamp(settings.TargetFps, 30, 360);
                    double elapsedMs = frameClock.Elapsed.TotalMilliseconds - frameStartMs;
                    double remainingMs = targetMs - elapsedMs;

                    if (remainingMs > 0.5)
                    {
                        if (waitTimer != IntPtr.Zero)
                        {
                            long dueTime100Ns = -(long)(remainingMs * 10_000.0);
                            if (NativeMethods.SetWaitableTimer(waitTimer, in dueTime100Ns, 0, IntPtr.Zero, IntPtr.Zero, false))
                            {
                                NativeMethods.WaitForSingleObject(waitTimer, 50);
                            }
                        }
                        else
                        {
                            int sleepMs = (int)Math.Floor(remainingMs);
                            if (sleepMs > 0)
                                Thread.Sleep(sleepMs);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[OverlayForm] Render loop error: {ex.Message}");
                    ReleaseDib(ref dibGraphics, ref dibBitmap, ref memDc, ref dibHandle, ref oldBitmap);
                    currentWidth = 0;
                    currentHeight = 0;
                    Thread.Sleep(50);
                }
            }
        }
        finally
        {
            ReleaseDib(ref dibGraphics, ref dibBitmap, ref memDc, ref dibHandle, ref oldBitmap);
            if (waitTimer != IntPtr.Zero)
                NativeMethods.CloseHandle(waitTimer);
            if (usedWinMm)
                NativeMethods.timeEndPeriod(1);
        }
    }

    private bool CheckIsCs2Foreground()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return false;

        if (hwnd == _lastForegroundHwnd)
            return _isCs2Foreground;

        _lastForegroundHwnd = hwnd;
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
            return false;

        if (pid == _lastForegroundPid)
            return _isCs2Foreground;

        _lastForegroundPid = pid;

        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
            return false;

        try
        {
            uint len = (uint)_processNameBuf.Length;
            if (!NativeMethods.QueryFullProcessImageNameW(hProc, 0, _processNameBuf, ref len) || len == 0)
                return false;

            ReadOnlySpan<char> fullPath = _processNameBuf.AsSpan(0, (int)len);
            int lastSlash = fullPath.LastIndexOf('\\');
            ReadOnlySpan<char> fileName = lastSlash >= 0 ? fullPath[(lastSlash + 1)..] : fullPath;
            return fileName.Equals("cs2.exe", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            NativeMethods.CloseHandle(hProc);
        }
    }

    private static void DrawTrail(
        Graphics g,
        List<TrailPoint> points,
        AppSettings settings,
        float cx,
        float cy,
        int canvasWidth,
        int canvasHeight,
        double nowMs,
        Pen glowPen,
        Pen corePen,
        SolidBrush capBrush)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        double duration = settings.TrailDurationMs;
        Color baseColor = settings.TrailColor;
        float baseWidth = settings.TrailThickness;
        float glow = settings.TrailGlowIntensity;
        float maxRadius = settings.MaxTrailRadiusPx;
        float fadeStart = maxRadius * 0.80f;

        const float clipPad = 64f;
        float clipMinX = -clipPad;
        float clipMinY = -clipPad;
        float clipMaxX = canvasWidth + clipPad;
        float clipMaxY = canvasHeight + clipPad;

        bool drewAnySegment = false;
        for (int i = 1; i < points.Count; i++)
        {
            var p0 = points[i - 1];
            var p1 = points[i];

            double ageMs = nowMs - p1.TimestampMs;
            float life = 1f - (float)(ageMs / duration);
            if (life <= 0.01f)
                continue;

            float x0 = cx + p0.X;
            float y0 = cy + p0.Y;
            float x1 = cx + p1.X;
            float y1 = cy + p1.Y;

            // Clip to expanded canvas bounds so fast flicks reach the screen edge cleanly
            // without GDI+ overflow or dropped segments.
            if (!ClipSegment(ref x0, ref y0, ref x1, ref y1, clipMinX, clipMinY, clipMaxX, clipMaxY))
                continue;

            float dx0 = x0 - cx;
            float dy0 = y0 - cy;
            float dx1 = x1 - cx;
            float dy1 = y1 - cy;
            float d0 = MathF.Sqrt(dx0 * dx0 + dy0 * dy0);
            float d1 = MathF.Sqrt(dx1 * dx1 + dy1 * dy1);
            if (d0 > maxRadius && d1 > maxRadius)
                continue;

            float minD = MathF.Min(d0, d1);
            float radialFade = minD <= fadeStart
                ? 1f
                : Math.Clamp(1f - (minD - fadeStart) / MathF.Max(1f, maxRadius - fadeStart), 0f, 1f);

            float alphaFactor = life * life * radialFade;
            if (alphaFactor <= 0.01f)
                continue;

            // Soft outer glow pass (Flat caps eliminate bright overlapping beads at vertices)
            if (glow > 0.01f)
            {
                int glowAlpha = Math.Clamp((int)(alphaFactor * glow * 85f), 1, 255);
                glowPen.Color = Color.FromArgb(glowAlpha, baseColor);
                glowPen.Width = baseWidth * 2.8f * (0.4f + 0.6f * life);
                g.DrawLine(glowPen, x0, y0, x1, y1);
            }

            // Crisp core line
            int coreAlpha = Math.Clamp((int)(alphaFactor * baseColor.A), 1, 255);
            corePen.Color = Color.FromArgb(coreAlpha, baseColor);
            corePen.Width = Math.Max(0.75f, baseWidth * (0.35f + 0.65f * life));
            g.DrawLine(corePen, x0, y0, x1, y1);
            drewAnySegment = true;
        }

        // Smooth rounded head cap at crosshair center matching core line alpha and width
        if (drewAnySegment)
        {
            var newest = points[^1];
            float headLife = 1f - (float)((nowMs - newest.TimestampMs) / duration);
            float headAlphaFactor = headLife * headLife;
            if (headAlphaFactor > 0.01f)
            {
                float r = Math.Max(0.75f, baseWidth * (0.35f + 0.65f * headLife)) * 0.5f;
                capBrush.Color = Color.FromArgb(Math.Clamp((int)(headAlphaFactor * baseColor.A), 1, 255), baseColor);
                g.FillEllipse(capBrush, cx + newest.X - r, cy + newest.Y - r, r * 2f, r * 2f);
            }
        }
    }

    private static bool ClipSegment(
        ref float x0, ref float y0,
        ref float x1, ref float y1,
        float minX, float minY, float maxX, float maxY)
    {
        float dx = x1 - x0;
        float dy = y1 - y0;
        float t0 = 0f;
        float t1 = 1f;

        static bool ClipTest(float p, float q, ref float u0, ref float u1)
        {
            if (p == 0f)
                return q >= 0f;
            float r = q / p;
            if (p < 0f)
            {
                if (r > u1) return false;
                if (r > u0) u0 = r;
            }
            else
            {
                if (r < u0) return false;
                if (r < u1) u1 = r;
            }
            return true;
        }

        if (!ClipTest(-dx, x0 - minX, ref t0, ref t1)) return false;
        if (!ClipTest(dx, maxX - x0, ref t0, ref t1)) return false;
        if (!ClipTest(-dy, y0 - minY, ref t0, ref t1)) return false;
        if (!ClipTest(dy, maxY - y0, ref t0, ref t1)) return false;

        float nx0 = x0 + t0 * dx;
        float ny0 = y0 + t0 * dy;
        float nx1 = x0 + t1 * dx;
        float ny1 = y0 + t1 * dy;
        x0 = nx0;
        y0 = ny0;
        x1 = nx1;
        y1 = ny1;
        return true;
    }

    private static void DrawCrosshair(
        Graphics g,
        AppSettings settings,
        float cx,
        float cy,
        SolidBrush crossBrush,
        SolidBrush outlineBrush)
    {
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.None;

        int icx = (int)MathF.Round(cx);
        int icy = (int)MathF.Round(cy);
        int len = settings.CrosshairLength;
        int thick = settings.CrosshairThickness;
        int gap = settings.CrosshairGap;
        int halfThick = thick / 2;

        crossBrush.Color = settings.CrosshairColor;

        void DrawRect(int x, int y, int w, int h)
        {
            if (settings.CrosshairOutline)
            {
                g.FillRectangle(outlineBrush, x - 1, y - 1, w + 2, h + 2);
            }
            g.FillRectangle(crossBrush, x, y, w, h);
        }

        if (len > 0)
        {
            // Left
            DrawRect(icx - gap - len, icy - halfThick, len, thick);
            // Right
            DrawRect(icx + gap, icy - halfThick, len, thick);
            // Top
            DrawRect(icx - halfThick, icy - gap - len, thick, len);
            // Bottom
            DrawRect(icx - halfThick, icy + gap, thick, len);
        }

        if (settings.CrosshairDot)
        {
            DrawRect(icx - halfThick, icy - halfThick, thick, thick);
        }
    }

    private static bool CreateDib(
        int width,
        int height,
        out IntPtr memDc,
        out IntPtr dibHandle,
        out IntPtr oldBitmap,
        out Bitmap? bitmap,
        out Graphics? graphics)
    {
        memDc = IntPtr.Zero;
        dibHandle = IntPtr.Zero;
        oldBitmap = IntPtr.Zero;
        bitmap = null;
        graphics = null;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
                return false;

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down DIB matching GDI+ scanline order
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB
                }
            };

            dibHandle = NativeMethods.CreateDIBSection(
                memDc,
                in bmi,
                NativeMethods.DIB_RGB_COLORS,
                out IntPtr bits,
                IntPtr.Zero,
                0);

            if (dibHandle == IntPtr.Zero || bits == IntPtr.Zero)
            {
                NativeMethods.DeleteDC(memDc);
                memDc = IntPtr.Zero;
                return false;
            }

            oldBitmap = NativeMethods.SelectObject(memDc, dibHandle);
            bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            graphics = Graphics.FromImage(bitmap);
            return true;
        }
        finally
        {
            if (screenDc != IntPtr.Zero)
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void ReleaseDib(
        ref Graphics? graphics,
        ref Bitmap? bitmap,
        ref IntPtr memDc,
        ref IntPtr dibHandle,
        ref IntPtr oldBitmap)
    {
        graphics?.Dispose();
        graphics = null;

        bitmap?.Dispose();
        bitmap = null;

        if (memDc != IntPtr.Zero)
        {
            if (oldBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memDc, oldBitmap);
                oldBitmap = IntPtr.Zero;
            }
            NativeMethods.DeleteDC(memDc);
            memDc = IntPtr.Zero;
        }

        if (dibHandle != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(dibHandle);
            dibHandle = IntPtr.Zero;
        }
    }

    private static void PresentDib(IntPtr hwnd, IntPtr memDc, int x, int y, int width, int height)
    {
        if (hwnd == IntPtr.Zero || memDc == IntPtr.Zero)
            return;

        var topPos = new NativeMethods.POINT(x, y);
        var winSize = new NativeMethods.SIZE(width, height);
        var srcPt = new NativeMethods.POINT(0, 0);
        var blend = new NativeMethods.BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = NativeMethods.AC_SRC_ALPHA
        };

        NativeMethods.UpdateLayeredWindow(
            hwnd,
            IntPtr.Zero,
            in topPos,
            in winSize,
            memDc,
            in srcPt,
            0,
            in blend,
            NativeMethods.ULW_ALPHA);
    }

    /// <summary>
    /// Non-blocking immediate stop and hide for console Ctrl+C / X-button termination.
    /// </summary>
    public void HideInstant()
    {
        _stopping = true;
        IntPtr hwnd = Volatile.Read(ref _hwndSnapshot);
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ShowWindowAsync(hwnd, NativeMethods.SW_HIDE);
        }
    }

    /// <summary>
    /// Signals the background render thread to stop and optionally waits for it.
    /// Safe to call from any thread (calling before UI thread exit avoids UpdateLayeredWindow deadlocks).
    /// </summary>
    public void StopRenderThread(int joinTimeoutMs = 300)
    {
        _stopping = true;
        var t = _renderThread;
        if (t is not null && t.IsAlive && Thread.CurrentThread != t)
        {
            t.Join(joinTimeoutMs);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            StopRenderThread(150);
        }
        base.Dispose(disposing);
    }
}
