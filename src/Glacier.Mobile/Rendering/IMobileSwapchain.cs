namespace Glacier.Mobile.Rendering;

using System;
using SkiaSharp;

/// <summary>
/// Pixel format for hardware mobile swapchains.
/// </summary>
public enum SwapchainFormat
{
    Rgba8888,
    Bgra8888,
    Rgb565
}

/// <summary>
/// Explicit execution backend used by an <see cref="IMobileSwapchain"/> instance.
/// </summary>
public enum SwapchainBackendKind : byte
{
    HeadlessSoftware = 0,
    VulkanGpu = 1,
    MetalGpu = 2
}

/// <summary>
/// Integer surface damage rectangle for dirty-region tracking.
/// </summary>
public readonly record struct FrameDamageRect(int X, int Y, int Width, int Height);

/// <summary>
/// Disposable frame lease acquired from an active mobile swapchain.
/// </summary>
public interface IHardwareFrame : IDisposable
{
    SKCanvas Canvas { get; }
    long FrameIndex { get; }
}

/// <summary>
/// Hardware Abstraction Layer (HAL) swapchain interface decoupling Glacier.Mobile rendering
/// from platform windowing systems.
/// </summary>
public interface IMobileSwapchain : IDisposable
{
    int Width { get; }
    int Height { get; }
    float DensityScale { get; }
    SwapchainFormat Format { get; }

    void Resize(int width, int height, float densityScale);
    IHardwareFrame AcquireNextFrame();
    void Present(IHardwareFrame frame);
}

/// <summary>
/// Extended GPU-aware mobile swapchain contract exposing honest hardware backend telemetry
/// and Skia <see cref="GRContext"/> surface metadata without silent CPU spoofing.
/// </summary>
public interface IGpuMobileSwapchain : IMobileSwapchain
{
    SwapchainBackendKind BackendKind { get; }
    string ActiveDeviceName { get; }
    bool IsHardwareBacked { get; }
    bool IsSoftwareFallback { get; }
    GRContext? GraphicsContext { get; }
    long PresentedFrameCount { get; }
    int ResizeCount { get; }
}
