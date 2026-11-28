# Glacier.Mobile Architecture

`Glacier.Mobile` is designed as a headless, allocation-free UI and gesture pipeline whose platform surface is isolated behind `IMobileSwapchain` and `ICompositor`.

---

## Frame & Input Data Flow

```mermaid
flowchart LR
    OSThread["OS Input Thread"] -->|TryEnqueue TouchSnapshot| Ring["SPSC TouchRingBuffer (128B Padded Cursors)"]
    Ring -->|Batch Drain / Dispatch| Disp["TouchDispatcher + PointerCaptureTable"]
    Disp -->|Touch Bubbles| Gestures["Tap / Pan / Pinch Recognizers"]
    Gestures --> Tree["MobileView Tree (Column, ScrollView, TelemetryView, PlotView)"]
    Phys["GestureKernels (Vector512 / Scalar Fast-Path)"] --> Tree
    Tree -->|SkiaScratchCache| Comp["ICompositor (HeadlessCompositor / SkiaCompositor)"]
    Comp --> Swap["IMobileSwapchain (HeadlessSwapchain or Host Swapchain)"]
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
4. **Honest `net10.0` Packaging Boundary:**
   - The core assembly intentionally omits `net10.0-android` / `net10.0-ios` TFMs and GPU `GRContext` dependencies so the library stays pure, portable, and Native AOT clean; host shells inject platform surfaces via `IMobileSwapchain`.
