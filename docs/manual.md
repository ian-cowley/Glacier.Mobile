# Glacier.Mobile User Manual

This manual documents the 120Hz frame loop, layouts, controls, text/IME, accessibility, touch/gesture pipeline, GPU swapchains, and `Glacier.Onnx` edge inference host in `src/Glacier.Mobile` (`v2.0.1`, targeting `Glacier.Graphics 2.0.0`, `Glacier.Plot 2.0.0`, `Glacier.Onnx 2.0.0`, and `Glacier.Polaris`).

---

## 1. Application Loop, Frame Pacing & Navigation (`MobileApplication`, `NavigationStack`)

Subclass `Glacier.Mobile.Core.MobileApplication` and override `Build()` to declare the root `MobileView`. Each tick executes `MobileApplication.Step(float deltaTime)`:

1. Drains pending 32-byte `TouchSnapshot` structs from `TouchRingBuffer` through `TouchResampler`, `TouchDispatcher`, and `GestureArena`.
2. Advances inertial scroll velocities and `SpringAnimation` physics.
3. Re-measures, arranges, and renders dirty subtrees via `ICompositor` and `IFramePacer` (`FixedStepFramePacer`, `AndroidChoreographerPacer`, `IosDisplayLinkPacer`), skipping idle frames when nothing is dirty.

Navigate between `MobilePage` (`Screen`) instances with spring-animated `NavigationStack`, `TabBar`, `BottomSheet`, and `ModalDialog`. `DisplayMetrics` exposes `SafeAreaInsets`, `ImeInsets`, `Orientation`, and VRR refresh bounds.

---

## 2. Layouts, Virtualization & Controls (`Glacier.Mobile.UI`)

- **Containers:** `FlexLayout`, `GridLayout`, `SafeAreaView`, `StackLayout`, `Column(spacing)`, `Row(spacing)`, `ScrollView` (horizontal and vertical bouncing), and `VirtualList` (`IVirtualListAdapter`, `DelegateVirtualListAdapter<T>`, `PolarisTableVirtualAdapter` with `0 B/frame` steady-state viewport recycling).
- **Text, IME & Accessibility:** `TextShaper` (`HarfBuzzSharp 7.3.0.3`), multi-line `Label`, `TextInput` with `ITextInputBridge` (`AndroidImeBridge` / `IosTextInputBridge`), and `SemanticsTree` (TalkBack `AccessibilityNodeProvider` / VoiceOver `UIAccessibilityContainer`).
- **Controls:** `Header`, `Button`, `Switch`, `CheckBox`, `Slider`, `ProgressBar`, `ImageView`, `Card`, `Icon`.
- **Data-Bound Views (`Glacier.Mobile.Interop`):**
  - `TelemetryView` — Binds a `Glacier.Polaris.DataFrame` column (`BindDataFrame(df, columnName)`) zero-copy via `col.AsFloatMemory()`.
  - `PlotView` — Renders `Glacier.Plot 2.0.0` figures onto a static-cached `LinearFramebuffer` + `CpuGraphicsCanvas` (`Glacier.Graphics 2.0.0`, `SKAlphaType.Unpremul`), suppressing parent `ScrollView` bubbling during active plot pan/pinch interactions.

---

## 3. Touch Dispatch, `GestureArena` & SIMD Kernels (`Glacier.Mobile.Input`)

- `TouchRingBuffer`: Fixed power-of-2 lock-free SPSC ring buffer transferring 32-byte `TouchSnapshot` structs (`Pressure`, `ToolType`, `Flags`) from native OS input threads (`TryEnqueue`, `TryDequeue`, `Drain`).
- `TouchDispatcher` & `GestureArena`: Resamples touches with `TouchResampler`, tracks `PointerCaptureTable`, and disambiguates `IGestureRecognizer` implementations:
  - `TapGestureRecognizer` (supports `NumberOfTapsRequired`)
  - `PanGestureRecognizer` (`8dp` `TouchSlop`, emits incremental `DeltaX`, `DeltaY`)
  - `PinchGestureRecognizer` (emits `DeltaScale` and preserves the surviving pointer when one finger lifts)
  - `LongPressGestureRecognizer`
- `GestureKernels`: SIMD `ApplyInertiaDamping`, `StepSpringBatch`, and `ComputeRubberBandOffset`.

---

## 4. Compositor & GPU Swapchain HAL (`Glacier.Mobile.Rendering`)

- **Interfaces:** `ICompositor` (`BeginFrame`, `RenderTree`, `EndFrame`) and `IMobileSwapchain` (`AcquireNextFrame`, `Present`).
- **`VulkanMobileSwapchain`:** `[LibraryImport]` `VK_KHR_swapchain` + `SkiaSharp 2.88.9` `GRContext.CreateVulkan` supporting live WSI surfaces (with Android `preTransform`) and offscreen GPU surfaces; throws when `AllowHeadlessFallback == false` and Vulkan hardware is absent.
- **`MetalMobileSwapchain`:** Targets Apple `CAMetalLayer` + `MTLCommandQueue`; throws `PlatformNotSupportedException` on non-Apple hosts unless `AllowHeadlessFallback == true`.
- **`HeadlessCompositor`, `HeadlessSwapchain`, `SkiaCompositor`:** Software `SkiaSharp` pipeline (`EncodeToPng()`) backed by `[ThreadStatic]` `SkiaScratchCache` for tests and CI.

---

## 5. On-Device Edge Inference (`EdgeInferenceHost`, `GlacierOnnxEdgeRunner`)

1. Probe host capabilities with `EdgeDeviceProfile.DetectCurrent()` (`AVX-512+VNNI`, `AVX2`, `ARM64 NEON+DotProd`) and configure `EdgeInferenceHost` (including optional `IThermalMonitor` throttling):
   ```csharp
   using Glacier.Mobile.Edge;

   var options = new EdgeInferenceOptions(
       PowerProfile: EdgePowerProfile.Balanced,
       WarmupRuns: 2,
       MemoryBudgetBytes: 256L * 1024 * 1024);

   using var host = new EdgeInferenceHost(options: options);
   ```
2. Load a `Glacier.Onnx 2.0.0` `GraphSession` via `GlacierOnnxEdgeRunner` (`Float32`, `Float16`, `Int8`, `UInt8`, `0 B/infer` steady-state via `ExecutionWorkspace`) or a `DelegateEdgeModelRunner`:
   ```csharp
   host.LoadModel(new DelegateEdgeModelRunner("head", 128, 32, 16_384, (inp, outp) =>
   {
       inp[..32].CopyTo(outp);
   }));

   host.Infer("head", inputSpan, outputSpan);
   ```
   `GlacierOnnxEdgeRunner` also provides `InferBatch` and bounded `Channel<T>` `InferAsync`.
3. Publish trimmed edge Native AOT binaries or multi-target Android/iOS workloads:
   ```bash
   dotnet publish src/Glacier.Mobile/Glacier.Mobile.csproj -p:PublishProfile=osx-arm64
   dotnet build src/Glacier.Mobile/Glacier.Mobile.csproj -c Release -p:EnableMobilePlatformTargets=true
   ```
