namespace Glacier.Mobile.Rendering;

using System;
using Glacier.Mobile.UI;

/// <summary>
/// Device display orientation for mobile layouts and Vulkan surface pre-rotation.
/// </summary>
public enum DisplayOrientation : byte
{
    Portrait = 0,
    LandscapeLeft = 1,
    PortraitUpsideDown = 2,
    LandscapeRight = 3
}

/// <summary>
/// Physical, logical, safe-area, and variable-refresh-rate specifications for mobile devices.
/// </summary>
public record DisplayMetrics
{
    public float Width { get; init; } = 393f; // iPhone 16 / Pixel 8 logical width
    public float Height { get; init; } = 852f; // iPhone 16 / Pixel 8 logical height
    public float ScaleFactor { get; init; } = 3.0f; // Retina @3x
    public int TargetRefreshRateHz { get; init; } = 120; // ProMotion / Smooth Display
    public float MinRefreshRateHz { get; init; } = 60f;
    public float MaxRefreshRateHz { get; init; } = 120f;
    public DisplayOrientation Orientation { get; init; } = DisplayOrientation.Portrait;
    public Thickness SafeAreaInsets { get; init; } = Thickness.Zero;
    public Thickness ImeInsets { get; init; } = Thickness.Zero;

    public float FrameIntervalSeconds => 1.0f / Math.Max(1, TargetRefreshRateHz);

    public float PhysicalWidth => Width * ScaleFactor;
    public float PhysicalHeight => Height * ScaleFactor;

    /// <summary>
    /// Combined insets accounting for both system safe-area cutouts/bars and the active software IME.
    /// </summary>
    public Thickness EffectiveContentInsets => new(
        MathF.Max(SafeAreaInsets.Left, ImeInsets.Left),
        MathF.Max(SafeAreaInsets.Top, ImeInsets.Top),
        MathF.Max(SafeAreaInsets.Right, ImeInsets.Right),
        MathF.Max(SafeAreaInsets.Bottom, ImeInsets.Bottom));

    public static readonly DisplayMetrics DefaultPhone = new();

    public static readonly DisplayMetrics DefaultPhoneSafeArea = new()
    {
        SafeAreaInsets = new Thickness(0f, 59f, 0f, 34f)
    };

    public static readonly DisplayMetrics DefaultTablet = new()
    {
        Width = 834f,
        Height = 1194f,
        ScaleFactor = 2.0f,
        SafeAreaInsets = new Thickness(0f, 24f, 0f, 20f)
    };
}
