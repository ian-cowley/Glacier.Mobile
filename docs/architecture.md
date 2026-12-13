# Glacier.Mobile Architecture

`Glacier.Mobile` is designed as a headless, allocation-free UI and gesture pipeline whose platform surface is isolated behind `IMobileSwapchain` and `ICompositor`.

---

## Frame & Input Data Flow

```mermaid
%%{init: {'theme': 'base', 'themeVariables': {
  'background': '#0f1014',
  'primaryColor': '#181a20',
  'primaryTextColor': '#e5e7eb',
  'primaryBorderColor': '#06b6d4',
  'lineColor': '#8b93a3',
  'secondaryColor': '#131419',
  'tertiaryColor': '#1e2028',
  'fontFamily': 'Inter, Segoe UI, sans-serif'
}}}%%
flowchart LR
    OSThread["OS Input Thread"] -->|TryEnqueue TouchSnapshot| Ring["SPSC TouchRingBuffer (128B Padded Cursors)"]
    Ring -->|Batch Drain / Dispatch| Disp["TouchDispatcher + PointerCaptureTable"]
    Disp -->|Touch Bubbles| Gestures["Tap / Pan / Pinch Recognizers"]
    Gestures --> Tree["MobileView Tree (Column, ScrollView, TelemetryView, PlotView)"]
    Phys["GestureKernels (Vector512 / Scalar Fast-Path)"] --> Tree
    Tree -->|SkiaScratchCache| Comp["ICompositor (HeadlessCompositor / SkiaCompositor)"]
    Comp --> Swap["IMobileSwapchain (Headless / MetalMobileSwapchain / VulkanMobileSwapchain)"]
    Edge["EdgeInferenceHost (IEdgeModelRunner + Memory Budget)"] --> Tree

    style Ring fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style Tree fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style Swap fill:#131419,stroke:#f59e0b,color:#e5e7eb
    style Edge fill:#1e2028,stroke:#22d3ee,color:#e5e7eb
```

---

## Key Internal Mechanisms

1. **False-Sharing-Free SPSC `TouchRingBuffer`:**
   - Producer `_head` and consumer `_tail` live in separate 128-byte explicitly laid-out `PaddedCursor` structs (`[FieldOffset(64)] public long Value`, `[FieldOffset(72)] public long CachedRemote`), avoiding cache-line bouncing on multi-core devices and minimizing cross-thread `Volatile.Read` traffic.
   - `Drain(Span<TouchSnapshot>)` copies contiguous wrap-around segments in bulk via `Span.CopyTo`.
2. **Tiered Inertia Kernels (`GestureKernels`):**
   - Dispatches `N=1` and `N=2` touch velocities along scalar fast-paths (avoiding SIMD setup latency on single-finger drags) while vectorizing large velocity arrays with `Vector512`, `Vector256`, or `Vector128`.
3. **Skia Allocation Elimination (`PlotView` & `SkiaScratchCache`):**
   - `SkiaScratchCache` pools `SKPaint` and `SKRoundRect` instances per thread via `[ThreadStatic]` storage.
   - `PlotView` reuses its `LinearFramebuffer` and `CpuGraphicsCanvas` across equal-sized frames (`SKAlphaType.Unpremul`) instead of reallocating 4 MB `GlyphAtlas` buffers per frame, disposing replaced `Figure` objects deterministically.
4. **Opt-In Mobile TFMs, Native Swapchains & Edge Host:**
   - Default builds target `net10.0` for portable CI; passing `-p:EnableMobilePlatformTargets=true` activates `net10.0;net10.0-android;net10.0-ios`, and `Properties/PublishProfiles/{linux-arm64,osx-arm64}.pubxml` configure size-optimized trimmed Native AOT edge binaries.
   - `MetalMobileSwapchain` (**experimental — not yet run on Apple hardware**) and `VulkanMobileSwapchain` carry native surface descriptors (`CAMetalLayer`, `ANativeWindow` / `VkSurfaceKHR`) and fall back deterministically to off-screen `SkiaSharp` buffers when headless.
   - `EdgeInferenceHost` isolates on-device model execution behind `IEdgeModelRunner` (`Span<float>` zero-allocation hot path) with memory-budget checks and thermal thread scaling.
