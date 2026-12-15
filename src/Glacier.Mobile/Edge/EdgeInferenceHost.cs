// <copyright file="EdgeInferenceHost.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Glacier.Mobile.Rendering;

namespace Glacier.Mobile.Edge;

/// <summary>
/// Active hardware accelerator kind actually executing inference in <see cref="EdgeInferenceHost"/>.
/// </summary>
public enum EdgeAcceleratorKind
{
    Auto = 0,
    CpuSimd = 1,
    AppleMetal = 2,
    Vulkan = 3,
    DirectMlNpu = 4
}

/// <summary>
/// Thermal / battery power budget profile for mobile &amp; edge inference.
/// </summary>
public enum EdgePowerProfile
{
    HighPerformance = 0,
    Balanced = 1,
    LowPower = 2
}

/// <summary>
/// Quantization / element precision kind for edge model tensors.
/// </summary>
public enum EdgeTensorPrecision : byte
{
    Float32 = 0,
    Float16 = 1,
    Int8 = 2,
    UInt8 = 3
}

/// <summary>
/// Edge device capability profile probed honestly at runtime without OS-based GPU spoofing.
/// </summary>
public sealed record EdgeDeviceProfile(
    string DeviceName,
    EdgeAcceleratorKind ActiveAccelerator,
    Architecture CpuArchitecture,
    long TotalMemoryBudgetBytes,
    int OptimalThreadCount,
    bool SupportsInt8Quantized = true,
    bool SupportsFp16 = true,
    string SimdCapability = "Scalar",
    bool HasVulkanLoader = false,
    bool HasMetalFramework = false)
{
    public static EdgeDeviceProfile DetectCurrent(long memoryBudgetBytes = 512L * 1024 * 1024)
    {
        string simd = DetectSimdCapability();
        bool hasVulkan = VulkanMobileSwapchain.IsVulkanLoaderAvailable;
        bool hasMetal = OperatingSystem.IsIOS() || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();

        // Honest reporting: default managed/Glacier.Onnx host runs on CPU SIMD unless a GPU/NPU delegate is attached.
        EdgeAcceleratorKind accel = EdgeAcceleratorKind.CpuSimd;

        int threads = Math.Max(1, Math.Min(Math.Max(1, Environment.ProcessorCount - 2), 4));
        return new EdgeDeviceProfile(
            DeviceName: $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture}, {simd})",
            ActiveAccelerator: accel,
            CpuArchitecture: RuntimeInformation.ProcessArchitecture,
            TotalMemoryBudgetBytes: memoryBudgetBytes,
            OptimalThreadCount: threads,
            SupportsInt8Quantized: true,
            SupportsFp16: true,
            SimdCapability: simd,
            HasVulkanLoader: hasVulkan,
            HasMetalFramework: hasMetal);
    }

    private static string DetectSimdCapability()
    {
        if (Avx512F.IsSupported)
            return AvxVnni.IsSupported ? "AVX-512+VNNI" : "AVX-512";
        if (Avx2.IsSupported)
            return AvxVnni.IsSupported ? "AVX2+VNNI" : "AVX2+FMA";
        if (AdvSimd.IsSupported)
            return Dp.IsSupported ? "ARM64 NEON+DotProd" : "ARM64 NEON";
        if (Vector128.IsHardwareAccelerated)
            return "Vector128";
        return "Scalar";
    }
}

/// <summary>
/// Configuration options for <see cref="EdgeInferenceHost"/>.
/// </summary>
public sealed record EdgeInferenceOptions(
    EdgePowerProfile PowerProfile = EdgePowerProfile.Balanced,
    int WarmupRuns = 2,
    long MemoryBudgetBytes = 512L * 1024 * 1024,
    int? ThreadOverride = null,
    bool EnableZeroCopyBuffers = true,
    int AsyncQueueCapacity = 32);

/// <summary>
/// Telemetry snapshot from <see cref="EdgeInferenceHost"/>.
/// </summary>
public readonly record struct EdgeInferenceMetrics(
    long TotalInferences,
    double LastLatencyMs,
    double AverageLatencyMs,
    long AllocatedModelBytes,
    int ActiveModelCount,
    EdgePowerProfile PowerProfile);

/// <summary>
/// Native AOT-safe contract for an on-device model runner hosted by <see cref="EdgeInferenceHost"/>.
/// </summary>
public interface IEdgeModelRunner : IDisposable
{
    string ModelId { get; }
    int InputSize { get; }
    int OutputSize { get; }
    long EstimatedWeightBytes { get; }
    void Run(ReadOnlySpan<float> input, Span<float> output);
}

