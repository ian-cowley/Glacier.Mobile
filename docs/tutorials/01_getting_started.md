# Tutorial: Getting Started with Glacier.Mobile

This guide walks through building `Glacier.Mobile` (`v2.0.1` with `Glacier.Graphics 2.0.0`, `Glacier.Plot 2.0.0`, and `Glacier.Onnx 2.0.0`), running the headless mobile dashboard sample, wiring a `VirtualList` + `EdgeInferenceHost`, and publishing a Native AOT edge binary.

## Prerequisites

- **.NET 10 SDK** installed on Windows, Linux, or macOS.
- Repository cloned locally. (Android/iOS workloads are optional unless passing `-p:EnableMobilePlatformTargets=true`.)

## Step 1: Build and Test on `net10.0`

From the `Glacier.Mobile` root directory:

```powershell
dotnet build Glacier.Mobile.slnx -c Release
dotnet test Glacier.Mobile.slnx -c Release
```

## Step 2: Run the Sample Mobile Shell

Execute `Glacier.Mobile.Sample` to render the `TelemetryMobileApp` view tree offscreen via `HeadlessCompositor`, dispatch simulated touch events, and write PNG frames:

```powershell
dotnet run --project samples/Glacier.Mobile.Sample/Glacier.Mobile.Sample.csproj -c Release
```

## Step 3: Dispatch Touch Input and Run `Glacier.Onnx` Edge Inference

Combine `TouchRingBuffer` + `MobileApplication.Step(dt)` with `EdgeInferenceHost` (using `GlacierOnnxEdgeRunner` for `.onnx`/`.tflite` `GraphSession` models or `DelegateEdgeModelRunner` for custom kernels):

```csharp
using Glacier.Mobile.Edge;

var options = new EdgeInferenceOptions(
    PowerProfile: EdgePowerProfile.Balanced,
    WarmupRuns: 2,
    MemoryBudgetBytes: 256L * 1024 * 1024);

using var host = new EdgeInferenceHost(options: options);
host.LoadModel(new DelegateEdgeModelRunner("identity", 128, 32, 16_384, (input, output) =>
{
    input[..32].CopyTo(output);
}));

Span<float> x = stackalloc float[128];
Span<float> y = stackalloc float[32];
host.Infer("identity", x, y);
```

## Step 4: Publish Native AOT or Mobile Targets

```powershell
dotnet publish src/Glacier.Mobile/Glacier.Mobile.csproj -p:PublishProfile=linux-arm64
dotnet build src/Glacier.Mobile/Glacier.Mobile.csproj -c Release -p:EnableMobilePlatformTargets=true
```

Read [`Tutorial 02: v2.0.0 Deep Dive`](02_v2_deep_dive.md) for dirty-tracked 120Hz frame pacing, `GestureArena` disambiguation, `VirtualList` recycling, IME/semantics bridges, and `GlacierOnnxEdgeRunner` boundaries. See [`docs/manual.md`](../manual.md) for the full API reference and [`docs/benchmarks.md`](../benchmarks.md) for `v2.0` Release measurements.
