![Glacier.Mobile Banner](assets/banner.jpg)

# Glacier.Mobile

[![NuGet CI](https://github.com/ian-cowley/Glacier.Mobile/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Mobile/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Mobile.svg)](https://www.nuget.org/packages/Glacier.Mobile/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-Ready-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)
[![Glacier Ecosystem](https://img.shields.io/badge/Glacier-Ecosystem-0891b2.svg)](https://github.com/ian-cowley/Glacier.Ecosystem)

`Glacier.Mobile` (`v2.0.0`) is a `.NET 10+` Native AOT mobile UI, layout, gesture/spring physics, GPU swapchain HAL, and `Glacier.Onnx` edge inference framework. Default builds target `net10.0` for portable CI, while `-p:EnableMobilePlatformTargets=true` enables `net10.0-android` and `net10.0-ios`.

Inside the 120Hz frame loop, 32-byte `TouchSnapshot` events cross a cache-line-isolated SPSC `TouchRingBuffer`, pass through `TouchResampler` and `GestureArena` (`8dp` touch slop, `Tap`/`Pan`/`Pinch`/`LongPress`), drive SIMD `GestureKernels` (`Vector512`/ARM64 `AdvSimd` inertia and spring physics), lay out responsive `FlexLayout`/`GridLayout`/`VirtualList` trees with `HarfBuzzSharp` text shaping and `TextInput` IME support, export `SemanticsTree` accessibility nodes, and present onto `VulkanMobileSwapchain` (`VK_KHR_swapchain` + `GRContext.CreateVulkan`), `MetalMobileSwapchain` (`CAMetalLayer`, Apple hardware-gated), or headless `SkiaSharp` software buffers.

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
                Content = new SafeAreaView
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
            }
        };
    }
}
```

## Key Capabilities

| Area | Core Types | Highlights |
| :--- | :--- | :--- |
| **Layouts & Virtualization** | `FlexLayout`, `GridLayout`, `SafeAreaView`, `VirtualList`, `ScrollView`, `NavigationStack` | Viewport view recycling (`0 B/frame` steady-state for 100k rows), spring transitions, overscroll rubber-band bounce |
| **Controls, Text & A11y** | `Label`, `TextInput`, `TextShaper`, `Button`, `Switch`, `CheckBox`, `Slider`, `ProgressBar`, `TabBar`, `BottomSheet`, `ModalDialog`, `SemanticsTree` | `HarfBuzzSharp` shaping & wrapping, `ITextInputBridge` IME, TalkBack `AccessibilityNodeProvider` & VoiceOver `UIAccessibilityContainer` |
| **Touch & Physics** | `TouchRingBuffer`, `TouchResampler`, `GestureArena`, `GestureKernels` | 32B aligned `TouchEvent`, 128B-padded SPSC ring, `8dp` touch slop, `Vector512` / ARM64 `AdvSimd` FMA springs & damping |
| **Swapchain HAL & Pacing** | `VulkanMobileSwapchain`, `MetalMobileSwapchain`, `HeadlessSwapchain`, `IFramePacer` | Real `[LibraryImport]` `VK_KHR_swapchain` + `GRContext.CreateVulkan` on Windows/Android; honest Apple `MetalMobileSwapchain` gating; `AChoreographer`/`CADisplayLink` |
| **Edge AI (`Glacier.Onnx`)** | `EdgeInferenceHost`, `GlacierOnnxEdgeRunner`, `IThermalMonitor` | Honest SIMD/driver probing, zero-alloc `GraphSession`/`ExecutionWorkspace` (`Float32`/`Float16`/`Int8`/`UInt8`), bounded `Channel` `InferAsync`, thermal throttling |

## Benchmarks

Measured in `Release` on Windows 11 (`AMD Ryzen AI 9 HX 370`, AVX-512, RTX 4060 Vulkan ICD) via `Glacier.Mobile.Benchmarks --standalone`:

| Workload | Scope | Measured Latency | Throughput / Alloc |
| :--- | :--- | ---: | :--- |
| Inertia Damping (`N=1` / `N=2`) | 10M low-pointer updates | 4.939 ns / 4.942 ns | 202.49M / 202.36M ops/s |
| Batch `Vector512` Inertia | 10,000 velocities | 0.292 us/batch | 34,230.16 M items/s |
| Batch `Vector512` Springs | 10,000 damped springs | 1.499 us/batch | 6,671.1 M springs/s |
| `TouchDispatcher.Dispatch` | 1M pan move events | 33.360 ns/event | 29.98 M events/s |
| `HeadlessCompositor` Frame | Layout + Skia (`393x852`) | 0.106 ms/frame | 9,468.1 FPS |
| `VirtualList` 100k Scroll | Recycled viewport (`393x852`) | 0.074 ms/frame | 13,484.9 FPS (`0 B/frame`) |
| `GlacierOnnxEdgeRunner.Infer` | `128 -> 32` `Gemm+Relu` | 1.797 us | 556.5 K infer/s (`0 B/infer`) |
| `VulkanMobileSwapchain` | Offscreen `GRContext.CreateVulkan` (`393x852`) | 0.036 ms/frame | 27,669.4 FPS |

## Go Deeper

- [v2.0.0 Upgrade Plan](docs/V2_UPGRADE_PLAN.md) — P0/P1/P2 engineering blueprint, cross-repo contracts, and verification matrix
- [Tutorial 01: Getting Started](docs/tutorials/01_getting_started.md) — run the sample monitor, dispatch touch events, and publish an edge binary
- [User Manual](docs/manual.md) — `MobileApplication`, layouts, controls, touch recognizers, swapchains, and `EdgeInferenceHost`
- [Architecture](docs/architecture.md) — SPSC `TouchRingBuffer` layout, `SkiaScratchCache`, and HAL design
- [Benchmarks](docs/benchmarks.md) and [Changelog](CHANGELOG.md) — full hardware tables and release history (`v1.1.1`–`v2.0.0`)
- [Sample App](samples/Glacier.Mobile.Sample/Program.cs) — runnable headless dashboard writing PNG snapshots

## Part of the Glacier Ecosystem

`Glacier.Mobile` brings Glacier data, plotting, and edge inference pipelines to handheld and embedded targets in the [Glacier Ecosystem](https://github.com/ian-cowley/Glacier.Ecosystem):

- [Glacier.Onnx](https://github.com/ian-cowley/Glacier.Onnx) — Native AOT ONNX/TFLite runtime powering `GlacierOnnxEdgeRunner`
- [Glacier.Polaris](https://github.com/ian-cowley/Glacier.Polaris) — zero-copy columnar `DataFrame` bound by `TelemetryView` and `PolarisTableVirtualAdapter`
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
