namespace Glacier.Mobile.UI.Controls;

using System;
using SkiaSharp;

/// <summary>
/// Rounded card container with subtle border stroke and single-child content hosting.
/// </summary>
public sealed class Card : MobileView
{
    private MobileView? _content;

    public float CornerRadius { get; set; } = 12f;
    public Color4 BorderColor { get; set; } = new(45, 55, 72, 255);
    public float BorderWidth { get; set; } = 1f;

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

    public Card(MobileView? content = null)
    {
        BackgroundColor = Color4.CardBackground;
        Padding = new Thickness(14f);
        Content = content;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float availW = MathF.Max(0f, (!float.IsNaN(Width) ? Width : availableWidth - Margin.Horizontal) - Padding.Horizontal);
        float availH = MathF.Max(0f, (!float.IsNaN(Height) ? Height : availableHeight - Margin.Vertical) - Padding.Vertical);
        _content?.Measure(availW, availH);

        float contentW = _content?.ActualWidth ?? 0f;
        float contentH = _content?.ActualHeight ?? 0f;
        ActualWidth = !float.IsNaN(Width) ? Width : contentW + Padding.Horizontal;
        ActualHeight = !float.IsNaN(Height) ? Height : contentH + Padding.Vertical;
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        float mw = ActualWidth;
        float mh = ActualHeight;
        base.Arrange(x, y, width, height);
        if (float.IsNaN(Width) && mw > 0f) ActualWidth = mw;
        if (float.IsNaN(Height) && mh > 0f) ActualHeight = mh;

        if (_content != null)
        {
            _content.Arrange(
                X + Padding.Left,
                Y + Padding.Top,
                MathF.Max(0f, ActualWidth - Padding.Horizontal),
                MathF.Max(0f, ActualHeight - Padding.Vertical));
        }
    }

    public override void Update(float dt) => _content?.Update(dt);

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;

        bool pushed = BeginLayer(canvas);
        try
        {
            var rr = SkiaScratchCache.AcquireRoundRect(X, Y, X + ActualWidth, Y + ActualHeight, CornerRadius);
            if (BackgroundColor.A > 0)
            {
                var fill = SkiaScratchCache.AcquireFillPaint(BackgroundColor.ToSKColor(), isAntialias: true);
                canvas.DrawRoundRect(rr, fill);
            }
            if (BorderWidth > 0f && BorderColor.A > 0)
            {
                var stroke = SkiaScratchCache.AcquireStrokePaint(BorderColor.ToSKColor(), BorderWidth, isAntialias: true);
                canvas.DrawRoundRect(rr, stroke);
            }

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
