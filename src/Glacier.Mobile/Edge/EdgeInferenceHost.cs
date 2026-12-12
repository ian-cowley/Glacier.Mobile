// <copyright file="EdgeInferenceHost.cs" company="Glacier High-Performance Ecosystem">
// Copyright (c) 2026 Ian Cowley. All rights reserved.
// Licensed under the MIT License.
// </copyright>

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Glacier.Mobile.Edge;

/// <summary>
/// Preferred on-device hardware accelerator kind for <see cref="EdgeInferenceHost"/>.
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
/// Edge device capability profile detected or configured for on-device inference.
/// </summary>
public sealed record EdgeDeviceProfile(
    string DeviceName,
    EdgeAcceleratorKind ActiveAccelerator,
    Architecture CpuArchitecture,
    long TotalMemoryBudgetBytes,
    int OptimalThreadCount,
    bool SupportsInt8Quantized = true,
    bool SupportsFp16 = true)
{
    public static EdgeDeviceProfile DetectCurrent(long memoryBudgetBytes = 512L * 1024 * 1024)
    {
        EdgeAcceleratorKind accel = EdgeAcceleratorKind.CpuSimd;
        if (OperatingSystem.IsIOS() || (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64))
            accel = EdgeAcceleratorKind.AppleMetal;
        else if (OperatingSystem.IsAndroid())
            accel = EdgeAcceleratorKind.Vulkan;
        else if (OperatingSystem.IsWindows())
            accel = EdgeAcceleratorKind.DirectMlNpu;

        int threads = Math.Max(1, Math.Min(Environment.ProcessorCount, 4));
        return new EdgeDeviceProfile(
            DeviceName: $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})",
            ActiveAccelerator: accel,
            CpuArchitecture: RuntimeInformation.ProcessArchitecture,
            TotalMemoryBudgetBytes: memoryBudgetBytes,
            OptimalThreadCount: threads);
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
    bool EnableZeroCopyBuffers = true);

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
/// Lightweight, Native AOT-compatible on-device edge inference host managing model registration,
/// memory budgets, warmup, thermal power profiles, and zero-allocation span inference execution.
/// </summary>
public sealed class EdgeInferenceHost : IDisposable
{
    private readonly ConcurrentDictionary<string, IEdgeModelRunner> _models = new(StringComparer.Ordinal);
    private readonly object _metricsLock = new();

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

    public EdgeInferenceHost(EdgeDeviceProfile? deviceProfile = null, EdgeInferenceOptions? options = null)
    {
        Options = options ?? new EdgeInferenceOptions();
        DeviceProfile = deviceProfile ?? EdgeDeviceProfile.DetectCurrent(Options.MemoryBudgetBytes);
        _powerProfile = Options.PowerProfile;
        EffectiveThreadCount = ResolveThreadCount(_powerProfile, Options.ThreadOverride, DeviceProfile.OptimalThreadCount);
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
            float[] warmupIn = new float[runner.InputSize];
            float[] warmupOut = new float[runner.OutputSize];
            for (int w = 0; w < Options.WarmupRuns; w++)
            {
                runner.Run(warmupIn, warmupOut);
            }
        }

        if (!_models.TryAdd(runner.ModelId, runner))
            throw new InvalidOperationException($"Edge model '{runner.ModelId}' is already loaded.");

        System.Threading.Interlocked.Add(ref _allocatedWeightBytes, runner.EstimatedWeightBytes);
    }

    public bool UnloadModel(string modelId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        if (_models.TryRemove(modelId, out var runner))
        {
            System.Threading.Interlocked.Add(ref _allocatedWeightBytes, -runner.EstimatedWeightBytes);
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

        if (input.Length != runner.InputSize)
            throw new ArgumentException($"Input length ({input.Length}) does not match model InputSize ({runner.InputSize}).", nameof(input));
        if (output.Length != runner.OutputSize)
            throw new ArgumentException($"Output length ({output.Length}) does not match model OutputSize ({runner.OutputSize}).", nameof(output));

        long startTs = Stopwatch.GetTimestamp();
        runner.Run(input, output);
        double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;

        lock (_metricsLock)
        {
            _totalInferences++;
            _totalLatencyMs += elapsedMs;
            _lastLatencyMs = elapsedMs;
        }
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

        for (int b = 0; b < batchSize; b++)
        {
            var inSlice = inputs.Slice(b * runner.InputSize, runner.InputSize);
            var outSlice = outputs.Slice(b * runner.OutputSize, runner.OutputSize);
            Infer(modelId, inSlice, outSlice);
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
                AllocatedModelBytes: System.Threading.Interlocked.Read(ref _allocatedWeightBytes),
                ActiveModelCount: _models.Count,
                PowerProfile: _powerProfile);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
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
