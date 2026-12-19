namespace Glacier.Mobile.UI.Layouts;

using System;
using System.Runtime.InteropServices;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Animation;
using SkiaSharp;

public enum ScrollAxis : byte
{
    Vertical,
    Horizontal,
    Both
}

/// <summary>
/// Kinetic scrollable viewport delivering 120Hz flick scrolling with SIMD inertial physics,
/// optional horizontal scrolling, rubber-band overscroll bounce, and smooth spring scroll-to targets.
/// </summary>
public class ScrollView : MobileView
{
    private readonly PanGestureRecognizer _panRecognizer;
    private readonly SpringAnimation _bounceSpringX = new();
    private readonly SpringAnimation _bounceSpringY = new();
    private float _scrollVelocityX;
    private float _scrollVelocityY;
    private float _scrollOffsetX;
    private float _scrollOffsetY;
    private float _rawOverscrollX;
    private float _rawOverscrollY;
    private bool _isDragging;

    private MobileView? _content;
    public MobileView? Content
    {
        get => _content;
        set
        {
            if (_content != null) _content.Parent = null;
            _content = value;
            if (_content != null) _content.Parent = this;
            InvalidateMeasure();
        }
    }

    public ScrollAxis Axis { get; set; } = ScrollAxis.Vertical;
    public bool EnableOverscrollBounce { get; set; }
    public bool ShowScrollBars { get; set; } = true;
    public float ScrollOffsetX => _scrollOffsetX;
    public float ScrollOffsetY => _scrollOffsetY;
    public float MaxScrollX { get; protected set; }
    public float MaxScrollY { get; protected set; }
    public float Friction { get; set; } = 0.92f; // Damping per 120Hz frame

    protected internal override int VisualChildCount => _content != null ? 1 : 0;
    protected internal override MobileView GetVisualChild(int index)
        => index == 0 && _content != null ? _content : throw new ArgumentOutOfRangeException(nameof(index));

    protected internal override bool HasActiveAnimations =>
        MathF.Abs(_scrollVelocityX) > GestureKernels.VelocityEpsilon ||
        MathF.Abs(_scrollVelocityY) > GestureKernels.VelocityEpsilon ||
        _bounceSpringX.IsActive ||
        _bounceSpringY.IsActive ||
        (_content?.HasActiveAnimations ?? false);

    public ScrollView()
    {
        AccessibilityRole = SemanticsRole.List;
        _panRecognizer = new PanGestureRecognizer();
        _panRecognizer.StateChanged += OnPanStateChanged;
        GestureRecognizers.Add(_panRecognizer);
    }

    public void ScrollTo(float x, float y, bool animated = false)
    {
        float tx = Axis is ScrollAxis.Horizontal or ScrollAxis.Both ? Math.Clamp(x, 0f, MaxScrollX) : 0f;
        float ty = Axis is ScrollAxis.Vertical or ScrollAxis.Both ? Math.Clamp(y, 0f, MaxScrollY) : 0f;

        if (!animated)
        {
            _scrollOffsetX = tx;
            _scrollOffsetY = ty;
            _scrollVelocityX = 0f;
            _scrollVelocityY = 0f;
            _bounceSpringX.SetImmediate(tx);
            _bounceSpringY.SetImmediate(ty);
        }
        else
        {
            _scrollVelocityX = 0f;
            _scrollVelocityY = 0f;
            _bounceSpringX.SetImmediate(_scrollOffsetX);
            _bounceSpringY.SetImmediate(_scrollOffsetY);
            _bounceSpringX.AnimateTo(tx);
            _bounceSpringY.AnimateTo(ty);
        }
        InvalidateRender();
    }

    protected virtual void OnScrolled(float offsetX, float offsetY) { }

