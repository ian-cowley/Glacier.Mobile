namespace Glacier.Mobile.UI.Controls;

using System;
using Glacier.Mobile.Accessibility;
using SkiaSharp;

/// <summary>
/// Built-in crisp vector icon glyphs for mobile navigation chrome and controls without external icon font assets.
/// </summary>
public enum IconKind : byte
{
    Home = 0,
    Back = 1,
    Close = 2,
    Settings = 3,
    Play = 4,
    Pause = 5,
    Check = 6,
    Search = 7,
    Chart = 8
}

/// <summary>
/// Vector-rendered mobile icon control.
/// </summary>
public sealed class Icon : MobileView
{
    public IconKind Kind { get; set; }
    public Color4 Color { get; set; } = Color4.White;
    public float StrokeWidth { get; set; } = 2f;

    public Icon(IconKind kind = IconKind.Home, float size = 24f)
    {
        Kind = kind;
        Width = size;
        Height = size;
        AccessibilityRole = SemanticsRole.Image;
        AccessibilityLabel = kind.ToString();
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);

            float s = MathF.Min(ActualWidth, ActualHeight);
            float l = X + (ActualWidth - s) * 0.5f;
            float t = Y + (ActualHeight - s) * 0.5f;
            var paint = SkiaScratchCache.AcquireStrokePaint(Color.ToSKColor(), StrokeWidth, isAntialias: true);

            switch (Kind)
            {
                case IconKind.Back:
                    canvas.DrawLine(l + s * 0.65f, t + s * 0.2f, l + s * 0.3f, t + s * 0.5f, paint);
                    canvas.DrawLine(l + s * 0.3f, t + s * 0.5f, l + s * 0.65f, t + s * 0.8f, paint);
                    break;
                case IconKind.Close:
                    canvas.DrawLine(l + s * 0.22f, t + s * 0.22f, l + s * 0.78f, t + s * 0.78f, paint);
                    canvas.DrawLine(l + s * 0.78f, t + s * 0.22f, l + s * 0.22f, t + s * 0.78f, paint);
                    break;
                case IconKind.Check:
                    canvas.DrawLine(l + s * 0.2f, t + s * 0.52f, l + s * 0.42f, t + s * 0.74f, paint);
                    canvas.DrawLine(l + s * 0.42f, t + s * 0.74f, l + s * 0.8f, t + s * 0.28f, paint);
                    break;
                case IconKind.Search:
                    canvas.DrawCircle(l + s * 0.44f, t + s * 0.44f, s * 0.24f, paint);
                    canvas.DrawLine(l + s * 0.61f, t + s * 0.61f, l + s * 0.82f, t + s * 0.82f, paint);
                    break;
                case IconKind.Pause:
                    canvas.DrawLine(l + s * 0.36f, t + s * 0.24f, l + s * 0.36f, t + s * 0.76f, paint);
                    canvas.DrawLine(l + s * 0.64f, t + s * 0.24f, l + s * 0.64f, t + s * 0.76f, paint);
                    break;
                case IconKind.Chart:
                    canvas.DrawLine(l + s * 0.22f, t + s * 0.75f, l + s * 0.22f, t + s * 0.45f, paint);
                    canvas.DrawLine(l + s * 0.50f, t + s * 0.75f, l + s * 0.50f, t + s * 0.25f, paint);
                    canvas.DrawLine(l + s * 0.78f, t + s * 0.75f, l + s * 0.78f, t + s * 0.38f, paint);
                    break;
                case IconKind.Settings:
                    canvas.DrawCircle(l + s * 0.5f, t + s * 0.5f, s * 0.26f, paint);
                    canvas.DrawCircle(l + s * 0.5f, t + s * 0.5f, s * 0.08f, paint);
                    break;
                case IconKind.Play:
                    canvas.DrawLine(l + s * 0.32f, t + s * 0.22f, l + s * 0.78f, t + s * 0.5f, paint);
                    canvas.DrawLine(l + s * 0.78f, t + s * 0.5f, l + s * 0.32f, t + s * 0.78f, paint);
                    canvas.DrawLine(l + s * 0.32f, t + s * 0.78f, l + s * 0.32f, t + s * 0.22f, paint);
                    break;
                default: // Home
                    canvas.DrawLine(l + s * 0.2f, t + s * 0.5f, l + s * 0.5f, t + s * 0.22f, paint);
                    canvas.DrawLine(l + s * 0.5f, t + s * 0.22f, l + s * 0.8f, t + s * 0.5f, paint);
                    canvas.DrawRect(l + s * 0.3f, t + s * 0.5f, s * 0.4f, s * 0.28f, paint);
                    break;
            }
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }
}
