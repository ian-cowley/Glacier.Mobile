using System;
using System.IO;
using Glacier.Mobile.Edge;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Xunit;

namespace Glacier.Mobile.Tests;

public class EdgeAndMobileTargetTests
{
    [Fact]
    public void MetalMobileSwapchain_SoftwareFallbackAndCompositor_WorkOnHeadlessHost()
    {
        var desc = new MetalSurfaceDescriptor(
            CaMetalLayerHandle: IntPtr.Zero,
            MetalDeviceHandle: IntPtr.Zero,
            Width: 320,
            Height: 640,
            ContentsScale: 2.0f,
            PixelFormat: MetalPixelFormat.Bgra8Unorm);

        using var swapchain = new MetalMobileSwapchain(surface: desc, bufferCount: 3);
        Assert.Equal(320, swapchain.Width);
        Assert.Equal(640, swapchain.Height);
        Assert.Equal(2.0f, swapchain.DensityScale);
        Assert.Equal(SwapchainFormat.Bgra8888, swapchain.Format);
        Assert.True(swapchain.IsSoftwareFallback);
        Assert.False(swapchain.IsHardwareBacked);

        using var compositor = new SkiaCompositor(swapchain);
        var root = new Column
        {
            BackgroundColor = new Color4(25, 50, 100, 255)
        };
        root.Add(new Label { Text = "Metal Swapchain", FontSize = 18f });

        compositor.BeginFrame();
        compositor.RenderTree(root, swapchain.Width, swapchain.Height);
        compositor.EndFrame();

        Assert.Equal(1, swapchain.PresentedFrameCount);
        Assert.Equal(320, swapchain.GetCurrentFrontBitmap().Width);

        swapchain.Resize(400, 800, 3.0f);
        Assert.Equal(400, swapchain.Width);
        Assert.Equal(800, swapchain.Height);
        Assert.Equal(1, swapchain.ResizeCount);
    }

    [Fact]
    public void VulkanMobileSwapchain_SoftwareFallbackAndResize_WorkCleanly()
    {
        var desc = new VulkanSurfaceDescriptor(
            NativeWindowHandle: IntPtr.Zero,
            VkInstanceHandle: IntPtr.Zero,
            VkSurfaceHandle: IntPtr.Zero,
            Width: 412,
            Height: 915,
            DensityScale: 2.75f,
            Format: SwapchainFormat.Rgba8888,
            PresentMode: VulkanPresentMode.Mailbox);

        using var swapchain = new VulkanMobileSwapchain(surface: desc, imageCount: 3);
        Assert.Equal(412, swapchain.Width);
        Assert.Equal(915, swapchain.Height);
        Assert.Equal(VulkanPresentMode.Mailbox, swapchain.PresentMode);
        Assert.True(swapchain.IsSoftwareFallback);

        using (var frame = swapchain.AcquireNextFrame())
        {
            frame.Canvas.Clear(SkiaSharp.SKColors.DarkSlateBlue);
            swapchain.Present(frame);
        }

        Assert.Equal(1, swapchain.PresentedFrameCount);
        swapchain.Resize(500, 1000, 2.0f);
        Assert.Equal(500, swapchain.Width);
        Assert.Equal(1000, swapchain.Height);
    }

    [Fact]
    public void EdgeInferenceHost_LifecycleBudgetWarmupBatchAndPowerProfile_WorkCorrectly()
    {
        var options = new EdgeInferenceOptions(
            PowerProfile: EdgePowerProfile.Balanced,
            WarmupRuns: 3,
            MemoryBudgetBytes: 1024 * 1024);

        using var host = new EdgeInferenceHost(options: options);
        int execCount = 0;

        var runner = new DelegateEdgeModelRunner(
            modelId: "tiny_linear",
            inputSize: 4,
            outputSize: 2,
            estimatedWeightBytes: 512 * 1024,
            (input, output) =>
            {
                execCount++;
                output[0] = input[0] + input[1];
                output[1] = input[2] * 2.0f - input[3];
            });

        host.LoadModel(runner, runWarmup: true);
        Assert.Equal(3, execCount);

        // Exceeding memory budget must throw cleanly
        var oversized = new DelegateEdgeModelRunner("too_big", 4, 2, 800 * 1024, (_, _) => { });
        Assert.Throws<InvalidOperationException>(() => host.LoadModel(oversized, runWarmup: false));
        oversized.Dispose();

        // Single inference
        float[] output = new float[2];
        host.Infer("tiny_linear", [1f, 2f, 3f, 0.5f], output);
        Assert.Equal([3f, 5.5f], output);

        // Batched inference (batch = 2)
        float[] batchOut = new float[4];
        host.InferBatch("tiny_linear", [1f, 2f, 3f, 0.5f, 10f, 5f, 2f, 1f], batchOut, batchSize: 2);
        Assert.Equal([3f, 5.5f, 15f, 3f], batchOut);

        var metrics = host.GetMetrics();
        Assert.Equal(3, metrics.TotalInferences);
        Assert.Equal(1, metrics.ActiveModelCount);
        Assert.Equal(512 * 1024, metrics.AllocatedModelBytes);

        host.SetPowerProfile(EdgePowerProfile.LowPower);
        Assert.Equal(1, host.EffectiveThreadCount);

        Assert.True(host.UnloadModel("tiny_linear"));
        Assert.Equal(0, host.GetMetrics().ActiveModelCount);
        Assert.Equal(0, host.GetMetrics().AllocatedModelBytes);
    }

    [Fact]
    public void MobileProject_ContainsMultiTargetPropertyAndEdgeAotProfiles()
    {
        string? repoDir = FindRepoRoot();
        Assert.NotNull(repoDir);

        string csprojPath = Path.Combine(repoDir!, "Glacier.Mobile", "src", "Glacier.Mobile", "Glacier.Mobile.csproj");
        string csproj = File.ReadAllText(csprojPath);
        Assert.Contains("EnableMobilePlatformTargets", csproj);
        Assert.Contains("net10.0;net10.0-android;net10.0-ios", csproj);

        string linuxProfile = Path.Combine(repoDir!, "Glacier.Mobile", "src", "Glacier.Mobile", "Properties", "PublishProfiles", "linux-arm64.pubxml");
        string osxProfile = Path.Combine(repoDir!, "Glacier.Mobile", "src", "Glacier.Mobile", "Properties", "PublishProfiles", "osx-arm64.pubxml");
        Assert.True(File.Exists(linuxProfile));
        Assert.True(File.Exists(osxProfile));

        foreach (string profilePath in new[] { linuxProfile, osxProfile })
        {
            string xml = File.ReadAllText(profilePath);
            Assert.Contains("<PublishTrimmed>true</PublishTrimmed>", xml);
            Assert.Contains("<OptimizationPreference>Size</OptimizationPreference>", xml);
            Assert.Contains("<PublishAot>true</PublishAot>", xml);
        }
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Glacier.Mobile")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
