namespace Glacier.Mobile.UI.Navigation;

using System;
using System.Collections.Generic;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Controls;
using SkiaSharp;

public sealed record TabItem(string Title, IconKind Icon = IconKind.Home);

/// <summary>
/// Bottom navigation tab bar with icon + label items and selection callback.
/// </summary>
public sealed class TabBar : MobileView
{
    private readonly List<TabItem> _items = new();
    private readonly TapGestureRecognizer _tapRecognizer;
    private int _selectedIndex;

    public IReadOnlyList<TabItem> Items => _items;
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int next = _items.Count == 0 ? 0 : Math.Clamp(value, 0, _items.Count - 1);
            if (_selectedIndex != next)
            {
                _selectedIndex = next;
                SelectedIndexChanged?.Invoke(this, _selectedIndex);
                InvalidateRender();
            }
        }
    }

    public Color4 ActiveColor { get; set; } = Color4.GlacierBlue;
    public Color4 InactiveColor { get; set; } = new(145, 160, 180, 255);
    public event Action<TabBar, int>? SelectedIndexChanged;

    public TabBar(params TabItem[] items)
    {
        if (items != null) _items.AddRange(items);
        Height = 58f;
        BackgroundColor = new Color4(20, 25, 34, 255);
        AccessibilityRole = SemanticsRole.Tab;

        _tapRecognizer = new TapGestureRecognizer();
        GestureRecognizers.Add(_tapRecognizer);
    }

    public void AddTab(TabItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
        InvalidateRender();
    }

    public override void ProcessTouch(in TouchEvent touch)
    {
        base.ProcessTouch(in touch);
        if (IsEnabled && touch.Phase == TouchPhase.Ended && _items.Count > 0 && ActualWidth > 0f)
        {
            if (touch.X >= X && touch.X <= X + ActualWidth && touch.Y >= Y && touch.Y <= Y + ActualHeight)
            {
                float tabW = ActualWidth / _items.Count;
                int idx = Math.Clamp((int)((touch.X - X) / tabW), 0, _items.Count - 1);
                SelectedIndex = idx;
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
            if (_items.Count == 0) return;

            float tabW = ActualWidth / _items.Count;
            for (int i = 0; i < _items.Count; i++)
            {
                bool active = i == _selectedIndex;
                var color = active ? ActiveColor : InactiveColor;
                float left = X + i * tabW;

                var paint = SkiaScratchCache.AcquireTextPaint(
                    active ? Label.SemiBoldTypeface : Label.RegularTypeface,
                    12f,
                    color.ToSKColor(),
                    isAntialias: true);
                string title = _items[i].Title;
                float tw = paint.MeasureText(title);
                canvas.DrawText(title, left + (tabW - tw) * 0.5f, Y + ActualHeight * 0.68f, paint);

                if (active)
                {
                    var indPaint = SkiaScratchCache.AcquireFillPaint(ActiveColor.ToSKColor(), isAntialias: true);
                    canvas.DrawRect(left + tabW * 0.25f, Y, tabW * 0.5f, 3f, indPaint);
                }
            }
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override void CollectSemantics(SemanticsTreeBuilder builder, int parentId, float offsetX = 0f, float offsetY = 0f)
    {
        if (!IsVisible || _items.Count == 0) return;
        float tabW = ActualWidth / _items.Count;
        for (int i = 0; i < _items.Count; i++)
        {
            var flags = SemanticsFlags.Enabled | SemanticsFlags.Focusable;
            if (i == _selectedIndex) flags |= SemanticsFlags.Selected;
            builder.AddNode(
                parentId,
                SemanticsRole.Tab,
                _items[i].Title,
                string.Empty,
                string.Empty,
                flags,
                SemanticsActions.Tap,
                new SemanticsBounds(X + offsetX + i * tabW, Y + offsetY, tabW, ActualHeight));
        }
    }
}