/// <summary>
/// Extended contract supporting FP16/INT8/UINT8 quantized spans and honest backend telemetry.
/// </summary>
public interface ITypedEdgeModelRunner : IEdgeModelRunner
{
    EdgeAcceleratorKind ActiveBackend { get; }
    EdgeTensorPrecision InputPrecision { get; }
    EdgeTensorPrecision OutputPrecision { get; }

    void RunHalf(ReadOnlySpan<Half> input, Span<Half> output);
    void RunInt8(ReadOnlySpan<sbyte> input, Span<sbyte> output);
    void RunUInt8(ReadOnlySpan<byte> input, Span<byte> output);
}

/// <summary>
/// Lightweight delegate-backed <see cref="IEdgeModelRunner"/> for zero-reflection Native AOT edge workloads.
/// </summary>
public sealed class DelegateEdgeModelRunner : IEdgeModelRunner
{
    public delegate void SpanInferenceAction(ReadOnlySpan<float> input, Span<float> output);

    private readonly SpanInferenceAction _action;
    private bool _disposed;

    public string ModelId { get; }
    public int InputSize { get; }
    public int OutputSize { get; }
    public long EstimatedWeightBytes { get; }

    public DelegateEdgeModelRunner(
        string modelId,
        int inputSize,
        int outputSize,
        long estimatedWeightBytes,
        SpanInferenceAction action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inputSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputSize);
        ArgumentOutOfRangeException.ThrowIfNegative(estimatedWeightBytes);
        _action = action ?? throw new ArgumentNullException(nameof(action));

        ModelId = modelId;
        InputSize = inputSize;
        OutputSize = outputSize;
        EstimatedWeightBytes = estimatedWeightBytes;
    }

    public void Run(ReadOnlySpan<float> input, Span<float> output)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _action(input, output);
    }

    public void Dispose()
    {
        _disposed = true;
    }
}

/// <summary>
/// Native AOT-compatible on-device edge inference host managing model registration,
/// memory budgets, warmup, thermal throttling, pooled batched execution, and async worker queues.
/// </summary>
public sealed class EdgeInferenceHost : IDisposable
{
    private readonly record struct AsyncWorkItem(
        string ModelId,
        ReadOnlyMemory<float> Input,
        Memory<float> Output,
        TaskCompletionSource Completion);

    private readonly ConcurrentDictionary<string, IEdgeModelRunner> _models = new(StringComparer.Ordinal);
    private readonly object _metricsLock = new();
    private readonly object _asyncInitLock = new();
    private readonly IThermalMonitor? _thermalMonitor;

    private Channel<AsyncWorkItem>? _asyncChannel;
    private Task? _asyncWorker;
    private CancellationTokenSource? _asyncCts;

    private long _allocatedWeightBytes;
    private long _totalInferences;
    private double _totalLatencyMs;
    private double _lastLatencyMs;
    private EdgePowerProfile _powerProfile;
    private bool _disposed;

    public EdgeDeviceProfile DeviceProfile { get; }
    public EdgeInferenceOptions Options { get; }
    public EdgePowerProfile PowerProfile => _powerProfile;
    public int EffectiveThreadCount { get; private set; }
    public EdgeThermalState CurrentThermalState => _thermalMonitor?.CurrentState ?? EdgeThermalState.Nominal;

    public EdgeInferenceHost(
        EdgeDeviceProfile? deviceProfile = null,
        EdgeInferenceOptions? options = null,
        IThermalMonitor? thermalMonitor = null)
    {
        Options = options ?? new EdgeInferenceOptions();
        DeviceProfile = deviceProfile ?? EdgeDeviceProfile.DetectCurrent(Options.MemoryBudgetBytes);
        _powerProfile = Options.PowerProfile;
        EffectiveThreadCount = ResolveThreadCount(_powerProfile, Options.ThreadOverride, DeviceProfile.OptimalThreadCount);

        _thermalMonitor = thermalMonitor;
        if (_thermalMonitor != null)
        {
            _thermalMonitor.ThermalStateChanged += OnThermalStateChanged;
            ApplyThermalState(_thermalMonitor.CurrentState);
        }
    }

    private void OnThermalStateChanged(EdgeThermalState state)
    {
        if (!_disposed)
            ApplyThermalState(state);
    }

    private void ApplyThermalState(EdgeThermalState state)
    {
        var target = state switch
        {
            EdgeThermalState.Critical => EdgePowerProfile.LowPower,
            EdgeThermalState.Serious => EdgePowerProfile.Balanced,
            _ => Options.PowerProfile
        };
        _powerProfile = target;
        EffectiveThreadCount = ResolveThreadCount(target, Options.ThreadOverride, DeviceProfile.OptimalThreadCount);
    }

