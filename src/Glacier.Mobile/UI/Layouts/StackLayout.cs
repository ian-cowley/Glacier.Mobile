namespace Glacier.Mobile.UI.Layouts;

using System;
using System.Collections;
using System.Collections.Generic;
using SkiaSharp;

public enum StackOrientation : byte
{
    Vertical,
    Horizontal
}

public enum CrossAxisAlignment : byte
{
    Stretch,
    Start,
    Center,
    End
}

/// <summary>
/// High-throughput linear layout container for organizing children sequentially.
/// </summary>
public class StackLayout : MobileView, IEnumerable<MobileView>
{
    protected readonly List<MobileView> _children = new();
    private StackOrientation _orientation = StackOrientation.Vertical;
    private float _spacing = 8f;
    private CrossAxisAlignment _crossAlignment = CrossAxisAlignment.Stretch;

    public StackOrientation Orientation
    {
        get => _orientation;
        set { if (_orientation != value) { _orientation = value; InvalidateMeasure(); } }
    }

    public float Spacing
    {
        get => _spacing;
        set { if (_spacing != value) { _spacing = value; InvalidateMeasure(); } }
    }

    public CrossAxisAlignment CrossAlignment
    {
        get => _crossAlignment;
        set { if (_crossAlignment != value) { _crossAlignment = value; InvalidateMeasure(); } }
    }

    public IReadOnlyList<MobileView> Children => _children;

    protected internal override int VisualChildCount => _children.Count;
    protected internal override MobileView GetVisualChild(int index) => _children[index];

    protected internal override bool HasActiveAnimations
    {
        get
        {
            for (int i = 0; i < _children.Count; i++)
            {
                if (_children[i].IsVisible && _children[i].HasActiveAnimations) return true;
            }
            return false;
        }
    }

    public void Add(MobileView child)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.Parent = this;
        _children.Add(child);
        InvalidateMeasure();
    }

    public bool Remove(MobileView child)
    {
        if (_children.Remove(child))
        {
            child.Parent = null;
            InvalidateMeasure();
            return true;
        }
        return false;
    }

    public void Clear()
    {
        foreach (var c in _children) c.Parent = null;
        _children.Clear();
        InvalidateMeasure();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float availW = MathF.Max(0f, availableWidth - Margin.Horizontal - Padding.Horizontal);
        float availH = MathF.Max(0f, availableHeight - Margin.Vertical - Padding.Vertical);

        float totalW = 0f;
        float totalH = 0f;
        int visibleIndex = 0;

        for (int i = 0; i < _children.Count; i++)
        {
            var child = _children[i];
            if (!child.IsVisible) continue;

            child.Measure(availW, availH);

            if (Orientation == StackOrientation.Vertical)
            {
                totalH += child.ActualHeight + (visibleIndex > 0 ? Spacing : 0f);
                totalW = MathF.Max(totalW, child.ActualWidth);
            }
            else
            {
                totalW += child.ActualWidth + (visibleIndex > 0 ? Spacing : 0f);
                totalH = MathF.Max(totalH, child.ActualHeight);
            }
            visibleIndex++;
        }

        ActualWidth = !float.IsNaN(Width) ? Width : totalW + Padding.Horizontal;
        ActualHeight = !float.IsNaN(Height) ? Height : totalH + Padding.Vertical;
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        float measuredW = ActualWidth;
        float measuredH = ActualHeight;
        base.Arrange(x, y, width, height);
        if (float.IsNaN(Width) && measuredW > 0f) ActualWidth = measuredW;
        if (float.IsNaN(Height) && measuredH > 0f) ActualHeight = measuredH;

        float curX = X + Padding.Left;
        float curY = Y + Padding.Top;
        float innerW = MathF.Max(0f, ActualWidth - Padding.Horizontal);
        float innerH = MathF.Max(0f, ActualHeight - Padding.Vertical);

        for (int i = 0; i < _children.Count; i++)
        {
            var child = _children[i];
            if (!child.IsVisible) continue;

            if (Orientation == StackOrientation.Vertical)
            {
                float childW = !float.IsNaN(child.Width)
                    ? child.Width
                    : (_crossAlignment == CrossAxisAlignment.Stretch ? innerW : MathF.Min(innerW, child.ActualWidth));
                float offsetX = _crossAlignment switch
                {
                    CrossAxisAlignment.Center => curX + (innerW - childW) * 0.5f,
                    CrossAxisAlignment.End => curX + (innerW - childW),
                    _ => curX
                };
                child.Arrange(offsetX, curY, childW, child.ActualHeight);
                curY += child.ActualHeight + Spacing;
            }
            else
            {
                float childH = !float.IsNaN(child.Height)
                    ? child.Height
                    : (_crossAlignment == CrossAxisAlignment.Stretch ? innerH : MathF.Min(innerH, child.ActualHeight));
                float offsetY = _crossAlignment switch
                {
                    CrossAxisAlignment.Center => curY + (innerH - childH) * 0.5f,
                    CrossAxisAlignment.End => curY + (innerH - childH),
                    _ => curY
                };
                child.Arrange(curX, offsetY, child.ActualWidth, childH);
                curX += child.ActualWidth + Spacing;
            }
        }
    }

    public override void Update(float dt)
    {
        for (int i = 0; i < _children.Count; i++)
        {
            if (_children[i].IsVisible)
            {
                _children[i].Update(dt);
            }
        }
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            for (int i = 0; i < _children.Count; i++)
            {
                _children[i].Render(canvas);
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
        for (int i = _children.Count - 1; i >= 0; i--)
        {
            var hit = _children[i].HitTest(px, py);
            if (hit != null) return hit;
        }
        return base.HitTest(px, py);
    }

    public IEnumerator<MobileView> GetEnumerator() => _children.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
