namespace Glacier.Mobile.UI;

using System;
using System.Collections.Generic;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using SkiaSharp;

/// <summary>
/// Base class for all retained-mode visual elements in Glacier.Mobile.
/// Provides dirty-tracked layout measurement, hit-testing, gesture arena touch bubbling,
/// transform/opacity rendering, and accessibility semantics projection.
/// </summary>
public abstract class MobileView
{
    private float _x;
    private float _y;
    private float _width = float.NaN;
    private float _height = float.NaN;
    private Thickness _margin = Thickness.Zero;
    private Thickness _padding = Thickness.Zero;
    private Color4 _backgroundColor = Color4.Transparent;
    private bool _isVisible = true;
    private bool _isEnabled = true;
    private float _opacity = 1.0f;
    private float _translationX;
    private float _translationY;
    private float _scaleX = 1.0f;
    private float _scaleY = 1.0f;
    private float _rotationDegrees;
    private bool _clipToBounds;
    private bool _isFocused;

    public float X
    {
        get => _x;
        set { if (_x != value) { _x = value; InvalidateRender(); } }
    }

    public float Y
    {
        get => _y;
        set { if (_y != value) { _y = value; InvalidateRender(); } }
    }

    public float Width
    {
        get => _width;
        set { if (!(_width.Equals(value))) { _width = value; InvalidateMeasure(); } }
    }

    public float Height
    {
        get => _height;
        set { if (!(_height.Equals(value))) { _height = value; InvalidateMeasure(); } }
    }

    public float ActualWidth { get; protected set; }
    public float ActualHeight { get; protected set; }

    public Thickness Margin
    {
        get => _margin;
        set { if (_margin != value) { _margin = value; InvalidateMeasure(); } }
    }

    public Thickness Padding
    {
        get => _padding;
        set { if (_padding != value) { _padding = value; InvalidateMeasure(); } }
    }

    public Color4 BackgroundColor
    {
        get => _backgroundColor;
        set { if (_backgroundColor != value) { _backgroundColor = value; InvalidateRender(); } }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set { if (_isVisible != value) { _isVisible = value; InvalidateMeasure(); } }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set { if (_isEnabled != value) { _isEnabled = value; InvalidateRender(); } }
    }

    public float Opacity
    {
        get => _opacity;
        set { float c = Math.Clamp(value, 0f, 1f); if (_opacity != c) { _opacity = c; InvalidateRender(); } }
    }

    public float TranslationX
    {
        get => _translationX;
        set { if (_translationX != value) { _translationX = value; InvalidateRender(); } }
    }

    public float TranslationY
    {
        get => _translationY;
        set { if (_translationY != value) { _translationY = value; InvalidateRender(); } }
    }

    public float ScaleX
    {
        get => _scaleX;
        set { if (_scaleX != value) { _scaleX = value; InvalidateRender(); } }
    }

    public float ScaleY
    {
        get => _scaleY;
        set { if (_scaleY != value) { _scaleY = value; InvalidateRender(); } }
    }

    public float RotationDegrees
    {
        get => _rotationDegrees;
        set { if (_rotationDegrees != value) { _rotationDegrees = value; InvalidateRender(); } }
    }

    public bool ClipToBounds
    {
        get => _clipToBounds;
        set { if (_clipToBounds != value) { _clipToBounds = value; InvalidateRender(); } }
    }

    public bool IsFocused
    {
        get => _isFocused;
        set { if (_isFocused != value) { _isFocused = value; InvalidateRender(); } }
    }

    public bool IsMeasureDirty { get; private set; } = true;
    public bool IsRenderDirty { get; private set; } = true;

    public string? AccessibilityLabel { get; set; }
    public string? AccessibilityHint { get; set; }
    public SemanticsRole AccessibilityRole { get; set; } = SemanticsRole.None;

    public MobileView? Parent { get; internal set; }
    public List<IGestureRecognizer> GestureRecognizers { get; } = new();

    protected internal virtual int VisualChildCount => 0;
    protected internal virtual MobileView GetVisualChild(int index) => throw new ArgumentOutOfRangeException(nameof(index));
    protected internal virtual bool HasActiveAnimations => false;

    public void InvalidateMeasure()
    {
        IsMeasureDirty = true;
        IsRenderDirty = true;
        Parent?.InvalidateMeasure();
    }

    public void InvalidateRender()
    {
        IsRenderDirty = true;
        Parent?.InvalidateRender();
    }

    internal void ClearDirtyFlags()
    {
        IsMeasureDirty = false;
        IsRenderDirty = false;
        int count = VisualChildCount;
        for (int i = 0; i < count; i++)
        {
            GetVisualChild(i).ClearDirtyFlags();
        }
    }

    public virtual void Measure(float availableWidth, float availableHeight)
    {
        float measuredW = !float.IsNaN(Width) ? Width : availableWidth - Margin.Horizontal;
        float measuredH = !float.IsNaN(Height) ? Height : availableHeight - Margin.Vertical;
        ActualWidth = MathF.Max(0f, measuredW);
        ActualHeight = MathF.Max(0f, measuredH);
    }

