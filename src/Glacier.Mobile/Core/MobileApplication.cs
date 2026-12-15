namespace Glacier.Mobile.Core;

using System;
using System.Diagnostics;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;

/// <summary>
/// Root mobile application orchestrator managing lifecycle, 120Hz VSync frame pumping,
/// dirty-tree idle frame skipping, safe-area metric updates, accessibility tree export,
/// and lock-free SPSC touch dispatch with gesture-arena disambiguation.
/// </summary>
public abstract class MobileApplication : IDisposable
{
    private readonly SemanticsTreeBuilder _semanticsBuilder = new();
    private bool _disposed;
    private bool _isRunning;
    private bool _needsRender = true;

    public DisplayMetrics Metrics { get; private set; }
    public ICompositor Compositor { get; private set; }
    public TouchDispatcher TouchDispatcher { get; } = new();
    public PointerCaptureTable PointerCaptures { get; } = new();
    public GestureArena Arena { get; } = new();
    public TouchRingBuffer TouchQueue { get; } = new(1024);
    public MobileView? RootView { get; protected set; }
    public bool IsRunning => _isRunning;
    public long FrameCount { get; private set; }
    public long RenderedFrameCount { get; private set; }
    public long SkippedIdleFrameCount { get; private set; }
    public bool SkipIdleFrames { get; set; } = true;
    public ISemanticsBridge? SemanticsBridge { get; set; }

    public event Action? Started;
    public event Action? Paused;
    public event Action? Resumed;
    public event Action? Stopped;
    public event Action<DisplayMetrics>? DisplayMetricsChanged;

    protected MobileApplication(DisplayMetrics? metrics = null, ICompositor? compositor = null)
    {
        Metrics = metrics ?? DisplayMetrics.DefaultPhone;
        Compositor = compositor ?? new HeadlessCompositor((int)Metrics.Width, (int)Metrics.Height);
    }

    /// <summary>
    /// Declarative factory method constructing the mobile visual tree hierarchy.
    /// </summary>
    protected abstract MobileView Build();

    /// <summary>
    /// Initializes and starts the application runtime.
    /// </summary>
    public virtual void Start()
    {
        RootView = Build();
        _needsRender = true;
        _isRunning = true;
        Started?.Invoke();
    }

    /// <summary>
    /// Updates runtime display metrics (orientation, safe-area/IME insets, dynamic refresh rate),
    /// resizes the underlying swapchain, and marks the visual tree for re-layout.
    /// </summary>
    public void UpdateDisplayMetrics(DisplayMetrics updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        Metrics = updated;
        Compositor.Swapchain?.Resize((int)MathF.Max(1f, updated.Width), (int)MathF.Max(1f, updated.Height), updated.ScaleFactor);
        RootView?.InvalidateMeasure();
        _needsRender = true;
        DisplayMetricsChanged?.Invoke(updated);
    }

    public void RequestRedraw()
    {
        _needsRender = true;
    }

    public bool EnqueueTouch(in TouchSnapshot snapshot)
    {
        return TouchQueue.TryEnqueue(snapshot);
    }

    public bool EnqueueTouch(int pointerId, float x, float y, TouchPhase phase)
    {
        return TouchQueue.TryEnqueue(new TouchSnapshot(Stopwatch.GetTimestamp(), pointerId, x, y, phase));
    }

    public void ProcessQueuedTouches()
    {
        Span<TouchSnapshot> batch = stackalloc TouchSnapshot[64];
        int read;
        while ((read = TouchQueue.Drain(batch)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                ref readonly var s = ref batch[i];
                var evt = new TouchEvent(s.Timestamp, s.PointerId, s.X, s.Y, s.Phase, s.Pressure, s.ToolType, s.Flags);
                DispatchTouch(in evt);
            }
        }
    }

    public void DispatchTouch(in TouchEvent touch)
    {
        TouchDispatcher.Dispatch(in touch);

        if (RootView != null)
        {
            MobileView? target;
            if (touch.Phase == TouchPhase.Began)
            {
                target = RootView.HitTest(touch.X, touch.Y);
                if (target != null)
                {
                    PointerCaptures.Capture(touch.PointerId, target);
                }
            }
            else
            {
                target = PointerCaptures.GetCaptured(touch.PointerId) ?? RootView.HitTest(touch.X, touch.Y);
            }

            target?.ProcessTouchWithArena(in touch, Arena);
            _needsRender = true;

            if (touch.Phase == TouchPhase.Ended || touch.Phase == TouchPhase.Cancelled)
            {
                PointerCaptures.Release(touch.PointerId);
                Arena.Release(touch.PointerId);
            }
        }
    }

    /// <summary>
    /// Steps input, kinetic/spring animations, and dirty-tracked compositing for a discrete frame.
    /// </summary>
    public void Step(float dt)
    {
        ProcessQueuedTouches();
        if (dt > 0f)
        {
            RootView?.Update(dt);
        }

        FrameCount++;

        bool shouldRender = !SkipIdleFrames ||
                            _needsRender ||
                            (RootView != null && (RootView.IsMeasureDirty || RootView.IsRenderDirty || RootView.HasActiveAnimations));

        if (shouldRender)
        {
            RenderFrame();
            _needsRender = false;
        }
        else
        {
            SkippedIdleFrameCount++;
        }
    }

    /// <summary>
    /// Renders the current visual tree into the compositor and optionally publishes updated accessibility semantics.
    /// </summary>
    public void RenderFrame()
    {
        if (RootView == null) return;

        Compositor.BeginFrame();
        Compositor.RenderTree(RootView, Metrics.Width, Metrics.Height);
        Compositor.EndFrame();
        RenderedFrameCount++;

        if (SemanticsBridge != null)
        {
            SemanticsBridge.PublishTree(BuildSemanticsTree());
        }
    }

    public SemanticsTree BuildSemanticsTree()
    {
        _semanticsBuilder.Clear();
        RootView?.CollectSemantics(_semanticsBuilder, parentId: 0);
        return _semanticsBuilder.Build();
    }

    public virtual void Pause()
    {
        _isRunning = false;
        Paused?.Invoke();
    }

    public virtual void Resume()
    {
        _isRunning = true;
        _needsRender = true;
        Resumed?.Invoke();
    }

    public virtual void Stop()
    {
        _isRunning = false;
        Stopped?.Invoke();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Stop();
            PointerCaptures.Clear();
            Arena.Clear();
            TouchQueue.Clear();
            DisposeVisualTree(RootView);
            RootView = null;
            Compositor.Dispose();
            SemanticsBridge?.Dispose();
            _disposed = true;
        }
    }

    private static void DisposeVisualTree(MobileView? view)
    {
        if (view == null) return;

        int childCount = view.VisualChildCount;
        for (int i = 0; i < childCount; i++)
        {
            DisposeVisualTree(view.GetVisualChild(i));
        }

        if (view is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
