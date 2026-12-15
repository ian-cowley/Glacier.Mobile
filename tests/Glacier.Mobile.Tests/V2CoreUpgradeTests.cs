namespace Glacier.Mobile.Tests;

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glacier.Mobile.Core;
using Glacier.Mobile.Edge;
using Glacier.Mobile.Input;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Mobile.UI.Navigation;
using Glacier.Onnx.Ir;
using Glacier.Onnx.Runtime;
using SkiaSharp;
using Xunit;

public sealed unsafe partial class V2CoreUpgradeTests
{
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr hWnd);

    [Fact]
    public void VulkanMobileSwapchain_HonestFailureWhenFallbackDisabled_AndRealOffscreenGpuWorks()
    {
        // Honest failure: no surface & AllowHeadlessFallback=false MUST throw
        Assert.Throws<InvalidOperationException>(() => new VulkanMobileSwapchain(
            surface: new VulkanSurfaceDescriptor(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 393, 852, AllowHeadlessFallback: false)));

        // Honest Metal failure on non-Apple OS
        if (!OperatingSystem.IsIOS() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsMacCatalyst())
        {
            Assert.Throws<PlatformNotSupportedException>(() => new MetalMobileSwapchain(
                surface: new MetalSurfaceDescriptor(IntPtr.Zero, IntPtr.Zero, 393, 852, AllowHeadlessFallback: false)));
            Assert.Throws<PlatformNotSupportedException>(() => new MetalMobileSwapchain(
                surface: new MetalSurfaceDescriptor(new IntPtr(1), IntPtr.Zero, 393, 852, AllowHeadlessFallback: true)));
        }

        if (!VulkanMobileSwapchain.IsVulkanLoaderAvailable)
            return;

        // Real hardware Vulkan + Skia GRContext offscreen GPU path
        VulkanMobileSwapchain offscreen;
        try
        {
            offscreen = VulkanMobileSwapchain.CreateOffscreenGpu(393, 852);
        }
        catch (InvalidOperationException ex) when (
            ex.Message.Contains("VkResult -9", StringComparison.Ordinal) ||
            ex.Message.Contains("No Vulkan physical devices", StringComparison.OrdinalIgnoreCase))
        {
            // Headless CI VMs often ship vulkan-1.dll/libvulkan.so.1 with zero ICD GPU drivers.
            return;
        }

        using (offscreen)
        {
            Assert.True(offscreen.IsHardwareBacked);
            Assert.False(offscreen.IsSoftwareFallback);
            Assert.Equal(SwapchainBackendKind.VulkanGpu, offscreen.BackendKind);
            Assert.NotNull(offscreen.GraphicsContext);
            Assert.False(string.IsNullOrWhiteSpace(offscreen.ActiveDeviceName));

            using var compositor = new SkiaCompositor(offscreen);
            var root = new Column(8f)
            {
                BackgroundColor = Color4.DarkBackground,
            };
            root.Add(new Header("Vulkan GRContext Live"));
            root.Add(new Button("GPU Button"));

            for (int i = 0; i < 3; i++)
            {
                compositor.BeginFrame();
                compositor.RenderTree(root, 393f, 852f);
                compositor.EndFrame();
            }
            Assert.Equal(3, offscreen.PresentedFrameCount);
            using var bmp = offscreen.GetCurrentFrontBitmap();
            Assert.Equal(393, bmp.Width);
            Assert.Equal(852, bmp.Height);
        }
    }

    [Fact]
    public void VulkanMobileSwapchain_RealWin32WsiSurface_PresentsMultipleFramesAndResizes()
    {
        if (!OperatingSystem.IsWindows() || !VulkanMobileSwapchain.IsVulkanLoaderAvailable)
            return;

        IntPtr hwnd = CreateWindowExW(
            0,
            "STATIC",
            "GlacierMobileVulkanTest",
            0x00000000, // hidden WS_OVERLAPPED
            0, 0, 393, 852,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        if (hwnd == IntPtr.Zero)
            return;

        try
        {
            var desc = new VulkanSurfaceDescriptor(
                NativeWindowHandle: hwnd,
                VkInstanceHandle: IntPtr.Zero,
                VkSurfaceHandle: IntPtr.Zero,
                Width: 393,
                Height: 852,
                DensityScale: 3.0f,
                Format: SwapchainFormat.Bgra8888,
                PresentMode: VulkanPresentMode.Fifo,
                AllowHeadlessFallback: false);

            VulkanMobileSwapchain swapchain;
            try
            {
                swapchain = new VulkanMobileSwapchain(surface: desc, imageCount: 3);
            }
            catch (InvalidOperationException ex) when (
                ex.Message.Contains("VkResult -9", StringComparison.Ordinal) ||
                ex.Message.Contains("No Vulkan physical devices", StringComparison.OrdinalIgnoreCase))
            {
                // Headless CI VMs often ship vulkan-1.dll with zero ICD GPU drivers.
                return;
            }

            using (swapchain)
            {
                Assert.True(swapchain.IsHardwareBacked);
                Assert.Equal(SwapchainBackendKind.VulkanGpu, swapchain.BackendKind);
                Assert.NotNull(swapchain.GraphicsContext);
                Assert.NotEqual(0UL, swapchain.SwapchainHandle);

                using var compositor = new SkiaCompositor(swapchain);
                var screen = new Screen("VulkanWSI")
                {
                    Content = new Column(10f)
                    {
                        new Header("Real WSI Swapchain"),
                        new Label(swapchain.ActiveDeviceName)
                    }
                };

                for (int f = 0; f < 5; f++)
                {
                    compositor.BeginFrame();
                    compositor.RenderTree(screen, swapchain.Width, swapchain.Height);
                    compositor.EndFrame();
                }
                Assert.Equal(5, swapchain.PresentedFrameCount);

                swapchain.Resize(480, 960, 3.0f);
                Assert.Equal(1, swapchain.ResizeCount);

                compositor.BeginFrame();
                compositor.RenderTree(screen, swapchain.Width, swapchain.Height);
                compositor.EndFrame();
                Assert.Equal(6, swapchain.PresentedFrameCount);
            }
        }
        finally
        {
            DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void DisplayMetrics_FramePacer_And_MobileApplicationIdleSkip_WorkCorrectly()
    {
        var m = DisplayMetrics.DefaultPhoneSafeArea with
        {
            ImeInsets = new Thickness(0f, 0f, 0f, 300f),
            Orientation = DisplayOrientation.Portrait
        };
        Assert.Equal(59f, m.EffectiveContentInsets.Top);
        Assert.Equal(300f, m.EffectiveContentInsets.Bottom);

        using var pacer = new FixedStepFramePacer();
        pacer.SetPreferredRefreshRateRange(60f, 120f);
        int ticks = 0;
        pacer.FrameTick += info =>
        {
            ticks++;
            Assert.Equal(120f, info.RefreshRateHz);
        };
        pacer.Start();
        pacer.StepManual();
        pacer.StepManual();
        Assert.Equal(2, ticks);

        using var app = new IdleTestApp();
        app.Start();
        app.Step(1f / 120f); // frame 1 renders
        Assert.Equal(1, app.RenderedFrameCount);

        app.Step(1f / 120f); // frame 2 idle -> skipped
        app.Step(1f / 120f); // frame 3 idle -> skipped
        Assert.Equal(3, app.FrameCount);
        Assert.Equal(1, app.RenderedFrameCount);
        Assert.Equal(2, app.SkippedIdleFrameCount);

        app.TitleLabel.Text = "Updated";
        app.Step(1f / 120f); // dirty -> renders
        Assert.Equal(2, app.RenderedFrameCount);

        app.UpdateDisplayMetrics(m);
        app.Step(1f / 120f);
        Assert.Equal(3, app.RenderedFrameCount);
    }

    [Fact]
    public async Task EdgeInferenceHost_WithGlacierOnnxRunner_HonestProfile_ZeroAlloc_AsyncAndThermal()
    {
        var profile = EdgeDeviceProfile.DetectCurrent();
        Assert.Equal(EdgeAcceleratorKind.CpuSimd, profile.ActiveAccelerator);

        // Build real 1x4 -> 1x2 Gemm + Relu GlacierGraph (optimized to FusedGemmRelu, 0 B steady-state)
        using var graph = new GlacierGraph { Name = "edge_tiny_mlp" };
        graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.Float32, Shape = [1, 4] });
        graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Float32, Shape = [1, 2] });
        graph.Initializers["w"] = GlacierTensor.FromFloats("w", [1f, 0f, 0f, 1f, 0.5f, -0.5f, 0.5f, -0.5f], [4, 2]);
        graph.Nodes.Add(new GlacierNode { Name = "mm", OpType = GlacierOpType.Gemm, Inputs = { "x", "w" }, Outputs = { "mm_out" } });
        graph.Nodes.Add(new GlacierNode { Name = "relu", OpType = GlacierOpType.Relu, Inputs = { "mm_out" }, Outputs = { "y" } });

        using var thermal = new ManualThermalMonitor(EdgeThermalState.Nominal);
        var options = new EdgeInferenceOptions(EdgePowerProfile.HighPerformance, WarmupRuns: 2, MemoryBudgetBytes: 64 * 1024 * 1024);
        using var host = new EdgeInferenceHost(profile, options, thermal);

        var runner = GlacierOnnxEdgeRunner.Compile("tiny_mlp", graph);
        host.LoadModel(runner, runWarmup: true);
        Assert.Equal(EdgeAcceleratorKind.CpuSimd, runner.ActiveBackend);
        Assert.True(runner.EstimatedWeightBytes > 0);

        float[] inp = [2f, -4f, -1f, 3f];
        float[] outp = new float[2];

        // Warmup call then measure steady-state heap allocation
        host.Infer("tiny_mlp", inp, outp);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            host.Infer("tiny_mlp", inp, outp);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
        Assert.Equal(3.0f, outp[0], 3);
        Assert.Equal(0.0f, outp[1], 3); // ReLU clamped negative output (-5.0 -> 0.0)

        // Batched inference check
        float[] batchIn = [2f, -4f, -1f, 3f, 5f, 2f, 0f, 0f];
        float[] batchOut = new float[4];
        host.InferBatch("tiny_mlp", batchIn, batchOut, batchSize: 2);
        Assert.Equal(3.0f, batchOut[0], 3);
        Assert.Equal(0.0f, batchOut[1], 3);
        Assert.Equal(5.0f, batchOut[2], 3);
        Assert.Equal(2.0f, batchOut[3], 3);

        // Async worker check
        float[] asyncOut = new float[2];
        await host.InferAsync("tiny_mlp", inp, asyncOut);
        Assert.Equal(3.0f, asyncOut[0], 3);

        // Half (FP16) graph via GlacierOnnxEdgeRunner
        using var fp16Graph = new GlacierGraph { Name = "fp16_relu" };
        fp16Graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.Float16, Shape = [1, 4] });
        fp16Graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Float16, Shape = [1, 4] });
        fp16Graph.Nodes.Add(new GlacierNode { Name = "r", OpType = GlacierOpType.Relu, Inputs = { "x" }, Outputs = { "y" } });
        var fp16Runner = GlacierOnnxEdgeRunner.Compile("fp16_relu", fp16Graph);
        host.LoadModel(fp16Runner, runWarmup: false);
        Half[] halfIn = [(Half)(-2f), (Half)1.5f, (Half)0f, (Half)4f];
        Half[] halfOut = new Half[4];
        host.InferHalf("fp16_relu", halfIn, halfOut);
        Assert.Equal(0.0f, (float)halfOut[0], 2);
        Assert.Equal(1.5f, (float)halfOut[1], 2);
        Assert.Equal(4.0f, (float)halfOut[3], 2);

        // Thermal throttling check
        thermal.SetThermalState(EdgeThermalState.Critical);
        Assert.Equal(EdgePowerProfile.LowPower, host.PowerProfile);
        Assert.Equal(1, host.EffectiveThreadCount);
    }

    [Fact]
    public void GestureArena_TouchSlop_MultiTap_LongPress_Resampler_And_SpringKernels()
    {
        // Double-tap verification
        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        int fires = 0;
        doubleTap.Tapped += () => fires++;
        long t0 = 10_000_000L;
        long dt = Stopwatch.Frequency / 20; // 50ms
        doubleTap.ProcessTouch(new TouchEvent(t0, 0, 50f, 50f, TouchPhase.Began));
        doubleTap.ProcessTouch(new TouchEvent(t0 + dt, 0, 50f, 50f, TouchPhase.Ended));
        Assert.Equal(0, fires);
        doubleTap.ProcessTouch(new TouchEvent(t0 + 2 * dt, 0, 52f, 51f, TouchPhase.Began));
        doubleTap.ProcessTouch(new TouchEvent(t0 + 3 * dt, 0, 52f, 51f, TouchPhase.Ended));
        Assert.Equal(1, fires);

        // Long-press verification
        var lp = new LongPressGestureRecognizer { MinimumPressDurationSeconds = 0.4 };
        bool longPressed = false;
        lp.LongPressed += _ => longPressed = true;
        lp.ProcessTouch(new TouchEvent(t0, 0, 10f, 10f, TouchPhase.Began));
        lp.UpdateTimestamp(t0 + (long)(0.2 * Stopwatch.Frequency));
        Assert.False(longPressed);
        lp.UpdateTimestamp(t0 + (long)(0.45 * Stopwatch.Frequency));
        Assert.True(longPressed);

        // TouchResampler interpolation
        Span<TouchSnapshot> samples =
        [
            new TouchSnapshot(1000, 0, 0f, 0f, TouchPhase.Moved),
            new TouchSnapshot(2000, 0, 100f, 200f, TouchPhase.Moved)
        ];
        Assert.True(TouchResampler.TryResampleAtTimestamp(samples, 0, 1500, out var mid));
        Assert.Equal(50f, mid.X, 2);
        Assert.Equal(100f, mid.Y, 2);

        // SIMD Spring batch convergence & zero allocation
        const int n = 1024;
        float[] pos = new float[n];
        float[] vel = new float[n];
        float[] tgt = new float[n];
        Array.Fill(tgt, 100f);

        long b0 = GC.GetAllocatedBytesForCurrentThread();
        for (int step = 0; step < 120; step++)
        {
            GestureKernels.StepSpringBatch(pos, vel, tgt, stiffness: 320f, dampingRatio: 0.9f, dt: 1f / 120f);
        }
        long b1 = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, b1 - b0);
        Assert.InRange(pos[0], 98f, 102f);
        Assert.InRange(pos[n - 1], 98f, 102f);

        // Rubber-band monotonic asymptotic clamp
        float rbSmall = GestureKernels.ComputeRubberBandOffset(50f, 800f);
        float rbHuge = GestureKernels.ComputeRubberBandOffset(50000f, 800f);
        Assert.True(rbSmall > 0f && rbSmall < rbHuge && rbHuge < 800f);
    }

    private sealed class IdleTestApp : MobileApplication
    {
        public Label TitleLabel { get; private set; } = null!;

        protected override MobileView Build()
        {
            TitleLabel = new Label("Initial");
            return new Screen("IdleTest")
            {
                Content = new Column { TitleLabel }
            };
        }
    }
}
