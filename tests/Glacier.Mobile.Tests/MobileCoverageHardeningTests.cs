namespace Glacier.Mobile.Tests;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glacier.Mobile.Core;
using Glacier.Mobile.Edge;
using Glacier.Mobile.Input;
using Glacier.Mobile.Interop;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Mobile.UI.Navigation;
using Glacier.Plot.Figures;
using Glacier.Polaris;
using Glacier.Polaris.Data;
using SkiaSharp;
using Xunit;

public sealed class MobileCoverageHardeningTests
{
    private sealed class FullTreeMobileApp : MobileApplication
    {
        public TelemetryView Telemetry { get; private set; } = null!;
        public Button TapButton { get; private set; } = null!;

        protected override MobileView Build()
        {
            Telemetry = new TelemetryView("Metrics");
            TapButton = new Button("Go") { Width = 160f, Height = 44f };

            var contentCol = new Column(spacing: 8f)
            {
                TapButton,
                Telemetry
            };

            return new NavigationStack
            {
                new Screen("Main")
                {
                    Content = new ScrollView { Content = contentCol }
                }
            };
        }
    }

    [Fact]
    public void MobileApplication_QueuedTouches_Events_And_VisualTreeDisposal()
    {
        using var app = new FullTreeMobileApp();
        int started = 0, paused = 0, resumed = 0, stopped = 0;
        app.Started += () => started++;
        app.Paused += () => paused++;
        app.Resumed += () => resumed++;
        app.Stopped += () => stopped++;

        // RenderFrame before Start is a safe no-op
        app.RenderFrame();

        app.Start();
        app.Step(0f);

        bool clicked = false;
        app.TapButton.OnClick = () => clicked = true;

        float bx = app.TapButton.X + 12f;
        float by = app.TapButton.Y + 12f;
        Assert.True(app.EnqueueTouch(new TouchSnapshot(Stopwatch.GetTimestamp(), 1, bx, by, TouchPhase.Began)));
        Assert.True(app.EnqueueTouch(1, bx, by, TouchPhase.Ended));
        app.Step(1f / 120f);
        Assert.True(clicked);

        app.Pause();
        app.Resume();
        app.Stop();

        Assert.Equal(1, started);
        Assert.Equal(1, paused);
        Assert.Equal(1, resumed);
        Assert.Equal(1, stopped);

        app.Dispose();
        Assert.Throws<ObjectDisposedException>(() => app.Telemetry.BindDataFrame(new DataFrame([new Float32Series("Value", 1)])));
    }

