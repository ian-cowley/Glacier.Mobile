// <copyright file="MetalMobileSwapchain.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using System.Runtime.Versioning;
using Glacier.Mobile.Rendering.Metal;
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
/// to UIKit/AppKit metal-backed views. When <see cref="AllowHeadlessFallback"/> is <c>false</c>,
/// constructing on non-Apple hosts or without valid Metal handles throws <see cref="PlatformNotSupportedException"/>.
/// </summary>
public readonly record struct MetalSurfaceDescriptor(
    IntPtr CaMetalLayerHandle,
    IntPtr MetalDeviceHandle,
    int Width,
    int Height,
    float ContentsScale = 3.0f,
    MetalPixelFormat PixelFormat = MetalPixelFormat.Bgra8Unorm,
    bool PresentsWithTransaction = false,
    bool FramebufferOnly = true,
    bool AllowHeadlessFallback = true);

/// <summary>
/// Apple Metal mobile swapchain targeting <c>CAMetalLayer</c> on iOS/macOS,
/// with honest hardware gating and explicit headless software fallback when configured for CI.
/// </summary>
public sealed class MetalMobileSwapchain : IGpuMobileSwapchain
{
    private readonly HeadlessSwapchain? _softwareFallback;
    private readonly IntPtr _metalLayer;
    private readonly IntPtr _metalDevice;
    private readonly IntPtr _commandQueue;
    private readonly GRContext? _grContext;
#if IOS || MACCATALYST || MACOS
    private long _frameIndex;
#endif
    private bool _disposed;

    public MetalSurfaceDescriptor SurfaceDescriptor { get; private set; }
    public int BufferCount { get; }
    public int Width => _softwareFallback?.Width ?? SurfaceDescriptor.Width;
    public int Height => _softwareFallback?.Height ?? SurfaceDescriptor.Height;
    public float DensityScale => _softwareFallback?.DensityScale ?? SurfaceDescriptor.ContentsScale;
    public SwapchainFormat Format { get; }
    public SwapchainBackendKind BackendKind { get; }
    public string ActiveDeviceName { get; }
    public bool IsHardwareBacked => BackendKind == SwapchainBackendKind.MetalGpu;
    public bool IsSoftwareFallback => !IsHardwareBacked;
    public GRContext? GraphicsContext => _grContext;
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

        bool isAppleHost = OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();
        bool hasHandles = desc.CaMetalLayerHandle != IntPtr.Zero;

        if (!isAppleHost)
        {
            if (hasHandles || desc.MetalDeviceHandle != IntPtr.Zero || !desc.AllowHeadlessFallback)
            {
                throw new PlatformNotSupportedException(
                    "MetalMobileSwapchain hardware presentation is only supported on iOS, Mac Catalyst, and macOS.");
            }

            BackendKind = SwapchainBackendKind.HeadlessSoftware;
            ActiveDeviceName = "Headless Software Fallback (Skia CPU)";
            _softwareFallback = new HeadlessSwapchain(w, h, scale, bufferCount);
            return;
        }

        if (!hasHandles)
        {
            if (!desc.AllowHeadlessFallback)
            {
                throw new InvalidOperationException(
                    "MetalMobileSwapchain requires a valid CAMetalLayer handle when AllowHeadlessFallback is false.");
            }

            BackendKind = SwapchainBackendKind.HeadlessSoftware;
            ActiveDeviceName = "Headless Software Fallback (Skia CPU)";
            _softwareFallback = new HeadlessSwapchain(w, h, scale, bufferCount);
            return;
        }

        _metalLayer = desc.CaMetalLayerHandle;
        _metalDevice = desc.MetalDeviceHandle != IntPtr.Zero
            ? desc.MetalDeviceHandle
            : MetalLayerInterop.MTLCreateSystemDefaultDevice();

        if (_metalDevice == IntPtr.Zero)
            throw new PlatformNotSupportedException("MTLCreateSystemDefaultDevice returned IntPtr.Zero.");

        _commandQueue = MetalLayerInterop.objc_msgSend_IntPtr(_metalDevice, MetalLayerInterop.sel_registerName("newCommandQueue"));
        if (_commandQueue == IntPtr.Zero)
            throw new InvalidOperationException("Failed to create MTLCommandQueue on Metal device.");

