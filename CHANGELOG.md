# Changelog

All notable changes to `Glacier.Mobile` are documented here.

## v2.0.1

- Updated upstream `Glacier.Graphics` and `Glacier.Plot` NuGet dependencies to `2.0.0`.
- Refreshed `docs/architecture.md`, `docs/manual.md`, and `docs/tutorials/01_getting_started.md` for `v2.0` Vulkan swapchains, `GestureArena`, `FlexLayout`/`GridLayout`/`VirtualList`, `HarfBuzzSharp` text shaping, `GlacierOnnxEdgeRunner`, and `2.0.0` dependencies.

## v2.0.0

- **Real GPU Vulkan Swapchain & Honest Metal Gating:** Implemented `[LibraryImport]` `VK_KHR_swapchain` + `SkiaSharp 2.88.9` `GRContext.CreateVulkan` in `VulkanMobileSwapchain` (supporting live WSI surfaces with Android `preTransform` + offscreen Vulkan GPU surfaces, throwing loudly when `AllowHeadlessFallback == false`). Updated `MetalMobileSwapchain` (`CAMetalLayer`/`MTLCommandQueue`) with honest `PlatformNotSupportedException` gating on non-Apple hosts.
- **120Hz Frame Pacing, SafeArea & Dirty-Tree Invalidation:** Extended `DisplayMetrics` (`SafeAreaInsets`, `ImeInsets`, `Orientation`, VRR min/max Hz), added `IFramePacer` (`FixedStepFramePacer`, `#if ANDROID` `AndroidChoreographerPacer`, `#if IOS` `IosDisplayLinkPacer`), dirty-tree invalidation in `MobileView` / `MobileApplication.Step` (skipping idle frames), and zero-allocation `GetVisualChild` disposal.
- **`Glacier.Onnx` Edge AI Integration & Thermal Governance:** Replaced OS-guessing in `EdgeDeviceProfile.DetectCurrent` with honest hardware/SIMD probing (`AVX-512+VNNI`, `AVX2`, `ARM64 NEON+DotProd`). Added `GlacierOnnxEdgeRunner` (`GraphSession` + `ExecutionWorkspace`, `Float32`/`Float16`/`Int8`/`UInt8`), zero-lock-per-item `InferBatch`, bounded `Channel<T>` `InferAsync`, and `IThermalMonitor` throttling.
- **32B Touch Pipeline, `GestureArena` & SIMD Springs:** Upgraded `TouchEvent` / `TouchSnapshot` to 32 bytes (`Pressure`, `ToolType`, `Flags`), added `GestureArena` disambiguation, `8dp` `TouchSlop` in `PanGestureRecognizer`, multi-tap `TapGestureRecognizer.NumberOfTapsRequired`, `LongPressGestureRecognizer`, `TouchResampler`, and SIMD `GestureKernels` (`StepSpringBatch`, `ComputeRubberBandOffset`).
- **P1 Layouts, Virtualization, HarfBuzz Text/IME, Core Widgets & Semantics:** Added `FlexLayout`, `GridLayout`, `SafeAreaView`, `SpringAnimation`, fixed `StackLayout` invisible-child spacing, added `VirtualList` (recycled viewport pool, `0 B/frame` steady-state, `PolarisTableVirtualAdapter`), horizontal/bouncing `ScrollView`, static-cached `PlotView`, `HarfBuzzSharp 7.3.0.3` `TextShaper`, multi-line `Label` (Android/iOS fonts), `TextInput` + `ITextInputBridge` (`AndroidImeBridge`/`IosTextInputBridge`), `Switch`, `CheckBox`, `Slider`, `ProgressBar`, `ImageView`, `Card`, `Icon`, `TabBar`, `BottomSheet`, `ModalDialog`, spring `NavigationStack`, and `SemanticsTree` + TalkBack/VoiceOver bridges.
- **Native AOT & Analyzer Hygiene:** Bumped package version to `2.0.0` with `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>` and `<EnableAotAnalyzer>true</EnableAotAnalyzer>` (`0` `IL2xxx`/`IL3xxx` warnings).

## v1.2.0

- Added opt-in `EnableMobilePlatformTargets=true` MSBuild multi-targeting (`net10.0;net10.0-android;net10.0-ios`) while keeping `net10.0` as the default portable target.
- Added Native AOT edge publish profiles (`Properties/PublishProfiles/linux-arm64.pubxml` and `osx-arm64.pubxml`) with `<PublishTrimmed>true</PublishTrimmed>` and `<OptimizationPreference>Size</OptimizationPreference>`.
- Added `MetalMobileSwapchain` (`MetalSurfaceDescriptor` for `CAMetalLayer`) and `VulkanMobileSwapchain` (`VulkanSurfaceDescriptor` for `ANativeWindow` / `VkSurfaceKHR`) with headless-safe software fallback.
- Added `Glacier.Mobile.Edge.EdgeInferenceHost` (`EdgeDeviceProfile`, `EdgeInferenceOptions`, `IEdgeModelRunner`, `DelegateEdgeModelRunner`, `EdgePowerProfile`, and `EdgeInferenceMetrics`).
- Added `EdgeBenchmarks` in `Glacier.Mobile.Benchmarks`.

## v1.1.4

- Aligned `Glacier.Plot` (`1.2.5`) package dependency.

## v1.1.3

- Aligned `Glacier.Plot` (`1.2.4`) package dependency.

## v1.1.2

- Aligned `Glacier.Plot` (`1.2.3`) and `Glacier.Polaris` (`1.2.7`) package dependencies.

## v1.1.1

- Cached `PlotView` `LinearFramebuffer` and `CpuGraphicsCanvas` across equal-size frames (`SKAlphaType.Unpremul`, `IDisposable`).
- Added `[ThreadStatic]` Skia scratch pooling (`SkiaScratchCache`) and zero-copy `TelemetryView.BindDataFrame` (`AsFloatMemory()`).
- Added touch bubbling from child controls (`Button`) to parent `ScrollView`, suppressing bubbling during active `PlotView` pan/pinch interactions, plus surviving-pointer tracking in `PinchGestureRecognizer`.
- Added 128-byte padded `TouchRingBuffer` shadow cursors (`CachedRemote`) and 2-segment `Span.CopyTo` batch `Drain`.
- Aligned `Glacier.Polaris` (`1.2.6`) and `Glacier.Plot` (`1.2.1`) dependencies while keeping the core NuGet package platform-neutral on `net10.0`.
