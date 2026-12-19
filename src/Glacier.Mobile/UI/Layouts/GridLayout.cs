namespace Glacier.Mobile.UI.Layouts;

using System;
using System.Collections;
using System.Collections.Generic;
using SkiaSharp;

public enum GridUnitType : byte { Absolute, Auto, Star }

public readonly record struct GridLength(float Value, GridUnitType UnitType = GridUnitType.Absolute)
{
    public static readonly GridLength Auto = new(1f, GridUnitType.Auto);
    public static GridLength Star(float weight = 1f) => new(weight, GridUnitType.Star);
    public static GridLength Pixels(float px) => new(px, GridUnitType.Absolute);
}

/// <summary>
/// 2D Grid layout supporting Absolute, Auto, and proportional Star row/column tracks plus row/column spans.
/// </summary>
public sealed class GridLayout : MobileView, IEnumerable<MobileView>
{
    private readonly record struct GridCell(MobileView View, int Row, int Column, int RowSpan, int ColumnSpan);

    private readonly List<GridCell> _cells = new();
    private readonly List<GridLength> _rows = new();
    private readonly List<GridLength> _cols = new();

    public float RowSpacing { get; set; } = 8f;
    public float ColumnSpacing { get; set; } = 8f;
    public IList<GridLength> RowDefinitions => _rows;
    public IList<GridLength> ColumnDefinitions => _cols;

    protected internal override int VisualChildCount => _cells.Count;
    protected internal override MobileView GetVisualChild(int index) => _cells[index].View;

    public void Add(MobileView view) => Add(view, 0, 0);

    public void Add(MobileView view, int row, int column, int rowSpan = 1, int columnSpan = 1)
    {
        ArgumentNullException.ThrowIfNull(view);
        view.Parent = this;
        _cells.Add(new GridCell(view, Math.Max(0, row), Math.Max(0, column), Math.Max(1, rowSpan), Math.Max(1, columnSpan)));
        InvalidateMeasure();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float availW = MathF.Max(0f, (!float.IsNaN(Width) ? Width : availableWidth - Margin.Horizontal) - Padding.Horizontal);
        float availH = MathF.Max(0f, (!float.IsNaN(Height) ? Height : availableHeight - Margin.Vertical) - Padding.Vertical);

        int rCount = Math.Max(1, _rows.Count);
        int cCount = Math.Max(1, _cols.Count);

        Span<float> colW = cCount <= 32 ? stackalloc float[cCount] : new float[cCount];
        Span<float> rowH = rCount <= 32 ? stackalloc float[rCount] : new float[rCount];
        SolveTracks(_cols, availW, ColumnSpacing, colW, measurePass: true, isCol: true);
        SolveTracks(_rows, availH, RowSpacing, rowH, measurePass: true, isCol: false);

        for (int i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            if (!cell.View.IsVisible) continue;
            cell.View.Measure(availW, availH);

            int c = Math.Min(cell.Column, cCount - 1);
            int r = Math.Min(cell.Row, rCount - 1);
            if (cell.ColumnSpan == 1 && (c >= _cols.Count || _cols[c].UnitType == GridUnitType.Auto))
                colW[c] = MathF.Max(colW[c], cell.View.ActualWidth);
            if (cell.RowSpan == 1 && (r >= _rows.Count || _rows[r].UnitType == GridUnitType.Auto))
                rowH[r] = MathF.Max(rowH[r], cell.View.ActualHeight);
        }

        float totalW = SumTracks(colW, ColumnSpacing) + Padding.Horizontal;
        float totalH = SumTracks(rowH, RowSpacing) + Padding.Vertical;

        ActualWidth = !float.IsNaN(Width) ? Width : MathF.Min(availableWidth - Margin.Horizontal, totalW);
        ActualHeight = !float.IsNaN(Height) ? Height : MathF.Min(availableHeight - Margin.Vertical, totalH);
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        int rCount = Math.Max(1, _rows.Count);
        int cCount = Math.Max(1, _cols.Count);

        float innerW = MathF.Max(0f, ActualWidth - Padding.Horizontal);
        float innerH = MathF.Max(0f, ActualHeight - Padding.Vertical);

        Span<float> colW = cCount <= 32 ? stackalloc float[cCount] : new float[cCount];
        Span<float> rowH = rCount <= 32 ? stackalloc float[rCount] : new float[rCount];
        SolveTracks(_cols, innerW, ColumnSpacing, colW, measurePass: false, isCol: true);
        SolveTracks(_rows, innerH, RowSpacing, rowH, measurePass: false, isCol: false);

        Span<float> colX = cCount <= 32 ? stackalloc float[cCount] : new float[cCount];
        Span<float> rowY = rCount <= 32 ? stackalloc float[rCount] : new float[rCount];

        float cx = X + Padding.Left;
        for (int c = 0; c < cCount; c++) { colX[c] = cx; cx += colW[c] + ColumnSpacing; }
        float cy = Y + Padding.Top;
        for (int r = 0; r < rCount; r++) { rowY[r] = cy; cy += rowH[r] + RowSpacing; }

        for (int i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            if (!cell.View.IsVisible) continue;
            int r0 = Math.Clamp(cell.Row, 0, rCount - 1);
            int c0 = Math.Clamp(cell.Column, 0, cCount - 1);
            int rEnd = Math.Min(rCount, r0 + cell.RowSpan);
            int cEnd = Math.Min(cCount, c0 + cell.ColumnSpan);

            float w = 0f;
            for (int c = c0; c < cEnd; c++) w += colW[c] + (c > c0 ? ColumnSpacing : 0f);
            float h = 0f;
            for (int r = r0; r < rEnd; r++) h += rowH[r] + (r > r0 ? RowSpacing : 0f);

            cell.View.Measure(w, h);
            cell.View.Arrange(colX[c0], rowY[r0], w, h);
        }
    }

