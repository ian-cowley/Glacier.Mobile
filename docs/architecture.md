# Glacier.Mobile Architecture

`Glacier.Mobile` (`v2.0.1`) is a Native AOT-compatible mobile UI, gesture physics, GPU swapchain HAL, and edge inference pipeline built on `Glacier.Graphics 2.0.0`, `Glacier.Plot 2.0.0`, `Glacier.Onnx 2.0.0`, `Glacier.Polaris`, `SkiaSharp 2.88.9`, and `HarfBuzzSharp 7.3.0.3`.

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
    OSThread["OS Input Thread"] -->|TryEnqueue 32B TouchSnapshot| Ring["SPSC TouchRingBuffer (128B Padded Cursors)"]
    Ring -->|Drain + TouchResampler| Disp["TouchDispatcher + GestureArena + PointerCaptureTable"]
    Disp -->|8dp Slop + Disambiguation| Gestures["Tap / Pan / Pinch / LongPress"]
    Gestures --> Tree["Dirty-Tracked MobileView Tree (FlexLayout, GridLayout, VirtualList, TextShaper)"]
    Phys["GestureKernels (Vector512 / AdvSimd Springs & Inertia)"] --> Tree
    Tree -->|SkiaScratchCache + IFramePacer| Comp["ICompositor (HeadlessCompositor / SkiaCompositor)"]
    Comp --> Swap["IMobileSwapchain (VulkanMobileSwapchain / MetalMobileSwapchain / HeadlessSwapchain)"]
    Edge["EdgeInferenceHost + GlacierOnnxEdgeRunner (Glacier.Onnx 2.0.0)"] --> Tree

    style Ring fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style Tree fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style Swap fill:#131419,stroke:#f59e0b,color:#e5e7eb
    style Edge fill:#1e2028,stroke:#22d3ee,color:#e5e7eb
```

---

## Key Internal Mechanisms

1. **False-Sharing-Free SPSC `TouchRingBuffer`, `TouchResampler` & `GestureArena`:**
   - 32-byte `TouchSnapshot` structs (`Pressure`, `ToolType`, `Flags`) cross an SPSC ring buffer whose producer `_head` and consumer `_tail` live in separate 128-byte `PaddedCursor` structs (`[FieldOffset(64)] public long Value`, `[FieldOffset(72)] public long CachedRemote`), avoiding cache-line bouncing and minimizing `Volatile.Read` traffic.
   - `TouchResampler` normalizes frame-boundary pointer timestamps, and `GestureArena` disambiguates competing `TapGestureRecognizer` (`NumberOfTapsRequired`), `PanGestureRecognizer` (`8dp` `TouchSlop`), `PinchGestureRecognizer`, and `LongPressGestureRecognizer` streams.
2. **Tiered SIMD Inertia & Spring Kernels (`GestureKernels`):**
   - Dispatches `N=1` and `N=2` touch velocities along scalar fast-paths (`4.939 ns/op`) while vectorizing batch velocities (`StepSpringBatch`, `ComputeRubberBandOffset`, `ApplyInertiaDamping`) with `Vector512`, `Vector256`, `Vector128`, or ARM64 `AdvSimd`.
3. **Dirty-Tracked Layout, Viewport Recycling & Skia Pooling:**
   - `MobileView` and `MobileApplication.Step` track visual/layout dirtiness and skip idle frames, driven by `IFramePacer` (`FixedStepFramePacer`, `AndroidChoreographerPacer`, `IosDisplayLinkPacer`) and `DisplayMetrics` (`SafeAreaInsets`, `ImeInsets`, `Orientation`, VRR min/max Hz).
   - `VirtualList` recycles viewport cells (`0 B/frame` steady-state across `100,000` rows, including `PolarisTableVirtualAdapter`).
   - `SkiaScratchCache` pools `SKPaint` and `SKRoundRect` via `[ThreadStatic]` storage; `PlotView` caches its `LinearFramebuffer` and `CpuGraphicsCanvas` (`Glacier.Graphics 2.0.0`, `SKAlphaType.Unpremul`); `TextShaper` shapes runs via `HarfBuzzSharp 7.3.0.3`; `SemanticsTree` emits TalkBack / VoiceOver trees.
4. **Real GPU Swapchains & `Glacier.Onnx` Edge Host:**
   - Default builds target `net10.0` for portable CI; `-p:EnableMobilePlatformTargets=true` enables `net10.0;net10.0-android;net10.0-ios`, and `Properties/PublishProfiles/{linux-arm64,osx-arm64}.pubxml` configure trimmed Native AOT edge binaries (`<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, `<EnableAotAnalyzer>true</EnableAotAnalyzer>`).
   - `VulkanMobileSwapchain` implements `[LibraryImport]` `VK_KHR_swapchain` + `GRContext.CreateVulkan` (throwing when `AllowHeadlessFallback == false` without GPU hardware); `MetalMobileSwapchain` enforces `PlatformNotSupportedException` on non-Apple hosts unless `AllowHeadlessFallback == true`.
   - `EdgeInferenceHost` and `GlacierOnnxEdgeRunner` integrate `Glacier.Onnx 2.0.0` (`GraphSession` + `ExecutionWorkspace`, `Float32`/`Float16`/`Int8`/`UInt8`), `InferBatch`, bounded `Channel<T>` `InferAsync`, `EdgeDeviceProfile.DetectCurrent`, and `IThermalMonitor` throttling.
