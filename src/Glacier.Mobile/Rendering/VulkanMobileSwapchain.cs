// <copyright file="VulkanMobileSwapchain.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using System.Runtime.InteropServices;
using System.Text;
using Glacier.Mobile.Rendering.Vulkan;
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
/// Native Android (<c>ANativeWindow</c>), Win32 (<c>HWND</c>), Xlib/Wayland, or Vulkan (<c>VkSurfaceKHR</c>) surface descriptor.
/// When <see cref="AllowHeadlessFallback"/> is <c>false</c>, missing or invalid Vulkan WSI/GPU initialization
/// throws loudly instead of silently reverting to CPU rendering.
/// </summary>
public readonly record struct VulkanSurfaceDescriptor(
    IntPtr NativeWindowHandle,
    IntPtr VkInstanceHandle,
    IntPtr VkSurfaceHandle,
    int Width,
    int Height,
    float DensityScale = 2.75f,
    SwapchainFormat Format = SwapchainFormat.Rgba8888,
    VulkanPresentMode PresentMode = VulkanPresentMode.Fifo,
    IntPtr NativeDisplayHandle = default,
    bool AllowHeadlessFallback = true,
    bool UseOffscreenGpu = false);

/// <summary>
/// Cross-platform Vulkan mobile swapchain (<c>VK_KHR_swapchain</c> + SkiaSharp <see cref="GRContext"/>)
/// with explicit hardware vs. headless software execution reporting.
/// </summary>
public sealed unsafe class VulkanMobileSwapchain : IGpuMobileSwapchain
{
    private readonly HeadlessSwapchain? _softwareFallback;
    private readonly bool _ownsInstance;
    private readonly bool _ownsSurface;
    private readonly bool _useOffscreenGpu;
    private bool _disposed;

    // Vulkan native handles
    private IntPtr _vulkanLib;
    private IntPtr _vkInstance;
    private ulong _vkSurface;
    private IntPtr _vkPhysicalDevice;
    private IntPtr _vkDevice;
    private IntPtr _vkQueue;
    private uint _queueFamilyIndex;
    private ulong _vkSwapchain;
    private ulong _commandPool;
    private IntPtr[] _acquireCommandBuffers = [];
    private IntPtr[] _presentCommandBuffers = [];
    private ulong[] _swapchainImages = [];
    private ulong[] _imagesInFlight = [];
    private int[] _imageLayouts = [];
    private ulong[] _imageAvailableSemaphores = [];
    private ulong[] _renderFinishedSemaphores = [];
    private ulong[] _inFlightFences = [];
    private GRContext? _grContext;
    private SKSurface? _offscreenGpuSurface;
    private int _vkFormat = VulkanWsiInterop.VK_FORMAT_R8G8B8A8_UNORM;
    private int _vkColorSpace = VulkanWsiInterop.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR;
    private uint _imageUsage = VulkanWsiInterop.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
    private int _frameSlot;
    private long _frameIndex;
    private uint _currentAcquiredImageIndex;
    private int _width;
    private int _height;
    private float _densityScale;

    // Vulkan function pointers
    private delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr> _vkGetInstanceProcAddr;
    private delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr> _vkGetDeviceProcAddr;
    private delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> _vkDestroyInstance;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void> _vkDestroySurfaceKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, uint*, IntPtr*, int> _vkEnumeratePhysicalDevices;
    private delegate* unmanaged[Cdecl]<IntPtr, byte*, void> _vkGetPhysicalDeviceProperties;
    private delegate* unmanaged[Cdecl]<IntPtr, uint*, VulkanWsiInterop.VkQueueFamilyProperties*, void> _vkGetPhysicalDeviceQueueFamilyProperties;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, ulong, out uint, int> _vkGetPhysicalDeviceSurfaceSupportKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkDeviceCreateInfo*, IntPtr, out IntPtr, int> _vkCreateDevice;
    private delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> _vkDestroyDevice;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, uint, out IntPtr, void> _vkGetDeviceQueue;
    private delegate* unmanaged[Cdecl]<IntPtr, int> _vkDeviceWaitIdle;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, out VulkanWsiInterop.VkSurfaceCapabilitiesKHR, int> _vkGetPhysicalDeviceSurfaceCapabilitiesKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, uint*, VulkanWsiInterop.VkSurfaceFormatKHR*, int> _vkGetPhysicalDeviceSurfaceFormatsKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, uint*, int*, int> _vkGetPhysicalDeviceSurfacePresentModesKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkSwapchainCreateInfoKHR*, IntPtr, out ulong, int> _vkCreateSwapchainKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void> _vkDestroySwapchainKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, uint*, ulong*, int> _vkGetSwapchainImagesKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, ulong, ulong, ulong, out uint, int> _vkAcquireNextImageKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkPresentInfoKHR*, int> _vkQueuePresentKHR;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkCommandPoolCreateInfo*, IntPtr, out ulong, int> _vkCreateCommandPool;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void> _vkDestroyCommandPool;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkCommandBufferAllocateInfo*, IntPtr*, int> _vkAllocateCommandBuffers;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, int> _vkResetCommandBuffer;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkCommandBufferBeginInfo*, int> _vkBeginCommandBuffer;
    private delegate* unmanaged[Cdecl]<IntPtr, int> _vkEndCommandBuffer;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint, VulkanWsiInterop.VkImageMemoryBarrier*, void> _vkCmdPipelineBarrier;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkSemaphoreCreateInfo*, IntPtr, out ulong, int> _vkCreateSemaphore;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void> _vkDestroySemaphore;
    private delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkFenceCreateInfo*, IntPtr, out ulong, int> _vkCreateFence;
    private delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void> _vkDestroyFence;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, ulong*, uint, ulong, int> _vkWaitForFences;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, ulong*, int> _vkResetFences;
    private delegate* unmanaged[Cdecl]<IntPtr, uint, VulkanWsiInterop.VkSubmitInfo*, ulong, int> _vkQueueSubmit;

    public static bool IsVulkanLoaderAvailable
    {
        get
        {
            if (!VulkanWsiInterop.TryLoadVulkanLoader(out IntPtr lib))
                return false;
            bool ok = NativeLibrary.TryGetExport(lib, "vkCreateInstance", out _) &&
                      NativeLibrary.TryGetExport(lib, "vkGetInstanceProcAddr", out _);
            NativeLibrary.Free(lib);
            return ok;
        }
    }

