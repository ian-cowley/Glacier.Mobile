namespace Glacier.Mobile.UI.Layouts;

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using SkiaSharp;

public enum FlexDirection : byte { Row, Column }
public enum FlexJustify : byte { Start, Center, End, SpaceBetween, SpaceAround, SpaceEvenly }
public enum FlexAlign : byte { Stretch, Start, Center, End }

/// <summary>
/// Lightweight responsive Flexbox container supporting <c>FlexGrow</c>, <c>FlexShrink</c>,
/// justification, cross-axis alignment, and multi-line wrapping with zero steady-state allocations.
/// </summary>
public sealed class FlexLayout : MobileView, IEnumerable<MobileView>
{
    private struct ChildFlexSpec
    {
        public float Grow;
        public float Shrink;
        public float Basis;
        public float MainSize;
        public float CrossSize;
    }

    private readonly List<MobileView> _children = new();
    private readonly List<(float Grow, float Shrink, float Basis)> _specs = new();

    public FlexDirection Direction { get; set; } = FlexDirection.Row;
    public FlexJustify JustifyContent { get; set; } = FlexJustify.Start;
    public FlexAlign AlignItems { get; set; } = FlexAlign.Stretch;
    public bool Wrap { get; set; }
    public float Gap { get; set; } = 8f;

    public IReadOnlyList<MobileView> Children => _children;
    protected internal override int VisualChildCount => _children.Count;
    protected internal override MobileView GetVisualChild(int index) => _children[index];

    public void Add(MobileView child) => Add(child, grow: 0f, shrink: 1f, basis: float.NaN);

