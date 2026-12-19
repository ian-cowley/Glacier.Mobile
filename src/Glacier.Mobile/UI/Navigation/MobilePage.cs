namespace Glacier.Mobile.UI.Navigation;

using System;
using Glacier.Mobile.UI;
using SkiaSharp;

/// <summary>
/// Top-level mobile screen container representing an individual application view.
/// </summary>
public class MobilePage : MobileView
{
    private MobileView? _content;
    public string Title { get; set; } = string.Empty;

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

    protected internal override bool HasActiveAnimations => _content?.HasActiveAnimations ?? false;

    public MobilePage(string title = "")
    {
        Title = title;
        BackgroundColor = Color4.DarkBackground;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        ActualWidth = availableWidth;
        ActualHeight = availableHeight;
        Content?.Measure(availableWidth, availableHeight);
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        Content?.Arrange(X, Y, ActualWidth, ActualHeight);
    }

    public override void Update(float dt)
    {
        if (IsVisible)
        {
            Content?.Update(dt);
        }
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            Content?.Render(canvas);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        var hit = Content?.HitTest(px, py);
        return hit ?? base.HitTest(px, py);
    }
}

/// <summary>
/// Alias for MobilePage supporting declarative syntax: new Screen("Dashboard") { Content = ... }
/// </summary>
public sealed class Screen : MobilePage
{
    public Screen(string title = "") : base(title) { }
}
