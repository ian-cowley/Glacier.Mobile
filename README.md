![Glacier.Mobile Banner](assets/banner.jpg)

# Glacier.Mobile

[![NuGet CI](https://github.com/ian-cowley/Glacier.Mobile/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Mobile/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Mobile.svg)](https://www.nuget.org/packages/Glacier.Mobile/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-Ready-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)
[![Glacier Ecosystem](https://img.shields.io/badge/Glacier-Ecosystem-0891b2.svg)](https://github.com/ian-cowley/Glacier.Ecosystem)

`Glacier.Mobile` is a cross-platform `.NET 10+` mobile UI layout tree, touch-dispatch pipeline, Metal/Vulkan swapchain HAL, and on-device `EdgeInferenceHost`. Default builds target `net10.0` for portable CI, while `-p:EnableMobilePlatformTargets=true` enables `net10.0-android` and `net10.0-ios`.

Inside the frame loop, OS touch events cross a cache-line-isolated SPSC `TouchRingBuffer`, drive `Tap`/`Pan`/`Pinch` recognizers and SIMD inertia kernels (`GestureKernels`), and composite `Polaris` telemetry and `PlotView` charts cleanly onto headless SkiaSharp or native swapchains.

![Glacier.Mobile Overview](assets/overview.jpg)

<div align="center">

| Glacier.Mobile System Monitor (Headless SkiaSharp Render) |
| :---: |
| <img src="docs/images/glacier_mobile_dashboard.png" width="393" alt="Glacier.Mobile System Monitor" /> |

</div>

## Quick Start

```powershell
dotnet add package Glacier.Mobile
```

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

## Key Capabilities

| Area | Core Types | Highlights |
| :--- | :--- | :--- |
| **Views & Data Binding** | `MobileApplication`, `NavigationStack`, `ScrollView`, `TelemetryView`, `PlotView` | Zero-copy `Polaris` binding via `AsFloatMemory()` and pooled `PlotView` framebuffers |
| **Touch & Gestures** | `TouchRingBuffer`, `TouchDispatcher`, `GestureKernels` | Lock-free 128B-padded SPSC queue, stack-only `TouchEvent`, `Vector512` inertia damping |
| **Swapchain HAL** | `HeadlessCompositor`, `SkiaCompositor`, `VulkanMobileSwapchain`, `MetalMobileSwapchain` | Software Skia fallback for CI; `MetalMobileSwapchain` is experimental (not yet run on Apple hardware) |
| **Edge Inference** | `EdgeInferenceHost`, `DelegateEdgeModelRunner`, `linux-arm64` / `osx-arm64` profiles | Zero-reflection `Span<float>` inference with memory-budget guards and thermal profiles |

## Benchmarks

Measured in `Release` on Windows 11 (`AMD Ryzen AI 9 HX 370`, AVX-512) via `Glacier.Mobile.Benchmarks --standalone`:

| Workload | Scope | Measured Latency | Throughput |
| :--- | :--- | ---: | :--- |
| Inertia Damping (`N=1` / `N=2`) | 10M low-pointer updates | 6.756 ns / 5.172 ns | 148.02M / 193.36M ops/s |
| Batch `Vector512` Inertia | 10,000 velocities | 0.293 us/batch | 34,170.74 M items/s |
| `TouchDispatcher.Dispatch` | 1M pan move events | 34.272 ns/event | 29.18 M events/s |
| `HeadlessCompositor` Frame | Layout + Skia (`393x852`) | 0.137 ms/frame | 7,295.5 FPS |
| `EdgeInferenceHost.Infer` | `128 -> 32` floats (`0 B` alloc) | 2.429 us | ~411.7 K infer/s |

## Go Deeper

- [Tutorial 01: Getting Started](docs/tutorials/01_getting_started.md) — run the sample monitor, dispatch touch events, and publish an edge binary
- [User Manual](docs/manual.md) — `MobileApplication`, layouts, controls, touch recognizers, swapchains, and `EdgeInferenceHost`
- [Architecture](docs/architecture.md) — SPSC `TouchRingBuffer` layout, `SkiaScratchCache`, and HAL design
- [Benchmarks](docs/benchmarks.md) and [Changelog](CHANGELOG.md) — full hardware tables and release history (`v1.1.1`–`v1.2.0`)
- [Sample App](samples/Glacier.Mobile.Sample/Program.cs) — runnable headless dashboard writing PNG snapshots

## Part of the Glacier Ecosystem

`Glacier.Mobile` brings Glacier data and edge inference pipelines to handheld and embedded targets in the [Glacier Ecosystem](https://github.com/ian-cowley/Glacier.Ecosystem):

- [Glacier.Polaris](https://github.com/ian-cowley/Glacier.Polaris) — zero-copy columnar `DataFrame` bound by `TelemetryView`
- [Glacier.Plot](https://github.com/ian-cowley/Glacier.Plot) — vector/raster charts rendered inside `PlotView`
- [Glacier.Graphics](https://github.com/ian-cowley/Glacier.Graphics) — backing `LinearFramebuffer` and `CpuGraphicsCanvas` for plots
- [Glacier.Desktop](https://github.com/ian-cowley/Glacier.Desktop) — companion retained-mode UI and windowing engine for desktop targets

## Credits & Support

Created by **Ian Cowley** — **[Glacier Software](https://glaciersoftware.dev/)** · MIT License ([LICENSE](LICENSE))  
Developed with Antigravity (Google DeepMind) and Claude.

- **Website & Docs:** [glaciersoftware.dev](https://glaciersoftware.dev/)
- **All Repositories:** [github.com/ian-cowley](https://github.com/ian-cowley)
- **GitHub Sponsors:** [github.com/sponsors/ian-cowley](https://github.com/sponsors/ian-cowley)
- **Buy Me a Coffee:** [buymeacoffee.com/glaciersoftware](https://buymeacoffee.com/glaciersoftware)
