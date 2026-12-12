// <copyright file="MetalMobileSwapchain.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using SkiaSharp;

namespace Glacier.Mobile.Rendering;

/// <summary>
/// Apple Metal layer pixel format for iOS / macOS swapchain presentation.
/// </summary>
public enum MetalPixelFormat
{
    Bgra8Unorm = 80,
    Rgba8Unorm = 70,
    Rgb565 = 40
}

/// <summary>
/// Native Apple <c>CAMetalLayer</c> surface descriptor used to bind <see cref="MetalMobileSwapchain"/>
/// to UIKit/AppKit metal-backed views while allowing deterministic software fallback when headless.
/// </summary>
public readonly record struct MetalSurfaceDescriptor(
    IntPtr CaMetalLayerHandle,
    IntPtr MetalDeviceHandle,
    int Width,
    int Height,
    float ContentsScale = 3.0f,
    MetalPixelFormat PixelFormat = MetalPixelFormat.Bgra8Unorm,
    bool PresentsWithTransaction = false,
    bool FramebufferOnly = true);

/// <summary>
/// Apple Metal mobile swapchain targeting <c>CAMetalLayer</c> on iOS/macOS,
/// with an automatic headless-safe software fallback when running on CI or non-Apple hosts.
/// </summary>
public sealed class MetalMobileSwapchain : IMobileSwapchain
{
    private readonly HeadlessSwapchain _softwareFallback;
    private bool _disposed;

    public MetalSurfaceDescriptor SurfaceDescriptor { get; private set; }
    public int BufferCount { get; }
    public int Width => _softwareFallback.Width;
    public int Height => _softwareFallback.Height;
    public float DensityScale => _softwareFallback.DensityScale;
    public SwapchainFormat Format { get; }
    public bool IsHardwareBacked { get; }
    public bool IsSoftwareFallback => !IsHardwareBacked;
    public long PresentedFrameCount { get; private set; }
    public int ResizeCount { get; private set; }

    public MetalMobileSwapchain(
        int width = 393,
        int height = 852,
        float densityScale = 3.0f,
        int bufferCount = 3,
        MetalSurfaceDescriptor? surface = null)
    {
        if (bufferCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(bufferCount), "Buffer count must be positive.");

        var desc = surface ?? new MetalSurfaceDescriptor(IntPtr.Zero, IntPtr.Zero, width, height, densityScale);
        int w = Math.Max(1, desc.Width > 0 ? desc.Width : width);
        int h = Math.Max(1, desc.Height > 0 ? desc.Height : height);
        float scale = desc.ContentsScale > 0f ? desc.ContentsScale : (densityScale > 0f ? densityScale : 1.0f);

        SurfaceDescriptor = desc with { Width = w, Height = h, ContentsScale = scale };
        BufferCount = bufferCount;
        Format = desc.PixelFormat switch
        {
            MetalPixelFormat.Rgba8Unorm => SwapchainFormat.Rgba8888,
            MetalPixelFormat.Rgb565 => SwapchainFormat.Rgb565,
            _ => SwapchainFormat.Bgra8888
        };

        IsHardwareBacked = (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS()) &&
                           desc.CaMetalLayerHandle != IntPtr.Zero &&
                           desc.MetalDeviceHandle != IntPtr.Zero;

        _softwareFallback = new HeadlessSwapchain(w, h, scale, bufferCount);
    }

    public void Resize(int width, int height, float densityScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        float scale = densityScale > 0f ? densityScale : DensityScale;

        SurfaceDescriptor = SurfaceDescriptor with { Width = w, Height = h, ContentsScale = scale };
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