    public VulkanSurfaceDescriptor SurfaceDescriptor { get; private set; }
    public int ImageCount { get; }
    public int Width => _softwareFallback?.Width ?? _width;
    public int Height => _softwareFallback?.Height ?? _height;
    public float DensityScale => _softwareFallback?.DensityScale ?? _densityScale;
    public SwapchainFormat Format { get; private set; }
    public VulkanPresentMode PresentMode => SurfaceDescriptor.PresentMode;
    public SwapchainBackendKind BackendKind { get; }
    public string ActiveDeviceName { get; private set; } = "Headless Software Fallback (Skia CPU)";
    public bool IsHardwareBacked => BackendKind == SwapchainBackendKind.VulkanGpu;
    public bool IsSoftwareFallback => !IsHardwareBacked;
    public GRContext? GraphicsContext => _grContext;
    public uint CurrentPreTransform { get; private set; } = VulkanWsiInterop.VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR;
    public IntPtr InstanceHandle => _vkInstance;
    public IntPtr DeviceHandle => _vkDevice;
    public ulong SwapchainHandle => _vkSwapchain;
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
        _width = w;
        _height = h;
        _densityScale = scale;

        bool hasSurfaceRequest = desc.NativeWindowHandle != IntPtr.Zero ||
                                 desc.VkSurfaceHandle != IntPtr.Zero ||
                                 desc.UseOffscreenGpu;

        if (!hasSurfaceRequest)
        {
            if (!desc.AllowHeadlessFallback)
            {
                throw new InvalidOperationException(
                    "VulkanMobileSwapchain has no native surface and AllowHeadlessFallback is false.");
            }

            BackendKind = SwapchainBackendKind.HeadlessSoftware;
            _softwareFallback = new HeadlessSwapchain(w, h, scale, imageCount);
            return;
        }

        _useOffscreenGpu = desc.UseOffscreenGpu && desc.NativeWindowHandle == IntPtr.Zero && desc.VkSurfaceHandle == IntPtr.Zero;
        _ownsInstance = desc.VkInstanceHandle == IntPtr.Zero;
        _ownsSurface = desc.VkSurfaceHandle == IntPtr.Zero && !_useOffscreenGpu;

