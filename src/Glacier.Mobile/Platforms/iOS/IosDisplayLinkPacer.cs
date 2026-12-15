#if IOS || MACCATALYST
namespace Glacier.Mobile.Platforms.iOS;

using System;
using System.Runtime.InteropServices;
using CoreAnimation;
using Foundation;
using Glacier.Mobile.Rendering;

/// <summary>
/// Apple ProMotion (10–120Hz VRR) <c>CADisplayLink</c> frame pacer for iOS and Mac Catalyst.
/// Requires <c>CADisableMinimumFrameDurationOnPhone = true</c> in <c>Info.plist</c> for 120Hz on iPhone.
/// </summary>
public sealed class IosDisplayLinkPacer : IFramePacer
{
    private CADisplayLink? _displayLink;
    private double _lastTimestamp;
    private float _minHz = 60f;
    private float _maxHz = 120f;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public float TargetRefreshRateHz => _maxHz;
    public event Action<FrameTickInfo>? FrameTick;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning) return;

        _displayLink = CADisplayLink.Create(OnDisplayLink);
        ApplyFrameRateRange();
        _displayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
        _lastTimestamp = 0;
        IsRunning = true;
    }

    public void Stop()
    {
        IsRunning = false;
        _displayLink?.Invalidate();
        _displayLink?.Dispose();
        _displayLink = null;
    }

    public void SetPreferredRefreshRateRange(float minHz, float maxHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minHz);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHz, minHz);
        _minHz = minHz;
        _maxHz = maxHz;
        ApplyFrameRateRange();
    }

    private void ApplyFrameRateRange()
    {
        if (_displayLink == null) return;
        if (OperatingSystem.IsIOSVersionAtLeast(15, 0) || OperatingSystem.IsMacCatalystVersionAtLeast(15, 0))
        {
            _displayLink.PreferredFrameRateRange = new CAFrameRateRange
            {
                Minimum = _minHz,
                Maximum = _maxHz,
                Preferred = _maxHz
            };
        }
    }

    private void OnDisplayLink()
    {
        if (_displayLink == null || !IsRunning || _disposed) return;

        double ts = _displayLink.Timestamp;
        double targetTs = _displayLink.TargetTimestamp;
        float dt = _lastTimestamp > 0 ? (float)Math.Max(1e-5, ts - _lastTimestamp) : (1.0f / _maxHz);
        _lastTimestamp = ts;

        long frameNanos = (long)(ts * 1_000_000_000.0);
        long deadlineNanos = (long)(targetTs * 1_000_000_000.0);
        FrameTick?.Invoke(new FrameTickInfo(frameNanos, deadlineNanos, dt, _maxHz));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
#endif
