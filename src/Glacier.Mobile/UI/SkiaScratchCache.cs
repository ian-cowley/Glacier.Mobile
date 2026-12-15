namespace Glacier.Mobile.UI;

using System;
using SkiaSharp;

/// <summary>
/// Thread-local scratch cache of SkiaSharp paint and round-rect objects to eliminate per-frame native allocations.
/// Includes deterministic cleanup via <see cref="ReleaseThreadCaches"/> for transient worker threads.
/// </summary>
internal static class SkiaScratchCache
{
    [ThreadStatic]
    private static SKPaint? t_fillPaint;

    [ThreadStatic]
    private static SKPaint? t_strokePaint;

    [ThreadStatic]
    private static SKPaint? t_textPaint;

    [ThreadStatic]
    private static SKRoundRect? t_roundRect;

    public static SKPaint AcquireFillPaint(SKColor color, bool isAntialias = false)
    {
        var paint = t_fillPaint ??= new SKPaint();
        paint.Color = color;
        paint.Style = SKPaintStyle.Fill;
        paint.IsAntialias = isAntialias;
        paint.Shader = null;
        return paint;
    }

    public static SKPaint AcquireStrokePaint(SKColor color, float strokeWidth, bool isAntialias = true, SKStrokeCap cap = SKStrokeCap.Round)
    {
        var paint = t_strokePaint ??= new SKPaint();
        paint.Color = color;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = strokeWidth;
        paint.StrokeCap = cap;
        paint.IsAntialias = isAntialias;
        paint.Shader = null;
        return paint;
    }

    public static SKPaint AcquireTextPaint(SKTypeface typeface, float textSize, SKColor color, bool isAntialias = true)
    {
        var paint = t_textPaint ??= new SKPaint();
        paint.Typeface = typeface;
        paint.TextSize = textSize;
        paint.Color = color;
        paint.Style = SKPaintStyle.Fill;
        paint.IsAntialias = isAntialias;
        paint.Shader = null;
        return paint;
    }

    public static SKRoundRect AcquireRoundRect(float left, float top, float right, float bottom, float radius)
    {
        var rect = t_roundRect ??= new SKRoundRect();
        rect.SetRect(new SKRect(left, top, right, bottom), radius, radius);
        return rect;
    }

    public static void ReleaseThreadCaches()
    {
        t_fillPaint?.Dispose();
        t_fillPaint = null;
        t_strokePaint?.Dispose();
        t_strokePaint = null;
        t_textPaint?.Dispose();
        t_textPaint = null;
        t_roundRect?.Dispose();
        t_roundRect = null;
    }
}
