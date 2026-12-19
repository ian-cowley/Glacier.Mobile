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
    private int _callbackPending;
    private int _handleFreed;
    private int _generation;
    private float _minHz = 60f;
    private float _maxHz = 120f;
    private int _isRunning;
    private int _disposed;

    public bool IsRunning => System.Threading.Volatile.Read(ref _isRunning) != 0;
    public float TargetRefreshRateHz => _maxHz;
    public event Action<FrameTickInfo>? FrameTick;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(System.Threading.Volatile.Read(ref _disposed) != 0, this);
        if (System.Threading.Interlocked.Exchange(ref _isRunning, 1) != 0) return;

        _choreographer = AChoreographer_getInstance();
        if (_choreographer == IntPtr.Zero)
        {
            System.Threading.Volatile.Write(ref _isRunning, 0);
            throw new InvalidOperationException("AChoreographer_getInstance returned IntPtr.Zero (must be called on a Looper thread).");
        }

        if (!_selfHandle.IsAllocated)
        {
            _selfHandle = GCHandle.Alloc(this, GCHandleType.Normal);
            System.Threading.Volatile.Write(ref _handleFreed, 0);
        }

        _lastFrameTimeNanos = 0;
        System.Threading.Interlocked.Increment(ref _generation);
        if (System.Threading.Interlocked.CompareExchange(ref _callbackPending, 1, 0) == 0)
        {
            AChoreographer_postFrameCallback64(_choreographer, &OnFrameCallback, GCHandle.ToIntPtr(_selfHandle));
        }
    }

    public void Stop()
    {
        System.Threading.Volatile.Write(ref _isRunning, 0);
    }

    public void SetPreferredRefreshRateRange(float minHz, float maxHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minHz);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHz, minHz);
        _minHz = minHz;
        _maxHz = maxHz;
    }

    private void FreeSelfHandleOnce()
    {
        if (System.Threading.Interlocked.Exchange(ref _handleFreed, 1) == 0 && _selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnFrameCallback(long frameTimeNanos, IntPtr data)
    {
        if (data == IntPtr.Zero) return;
        var handle = GCHandle.FromIntPtr(data);
        if (handle.Target is not AndroidChoreographerPacer pacer)
            return;

        if (System.Threading.Volatile.Read(ref pacer._isRunning) == 0 ||
            System.Threading.Volatile.Read(ref pacer._disposed) != 0)
        {
            System.Threading.Volatile.Write(ref pacer._callbackPending, 0);
            if (System.Threading.Volatile.Read(ref pacer._disposed) != 0)
                pacer.FreeSelfHandleOnce();
            return;
        }

        int genAtStart = System.Threading.Volatile.Read(ref pacer._generation);
        float dt = pacer._lastFrameTimeNanos > 0
            ? (float)((frameTimeNanos - pacer._lastFrameTimeNanos) * 1e-9)
            : 1.0f / pacer._maxHz;
        pacer._lastFrameTimeNanos = frameTimeNanos;

        long deadline = frameTimeNanos + (long)(1_000_000_000.0 / pacer._maxHz);
        pacer.FrameTick?.Invoke(new FrameTickInfo(frameTimeNanos, deadline, dt, pacer._maxHz));

        if (System.Threading.Volatile.Read(ref pacer._isRunning) != 0 &&
            System.Threading.Volatile.Read(ref pacer._disposed) == 0 &&
            System.Threading.Volatile.Read(ref pacer._generation) == genAtStart)
        {
            // Keep _callbackPending == 1 across the re-post so Dispose() never frees mid-callback.
            AChoreographer_postFrameCallback64(pacer._choreographer, &OnFrameCallback, data);
        }
        else
        {
            System.Threading.Volatile.Write(ref pacer._callbackPending, 0);
            if (System.Threading.Volatile.Read(ref pacer._disposed) != 0)
                pacer.FreeSelfHandleOnce();
        }
    }

    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;
        System.Threading.Volatile.Write(ref _isRunning, 0);
        // Free immediately only when no callback is pending/executing.
        // Otherwise OnFrameCallback calls FreeSelfHandleOnce() after clearing _callbackPending.
        if (System.Threading.Volatile.Read(ref _callbackPending) == 0)
            FreeSelfHandleOnce();
    }
}
#endif
