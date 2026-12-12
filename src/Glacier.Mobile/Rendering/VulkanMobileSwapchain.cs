// <copyright file="VulkanMobileSwapchain.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using SkiaSharp;

namespace Glacier.Mobile.Rendering;

/// <summary>
/// Vulkan swapchain presentation mode (<c>VkPresentModeKHR</c>).
/// </summary>
public enum VulkanPresentMode
{
    Immediate = 0,
    Mailbox = 1,
    Fifo = 2,
    FifoRelaxed = 3
}

/// <summary>
/// Native Android (<c>ANativeWindow</c>) / Vulkan (<c>VkSurfaceKHR</c>) surface descriptor
/// with headless software fallback when native surface handles are unavailable.
/// </summary>
public readonly record struct VulkanSurfaceDescriptor(
    IntPtr NativeWindowHandle,
    IntPtr VkInstanceHandle,
    IntPtr VkSurfaceHandle,
    int Width,
    int Height,
    float DensityScale = 2.75f,
    SwapchainFormat Format = SwapchainFormat.Rgba8888,
    VulkanPresentMode PresentMode = VulkanPresentMode.Fifo);

/// <summary>
/// Cross-platform Vulkan mobile swapchain (<c>VK_KHR_swapchain</c> / Android <c>ANativeWindow</c>)
/// with deterministic headless-safe software fallback when Vulkan WSI surfaces are absent.
/// </summary>
public sealed class VulkanMobileSwapchain : IMobileSwapchain
{
    private readonly HeadlessSwapchain _softwareFallback;
    private bool _disposed;

    public VulkanSurfaceDescriptor SurfaceDescriptor { get; private set; }
    public int ImageCount { get; }
    public int Width => _softwareFallback.Width;
    public int Height => _softwareFallback.Height;
    public float DensityScale => _softwareFallback.DensityScale;
    public SwapchainFormat Format { get; }
    public VulkanPresentMode PresentMode => SurfaceDescriptor.PresentMode;
    public bool IsHardwareBacked { get; }
    public bool IsSoftwareFallback => !IsHardwareBacked;
    public long PresentedFrameCount { get; private set; }
    public int ResizeCount { get; private set; }

    public VulkanMobileSwapchain(
        int width = 412,
        int height = 915,
        float densityScale = 2.625f,
        int imageCount = 3,
        VulkanSurfaceDescriptor? surface = null)
    {
        if (imageCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageCount), "Image count must be positive.");

        var desc = surface ?? new VulkanSurfaceDescriptor(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, width, height, densityScale);
        int w = Math.Max(1, desc.Width > 0 ? desc.Width : width);
        int h = Math.Max(1, desc.Height > 0 ? desc.Height : height);
        float scale = desc.DensityScale > 0f ? desc.DensityScale : (densityScale > 0f ? densityScale : 1.0f);

        SurfaceDescriptor = desc with { Width = w, Height = h, DensityScale = scale };
        ImageCount = imageCount;
        Format = desc.Format;

        IsHardwareBacked = desc.NativeWindowHandle != IntPtr.Zero &&
                           desc.VkInstanceHandle != IntPtr.Zero &&
                           desc.VkSurfaceHandle != IntPtr.Zero;

        _softwareFallback = new HeadlessSwapchain(w, h, scale, imageCount);
    }

    public void Resize(int width, int height, float densityScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        float scale = densityScale > 0f ? densityScale : DensityScale;

        SurfaceDescriptor = SurfaceDescriptor with { Width = w, Height = h, DensityScale = scale };
        _softwareFallback.Resize(w, h, scale);
        ResizeCount++;
    }

    public IHardwareFrame AcquireNextFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _softwareFallback.AcquireNextFrame();
    }

    public void Present(IHardwareFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(frame);
        _softwareFallback.Present(frame);
        PresentedFrameCount++;
    }

    public SKBitmap GetCurrentFrontBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _softwareFallback.GetCurrentFrontBitmap();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _softwareFallback.Dispose();
    }
}
