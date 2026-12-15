#if ANDROID
namespace Glacier.Mobile.Platforms.Android;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glacier.Mobile.Rendering;

/// <summary>
/// Native Android NDK <c>AChoreographer</c> 120Hz frame pacer via <c>[LibraryImport("libandroid.so")]</c>
/// and <c>[UnmanagedCallersOnly]</c> callback without JNI roundtrips.
/// </summary>
public sealed unsafe partial class AndroidChoreographerPacer : IFramePacer
{
    private const string AndroidLib = "libandroid.so";

    [LibraryImport(AndroidLib)]
    private static partial IntPtr AChoreographer_getInstance();

    [LibraryImport(AndroidLib)]
    private static partial void AChoreographer_postFrameCallback64(
        IntPtr choreographer,
        delegate* unmanaged[Cdecl]<long, IntPtr, void> callback,
        IntPtr data);

    private IntPtr _choreographer;
    private GCHandle _selfHandle;
    private long _lastFrameTimeNanos;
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

        _choreographer = AChoreographer_getInstance();
        if (_choreographer == IntPtr.Zero)
            throw new InvalidOperationException("AChoreographer_getInstance returned IntPtr.Zero (must be called on a Looper thread).");

        if (!_selfHandle.IsAllocated)
            _selfHandle = GCHandle.Alloc(this, GCHandleType.Normal);

        IsRunning = true;
        _lastFrameTimeNanos = 0;
        AChoreographer_postFrameCallback64(_choreographer, &OnFrameCallback, GCHandle.ToIntPtr(_selfHandle));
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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnFrameCallback(long frameTimeNanos, IntPtr data)
    {
        if (data == IntPtr.Zero) return;
        var handle = GCHandle.FromIntPtr(data);
        if (handle.Target is not AndroidChoreographerPacer pacer || !pacer.IsRunning || pacer._disposed)
            return;

        float dt = pacer._lastFrameTimeNanos > 0
            ? (float)((frameTimeNanos - pacer._lastFrameTimeNanos) * 1e-9)
            : 1.0f / pacer._maxHz;
        pacer._lastFrameTimeNanos = frameTimeNanos;

        long deadline = frameTimeNanos + (long)(1_000_000_000.0 / pacer._maxHz);
        pacer.FrameTick?.Invoke(new FrameTickInfo(frameTimeNanos, deadline, dt, pacer._maxHz));

        if (pacer.IsRunning && !pacer._disposed)
        {
            AChoreographer_postFrameCallback64(pacer._choreographer, &OnFrameCallback, data);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsRunning = false;
        if (_selfHandle.IsAllocated)
            _selfHandle.Free();
    }
}
#endif
