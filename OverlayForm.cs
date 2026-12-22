using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CrosshairTrailOverlay;

/// <summary>
/// High-performance per-pixel alpha layered topmost click-through overlay window.
/// Uses a persistent 32-bpp top-down DIBSection + dirty-rectangle zeroing + UpdateLayeredWindowIndirect (prcDirty)
/// + event-driven idle sleep so CS2 keeps maximum FPS with minimal CPU and DWM bandwidth overhead.
/// </summary>
public sealed class OverlayForm : Form
{
    private readonly TrailEngine _engine;
    private readonly object _stateLock = new();
    private readonly AutoResetEvent _wakeEvent = new(false);
    private volatile bool _stopping;
    private int _idleWaiting;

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
        _engine.MotionWakeCallback = WakeRenderLoopIfIdle;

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
        WakeRenderLoop();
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
        WakeRenderLoop();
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

    /// <summary>
    /// Ultra-fast lock-free check invoked from 1000-8000 Hz Raw Input.
    /// Zero kernel syscalls while active; wakes the render thread immediately if parked in idle sleep.
    /// </summary>
    private void WakeRenderLoopIfIdle()
    {
        if (Volatile.Read(ref _idleWaiting) != 0 && Interlocked.Exchange(ref _idleWaiting, 0) != 0)
        {
            try { _wakeEvent.Set(); }
            catch (ObjectDisposedException) { }
        }
    }

    private void WakeRenderLoop()
    {
        Interlocked.Exchange(ref _idleWaiting, 0);
        try { _wakeEvent.Set(); }
        catch (ObjectDisposedException) { }
    }