    private void OnPanStateChanged(PanGestureRecognizer pan)
    {
        if (pan.State == GestureState.Began || pan.State == GestureState.Changed)
        {
            _isDragging = true;
            _scrollVelocityX = 0f;
            _scrollVelocityY = 0f;
            _bounceSpringX.SetImmediate(_scrollOffsetX);
            _bounceSpringY.SetImmediate(_scrollOffsetY);

            if (Axis is ScrollAxis.Horizontal or ScrollAxis.Both)
                ApplyDragDelta(pan.DeltaX, ref _scrollOffsetX, ref _rawOverscrollX, MaxScrollX, ActualWidth);
            if (Axis is ScrollAxis.Vertical or ScrollAxis.Both)
                ApplyDragDelta(pan.DeltaY, ref _scrollOffsetY, ref _rawOverscrollY, MaxScrollY, ActualHeight);

            OnScrolled(_scrollOffsetX, _scrollOffsetY);
            InvalidateRender();
        }
        else if (pan.State == GestureState.Ended || pan.State == GestureState.Cancelled)
        {
            _isDragging = false;
            if (Axis is ScrollAxis.Horizontal or ScrollAxis.Both)
                _scrollVelocityX = -pan.VelocityX;
            if (Axis is ScrollAxis.Vertical or ScrollAxis.Both)
                _scrollVelocityY = -pan.VelocityY;

            TriggerSnapBackIfOverscrolled();
            InvalidateRender();
        }
    }

    private void ApplyDragDelta(float delta, ref float offset, ref float rawOverscroll, float maxScroll, float viewportDim)
    {
        if (!EnableOverscrollBounce)
        {
            offset = Math.Clamp(offset - delta, 0f, maxScroll);
            return;
        }

        float candidate = offset - delta;
        if (candidate < 0f)
        {
            rawOverscroll = candidate;
            offset = GestureKernels.ComputeRubberBandOffset(rawOverscroll, MathF.Max(1f, viewportDim));
        }
        else if (candidate > maxScroll)
        {
            rawOverscroll = candidate - maxScroll;
            offset = maxScroll + GestureKernels.ComputeRubberBandOffset(rawOverscroll, MathF.Max(1f, viewportDim));
        }
        else
        {
            rawOverscroll = 0f;
            offset = candidate;
        }
    }

    private void TriggerSnapBackIfOverscrolled()
    {
        if (!EnableOverscrollBounce) return;
        if (_scrollOffsetY < 0f || _scrollOffsetY > MaxScrollY)
        {
            float targetY = Math.Clamp(_scrollOffsetY, 0f, MaxScrollY);
            _bounceSpringY.SetImmediate(_scrollOffsetY);
            _bounceSpringY.AnimateTo(targetY, _scrollVelocityY * 0.25f);
            _scrollVelocityY = 0f;
        }
        if (_scrollOffsetX < 0f || _scrollOffsetX > MaxScrollX)
        {
            float targetX = Math.Clamp(_scrollOffsetX, 0f, MaxScrollX);
            _bounceSpringX.SetImmediate(_scrollOffsetX);
            _bounceSpringX.AnimateTo(targetX, _scrollVelocityX * 0.25f);
            _scrollVelocityX = 0f;
        }
    }

    public override void Update(float dt)
    {
        UpdatePhysics(dt);
        _content?.Update(dt);
    }

    /// <summary>
    /// Updates kinetic inertial scrolling and overscroll spring physics for a single animation frame.
    /// </summary>
    public void UpdatePhysics(float dt)
    {
        if (dt <= 0f) return;

        bool moved = false;

        if (!_isDragging)
        {
            if (_bounceSpringY.IsActive && _bounceSpringY.Step(dt))
            {
                _scrollOffsetY = _bounceSpringY.Value;
                moved = true;
            }
            else if (_bounceSpringY.IsActive)
            {
                _scrollOffsetY = _bounceSpringY.Value;
                moved = true;
            }
            else if (MathF.Abs(_scrollVelocityY) > GestureKernels.VelocityEpsilon)
            {
                _scrollOffsetY += _scrollVelocityY * dt;
                ClampOrBounce(ref _scrollOffsetY, ref _scrollVelocityY, _bounceSpringY, MaxScrollY);
                GestureKernels.ApplyInertiaDamping(
                    MemoryMarshal.CreateSpan(ref _scrollVelocityY, 1),
                    MathF.Pow(Friction, dt * 120.0f));
                moved = true;
            }

            if (_bounceSpringX.IsActive && _bounceSpringX.Step(dt))
            {
                _scrollOffsetX = _bounceSpringX.Value;
                moved = true;
            }
            else if (_bounceSpringX.IsActive)
            {
                _scrollOffsetX = _bounceSpringX.Value;
                moved = true;
            }
            else if (MathF.Abs(_scrollVelocityX) > GestureKernels.VelocityEpsilon)
            {
                _scrollOffsetX += _scrollVelocityX * dt;
                ClampOrBounce(ref _scrollOffsetX, ref _scrollVelocityX, _bounceSpringX, MaxScrollX);
                GestureKernels.ApplyInertiaDamping(
                    MemoryMarshal.CreateSpan(ref _scrollVelocityX, 1),
                    MathF.Pow(Friction, dt * 120.0f));
                moved = true;
            }
        }

        if (moved)
        {
            OnScrolled(_scrollOffsetX, _scrollOffsetY);
            InvalidateRender();
        }
    }

