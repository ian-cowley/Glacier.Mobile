namespace Glacier.Mobile.UI.Layouts;

using System;
using Glacier.Mobile.Rendering;
using SkiaSharp;

/// <summary>
/// Edge-to-edge safe-area inset container applying <see cref="DisplayMetrics.EffectiveContentInsets"/>
/// (system status bar, Dynamic Island/notch, navigation bar, and software IME keyboard insets)
/// without clipping background fills.
/// </summary>
public sealed class SafeAreaView : MobileView
{
    private MobileView? _content;
    private Thickness _insets;

    public bool RespectTop { get; set; } = true;
    public bool RespectBottom { get; set; } = true;
    public bool RespectLeft { get; set; } = true;
    public bool RespectRight { get; set; } = true;
    public bool IncludeImeInsets { get; set; } = true;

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

    public void ApplyDisplayMetrics(DisplayMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        var src = IncludeImeInsets ? metrics.EffectiveContentInsets : metrics.SafeAreaInsets;
        var next = new Thickness(
            RespectLeft ? src.Left : 0f,
            RespectTop ? src.Top : 0f,
            RespectRight ? src.Right : 0f,
            RespectBottom ? src.Bottom : 0f);

        if (_insets != next)
        {
            _insets = next;
            InvalidateMeasure();
        }
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        base.Measure(availableWidth, availableHeight);
        if (_content != null)
        {
            float cw = MathF.Max(0f, ActualWidth - _insets.Horizontal - Padding.Horizontal);
            float ch = MathF.Max(0f, ActualHeight - _insets.Vertical - Padding.Vertical);
            _content.Measure(cw, ch);
        }
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        if (_content != null)
        {
            float cw = MathF.Max(0f, ActualWidth - _insets.Horizontal - Padding.Horizontal);
            float ch = MathF.Max(0f, ActualHeight - _insets.Vertical - Padding.Vertical);
            _content.Arrange(X + _insets.Left + Padding.Left, Y + _insets.Top + Padding.Top, cw, ch);
        }
    }

    public override void Update(float dt) => _content?.Update(dt);

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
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