    public void SetPowerProfile(EdgePowerProfile profile)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _powerProfile = profile;
        EffectiveThreadCount = ResolveThreadCount(profile, Options.ThreadOverride, DeviceProfile.OptimalThreadCount);
    }

    public void LoadModel(IEdgeModelRunner runner, bool runWarmup = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(runner);

        if (_models.ContainsKey(runner.ModelId))
            throw new InvalidOperationException($"Edge model '{runner.ModelId}' is already loaded.");

        long newTotalBytes = checked(_allocatedWeightBytes + runner.EstimatedWeightBytes);
        if (newTotalBytes > Options.MemoryBudgetBytes)
            throw new InvalidOperationException(
                $"Loading model '{runner.ModelId}' ({runner.EstimatedWeightBytes} B) exceeds edge memory budget ({Options.MemoryBudgetBytes} B).");

        if (runWarmup && Options.WarmupRuns > 0)
        {
            float[] warmupIn = ArrayPool<float>.Shared.Rent(runner.InputSize);
            float[] warmupOut = ArrayPool<float>.Shared.Rent(runner.OutputSize);
            try
            {
                warmupIn.AsSpan(0, runner.InputSize).Clear();
                warmupOut.AsSpan(0, runner.OutputSize).Clear();
                for (int w = 0; w < Options.WarmupRuns; w++)
                {
                    runner.Run(warmupIn.AsSpan(0, runner.InputSize), warmupOut.AsSpan(0, runner.OutputSize));
                }
            }
            finally
            {
                ArrayPool<float>.Shared.Return(warmupIn);
                ArrayPool<float>.Shared.Return(warmupOut);
            }
        }

        if (!_models.TryAdd(runner.ModelId, runner))
            throw new InvalidOperationException($"Edge model '{runner.ModelId}' is already loaded.");

        Interlocked.Add(ref _allocatedWeightBytes, runner.EstimatedWeightBytes);
    }

    public bool UnloadModel(string modelId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        if (_models.TryRemove(modelId, out var runner))
        {
            Interlocked.Add(ref _allocatedWeightBytes, -runner.EstimatedWeightBytes);
            runner.Dispose();
            return true;
        }
        return false;
    }

    public void Infer(string modelId, ReadOnlySpan<float> input, Span<float> output)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        if (!_models.TryGetValue(modelId, out var runner))
            throw new KeyNotFoundException($"Edge model '{modelId}' is not loaded.");

        ValidateLengths(input.Length, output.Length, runner);

        long startTs = Stopwatch.GetTimestamp();
        runner.Run(input, output);
        double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;

        RecordMetrics(1, elapsedMs);
    }

    public void InferHalf(string modelId, ReadOnlySpan<Half> input, Span<Half> output)
    {
        var typed = ResolveTypedRunner(modelId, input.Length, output.Length);
        long startTs = Stopwatch.GetTimestamp();
        typed.RunHalf(input, output);
        RecordMetrics(1, (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency);
    }

    public void InferInt8(string modelId, ReadOnlySpan<sbyte> input, Span<sbyte> output)
    {
        var typed = ResolveTypedRunner(modelId, input.Length, output.Length);
        long startTs = Stopwatch.GetTimestamp();
        typed.RunInt8(input, output);
        RecordMetrics(1, (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency);
    }

    public void InferUInt8(string modelId, ReadOnlySpan<byte> input, Span<byte> output)
    {
        var typed = ResolveTypedRunner(modelId, input.Length, output.Length);
        long startTs = Stopwatch.GetTimestamp();
        typed.RunUInt8(input, output);
        RecordMetrics(1, (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency);
    }

    public void InferBatch(string modelId, ReadOnlySpan<float> inputs, Span<float> outputs, int batchSize)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        if (!_models.TryGetValue(modelId, out var runner))
            throw new KeyNotFoundException($"Edge model '{modelId}' is not loaded.");

        int reqIn = checked(batchSize * runner.InputSize);
        int reqOut = checked(batchSize * runner.OutputSize);
        if (inputs.Length < reqIn)
            throw new ArgumentException($"Batch input length ({inputs.Length}) < {reqIn}.", nameof(inputs));
        if (outputs.Length < reqOut)
            throw new ArgumentException($"Batch output length ({outputs.Length}) < {reqOut}.", nameof(outputs));

        long startTs = Stopwatch.GetTimestamp();
        for (int b = 0; b < batchSize; b++)
        {
            var inSlice = inputs.Slice(b * runner.InputSize, runner.InputSize);
            var outSlice = outputs.Slice(b * runner.OutputSize, runner.OutputSize);
            runner.Run(inSlice, outSlice);
        }
        double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;
        RecordMetrics(batchSize, elapsedMs);
    }

    /// <summary>
    /// Enqueues inference onto a bounded single-reader background worker so 120Hz UI frame ticks never stall.
    /// </summary>
    public async ValueTask InferAsync(
        string modelId,
        ReadOnlyMemory<float> input,
        Memory<float> output,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        if (!_models.TryGetValue(modelId, out var runner))
            throw new KeyNotFoundException($"Edge model '{modelId}' is not loaded.");
        ValidateLengths(input.Length, output.Length, runner);

        EnsureAsyncWorkerStarted();

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new AsyncWorkItem(modelId, input, output, tcs);
        await _asyncChannel!.Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
        await tcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private ITypedEdgeModelRunner ResolveTypedRunner(string modelId, int inLen, int outLen)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        if (!_models.TryGetValue(modelId, out var runner))
            throw new KeyNotFoundException($"Edge model '{modelId}' is not loaded.");
        ValidateLengths(inLen, outLen, runner);
        if (runner is not ITypedEdgeModelRunner typed)
            throw new NotSupportedException($"Runner '{modelId}' does not implement ITypedEdgeModelRunner.");
        return typed;
    }

    private static void ValidateLengths(int inLen, int outLen, IEdgeModelRunner runner)
    {
        if (inLen != runner.InputSize)
            throw new ArgumentException($"Input length ({inLen}) does not match model InputSize ({runner.InputSize}).", nameof(inLen));
        if (outLen != runner.OutputSize)
            throw new ArgumentException($"Output length ({outLen}) does not match model OutputSize ({runner.OutputSize}).", nameof(outLen));
    }

    private void RecordMetrics(int count, double totalElapsedMs)
    {
        lock (_metricsLock)
        {
            _totalInferences += count;
            _totalLatencyMs += totalElapsedMs;
            _lastLatencyMs = totalElapsedMs / count;
        }
    }

    private void EnsureAsyncWorkerStarted()
    {
        if (_asyncChannel != null) return;
        lock (_asyncInitLock)
        {
            if (_asyncChannel != null) return;
            _asyncCts = new CancellationTokenSource();
            _asyncChannel = Channel.CreateBounded<AsyncWorkItem>(new BoundedChannelOptions(Math.Max(1, Options.AsyncQueueCapacity))
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            _asyncWorker = Task.Run(() => RunAsyncWorkerLoop(_asyncChannel.Reader, _asyncCts.Token));
        }
    }

    private async Task RunAsyncWorkerLoop(ChannelReader<AsyncWorkItem> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var item in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    Infer(item.ModelId, item.Input.Span, item.Output.Span);
                    item.Completion.TrySetResult();
                }
                catch (Exception ex)
                {
                    item.Completion.TrySetException(ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on Dispose
        }
    }

    public EdgeInferenceMetrics GetMetrics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_metricsLock)
        {
            double avg = _totalInferences > 0 ? _totalLatencyMs / _totalInferences : 0.0;
            return new EdgeInferenceMetrics(
                TotalInferences: _totalInferences,
                LastLatencyMs: _lastLatencyMs,
                AverageLatencyMs: avg,
                AllocatedModelBytes: Interlocked.Read(ref _allocatedWeightBytes),
                ActiveModelCount: _models.Count,
                PowerProfile: _powerProfile);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_thermalMonitor != null)
            _thermalMonitor.ThermalStateChanged -= OnThermalStateChanged;

        _asyncChannel?.Writer.TryComplete();
        _asyncCts?.Cancel();
        try { _asyncWorker?.GetAwaiter().GetResult(); } catch { }
        _asyncCts?.Dispose();

        foreach (var kv in _models)
        {
            kv.Value.Dispose();
        }
        _models.Clear();
        _allocatedWeightBytes = 0;
    }

    private static int ResolveThreadCount(EdgePowerProfile profile, int? threadOverride, int optimal)
    {
        if (threadOverride.HasValue && threadOverride.Value > 0)
            return threadOverride.Value;

        return profile switch
        {
            EdgePowerProfile.HighPerformance => Math.Max(1, Environment.ProcessorCount),
            EdgePowerProfile.Balanced => Math.Max(1, optimal),
            EdgePowerProfile.LowPower => 1,
            _ => Math.Max(1, optimal)
        };
    }
}
