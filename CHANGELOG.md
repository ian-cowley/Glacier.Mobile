# Changelog

All notable changes to `Glacier.Mobile` are documented here.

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
