namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Animation;
using SkiaSharp;

/// <summary>
/// Animated toggle switch control with spring-driven thumb travel and TalkBack/VoiceOver semantics.
/// </summary>
public sealed class Switch : MobileView
{
    private readonly TapGestureRecognizer _tapRecognizer;
    private readonly SpringAnimation _thumbSpring = new(0f);
    private bool _isChecked;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked != value)
            {
                _isChecked = value;
                _thumbSpring.AnimateTo(_isChecked ? 1f : 0f);
                CheckedChanged?.Invoke(this, _isChecked);
                InvalidateRender();
            }
        }
    }

    public Color4 ActiveTrackColor { get; set; } = Color4.GlacierBlue;
    public Color4 InactiveTrackColor { get; set; } = new(62, 72, 88, 255);
    public Color4 ThumbColor { get; set; } = Color4.White;
    public event Action<Switch, bool>? CheckedChanged;

    protected internal override bool HasActiveAnimations => _thumbSpring.IsActive;

    public Switch(bool isChecked = false)
    {
        _isChecked = isChecked;
        _thumbSpring.SetImmediate(isChecked ? 1f : 0f);
        Width = 52f;
        Height = 32f;
        AccessibilityRole = SemanticsRole.Switch;

        _tapRecognizer = new TapGestureRecognizer();
        _tapRecognizer.Tapped += () =>
        {
            if (IsEnabled) IsChecked = !IsChecked;
        };
        GestureRecognizers.Add(_tapRecognizer);
    }

    public override void Update(float dt)
    {
        if (_thumbSpring.Step(dt))
            InvalidateRender();
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            float t = Math.Clamp(_thumbSpring.Value, 0f, 1f);
            byte r = (byte)(InactiveTrackColor.R + (ActiveTrackColor.R - InactiveTrackColor.R) * t);
            byte g = (byte)(InactiveTrackColor.G + (ActiveTrackColor.G - InactiveTrackColor.G) * t);
            byte b = (byte)(InactiveTrackColor.B + (ActiveTrackColor.B - InactiveTrackColor.B) * t);

            float w = MathF.Max(36f, ActualWidth);
            float h = MathF.Max(22f, ActualHeight);
            float radius = h * 0.5f;

            var trackPaint = SkiaScratchCache.AcquireFillPaint(new SKColor(r, g, b, IsEnabled ? (byte)255 : (byte)128), isAntialias: true);
            var rr = SkiaScratchCache.AcquireRoundRect(X, Y, X + w, Y + h, radius);
            canvas.DrawRoundRect(rr, trackPaint);

            float thumbRadius = radius - 3f;
            float cx = X + radius + t * (w - h);
            float cy = Y + radius;
            var thumbPaint = SkiaScratchCache.AcquireFillPaint(ThumbColor.ToSKColor(), isAntialias: true);
            canvas.DrawCircle(cx, cy, thumbRadius, thumbPaint);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override void CollectSemantics(SemanticsTreeBuilder builder, int parentId, float offsetX = 0f, float offsetY = 0f)
    {
        if (!IsVisible) return;
        var flags = (IsEnabled ? SemanticsFlags.Enabled : SemanticsFlags.None) | SemanticsFlags.Focusable;
        if (_isChecked) flags |= SemanticsFlags.Checked;
        if (IsFocused) flags |= SemanticsFlags.Focused;

        builder.AddNode(
            parentId,
            SemanticsRole.Switch,
            AccessibilityLabel ?? "Switch",
            _isChecked ? "On" : "Off",
            AccessibilityHint ?? string.Empty,
            flags,
            SemanticsActions.Tap,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight));
    }
}
