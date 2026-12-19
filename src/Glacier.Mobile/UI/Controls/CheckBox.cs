namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using SkiaSharp;

/// <summary>
/// Interactive mobile checkbox control with vector checkmark rendering and accessibility semantics.
/// </summary>
public sealed class CheckBox : MobileView
{
    private readonly TapGestureRecognizer _tapRecognizer;
    private bool _isChecked;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked != value)
            {
                _isChecked = value;
                CheckedChanged?.Invoke(this, _isChecked);
                InvalidateRender();
            }
        }
    }

    public Color4 CheckedColor { get; set; } = Color4.GlacierBlue;
    public Color4 BorderColor { get; set; } = new(130, 145, 165, 255);
    public Color4 CheckMarkColor { get; set; } = Color4.White;
    public float CornerRadius { get; set; } = 5f;
    public event Action<CheckBox, bool>? CheckedChanged;

    public CheckBox(bool isChecked = false)
    {
        _isChecked = isChecked;
        Width = 28f;
        Height = 28f;
        AccessibilityRole = SemanticsRole.CheckBox;

        _tapRecognizer = new TapGestureRecognizer();
        _tapRecognizer.Tapped += () =>
        {
            if (IsEnabled) IsChecked = !IsChecked;
        };
        GestureRecognizers.Add(_tapRecognizer);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            float side = MathF.Max(16f, MathF.Min(ActualWidth, ActualHeight));
            float left = X + (ActualWidth - side) * 0.5f;
            float top = Y + (ActualHeight - side) * 0.5f;
            var rr = SkiaScratchCache.AcquireRoundRect(left, top, left + side, top + side, CornerRadius);

            if (_isChecked)
            {
                var fill = SkiaScratchCache.AcquireFillPaint(CheckedColor.ToSKColor(), isAntialias: true);
                canvas.DrawRoundRect(rr, fill);

                var stroke = SkiaScratchCache.AcquireStrokePaint(CheckMarkColor.ToSKColor(), MathF.Max(2f, side * 0.11f), isAntialias: true);
                canvas.DrawLine(left + side * 0.24f, top + side * 0.52f, left + side * 0.43f, top + side * 0.72f, stroke);
                canvas.DrawLine(left + side * 0.43f, top + side * 0.72f, left + side * 0.78f, top + side * 0.30f, stroke);
            }
            else
            {
                var stroke = SkiaScratchCache.AcquireStrokePaint(BorderColor.ToSKColor(), 2f, isAntialias: true);
                canvas.DrawRoundRect(rr, stroke);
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
        if (_isChecked) flags |= SemanticsFlags.Checked;
        builder.AddNode(
            parentId,
            SemanticsRole.CheckBox,
            AccessibilityLabel ?? "CheckBox",
            _isChecked ? "Checked" : "Unchecked",
            AccessibilityHint ?? string.Empty,
            flags,
            SemanticsActions.Tap,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight));
    }
}