        try
        {
            InitializeVulkan(desc);
            BackendKind = SwapchainBackendKind.VulkanGpu;
        }
        catch
        {
            DisposeVulkanResources();
            throw;
        }
    }

    public static VulkanMobileSwapchain CreateOffscreenGpu(
        int width = 412,
        int height = 915,
        float densityScale = 2.625f,
        SwapchainFormat format = SwapchainFormat.Rgba8888)
    {
        return new VulkanMobileSwapchain(
            width,
            height,
            densityScale,
            imageCount: 2,
            surface: new VulkanSurfaceDescriptor(
                NativeWindowHandle: IntPtr.Zero,
                VkInstanceHandle: IntPtr.Zero,
                VkSurfaceHandle: IntPtr.Zero,
                Width: width,
                Height: height,
                DensityScale: densityScale,
                Format: format,
                AllowHeadlessFallback: false,
                UseOffscreenGpu: true));
    }

    private void InitializeVulkan(in VulkanSurfaceDescriptor desc)
    {
        if (!VulkanWsiInterop.TryLoadVulkanLoader(out _vulkanLib))
        {
            throw new PlatformNotSupportedException("Vulkan loader (vulkan-1.dll / libvulkan.so.1) is unavailable on this host.");
        }

        if (!NativeLibrary.TryGetExport(_vulkanLib, "vkGetInstanceProcAddr", out IntPtr gipa) ||
            !NativeLibrary.TryGetExport(_vulkanLib, "vkCreateInstance", out IntPtr createInstFn) ||
            !NativeLibrary.TryGetExport(_vulkanLib, "vkDestroyInstance", out IntPtr destroyInstFn))
        {
            throw new PlatformNotSupportedException("Vulkan loader is missing required instance entry points.");
        }

        _vkGetInstanceProcAddr = (delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)gipa;
        _vkDestroyInstance = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)destroyInstFn;

        if (_ownsInstance)
        {
            var vkCreateInstance = (delegate* unmanaged[Cdecl]<VulkanWsiInterop.VkInstanceCreateInfo*, IntPtr, out IntPtr, int>)createInstFn;
            _vkInstance = CreateVkInstance(vkCreateInstance, !_useOffscreenGpu);
        }
        else
        {
            _vkInstance = desc.VkInstanceHandle;
        }

        LoadInstanceProcs();

        if (!_useOffscreenGpu)
        {
            _vkSurface = desc.VkSurfaceHandle != IntPtr.Zero
                ? (ulong)desc.VkSurfaceHandle.ToInt64()
                : CreateVkSurface(desc.NativeWindowHandle, desc.NativeDisplayHandle);
        }

        SelectPhysicalDeviceAndCreateDevice(!_useOffscreenGpu);
        LoadDeviceProcs();
        CreateGrContext();

        if (_useOffscreenGpu)
        {
            CreateOffscreenGpuSurface(_width, _height);
        }
        else
        {
            CreateCommandSyncAndSwapchain(_width, _height);
        }
    }

    private IntPtr CreateVkInstance(
        delegate* unmanaged[Cdecl]<VulkanWsiInterop.VkInstanceCreateInfo*, IntPtr, out IntPtr, int> vkCreateInstance,
        bool enableWsiExtensions)
    {
        ReadOnlySpan<byte> appName = "Glacier.Mobile\0"u8;
        ReadOnlySpan<byte> engName = "GlacierEngine\0"u8;
        ReadOnlySpan<byte> surfExt = "VK_KHR_surface\0"u8;
        ReadOnlySpan<byte> platformExt = OperatingSystem.IsWindows()
            ? "VK_KHR_win32_surface\0"u8
            : OperatingSystem.IsAndroid()
                ? "VK_KHR_android_surface\0"u8
                : SurfaceDescriptor.NativeDisplayHandle != IntPtr.Zero
                    ? "VK_KHR_xlib_surface\0"u8
                    : "VK_KHR_wayland_surface\0"u8;

        fixed (byte* pApp = appName)
        fixed (byte* pEng = engName)
        fixed (byte* pSurfExt = surfExt)
        fixed (byte* pPlatExt = platformExt)
        {
            var appInfo = new VulkanWsiInterop.VkApplicationInfo
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_APPLICATION_INFO,
                pApplicationName = pApp,
                applicationVersion = VulkanWsiInterop.MakeApiVersion(2, 0),
                pEngineName = pEng,
                engineVersion = VulkanWsiInterop.MakeApiVersion(2, 0),
                apiVersion = VulkanWsiInterop.MakeApiVersion(1, 1)
            };

            byte** exts = stackalloc byte*[2];
            exts[0] = pSurfExt;
            exts[1] = pPlatExt;

            var createInfo = new VulkanWsiInterop.VkInstanceCreateInfo
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,
                pApplicationInfo = &appInfo,
                enabledExtensionCount = enableWsiExtensions ? 2u : 0u,
                ppEnabledExtensionNames = enableWsiExtensions ? exts : null
            };

            int res = vkCreateInstance(&createInfo, IntPtr.Zero, out IntPtr instance);
            if (res != VulkanWsiInterop.VK_SUCCESS || instance == IntPtr.Zero)
            {
                throw new InvalidOperationException($"vkCreateInstance failed with VkResult {res}.");
            }
            return instance;
        }
    }

    private IntPtr GetInstanceProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* p = utf8)
        {
            IntPtr fn = _vkGetInstanceProcAddr(_vkInstance, p);
            if (fn == IntPtr.Zero)
                throw new PlatformNotSupportedException($"Vulkan instance entry point '{name}' is unavailable.");
            return fn;
        }
    }

    private IntPtr GetDeviceProc(string name)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* p = utf8)
        {
            IntPtr fn = _vkGetDeviceProcAddr(_vkDevice, p);
            if (fn == IntPtr.Zero)
                throw new PlatformNotSupportedException($"Vulkan device entry point '{name}' is unavailable.");
            return fn;
        }
    }

    private void LoadInstanceProcs()
    {
        _vkEnumeratePhysicalDevices = (delegate* unmanaged[Cdecl]<IntPtr, uint*, IntPtr*, int>)GetInstanceProc("vkEnumeratePhysicalDevices");
        _vkGetPhysicalDeviceProperties = (delegate* unmanaged[Cdecl]<IntPtr, byte*, void>)GetInstanceProc("vkGetPhysicalDeviceProperties");
        _vkGetPhysicalDeviceQueueFamilyProperties = (delegate* unmanaged[Cdecl]<IntPtr, uint*, VulkanWsiInterop.VkQueueFamilyProperties*, void>)GetInstanceProc("vkGetPhysicalDeviceQueueFamilyProperties");
        _vkCreateDevice = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkDeviceCreateInfo*, IntPtr, out IntPtr, int>)GetInstanceProc("vkCreateDevice");
        _vkGetDeviceProcAddr = (delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)GetInstanceProc("vkGetDeviceProcAddr");

        if (!_useOffscreenGpu)
        {
            _vkDestroySurfaceKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void>)GetInstanceProc("vkDestroySurfaceKHR");
            _vkGetPhysicalDeviceSurfaceSupportKHR = (delegate* unmanaged[Cdecl]<IntPtr, uint, ulong, out uint, int>)GetInstanceProc("vkGetPhysicalDeviceSurfaceSupportKHR");
            _vkGetPhysicalDeviceSurfaceCapabilitiesKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, out VulkanWsiInterop.VkSurfaceCapabilitiesKHR, int>)GetInstanceProc("vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
            _vkGetPhysicalDeviceSurfaceFormatsKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, uint*, VulkanWsiInterop.VkSurfaceFormatKHR*, int>)GetInstanceProc("vkGetPhysicalDeviceSurfaceFormatsKHR");
            _vkGetPhysicalDeviceSurfacePresentModesKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, uint*, int*, int>)GetInstanceProc("vkGetPhysicalDeviceSurfacePresentModesKHR");
        }
    }

    private ulong CreateVkSurface(IntPtr nativeWindow, IntPtr nativeDisplay)
    {
        if (nativeWindow == IntPtr.Zero)
            throw new ArgumentException("A valid native window handle is required for Vulkan WSI surface creation.");

        ulong surface = 0;
        if (OperatingSystem.IsWindows())
        {
            var createWin32 = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkWin32SurfaceCreateInfoKHR*, IntPtr, out ulong, int>)
                GetInstanceProc("vkCreateWin32SurfaceKHR");
            var info = new VulkanWsiInterop.VkWin32SurfaceCreateInfoKHR
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR,
                hinstance = VulkanWsiInterop.GetModuleHandleW(IntPtr.Zero),
                hwnd = nativeWindow
            };
            int res = createWin32(_vkInstance, &info, IntPtr.Zero, out surface);
            if (res != VulkanWsiInterop.VK_SUCCESS || surface == 0)
                throw new InvalidOperationException($"vkCreateWin32SurfaceKHR failed with VkResult {res}.");
        }
        else if (OperatingSystem.IsAndroid())
        {
            var createAndroid = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkAndroidSurfaceCreateInfoKHR*, IntPtr, out ulong, int>)
                GetInstanceProc("vkCreateAndroidSurfaceKHR");
            var info = new VulkanWsiInterop.VkAndroidSurfaceCreateInfoKHR
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_ANDROID_SURFACE_CREATE_INFO_KHR,
                window = nativeWindow
            };
            int res = createAndroid(_vkInstance, &info, IntPtr.Zero, out surface);
            if (res != VulkanWsiInterop.VK_SUCCESS || surface == 0)
                throw new InvalidOperationException($"vkCreateAndroidSurfaceKHR failed with VkResult {res}.");
        }
        else if (nativeDisplay != IntPtr.Zero)
        {
            var createXlib = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkXlibSurfaceCreateInfoKHR*, IntPtr, out ulong, int>)
                GetInstanceProc("vkCreateXlibSurfaceKHR");
            var info = new VulkanWsiInterop.VkXlibSurfaceCreateInfoKHR
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR,
                dpy = nativeDisplay,
                window = nativeWindow
            };
            int res = createXlib(_vkInstance, &info, IntPtr.Zero, out surface);
            if (res != VulkanWsiInterop.VK_SUCCESS || surface == 0)
                throw new InvalidOperationException($"vkCreateXlibSurfaceKHR failed with VkResult {res}.");
        }
        else
        {
            throw new PlatformNotSupportedException("Unsupported platform or missing display handle for Vulkan WSI surface.");
        }

        return surface;
    }

    private void SelectPhysicalDeviceAndCreateDevice(bool requireWsi)
    {
        uint deviceCount = 0;
        if (_vkEnumeratePhysicalDevices(_vkInstance, &deviceCount, null) != VulkanWsiInterop.VK_SUCCESS || deviceCount == 0)
            throw new PlatformNotSupportedException("No Vulkan physical devices detected.");

        IntPtr* devs = stackalloc IntPtr[(int)Math.Min(deviceCount, 16u)];
        uint count = Math.Min(deviceCount, 16u);
        if (_vkEnumeratePhysicalDevices(_vkInstance, &count, devs) != VulkanWsiInterop.VK_SUCCESS || count == 0)
            throw new InvalidOperationException("Failed to enumerate Vulkan physical devices.");

        IntPtr chosenDevice = IntPtr.Zero;
        uint chosenFamily = 0;
        int bestScore = -1;
        string chosenName = "Vulkan GPU";

        byte* propsBuf = stackalloc byte[1024];
        var qProps = stackalloc VulkanWsiInterop.VkQueueFamilyProperties[32];

        for (uint d = 0; d < count; d++)
        {
            IntPtr pdev = devs[d];
            new Span<byte>(propsBuf, 1024).Clear();
            _vkGetPhysicalDeviceProperties(pdev, propsBuf);
            int devType = *(int*)(propsBuf + 16); // VkPhysicalDeviceType: 2=discrete, 1=integrated, 4=cpu
            string devName = ReadAsciiZ(propsBuf + 20, 256);

            uint qCount = 0;
            _vkGetPhysicalDeviceQueueFamilyProperties(pdev, &qCount, null);
            if (qCount == 0) continue;

            uint cappedQ = Math.Min(qCount, 32u);
            _vkGetPhysicalDeviceQueueFamilyProperties(pdev, &cappedQ, qProps);

            for (uint q = 0; q < cappedQ; q++)
            {
                if ((qProps[q].queueFlags & VulkanWsiInterop.VK_QUEUE_GRAPHICS_BIT) == 0)
                    continue;

                if (requireWsi)
                {
                    if (_vkGetPhysicalDeviceSurfaceSupportKHR(pdev, q, _vkSurface, out uint supported) != VulkanWsiInterop.VK_SUCCESS || supported == 0)
                        continue;
                }

                int score = devType switch { 2 => 100, 1 => 50, 3 => 25, _ => 5 };
                if (score > bestScore)
                {
                    bestScore = score;
                    chosenDevice = pdev;
                    chosenFamily = q;
                    chosenName = string.IsNullOrWhiteSpace(devName) ? "Vulkan GPU" : devName;
                }
            }
        }

        if (chosenDevice == IntPtr.Zero)
            throw new PlatformNotSupportedException("No Vulkan physical device supports graphics" + (requireWsi ? " and WSI presentation." : "."));

        _vkPhysicalDevice = chosenDevice;
        _queueFamilyIndex = chosenFamily;
        ActiveDeviceName = chosenName;

        float priority = 1.0f;
        var qCreate = new VulkanWsiInterop.VkDeviceQueueCreateInfo
        {
            sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO,
            queueFamilyIndex = _queueFamilyIndex,
            queueCount = 1,
            pQueuePriorities = &priority
        };

        ReadOnlySpan<byte> swapExt = "VK_KHR_swapchain\0"u8;
        fixed (byte* pSwapExt = swapExt)
        {
            byte* devExt = pSwapExt;
            var devCreate = new VulkanWsiInterop.VkDeviceCreateInfo
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO,
                queueCreateInfoCount = 1,
                pQueueCreateInfos = &qCreate,
                enabledExtensionCount = requireWsi ? 1u : 0u,
                ppEnabledExtensionNames = requireWsi ? &devExt : null
            };

            int res = _vkCreateDevice(_vkPhysicalDevice, &devCreate, IntPtr.Zero, out _vkDevice);
            if (res != VulkanWsiInterop.VK_SUCCESS || _vkDevice == IntPtr.Zero)
                throw new InvalidOperationException($"vkCreateDevice failed with VkResult {res}.");
        }
    }

    private void LoadDeviceProcs()
    {
        _vkDestroyDevice = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)GetDeviceProc("vkDestroyDevice");
        _vkGetDeviceQueue = (delegate* unmanaged[Cdecl]<IntPtr, uint, uint, out IntPtr, void>)GetDeviceProc("vkGetDeviceQueue");
        _vkDeviceWaitIdle = (delegate* unmanaged[Cdecl]<IntPtr, int>)GetDeviceProc("vkDeviceWaitIdle");
        _vkGetDeviceQueue(_vkDevice, _queueFamilyIndex, 0, out _vkQueue);

        if (!_useOffscreenGpu)
        {
            _vkCreateSwapchainKHR = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkSwapchainCreateInfoKHR*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateSwapchainKHR");
            _vkDestroySwapchainKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroySwapchainKHR");
            _vkGetSwapchainImagesKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, uint*, ulong*, int>)GetDeviceProc("vkGetSwapchainImagesKHR");
            _vkAcquireNextImageKHR = (delegate* unmanaged[Cdecl]<IntPtr, ulong, ulong, ulong, ulong, out uint, int>)GetDeviceProc("vkAcquireNextImageKHR");
            _vkQueuePresentKHR = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkPresentInfoKHR*, int>)GetDeviceProc("vkQueuePresentKHR");
            _vkCreateCommandPool = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkCommandPoolCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateCommandPool");
            _vkDestroyCommandPool = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroyCommandPool");
            _vkAllocateCommandBuffers = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkCommandBufferAllocateInfo*, IntPtr*, int>)GetDeviceProc("vkAllocateCommandBuffers");
            _vkResetCommandBuffer = (delegate* unmanaged[Cdecl]<IntPtr, uint, int>)GetDeviceProc("vkResetCommandBuffer");
            _vkBeginCommandBuffer = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkCommandBufferBeginInfo*, int>)GetDeviceProc("vkBeginCommandBuffer");
            _vkEndCommandBuffer = (delegate* unmanaged[Cdecl]<IntPtr, int>)GetDeviceProc("vkEndCommandBuffer");
            _vkCmdPipelineBarrier = (delegate* unmanaged[Cdecl]<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint, VulkanWsiInterop.VkImageMemoryBarrier*, void>)GetDeviceProc("vkCmdPipelineBarrier");
            _vkCreateSemaphore = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkSemaphoreCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateSemaphore");
            _vkDestroySemaphore = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroySemaphore");
            _vkCreateFence = (delegate* unmanaged[Cdecl]<IntPtr, VulkanWsiInterop.VkFenceCreateInfo*, IntPtr, out ulong, int>)GetDeviceProc("vkCreateFence");
            _vkDestroyFence = (delegate* unmanaged[Cdecl]<IntPtr, ulong, IntPtr, void>)GetDeviceProc("vkDestroyFence");
            _vkWaitForFences = (delegate* unmanaged[Cdecl]<IntPtr, uint, ulong*, uint, ulong, int>)GetDeviceProc("vkWaitForFences");
            _vkResetFences = (delegate* unmanaged[Cdecl]<IntPtr, uint, ulong*, int>)GetDeviceProc("vkResetFences");
            _vkQueueSubmit = (delegate* unmanaged[Cdecl]<IntPtr, uint, VulkanWsiInterop.VkSubmitInfo*, ulong, int>)GetDeviceProc("vkQueueSubmit");
        }
    }

    private void CreateGrContext()
    {
        var vkCtx = new GRVkBackendContext
        {
            VkInstance = _vkInstance,
            VkPhysicalDevice = _vkPhysicalDevice,
            VkDevice = _vkDevice,
            VkQueue = _vkQueue,
            GraphicsQueueIndex = _queueFamilyIndex,
            MaxAPIVersion = VulkanWsiInterop.MakeApiVersion(1, 1),
            GetProcedureAddress = ResolveSkiaVkProc
        };

        _grContext = GRContext.CreateVulkan(vkCtx)
            ?? throw new InvalidOperationException("SkiaSharp GRContext.CreateVulkan returned null for the selected Vulkan device.");
    }

    private IntPtr ResolveSkiaVkProc(string name, IntPtr instance, IntPtr device)
    {
        Span<byte> utf8 = stackalloc byte[128];
        int len = Encoding.UTF8.GetBytes(name, utf8[..^1]);
        utf8[len] = 0;
        fixed (byte* p = utf8)
        {
            if (device != IntPtr.Zero && _vkGetDeviceProcAddr != null)
            {
                IntPtr fn = _vkGetDeviceProcAddr(device, p);
                if (fn != IntPtr.Zero) return fn;
            }
            IntPtr inst = instance != IntPtr.Zero ? instance : _vkInstance;
            return _vkGetInstanceProcAddr != null ? _vkGetInstanceProcAddr(inst, p) : IntPtr.Zero;
        }
    }

    private void CreateOffscreenGpuSurface(int width, int height)
    {
        _offscreenGpuSurface?.Dispose();
        var colorType = Format == SwapchainFormat.Bgra8888 ? SKColorType.Bgra8888 : SKColorType.Rgba8888;
        var info = new SKImageInfo(width, height, colorType, SKAlphaType.Premul);
        _offscreenGpuSurface = SKSurface.Create(_grContext!, budgeted: true, info)
            ?? throw new InvalidOperationException("SKSurface.Create on Vulkan GRContext returned null.");
    }

    private void CreateCommandSyncAndSwapchain(int width, int height)
    {
        if (_commandPool == 0)
        {
            var poolInfo = new VulkanWsiInterop.VkCommandPoolCreateInfo
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO,
                flags = VulkanWsiInterop.VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT,
                queueFamilyIndex = _queueFamilyIndex
            };
            int poolRes = _vkCreateCommandPool(_vkDevice, &poolInfo, IntPtr.Zero, out _commandPool);
            if (poolRes != VulkanWsiInterop.VK_SUCCESS)
                throw new InvalidOperationException($"vkCreateCommandPool failed: {poolRes}");

            _acquireCommandBuffers = new IntPtr[ImageCount];
            _presentCommandBuffers = new IntPtr[ImageCount];
            IntPtr* allCmds = stackalloc IntPtr[ImageCount * 2];
            var allocInfo = new VulkanWsiInterop.VkCommandBufferAllocateInfo
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO,
                commandPool = _commandPool,
                level = VulkanWsiInterop.VK_COMMAND_BUFFER_LEVEL_PRIMARY,
                commandBufferCount = (uint)(ImageCount * 2)
            };
            int allocRes = _vkAllocateCommandBuffers(_vkDevice, &allocInfo, allCmds);
            if (allocRes != VulkanWsiInterop.VK_SUCCESS)
                throw new InvalidOperationException($"vkAllocateCommandBuffers failed: {allocRes}");
            for (int i = 0; i < ImageCount; i++)
            {
                _acquireCommandBuffers[i] = allCmds[i];
                _presentCommandBuffers[i] = allCmds[ImageCount + i];
            }

            _imageAvailableSemaphores = new ulong[ImageCount];
            _renderFinishedSemaphores = new ulong[ImageCount];
            _inFlightFences = new ulong[ImageCount];

            var semInfo = new VulkanWsiInterop.VkSemaphoreCreateInfo { sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
            var fenceInfo = new VulkanWsiInterop.VkFenceCreateInfo
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_FENCE_CREATE_INFO,
                flags = VulkanWsiInterop.VK_FENCE_CREATE_SIGNALED_BIT
            };

            for (int i = 0; i < ImageCount; i++)
            {
                int r1 = _vkCreateSemaphore(_vkDevice, &semInfo, IntPtr.Zero, out _imageAvailableSemaphores[i]);
                int r2 = _vkCreateSemaphore(_vkDevice, &semInfo, IntPtr.Zero, out _renderFinishedSemaphores[i]);
                int r3 = _vkCreateFence(_vkDevice, &fenceInfo, IntPtr.Zero, out _inFlightFences[i]);
                if (r1 != VulkanWsiInterop.VK_SUCCESS || r2 != VulkanWsiInterop.VK_SUCCESS || r3 != VulkanWsiInterop.VK_SUCCESS)
                    throw new InvalidOperationException($"Vulkan sync object creation failed ({r1}, {r2}, {r3}).");
            }
        }

        RecreateWsiSwapchain(width, height);
    }

    private void RecreateWsiSwapchain(int width, int height)
    {
        if (_vkSwapchain != 0 && _vkDeviceWaitIdle != null)
            _vkDeviceWaitIdle(_vkDevice);

        _vkGetPhysicalDeviceSurfaceCapabilitiesKHR(_vkPhysicalDevice, _vkSurface, out var caps);
        CurrentPreTransform = (uint)caps.currentTransform;

        uint extentW = caps.currentExtent.width != uint.MaxValue
            ? caps.currentExtent.width
            : Math.Clamp((uint)width, caps.minImageExtent.width, caps.maxImageExtent.width);
        uint extentH = caps.currentExtent.height != uint.MaxValue
            ? caps.currentExtent.height
            : Math.Clamp((uint)height, caps.minImageExtent.height, caps.maxImageExtent.height);
        _width = (int)Math.Max(1u, extentW);
        _height = (int)Math.Max(1u, extentH);

        SelectSurfaceFormat();

        uint desiredImages = Math.Max(caps.minImageCount, (uint)ImageCount);
        if (caps.maxImageCount > 0 && desiredImages > caps.maxImageCount)
            desiredImages = caps.maxImageCount;

        int chosenPresent = SelectPresentMode((int)SurfaceDescriptor.PresentMode);

        uint compositeAlpha = (caps.supportedCompositeAlpha & VulkanWsiInterop.VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR) != 0
            ? (uint)VulkanWsiInterop.VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR
            : (uint)VulkanWsiInterop.VK_COMPOSITE_ALPHA_INHERIT_BIT_KHR;

        _imageUsage = VulkanWsiInterop.VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
        if ((caps.supportedUsageFlags & VulkanWsiInterop.VK_IMAGE_USAGE_TRANSFER_DST_BIT) != 0)
            _imageUsage |= VulkanWsiInterop.VK_IMAGE_USAGE_TRANSFER_DST_BIT;
        if ((caps.supportedUsageFlags & VulkanWsiInterop.VK_IMAGE_USAGE_TRANSFER_SRC_BIT) != 0)
            _imageUsage |= VulkanWsiInterop.VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
        if ((caps.supportedUsageFlags & VulkanWsiInterop.VK_IMAGE_USAGE_SAMPLED_BIT) != 0)
            _imageUsage |= VulkanWsiInterop.VK_IMAGE_USAGE_SAMPLED_BIT;

        ulong oldSwapchain = _vkSwapchain;
        var swapInfo = new VulkanWsiInterop.VkSwapchainCreateInfoKHR
        {
            sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR,
            surface = _vkSurface,
            minImageCount = desiredImages,
            imageFormat = _vkFormat,
            imageColorSpace = _vkColorSpace,
            imageExtent = new VulkanWsiInterop.VkExtent2D { width = (uint)_width, height = (uint)_height },
            imageArrayLayers = 1,
            imageUsage = _imageUsage,
            imageSharingMode = VulkanWsiInterop.VK_SHARING_MODE_EXCLUSIVE,
            preTransform = caps.currentTransform != 0 ? caps.currentTransform : VulkanWsiInterop.VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR,
            compositeAlpha = (int)compositeAlpha,
            presentMode = chosenPresent,
            clipped = 1,
            oldSwapchain = oldSwapchain
        };

        int res = _vkCreateSwapchainKHR(_vkDevice, &swapInfo, IntPtr.Zero, out ulong newSwapchain);
        if (res != VulkanWsiInterop.VK_SUCCESS || newSwapchain == 0)
            throw new InvalidOperationException($"vkCreateSwapchainKHR failed with VkResult {res}.");
        if (oldSwapchain != 0)
            _vkDestroySwapchainKHR(_vkDevice, oldSwapchain, IntPtr.Zero);

        _vkSwapchain = newSwapchain;

        uint actualImages = 0;
        int imgRes = _vkGetSwapchainImagesKHR(_vkDevice, _vkSwapchain, &actualImages, null);
        if (imgRes != VulkanWsiInterop.VK_SUCCESS)
            throw new InvalidOperationException($"vkGetSwapchainImagesKHR count failed with VkResult {imgRes}.");
        _swapchainImages = new ulong[actualImages];
        _imagesInFlight = new ulong[actualImages];
        _imageLayouts = new int[actualImages];
        fixed (ulong* pImgs = _swapchainImages)
        {
            imgRes = _vkGetSwapchainImagesKHR(_vkDevice, _vkSwapchain, &actualImages, pImgs);
            if (imgRes != VulkanWsiInterop.VK_SUCCESS)
                throw new InvalidOperationException($"vkGetSwapchainImagesKHR failed with VkResult {imgRes}.");
        }
    }

    private void SelectSurfaceFormat()
    {
        uint fmtCount = 0;
        _vkGetPhysicalDeviceSurfaceFormatsKHR(_vkPhysicalDevice, _vkSurface, &fmtCount, null);
        if (fmtCount == 0)
        {
            _vkFormat = VulkanWsiInterop.VK_FORMAT_B8G8R8A8_UNORM;
            _vkColorSpace = VulkanWsiInterop.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR;
            Format = SwapchainFormat.Bgra8888;
            return;
        }

        uint capped = Math.Min(fmtCount, 32u);
        var formats = stackalloc VulkanWsiInterop.VkSurfaceFormatKHR[(int)capped];
        _vkGetPhysicalDeviceSurfaceFormatsKHR(_vkPhysicalDevice, _vkSurface, &capped, formats);

        int preferred = SurfaceDescriptor.Format == SwapchainFormat.Rgba8888
            ? VulkanWsiInterop.VK_FORMAT_R8G8B8A8_UNORM
            : VulkanWsiInterop.VK_FORMAT_B8G8R8A8_UNORM;

        for (int i = 0; i < (int)capped; i++)
        {
            if (formats[i].format == preferred && formats[i].colorSpace == VulkanWsiInterop.VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)
            {
                _vkFormat = formats[i].format;
                _vkColorSpace = formats[i].colorSpace;
                Format = _vkFormat == VulkanWsiInterop.VK_FORMAT_R8G8B8A8_UNORM ? SwapchainFormat.Rgba8888 : SwapchainFormat.Bgra8888;
                return;
            }
        }

        _vkFormat = formats[0].format;
        _vkColorSpace = formats[0].colorSpace;
        Format = _vkFormat == VulkanWsiInterop.VK_FORMAT_R8G8B8A8_UNORM ? SwapchainFormat.Rgba8888 : SwapchainFormat.Bgra8888;
    }

    private int SelectPresentMode(int desired)
    {
        uint modeCount = 0;
        _vkGetPhysicalDeviceSurfacePresentModesKHR(_vkPhysicalDevice, _vkSurface, &modeCount, null);
        if (modeCount == 0) return (int)VulkanPresentMode.Fifo;

        uint capped = Math.Min(modeCount, 16u);
        var modes = stackalloc int[(int)capped];
        _vkGetPhysicalDeviceSurfacePresentModesKHR(_vkPhysicalDevice, _vkSurface, &capped, modes);

        for (int i = 0; i < (int)capped; i++)
        {
            if (modes[i] == desired) return desired;
        }
        return (int)VulkanPresentMode.Fifo;
    }

    public void Resize(int width, int height, float densityScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        float scale = densityScale > 0f ? densityScale : DensityScale;

        SurfaceDescriptor = SurfaceDescriptor with { Width = w, Height = h, DensityScale = scale };
        _densityScale = scale;

        if (_softwareFallback != null)
        {
            _softwareFallback.Resize(w, h, scale);
        }
        else if (_useOffscreenGpu)
        {
            _width = w;
            _height = h;
            CreateOffscreenGpuSurface(w, h);
        }
        else
        {
            RecreateWsiSwapchain(w, h);
        }

        ResizeCount++;
    }

    public IHardwareFrame AcquireNextFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_softwareFallback != null)
            return _softwareFallback.AcquireNextFrame();

        _frameIndex++;

        if (_useOffscreenGpu)
        {
            return new VulkanHardwareFrame(_offscreenGpuSurface!, _grContext!, _frameIndex, ownsSurface: false, imageIndex: 0);
        }

        ulong fence = _inFlightFences[_frameSlot];
        _vkWaitForFences(_vkDevice, 1, &fence, 1, ulong.MaxValue);

        ulong acquireSem = _imageAvailableSemaphores[_frameSlot];
        int acqRes = _vkAcquireNextImageKHR(_vkDevice, _vkSwapchain, ulong.MaxValue, acquireSem, 0, out uint imgIdx);
        if (acqRes == VulkanWsiInterop.VK_ERROR_OUT_OF_DATE_KHR)
        {
            RecreateWsiSwapchain(_width, _height);
            acqRes = _vkAcquireNextImageKHR(_vkDevice, _vkSwapchain, ulong.MaxValue, acquireSem, 0, out imgIdx);
        }
        if (acqRes != VulkanWsiInterop.VK_SUCCESS && acqRes != VulkanWsiInterop.VK_SUBOPTIMAL_KHR)
            throw new InvalidOperationException($"vkAcquireNextImageKHR failed with VkResult {acqRes}.");

        if (imgIdx < (uint)_imagesInFlight.Length && _imagesInFlight[imgIdx] != 0)
        {
            ulong imgFence = _imagesInFlight[imgIdx];
            _vkWaitForFences(_vkDevice, 1, &imgFence, 1, ulong.MaxValue);
        }
        _currentAcquiredImageIndex = imgIdx;

        // Build Skia surface BEFORE resetting the slot fence so a failure never leaves the fence unsignaled.
        var vkImgInfo = new GRVkImageInfo
        {
            Image = _swapchainImages[imgIdx],
            ImageTiling = 0,
            ImageLayout = VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
            Format = (uint)_vkFormat,
            ImageUsageFlags = _imageUsage,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = _queueFamilyIndex,
            SharingMode = VulkanWsiInterop.VK_SHARING_MODE_EXCLUSIVE
        };

        var renderTarget = new GRBackendRenderTarget(_width, _height, 1, vkImgInfo);
        var colorType = Format == SwapchainFormat.Bgra8888 ? SKColorType.Bgra8888 : SKColorType.Rgba8888;
        var surface = SKSurface.Create(_grContext!, renderTarget, GRSurfaceOrigin.TopLeft, colorType);
        renderTarget.Dispose();
        if (surface == null)
        {
            throw new InvalidOperationException("SKSurface.Create failed wrapping VkSwapchainKHR image.");
        }

        // Reset slot fence and record acquire transition on the dedicated acquire command buffer.
        _vkResetFences(_vkDevice, 1, &fence);
        if (imgIdx < (uint)_imagesInFlight.Length)
            _imagesInFlight[imgIdx] = fence;

        SubmitLayoutTransition(
            _acquireCommandBuffers[_frameSlot],
            _swapchainImages[imgIdx],
            _imageLayouts[imgIdx],
            VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
            waitSemaphore: acquireSem,
            signalSemaphore: 0,
            fence: 0);
        _imageLayouts[imgIdx] = VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;

        return new VulkanHardwareFrame(surface, _grContext!, _frameIndex, ownsSurface: true, imageIndex: imgIdx);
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

        if (frame is VulkanHardwareFrame vf)
        {
            vf.Surface.Flush();
            _grContext!.Flush(submit: true);
        }

        if (!_useOffscreenGpu)
        {
            uint imgIdx = _currentAcquiredImageIndex;
            ulong renderFinished = _renderFinishedSemaphores[_frameSlot];
            ulong fence = _inFlightFences[_frameSlot];

            // Dedicated present command buffer avoids VUID-vkResetCommandBuffer-commandBuffer-00045
            // against the acquire transition still executing on the GPU.
            SubmitLayoutTransition(
                _presentCommandBuffers[_frameSlot],
                _swapchainImages[imgIdx],
                VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL,
                VulkanWsiInterop.VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                waitSemaphore: 0,
                signalSemaphore: renderFinished,
                fence: fence);
            _imageLayouts[imgIdx] = VulkanWsiInterop.VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;

            ulong swap = _vkSwapchain;
            int presentResult = 0;
            var presentInfo = new VulkanWsiInterop.VkPresentInfoKHR
            {
                sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_PRESENT_INFO_KHR,
                waitSemaphoreCount = 1,
                pWaitSemaphores = &renderFinished,
                swapchainCount = 1,
                pSwapchains = &swap,
                pImageIndices = &imgIdx,
                pResults = &presentResult
            };

            int res = _vkQueuePresentKHR(_vkQueue, &presentInfo);
            if (res == VulkanWsiInterop.VK_ERROR_OUT_OF_DATE_KHR || res == VulkanWsiInterop.VK_SUBOPTIMAL_KHR)
            {
                RecreateWsiSwapchain(_width, _height);
            }

            _frameSlot = (_frameSlot + 1) % ImageCount;
        }

        PresentedFrameCount++;
    }

    private void SubmitLayoutTransition(
        IntPtr cmdBuf,
        ulong image,
        int oldLayout,
        int newLayout,
        ulong waitSemaphore,
        ulong signalSemaphore,
        ulong fence)
    {
        _vkResetCommandBuffer(cmdBuf, 0);
        var begin = new VulkanWsiInterop.VkCommandBufferBeginInfo
        {
            sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO,
            flags = VulkanWsiInterop.VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT
        };
        _vkBeginCommandBuffer(cmdBuf, &begin);

        var barrier = new VulkanWsiInterop.VkImageMemoryBarrier
        {
            sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER,
            srcAccessMask = oldLayout == VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL
                ? VulkanWsiInterop.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT
                : 0u,
            dstAccessMask = newLayout == VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL
                ? (VulkanWsiInterop.VK_ACCESS_COLOR_ATTACHMENT_READ_BIT | VulkanWsiInterop.VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT)
                : 0u,
            oldLayout = oldLayout,
            newLayout = newLayout,
            srcQueueFamilyIndex = VulkanWsiInterop.VK_QUEUE_FAMILY_IGNORED,
            dstQueueFamilyIndex = VulkanWsiInterop.VK_QUEUE_FAMILY_IGNORED,
            image = image,
            subresourceRange = new VulkanWsiInterop.VkImageSubresourceRange
            {
                aspectMask = VulkanWsiInterop.VK_IMAGE_ASPECT_COLOR_BIT,
                baseMipLevel = 0,
                levelCount = 1,
                baseArrayLayer = 0,
                layerCount = 1
            }
        };

        uint srcStage = oldLayout == VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL
            ? VulkanWsiInterop.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT
            : VulkanWsiInterop.VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT;
        uint dstStage = newLayout == VulkanWsiInterop.VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL
            ? VulkanWsiInterop.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT
            : VulkanWsiInterop.VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT;

        _vkCmdPipelineBarrier(cmdBuf, srcStage, dstStage, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &barrier);
        _vkEndCommandBuffer(cmdBuf);

        uint waitStage = VulkanWsiInterop.VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
        var submit = new VulkanWsiInterop.VkSubmitInfo
        {
            sType = VulkanWsiInterop.VK_STRUCTURE_TYPE_SUBMIT_INFO,
            waitSemaphoreCount = waitSemaphore != 0 ? 1u : 0u,
            pWaitSemaphores = waitSemaphore != 0 ? &waitSemaphore : null,
            pWaitDstStageMask = waitSemaphore != 0 ? &waitStage : null,
            commandBufferCount = 1,
            pCommandBuffers = &cmdBuf,
            signalSemaphoreCount = signalSemaphore != 0 ? 1u : 0u,
            pSignalSemaphores = signalSemaphore != 0 ? &signalSemaphore : null
        };

        _vkQueueSubmit(_vkQueue, 1, &submit, fence);
    }

    public SKBitmap GetCurrentFrontBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_softwareFallback != null)
            return _softwareFallback.GetCurrentFrontBitmap();

        if (_useOffscreenGpu && _offscreenGpuSurface != null)
        {
            using var img = _offscreenGpuSurface.Snapshot();
            return SKBitmap.FromImage(img);
        }

        throw new NotSupportedException(
            "Direct front-bitmap CPU readback is unavailable for live WSI VkSwapchainKHR targets without an offscreen GPU snapshot.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _softwareFallback?.Dispose();
        DisposeVulkanResources();
    }

    private void DisposeVulkanResources()
    {
        if (_vkDevice != IntPtr.Zero && _vkDeviceWaitIdle != null)
            _vkDeviceWaitIdle(_vkDevice);

        _offscreenGpuSurface?.Dispose();
        _offscreenGpuSurface = null;

        _grContext?.Dispose();
        _grContext = null;

        if (_vkDevice != IntPtr.Zero)
        {
            for (int i = 0; i < _imageAvailableSemaphores.Length; i++)
            {
                if (_imageAvailableSemaphores[i] != 0 && _vkDestroySemaphore != null)
                    _vkDestroySemaphore(_vkDevice, _imageAvailableSemaphores[i], IntPtr.Zero);
                if (_renderFinishedSemaphores[i] != 0 && _vkDestroySemaphore != null)
                    _vkDestroySemaphore(_vkDevice, _renderFinishedSemaphores[i], IntPtr.Zero);
                if (_inFlightFences[i] != 0 && _vkDestroyFence != null)
                    _vkDestroyFence(_vkDevice, _inFlightFences[i], IntPtr.Zero);
            }

            if (_vkSwapchain != 0 && _vkDestroySwapchainKHR != null)
                _vkDestroySwapchainKHR(_vkDevice, _vkSwapchain, IntPtr.Zero);
            if (_commandPool != 0 && _vkDestroyCommandPool != null)
                _vkDestroyCommandPool(_vkDevice, _commandPool, IntPtr.Zero);
            if (_vkDestroyDevice != null)
                _vkDestroyDevice(_vkDevice, IntPtr.Zero);
        }

        if (_vkSurface != 0 && _ownsSurface && _vkInstance != IntPtr.Zero && _vkDestroySurfaceKHR != null)
            _vkDestroySurfaceKHR(_vkInstance, _vkSurface, IntPtr.Zero);

        if (_vkInstance != IntPtr.Zero && _ownsInstance && _vkDestroyInstance != null)
            _vkDestroyInstance(_vkInstance, IntPtr.Zero);

        _vkDevice = IntPtr.Zero;
        _vkSurface = 0;
        _vkInstance = IntPtr.Zero;
        _vkSwapchain = 0;
        _commandPool = 0;

        if (_vulkanLib != IntPtr.Zero)
        {
            NativeLibrary.Free(_vulkanLib);
            _vulkanLib = IntPtr.Zero;
        }
    }

    private static string ReadAsciiZ(byte* ptr, int maxLen)
    {
        int len = 0;
        while (len < maxLen && ptr[len] != 0) len++;
        return Encoding.ASCII.GetString(ptr, len);
    }

    private sealed class VulkanHardwareFrame : IHardwareFrame
    {
        private readonly GRContext _context;
        private readonly bool _ownsSurface;
        public SKSurface Surface { get; }
        public SKCanvas Canvas => Surface.Canvas;
        public long FrameIndex { get; }
        public uint ImageIndex { get; }

        public VulkanHardwareFrame(SKSurface surface, GRContext context, long frameIndex, bool ownsSurface, uint imageIndex)
        {
            Surface = surface;
            _context = context;
            FrameIndex = frameIndex;
            _ownsSurface = ownsSurface;
            ImageIndex = imageIndex;
        }

        public void Dispose()
        {
            if (_ownsSurface)
            {
                Surface.Dispose();
            }
        }
    }
}
