![Glacier.Mobile Banner](assets/banner.jpg)

# Glacier.Mobile

[![NuGet CI](https://github.com/ian-cowley/Glacier.Mobile/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Mobile/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Mobile.svg)](https://www.nuget.org/packages/Glacier.Mobile/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)
![NativeAOT](https://img.shields.io/badge/NativeAOT-Ready-brightgreen.svg)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)

`Glacier.Mobile` is a cross-platform .NET 10+ mobile UI layout tree, touch-dispatch pipeline, Metal/Vulkan swapchain HAL, SkiaSharp compositor, and on-device `EdgeInferenceHost`. It provides stack-allocated touch payloads, a lock-free SPSC `TouchRingBuffer`, gesture recognizers (`Tap`, `Pan`, `Pinch`), SIMD inertial damping kernels, `MetalMobileSwapchain`, `VulkanMobileSwapchain`, and Native AOT edge publish profiles (`linux-arm64`, `osx-arm64`).

> **Target Frameworks:** Default builds target `net10.0` so Windows/Linux CI hosts without mobile workloads build cleanly. Pass `-p:EnableMobilePlatformTargets=true` to multi-target `net10.0;net10.0-android;net10.0-ios`.

---

## Install

```bash
dotnet add package Glacier.Mobile
```

Or build and test from source:

```bash
git clone https://github.com/ian-cowley/Glacier.Mobile.git
cd Glacier.Mobile
dotnet test Glacier.Mobile.slnx -c Release
```

---

## Visual Gallery

<div align="center">

| Glacier.Mobile System Monitor (Headless SkiaSharp Render) |
| :---: |
| <img src="docs/images/glacier_mobile_dashboard.png" width="393" alt="Glacier.Mobile System Monitor" /> |
| *Headless SkiaSharp render with Polaris DataFrame telemetry stream and touch controls* |

</div>

---

## Quick Start

```csharp
using Glacier.Mobile.Core;
using Glacier.Mobile.Interop;
using Glacier.Mobile.UI;
using Glacier.Mobile.UI.Controls;
using Glacier.Mobile.UI.Layouts;
using Glacier.Mobile.UI.Navigation;
using Glacier.Polaris;
using Glacier.Polaris.Data;

public sealed class AppShell : MobileApplication
{
    protected override MobileView Build()
    {
        var telemetry = new TelemetryView("Real-Time Telemetry");
        var values = new Float32Series("Value", 32);
        for (int i = 0; i < 32; i++) values[i] = MathF.Sin(i * 0.25f) * 10f + 50f;
        telemetry.BindDataFrame(new DataFrame([values]), "Value");

        return new NavigationStack
        {
            new Screen("Dashboard")
            {
                Content = new ScrollView
                {
                    Content = new Column(spacing: 16f)
                    {
                        new Header("System Monitor"),
                        telemetry,
                        new Button("Export Snapshot", onClick: () => { })
                    }
                }
            }
        };
    }
}
```

---

## What You Can Do

- **Retained-Mode Mobile Views & Navigation:** Compose responsive layouts with `StackLayout` (`Column`, `Row`), `ScrollView`, `NavigationStack`, `MobilePage` (`Screen`), `Header`, `Label`, `Button`, `PlotView`, and `TelemetryView`.
- **Zero-Allocation Touch Pipeline:** Queue native touch inputs through the cache-line-isolated SPSC `TouchRingBuffer`, route events through `TouchDispatcher` and `PointerCaptureTable`, and track `Tap`, `Pan`, and `Pinch` gestures with touch bubbling.
- **SIMD Inertia Damping (`GestureKernels`):** Tick kinetic scrolling (`ScrollView.UpdatePhysics`) using `Vector512` / `Vector256` / `Vector128` batch paths and scalar fast-paths for `N=1`/`N=2` velocities.
- **Mobile Swapchains (`MetalMobileSwapchain`, `VulkanMobileSwapchain`):** Bind native `CAMetalLayer` (**experimental — not yet run on Apple hardware**) or Android `ANativeWindow` / `VkSurfaceKHR` descriptors while keeping automatic headless-safe software fallback on CI hosts.
- **On-Device Edge Host (`EdgeInferenceHost`):** Register zero-reflection `IEdgeModelRunner` instances with memory-budget guards, warmup passes, thermal power profiles (`HighPerformance`, `Balanced`, `LowPower`), and batched span inference.
- **Headless SkiaSharp Composition:** Render UI trees deterministically offscreen (`HeadlessCompositor`, `HeadlessSwapchain`) or attach custom OS swapchains via `IMobileSwapchain` and `ICompositor`.

---

## Platform & Compatibility

- **Runtime:** Default `net10.0` (`IsAotCompatible=true`). Enable Android and iOS multi-targeting with `dotnet build -p:EnableMobilePlatformTargets=true`.
- **Edge Native AOT Publish Profiles:** Publish trimmed, size-optimized Native AOT binaries (`<PublishTrimmed>true</PublishTrimmed>`, `<OptimizationPreference>Size</OptimizationPreference>`) via `Properties/PublishProfiles/linux-arm64.pubxml` and `osx-arm64.pubxml`.
- **Graphics Dependency:** `SkiaSharp` (core NuGet package stays platform-neutral; Linux Skia native assets live in sample/test/benchmark projects).
- **Cross-Platform:** Tested on Windows and Linux x64 in GitHub Actions CI. Apple `MetalMobileSwapchain` hardware binding is **experimental — not yet run on Apple hardware**.
- **Validate on a Mac:** Run `dotnet test Glacier.Mobile.slnx -c Release` on `osx-arm64`, validate MSL shaders with `xcrun metal`, and replace mock/fallback Metal numbers with M6 measurements.

---

## Benchmarks

Measured in `Release` on Windows 11 with an AMD Ryzen AI 9 HX 370 (AVX-512). Reproduce with `dotnet run --project benchmarks/Glacier.Mobile.Benchmarks/Glacier.Mobile.Benchmarks.csproj -c Release -- --standalone`:

| Workload | Scope | Measured Latency | Throughput / Rate |
| :--- | :--- | ---: | ---: |
| Inertia Damping (`N=1` / `N=2`) | 10,000,000 low-pointer updates | 6.756 ns / 5.172 ns | 148.02M / 193.36M ops/s |
| Inertia Damping (`N=4` dual-touch) | 10,000,000 updates | 8.503 ns/op | 117.60 M ops/s |
| Batch `Vector512` Inertia Damping | 10,000 velocities (`50,000` runs) | 0.293 us/batch | 34,170.74 M items/s |
| `TouchDispatcher.Dispatch` | 1,000,000 pan move events | 34.272 ns/event | 29.18 M events/s |
| `HeadlessCompositor` Full Tree | Layout + Skia render (`393x852`, `200` frames) | 0.137 ms/frame | 7,295.5 FPS |
| `EdgeInferenceHost.Infer` (`ShortRun`) | `128 -> 32` float inference (`0 B` alloc) | 2.429 us | ~411.7 K infer/s |
| `EdgeInferenceHost.InferBatch` (`ShortRun`) | `16 x 128 -> 32` batch (`0 B` alloc) | 38.399 us | ~416.7 K samples/s |
| `MetalMobileSwapchain` + `SkiaCompositor` (`ShortRun`) | `mock runtime — measures managed dispatch overhead only, not GPU performance` (`393x852` fallback) | 39.560 us | `512 B` alloc |

See [the full benchmark suite](docs/benchmarks.md) for BenchmarkDotNet details and workstation specs.

---

## Documentation

- [User Manual](docs/manual.md) — `MobileApplication`, layouts, controls, `TelemetryView`/`PlotView`, touch recognizers, and compositors
- [Architecture](docs/architecture.md) — SPSC `TouchRingBuffer` padding, `SkiaScratchCache`, `PlotView` framebuffer reuse, and HAL design
- [Benchmarks](docs/benchmarks.md) — Workstation specs and reproducible Release benchmarks
- [Changelog](CHANGELOG.md) — Release history (`v1.1.1` to `v1.2.0`)

---

## License & Credits

Licensed under the [MIT License](LICENSE).

Developed by Ian Cowley, Antigravity (Google DeepMind) and Claude.
