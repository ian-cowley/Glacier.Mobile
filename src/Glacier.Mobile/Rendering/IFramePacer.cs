namespace Glacier.Mobile.Rendering;

using System;
using System.Diagnostics;

/// <summary>
/// VSync frame timing payload emitted by an <see cref="IFramePacer"/>.
/// </summary>
public readonly record struct FrameTickInfo(
    long FrameTimeNanos,
    long DeadlineNanos,
    float DeltaSeconds,
    float RefreshRateHz);

/// <summary>
/// Platform VSync frame pacing contract for 60/120Hz ProMotion and Android Choreographer loops.
/// </summary>
public interface IFramePacer : IDisposable
{
    bool IsRunning { get; }
    float TargetRefreshRateHz { get; }
    event Action<FrameTickInfo>? FrameTick;

    void Start();
    void Stop();
    void SetPreferredRefreshRateRange(float minHz, float maxHz);
}

/// <summary>
/// Deterministic portable frame pacer for headless CI tests and manual step simulation.
/// </summary>
public sealed class FixedStepFramePacer : IFramePacer
{
    private long _lastTimestamp;
    private float _minHz = 60f;
    private float _maxHz = 120f;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public float TargetRefreshRateHz => _maxHz;
    public event Action<FrameTickInfo>? FrameTick;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsRunning = true;
        _lastTimestamp = Stopwatch.GetTimestamp();
    }

    public void Stop()
    {
        IsRunning = false;
    }

    public void SetPreferredRefreshRateRange(float minHz, float maxHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minHz);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHz, minHz);
        _minHz = minHz;
        _maxHz = maxHz;
    }

    /// <summary>
    /// Emits a deterministic VSync frame tick with an explicit delta step.
    /// </summary>
    public void StepManual(float? deltaSeconds = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsRunning) return;

        float dt = deltaSeconds ?? (1.0f / _maxHz);
        long nowTs = Stopwatch.GetTimestamp();
        long frameNanos = (long)(nowTs * (1_000_000_000.0 / Stopwatch.Frequency));
        long deadlineNanos = frameNanos + (long)(1_000_000_000.0 / _maxHz);
        _lastTimestamp = nowTs;

        FrameTick?.Invoke(new FrameTickInfo(frameNanos, deadlineNanos, dt, _maxHz));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsRunning = false;
    }
}
