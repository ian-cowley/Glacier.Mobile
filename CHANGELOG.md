# Changelog

All notable changes to `Glacier.Mobile` are documented here.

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
