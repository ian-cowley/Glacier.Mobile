# Glacier.Mobile Empirical Benchmarks (`v2.0.0`)

All standalone measurements on this page were executed in `Release` mode (`-c Release -p:NuGetAudit=false`) using `benchmarks/Glacier.Mobile.Benchmarks`.

---

## Reference Workstation

- **CPU:** AMD Ryzen AI 9 HX 370 (12C/24T Zen 5, AVX-512)
- **Discrete GPU:** NVIDIA GeForce RTX 4060 Laptop GPU (8 GB VRAM, `sm_89`, Vulkan 1.3 ICD)
- **Integrated GPU:** AMD Radeon 890M Graphics (RDNA 3.5)
- **RAM:** 31 GB
- **OS:** Windows 11 (`10.0.26300.0`)
- **Runtime:** `.NET 10.0.15` (`.NET SDK 11.0.100`, Release x64)

---

## How to Reproduce

Run the standalone Release benchmark harness:

```bash
dotnet run --project benchmarks/Glacier.Mobile.Benchmarks/Glacier.Mobile.Benchmarks.csproj -c Release -p:NuGetAudit=false -- --standalone
```

Or run the BenchmarkDotNet suite (`MobileBenchmarks` / `EdgeBenchmarks` with `[MemoryDiagnoser]`):

```bash
dotnet run --project benchmarks/Glacier.Mobile.Benchmarks/Glacier.Mobile.Benchmarks.csproj -c Release -p:NuGetAudit=false
```

---

## Measured Results (`--standalone`, Release x64)

| Workload | Scope | Total Elapsed | Mean Latency | Throughput / Frame Rate |
| :--- | :--- | ---: | ---: | :--- |
| Inertia Damping (`N=1`) | 10,000,000 updates (1D touch) | 49.39 ms | 4.939 ns/op | 202.49 M ops/s |
| Inertia Damping (`N=2`) | 10,000,000 updates (2D touch X/Y) | 49.42 ms | 4.942 ns/op | 202.36 M ops/s |
| Inertia Damping (`N=4`) | 10,000,000 updates (dual-touch) | 74.82 ms | 7.482 ns/op | 133.66 M ops/s |
| Batch `Vector512` Inertia | 10,000 velocities x 50,000 runs | 14.61 ms | 0.292 us/batch | 34,230.16 M items/s |
| Batch `Vector512` Springs | 10,000 springs x 20,000 runs | 29.98 ms | 1.499 us/batch | 6,671.1 M springs/s |
| `TouchDispatcher.Dispatch` | 1,000,000 `TouchPhase.Moved` events | 33.36 ms | 33.360 ns/event | 29.98 M events/s |
| `HeadlessCompositor` Frame | Measure, Arrange & Skia Render (`393x852`, `200` frames) | 21.12 ms | 0.106 ms/frame | 9,468.1 FPS |
| `VirtualList` 100k Rows Scroll | Recycled viewport + HarfBuzz (`393x852`, `200` frames) | 14.83 ms | 0.074 ms/frame | 13,484.9 FPS (`0 B/frame`) |
| `GlacierOnnxEdgeRunner` Infer | `128 -> 32` `Gemm+Relu` (`50,000` runs) | — | 1.797 us/infer | 556.5 K infer/s (`0 B/infer`) |
| `VulkanMobileSwapchain` (`GRContext.CreateVulkan`) | Offscreen GPU render (`393x852`, `200` frames) | — | 0.036 ms/frame | 27,669.4 FPS |

---

## Hardware-Gated Targets (Apple Metal & Android NDK)

> [!NOTE]
> On Windows/Linux CI, `VulkanMobileSwapchain` (`VK_KHR_swapchain` + `SkiaSharp 2.88.9` `GRContext.CreateVulkan`), `GlacierOnnxEdgeRunner` (`CpuSimd`), `VirtualList`, `HarfBuzzSharp` `TextShaper`, and `win-x64` Native AOT publish (`3,263,488 B`, `0` warnings) are hardware-verified.
> `MetalMobileSwapchain` (`CAMetalLayer` / `CADisplayLink` 120Hz) throws `PlatformNotSupportedException` on non-Apple hosts unless `AllowHeadlessFallback = true` is explicitly configured for headless CPU testing. Physical Apple Silicon (`ios-arm64` / `osx-arm64`) and Android (`android-arm64` `AChoreographer` / `GameTextInput` / `AccessibilityNodeProvider`) execution remains hardware-gated.
