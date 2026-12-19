namespace Glacier.Mobile.UI.Navigation;

using System;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Animation;
using SkiaSharp;

/// <summary>
/// Draggable modal bottom sheet with spring snap-open / dismiss physics.
/// </summary>
public sealed class BottomSheet : MobileView
{
    private readonly SpringAnimation _openSpring = new(0f);
    private readonly PanGestureRecognizer _panRecognizer;
    private MobileView? _content;
    private bool _isOpen;
    private float _dragOffset;

    public float SheetHeight { get; set; } = 360f;
    public float CornerRadius { get; set; } = 16f;
    public Color4 ScrimColor { get; set; } = new(0, 0, 0, 140);
    public bool IsOpen => _isOpen;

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

    protected internal override int VisualChildCount => _content != null ? 1 : 0;
    protected internal override MobileView GetVisualChild(int index)
        => index == 0 && _content != null ? _content : throw new ArgumentOutOfRangeException(nameof(index));

    protected internal override bool HasActiveAnimations => _openSpring.IsActive || (_content?.HasActiveAnimations ?? false);

    public event Action? Dismissed;

    public BottomSheet()
    {
        BackgroundColor = Color4.CardBackground;
        Padding = new Thickness(16f);
        IsVisible = false;
        AccessibilityRole = SemanticsRole.Dialog;

        _panRecognizer = new PanGestureRecognizer();
        _panRecognizer.StateChanged += OnSheetPan;
        GestureRecognizers.Add(_panRecognizer);
    }

    public void Open(bool animated = true)
    {
        _isOpen = true;
        _dragOffset = 0f;
        IsVisible = true;
        if (animated)
        {
            _openSpring.SetImmediate(0f);
            _openSpring.AnimateTo(1f);
        }
        else
        {
            _openSpring.SetImmediate(1f);
        }
        InvalidateMeasure();
    }

    public void Dismiss(bool animated = true)
    {
        _isOpen = false;
        if (animated)
        {
            _openSpring.AnimateTo(0f);
        }
        else
        {
            _openSpring.SetImmediate(0f);
            IsVisible = false;
        }
        Dismissed?.Invoke();
        InvalidateRender();
    }

    private void OnSheetPan(PanGestureRecognizer pan)
    {
        if (!_isOpen) return;
        if (pan.State == GestureState.Changed)
        {
            _dragOffset = MathF.Max(0f, _dragOffset + pan.DeltaY);
            InvalidateRender();
        }
        else if (pan.State == GestureState.Ended)
        {
            if (_dragOffset > SheetHeight * 0.35f || pan.VelocityY > 500f)
                Dismiss(animated: true);
            else
            {
                _dragOffset = 0f;
                InvalidateRender();
            }
        }
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        ActualWidth = availableWidth;
        ActualHeight = availableHeight;
        float sh = MathF.Min(SheetHeight, availableHeight);
        _content?.Measure(MathF.Max(0f, availableWidth - Padding.Horizontal), MathF.Max(0f, sh - Padding.Vertical - 20f));
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        float sh = MathF.Min(SheetHeight, ActualHeight);
        float top = Y + ActualHeight - sh * Math.Clamp(_openSpring.Value, 0f, 1f) + _dragOffset;
        _content?.Arrange(X + Padding.Left, top + 20f + Padding.Top, MathF.Max(0f, ActualWidth - Padding.Horizontal), MathF.Max(0f, sh - 20f - Padding.Vertical));
    }

    public override void Update(float dt)
    {
        if (_openSpring.IsActive)
        {
            if (!_openSpring.Step(dt) && !_isOpen)
                IsVisible = false;
            InvalidateRender();
        }
        _content?.Update(dt);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;

        bool pushed = BeginLayer(canvas);
        try
        {
            float t = Math.Clamp(_openSpring.Value, 0f, 1f);
            if (ScrimColor.A > 0)
            {
                var scrim = SkiaScratchCache.AcquireFillPaint(new SKColor(ScrimColor.R, ScrimColor.G, ScrimColor.B, (byte)(ScrimColor.A * t)), isAntialias: false);
                canvas.DrawRect(X, Y, ActualWidth, ActualHeight, scrim);
            }

            float sh = MathF.Min(SheetHeight, ActualHeight);
            float top = Y + ActualHeight - sh * t + _dragOffset;
            var bg = SkiaScratchCache.AcquireFillPaint(BackgroundColor.ToSKColor(), isAntialias: true);
            var rr = SkiaScratchCache.AcquireRoundRect(X, top, X + ActualWidth, top + sh + CornerRadius, CornerRadius);
            canvas.DrawRoundRect(rr, bg);

            var handle = SkiaScratchCache.AcquireFillPaint(new SKColor(120, 132, 150, 180), isAntialias: true);
            var hrr = SkiaScratchCache.AcquireRoundRect(X + ActualWidth * 0.5f - 20f, top + 8f, X + ActualWidth * 0.5f + 20f, top + 12f, 2f);
            canvas.DrawRoundRect(hrr, handle);

            _content?.Render(canvas);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        return _content?.HitTest(px, py) ?? base.HitTest(px, py);
    }
}