    [Fact]
    public void Gestures_And_TouchKernels_CoverSimdBatches_And_AllErrorAndCancelPaths()
    {
        // GestureKernels: count=0, count=6 (SIMD 4 + tail 2), count=19 (AVX-512 16 + tail 3), count=12 (AVX2 8 + Vector128 4)
        GestureKernels.ApplyInertiaDamping(Span<float>.Empty, 0.9f);
        foreach (int len in new[] { 6, 12, 19 })
        {
            var v = new float[len];
            for (int i = 0; i < len - 1; i++) v[i] = 100f;
            v[^1] = 0.0005f;
            GestureKernels.ApplyInertiaDamping(v, 0.5f);
            Assert.Equal(50f, v[0], 2);
            Assert.Equal(0f, v[^1]);
        }
        Assert.Equal(0f, GestureKernels.ComputeVelocity(10f, 0f));
        Assert.Equal(200f, GestureKernels.ComputeVelocity(10f, 0.05f), 2);

        // PanGestureRecognizer: ignore 2nd pointer, ignore unknown pointer, Cancelled, Reset
        var pan = new PanGestureRecognizer();
        pan.ProcessTouch(new TouchEvent(0, 10f, 10f, TouchPhase.Began));
        pan.ProcessTouch(new TouchEvent(1, 20f, 20f, TouchPhase.Began)); // ignored while pointer 0 active
        pan.ProcessTouch(new TouchEvent(1, 30f, 30f, TouchPhase.Moved)); // ignored
        pan.ProcessTouch(new TouchEvent(0, 10f, 10f, TouchPhase.Cancelled));
        Assert.Equal(GestureState.Cancelled, pan.State);
        pan.Reset();
        Assert.Equal(GestureState.Possible, pan.State);

        // PinchGestureRecognizer: 1-finger move/end + Reset
        var pinch = new PinchGestureRecognizer();
        pinch.ProcessTouch(new TouchEvent(0, 10f, 10f, TouchPhase.Began));
        pinch.ProcessTouch(new TouchEvent(0, 15f, 15f, TouchPhase.Moved));
        pinch.ProcessTouch(new TouchEvent(0, 15f, 15f, TouchPhase.Ended));
        Assert.Equal(GestureState.Possible, pinch.State);
        pinch.Reset();
        Assert.Equal(1.0f, pinch.Scale);

        // TapGestureRecognizer: move > 10px fails, duration > 0.5s fails, Cancelled resets
        var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
        tap.ProcessTouch(new TouchEvent(1000, 0, 10f, 10f, TouchPhase.Began));
        tap.ProcessTouch(new TouchEvent(1000 + Stopwatch.Frequency, 0, 10f, 10f, TouchPhase.Ended));
        Assert.Equal(GestureState.Failed, tap.State);

        tap.ProcessTouch(new TouchEvent(0, 0f, 0f, TouchPhase.Began));
        tap.ProcessTouch(new TouchEvent(0, 25f, 0f, TouchPhase.Moved));
        Assert.Equal(GestureState.Failed, tap.State);

        tap.ProcessTouch(new TouchEvent(0, 0f, 0f, TouchPhase.Began));
        tap.ProcessTouch(new TouchEvent(0, 0f, 0f, TouchPhase.Cancelled));
        Assert.Equal(GestureState.Possible, tap.State);

        // TouchDispatcher Unregister + Reset
        var dispatcher = new TouchDispatcher();
        dispatcher.RegisterRecognizer(tap);
        dispatcher.RegisterRecognizer(tap); // duplicate ignored
        dispatcher.Reset();
        dispatcher.UnregisterRecognizer(tap);

        // PointerCaptureTable overflow release
        var captures = new PointerCaptureTable();
        var lbl = new Label("P");
        captures.Capture(45, lbl);
        Assert.Same(lbl, captures.GetCaptured(45));
        captures.Release(45);
        Assert.Null(captures.GetCaptured(45));

        // TouchRingBuffer TryDequeue on populated item, Drain(Empty), TouchSnapshot Equals(object)
        var ring = new TouchRingBuffer(4);
        var snap = new TouchSnapshot(123L, 7, 1f, 2f, TouchPhase.Began);
        Assert.True(((object)snap).Equals(snap));
        Assert.False(((object)snap).Equals("not-a-snapshot"));
        Assert.True(ring.TryEnqueue(snap));
        Assert.Equal(0, ring.Drain(Span<TouchSnapshot>.Empty));
        Assert.True(ring.TryDequeue(out var popped));
        Assert.Equal(snap, popped);
    }

    [Fact]
    public void Compositors_Swapchains_And_Controls_CoverAllBranches()
    {
        // HeadlessSwapchain error guards + early-return Resize + Format
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessSwapchain(100, 100, 1f, bufferCount: 0));
        using var hsw = new HeadlessSwapchain(100, 100, 1f, bufferCount: 2);
        Assert.Equal(SwapchainFormat.Rgba8888, hsw.Format);
        hsw.Resize(100, 100, 1f); // identical resize early return

        // HeadlessCompositor(HeadlessSwapchain) + properties
        Assert.Throws<ArgumentNullException>(() => new HeadlessCompositor((HeadlessSwapchain)null!));
        using var hc = new HeadlessCompositor(hsw);
        Assert.Same(hsw, hc.Swapchain);
        Assert.Equal(100, hc.Width);
        Assert.Equal(100, hc.Height);

