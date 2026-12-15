// <copyright file="GlacierOnnxEdgeRunner.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using System.Runtime.InteropServices;
using Glacier.Onnx.Ir;
using Glacier.Onnx.Runtime;

namespace Glacier.Mobile.Edge;

/// <summary>
/// Native AOT-safe edge runner backed by <c>Glacier.Onnx</c> (<see cref="GraphSession"/> + <see cref="ExecutionWorkspace"/>)
/// supporting ONNX, TFLite FlatBuffers, and Safetensors models in Float32, Float16, Int8, and UInt8 precision
/// with zero steady-state heap allocations.
/// </summary>
public sealed class GlacierOnnxEdgeRunner : ITypedEdgeModelRunner
{
    private readonly GraphSession _session;
    private readonly ExecutionWorkspace _workspace;
    private readonly string _inputName;
    private readonly string _outputName;
    private readonly long[] _inputShape;
    private readonly Half[]? _halfInBuf;
    private readonly byte[]? _byteInBuf;
    private readonly float[]? _floatInBuf;
    private bool _disposed;

    public string ModelId { get; }
    public int InputSize { get; }
    public int OutputSize { get; }
    public long EstimatedWeightBytes => _session.EstimatedWeightBytes;
    public EdgeAcceleratorKind ActiveBackend { get; }
    public EdgeTensorPrecision InputPrecision { get; }
    public EdgeTensorPrecision OutputPrecision { get; }
    public GraphSession Session => _session;

    public GlacierOnnxEdgeRunner(
        string modelId,
        GraphSession session,
        EdgeAcceleratorKind activeBackend = EdgeAcceleratorKind.CpuSimd)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(session);

        if (session.Graph.Inputs.Count != 1 || session.Graph.Outputs.Count != 1)
        {
            throw new InvalidOperationException(
                $"GlacierOnnxEdgeRunner requires a single-input/single-output graph (found {session.Graph.Inputs.Count} inputs, {session.Graph.Outputs.Count} outputs).");
        }

        ModelId = modelId;
        _session = session;
        _workspace = session.CreateWorkspace();
        ActiveBackend = activeBackend;

        var inInfo = session.Graph.Inputs[0];
        var outInfo = session.Graph.Outputs[0];
        _inputName = inInfo.Name;
        _outputName = outInfo.Name;
        _inputShape = NormalizeShape(inInfo.Shape);
        InputSize = checked((int)ComputeElementCount(_inputShape));
        OutputSize = checked((int)ComputeElementCount(NormalizeShape(outInfo.Shape)));

        InputPrecision = MapPrecision(inInfo.DataType);
        OutputPrecision = MapPrecision(outInfo.DataType);

