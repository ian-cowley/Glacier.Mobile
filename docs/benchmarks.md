# Glacier.Mobile Empirical Benchmarks

All standalone measurements on this page were executed in `Release` mode (`-c Release`) using `benchmarks/Glacier.Mobile.Benchmarks`.

---

## Reference Workstation

- **CPU:** AMD Ryzen AI 9 HX 370 (12C/24T Zen 5, AVX-512)
- **Discrete GPU:** NVIDIA GeForce RTX 4060 Laptop GPU (8 GB VRAM, `sm_89`)
- **Integrated GPU:** AMD Radeon 890M Graphics (RDNA 3.5)
- **RAM:** 31 GB
- **OS:** Windows 11 (`10.0.26300.0`)
- **Runtime:** `.NET 10.0.15` (`.NET SDK 11.0.100`, Release x64)

---

## How to Reproduce

Run the standalone Release benchmark harness:

```bash
dotnet run --project benchmarks/Glacier.Mobile.Benchmarks/Glacier.Mobile.Benchmarks.csproj -c Release -- --standalone
```

Or run the BenchmarkDotNet suite (`MobileBenchmarks` with `[MemoryDiagnoser]` and `[DisassemblyDiagnoser]`):

```bash
dotnet run --project benchmarks/Glacier.Mobile.Benchmarks/Glacier.Mobile.Benchmarks.csproj -c Release
```

---

## Measured Results

| Workload | Scope | Total Elapsed | Mean Latency | Throughput / Frame Rate |
| :--- | :--- | ---: | ---: | ---: |
| Inertia Damping (`N=1`) | 10,000,000 updates (1D touch) | 67.56 ms | 6.756 ns/op | 148.02 M ops/s |
| Inertia Damping (`N=2`) | 10,000,000 updates (2D touch X/Y) | 51.72 ms | 5.172 ns/op | 193.36 M ops/s |
| Inertia Damping (`N=4`) | 10,000,000 updates (dual-touch) | 85.03 ms | 8.503 ns/op | 117.60 M ops/s |
| Batch `Vector512` Inertia | 10,000 velocities x 50,000 runs | 14.63 ms | 0.293 us/batch | 34,170.74 M items/s |
| `TouchDispatcher.Dispatch` | 1,000,000 `TouchPhase.Moved` events | 34.27 ms | 34.272 ns/event | 29.18 M events/s |
| `HeadlessCompositor` Frame | Measure, Arrange & Skia Render (`393x852`, `200` frames) | 27.41 ms | 0.137 ms/frame | 7,295.5 FPS |

---

## Edge Inference & Metal Swapchain (`BenchmarkDotNet v0.15.8 ShortRun`)

> [!NOTE]
> `MetalMobileSwapchain` hardware presentation is **experimental — not yet run on Apple hardware**. The Metal row below runs in headless fallback (`mock runtime — measures managed dispatch overhead only, not GPU performance`).

Reproduce with `dotnet run --project benchmarks/Glacier.Mobile.Benchmarks/Glacier.Mobile.Benchmarks.csproj -c Release -- --job short --filter *EdgeBenchmarks*`:

| Method | Scope | Mean | StdDev | Allocated |
| :--- | :--- | ---: | ---: | ---: |
| `EdgeInferenceHost.Infer` | `128 -> 32` single inference | `2.429 us` | `0.044 us` | `0 B` |
| `EdgeInferenceHost.InferBatch` | `16 x 128 -> 32` batched inference | `38.399 us` | `0.353 us` | `0 B` |
| `MetalMobileSwapchain` + `SkiaCompositor` | `mock runtime — measures managed dispatch overhead only, not GPU performance` (`393x852`) | `39.560 us` | `0.265 us` | `512 B` |

### Validate on a Mac

1. Run `dotnet test Glacier.Mobile.slnx -c Release` on `osx-arm64`.
2. Compile any custom MSL shaders with `xcrun -sdk macosx metal` before binding a `CAMetalLayer`.
3. Replace the mock Metal swapchain measurement above with live Apple Silicon (M6) numbers.