        // SkiaCompositor(SKCanvas, ownsCanvas: true)
        Assert.Throws<ArgumentNullException>(() => new SkiaCompositor((SKCanvas)null!));
        Assert.Throws<ArgumentNullException>(() => new SkiaCompositor((IMobileSwapchain)null!));
        using var bmp = new SKBitmap(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul);
        var externalCanvas = new SKCanvas(bmp);
        using (var sc = new SkiaCompositor(externalCanvas, ownsCanvas: true))
        {
            var stack = new StackLayout { Orientation = StackOrientation.Horizontal, Spacing = 6f };
            var lCenter = new Label("Center") { Width = 80f, Height = 24f, Alignment = TextAlignment.Center };
            var lEnd = new Label("End") { Width = 80f, Height = 24f, Alignment = TextAlignment.End };
            var lNull = new Label(null!);
            Assert.Equal(string.Empty, lNull.Text);
            lNull.Text = null!;
            Assert.Equal(string.Empty, lNull.Text);

            stack.Add(lCenter);
            stack.Add(lEnd);
            stack.Add(lNull);
            Assert.True(stack.Remove(lNull));
            Assert.False(stack.Remove(lNull));

            int enumCount = 0;
            foreach (MobileView _ in (IEnumerable)stack) enumCount++;
            Assert.Equal(2, enumCount);

            sc.BeginFrame();
            sc.RenderTree(stack, 200f, 200f);
            sc.EndFrame();

            stack.IsEnabled = false;
            Assert.Null(stack.HitTest(10f, 10f));
            stack.Clear();
            Assert.Empty(stack.Children);
        }

        // ScrollView HitTest with null Content
        var emptyScroll = new ScrollView { Width = 100f, Height = 100f };
        emptyScroll.Measure(100f, 100f);
        emptyScroll.Arrange(0f, 0f, 100f, 100f);
        Assert.Same(emptyScroll, emptyScroll.HitTest(10f, 10f));

        // NavigationStack non-generic IEnumerable
        var nav = new NavigationStack { new Screen("S1") };
        int navCount = 0;
        foreach (object _ in (IEnumerable)nav) navCount++;
        Assert.Equal(1, navCount);

        // MetalMobileSwapchain pixel formats + guards
        Assert.Throws<ArgumentOutOfRangeException>(() => new MetalMobileSwapchain(bufferCount: 0));
        using (var m1 = new MetalMobileSwapchain(surface: new MetalSurfaceDescriptor(IntPtr.Zero, IntPtr.Zero, 64, 64, 2f, MetalPixelFormat.Rgba8Unorm, PresentsWithTransaction: true, FramebufferOnly: false)))
        {
            Assert.Equal(SwapchainFormat.Rgba8888, m1.Format);
            Assert.True(m1.SurfaceDescriptor.PresentsWithTransaction);
            Assert.False(m1.SurfaceDescriptor.FramebufferOnly);
        }
        using (var m2 = new MetalMobileSwapchain(surface: new MetalSurfaceDescriptor(IntPtr.Zero, IntPtr.Zero, 64, 64, 2f, MetalPixelFormat.Rgb565)))
        {
            Assert.Equal(SwapchainFormat.Rgb565, m2.Format);
            Assert.Equal(2f, m2.DensityScale);
            m2.Dispose();
            m2.Dispose();
            Assert.Throws<ObjectDisposedException>(() => m2.AcquireNextFrame());
            Assert.Throws<ObjectDisposedException>(() => m2.Resize(32, 32, 1f));
            Assert.Throws<ObjectDisposedException>(() => m2.GetCurrentFrontBitmap());
        }

