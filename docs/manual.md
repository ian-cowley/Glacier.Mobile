# Glacier.Mobile User Manual

This manual documents the layout tree, touch/gesture pipeline, data-bound views, and compositor interfaces in `src/Glacier.Mobile`.

---

## 1. Application Loop & Navigation (`MobileApplication`, `NavigationStack`)

Subclass `Glacier.Mobile.Core.MobileApplication` and override `Build()` to declare the root `MobileView`. Each frame tick executes `MobileApplication.Step(float deltaTime)`:

1. Drains pending snapshots from `TouchRingBuffer` through `TouchDispatcher`.
2. Advances inertial scroll velocities via `ScrollView.UpdatePhysics(dt)`.
3. Measures, arranges, and renders the view hierarchy to the active `ICompositor`.

Navigate between pages with `NavigationStack` and `MobilePage` (`Screen`).

---

## 2. Layouts & Controls (`Glacier.Mobile.UI`)

- **Containers:** `StackLayout`, `Column(spacing)`, `Row(spacing)`, and `ScrollView` (vertical kinetic scrolling with inertia damping).
- **Controls:** `Header`, `Label`, `Button` (touches bubble cleanly up to parent `ScrollView` containers).
- **Data-Bound Views (`Glacier.Mobile.Interop`):**
  - `TelemetryView` — Binds a `Glacier.Polaris.DataFrame` column (`BindDataFrame(df, columnName)`) zero-copy via `col.AsFloatMemory()`.
  - `PlotView` — Renders `Glacier.Plot` figures onto a cached `LinearFramebuffer` + `CpuGraphicsCanvas` (`SKAlphaType.Unpremul`), suppressing parent `ScrollView` bubbling while active pan/pinch plot interactions occur.

---

## 3. Touch Dispatch & Gesture Recognizers (`Glacier.Mobile.Input`)

- `TouchRingBuffer`: Fixed power-of-2 lock-free SPSC ring buffer transferring `TouchSnapshot` structs from native OS input threads to the frame loop (`TryEnqueue`, `TryDequeue`, `Drain`).
- `TouchDispatcher`: Dispatches stack-only `readonly ref struct TouchEvent` instances through `PointerCaptureTable` to registered `IGestureRecognizer` implementations:
  - `TapGestureRecognizer`
  - `PanGestureRecognizer` (emits incremental `DeltaX`, `DeltaY`)
  - `PinchGestureRecognizer` (emits incremental `DeltaScale` and preserves the surviving pointer when one finger lifts)
- `GestureKernels.ApplyInertiaDamping(Span<float> velocities, float damping)`: Applies frame-step inertia across velocity vectors.

---

## 4. Compositor & Swapchain HAL (`Glacier.Mobile.Rendering`)

- **Interfaces:** `ICompositor` (`BeginFrame`, `RenderTree`, `EndFrame`) and `IMobileSwapchain` (`AcquireNextFrame`, `Present`).
- **Headless Implementation (`HeadlessCompositor`, `HeadlessSwapchain`):** Software SkiaSharp pipeline (`EncodeToPng()`) suitable for server-side image generation, regression tests, and CI verification.
- **`SkiaCompositor`:** General `ICompositor` implementation backed by `[ThreadStatic]` `SKPaint` / `SKRoundRect` scratch pooling (`SkiaScratchCache`).