    private void StartRenderThread()
    {
        if (_renderThread is not null)
            return;

        // BelowNormal ensures CS2 game/render threads are NEVER preempted by the overlay
        _renderThread = new Thread(RenderLoop)
        {
            Name = "CrosshairTrailRenderLoop",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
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
        IntPtr dibBits = IntPtr.Zero;
        Bitmap? dibBitmap = null;
        Graphics? dibGraphics = null;
        byte[] zeroRow = [];
        int currentWidth = 0;
        int currentHeight = 0;

        // Persistent 64-byte native scratch buffer for UpdateLayeredWindowIndirect (zero per-frame allocs)
        IntPtr ulwScratch = Marshal.AllocHGlobal(64);
        // srcPt = (0, 0) at offset 16..23
        Marshal.WriteInt32(ulwScratch, 16, 0);
        Marshal.WriteInt32(ulwScratch, 20, 0);
        // BLENDFUNCTION at offset 24..27
        Marshal.WriteByte(ulwScratch, 24, NativeMethods.AC_SRC_OVER);
        Marshal.WriteByte(ulwScratch, 25, 0);
        Marshal.WriteByte(ulwScratch, 26, 255);
        Marshal.WriteByte(ulwScratch, 27, NativeMethods.AC_SRC_ALPHA);

        // Reusable GDI+ drawing tools (zero per-frame allocations)
        using var glowPen = new Pen(Color.White, 4f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Round };
        using var corePen = new Pen(Color.White, 2f) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Round };
        using var capBrush = new SolidBrush(Color.White);
        using var crossBrush = new SolidBrush(Color.White);
        using var outlineBrush = new SolidBrush(Color.FromArgb(220, 0, 0, 0));

        // High-resolution waitable timer (Windows 10 1803+) — no global timeBeginPeriod(1) overhead
        IntPtr waitTimer = NativeMethods.CreateWaitableTimerExW(
            IntPtr.Zero, null,
            NativeMethods.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            NativeMethods.TIMER_ALL_ACCESS);

        Rectangle prevDirty = Rectangle.Empty;
        bool needFullUpload = true;
        bool windowHidden = false;
        bool lastFrameHadTrail = false;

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
                        dibBits = IntPtr.Zero;
                        if (CreateDib(winW, winH, out memDc, out dibHandle, out oldBitmap, out dibBits, out dibBitmap, out dibGraphics))
                        {
                            currentWidth = winW;
                            currentHeight = winH;
                            if (zeroRow.Length < winW * 4)
                                zeroRow = new byte[winW * 4];
                            prevDirty = Rectangle.Empty;
                            needFullUpload = true;
                            visDirty = true;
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
                        _engine.Clear();

                        if (!windowHidden && !_stopping)
                        {
                            if (!prevDirty.IsEmpty)
                            {
                                ClearDibRect(dibBits, currentWidth, currentHeight, prevDirty, zeroRow);
                                PresentDibDirty(hwnd, memDc, winX, winY, currentWidth, currentHeight, prevDirty, false, ulwScratch);
                                prevDirty = Rectangle.Empty;
                            }
                            if (hwnd != IntPtr.Zero)
                                NativeMethods.ShowWindowAsync(hwnd, NativeMethods.SW_HIDE);
                            windowHidden = true;
                            lastFrameHadTrail = false;
                        }

                        // Park in deep zero-CPU idle sleep until settings/hotkey/CS2 state changes
                        ParkIdle(settings.OnlyInCs2 ? 350 : 1000);
                        continue;
                    }

                    // Overlay is active: restore window once if previously hidden
                    if (windowHidden && hwnd != IntPtr.Zero)
                    {
                        NativeMethods.ShowWindowAsync(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
                        NativeMethods.SetWindowPos(
                            hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE
                            | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER
                            | NativeMethods.SWP_ASYNCWINDOWPOS);
                        windowHidden = false;
                        needFullUpload = true;
                        visDirty = true;
                    }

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

                    bool needsRedraw = visDirty || needFullUpload || hasTrail || lastFrameHadTrail;

                    if (needsRedraw && !_stopping)
                    {
                        // Fast SIMD dirty-rect clear of ONLY previous frame's pixels (typically < 0.02 ms)
                        if (needFullUpload)
                        {
                            ClearDibRect(dibBits, currentWidth, currentHeight, new Rectangle(0, 0, currentWidth, currentHeight), zeroRow);
                        }
                        else if (!prevDirty.IsEmpty)
                        {
                            ClearDibRect(dibBits, currentWidth, currentHeight, prevDirty, zeroRow);
                        }

                        float cx = currentWidth / 2f;
                        float cy = currentHeight / 2f;
                        Rectangle currDirty = Rectangle.Empty;

                        if (hasTrail)
                        {
                            currDirty = DrawTrail(
                                dibGraphics!, snapshot, settings, cx, cy,
                                currentWidth, currentHeight, nowMs,
                                glowPen, corePen, capBrush);
                        }

                        if (settings.ShowCrosshair)
                        {
                            Rectangle crossRect = DrawCrosshair(
                                dibGraphics!, settings, cx, cy,
                                currentWidth, currentHeight,
                                crossBrush, outlineBrush);
                            currDirty = currDirty.IsEmpty
                                ? crossRect
                                : (crossRect.IsEmpty ? currDirty : Rectangle.Union(currDirty, crossRect));
                        }

                        if (!_stopping)
                        {
                            dibGraphics!.Flush();
                            Rectangle updateRect = needFullUpload
                                ? new Rectangle(0, 0, currentWidth, currentHeight)
                                : UnionNonEmpty(prevDirty, currDirty);

                            if (needFullUpload || !updateRect.IsEmpty)
                            {
                                PresentDibDirty(hwnd, memDc, winX, winY, currentWidth, currentHeight, updateRect, needFullUpload, ulwScratch);
                                needFullUpload = false;
                            }
                        }

                        prevDirty = currDirty;
                        lastFrameHadTrail = hasTrail;
                    }

                    // If no active trail is animating, park cleanly on _wakeEvent (0% CPU, 0 timer interrupts!)
                    if (!hasTrail && !lastFrameHadTrail)
                    {
                        ParkIdle(settings.OnlyInCs2 ? 400 : 1000);
                        continue;
                    }

                    // Active animation pacing to TargetFps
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
                    dibBits = IntPtr.Zero;
                    currentWidth = 0;
                    currentHeight = 0;
                    prevDirty = Rectangle.Empty;
                    needFullUpload = true;
                    Thread.Sleep(50);
                }
            }
        }
        finally
        {
            ReleaseDib(ref dibGraphics, ref dibBitmap, ref memDc, ref dibHandle, ref oldBitmap);
            if (ulwScratch != IntPtr.Zero)
                Marshal.FreeHGlobal(ulwScratch);
            if (waitTimer != IntPtr.Zero)
                NativeMethods.CloseHandle(waitTimer);
        }
    }

    private void ParkIdle(int timeoutMs)
    {
        if (_stopping)
            return;

        Volatile.Write(ref _idleWaiting, 1);

        // Re-check after setting _idleWaiting so we never miss a motion event or setting change
        bool dirtyNow;
        lock (_stateLock)
        {
            dirtyNow = _visualDirty || _geometryDirty;
        }
        if (dirtyNow || _engine.HasPendingMotion || _stopping)
        {
            Volatile.Write(ref _idleWaiting, 0);
            return;
        }

        try
        {
            _wakeEvent.WaitOne(timeoutMs);
        }
        catch (ObjectDisposedException) { }
        finally
        {
            Volatile.Write(ref _idleWaiting, 0);
        }
    }

    private static Rectangle UnionNonEmpty(Rectangle a, Rectangle b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        return Rectangle.Union(a, b);
    }

    private static void ClearDibRect(IntPtr dibBits, int dibWidth, int dibHeight, Rectangle rect, byte[] zeroRow)
    {
        if (dibBits == IntPtr.Zero || rect.IsEmpty || dibWidth <= 0 || dibHeight <= 0)
            return;

        int left = Math.Clamp(rect.Left, 0, dibWidth);
        int top = Math.Clamp(rect.Top, 0, dibHeight);
        int right = Math.Clamp(rect.Right, left, dibWidth);
        int bottom = Math.Clamp(rect.Bottom, top, dibHeight);

        int width = right - left;
        if (width <= 0 || bottom <= top)
            return;

        int stride = dibWidth * 4;
        int rowBytes = width * 4;
        int leftBytes = left * 4;

        // Top-down 32-bpp DIB: row y lives at dibBits + y * stride
        for (int y = top; y < bottom; y++)
        {
            Marshal.Copy(zeroRow, 0, dibBits + (y * stride) + leftBytes, rowBytes);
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

    private static Rectangle DrawTrail(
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
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingQuality = CompositingQuality.HighSpeed;
        g.InterpolationMode = InterpolationMode.Low;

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

        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        bool drewAnySegment = false;

        int lastIdx = points.Count - 1;
        var prevPt = points[0];

        // Vertex decimation threshold (~2.25 px) reduces GDI+ DrawLine calls 2x-4x on smooth tracking
        const float minSegSq = 5.0f;

        for (int i = 1; i <= lastIdx; i++)
        {
            var p1 = points[i];
            if (i < lastIdx)
            {
                float segDx = p1.X - prevPt.X;
                float segDy = p1.Y - prevPt.Y;
                if (segDx * segDx + segDy * segDy < minSegSq)
                    continue;
            }

            var p0 = prevPt;
            prevPt = p1;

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

            float coreWidth = Math.Max(0.75f, baseWidth * (0.35f + 0.65f * life));
            float maxStroke = coreWidth;

            // Soft outer glow pass (Flat caps eliminate bright overlapping beads at vertices)
            if (glow > 0.01f)
            {
                int glowAlpha = Math.Clamp((int)(alphaFactor * glow * 85f), 1, 255);
                float glowWidth = baseWidth * 2.8f * (0.4f + 0.6f * life);
                glowPen.Color = Color.FromArgb(glowAlpha, baseColor);
                glowPen.Width = glowWidth;
                g.DrawLine(glowPen, x0, y0, x1, y1);
                if (glowWidth > maxStroke) maxStroke = glowWidth;
            }

            // Crisp core line
            int coreAlpha = Math.Clamp((int)(alphaFactor * baseColor.A), 1, 255);
            corePen.Color = Color.FromArgb(coreAlpha, baseColor);
            corePen.Width = coreWidth;
            g.DrawLine(corePen, x0, y0, x1, y1);
            drewAnySegment = true;

            float pad = maxStroke * 0.5f + 3f;
            float segMinX = MathF.Min(x0, x1) - pad;
            float segMaxX = MathF.Max(x0, x1) + pad;
            float segMinY = MathF.Min(y0, y1) - pad;
            float segMaxY = MathF.Max(y0, y1) + pad;
            if (segMinX < minX) minX = segMinX;
            if (segMaxX > maxX) maxX = segMaxX;
            if (segMinY < minY) minY = segMinY;
            if (segMaxY > maxY) maxY = segMaxY;
        }

        // Smooth rounded head cap at crosshair center matching core line alpha and width
        if (drewAnySegment)
        {
            var newest = points[lastIdx];
            float headLife = 1f - (float)((nowMs - newest.TimestampMs) / duration);
            float headAlphaFactor = headLife * headLife;
            if (headAlphaFactor > 0.01f)
            {
                float r = Math.Max(0.75f, baseWidth * (0.35f + 0.65f * headLife)) * 0.5f;
                float hx = cx + newest.X;
                float hy = cy + newest.Y;
                capBrush.Color = Color.FromArgb(Math.Clamp((int)(headAlphaFactor * baseColor.A), 1, 255), baseColor);
                g.FillEllipse(capBrush, hx - r, hy - r, r * 2f, r * 2f);

                float pad = r + 3f;
                if (hx - pad < minX) minX = hx - pad;
                if (hx + pad > maxX) maxX = hx + pad;
                if (hy - pad < minY) minY = hy - pad;
                if (hy + pad > maxY) maxY = hy + pad;
            }
        }

        if (!drewAnySegment)
            return Rectangle.Empty;

        int left = Math.Clamp((int)MathF.Floor(minX), 0, canvasWidth);
        int top = Math.Clamp((int)MathF.Floor(minY), 0, canvasHeight);
        int right = Math.Clamp((int)MathF.Ceiling(maxX), left, canvasWidth);
        int bottom = Math.Clamp((int)MathF.Ceiling(maxY), top, canvasHeight);
        return (right > left && bottom > top)
            ? Rectangle.FromLTRB(left, top, right, bottom)
            : Rectangle.Empty;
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

    private static Rectangle DrawCrosshair(
        Graphics g,
        AppSettings settings,
        float cx,
        float cy,
        int canvasWidth,
        int canvasHeight,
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

        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        bool drew = false;

        void DrawRect(int x, int y, int w, int h)
        {
            int bx = x, by = y, bw = w, bh = h;
            if (settings.CrosshairOutline)
            {
                g.FillRectangle(outlineBrush, x - 1, y - 1, w + 2, h + 2);
                bx = x - 1; by = y - 1; bw = w + 2; bh = h + 2;
            }
            g.FillRectangle(crossBrush, x, y, w, h);

            if (bx < minX) minX = bx;
            if (by < minY) minY = by;
            if (bx + bw > maxX) maxX = bx + bw;
            if (by + bh > maxY) maxY = by + bh;
            drew = true;
        }

        if (len > 0)
        {
            DrawRect(icx - gap - len, icy - halfThick, len, thick);
            DrawRect(icx + gap, icy - halfThick, len, thick);
            DrawRect(icx - halfThick, icy - gap - len, thick, len);
            DrawRect(icx - halfThick, icy + gap, thick, len);
        }

        if (settings.CrosshairDot)
        {
            DrawRect(icx - halfThick, icy - halfThick, thick, thick);
        }

        if (!drew)
            return Rectangle.Empty;

        int left = Math.Clamp(minX - 1, 0, canvasWidth);
        int top = Math.Clamp(minY - 1, 0, canvasHeight);
        int right = Math.Clamp(maxX + 1, left, canvasWidth);
        int bottom = Math.Clamp(maxY + 1, top, canvasHeight);
        return (right > left && bottom > top)
            ? Rectangle.FromLTRB(left, top, right, bottom)
            : Rectangle.Empty;
    }

    private static bool CreateDib(
        int width,
        int height,
        out IntPtr memDc,
        out IntPtr dibHandle,
        out IntPtr oldBitmap,
        out IntPtr dibBits,
        out Bitmap? bitmap,
        out Graphics? graphics)
    {
        memDc = IntPtr.Zero;
        dibHandle = IntPtr.Zero;
        oldBitmap = IntPtr.Zero;
        dibBits = IntPtr.Zero;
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
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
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
                out dibBits,
                IntPtr.Zero,
                0);

            if (dibHandle == IntPtr.Zero || dibBits == IntPtr.Zero)
            {
                NativeMethods.DeleteDC(memDc);
                memDc = IntPtr.Zero;
                dibBits = IntPtr.Zero;
                return false;
            }

            oldBitmap = NativeMethods.SelectObject(memDc, dibHandle);
            bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, dibBits);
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

    private static void PresentDibDirty(
        IntPtr hwnd,
        IntPtr memDc,
        int x,
        int y,
        int width,
        int height,
        Rectangle dirtyRect,
        bool fullUpload,
        IntPtr ulwScratch)
    {
        if (hwnd == IntPtr.Zero || memDc == IntPtr.Zero)
            return;

        // Always populate pptDst & psize: Windows DWM silently ignores prcDirty updates when psize is NULL.
        Marshal.WriteInt32(ulwScratch, 0, x);
        Marshal.WriteInt32(ulwScratch, 4, y);
        Marshal.WriteInt32(ulwScratch, 8, width);
        Marshal.WriteInt32(ulwScratch, 12, height);

        if (!fullUpload)
        {
            Marshal.WriteInt32(ulwScratch, 32, dirtyRect.Left);
            Marshal.WriteInt32(ulwScratch, 36, dirtyRect.Top);
            Marshal.WriteInt32(ulwScratch, 40, dirtyRect.Right);
            Marshal.WriteInt32(ulwScratch, 44, dirtyRect.Bottom);
        }

        var info = new NativeMethods.UPDATELAYEREDWINDOWINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.UPDATELAYEREDWINDOWINFO>(),
            hdcDst = IntPtr.Zero,
            pptDst = ulwScratch,
            psize = ulwScratch + 8,
            hdcSrc = memDc,
            pptSrc = ulwScratch + 16,
            crKey = 0,
            pblend = ulwScratch + 24,
            dwFlags = NativeMethods.ULW_ALPHA,
            prcDirty = fullUpload ? IntPtr.Zero : ulwScratch + 32
        };

        if (!NativeMethods.UpdateLayeredWindowIndirect(hwnd, in info))
        {
            // Fallback to full UpdateLayeredWindow if compositor rejects dirty rect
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
                hwnd, IntPtr.Zero, in topPos, in winSize, memDc, in srcPt, 0, in blend, NativeMethods.ULW_ALPHA);
        }
    }

    /// <summary>
    /// Non-blocking immediate stop and hide.
    /// </summary>
    public void HideInstant()
    {
        _stopping = true;
        WakeRenderLoop();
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
        _engine.MotionWakeCallback = null;
        WakeRenderLoop();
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
            StopRenderThread(250);
            if (_renderThread is null || !_renderThread.IsAlive)
            {
                _wakeEvent.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