        if (inInfo.DataType == GlacierDataType.Float16)
            _halfInBuf = new Half[InputSize];
        else if (inInfo.DataType is GlacierDataType.Int8 or GlacierDataType.UInt8)
            _byteInBuf = new byte[InputSize];
        else
            _floatInBuf = new float[InputSize];
    }

    public static GlacierOnnxEdgeRunner Load(
        string modelId,
        string modelPath,
        IGraphBackend? backend = null,
        GraphSessionOptions? options = null,
        EdgeAcceleratorKind activeBackend = EdgeAcceleratorKind.CpuSimd)
    {
        var graph = ModelConverter.LoadAuto(modelPath);
        var session = GraphSession.Compile(graph, options, backend);
        return new GlacierOnnxEdgeRunner(modelId, session, activeBackend);
    }

    public static GlacierOnnxEdgeRunner Compile(
        string modelId,
        GlacierGraph graph,
        IGraphBackend? backend = null,
        GraphSessionOptions? options = null,
        EdgeAcceleratorKind activeBackend = EdgeAcceleratorKind.CpuSimd)
    {
        var session = GraphSession.Compile(graph, options, backend);
        return new GlacierOnnxEdgeRunner(modelId, session, activeBackend);
    }

    public void Run(ReadOnlySpan<float> input, Span<float> output)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (input.Length != InputSize)
            throw new ArgumentException($"Input length {input.Length} != {InputSize}.", nameof(input));
        if (output.Length != OutputSize)
            throw new ArgumentException($"Output length {output.Length} != {OutputSize}.", nameof(output));

        if (InputPrecision == EdgeTensorPrecision.Float32 && OutputPrecision == EdgeTensorPrecision.Float32)
        {
            _session.Run(input, output, _workspace);
            return;
        }

        // Convert float span to typed graph precision cleanly without heap allocation
        if (InputPrecision == EdgeTensorPrecision.Float16 && _halfInBuf != null)
        {
            for (int i = 0; i < input.Length; i++) _halfInBuf[i] = (Half)input[i];
            var inView = RuntimeTensorView.FromHalfs(_halfInBuf, _inputShape);
            RunSingleView(inView, out var outView);
            CopyOutputToFloat(in outView, output);
            return;
        }

        throw new NotSupportedException($"Direct float Run is unsupported for {InputPrecision} -> {OutputPrecision}; use RunHalf/RunInt8/RunUInt8.");
    }

    public void RunHalf(ReadOnlySpan<Half> input, Span<Half> output)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_halfInBuf == null || InputPrecision != EdgeTensorPrecision.Float16)
            throw new NotSupportedException($"Model '{ModelId}' expects {InputPrecision} input, not Float16.");

        input.CopyTo(_halfInBuf);
        var inView = RuntimeTensorView.FromHalfs(_halfInBuf, _inputShape);
        RunSingleView(inView, out var outView);

        if (outView.DataType == GlacierDataType.Float16)
        {
            outView.AsHalfSpan()[..OutputSize].CopyTo(output);
        }
        else if (outView.DataType == GlacierDataType.Float32)
        {
            var fs = outView.AsFloatSpan();
            for (int i = 0; i < OutputSize; i++) output[i] = (Half)fs[i];
        }
        else
        {
            throw new NotSupportedException($"Unsupported output dtype {outView.DataType} for RunHalf.");
        }
    }

    public void RunInt8(ReadOnlySpan<sbyte> input, Span<sbyte> output)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_byteInBuf == null || InputPrecision != EdgeTensorPrecision.Int8)
            throw new NotSupportedException($"Model '{ModelId}' expects {InputPrecision} input, not Int8.");

        MemoryMarshal.Cast<sbyte, byte>(input).CopyTo(_byteInBuf);
        var inView = RuntimeTensorView.FromBytes(GlacierDataType.Int8, _byteInBuf, _inputShape, InputSize);
        RunSingleView(inView, out var outView);

        if (outView.DataType != GlacierDataType.Int8)
            throw new NotSupportedException($"Model '{ModelId}' returned {outView.DataType}, expected Int8.");

        MemoryMarshal.Cast<byte, sbyte>(outView.AsByteSpan())[..OutputSize].CopyTo(output);
    }

    public void RunUInt8(ReadOnlySpan<byte> input, Span<byte> output)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_byteInBuf == null || InputPrecision != EdgeTensorPrecision.UInt8)
            throw new NotSupportedException($"Model '{ModelId}' expects {InputPrecision} input, not UInt8.");

        input.CopyTo(_byteInBuf);
        var inView = RuntimeTensorView.FromBytes(GlacierDataType.UInt8, _byteInBuf, _inputShape, InputSize);
        RunSingleView(inView, out var outView);

        if (outView.DataType != GlacierDataType.UInt8)
            throw new NotSupportedException($"Model '{ModelId}' returned {outView.DataType}, expected UInt8.");

        outView.AsByteSpan()[..OutputSize].CopyTo(output);
    }

    private void RunSingleView(in RuntimeTensorView inView, out RuntimeTensorView outView)
    {
        Span<NamedTensorView> ins = [new NamedTensorView(_inputName, inView)];
        Span<NamedTensorView> outs = [new NamedTensorView(_outputName, default)];
        _session.Run(ins, outs, _workspace);
        outView = outs[0].Tensor;
    }

    private static void CopyOutputToFloat(in RuntimeTensorView outView, Span<float> dst)
    {
        if (outView.DataType == GlacierDataType.Float32)
        {
            outView.AsFloatSpan()[..dst.Length].CopyTo(dst);
        }
        else if (outView.DataType == GlacierDataType.Float16)
        {
            var hs = outView.AsHalfSpan();
            for (int i = 0; i < dst.Length; i++) dst[i] = (float)hs[i];
        }
        else
        {
            throw new NotSupportedException($"Unsupported output dtype {outView.DataType} for float output.");
        }
    }

    private static EdgeTensorPrecision MapPrecision(GlacierDataType dt) => dt switch
    {
        GlacierDataType.Float16 => EdgeTensorPrecision.Float16,
        GlacierDataType.Int8 => EdgeTensorPrecision.Int8,
        GlacierDataType.UInt8 => EdgeTensorPrecision.UInt8,
        _ => EdgeTensorPrecision.Float32
    };

    private static long[] NormalizeShape(long[] shape)
    {
        if (shape.Length == 0) return [1];
        var copy = new long[shape.Length];
        for (int i = 0; i < shape.Length; i++) copy[i] = shape[i] > 0 ? shape[i] : 1;
        return copy;
    }

    private static long ComputeElementCount(long[] shape)
    {
        long n = 1;
        for (int i = 0; i < shape.Length; i++) n *= shape[i];
        return n;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Dispose();
    }
}
