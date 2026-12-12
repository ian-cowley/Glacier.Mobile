using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using Glacier.Mobile.Edge;
using Glacier.Mobile.Rendering;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;

namespace Glacier.Mobile.Benchmarks;

[MemoryDiagnoser]
public class EdgeBenchmarks : IDisposable
{
    private EdgeInferenceHost _host = null!;
    private float[] _input = null!;
    private float[] _output = null!;
    private float[] _batchIn = null!;
    private float[] _batchOut = null!;
    private MetalMobileSwapchain _metalSwapchain = null!;
    private SkiaCompositor _metalCompositor = null!;
    private Column _rootView = null!;

    [GlobalSetup]
    public void Setup()
    {
        _host = new EdgeInferenceHost();
        float[] weights = new float[128 * 32];
        for (int i = 0; i < weights.Length; i++) weights[i] = ((i % 11) - 5) * 0.02f;

        var runner = new DelegateEdgeModelRunner(
            "edge_mlp_128x32",
            inputSize: 128,
            outputSize: 32,
            estimatedWeightBytes: weights.Length * sizeof(float),
            (inp, outp) =>
            {
                for (int o = 0; o < 32; o++)
                {
                    float sum = 0f;
                    int row = o * 128;
                    for (int k = 0; k < 128; k++) sum += inp[k] * weights[row + k];
                    outp[o] = sum > 0f ? sum : 0f;
                }
            });

        _host.LoadModel(runner, runWarmup: true);

        _input = new float[128];
        _output = new float[32];
        _batchIn = new float[16 * 128];
        _batchOut = new float[16 * 32];
        for (int i = 0; i < _batchIn.Length; i++) _batchIn[i] = (i % 7) * 0.1f;
        _batchIn.AsSpan(0, 128).CopyTo(_input);

        _metalSwapchain = new MetalMobileSwapchain(393, 852, 3.0f, bufferCount: 3);
        _metalCompositor = new SkiaCompositor(_metalSwapchain);
        _rootView = new Column(spacing: 8f);
        _rootView.Add(new Header("Edge Inference Monitor"));
        _rootView.Add(new Label("MetalMobileSwapchain Fallback"));
        _rootView.Add(new Button("Run"));
    }

    [Benchmark(Description = "EdgeInferenceHost.Infer (128 -> 32, 0 B alloc)")]
    public void EdgeInferSingle()
    {
        _host.Infer("edge_mlp_128x32", _input, _output);
    }

    [Benchmark(Description = "EdgeInferenceHost.InferBatch (16 x 128 -> 32)")]
    public void EdgeInferBatch16()
    {
        _host.InferBatch("edge_mlp_128x32", _batchIn, _batchOut, batchSize: 16);
    }

    [Benchmark(Description = "MetalMobileSwapchain + SkiaCompositor Render (393x852)")]
    public void MetalSwapchainRenderFrame()
    {
        _metalCompositor.BeginFrame();
        _metalCompositor.RenderTree(_rootView, 393f, 852f);
        _metalCompositor.EndFrame();
    }

    [GlobalCleanup]
    public void Dispose()
    {
        _metalCompositor?.Dispose();
        _host?.Dispose();
    }
}
