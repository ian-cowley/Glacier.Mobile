# Glacier.Mobile — v2.0.0 Upgrade Blueprint (2026)

**Status:** Phase 1 Architecture & Upgrade Specification  
**Target Package:** `Glacier.Mobile` (`v1.2.0` -> `v2.0.0`) · `.NET 10+` Native AOT  
**Scope:** Rendering & Swapchain HAL, Frame Pacing, Gesture/Spring Physics, Retained Layout & Core Widgets, Accessibility, IME Text Input, and On-Device Edge AI Integration

---

## 1. Executive Summary

`Glacier.Mobile` (`v1.2.0`) has a fast, zero-reflection foundation for headless input and software composition: a cache-line-isolated SPSC `TouchRingBuffer`, stack-only `TouchEvent` dispatch, `Vector512`/`Vector256`/`Vector128` inertia kernels (`GestureKernels`), thread-local Skia scratch pooling (`SkiaScratchCache`), and zero-copy `Glacier.Polaris` telemetry binding (`TelemetryView`). All **52** unit tests pass in **145 ms** (`Release`, `net10.0`), and headless composition renders a `393x852` frame in **0.137 ms** on Zen 5 (`7,295.5 FPS`).

An exhaustive source audit reveals four structural gaps between `v1.2.0` and 2026 production mobile SOTA:

1. **Swapchain Facades Without GPU Backing:** Both `VulkanMobileSwapchain` and `MetalMobileSwapchain` inspect native surface handles (`ANativeWindow`/`VkSurfaceKHR` and `CAMetalLayer`/`MTLDevice`) to set `IsHardwareBacked = true`, yet unconditionally route `AcquireNextFrame()`, `Present()`, and `Resize()` to `HeadlessSwapchain` (`SKBitmap` CPU rasterization). Neither class opens a Vulkan loader, acquires a `VkSwapchainKHR` or `CAMetalDrawable`, creates a Skia `GRContext`, or wires `AChoreographer` / `CADisplayLink` 120Hz frame pacing.
2. **Misleading Accelerator Detection & Delegate-Only Edge AI:** `EdgeDeviceProfile.DetectCurrent()` assigns `AppleMetal`, `Vulkan`, or `DirectMlNpu` based solely on `OperatingSystem.Is*()` without probing hardware or running GPU/NPU ops. `EdgeInferenceHost` executes only caller-supplied `Span<float>` delegates (`DelegateEdgeModelRunner`) with no bridge to `Glacier.Onnx` (`GraphSession`, `TfLiteParser`, `IGraphBackend`), no `Int8`/`Float16` tensor support, no OS thermal-throttling listener, and per-item lock contention in `InferBatch`.
3. **Minimal UI Surface & Missing Mobile Essentials:** The widget kit contains three leaf controls (`Label`, `Header`, `Button`) and two layout primitives (`StackLayout`, `ScrollView`). It lacks virtualized list recycling (`VirtualList`), rich text input and native IME (`TextInput`), safe-area/orientation inset handling (`WindowInsets` / `SafeAreaView`), gesture disambiguation (`GestureArena`), spring physics, and screen-reader semantics (`TalkBack` / `VoiceOver`).
4. **CPU-Bound Plot Uploads & Desktop Font Assumptions:** `PlotView` rasterizes every frame into a `Glacier.Graphics.LinearFramebuffer` on CPU and copies pixels into `SKImage.FromPixels`, while `Label` probes desktop Linux/macOS/Windows font paths without Android (`/system/fonts/Roboto-*`) or iOS CoreText resolution, HarfBuzz shaping, or multi-line wrapping.

The upgrade targets a two-tier architecture: a **headless-first portable `net10.0` core** (verifiable on Windows/Linux CI with Vulkan WSI + `Glacier.Onnx` + SkiaSharp) paired with **strictly `[LibraryImport]`-driven `net10.0-android` and `net10.0-ios` platform hosts** that ship zero fake GPU fallbacks and clearly gate Apple/Android physical-device verification.

---

## 2. Deep Current-State Audit

### 2.1 Build, Packaging & Baseline Verification

