namespace Glacier.Mobile.UI.Navigation;

using System;
using System.Collections;
using System.Collections.Generic;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Animation;
using SkiaSharp;

/// <summary>
/// Push/pop navigation container managing hierarchical page transitions with optional spring slide animations.
/// Supports declarative syntax: new NavigationStack { new Screen("Home") { ... } }
/// </summary>
public sealed class NavigationStack : MobileView, IEnumerable<MobilePage>
{
    private readonly Stack<MobilePage> _pages = new();
    private readonly SpringAnimation _transitionSpring = new(1f);
    private MobilePage? _exitingPage;
    private bool _isPopping;

    public bool EnableTransitions { get; set; } = true;
    public MobilePage? CurrentPage => _pages.Count > 0 ? _pages.Peek() : null;
    public int Depth => _pages.Count;

    protected internal override int VisualChildCount => _pages.Count;
    protected internal override MobileView GetVisualChild(int index)
    {
        int i = 0;
        foreach (var p in _pages)
        {
            if (i == index) return p;
            i++;
        }
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    protected internal override bool HasActiveAnimations =>
        _transitionSpring.IsActive || (CurrentPage?.HasActiveAnimations ?? false);

    public void Add(MobilePage page) => Push(page);

    public void Push(MobilePage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _exitingPage = CurrentPage;
        _isPopping = false;
        page.Parent = this;
        _pages.Push(page);

        if (EnableTransitions && _exitingPage != null && ActualWidth > 0f)
        {
            _transitionSpring.SetImmediate(0f);
            _transitionSpring.AnimateTo(1f);
        }
        else
        {
            _transitionSpring.SetImmediate(1f);
            _exitingPage = null;
        }
        InvalidateMeasure();
    }

    public MobilePage? Pop()
    {
        if (_pages.Count == 0) return null;

        var page = _pages.Pop();
        page.Parent = null;

        if (EnableTransitions && _pages.Count > 0 && ActualWidth > 0f)
        {
            _exitingPage = page;
            _isPopping = true;
            _transitionSpring.SetImmediate(0f);
            _transitionSpring.AnimateTo(1f);
        }
        else
        {
            _exitingPage = null;
            _transitionSpring.SetImmediate(1f);
        }

        InvalidateMeasure();
        return page;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        ActualWidth = availableWidth;
        ActualHeight = availableHeight;
        CurrentPage?.Measure(availableWidth, availableHeight);
        _exitingPage?.Measure(availableWidth, availableHeight);
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        CurrentPage?.Arrange(X, Y, ActualWidth, ActualHeight);
        _exitingPage?.Arrange(X, Y, ActualWidth, ActualHeight);
    }

    public override void Update(float dt)
    {
        if (!IsVisible) return;
        if (_transitionSpring.IsActive)
        {
            if (!_transitionSpring.Step(dt))
            {
                _exitingPage = null;
            }
            InvalidateRender();
        }
        CurrentPage?.Update(dt);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            if (_exitingPage != null && _transitionSpring.IsActive && ActualWidth > 0f)
            {
                float t = Math.Clamp(_transitionSpring.Value, 0f, 1f);
                if (_isPopping)
                {
                    CurrentPage?.Render(canvas);
                    canvas.Save();
                    canvas.Translate(ActualWidth * t, 0f);
                    _exitingPage.Render(canvas);
                    canvas.Restore();
                }
                else
                {
                    _exitingPage.Render(canvas);
                    canvas.Save();
                    canvas.Translate(ActualWidth * (1f - t), 0f);
                    CurrentPage?.Render(canvas);
                    canvas.Restore();
                }
                return;
            }

            CurrentPage?.Render(canvas);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        var hit = CurrentPage?.HitTest(px, py);
        return hit ?? base.HitTest(px, py);
    }

    public IEnumerator<MobilePage> GetEnumerator() => _pages.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
