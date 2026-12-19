namespace Glacier.Mobile.UI.Navigation;

using System;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using SkiaSharp;

/// <summary>
/// Centered modal dialog overlay with title, body message, and primary/secondary action buttons.
/// </summary>
public sealed class ModalDialog : MobileView
{
    private readonly Column _panel;
    private readonly Label _titleLabel;
    private readonly Label _messageLabel;
    private readonly Button _confirmButton;
    private readonly Button _cancelButton;

    public string Title
    {
        get => _titleLabel.Text;
        set => _titleLabel.Text = value;
    }

    public string Message
    {
        get => _messageLabel.Text;
        set => _messageLabel.Text = value;
    }

    public event Action? Confirmed;
    public event Action? Cancelled;

    protected internal override int VisualChildCount => 1;
    protected internal override MobileView GetVisualChild(int index)
        => index == 0 ? _panel : throw new ArgumentOutOfRangeException(nameof(index));

    public ModalDialog(string title = "Confirm", string message = "", string confirmText = "OK", string cancelText = "Cancel")
    {
        IsVisible = false;
        AccessibilityRole = SemanticsRole.Dialog;

        _titleLabel = new Header(title) { FontSize = 18f };
        _messageLabel = new Label(message) { FontSize = 14f, WordWrap = true, MaxLines = 4 };
        _confirmButton = new Button(confirmText, () => { IsVisible = false; Confirmed?.Invoke(); });
        _cancelButton = new Button(cancelText, () => { IsVisible = false; Cancelled?.Invoke(); })
        {
            BackgroundColor = new Color4(55, 65, 82, 255)
        };

        _panel = new Column(spacing: 12f)
        {
            BackgroundColor = Color4.CardBackground,
            Padding = new Thickness(18f),
            Width = 310f
        };
        _panel.Parent = this;
        _panel.Add(_titleLabel);
        _panel.Add(_messageLabel);
        _panel.Add(new Row(spacing: 10f) { _cancelButton, _confirmButton });
    }

    public void Show()
    {
        IsVisible = true;
        InvalidateMeasure();
    }

    public void Hide()
    {
        IsVisible = false;
        InvalidateRender();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        ActualWidth = availableWidth;
        ActualHeight = availableHeight;
        _panel.Measure(MathF.Min(320f, availableWidth - 32f), MathF.Max(0f, availableHeight - 48f));
    }

    public override void Arrange(float x, float y, float width, float height)
    {
        base.Arrange(x, y, width, height);
        float pw = _panel.ActualWidth;
        float ph = _panel.ActualHeight;
        _panel.Arrange(X + (ActualWidth - pw) * 0.5f, Y + (ActualHeight - ph) * 0.5f, pw, ph);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            var scrim = SkiaScratchCache.AcquireFillPaint(new SKColor(0, 0, 0, 150), isAntialias: false);
            canvas.DrawRect(X, Y, ActualWidth, ActualHeight, scrim);
            _panel.Render(canvas);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override MobileView? HitTest(float px, float py)
    {
        if (!IsVisible || !IsEnabled) return null;
        return _panel.HitTest(px, py) ?? base.HitTest(px, py);
    }
}