        ConfigureMetalLayer(w, h, scale, desc);
        _grContext = CreateMetalGrContext(_metalDevice, _commandQueue);
        BackendKind = SwapchainBackendKind.MetalGpu;
        ActiveDeviceName = "Apple Metal GPU";
    }

    private void ConfigureMetalLayer(int w, int h, float scale, MetalSurfaceDescriptor desc)
    {
        MetalLayerInterop.objc_msgSend_IntPtrArg(_metalLayer, MetalLayerInterop.sel_registerName("setDevice:"), _metalDevice);
        MetalLayerInterop.objc_msgSend_NuintArg(_metalLayer, MetalLayerInterop.sel_registerName("setPixelFormat:"), (nuint)desc.PixelFormat);
        MetalLayerInterop.objc_msgSend_BoolArg(_metalLayer, MetalLayerInterop.sel_registerName("setFramebufferOnly:"), desc.FramebufferOnly);
        MetalLayerInterop.objc_msgSend_BoolArg(_metalLayer, MetalLayerInterop.sel_registerName("setPresentsWithTransaction:"), desc.PresentsWithTransaction);
        MetalLayerInterop.objc_msgSend_DoubleArg(_metalLayer, MetalLayerInterop.sel_registerName("setContentsScale:"), scale);
        MetalLayerInterop.objc_msgSend_CGSize(_metalLayer, MetalLayerInterop.sel_registerName("setDrawableSize:"),
            new MetalLayerInterop.CGSize { Width = w * scale, Height = h * scale });
    }

    private static GRContext? CreateMetalGrContext(IntPtr device, IntPtr queue)
    {
#if IOS || MACCATALYST || MACOS
        var mtlCtx = new GRMtlBackendContext
        {
            DeviceHandle = device,
            QueueHandle = queue
        };
        return GRContext.CreateMetal(mtlCtx)
            ?? throw new InvalidOperationException("SkiaSharp GRContext.CreateMetal returned null.");
#else
        throw new PlatformNotSupportedException("Metal GRContext requires an Apple TFM (net10.0-ios / osx-arm64).");
#endif
    }

    public void Resize(int width, int height, float densityScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        float scale = densityScale > 0f ? densityScale : DensityScale;

        SurfaceDescriptor = SurfaceDescriptor with { Width = w, Height = h, ContentsScale = scale };

        if (_softwareFallback != null)
        {
            _softwareFallback.Resize(w, h, scale);
        }
        else if (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            MetalLayerInterop.objc_msgSend_DoubleArg(_metalLayer, MetalLayerInterop.sel_registerName("setContentsScale:"), scale);
            MetalLayerInterop.objc_msgSend_CGSize(_metalLayer, MetalLayerInterop.sel_registerName("setDrawableSize:"),
                new MetalLayerInterop.CGSize { Width = w * scale, Height = h * scale });
        }

        ResizeCount++;
    }

    public IHardwareFrame AcquireNextFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_softwareFallback != null)
            return _softwareFallback.AcquireNextFrame();

#if IOS || MACCATALYST || MACOS
        _frameIndex++;
        IntPtr drawable = MetalLayerInterop.objc_msgSend_IntPtr(_metalLayer, MetalLayerInterop.sel_registerName("nextDrawable"));
        if (drawable == IntPtr.Zero)
            throw new InvalidOperationException("CAMetalLayer.nextDrawable returned IntPtr.Zero.");

        IntPtr texture = MetalLayerInterop.objc_msgSend_IntPtr(drawable, MetalLayerInterop.sel_registerName("texture"));
        var mtlInfo = new GRMtlTextureInfo(texture);
        int physW = (int)MathF.Max(1f, SurfaceDescriptor.Width * SurfaceDescriptor.ContentsScale);
        int physH = (int)MathF.Max(1f, SurfaceDescriptor.Height * SurfaceDescriptor.ContentsScale);
        var renderTarget = new GRBackendRenderTarget(physW, physH, 1, mtlInfo);
        var colorType = Format == SwapchainFormat.Rgba8888 ? SKColorType.Rgba8888 : SKColorType.Bgra8888;
        var surface = SKSurface.Create(_grContext!, renderTarget, GRSurfaceOrigin.TopLeft, colorType)
            ?? throw new InvalidOperationException("SKSurface.Create failed for CAMetalDrawable texture.");
        renderTarget.Dispose();
        return new MetalHardwareFrame(surface, drawable, _frameIndex);
#else
        throw new PlatformNotSupportedException("Metal hardware frames require an Apple runtime.");
#endif
    }

    public void Present(IHardwareFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(frame);

        if (_softwareFallback != null)
        {
            _softwareFallback.Present(frame);
            PresentedFrameCount++;
            return;
        }

#if IOS || MACCATALYST || MACOS
        if (frame is MetalHardwareFrame mf)
        {
            mf.Surface.Flush();
            _grContext!.Flush(submit: true);
            IntPtr cmdBuf = MetalLayerInterop.objc_msgSend_IntPtr(_commandQueue, MetalLayerInterop.sel_registerName("commandBuffer"));
            MetalLayerInterop.objc_msgSend_IntPtrArg(cmdBuf, MetalLayerInterop.sel_registerName("presentDrawable:"), mf.Drawable);
            MetalLayerInterop.objc_msgSend_Void(cmdBuf, MetalLayerInterop.sel_registerName("commit"));
        }
        PresentedFrameCount++;
#else
        throw new PlatformNotSupportedException("Metal presentation requires an Apple runtime.");
#endif
    }

    public SKBitmap GetCurrentFrontBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_softwareFallback != null)
            return _softwareFallback.GetCurrentFrontBitmap();

        throw new NotSupportedException("CPU bitmap readback is unsupported on framebuffer-only CAMetalLayer surfaces.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _softwareFallback?.Dispose();
        _grContext?.Dispose();
        if (_commandQueue != IntPtr.Zero && (OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst()))
        {
            MetalLayerInterop.objc_msgSend_Void(_commandQueue, MetalLayerInterop.sel_registerName("release"));
        }
    }

#if IOS || MACCATALYST || MACOS
    private sealed class MetalHardwareFrame : IHardwareFrame
    {
        public SKSurface Surface { get; }
        public IntPtr Drawable { get; }
        public SKCanvas Canvas => Surface.Canvas;
        public long FrameIndex { get; }

        public MetalHardwareFrame(SKSurface surface, IntPtr drawable, long frameIndex)
        {
            Surface = surface;
            Drawable = drawable;
            FrameIndex = frameIndex;
        }

        public void Dispose()
        {
            Surface.Dispose();
        }
    }
#endif
}
