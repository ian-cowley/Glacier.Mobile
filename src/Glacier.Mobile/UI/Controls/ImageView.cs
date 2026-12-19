namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using SkiaSharp;

public enum ImageScaleMode : byte
{
    AspectFit,
    AspectFill,
    Stretch
}

/// <summary>
/// Bitmap/vector image viewport rendering an <see cref="SKImage"/> with AspectFit/AspectFill/Stretch scaling.
/// </summary>
public sealed class ImageView : MobileView, IDisposable
{
    private SKImage? _image;
    private bool _ownsImage;
    private bool _disposed;

    public ImageScaleMode ScaleMode { get; set; } = ImageScaleMode.AspectFit;
    public float CornerRadius { get; set; }

    public SKImage? Image => _image;

    public ImageView()
    {
        AccessibilityRole = SemanticsRole.Image;
    }

    public void SetImage(SKImage? image, bool takeOwnership = false)
    {
        if (ReferenceEquals(_image, image)) return;
        if (_ownsImage) _image?.Dispose();
        _image = image;
        _ownsImage = takeOwnership;
        InvalidateMeasure();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float w = !float.IsNaN(Width) ? Width : (_image != null ? MathF.Min(availableWidth, _image.Width) : availableWidth);
        float h = !float.IsNaN(Height) ? Height : (_image != null ? MathF.Min(availableHeight, _image.Height) : availableHeight);
        ActualWidth = MathF.Max(0f, w);
        ActualHeight = MathF.Max(0f, h);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f || _disposed) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            if (_image == null || ActualWidth <= 0f || ActualHeight <= 0f) return;

            var dst = ComputeDestRect(_image.Width, _image.Height, new SKRect(X, Y, X + ActualWidth, Y + ActualHeight), ScaleMode);

            canvas.Save();
            if (CornerRadius > 0f)
                canvas.ClipRoundRect(SkiaScratchCache.AcquireRoundRect(X, Y, X + ActualWidth, Y + ActualHeight, CornerRadius));
            else if (ScaleMode == ImageScaleMode.AspectFill)
                canvas.ClipRect(new SKRect(X, Y, X + ActualWidth, Y + ActualHeight));

            var paint = SkiaScratchCache.AcquireFillPaint(SKColors.White, isAntialias: true);
            paint.FilterQuality = SKFilterQuality.Medium;
            canvas.DrawImage(_image, dst, paint);
            paint.FilterQuality = SKFilterQuality.None;
            canvas.Restore();
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    private static SKRect ComputeDestRect(int imgW, int imgH, SKRect bounds, ImageScaleMode mode)
    {
        if (imgW <= 0 || imgH <= 0 || mode == ImageScaleMode.Stretch)
            return bounds;

        float scaleX = bounds.Width / imgW;
        float scaleY = bounds.Height / imgH;
        float scale = mode == ImageScaleMode.AspectFill ? MathF.Max(scaleX, scaleY) : MathF.Min(scaleX, scaleY);
        float w = imgW * scale;
        float h = imgH * scale;
        float left = bounds.Left + (bounds.Width - w) * 0.5f;
        float top = bounds.Top + (bounds.Height - h) * 0.5f;
        return new SKRect(left, top, left + w, top + h);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsImage) _image?.Dispose();
        _image = null;
    }
}