    private void SolveTracks(List<GridLength> defs, float totalAvail, float spacing, Span<float> sizes, bool measurePass, bool isCol)
    {
        int count = sizes.Length;
        float used = Math.Max(0, count - 1) * spacing;
        float starSum = 0f;

        for (int i = 0; i < count; i++)
        {
            var def = i < defs.Count ? defs[i] : GridLength.Star(1f);
            if (def.UnitType == GridUnitType.Absolute)
            {
                sizes[i] = MathF.Max(0f, def.Value);
                used += sizes[i];
            }
            else if (def.UnitType == GridUnitType.Auto)
            {
                float maxChild = 0f;
                for (int k = 0; k < _cells.Count; k++)
                {
                    var cell = _cells[k];
                    if (!cell.View.IsVisible) continue;
                    int idx = isCol ? cell.Column : cell.Row;
                    int span = isCol ? cell.ColumnSpan : cell.RowSpan;
                    if (idx == i && span == 1)
                        maxChild = MathF.Max(maxChild, isCol ? cell.View.ActualWidth : cell.View.ActualHeight);
                }
                sizes[i] = maxChild;
                used += maxChild;
            }
            else
            {
                starSum += MathF.Max(0f, def.Value);
            }
        }

        if (!measurePass && starSum > 0f)
        {
            float remaining = MathF.Max(0f, totalAvail - used);
            for (int i = 0; i < count; i++)
            {
                var def = i < defs.Count ? defs[i] : GridLength.Star(1f);
                if (def.UnitType == GridUnitType.Star)
                    sizes[i] = remaining * (def.Value / starSum);
            }
        }
    }

    private static float SumTracks(ReadOnlySpan<float> sizes, float spacing)
    {
        float sum = Math.Max(0, sizes.Length - 1) * spacing;
        for (int i = 0; i < sizes.Length; i++) sum += sizes[i];
        return sum;
    }

    public override void Update(float dt)
    {
        for (int i = 0; i < _cells.Count; i++)
            if (_cells[i].View.IsVisible) _cells[i].View.Update(dt);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            for (int i = 0; i < _cells.Count; i++)
                _cells[i].View.Render(canvas);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        for (int i = _cells.Count - 1; i >= 0; i--)
        {
            var hit = _cells[i].View.HitTest(px, py);
            if (hit != null) return hit;
        }
        return base.HitTest(px, py);
    }

    public IEnumerator<MobileView> GetEnumerator()
    {
        for (int i = 0; i < _cells.Count; i++) yield return _cells[i].View;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