        // VulkanMobileSwapchain guards + getters
        Assert.Throws<ArgumentOutOfRangeException>(() => new VulkanMobileSwapchain(imageCount: 0));
        using var vsw = new VulkanMobileSwapchain(64, 64, 2f, 2);
        Assert.Equal(2f, vsw.DensityScale);
        Assert.Equal(SwapchainFormat.Rgba8888, vsw.Format);
        Assert.Equal(2, vsw.ImageCount);
        Assert.NotNull(vsw.GetCurrentFrontBitmap());
        vsw.Dispose();
        vsw.Dispose();
        Assert.Throws<ObjectDisposedException>(() => vsw.AcquireNextFrame());
        Assert.Throws<ObjectDisposedException>(() => vsw.Resize(32, 32, 1f));
        Assert.Throws<ObjectDisposedException>(() => vsw.GetCurrentFrontBitmap());
    }

    [Fact]
    public void PlotView_TelemetryView_And_EdgeInferenceHost_CoverAllGuards()
    {
        // PlotView Figure setter & Pan/Pinch handlers
        var f1 = new Figure();
        var f2 = new Figure();
        using var pv = new PlotView();
        Assert.Throws<ArgumentNullException>(() => pv.Figure = null!);
        pv.Figure = f2;
        Assert.Same(f2, pv.Figure);

        pv.Measure(300f, 200f);
        pv.Arrange(0f, 0f, 300f, 200f);

        long t0 = 1000L;
        long dt = Stopwatch.Frequency / 60;
        pv.ProcessTouch(new TouchEvent(t0, 0, 50f, 50f, TouchPhase.Began));
        pv.ProcessTouch(new TouchEvent(t0 + dt, 0, 80f, 70f, TouchPhase.Moved));
        pv.ProcessTouch(new TouchEvent(t0 + 2 * dt, 1, 150f, 50f, TouchPhase.Began));
        pv.ProcessTouch(new TouchEvent(t0 + 3 * dt, 1, 220f, 50f, TouchPhase.Moved));
        pv.ProcessTouch(new TouchEvent(t0 + 4 * dt, 1, 220f, 50f, TouchPhase.Ended));
        pv.ProcessTouch(new TouchEvent(t0 + 5 * dt, 0, 80f, 70f, TouchPhase.Ended));
        f1.Dispose();
        f2.Dispose();

        // TelemetryView slice branch (backing IMemoryOwner<float> longer than rowCount)
        using var rented = System.Buffers.MemoryPool<float>.Shared.Rent(8);
        rented.Memory.Span.Fill(2.5f);
        using var f32 = new Float32Series("Value", 3, rented);
        using var slicedDf = new DataFrame([f32]);
        using var tv = new TelemetryView("SliceTest");
        tv.BindDataFrame(slicedDf, "Value");

        // EdgeInferenceHost all guards, profiles, thread overrides, and disposal
        Assert.Throws<ArgumentNullException>(() => new DelegateEdgeModelRunner("m", 1, 1, 0, null!));

        var customProfile = new EdgeDeviceProfile("CustomNPU", EdgeAcceleratorKind.CpuSimd, Architecture.Arm64, 1024 * 1024, 4, true, true);
        Assert.Equal("CustomNPU", customProfile.DeviceName);
        Assert.Equal(EdgeAcceleratorKind.CpuSimd, customProfile.ActiveAccelerator);
        Assert.Equal(Architecture.Arm64, customProfile.CpuArchitecture);
        Assert.Equal(1024 * 1024, customProfile.TotalMemoryBudgetBytes);
        Assert.True(customProfile.SupportsInt8Quantized);
        Assert.True(customProfile.SupportsFp16);

        var mDesc = new MetalSurfaceDescriptor(new IntPtr(1), new IntPtr(2), 64, 64);
        Assert.Equal(new IntPtr(1), mDesc.CaMetalLayerHandle);
        Assert.Equal(new IntPtr(2), mDesc.MetalDeviceHandle);

        var vDesc = new VulkanSurfaceDescriptor(new IntPtr(3), new IntPtr(4), new IntPtr(5), 64, 64);
        Assert.Equal(new IntPtr(3), vDesc.NativeWindowHandle);
        Assert.Equal(new IntPtr(4), vDesc.VkInstanceHandle);
        Assert.Equal(new IntPtr(5), vDesc.VkSurfaceHandle);

        using (var overrideHost = new EdgeInferenceHost(customProfile, new EdgeInferenceOptions(EdgePowerProfile.HighPerformance, WarmupRuns: 0, ThreadOverride: 3)))
        {
            Assert.Equal(3, overrideHost.EffectiveThreadCount);
            Assert.Equal(EdgePowerProfile.HighPerformance, overrideHost.PowerProfile);
        }

        using var host = new EdgeInferenceHost(customProfile, new EdgeInferenceOptions(EdgePowerProfile.HighPerformance, WarmupRuns: 0, MemoryBudgetBytes: 1024));
        Assert.True(host.EffectiveThreadCount >= 1);
        var zeroMetrics = host.GetMetrics();
        Assert.Equal(0.0, zeroMetrics.AverageLatencyMs);
        Assert.Equal(0.0, zeroMetrics.LastLatencyMs);
        Assert.Equal(EdgePowerProfile.HighPerformance, zeroMetrics.PowerProfile);

        var r1 = new DelegateEdgeModelRunner("m1", 2, 1, 512, (inp, outp) => outp[0] = inp[0] + inp[1]);
        host.LoadModel(r1, runWarmup: false);
        Assert.Throws<InvalidOperationException>(() => host.LoadModel(r1, runWarmup: false));
        Assert.False(host.UnloadModel("missing"));

        float[] out1 = new float[1];
        Assert.Throws<KeyNotFoundException>(() => host.Infer("missing", [1f, 2f], out1));
        Assert.Throws<ArgumentException>(() => host.Infer("m1", [1f], out1));
        Assert.Throws<ArgumentException>(() => host.Infer("m1", [1f, 2f], []));

        Assert.Throws<ArgumentOutOfRangeException>(() => host.InferBatch("m1", [1f, 2f], out1, 0));
        Assert.Throws<KeyNotFoundException>(() => host.InferBatch("missing", [1f, 2f], out1, 1));
        Assert.Throws<ArgumentException>(() => host.InferBatch("m1", [1f], out1, 1));
        Assert.Throws<ArgumentException>(() => host.InferBatch("m1", [1f, 2f, 3f, 4f], out1, 2));

        host.SetPowerProfile(EdgePowerProfile.Balanced);
        Assert.Equal(4, host.EffectiveThreadCount);

        host.Dispose();
        host.Dispose();
        Assert.Throws<ObjectDisposedException>(() => host.SetPowerProfile(EdgePowerProfile.LowPower));
        Assert.Throws<ObjectDisposedException>(() => host.GetMetrics());
    }

    [Fact]
    public void TextShaper_Over512UniqueStrings_KeepsLiveBlobsValidAndWrapsLinearly()
    {
        var typeface = SKTypeface.Default;
        var first = Glacier.Mobile.UI.Text.TextShaper.ShapeSingleLine("anchor-blob-0", typeface, 14f);
        for (int i = 1; i <= 540; i++)
        {
            _ = Glacier.Mobile.UI.Text.TextShaper.ShapeSingleLine($"unique-entry-{i}", typeface, 14f);
        }

        // First shaped line must remain valid and renderable after FIFO cache eviction.
        Assert.True(first.Width > 0f);
        var lbl = new Label("anchor-blob-0") { Width = 128f, Height = 32f };
        lbl.Measure(128f, 32f);
        lbl.Arrange(0f, 0f, 128f, 32f);
        using var bmp = new SKBitmap(128, 32);
        using var canvas = new SKCanvas(bmp);
        lbl.Render(canvas);

        var lines = new System.Collections.Generic.List<Glacier.Mobile.UI.Text.ShapedLine>();
        string longParagraph = string.Join(" ", System.Linq.Enumerable.Repeat("benchmark", 120));
        Glacier.Mobile.UI.Text.TextShaper.WrapParagraph(longParagraph, typeface, 14f, 180f, 20, lines);
        Assert.True(lines.Count > 1);
    }

    [Fact]
    public void MobileView_ContainerOpacityAndClip_ApplyToChildren()
    {
        using var bmp = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Black);

        var stack = new StackLayout
        {
            Opacity = 0.5f,
            ClipToBounds = true,
            Width = 40f,
            Height = 40f
        };
        var child = new Card
        {
            Width = 80f,
            Height = 80f,
            CornerRadius = 0f,
            BackgroundColor = new Color4(255, 0, 0, 255)
        };
        stack.Add(child);
        stack.Measure(40f, 40f);
        stack.Arrange(0f, 0f, 40f, 40f);
        stack.Render(canvas);

        // Inside bounds: red attenuated to ~50% opacity (not 255)
        var inside = bmp.GetPixel(10, 10);
        Assert.InRange(inside.Red, 100, 160);
        // Outside clip bounds: stays black
        var outside = bmp.GetPixel(60, 10);
        Assert.Equal(0, outside.Red);
    }
}