| Artifact | Verified Findings | Source Reference |
| :--- | :--- | :--- |
| Solution & Baseline Tests | 1 library, 1 test project, 1 benchmark project, 1 sample app; **`52` passed, `0` failed, `0` skipped (`145 ms`, `net10.0`, `Release`)** | [`Glacier.Mobile.slnx`](../Glacier.Mobile.slnx#L1-L14) |
| Target Frameworks & AOT | Default `net10.0`; opt-in `-p:EnableMobilePlatformTargets=true` enables `net10.0;net10.0-android;net10.0-ios` (iOS `15.0`, Android API `24.0`). `<IsAotCompatible>true</IsAotCompatible>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<LangVersion>preview</LangVersion>` | [`Glacier.Mobile.csproj`](../src/Glacier.Mobile/Glacier.Mobile.csproj#L1-L37) |
| GC & Packages | `<ServerGarbageCollection>true</ServerGarbageCollection>` set inside library `.csproj`; `SkiaSharp` pinned to `2.88.9` (`2.x` Ganesh era, prior to `3.x`); local `ProjectReference`s to `Glacier.Polaris` and `Glacier.Plot` | [`Directory.Packages.props`](../Directory.Packages.props#L12-L23), [`Glacier.Mobile.csproj`](../src/Glacier.Mobile/Glacier.Mobile.csproj#L15-L52) |
| Native AOT Publish Profiles | `linux-arm64.pubxml` and `osx-arm64.pubxml` enable `PublishAot`, `PublishTrimmed`, `OptimizationPreference=Size`, `InvariantGlobalization`, `SelfContained` | [`linux-arm64.pubxml`](../src/Glacier.Mobile/Properties/PublishProfiles/linux-arm64.pubxml#L1-L12), [`osx-arm64.pubxml`](../src/Glacier.Mobile/Properties/PublishProfiles/osx-arm64.pubxml#L1-L12) |
| CI Workflow | `.github/workflows/publish-nuget.yml` tests only `ubuntu-latest` and `windows-latest` on default `net10.0`; mobile TFMs (`EnableMobilePlatformTargets=true`) and AOT publish profiles are not exercised in CI | [`publish-nuget.yml`](../.github/workflows/publish-nuget.yml#L19-L48) |

### 2.2 Rendering & Swapchain HAL (`src/Glacier.Mobile/Rendering/`)

| Component | Current Implementation & Exact Behavior | Gaps & Technical Debt | Source Reference |
| :--- | :--- | :--- | :--- |
| `IMobileSwapchain` & `IHardwareFrame` | Exposes `Resize`, `AcquireNextFrame`, `Present`, `Width`, `Height`, `DensityScale`, `Format` (`Rgba8888`, `Bgra8888`, `Rgb565`). `IHardwareFrame` exposes `SKCanvas Canvas` directly | Ties every backend to SkiaSharp's `SKCanvas`, with no damage-rect tracking, no GPU fence/semaphore handle, and no VSync timestamp | [`IMobileSwapchain.cs`](../src/Glacier.Mobile/Rendering/IMobileSwapchain.cs#L9-L39) |
| `HeadlessSwapchain` | Allocates `SKBitmap[]` (`bufferCount=2` default) and `SKCanvas[]`; `Present` calls `hf.Canvas.Flush()` | Solid deterministic software test target; no dirty-rect skipping | [`HeadlessSwapchain.cs`](../src/Glacier.Mobile/Rendering/HeadlessSwapchain.cs#L10-L108) |
| `HeadlessCompositor` & `SkiaCompositor` | `BeginFrame` clears full surface to `SKColors.Transparent`; `RenderTree` unconditionally runs `Measure` -> `Arrange` -> `Render` across entire tree; `EndFrame` presents/flushes | Zero layout-dirty or paint-dirty invalidation; renders stationary screens at full 120Hz CPU/GPU cost | [`HeadlessCompositor.cs`](../src/Glacier.Mobile/Rendering/HeadlessCompositor.cs#L33-L56), [`SkiaCompositor.cs`](../src/Glacier.Mobile/Rendering/SkiaCompositor.cs#L35-L70) |
| `VulkanMobileSwapchain` | Accepts `VulkanSurfaceDescriptor` (`NativeWindowHandle`, `VkInstanceHandle`, `VkSurfaceHandle`, `PresentMode`). Sets `IsHardwareBacked` when all 3 handles are non-zero, **but delegates `AcquireNextFrame`, `Present`, `Resize`, and `GetCurrentFrontBitmap` exclusively to `HeadlessSwapchain _softwareFallback`** | No `libvulkan.so`/`vulkan-1.dll` P/Invoke, no `VkDevice`/`VkQueue`/`VkSwapchainKHR`, no `GRContext.CreateVulkan`, no `VK_ERROR_OUT_OF_DATE_KHR` recreation, no `preTransform` orientation handling | [`VulkanMobileSwapchain.cs`](../src/Glacier.Mobile/Rendering/VulkanMobileSwapchain.cs#L26-L120) |
| `MetalMobileSwapchain` | Accepts `MetalSurfaceDescriptor` (`CaMetalLayerHandle`, `MetalDeviceHandle`, `ContentsScale`, `PixelFormat`). Sets `IsHardwareBacked` on iOS/macOS when pointers are non-zero, **but delegates all frame operations exclusively to `HeadlessSwapchain _softwareFallback`** | No Objective-C / Metal `nextDrawable`, no `MTLCommandQueue` / `presentDrawable`, no `GRContext.CreateMetal`, no `CADisplayLink` / `CAMetalDisplayLink` integration | [`MetalMobileSwapchain.cs`](../src/Glacier.Mobile/Rendering/MetalMobileSwapchain.cs#L25-L123) |
| `DisplayMetrics` | Immutable `record` defaulting to `393x852 @3x`, `120Hz` (`FrameIntervalSeconds = 1/120f`) | Missing safe-area insets (notch, Dynamic Island, navigation bar, IME keyboard height), orientation, foldable hinge bounds, and dynamic refresh rate (ProMotion VRR 10–120Hz) | [`DisplayMetrics.cs`](../src/Glacier.Mobile/Rendering/DisplayMetrics.cs#L6-L19) |

### 2.3 Application Loop, Input & Physics (`Core/`, `Input/`)

- **`MobileApplication` ([`MobileApplication.cs`](../src/Glacier.Mobile/Core/MobileApplication.cs#L13-L210)):**
  - `TouchQueue` (`TouchRingBuffer(1024)`) drains up to `stackalloc TouchSnapshot[64]` per loop in `ProcessQueuedTouches()` (`L72-L85`).
  - `DispatchTouch` (`L91-L118`) captures the hit view on `TouchPhase.Began` in `PointerCaptureTable`, dispatches `Moved`/`Ended` to the captured view, and releases on `Ended`/`Cancelled`.
  - **Bug / Design Limit:** `Step(float dt)` (`L123-L132`) unconditionally calls `RenderFrame()`, burning battery on idle screens. `DisposeVisualTree` (`L178-L209`) hardcodes `is` checks for `StackLayout`, `ScrollView`, `MobilePage`, and `NavigationStack`—any new container type added without updating this method leaks native resources.
- **`TouchRingBuffer` ([`TouchRingBuffer.cs`](../src/Glacier.Mobile/Input/TouchRingBuffer.cs#L12-L125)):**
  - Well-engineered lock-free SPSC queue using 128-byte `PaddedCursor` structs (`[FieldOffset(64)] Value`, `[FieldOffset(72)] CachedRemote`) and two-segment `Span.CopyTo` wrap-around `Drain`.
  - Missing high-frequency `Moved` sample coalescing/resampling for 240Hz/480Hz touch digitizers synced to 120Hz VSync (`CADisplayLink` / `AChoreographer`).
- **`TouchEvent` & `TouchSnapshot` ([`TouchEvent.cs`](../src/Glacier.Mobile/Input/TouchEvent.cs#L11-L45), [`TouchSnapshot.cs`](../src/Glacier.Mobile/Input/TouchSnapshot.cs#L11-L57)):**
  - Clean 24-byte naturally aligned structs (`Timestamp`, `X`, `Y`, `PointerId`, `Phase`). Missing pointer `ToolType` (Finger/Stylus/Mouse), `Pressure`, `TiltX/Y`, and semantic button/key modifiers.
- **Gesture Recognizers (`PanGestureRecognizer.cs`, `PinchGestureRecognizer.cs`, `TapGestureRecognizer.cs`, `TouchDispatcher.cs`):**
  - `PanGestureRecognizer` ([`PanGestureRecognizer.cs`](../src/Glacier.Mobile/Input/PanGestureRecognizer.cs#L26-L95)) transitions straight from `Possible` to `Began` on `TouchPhase.Began`, with **zero touch slop** (typically `8dp` on Android / `10pt` on iOS). Because `Button` does not mark `Began` consumed, a `ScrollView` parent enters `PanGestureRecognizer.Began` on every button tap, resetting `_scrollVelocityY = 0` and preventing clean multi-recognizer competition (`GestureArena`).
  - `TapGestureRecognizer` ([`TapGestureRecognizer.cs`](../src/Glacier.Mobile/Input/TapGestureRecognizer.cs#L16-L73)) defines `NumberOfTapsRequired` (`L16`) as a public property **that is never read anywhere** (multi-tap/double-tap and long-press are unimplemented).
  - `PinchGestureRecognizer` ([`PinchGestureRecognizer.cs`](../src/Glacier.Mobile/Input/PinchGestureRecognizer.cs#L90-L108)) properly promotes the surviving pointer when one finger lifts (`M4HardeningTests`), though it does not track rotation angle.
- **`GestureKernels` ([`GestureKernels.cs`](../src/Glacier.Mobile/Input/GestureKernels.cs#L11-L140)):**
  - Good scalar fast-paths for `N=1` (`6.756 ns`) and `N=2` (`5.172 ns`), `Vector128` for `N=4` (`8.503 ns`), and `Vector512`/`Vector256`/`Vector128` batching (`0.293 us` for 10,000 items on AVX-512).
  - Lacks analytical damped-spring solvers, 1D/2D rubber-band overscroll curves, One-Euro pointer smoothing, and ARM64 `AdvSimd` FMA paths.

### 2.4 UI Tree, Controls, Layouts & Interop (`UI/`, `Interop/`)

- **`MobileView` ([`MobileView.cs`](../src/Glacier.Mobile/UI/MobileView.cs#L12-L92)):** Stores layout bounds, `Margin`, `Padding`, `BackgroundColor`, `IsVisible`, `IsEnabled`, `Parent`, `GestureRecognizers`. Missing dirty flags (`IsMeasureDirty`, `IsRenderDirty`), opacity/transform/clip properties, safe-area awareness, focus state, and accessibility semantics.
- **`SkiaScratchCache` ([`SkiaScratchCache.cs`](../src/Glacier.Mobile/UI/SkiaScratchCache.cs#L9-L46)):** `[ThreadStatic]` cache of 2 `SKPaint`s and 1 `SKRoundRect`. Eliminates per-frame `SKPaint` allocations (`< 2048 B/frame` verified in `M4HardeningTests`), but native objects on transient worker threads are never disposed, and `SKPaint` lacks stroke/gradient/shader/shadow variants.
- **`Label` ([`Label.cs`](../src/Glacier.Mobile/UI/Controls/Label.cs#L17-L143)):**
  - Resolves `Regular`/`SemiBold`/`Bold` static `SKTypeface`s once via desktop font names (`Arial`, `DejaVu Sans`, `Liberation Sans`, `Noto Sans`, `Segoe UI`) and Linux/macOS desktop file paths (`L28-L72`). Fails to check Android (`/system/fonts/Roboto-Regular.ttf`) or iOS CoreText system fonts.
  - Draws single-line text at `Y + Padding.Top + FontSize` (`L140`) instead of proper baseline ascent (`-paint.FontMetrics.Ascent`), measures text repeatedly (`L102`, `L131`, `L136`), and has no text wrapping, max-lines, ellipsis truncation, or HarfBuzz shaping.
- **`Button` ([`Button.cs`](../src/Glacier.Mobile/UI/Controls/Button.cs#L10-L65)):** Basic rounded rect + centered label + `TapGestureRecognizer`; no pressed/disabled/focused visual state, no ripple/highlight animation, no icon/content slot.
- **`StackLayout`, `Column`, `Row` ([`StackLayout.cs`](../src/Glacier.Mobile/UI/Layouts/StackLayout.cs#L18-L145)):**
  - Bug on `L65`/`L70`: `totalH += child.ActualHeight + (i > 0 ? Spacing : 0f);` adds `Spacing` when `i > 0` even if child `0` had `IsVisible == false` or the current child is the first visible one after an invisible child.
  - No `Flex` weights, cross-axis alignment (`Start`/`Center`/`End`/`Stretch`), wrapping, or `Grid`.
- **`ScrollView` ([`ScrollView.cs`](../src/Glacier.Mobile/UI/Layouts/ScrollView.cs#L11-L148)):** Vertical-only pan + `MathF.Pow(Friction, dt * 120.0f)` exponential inertia (`L76`). Measures `Content` with `float.PositiveInfinity` (`L100`) and renders every child regardless of visibility—no item virtualization or recycling.
- **`NavigationStack` & `MobilePage` ([`NavigationStack.cs`](../src/Glacier.Mobile/UI/Navigation/NavigationStack.cs#L13-L79), [`MobilePage.cs`](../src/Glacier.Mobile/UI/Navigation/MobilePage.cs#L10-L73)):** Instant stack push/pop with zero animated transitions (slide/predictive-back gesture) and no safe-area padding.
- **`PlotView` & `TelemetryView` ([`PlotView.cs`](../src/Glacier.Mobile/Interop/PlotView.cs#L13-L168), [`TelemetryView.cs`](../src/Glacier.Mobile/Interop/TelemetryView.cs#L15-L77)):**
  - `PlotView` caches `LinearFramebuffer` + `CpuGraphicsCanvas` across same-size frames (`L120-L131`), avoiding the 4 MB `GlyphAtlas` reallocation per frame (`< 85 KB/frame` verified in [`M4HardeningTests.cs`](../tests/Glacier.Mobile.Tests/M4HardeningTests.cs#L37-L81)), and uses `SKAlphaType.Unpremul` (`L141`). Still, it re-renders the `Glacier.Plot.Figures.Figure` and copies raw RGBA bytes via `SKImage.FromPixels` every frame even when neither `Figure` data nor pan/zoom limits changed.
  - `TelemetryView.BindDataFrame` (`L40-L67`) zero-copy extracts `col.AsFloatMemory()` from `Glacier.Polaris.DataFrame`, but creates a `new Figure()` (`L56`) on every bind instead of mutating/updating an existing signal series buffer in place.

### 2.5 Edge AI Host (`src/Glacier.Mobile/Edge/EdgeInferenceHost.cs`)

- **`EdgeDeviceProfile.DetectCurrent()` ([`EdgeInferenceHost.cs`](../src/Glacier.Mobile/Edge/EdgeInferenceHost.cs#L47-L64)):** Infers `ActiveAccelerator` purely from `OperatingSystem.IsIOS()` / `IsAndroid()` / `IsWindows()` (`L50-L55`) without verifying driver presence or delegate execution.
- **`EdgeInferenceHost` (`L150-L313`):**
  - Thread-safe model registry (`ConcurrentDictionary<string, IEdgeModelRunner>`), `MemoryBudgetBytes` enforcement (`L190-L193`), warmup runs (`L195-L203` — note: allocates two `float[]` arrays on heap rather than `ArrayPool<float>`), and `0 B` steady-state single inference (`2.429 us` in `EdgeBenchmarks`).
  - **Gaps:** `InferBatch` (`L250-L271`) loops over `batchSize` calling `Infer(...)` individually, re-acquiring `_metricsLock` and repeating dictionary lookup `N` times (`38.399 us` for 16 items). `IEdgeModelRunner` supports only 1D `ReadOnlySpan<float>` -> `Span<float>` (no multi-input/output, no `Int8`/`UInt8`/`Float16` quantized spans, no `Glacier.Onnx` adapter, no async inference channel, and no live OS thermal callback).

### 2.6 Benchmarks & Tests (`benchmarks/`, `tests/`)

- **Benchmarks ([`Program.cs`](../benchmarks/Glacier.Mobile.Benchmarks/Program.cs#L27-L231), [`EdgeBenchmarks.cs`](../benchmarks/Glacier.Mobile.Benchmarks/EdgeBenchmarks.cs#L13-L90)):** `docs/benchmarks.md` honestly tags `MetalMobileSwapchain + SkiaCompositor` (`39.560 us`, `512 B` alloc) as `"mock runtime — measures managed dispatch overhead only, not GPU performance"`.
- **Tests (7 test files, 52 tests):** Strong unit coverage of ring buffer wrap-around, SIMD damping branches, `PlotView` unpremul alpha & LOH bounds, touch bubbling, and `UiChromeAndResourceAuditTests` (scanning `src/` and `samples/` for placeholders/mojibake). Missing: Native AOT publish smoke tests, `VirtualList` recycling tests, `TextInput`/IME tests, accessibility semantics tree tests, and `Glacier.Onnx` edge runner tests.

---

## 3. 2026 SOTA Analysis

### 3.1 Mobile GPU Rendering: Impeller, Skia Graphite, and Vello

The 2025–2026 mobile rendering landscape has converged on eliminating runtime shader compilation stutters and CPU-to-GPU staging copies:

1. **Flutter Impeller:** Default production renderer on iOS and Android (API 29+). Eliminates shader-compile jank by compiling all Pipeline State Objects (PSOs) Ahead-of-Time at build time and driving Metal (iOS) and Vulkan (Android) directly with explicit render-pass state caching [1][2].
2. **Skia Graphite:** Google's successor to Skia's legacy `Ganesh` (`GRContext`) backend. Separates draw-command recording from GPU submission, targets Metal/Vulkan/Dawn(WebGPU), and batches uniform/pipeline state to cut driver overhead [3]. Meanwhile, **.NET's `SkiaSharp` 3.x** (`3.116+`) modernized upstream Skia bindings (`SKSamplingOptions`, `GRVkBackendContext`, `GRMtlBackendContext`), exposing `GRContext.CreateVulkan` and `GRContext.CreateMetal` directly for custom swapchains [4][5].
3. **Linebender Vello (Sparse-Strip / Compute 2D):** Uses GPU compute shaders (or SIMD `Vello CPU` / `Vello Hybrid` sparse strips) for analytical 2D flattening, tiling, and anti-aliased rasterization [6][7]. Notably, `Glacier.Graphics` already ships a Vello-inspired 16x16 `TileComputeRasterizer` on CPU; on mobile GPUs without full compute support or mature `SkiaSharp` Graphite bindings yet in `.NET`, **SkiaSharp 3.x `GRContext` (Vulkan / Metal) paired with AOT-warmed pipelines and retained dirty-rect/layer caching** gives `Glacier.Mobile` immediate, production-grade hardware acceleration without blocking on external C++ build toolchains.

### 3.2 Native WSI, 120Hz Frame Pacing & .NET 10 Mobile Native AOT

- **Android (`net10.0-android`):** Google Play and Android 15/16 (API 35/36) enforce **edge-to-edge layouts (`WindowInsets`)** by default and **16 KB ELF memory page alignment** for native libraries [8][9]. High-refresh-rate (`120Hz` / VRR) rendering requires binding `ANativeWindow` to `VK_KHR_swapchain` (`VkPresentModeKHR.Fifo` or `Mailbox`), handling `surfaceTransform` pre-rotation, and driving frame ticks via **`AChoreographer`** (`AChoreographer_postFrameCallback64` with presentation deadline timestamps) or **`GameActivity`** + AGDK `GameTextInput` for zero-JNI-churn lifecycle and IME integration [10][11].
- **iOS (`net10.0-ios`):** Apple ProMotion (`120Hz` VRR, 10–120Hz) requires `CADisableMinimumFrameDurationOnPhone = true` in `Info.plist`, **`CADisplayLink` / `CAMetalDisplayLink`** (`preferredFrameRateRange`), and **`CAMetalLayer`** (`Metal 3.2`, `presentsWithTransaction = false`, `framebufferOnly = true` unless readback is needed) [12].
- **.NET 10 Native AOT Mobile Reality:** Released Nov 2025 (LTS), `.NET 10` integrates Android API 36 bindings (`SafeAreaEdges`), trimmable Android type maps, source-generated interop (`[LibraryImport]`), and experimental CoreCLR/NativeAOT support on `net10.0-android` alongside mandatory AOT on `net10.0-ios` [13][14]. Keeping `Glacier.Mobile` 100% reflection-free (`IsAotCompatible=true`, `[LibraryImport]` instead of `DllImport`) makes it natively ready for both Mono-AOT and CoreCLR-NativeAOT mobile builds.

### 3.3 Edge AI: LiteRT, QNN/CoreML/ANE, KleidiAI & `Glacier.Onnx`

- **Runtime Consolidation:** TensorFlow Lite evolved into **LiteRT** (`CompiledModel` API, direct GPU/WebGPU and vendor NPU paths like Qualcomm **QNN** replacing legacy **NNAPI** delegation), while PyTorch mobile converged on **ExecuTorch** [15][16].
- **Apple & ARM64 CPU/NPU Execution:** On iOS, **CoreML** delegates to the **Apple Neural Engine (ANE)** and Metal GPU; on ARM64 CPUs, **XNNPACK** and **Arm KleidiAI** (`SDOT`, `I8MM`, `SME2` micro-kernels) deliver multi-fold speedups for INT8/FP16 quantized inference [17][18].
- **Glacier Ecosystem Advantage:** Instead of taking heavy unmanaged C++ SDK dependencies (`onnxruntime.aar`, `litert.aar`), `Glacier.Mobile` sits directly beside **`Glacier.Onnx`**, which already parses `.onnx`, `.tflite` (FlatBuffers), `.safetensors`, and Keras `.h5`, runs constant folding + liveness buffer planning (`BufferPlanner`), executes INT8/FP16/FP32 SIMD ops, and exposes `IGraphBackend` for GPU/NPU offload. Wiring `EdgeInferenceHost` to `Glacier.Onnx` (`GraphSession`) + ARM64 `AdvSimd`/DotProd kernels + optional `[LibraryImport]` CoreML/QNN/Vulkan delegates gives `Glacier.Mobile` real on-device ML with full Native AOT compatibility.

### 3.4 Mobile UI Primitives: Virtualization, IME, Springs, Accessibility

- **Virtualized Recycling (`RecyclerView` / `UICollectionView` / `LazyColumn`):** Fixed-pool view/slot recycling with item height estimation and `ScrollView` viewport prefetching keeps 100k+ item feeds at `0 B/frame` steady-state heap allocation and `< 1 ms` layout at 120Hz [19].
- **Rich Text Input & IME:** Cross-platform mobile text editors pair **HarfBuzzSharp** OpenType shaping + BiDi/grapheme cluster indexing with native platform IME bridges (`GameTextInput` / Android `InputConnection` and iOS `UIKeyInput` / `UITextInput`) so autocorrect, CJK composition, selection handles, and keyboard avoidance (`WindowInsets.ime()`) behave natively [20][11].
- **Interruptible Spring Physics:** Replacing fixed-duration easing with closed-form damped harmonic oscillators (`stiffness`, `dampingRatio`, `mass`) preserves instantaneous touch velocity on mid-gesture interruption [19].
- **Accessibility:** Custom GPU-drawn view trees must project a virtual semantics tree to **Android `AccessibilityNodeProvider`** (TalkBack) and **iOS `UIAccessibilityElement` / `UIAccessibilityContainer`** (VoiceOver), including live cursor/bounding-box updates for text inputs [21][22].

---

## 4. Target Architecture

### 4.1 End-to-End Frame, Input, Layout, Render & Edge AI Pipeline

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
flowchart TB
    subgraph PlatformHost["Platform Host Layer (net10.0-android / net10.0-ios / CI Headless)"]
        VSync["VSync Pacer (AChoreographer / CAMetalDisplayLink / FixedStep)"]
        NativeInput["OS Input + IME + WindowInsets + Thermal Status"]
        A11yBridge["Accessibility Bridge (AccessibilityNodeProvider / UIAccessibilityContainer)"]
    end

    subgraph InputPipe["Zero-Alloc Input & Physics (Glacier.Mobile.Input)"]
        Ring["SPSC TouchRingBuffer (128B Padded + VSync Resampler)"]
        Arena["GestureArena (Touch Slop + Pan / Pinch / Tap / LongPress)"]
        Kernels["GestureKernels (NEON AdvSimd / AVX-512 Springs & Rubber-Band)"]
    end

    subgraph UiEngine["Retained UI, Shaping & Virtualization (Glacier.Mobile.UI)"]
        Tree["Dirty-Tracked MobileView Tree + SafeArea + Flex/Grid"]
        Virt["VirtualList (Viewport Recycling Pool)"]
        Text["HarfBuzzSharp Shaper + TextInput + IME Bridge"]
        Widgets["Core Kit (Switch, Slider, CheckBox, TextInput, Sheet, Tabs)"]
        Semantics["SemanticsTree Snapshot"]
    end

    subgraph RenderHAL["GPU-First Rendering HAL (Glacier.Mobile.Rendering)"]
        Comp["SkiaGpuCompositor (Damage Rects + Picture/Layer Cache)"]
        Vk["VulkanMobileSwapchain (VkDevice + VK_KHR_swapchain + GRContext)"]
        Mtl["MetalMobileSwapchain (CAMetalLayer + MTLCommandQueue + GRContext)"]
        Head["HeadlessSwapchain (CI / Server PNG Fallback)"]
    end

    subgraph EdgeAI["On-Device Edge AI (Glacier.Mobile.Edge)"]
        Host["EdgeInferenceHost (Async Worker + Thermal Governor)"]
        OnnxAdapter["GlacierOnnxModelRunner (GraphSession + TfLite/ONNX + INT8/FP16)"]
        Accel["IGraphBackend (ARM64 NEON / CoreML / Vulkan Compute / QNN)"]
    end

    VSync -->|"Frame Deadline + dt"| Comp
    NativeInput -->|"24-40B TouchSnapshot"| Ring --> Arena --> Tree
    NativeInput -->|"WindowInsets / IME"| Tree
    Kernels --> Tree
    Tree --> Virt & Text & Widgets
    Tree --> Semantics --> A11yBridge
    Tree -->|"Dirty Subtrees + PlotView Texture"| Comp
    Comp --> Vk & Mtl & Head
    NativeInput -->|"Thermal State"| Host
    Host --> OnnxAdapter --> Accel
    Host -->|"Zero-Copy Results"| Tree

    style PlatformHost fill:#131419,stroke:#f59e0b,color:#e5e7eb
    style InputPipe fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style UiEngine fill:#181a20,stroke:#06b6d4,color:#e5e7eb
    style RenderHAL fill:#131419,stroke:#f59e0b,color:#e5e7eb
    style EdgeAI fill:#1e2028,stroke:#22d3ee,color:#e5e7eb
```

### 4.2 Swapchain & Hardware Acceleration State Machine

Every swapchain must declare its true execution path (`GpuHardware` vs `HeadlessSoftware`) at initialization without silent deception:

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
stateDiagram-v2
    [*] --> Init : Swapchain Ctor(surfaceDescriptor)
    Init --> HardwareVulkan : Surface != Zero AND libvulkan + VK_KHR_swapchain ok
    Init --> HardwareMetal : Surface != Zero AND iOS/macOS + MTLDevice ok
    Init --> ExplicitHeadless : Surface == Zero AND allowHeadlessFallback == true
    Init --> ThrowPlatformError : Surface != Zero BUT GPU init fails (NO silent fake fallback)

    HardwareVulkan --> AcquireVk : vkAcquireNextImageKHR
    AcquireVk --> RecreateVk : VK_ERROR_OUT_OF_DATE_KHR / Resize
    RecreateVk --> AcquireVk
    AcquireVk --> RenderGrContext : GRVkImageInfo -> SKSurface
    RenderGrContext --> PresentVk : vkQueuePresentKHR

    HardwareMetal --> AcquireMtl : CAMetalLayer.nextDrawable()
    AcquireMtl --> RenderGrContextMtl : GRMtlTextureInfo -> SKSurface
    RenderGrContextMtl --> PresentMtl : MTLCommandBuffer.presentDrawable + commit

    ExplicitHeadless --> SoftwareAcquire : HeadlessSwapchain SKBitmap
    SoftwareAcquire --> SoftwarePresent : Flush
```

---

## 5. Prioritized Workstreams (P0 / P1 / P2)

### 5.1 P0 — Foundation, Real GPU Swapchains, Edge AI Integration & Invalidation

#### P0.1 Real GPU-Backed `VulkanMobileSwapchain` & `MetalMobileSwapchain` (No Fake Fallbacks)
- **Files:**
  - `src/Glacier.Mobile/Rendering/IMobileSwapchain.cs`
  - `src/Glacier.Mobile/Rendering/VulkanMobileSwapchain.cs`
  - `src/Glacier.Mobile/Rendering/MetalMobileSwapchain.cs`
  - `src/Glacier.Mobile/Rendering/Vulkan/VulkanWsiInterop.cs` *(new)*
  - `src/Glacier.Mobile/Rendering/Metal/MetalLayerInterop.cs` *(new)*
  - `Directory.Packages.props` (upgrade `SkiaSharp` `2.88.9` -> `3.119.0`+)
- **Public API & Runtime Spec:**
  - Add `SwapchainBackendKind { HeadlessSoftware, VulkanGpu, MetalGpu }` and `bool AllowHeadlessFallback` on `VulkanSurfaceDescriptor` / `MetalSurfaceDescriptor`. If a caller passes non-zero native surface pointers and GPU creation fails, **throw `InvalidOperationException` / `PlatformNotSupportedException`** instead of silently rendering on CPU.
  - **`VulkanMobileSwapchain`:** Use `[LibraryImport("vulkan-1" / "libvulkan.so.1")]` + `vkGetInstanceProcAddr` / `vkGetDeviceProcAddr` function pointers (`delegate* unmanaged[Cdecl]<...>`) to create `VkDevice`, graphics/present queues, `VkSwapchainKHR`, `VkImage` views, `VkSemaphore` ring (acquire + render-finished per frame-in-flight), and `GRContext.CreateVulkan(GRVkBackendContext)`. Wrap each acquired swapchain `VkImage` into `SKSurface.Create(grContext, backendRenderTarget, ...)` per frame. Handle `VK_ERROR_OUT_OF_DATE_KHR` / `VK_SUBOPTIMAL_KHR` and Android `VkSurfaceTransformFlagBitsKHR` pre-rotation automatically.
  - **`MetalMobileSwapchain`:** Guard with `[SupportedOSPlatform("ios")]` / `[SupportedOSPlatform("macos")]` and `[LibraryImport("/System/Library/Frameworks/Metal.framework/Metal")]` + `libobjc.dylib` selectors (`nextDrawable`, `texture`, `newCommandQueue`, `commandBuffer`, `presentDrawable:`, `commit`). Bind `GRContext.CreateMetal(GRMtlBackendContext)` and wrap `id<CAMetalDrawable>.texture` in `GRMtlTextureInfo` -> `SKSurface` with zero CPU readback.
- **Native AOT & Zero-Alloc:** Zero `DllImport`, zero reflection; all frame-loop Vulkan/Metal handles pre-allocated on swapchain construction or resize.

#### P0.2 Native 120Hz Frame Pacing, Safe Area & Orientation (`DisplayMetrics` + Platform Hosts)
- **Files:**
  - `src/Glacier.Mobile/Rendering/DisplayMetrics.cs`
  - `src/Glacier.Mobile/Rendering/IFramePacer.cs` *(new)*
  - `src/Glacier.Mobile/Platforms/Android/AndroidChoreographerPacer.cs` *(new, `#if ANDROID`)*
  - `src/Glacier.Mobile/Platforms/iOS/IosDisplayLinkPacer.cs` *(new, `#if IOS`)*
  - `src/Glacier.Mobile/Core/MobileApplication.cs`
- **Public API:**
  - Extend `DisplayMetrics` with `Thickness SafeAreaInsets`, `Thickness ImeInsets`, `DisplayOrientation Orientation`, `float MinRefreshRateHz`, `float MaxRefreshRateHz`.
  - Add `MobileApplication.UpdateDisplayMetrics(DisplayMetrics updated)` and dirty-tree invalidation (`InvalidateMeasure()`, `InvalidateRender()` on `MobileView`) so `Step(dt)` skips `RenderTree`/`Present` when the visual tree, animations, and scroll physics are idle (critical for mobile battery).
  - Fix `MobileApplication.DisposeVisualTree` to traverse a virtual `internal virtual IEnumerable<MobileView> GetVisualChildren()` (or indexed `VisualChildCount` / `GetVisualChild(int)` to stay **zero-allocation**) so every new container disposes cleanly.
  - Add `AndroidChoreographerPacer` (`[LibraryImport("libandroid.so")]` `AChoreographer_getInstance` + `AChoreographer_postFrameCallback64`) and `IosDisplayLinkPacer` (`CADisplayLink` / `CAMetalDisplayLink` with `CAFrameRateRange`).

#### P0.3 Real `EdgeInferenceHost` + `Glacier.Onnx` Integration & Honest Capability Probing
- **Files:**
  - `src/Glacier.Mobile/Glacier.Mobile.csproj` (add conditional/local `ProjectReference` & `PackageReference` to `Glacier.Onnx`)
  - `src/Glacier.Mobile/Edge/EdgeInferenceHost.cs`
  - `src/Glacier.Mobile/Edge/GlacierOnnxEdgeRunner.cs` *(new)*
  - `src/Glacier.Mobile/Edge/EdgeTensorContract.cs` *(new)*
- **Public API & Runtime Spec:**
  - **Honest Probing:** Replace OS-guessing in `EdgeDeviceProfile.DetectCurrent()` with real capability checks: probe `CpuSimd` (`AdvSimd.IsSupported`, `AdvSimd.Arm64.Dp.IsSupported` for INT8 dot-product, `Avx512F.IsSupported`), probe Vulkan loader (`libvulkan.so.1`/`vulkan-1.dll`) for `Vulkan`, probe `Metal.framework` (`MTLCreateSystemDefaultDevice()`) for `AppleMetal`, and report `ActiveAccelerator` accurately based on the active runner's backend (`IEdgeModelRunner.ActiveBackend`), never claiming NPU/GPU execution when running CPU SIMD.
  - **Multi-DType & `Glacier.Onnx` Runner:** Introduce `GlacierOnnxEdgeRunner : IEdgeModelRunner` wrapping `Glacier.Onnx.Runtime.GraphSession` (`Load(modelPath, backend)` supporting `.onnx` and `.tflite` FlatBuffers + `RuntimeTensor`). Support `ReadOnlySpan<sbyte>` / `ReadOnlySpan<Half>` quantized/FP16 zero-copy execution alongside `ReadOnlySpan<float>`, plus named multi-tensor inputs.
  - **Batch & Async Execution:** Fix `EdgeInferenceHost.InferBatch` to perform **one** dictionary lookup and **one** `_metricsLock` update per batch rather than per item, and use `ArrayPool<float>.Shared` during warmup. Add `InferAsync` backed by a bounded single-reader `Channel<T>` worker so `MobileApplication` UI threads stay lock-free at `120Hz`.
  - **Thermal Governance:** Add `IThermalMonitor` (`ProcessInfo.ThermalState` on iOS/macOS, `PowerManager.CurrentThermalStatus` on Android) that auto-steps `EdgePowerProfile` (`HighPerformance` -> `Balanced` -> `LowPower`) under `Serious`/`Critical` thermal pressure.

#### P0.4 Gesture Disambiguation (`GestureArena`), Touch Slop & Input Resampling
- **Files:**
  - `src/Glacier.Mobile/Input/TouchSnapshot.cs`
  - `src/Glacier.Mobile/Input/TouchEvent.cs`
  - `src/Glacier.Mobile/Input/TouchRingBuffer.cs`
  - `src/Glacier.Mobile/Input/GestureArena.cs` *(new)*
  - `src/Glacier.Mobile/Input/PanGestureRecognizer.cs`
  - `src/Glacier.Mobile/Input/TapGestureRecognizer.cs`
  - `src/Glacier.Mobile/Input/LongPressGestureRecognizer.cs` *(new)*
  - `src/Glacier.Mobile/Input/GestureKernels.cs`
- **Specs:**
  - Expand `TouchEvent` / `TouchSnapshot` to 32-byte natural alignment adding `TouchToolType` (Finger/Stylus/Mouse), `float Pressure` (0–1), and `byte Flags` without heap allocations.
  - Add `TouchSlopDp` (default `8.0f`) to `PanGestureRecognizer` so `Button` taps inside `ScrollView` never accidentally trigger pan `Began`, and implement `GestureArena` so winning recognizers explicitly cancel competing recognizers (`Cancel` propagation to captured children).
  - Complete `TapGestureRecognizer.NumberOfTapsRequired` (single & double tap) and add `LongPressGestureRecognizer` (configurable `MinimumPressDurationMs = 500`).
  - Add `TouchResampler.ResampleToFrameTime(...)` (linear interpolation / short-horizon prediction for 120Hz–240Hz digitizers) and SIMD **analytical damped spring kernel** (`GestureKernels.StepSpringBatch`) + **rubber-band overscroll** (`GestureKernels.ComputeRubberBandOffset`) using `AdvSimd.Arm64.FusedMultiplyAdd` / `Vector512` / `Vector256`.

---

### 5.2 P1 — Production Layout, Core Widget Kit, Text Shaping/IME, Virtualization & Accessibility

#### P1.1 Flex/Grid Layout Engine, SafeArea & Animation Springs
- **Files:**
  - `src/Glacier.Mobile/UI/MobileView.cs` (add `VisualChildCount`/`GetVisualChild`, `Opacity`, `TranslationX/Y`, `ScaleX/Y`, `Rotation`, `ClipToBounds`, `InvalidateMeasure`, `InvalidateRender`, `SafeAreaEdges`)
  - `src/Glacier.Mobile/UI/Layouts/StackLayout.cs` (fix `Spacing` bug when leading children have `IsVisible == false`; add `CrossAxisAlignment`)
  - `src/Glacier.Mobile/UI/Layouts/FlexLayout.cs` *(new — flex grow/shrink/wrap/justify/align)*
  - `src/Glacier.Mobile/UI/Layouts/GridLayout.cs` *(new — fixed/auto/star rows & columns)*
  - `src/Glacier.Mobile/UI/Layouts/SafeAreaView.cs` *(new — consumes `DisplayMetrics.SafeAreaInsets` + `ImeInsets`)*
  - `src/Glacier.Mobile/UI/Animation/SpringAnimation.cs` *(new — interruptible velocity-preserving spring driver)*
- **Zero-Alloc:** Layout solvers operate over `Span<LayoutItem>` via `stackalloc` for `<= 32` children and `ArrayPool<LayoutItem>.Shared` above 32; spring ticks vectorize active animations in a contiguous `float[]` SoA pool via `GestureKernels.StepSpringBatch`.

#### P1.2 Virtualized List Recycling (`VirtualList<T>`)
- **Files:**
  - `src/Glacier.Mobile/UI/Layouts/VirtualList.cs` *(new)*
  - `src/Glacier.Mobile/UI/Layouts/ScrollView.cs` (add horizontal axis, overscroll bounce physics, `SmoothScrollTo`, scrollbar indicator)
- **Specs:**
  - Item-template recycling pool (`Stack<MobileView>` per view type) measuring/arranging only `[firstVisible - overscan .. lastVisible + overscan]` items.
  - Supports variable or fixed item heights (`Func<int, float>? EstimatedItemHeight`), prefix-sum Fenwick/block offset index (`O(log N)` scroll-offset lookup for 100k+ items), and `0 B/frame` steady-state scrolling allocations.

#### P1.3 HarfBuzz Text Shaping, Multi-Line `Label`, Rich `TextInput` & Native IME Bridge
- **Files:**
  - `Directory.Packages.props` & `src/Glacier.Mobile/Glacier.Mobile.csproj` (add `HarfBuzzSharp`)
  - `src/Glacier.Mobile/UI/Text/TextShaper.cs` *(new — HarfBuzzSharp glyph shaping + LRU line-layout cache)*
  - `src/Glacier.Mobile/UI/Controls/Label.cs` (add Android `/system/fonts/Roboto-*` & iOS font resolution, proper `FontMetrics.Ascent` baseline alignment, `MaxLines`, `LineBreakMode`, multi-line wrap)
  - `src/Glacier.Mobile/UI/Controls/TextInput.cs` *(new — single/multi-line editable field, cursor blink, grapheme selection, undo/redo, clipboard)*
  - `src/Glacier.Mobile/Input/ITextInputBridge.cs` *(new — IME composition `SetComposingText`, cursor rects, show/hide keyboard)*
  - `src/Glacier.Mobile/Platforms/Android/AndroidImeBridge.cs` & `Platforms/iOS/IosTextInputBridge.cs` *(new)*

#### P1.4 Core Interactive Mobile Widget Kit & Animated Navigation
- **Files:**
  - `src/Glacier.Mobile/UI/Controls/Switch.cs`, `CheckBox.cs`, `Slider.cs`, `ProgressBar.cs`, `ImageView.cs`, `Card.cs`, `Icon.cs` *(new)*
  - `src/Glacier.Mobile/UI/Navigation/NavigationStack.cs` (spring-driven push/pop slide transitions + Android predictive-back swipe gesture)
  - `src/Glacier.Mobile/UI/Navigation/TabBar.cs`, `BottomSheet.cs`, `ModalDialog.cs` *(new)*
  - `src/Glacier.Mobile/UI/SkiaScratchCache.cs` (add stroke/shader/shadow cache and `ReleaseThreadCaches()` cleanup hook)

#### P1.5 Accessibility Semantics Tree (TalkBack & VoiceOver)
- **Files:**
  - `src/Glacier.Mobile/Accessibility/SemanticsNode.cs` *(new — `Role`, `Label`, `Value`, `Hint`, `Flags`, `ScreenBounds`, `Actions`)*
  - `src/Glacier.Mobile/Accessibility/ISemanticsBridge.cs` *(new)*
  - `src/Glacier.Mobile/Platforms/Android/AndroidAccessibilityBridge.cs` *(new — `AccessibilityNodeProvider` virtual node projection)*
  - `src/Glacier.Mobile/Platforms/iOS/IosAccessibilityBridge.cs` *(new — `UIAccessibilityContainer` element projection)*

---

### 5.3 P2 — Ecosystem Polish, GPU Plot Path, On-Device NPU Delegates & Hardware CI

1. **Zero-Copy GPU `PlotView` & In-Place `TelemetryView` Streaming (`Glacier.Mobile.Interop`):**
   - Cache `PlotView` framebuffer renders by `(Figure.Version, AxisLimits, Width, Height)` so static charts skip re-rasterization and pixel upload completely; expose an optional `IGpuPlotCanvas` path (`Glacier.Plot` -> `SKCanvas` via `GRContext`) to eliminate CPU-to-GPU upload on live 120Hz oscilloscope/streaming charts.
   - Update `TelemetryView.BindDataFrame` to update an existing `SignalPlot` buffer in place instead of allocating a `new Figure()` per bind.
2. **Hardware NPU Delegates for `EdgeInferenceHost`:**
   - Implement `CoreMlGraphBackend : IGraphBackend` (macOS/iOS Apple Neural Engine via `[LibraryImport]` CoreML/BNNS) and `VulkanComputeGraphBackend : IGraphBackend` (Android GPU/Adreno/Mali via `Glacier.Gpu` / Vulkan compute shaders) and Qualcomm QNN optional dynamic loader (`libQnnHtp.so`).
3. **ARM64 `AdvSimd` & DotProd Micro-Kernels:**
   - Specialized `AdvSimd.Arm64` paths in `GestureKernels` and `EdgeInferenceHost` quantized pre/post-processing, benchmarked on physical `linux-arm64` / `osx-arm64` hardware.
4. **Native CI & Device Farm Verification:**
   - Extend GitHub Actions with `macos-latest` (`osx-arm64` AOT + `net10.0-ios` build check) and Android SDK workload build verification (`-p:EnableMobilePlatformTargets=true`).

---

## 6. Cross-Repo Contracts

`Glacier.Mobile` must interoperate cleanly with five sibling repositories without introducing circular dependencies or reflection:

| Sibling Repo | Verified Existing Surface | Required Contract & Coordination |
| :--- | :--- | :--- |
| **`Glacier.Onnx`** | `GraphSession` (`Compile`, `Load`, `Run`), `IGraphBackend` (`CanExecute`, `TryExecute`), `RuntimeTensor` (`FloatData`, `ByteData`, `QuantScales`), `TfLiteParser` (`Glacier.Onnx/src/Glacier.Onnx/Runtime/GraphSession.cs`) | **Contract:** `Glacier.Onnx` adds a zero-allocation `Run(ReadOnlySpan<(string Name, RuntimeTensor Tensor)> inputs, Span<RuntimeTensor> outputs)` overload (or pooled `ExecutionScratch`) so `GlacierOnnxEdgeRunner` executes at `0 B` steady-state heap allocation inside `EdgeInferenceHost`. `Glacier.Mobile` never duplicates ONNX/TFLite parsing |
| **`Glacier.Polaris`** | `DataFrame`, `Float32Series`, `col.AsFloatMemory()` (`Glacier.Mobile/src/Glacier.Mobile/Interop/TelemetryView.cs#L50`) | **Contract:** Keep `AsFloatMemory()` zero-copy slice contract intact; add `VirtualList` binding adapter (`PolarisTableAdapter : IVirtualListSource`) reading column spans directly into recycled row labels without intermediate `string` allocations on numeric cells (`ISpanFormattable` `TryFormat`) |
| **`Glacier.Plot`** | `Figure` (`Render(IGraphicsCanvas, w, h)`), `XAxis`/`YAxis` (`Pan`, `Zoom`), `PlotSignal` (`Glacier.Mobile/src/Glacier.Mobile/Interop/PlotView.cs#L89-L137`) | **Contract:** Add a monotonic `long Version` counter on `Figure` and `AxisLimits` so `PlotView` skips redundant `Figure.Render` + CPU-to-GPU uploads when unchanged; expose `SignalPlot.UpdateData(ReadOnlyMemory<float>)` so `TelemetryView` updates streaming plots without disposing/recreating `Figure` |
| **`Glacier.Graphics`** | `IGraphicsCanvas`, `LinearFramebuffer`, `CpuGraphicsCanvas`, `TileComputeRasterizer` (`Glacier.Graphics/src/Glacier.Graphics/IGraphicsCanvas.cs`, `Raster/TileComputeRasterizer.cs`) | **Contract:** Expose `LinearFramebuffer` stride/format invariants (`Rgba8888`, `Unpremul`) and optional `SkiaGraphicsCanvas : IGraphicsCanvas` adapter (or shared glyph/path cache) so `PlotView` can draw vector plots directly to a GPU-backed `SKCanvas` without a CPU staging copy |
| **`Glacier.Desktop`** | `AndroidNativeWindow` (`libandroid.so` `ANativeWindow_*`), `IosUiWindow` (`UIWindow`/`CAMetalLayer`), `VulkanSwapchain`, `MetalSwapchain` (`Glacier.Desktop/src/Glacier.Desktop/Windowing/Platform/Mobile/*.cs`) | **Contract:** `Glacier.Mobile` remains **independent of `Glacier.Desktop`** (no project reference), but aligns ABI structs (`TouchSnapshot` 24B/32B layout, `VulkanSurfaceDescriptor`, `MetalSurfaceDescriptor`) so a host shell can share native surface handles and ring buffers without marshaling shims |

---

## 7. Verification & Benchmark Contracts (Honest Hardware Matrix)

All verification claims in `Glacier.Mobile` must distinguish what can be proven on **Windows/Linux x64 CI (`AMD Ryzen AI 9 HX 370` + `RTX 4060` / `Radeon 890M`)** from **hardware-gated mobile targets (`Android` / `iOS` / `osx-arm64`)**. Fake GPU stubs are strictly prohibited.

### 7.1 Target Verification Matrix

| Target / Subsystem | Verifiable on Windows/Linux CI? | Verification Gate & Pass Criteria |
| :--- | :--- | :--- |
| **`TouchRingBuffer`, `GestureArena`, `GestureKernels`** | **Yes (Windows/Linux x64)** | Unit tests (`0 B` alloc on dispatch/drain, slop/cancel propagation, spring convergence) + `BenchmarkDotNet` `[MemoryDiagnoser]` verifying `0 B` heap alloc and AVX-512/AVX2/Scalar throughput |
| **Layouts, `VirtualList`, `TextShaper`, `SemanticsTree`** | **Yes (Windows/Linux x64)** | Deterministic layout & clipping tests, `100,000`-row `VirtualList` scroll allocation check (`0 B/frame` steady-state), HarfBuzz shaping bounds tests, `SemanticsTree` JSON/structure snapshots |
| **`HeadlessSwapchain` / `HeadlessCompositor`** | **Yes (Windows/Linux x64)** | Off-screen `SKBitmap` pixel assertions (`Unpremul` alpha, text baseline, clipping) + PNG golden output |
| **`VulkanMobileSwapchain` + `SkiaGpuCompositor` (`GRContext.CreateVulkan`)** | **Yes (Windows/Linux with Vulkan ICD — RTX 4060 / Radeon 890M / Lavapipe)** | Real `VkInstance` + `VkDevice` + `GRContext.CreateVulkan` off-screen or windowed swapchain render test (`IsHardwareBacked == true`, `SwapchainBackendKind == VulkanGpu`). Must verify **no software fallback** when `AllowHeadlessFallback == false`; report GPU device name & frame time in `BenchmarkDotNet` |
| **`EdgeInferenceHost` + `GlacierOnnxEdgeRunner`** | **Yes (Windows/Linux x64)** | Real `.onnx` and `.tflite` model load + inference parity against `Glacier.Onnx.GraphSession`, `0 B` steady-state `Infer` / `InferBatch`, thermal profile transitions, `ActiveBackend == CpuSimd` honestly reported |
| **Native AOT (`linux-arm64` / `win-x64`)** | **Yes (cross-compile `win-x64` on CI; `linux-arm64` via SDK)** | `dotnet publish -c Release -p:PublishAot=true` with zero `IL2xxx`/`IL3xxx` trimming/AOT warnings |
| **`MetalMobileSwapchain` (`CAMetalLayer` / `GRContext.CreateMetal`)** | **Hardware-Gated (`macOS` / `iOS` only)** | On Windows/Linux, tests verify **only** descriptor validation, explicit `PlatformNotSupportedException` when `AllowHeadlessFallback == false`, and explicit `HeadlessSoftware` fallback when `AllowHeadlessFallback == true`. Live `CAMetalDrawable` & `120Hz` `CADisplayLink` benchmarks require physical Apple Silicon (`osx-arm64` / `ios-arm64`) |
| **Android `GameActivity` / `AChoreographer` / `AccessibilityNodeProvider` / `GameTextInput`** | **Build-checkable on CI; runtime Hardware-Gated (`android-arm64`)** | `dotnet build -c Release -p:EnableMobilePlatformTargets=true` validates managed signatures & `[LibraryImport]` compilation on CI; live `120Hz` frame pacing, TalkBack, IME, and QNN NPU benchmarks require physical Android hardware / emulator |

### 7.2 Mandatory Benchmark Contracts (`Glacier.Mobile.Benchmarks`)

1. `VirtualList_Scroll_100kRows`: `< 0.25 ms/frame` layout+render, **`0 B` steady-state allocation**.
2. `GestureKernels_StepSpringBatch_10k`: `< 1.0 us` on Zen 5 AVX-512, **`0 B` allocation**.
3. `SkiaGpuCompositor_Vulkan_Frame (393x852)`: real `GRContext.CreateVulkan` GPU frame time measured with GPU timestamp queries/present fence (separately labeled from `HeadlessSoftware`).
4. `EdgeInferenceHost_GlacierOnnx_MobileNetOrMlp`: real ONNX/TFLite graph execution latency, throughput, and `0 B` steady-state allocation.

---

## 8. Risks & Mitigations

| Risk | Impact | Mitigation |
| :--- | :--- | :--- |
| **`SkiaSharp 3.x` Breaking Changes (`SKSamplingOptions`, removed `SKPaint` text props)** | `Glacier.Mobile` currently targets `SkiaSharp 2.88.9`; upgrading to `3.x` for modern `GRContext` Metal/Vulkan APIs touches `Label`, `Button`, `SkiaScratchCache`, and `PlotView` (`SKFont` separation from `SKPaint`) | Isolate all Skia text/paint/sampling differences behind `SkiaScratchCache` and `TextShaper` in a dedicated P0 migration PR; verify with all 52 existing pixel/rendering tests |
| **`net10.0-android` CoreCLR/NativeAOT Maturity** | CoreCLR + NativeAOT on Android is experimental in `.NET 10` (`Mono` AOT remains the mature default for Android APK size and startup) | Keep all `src/` code strictly `IsAotCompatible=true` (`[LibraryImport]`, zero reflection) so both Mono-AOT (`PublishTrimmed=true`) and CoreCLR-NativeAOT work cleanly without pinning to experimental flags |
| **Android `Vulkan` Driver Fragmentation (`preTransform`, Mali/Adreno sync)** | Ignoring `VkSurfaceCapabilitiesKHR.currentTransform` on Android causes a hidden compositor rotation blit costing 1–2 ms per 120Hz frame; buggy drivers fail `Mailbox` | Query `currentTransform` and pass rotation matrix at root `SKCanvas`; default to `VkPresentModeKHR.Fifo` with `Swapchain.ImageCount = 3` and explicit semaphore fences |
| **Deadlock / Stutter Between `EdgeInferenceHost` and 120Hz UI Thread** | Running a 15 ms neural network on the render thread drops frames below 60Hz | Enforce `InferAsync` bounded `Channel<T>` worker with `EffectiveThreadCount` capped below UI/OS cores (`<= ProcessorCount - 2` on mobile) and automatic thermal throttling |
| **Windows/Linux CI Cannot Execute iOS Metal or Android NDK Runtime** | Risk of shipping broken P/Invokes or claiming unverified GPU speedups | Enforce strict platform compile guards (`#if ANDROID`, `#if IOS`), CI workload build verification (`-p:EnableMobilePlatformTargets=true`), and explicit `[Trait("Hardware", "Apple")]` / `[Trait("Hardware", "Android")]` gates so non-native runners never emit fake green GPU results |

---

## References

1. [Flutter Impeller Rendering Engine Architecture](https://docs.flutter.dev/perf/impeller)
2. [Impeller vs Skia Graphite Architectural Comparison](https://dev.to/) *(2025–2026 AOT PSO compilation vs Graphite)*
3. [Skia Graphite Design & Ganesh Transition](https://skia.org/docs/dev/design/)
4. [SkiaSharp 3.x Release Notes (`GRContext`, `SKSamplingOptions`, `SKFont`)](https://github.com/mono/SkiaSharp)
5. [SkiaSharp `GRContext.CreateVulkan` & `GRContext.CreateMetal` Interop](https://learn.microsoft.com/en-us/dotnet/api/skiasharp.grcontext)
6. [Linebender Vello GPU Compute & Sparse-Strip 2D Rasterization](https://linebender.org/wiki/gpu/vello/)
7. [Vello CPU / Hybrid / GPU Architecture Updates (2025)](https://linebender.org/)
8. [Android 15/16 16 KB Page Size & Edge-to-Edge `WindowInsets` Enforcement](https://developer.android.com/guide/practices/page-sizes)
9. [Android GameActivity & AGDK Overview](https://developer.android.com/games/agdk/game-activity)
10. [Android NDK `AChoreographer` & `VK_KHR_swapchain` Frame Pacing](https://developer.android.com/games/sdk/frame-pacing)
11. [AGDK Game Text Input (`GameActivity_showIme`)](https://developer.android.com/games/agdk/game-text-input)
12. [Apple `CAMetalLayer`, `CAMetalDisplayLink` & ProMotion 120Hz (`CADisableMinimumFrameDurationOnPhone`)](https://developer.apple.com/documentation/quartzcore/cametallayer)
13. [.NET 10 LTS Release & `.NET MAUI` / `net10.0-android` CoreCLR / Native AOT](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-10/overview)
14. [.NET 10 Android Trimmable Type Maps & `SafeAreaEdges`](https://devblogs.microsoft.com/dotnet/)
15. [Google AI Edge LiteRT (`CompiledModel` API, GPU & QNN NPU)](https://ai.google.dev/edge/litert)
16. [ExecuTorch On-Device PyTorch Runtime](https://pytorch.org/executorch/)
17. [Arm KleidiAI Micro-Kernels for XNNPACK, ONNX Runtime & ExecuTorch](https://www.arm.com/technologies/kleidia)
18. [ONNX Runtime Mobile & CoreML / NNAPI / QNN Execution Providers](https://onnxruntime.ai/docs/execution-providers/)
19. [Material 3 Expressive Motion & Interruptible Spring Physics](https://m3.material.io/)
20. [HarfBuzzSharp Managed OpenType Text Shaping](https://github.com/mono/HarfBuzzSharp)
21. [Android `AccessibilityNodeProvider` for Custom Canvas Views](https://developer.android.com/reference/android/view/accessibility/AccessibilityNodeProvider)
22. [Apple `UIAccessibilityContainer` & `UITextInput` VoiceOver Protocols](https://developer.apple.com/documentation/uikit/uiaccessibilitycontainer)