    public virtual void Arrange(float x, float y, float width, float height)
    {
        _x = x + Margin.Left;
        _y = y + Margin.Top;
        ActualWidth = !float.IsNaN(Width) ? MathF.Max(0f, Width) : MathF.Max(0f, width - Margin.Horizontal);
        ActualHeight = !float.IsNaN(Height) ? MathF.Max(0f, Height) : MathF.Max(0f, height - Margin.Vertical);
    }

    protected bool RequiresCanvasLayer =>
        _opacity < 0.999f ||
        _translationX != 0f ||
        _translationY != 0f ||
        _scaleX != 1f ||
        _scaleY != 1f ||
        _rotationDegrees != 0f ||
        _clipToBounds;

    protected void PushCanvasState(SKCanvas canvas)
    {
        if (_opacity < 0.999f)
        {
            var layerPaint = SkiaScratchCache.AcquireFillPaint(new SKColor(255, 255, 255, (byte)Math.Clamp(_opacity * 255f, 0f, 255f)), isAntialias: false);
            canvas.SaveLayer(layerPaint);
        }
        else
        {
            canvas.Save();
        }

        if (_translationX != 0f || _translationY != 0f)
            canvas.Translate(_translationX, _translationY);

        if (_scaleX != 1f || _scaleY != 1f || _rotationDegrees != 0f)
        {
            float cx = _x + ActualWidth * 0.5f;
            float cy = _y + ActualHeight * 0.5f;
            canvas.Translate(cx, cy);
            if (_rotationDegrees != 0f) canvas.RotateDegrees(_rotationDegrees);
            if (_scaleX != 1f || _scaleY != 1f) canvas.Scale(_scaleX, _scaleY);
            canvas.Translate(-cx, -cy);
        }

        if (_clipToBounds)
            canvas.ClipRect(new SKRect(_x, _y, _x + ActualWidth, _y + ActualHeight));
    }

    protected bool BeginLayer(SKCanvas canvas)
    {
        if (!RequiresCanvasLayer) return false;
        PushCanvasState(canvas);
        return true;
    }

    protected void RenderBackground(SKCanvas canvas)
    {
        if (BackgroundColor.A > 0)
        {
            var paint = SkiaScratchCache.AcquireFillPaint(BackgroundColor.ToSKColor(), isAntialias: false);
            canvas.DrawRect(_x, _y, ActualWidth, ActualHeight, paint);
        }
    }

    public virtual void Render(SKCanvas canvas)
    {
        if (!IsVisible || _opacity <= 0.001f) return;

        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            RenderContent(canvas);
        }
        finally
        {
            if (pushed)
                canvas.Restore();
        }
    }

    protected virtual void RenderContent(SKCanvas canvas) { }

    public virtual MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        float lx = px - _translationX;
        float ly = py - _translationY;
        if (lx >= _x && lx <= _x + ActualWidth && ly >= _y && ly <= _y + ActualHeight)
        {
            return this;
        }
        return null;
    }

    public virtual void Update(float dt)
    {
    }

    public virtual void ProcessTouch(in TouchEvent touch)
    {
        ProcessTouchWithArena(in touch, arena: null);
    }

    internal virtual void ProcessTouchWithArena(in TouchEvent touch, GestureArena? arena)
    {
        bool consumed = false;
        for (int i = 0; i < GestureRecognizers.Count; i++)
        {
            var recognizer = GestureRecognizers[i];
            if (arena != null && touch.Phase == TouchPhase.Began)
            {
                arena.AddCompetitor(touch.PointerId, recognizer);
            }

            if (arena != null)
            {
                var winner = arena.GetWinner(touch.PointerId);
                if (winner != null && !ReferenceEquals(winner, recognizer))
                    continue;
            }

            recognizer.ProcessTouch(in touch);

            if (recognizer is PanGestureRecognizer or PinchGestureRecognizer or LongPressGestureRecognizer)
            {
                if (recognizer.State == GestureState.Began || recognizer.State == GestureState.Changed)
                {
                    consumed = true;
                    arena?.TryClaim(touch.PointerId, recognizer);
                }
            }
        }

        if (!consumed)
        {
            Parent?.ProcessTouchWithArena(in touch, arena);
        }
    }

    public virtual void CollectSemantics(SemanticsTreeBuilder builder, int parentId, float offsetX = 0f, float offsetY = 0f)
    {
        if (!IsVisible) return;

        int myParent = parentId;
        if (AccessibilityRole != SemanticsRole.None || !string.IsNullOrEmpty(AccessibilityLabel))
        {
            var flags = IsEnabled ? SemanticsFlags.Enabled : SemanticsFlags.None;
            if (_isFocused) flags |= SemanticsFlags.Focused;

            myParent = builder.AddNode(
                parentId,
                AccessibilityRole,
                AccessibilityLabel ?? string.Empty,
                string.Empty,
                AccessibilityHint ?? string.Empty,
                flags,
                SemanticsActions.None,
                new SemanticsBounds(_x + offsetX + _translationX, _y + offsetY + _translationY, ActualWidth, ActualHeight));
        }

        int count = VisualChildCount;
        for (int i = 0; i < count; i++)
        {
            GetVisualChild(i).CollectSemantics(builder, myParent, offsetX + _translationX, offsetY + _translationY);
        }
    }
}