    public void Add(MobileView child, float grow = 0f, float shrink = 1f, float basis = float.NaN)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.Parent = this;
        _children.Add(child);
        _specs.Add((MathF.Max(0f, grow), MathF.Max(0f, shrink), basis));
        InvalidateMeasure();
    }

    public bool Remove(MobileView child)
    {
        int idx = _children.IndexOf(child);
        if (idx >= 0)
        {
            _children[idx].Parent = null;
            _children.RemoveAt(idx);
            _specs.RemoveAt(idx);
            InvalidateMeasure();
            return true;
        }
        return false;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float innerW = MathF.Max(0f, (!float.IsNaN(Width) ? Width : availableWidth - Margin.Horizontal) - Padding.Horizontal);
        float innerH = MathF.Max(0f, (!float.IsNaN(Height) ? Height : availableHeight - Margin.Vertical) - Padding.Vertical);

        bool isRow = Direction == FlexDirection.Row;
        float mainAvail = isRow ? innerW : innerH;
        float crossAvail = isRow ? innerH : innerW;

        float totalMain = 0f;
        float maxCross = 0f;
        int visible = 0;

        for (int i = 0; i < _children.Count; i++)
        {
            var c = _children[i];
            if (!c.IsVisible) continue;
            c.Measure(innerW, innerH);
            float cMain = isRow ? c.ActualWidth : c.ActualHeight;
            float cCross = isRow ? c.ActualHeight : c.ActualWidth;
            totalMain += cMain + (visible > 0 ? Gap : 0f);
            maxCross = MathF.Max(maxCross, cCross);
            visible++;
        }

        if (Wrap && visible > 1 && totalMain > mainAvail && mainAvail > 0f)
        {
            // Estimate wrapped lines
            float lineMain = 0f;
            float lineCross = 0f;
            float totalCross = 0f;
            int lineCount = 0;
            for (int i = 0; i < _children.Count; i++)
            {
                var c = _children[i];
                if (!c.IsVisible) continue;
                float cMain = isRow ? c.ActualWidth : c.ActualHeight;
                float cCross = isRow ? c.ActualHeight : c.ActualWidth;
                float needed = lineMain == 0f ? cMain : lineMain + Gap + cMain;
                if (lineMain > 0f && needed > mainAvail)
                {
                    totalCross += lineCross + (lineCount > 0 ? Gap : 0f);
                    lineCount++;
                    lineMain = cMain;
                    lineCross = cCross;
                }
                else
                {
                    lineMain = needed;
                    lineCross = MathF.Max(lineCross, cCross);
                }
            }
            totalCross += lineCross + (lineCount > 0 ? Gap : 0f);
            totalMain = MathF.Min(totalMain, mainAvail);
            maxCross = totalCross;
        }

        float w = isRow ? totalMain + Padding.Horizontal : maxCross + Padding.Horizontal;
        float h = isRow ? maxCross + Padding.Vertical : totalMain + Padding.Vertical;
        ActualWidth = !float.IsNaN(Width) ? Width : MathF.Min(availableWidth - Margin.Horizontal, MathF.Max(0f, w));
        ActualHeight = !float.IsNaN(Height) ? Height : MathF.Min(availableHeight - Margin.Vertical, MathF.Max(0f, h));
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        int n = _children.Count;
        if (n == 0) return;

        bool isRow = Direction == FlexDirection.Row;
        float innerW = MathF.Max(0f, ActualWidth - Padding.Horizontal);
        float innerH = MathF.Max(0f, ActualHeight - Padding.Vertical);
        float mainAvail = isRow ? innerW : innerH;
        float crossAvail = isRow ? innerH : innerW;

        ChildFlexSpec[]? rented = n > 32 ? ArrayPool<ChildFlexSpec>.Shared.Rent(n) : null;
        Span<ChildFlexSpec> items = rented != null ? rented.AsSpan(0, n) : stackalloc ChildFlexSpec[n];

        try
        {
            int visibleCount = 0;
            float baseSum = 0f;
            float growSum = 0f;
            float shrinkSum = 0f;

            for (int i = 0; i < n; i++)
            {
                var c = _children[i];
                if (!c.IsVisible) continue;
                var spec = _specs[i];
                float baseMain = !float.IsNaN(spec.Basis)
                    ? spec.Basis
                    : (isRow ? c.ActualWidth : c.ActualHeight);
                float baseCross = isRow ? c.ActualHeight : c.ActualWidth;

                items[i] = new ChildFlexSpec
                {
                    Grow = spec.Grow,
                    Shrink = spec.Shrink,
                    Basis = baseMain,
                    MainSize = baseMain,
                    CrossSize = baseCross
                };

                baseSum += baseMain;
                growSum += spec.Grow;
                shrinkSum += spec.Shrink * baseMain;
                visibleCount++;
            }

            if (visibleCount == 0) return;

            if (!Wrap)
            {
                float gapTotal = (visibleCount - 1) * Gap;
                float freeSpace = mainAvail - baseSum - gapTotal;
                if (freeSpace > 0f && growSum > 0f)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (_children[i].IsVisible && items[i].Grow > 0f)
                            items[i].MainSize += freeSpace * (items[i].Grow / growSum);
                    }
                    freeSpace = 0f;
                }
                else if (freeSpace < 0f && shrinkSum > 0f)
                {
                    float deficit = -freeSpace;
                    for (int i = 0; i < n; i++)
                    {
                        if (_children[i].IsVisible && items[i].Shrink > 0f)
                        {
                            float share = (items[i].Shrink * items[i].Basis) / shrinkSum;
                            items[i].MainSize = MathF.Max(0f, items[i].MainSize - deficit * share);
                        }
                    }
                    freeSpace = 0f;
                }

                float startOffset = 0f;
                float extraGap = Gap;
                if (freeSpace > 0f)
                {
                    switch (JustifyContent)
                    {
                        case FlexJustify.Center:
                            startOffset = freeSpace * 0.5f;
                            break;
                        case FlexJustify.End:
                            startOffset = freeSpace;
                            break;
                        case FlexJustify.SpaceBetween when visibleCount > 1:
                            extraGap = Gap + freeSpace / (visibleCount - 1);
                            break;
                        case FlexJustify.SpaceAround:
                            float per = freeSpace / visibleCount;
                            startOffset = per * 0.5f;
                            extraGap = Gap + per;
                            break;
                        case FlexJustify.SpaceEvenly:
                            float slot = freeSpace / (visibleCount + 1);
                            startOffset = slot;
                            extraGap = Gap + slot;
                            break;
                    }
                }

                float cursor = startOffset;
                for (int i = 0; i < n; i++)
                {
                    var c = _children[i];
                    if (!c.IsVisible) continue;
                    float m = items[i].MainSize;
                    float cr = AlignItems == FlexAlign.Stretch ? crossAvail : items[i].CrossSize;
                    float crossOff = AlignItems switch
                    {
                        FlexAlign.Center => (crossAvail - cr) * 0.5f,
                        FlexAlign.End => crossAvail - cr,
                        _ => 0f
                    };

                    if (isRow)
                        c.Arrange(X + Padding.Left + cursor, Y + Padding.Top + crossOff, m, cr);
                    else
                        c.Arrange(X + Padding.Left + crossOff, Y + Padding.Top + cursor, cr, m);

                    cursor += m + extraGap;
                }
            }
            else
            {
                // Multi-line wrapping arrangement
                float mainCursor = 0f;
                float crossCursor = 0f;
                float lineMaxCross = 0f;
                for (int i = 0; i < n; i++)
                {
                    var c = _children[i];
                    if (!c.IsVisible) continue;
                    float m = items[i].MainSize;
                    float cr = items[i].CrossSize;

                    if (mainCursor > 0f && mainCursor + m > mainAvail)
                    {
                        mainCursor = 0f;
                        crossCursor += lineMaxCross + Gap;
                        lineMaxCross = 0f;
                    }

                    if (isRow)
                        c.Arrange(X + Padding.Left + mainCursor, Y + Padding.Top + crossCursor, m, cr);
                    else
                        c.Arrange(X + Padding.Left + crossCursor, Y + Padding.Top + mainCursor, cr, m);

                    mainCursor += m + Gap;
                    lineMaxCross = MathF.Max(lineMaxCross, cr);
                }
            }
        }
        finally
        {
            if (rented != null) ArrayPool<ChildFlexSpec>.Shared.Return(rented);
        }
    }

    public override void Update(float dt)
    {
        for (int i = 0; i < _children.Count; i++)
            if (_children[i].IsVisible) _children[i].Update(dt);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            for (int i = 0; i < _children.Count; i++)
                _children[i].Render(canvas);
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
