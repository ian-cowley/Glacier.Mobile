using System;
using BenchmarkDotNet.Attributes;
using Glacier.Mobile.Edge;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Onnx.Ir;
using Glacier.Onnx.Runtime;

namespace Glacier.Mobile.Benchmarks;

[MemoryDiagnoser]
public class EdgeBenchmarks : IDisposable
{
    private EdgeInferenceHost _host = null!;
    private float[] _input = null!;
    private float[] _output = null!;
    private float[] _batchIn = null!;
    private float[] _batchOut = null!;
    private VulkanMobileSwapchain? _vulkanGpuSwapchain;
    private SkiaCompositor? _vulkanCompositor;
    private MetalMobileSwapchain _metalFallbackSwapchain = null!;
    private SkiaCompositor _metalCompositor = null!;
    private Column _rootView = null!;

    [GlobalSetup]
    public void Setup()
    {
        _host = new EdgeInferenceHost();

        using var graph = new GlacierGraph { Name = "edge_mlp_128x32" };
        graph.Inputs.Add(new GlacierValueInfo { Name = "x", DataType = GlacierDataType.Float32, Shape = [1, 128] });
        graph.Outputs.Add(new GlacierValueInfo { Name = "y", DataType = GlacierDataType.Float32, Shape = [1, 32] });

        float[] weights = new float[128 * 32];
        for (int i = 0; i < weights.Length; i++) weights[i] = ((i % 11) - 5) * 0.02f;
        graph.Initializers["w"] = GlacierTensor.FromFloats("w", weights, [128, 32]);
        graph.Nodes.Add(new GlacierNode { Name = "mm", OpType = GlacierOpType.Gemm, Inputs = { "x", "w" }, Outputs = { "mm_out" } });
        graph.Nodes.Add(new GlacierNode { Name = "relu", OpType = GlacierOpType.Relu, Inputs = { "mm_out" }, Outputs = { "y" } });

        var runner = GlacierOnnxEdgeRunner.Compile("edge_mlp_128x32", graph);
        _host.LoadModel(runner, runWarmup: true);

        _input = new float[128];
        _output = new float[32];
        _batchIn = new float[16 * 128];
        _batchOut = new float[16 * 32];
        for (int i = 0; i < _batchIn.Length; i++) _batchIn[i] = (i % 7) * 0.1f;
        _batchIn.AsSpan(0, 128).CopyTo(_input);

        if (VulkanMobileSwapchain.IsVulkanLoaderAvailable)
        {
            _vulkanGpuSwapchain = VulkanMobileSwapchain.CreateOffscreenGpu(393, 852);
            _vulkanCompositor = new SkiaCompositor(_vulkanGpuSwapchain);
        }

        _metalFallbackSwapchain = new MetalMobileSwapchain(393, 852, 3.0f, bufferCount: 3);
        _metalCompositor = new SkiaCompositor(_metalFallbackSwapchain);
        _rootView = new Column(spacing: 8f);
        _rootView.Add(new Header("Edge Inference Monitor"));
        _rootView.Add(new Label(_vulkanGpuSwapchain?.ActiveDeviceName ?? "Headless"));
        _rootView.Add(new Button("Run"));
    }

    [Benchmark(Description = "EdgeInferenceHost + GlacierOnnxEdgeRunner (128 -> 32, 0 B alloc)")]
    public void EdgeInferSingle()
    {
        _host.Infer("edge_mlp_128x32", _input, _output);
    }

    [Benchmark(Description = "EdgeInferenceHost.InferBatch (16 x 128 -> 32)")]
    public void EdgeInferBatch16()
    {
        _host.InferBatch("edge_mlp_128x32", _batchIn, _batchOut, batchSize: 16);
    }

    [Benchmark(Description = "VulkanMobileSwapchain (GRContext.CreateVulkan) + SkiaCompositor (393x852)")]
    public void VulkanGpuRenderFrame()
    {
        if (_vulkanCompositor == null) return;
        _vulkanCompositor.BeginFrame();
        _vulkanCompositor.RenderTree(_rootView, 393f, 852f);
        _vulkanCompositor.EndFrame();
    }

    [Benchmark(Description = "MetalMobileSwapchain Headless Fallback (non-Apple host, 393x852)")]
    public void MetalSwapchainRenderFrame()
    {
        _metalCompositor.BeginFrame();
        _metalCompositor.RenderTree(_rootView, 393f, 852f);
        _metalCompositor.EndFrame();
    }

    [GlobalCleanup]
    public void Dispose()
    {
        _vulkanCompositor?.Dispose();
        _metalCompositor?.Dispose();
        _host?.Dispose();
    }
}
