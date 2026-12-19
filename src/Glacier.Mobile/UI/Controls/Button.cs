namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Text;
using SkiaSharp;

/// <summary>
/// Touch-responsive mobile button supporting pressed visual feedback, optional icon, rounded corners, and accessibility semantics.
/// </summary>
public sealed class Button : MobileView
{
    private readonly TapGestureRecognizer _tapRecognizer;
    private string _text = string.Empty;
    private float _fontSize = 15f;
    private bool _isPressed;

    public string Text
    {
        get => _text;
        set
        {
            string next = value ?? string.Empty;
            if (!string.Equals(_text, next, StringComparison.Ordinal))
            {
                _text = next;
                InvalidateMeasure();
            }
        }
    }

    public float FontSize
    {
        get => _fontSize;
        set { if (!(_fontSize.Equals(value))) { _fontSize = value; InvalidateMeasure(); } }
    }

    public Color4 TextColor { get; set; } = Color4.White;
    public float CornerRadius { get; set; } = 8f;
    public Action? OnClick { get; set; }

    public Button(string text = "Button", Action? onClick = null)
    {
        _text = text ?? string.Empty;
        OnClick = onClick;
        BackgroundColor = Color4.GlacierBlue;
        Padding = new Thickness(16f, 10f);
        AccessibilityRole = SemanticsRole.Button;

        _tapRecognizer = new TapGestureRecognizer();
        _tapRecognizer.Tapped += () =>
        {
            if (IsEnabled) OnClick?.Invoke();
        };
        GestureRecognizers.Add(_tapRecognizer);
    }

    internal override void ProcessTouchWithArena(in TouchEvent touch, GestureArena? arena)
    {
        if (touch.Phase == TouchPhase.Began) _isPressed = true;
        else if (touch.Phase is TouchPhase.Ended or TouchPhase.Cancelled) _isPressed = false;
        base.ProcessTouchWithArena(in touch, arena);
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        var shaped = TextShaper.ShapeSingleLine(_text, Label.SemiBoldTypeface, _fontSize);
        float textW = shaped.Width;
        if (textW <= 0f && !string.IsNullOrEmpty(_text))
            textW = _text.Length * _fontSize * 0.55f;

        float measuredW = !float.IsNaN(Width) ? Width : textW + Padding.Horizontal + Margin.Horizontal;
        float measuredH = !float.IsNaN(Height) ? Height : _fontSize + Padding.Vertical + Margin.Vertical + 4f;

        ActualWidth = MathF.Min(availableWidth, measuredW);
        ActualHeight = MathF.Min(availableHeight, measuredH);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;

        bool pushed = BeginLayer(canvas);
        try
        {
            var bg = BackgroundColor;
            if (!IsEnabled)
                bg = new Color4(bg.R, bg.G, bg.B, (byte)(bg.A * 0.45f));
            else if (_isPressed)
                bg = new Color4((byte)Math.Max(0, bg.R - 24), (byte)Math.Max(0, bg.G - 24), (byte)Math.Max(0, bg.B - 24), bg.A);

            var bgPaint = SkiaScratchCache.AcquireFillPaint(bg.ToSKColor(), isAntialias: true);
            var rect = SkiaScratchCache.AcquireRoundRect(X, Y, X + ActualWidth, Y + ActualHeight, CornerRadius);
            canvas.DrawRoundRect(rect, bgPaint);

            if (!string.IsNullOrEmpty(_text))
            {
                var textPaint = SkiaScratchCache.AcquireTextPaint(Label.SemiBoldTypeface, _fontSize, TextColor.ToSKColor(), isAntialias: true);
                var shaped = TextShaper.ShapeSingleLine(_text, Label.SemiBoldTypeface, _fontSize);

                float textX = X + (ActualWidth - shaped.Width) * 0.5f;
                float baselineY = Y + (ActualHeight - shaped.Height) * 0.5f + shaped.Baseline;

                if (shaped.TextBlob != null)
                    canvas.DrawText(shaped.TextBlob, textX, baselineY, textPaint);
                else
                    canvas.DrawText(_text, textX, baselineY, textPaint);
            }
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
        builder.AddNode(
            parentId,
            SemanticsRole.Button,
            AccessibilityLabel ?? _text,
            string.Empty,
            AccessibilityHint ?? string.Empty,
            flags,
            SemanticsActions.Tap,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight));
    }
}