    private void ClampOrBounce(ref float offset, ref float velocity, SpringAnimation spring, float maxScroll)
    {
        if (!EnableOverscrollBounce)
        {
            offset = Math.Clamp(offset, 0f, maxScroll);
            return;
        }

        if (offset < 0f || offset > maxScroll)
        {
            float target = Math.Clamp(offset, 0f, maxScroll);
            spring.SetImmediate(offset);
            spring.AnimateTo(target, velocity * 0.25f);
            velocity = 0f;
        }
    }

    /// <summary>
    /// Applies SIMD-accelerated inertial damping across a batch of scroll velocities.
    /// </summary>
    public static void UpdatePhysicsBatch(Span<float> velocities, float dt, float friction = 0.92f)
    {
        if (dt <= 0f || velocities.IsEmpty) return;
        GestureKernels.ApplyInertiaDamping(velocities, MathF.Pow(friction, dt * 120.0f));
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);

        if (_content != null)
        {
            float cw = Axis is ScrollAxis.Horizontal or ScrollAxis.Both ? float.PositiveInfinity : ActualWidth;
            float ch = Axis is ScrollAxis.Vertical or ScrollAxis.Both ? float.PositiveInfinity : ActualHeight;
            _content.Measure(cw, ch);
            MaxScrollX = Axis is ScrollAxis.Horizontal or ScrollAxis.Both ? MathF.Max(0f, _content.ActualWidth - ActualWidth) : 0f;
            MaxScrollY = Axis is ScrollAxis.Vertical or ScrollAxis.Both ? MathF.Max(0f, _content.ActualHeight - ActualHeight) : 0f;
        }
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);

        if (_content != null)
        {
            float cw = Axis is ScrollAxis.Horizontal or ScrollAxis.Both ? MathF.Max(ActualWidth, _content.ActualWidth) : ActualWidth;
            float ch = Axis is ScrollAxis.Vertical or ScrollAxis.Both ? MathF.Max(ActualHeight, _content.ActualHeight) : ActualHeight;
            _content.Arrange(X, Y, cw, ch);
            MaxScrollX = Axis is ScrollAxis.Horizontal or ScrollAxis.Both ? MathF.Max(0f, _content.ActualWidth - ActualWidth) : 0f;
            MaxScrollY = Axis is ScrollAxis.Vertical or ScrollAxis.Both ? MathF.Max(0f, _content.ActualHeight - ActualHeight) : 0f;
        }
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            if (_content != null)
            {
                canvas.Save();
                var clipRect = new SKRect(X, Y, X + ActualWidth, Y + ActualHeight);
                canvas.ClipRect(clipRect);
                canvas.Translate(-_scrollOffsetX, -_scrollOffsetY);

                _content.Render(canvas);

                canvas.Restore();
            }

            if (ShowScrollBars && MaxScrollY > 1f && ActualHeight > 12f)
            {
                float trackH = ActualHeight - 8f;
                float thumbH = MathF.Max(24f, trackH * (ActualHeight / (ActualHeight + MaxScrollY)));
                float ratio = Math.Clamp(_scrollOffsetY / MaxScrollY, 0f, 1f);
                float thumbY = Y + 4f + ratio * (trackH - thumbH);
                var barPaint = SkiaScratchCache.AcquireFillPaint(new SKColor(180, 195, 215, 96), isAntialias: true);
                var rr = SkiaScratchCache.AcquireRoundRect(X + ActualWidth - 6f, thumbY, X + ActualWidth - 2f, thumbY + thumbH, 2f);
                canvas.DrawRoundRect(rr, barPaint);
            }
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        if (px >= X && px <= X + ActualWidth && py >= Y && py <= Y + ActualHeight)
        {
            if (_content != null)
            {
                var hit = _content.HitTest(px + _scrollOffsetX, py + _scrollOffsetY);
                if (hit != null) return hit;
            }
            return this;
        }
        return null;
    }
}
