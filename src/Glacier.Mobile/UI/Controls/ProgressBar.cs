namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using SkiaSharp;

/// <summary>
/// Rounded linear progress bar with spring-friendly normalized [0..1] progress state.
/// </summary>
public sealed class ProgressBar : MobileView
{
    private float _progress;

    public float Progress
    {
        get => _progress;
        set
        {
            float c = Math.Clamp(value, 0f, 1f);
            if (!(_progress.Equals(c)))
            {
                _progress = c;
                InvalidateRender();
            }
        }
    }

    public Color4 TrackColor { get; set; } = new(44, 52, 66, 255);
    public Color4 FillColor { get; set; } = Color4.GlacierBlue;

    public ProgressBar(float progress = 0f)
    {
        _progress = Math.Clamp(progress, 0f, 1f);
        Height = 8f;
        AccessibilityRole = SemanticsRole.ProgressBar;
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            float h = MathF.Max(2f, ActualHeight);
            float radius = h * 0.5f;

            var trackPaint = SkiaScratchCache.AcquireFillPaint(TrackColor.ToSKColor(), isAntialias: true);
            var trackRr = SkiaScratchCache.AcquireRoundRect(X, Y, X + ActualWidth, Y + h, radius);
            canvas.DrawRoundRect(trackRr, trackPaint);

            float fillW = ActualWidth * _progress;
            if (fillW > 0.5f)
            {
                var fillPaint = SkiaScratchCache.AcquireFillPaint(FillColor.ToSKColor(), isAntialias: true);
                var fillRr = SkiaScratchCache.AcquireRoundRect(X, Y, X + fillW, Y + h, radius);
                canvas.DrawRoundRect(fillRr, fillPaint);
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
        builder.AddNode(
            parentId,
            SemanticsRole.ProgressBar,
            AccessibilityLabel ?? "Progress",
            $"{_progress * 100f:F0}%",
            AccessibilityHint ?? string.Empty,
            SemanticsFlags.Enabled,
            SemanticsActions.None,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight));
    }
}
