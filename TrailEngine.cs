using System.Diagnostics;

namespace CrosshairTrailOverlay;

public readonly record struct TrailPoint(float X, float Y, double TimestampMs);

/// <summary>
/// Screen-space relative mouse trail engine:
/// stores historical trail points relative to the crosshair center (0, 0) and shifts them
/// by (-moveX, -moveY) on every raw mouse delta.
/// Unlike 3D spherical rotation, this scales linearly at any TrailScaleMultiplier (up to 8x)
/// with zero 180°/360° wrap-around, no behind-camera clipping, and no spontaneous roll/twisting.
/// </summary>
public sealed class TrailEngine
{
    private const int Capacity = 4096;

    private readonly object _lock = new();
    private readonly TrailPoint[] _ring = new TrailPoint[Capacity];
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _head;
    private int _count;
    private int _pendingDx;
    private int _pendingDy;

    /// <summary>
    /// Optional ultra-low-overhead callback to wake an idle render loop on first mouse motion.
    /// </summary>
    public Action? MotionWakeCallback { get; set; }

    public bool HasPendingMotion =>
        Volatile.Read(ref _pendingDx) != 0 || Volatile.Read(ref _pendingDy) != 0;

    public void AddRawDelta(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
            return;

        // Lock-free accumulation so 1000-8000 Hz mouse packets never contend with the render thread
        if (dx != 0) Interlocked.Add(ref _pendingDx, dx);
        if (dy != 0) Interlocked.Add(ref _pendingDy, dy);
        MotionWakeCallback?.Invoke();
    }

    public void Clear()
    {
        Interlocked.Exchange(ref _pendingDx, 0);
        Interlocked.Exchange(ref _pendingDy, 0);
        lock (_lock)
        {
            _head = 0;
            _count = 0;
        }
    }

    public void UpdateAndSnapshot(
        AppSettings settings,
        int screenWidth,
        int screenHeight,
        List<TrailPoint> outputBuffer,
        out double nowMs)
    {
        nowMs = _clock.Elapsed.TotalMilliseconds;
        double durationMs = settings.TrailDurationMs;

        float safeHeight = Math.Max(360, screenHeight);
        float safeWidth = Math.Max(480, screenWidth);
        float focalPx = safeHeight * (2f / 3f);

        float pxPerCount = settings.MYaw * (MathF.PI / 180f) * settings.Cs2Sensitivity * focalPx * settings.TrailScaleMultiplier;
        float stretchFactorX = 1f;
        if (settings.Stretched4By3)
        {
            float displayAspect = safeWidth / safeHeight;
            stretchFactorX = Math.Clamp(displayAspect / (4f / 3f), 1f, 2.5f);
        }

        int dx = Interlocked.Exchange(ref _pendingDx, 0);
        int dy = Interlocked.Exchange(ref _pendingDy, 0);

        float moveX = dx * pxPerCount * stretchFactorX;
        float moveY = dy * pxPerCount * settings.VerticalScale;

        lock (_lock)
        {
            if (moveX != 0f || moveY != 0f)
            {
                if (_count == 0)
                {
                    PushPoint(new TrailPoint(-moveX, -moveY, nowMs));
                }
                else
                {
                    for (int i = 0; i < _count; i++)
                    {
                        int idx = (_head + i) % Capacity;
                        var pt = _ring[idx];
                        _ring[idx] = new TrailPoint(pt.X - moveX, pt.Y - moveY, pt.TimestampMs);
                    }
                }

                // Current crosshair center is always (0, 0)
                PushPoint(new TrailPoint(0f, 0f, nowMs));
            }

            double cutoff = nowMs - durationMs;
            while (_count > 0 && _ring[_head].TimestampMs < cutoff)
            {
                _head = (_head + 1) % Capacity;
                _count--;
            }

            outputBuffer.Clear();
            for (int i = 0; i < _count; i++)
            {
                outputBuffer.Add(_ring[(_head + i) % Capacity]);
            }
        }
    }

    private void PushPoint(TrailPoint point)
    {
        if (_count == Capacity)
        {
            _head = (_head + 1) % Capacity;
            _count--;
        }

        int tail = (_head + _count) % Capacity;
        _ring[tail] = point;
        _count++;
    }
}
