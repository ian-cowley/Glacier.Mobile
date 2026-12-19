namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using SkiaSharp;

/// <summary>
/// Continuous touch-draggable slider with configurable min/max range and accessibility increment/decrement actions.
/// </summary>
public sealed class Slider : MobileView
{
    private readonly PanGestureRecognizer _panRecognizer;
    private float _minimum;
    private float _maximum = 1f;
    private float _value;

    public float Minimum
    {
        get => _minimum;
        set { _minimum = value; Value = _value; }
    }

    public float Maximum
    {
        get => _maximum;
        set { _maximum = MathF.Max(_minimum + 0.0001f, value); Value = _value; }
    }

    public float Value
    {
        get => _value;
        set
        {
            float clamped = Math.Clamp(value, _minimum, _maximum);
            if (!(_value.Equals(clamped)))
            {
                _value = clamped;
                ValueChanged?.Invoke(this, _value);
                InvalidateRender();
            }
        }
    }

    public Color4 TrackColor { get; set; } = new(62, 72, 88, 255);
    public Color4 FillColor { get; set; } = Color4.GlacierBlue;
    public Color4 ThumbColor { get; set; } = Color4.White;
    public event Action<Slider, float>? ValueChanged;

    public Slider(float minimum = 0f, float maximum = 1f, float value = 0.5f)
    {
        _minimum = minimum;
        _maximum = MathF.Max(minimum + 0.0001f, maximum);
        _value = Math.Clamp(value, _minimum, _maximum);
        Height = 36f;
        AccessibilityRole = SemanticsRole.Slider;

        _panRecognizer = new PanGestureRecognizer { TouchSlop = 2f };
        _panRecognizer.StateChanged += OnPanChanged;
        GestureRecognizers.Add(_panRecognizer);
    }

    private void OnPanChanged(PanGestureRecognizer pan)
    {
        if (!IsEnabled || ActualWidth <= 20f) return;
        if (pan.State == GestureState.Began || pan.State == GestureState.Changed)
        {
            float usableW = MathF.Max(1f, ActualWidth - 20f);
            float deltaRatio = pan.DeltaX / usableW;
            Value += deltaRatio * (_maximum - _minimum);
        }
    }

    public override void ProcessTouch(in TouchEvent touch)
    {
        base.ProcessTouch(in touch);
        if (IsEnabled && touch.Phase == TouchPhase.Began && ActualWidth > 20f)
        {
            float ratio = Math.Clamp((touch.X - (X + 10f)) / (ActualWidth - 20f), 0f, 1f);
            Value = _minimum + ratio * (_maximum - _minimum);
        }
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            float thumbR = 10f;
            float trackLeft = X + thumbR;
            float trackRight = MathF.Max(trackLeft + 1f, X + ActualWidth - thumbR);
            float trackW = trackRight - trackLeft;
            float cy = Y + ActualHeight * 0.5f;
            float trackH = 4f;
            float ratio = (_value - _minimum) / (_maximum - _minimum);
            float thumbX = trackLeft + ratio * trackW;

            var bgPaint = SkiaScratchCache.AcquireFillPaint(TrackColor.ToSKColor(), isAntialias: true);
            var bgRect = SkiaScratchCache.AcquireRoundRect(trackLeft, cy - trackH * 0.5f, trackRight, cy + trackH * 0.5f, 2f);
            canvas.DrawRoundRect(bgRect, bgPaint);

            if (thumbX > trackLeft)
            {
                var fillPaint = SkiaScratchCache.AcquireFillPaint(FillColor.ToSKColor(), isAntialias: true);
                var fillRect = SkiaScratchCache.AcquireRoundRect(trackLeft, cy - trackH * 0.5f, thumbX, cy + trackH * 0.5f, 2f);
                canvas.DrawRoundRect(fillRect, fillPaint);
            }

            var thumbPaint = SkiaScratchCache.AcquireFillPaint(ThumbColor.ToSKColor(), isAntialias: true);
            canvas.DrawCircle(thumbX, cy, thumbR, thumbPaint);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override void CollectSemantics(SemanticsTreeBuilder builder, int parentId, float offsetX = 0f, float offsetY = 0f)
    {
        if (!IsVisible) return;
        float pct = (_value - _minimum) / (_maximum - _minimum) * 100f;
        builder.AddNode(
            parentId,
            SemanticsRole.Slider,
            AccessibilityLabel ?? "Slider",
            $"{pct:F0}%",
            AccessibilityHint ?? string.Empty,
            (IsEnabled ? SemanticsFlags.Enabled : SemanticsFlags.None) | SemanticsFlags.Focusable,
            SemanticsActions.Increase | SemanticsActions.Decrease,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight));
    }
}
